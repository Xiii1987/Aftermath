using System;
using UnityEditor;
using UnityEngine;
using Aftermath.Buildings;
using Aftermath.Prototype;

namespace Aftermath.Prototype.Editor
{
    // Planning preview deliberately creates no Town, building instances, scene
    // assets, decoration meshes or simulation objects.
    internal sealed class UrbanZonePreview : EditorWindow
    {
        Texture2D map;
        string summary,problem;
        UrbanWorldProfile profile;
        int seed;
        static readonly UrbanZone[] Legend={UrbanZone.Residential,UrbanZone.LowDensity,UrbanZone.Commercial,UrbanZone.Industrial,UrbanZone.Green};
        internal static void Open(UrbanWorldProfile p,int seed){
            var w=GetWindow<UrbanZonePreview>("Town Planning");w.minSize=new Vector2(420,480);w.profile=p;w.seed=seed;w.RefreshMap();w.Show();
        }
        void OnDisable(){if(map!=null)DestroyImmediate(map);map=null;}
        void RefreshMap(){
            problem=null;
            try{
                if(profile==null||!profile.enableZoning){problem="Enable zoning in the world profile first.";return;}
                var c=UrbanChunkGenerator.Generate(seed,Vector2Int.zero,profile,true);
                int n=UrbanChunk.Size;
                if(map!=null)DestroyImmediate(map);
                map=new Texture2D(n,n,TextureFormat.RGBA32,false){name="Town planning preview",filterMode=FilterMode.Point,hideFlags=HideFlags.HideAndDontSave};
                var pixels=new Color32[n*n];
                for(int i=0;i<pixels.Length;i++){
                    int id=c.blockIds[i];
                    pixels[i]=id<0?(c.navigation[i]==Tile.Road?new Color(.17f,.19f,.21f):new Color(.34f,.36f,.38f)):UrbanZoning.Colour(c.blocks[id].zone);
                }
                map.SetPixels32(pixels);map.Apply(false,false);summary=UrbanZoning.Summary(c);
            }catch(Exception ex){problem=ex.Message;Debug.LogException(ex);}
            Repaint();
        }
        void OnGUI(){
            EditorGUILayout.LabelField("Seed "+seed+" / planning before plot allocation",EditorStyles.boldLabel);
            if(GUILayout.Button("Refresh zone preview"))RefreshMap();
            if(problem!=null){EditorGUILayout.HelpBox(problem,MessageType.Warning);return;}
            if(map==null){EditorGUILayout.HelpBox("Open this preview from World Builder.",MessageType.Info);return;}
            EditorGUILayout.LabelField(summary,EditorStyles.wordWrappedLabel);
            foreach(var z in Legend){
                EditorGUILayout.BeginHorizontal();
                var r=GUILayoutUtility.GetRect(16,16,GUILayout.Width(16));EditorGUI.DrawRect(r,UrbanZoning.Colour(z));
                EditorGUILayout.LabelField(z==UrbanZone.LowDensity?"Low-density residential":z.ToString(),EditorStyles.miniLabel);
                EditorGUILayout.EndHorizontal();
            }
            var bounds=GUILayoutUtility.GetRect(100,100,GUILayout.ExpandWidth(true),GUILayout.ExpandHeight(true));
            GUI.DrawTexture(bounds,map,ScaleMode.ScaleToFit,false);
            EditorGUILayout.HelpBox("Colours show planned land use, not guaranteed building coverage. Open-ended roads remain within one connected block. Industrial sites need suitable frontage and depth.",MessageType.None);
        }
        static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
        internal static void RunChecks(UrbanWorldProfile source,int seed){
            UrbanWorldProfile p=null;
            try{
                Check(source!=null,"Select a world profile.");p=Instantiate(source);p.enableZoning=true;
                Check(p.templates!=null&&p.templates.Length>0,"Create / link the Town Planning starter library first.");
                int plots=0,blocks=0;
                foreach(int s in new[]{seed,unchecked(seed+1),unchecked(seed+2)}){
                    var plan=UrbanChunkGenerator.Generate(s,Vector2Int.zero,p,true);
                    var again=UrbanChunkGenerator.Generate(s,Vector2Int.zero,p,true);
                    Check(plan.plots.Count==0&&again.plots.Count==0,"Planning preview allocated buildings");
                    Check(plan.blocks.Count==again.blocks.Count&&plan.blocks.Count>0,"Nondeterministic block count");
                    for(int i=0;i<UrbanChunk.Count;i++)Check(plan.blockIds[i]==again.blockIds[i],"Nondeterministic block labels");
                    for(int i=0;i<plan.blocks.Count;i++){
                        var b=plan.blocks[i];
                        Check(b.zone==again.blocks[i].zone,"Nondeterministic zoning");
                        Check(b.zone!=UrbanZone.Industrial||b.industrialFit,"Industrial block lacks viable frontage");
                        foreach(var j in b.neighbours)Check(plan.blocks[j].neighbours.Contains(i),"Asymmetric block adjacency");
                    }
                    var town=UrbanChunkGenerator.Generate(s,Vector2Int.zero,p);
                    Check(town.plots.Count>0,"No plots for seed "+s);
                    var corner=new int[plan.blocks.Count];
                    foreach(var plot in town.plots){
                        var block=UrbanZoning.At(town,plot.front);
                        Check(block!=null&&plot.template!=null,"Missing plot block/template");
                        var category=plot.template.category;
                        bool residential=block.zone==UrbanZone.Residential||block.zone==UrbanZone.LowDensity;
                        Check(UrbanZoning.Allows(block.zone,category,residential&&block.cornerShop),"Incorrect category for zone: "+plot.definitionName);
                        if(residential&&category==BuildingCategory.Shop)Check(++corner[block.id]<=1,"More than one residential corner shop");
                        for(int y=0;y<plot.depth;y++)for(int x=0;x<plot.width;x++)Check(UrbanZoning.At(town,plot.At(x,y))==block,"Plot crossed a block boundary");
                    }
                    plots+=town.plots.Count;blocks+=plan.blocks.Count;
                    p.enableZoning=false;
                    var roads=UrbanChunkGenerator.Generate(s,Vector2Int.zero,p,true);
                    p.enableZoning=true;
                    Check(roads.roads.Count==plan.roads.Count,"Zoning changed route count");
                    for(int k=0;k<roads.roads.Count;k++){
                        var a=roads.roads[k];var b=plan.roads[k];Check(a.radius==b.radius&&a.points.Length==b.points.Length,"Zoning changed route");
                        for(int j=0;j<a.points.Length;j++)Check(a.points[j]==b.points[j],"Zoning changed road coordinates");
                    }
                }
                string msg=blocks+" blocks and "+plots+" plots across three seeds. Deterministic planning, category rules, corner shop cap, block boundaries and unchanged road coordinates passed.";
                Debug.Log(msg);EditorUtility.DisplayDialog("Town planning checks",msg,"OK");
            }catch(Exception ex){Debug.LogException(ex);EditorUtility.DisplayDialog("Town planning checks",ex.Message,"OK");}
            finally{if(p!=null)DestroyImmediate(p);}
        }
    }
}
