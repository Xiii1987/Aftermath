using System;
using System.Collections.Generic;
using Aftermath.Buildings;
using UnityEditor;
using UnityEngine;

namespace Aftermath.Prototype.Editor
{
    internal sealed partial class TownshipPanel
    {
        readonly Dictionary<BuildingTemplate,int> counts=new Dictionary<BuildingTemplate,int>();
        static int Group(BuildingTemplate t)=>t.category==BuildingCategory.Shop?1:t.category==BuildingCategory.Industrial?2:0;
        static string Title(BuildingTemplate t)=>string.IsNullOrEmpty(t.displayName)?t.name:t.displayName;
        // Published templates can share an asset name. Use each template's position
        // in the catalogue, independent of its weight and whether it spawned.
        static readonly Color32[] ShopPalette={
            new Color32(55,190,251,255), new Color32(131,78,226,255),
            new Color32(49,101,221,255), new Color32(217,149,255,255),
            new Color32(37,139,184,255), new Color32(174,84,203,255),
            new Color32(144,202,255,255), new Color32(98,98,179,255)
        };
        static readonly Color32[] IndustryPalette={
            new Color32(255,75,46,255), new Color32(255,185,114,255),
            new Color32(185,38,70,255), new Color32(255,150,15,255),
            new Color32(255,126,137,255), new Color32(182,78,16,255),
            new Color32(255,198,185,255), new Color32(228,48,94,255)
        };
        readonly Dictionary<BuildingTemplate,Color32> templateColours=new Dictionary<BuildingTemplate,Color32>();

        void SyncTemplateColours()
        {
            templateColours.Clear();
            int shops=0, industry=0;
            void Include(BuildingTemplate template)
            {
                if(!template || templateColours.ContainsKey(template)) return;
                int group=Group(template);
                if(group==0) return;
                int i=group==1?shops++:industry++;
                var palette=group==1?ShopPalette:IndustryPalette;
                if(i<palette.Length) templateColours.Add(template,palette[i]);
                else
                {
                    float fraction=Mathf.Repeat(i*.618034f,1);
                    float hue=group==1 ? .55f+.23f*fraction:Mathf.Repeat(.97f+.14f*fraction,1);
                    templateColours.Add(template,Color.HSVToRGB(hue,.68f,.94f));
                }
            }
            // Keep a displayed bake's legend stable while editing the next one.
            if(baked && baked.settings?.catalogue!=null)
                foreach(var t in baked.settings.catalogue) Include(t);
            if(setup.catalogue!=null)
                foreach(var t in setup.catalogue) Include(t);
            foreach(var t in counts.Keys) Include(t);
        }

        Color32 Shade(BuildingTemplate t)
        {
            if(templateColours.TryGetValue(t,out var colour)) return colour;
            if(Group(t)==1) return ShopPalette[0];
            if(Group(t)==2) return IndustryPalette[0];
            float v=0;
            foreach(char c in t.name) v=Mathf.Repeat(v*.69f+c*.137f,1);
            float l=t.TerracedPlacement?.37f:t.category==BuildingCategory.Detached?.81f:.56f;
            return Color.HSVToRGB(.395f,.66f-v*.26f,l+v*.15f);
        }

        void Recount()
        {
            counts.Clear();
            if(!baked || baked.rows==null) return;
            foreach(var row in baked.rows)
                for(int i=0;i<row.count;i++)
                {
                    var t=row.At(i);
                    if(!t) continue;
                    counts.TryGetValue(t,out int n);
                    counts[t]=n+1;
                }
        }

        int inspectedPlot=-1;
        readonly List<BuildingTemplate> plotTemplates=new List<BuildingTemplate>();

        void InspectBuilding(Vector2 point)
        {
            inspectedPlot=-1;
            if(roadsOnly || !baked) return;
            for(int i=0;i<plan.plots.Length && i<plotTemplates.Count;i++)
            {
                var lot=plan.plots[i];
                var delta=point-lot.centre;
                var normal=new Vector2(-lot.along.y,lot.along.x);
                if(Mathf.Abs(Vector2.Dot(delta,lot.along))>lot.frontage*.5f ||
                   Mathf.Abs(Vector2.Dot(delta,normal))>lot.depth*.5f) continue;
                inspectedPlot=i;
                break;
            }
        }

        List<Color32> PlotColours()
        {
            SyncTemplateColours();
            plotTemplates.Clear();
            var result=new List<Color32>();
            if(baked && baked.plan==plan && baked.rows!=null)
                foreach(var row in baked.rows)
                    for(int j=0;j<row.count;j++)
                    {
                        var template=row.At(j);
                        plotTemplates.Add(template);
                        result.Add(template?Shade(template):(Color32)Color.magenta);
                    }
            return result;
        }

        static void Bar(List<(float value,Color color)> values)
        {
            Rect r=EditorGUILayout.GetControlRect(false,13);
            EditorGUI.DrawRect(r,new Color(.1f,.12f,.13f));
            float sum=0;
            foreach(var item in values) sum+=Mathf.Max(0,item.value);
            if(sum<=0) return;
            float x=r.x;
            foreach(var item in values)
            {
                float width=r.width*Mathf.Max(0,item.value)/sum;
                if(width<=0) continue;
                EditorGUI.DrawRect(new Rect(x,r.y,width,r.height),item.color);
                if(x>r.x && width>=2) EditorGUI.DrawRect(new Rect(x,r.y,1,r.height),new Color(.08f,.09f,.12f));
                x+=width;
            }
        }

        void Distribution(int group)
        {
            SyncTemplateColours();
            var values=new List<(float,Color)>();
            int sum=0;
            foreach(var entry in counts)
                if(entry.Key && (group<0 || group==Group(entry.Key)))
                { values.Add((entry.Value,Shade(entry.Key))); sum+=entry.Value; }
            GUILayout.Label($"Last preview • {sum:N0} buildings",EditorStyles.boldLabel);
            Bar(values);
            foreach(var entry in counts)
            {
                if(!entry.Key || group>=0 && group!=Group(entry.Key)) continue;
                using(new EditorGUILayout.HorizontalScope())
                {
                    EditorGUI.DrawRect(GUILayoutUtility.GetRect(12,12,GUILayout.Width(12)),Shade(entry.Key));
                    GUILayout.Label(Title(entry.Key));
                    GUILayout.FlexibleSpace();
                    GUILayout.Label($"{entry.Value:N0}  ({100f*entry.Value/sum:0.0}%)");
                }
            }
        }

        void TemplateControls()
        {
            SyncTemplateColours();
            GUILayout.Label("Town limit • 0 means unlimited",EditorStyles.miniLabel);
            var values=new List<(float,Color)>();
            foreach(var t in setup.catalogue)
            {
                if(!t || Group(t)!=buildingCategory) continue;
                var record=setup.weights.Find(w=>w.template==t);
                int amount=setup.WeightOf(t);
                using(new EditorGUILayout.HorizontalScope())
                {
                    EditorGUI.DrawRect(GUILayoutUtility.GetRect(12,12,GUILayout.Width(12)),Shade(t));
                    GUILayout.Label(Title(t),EditorStyles.boldLabel);
                }
                EditorGUI.BeginChangeCheck();
                amount=EditorGUILayout.IntSlider("Weight",amount,0,Mathf.Max(100,amount));
                int maximum=Mathf.Max(0,EditorGUILayout.IntField("Town limit",record?.maximum??0));
                if(EditorGUI.EndChangeCheck())
                {
                    if(record==null) setup.weights.Add(record=new TownshipBake.Options.Weight{template=t});
                    record.amount=amount; record.maximum=maximum;
                }
                values.Add((amount,Shade(t)));
            }
            GUILayout.Label("Requested weights");
            Bar(values);
            BuildingMockupButton();
            if(baked) Distribution(buildingCategory);
        }

        static Color Segment(int i)=>Color.HSVToRGB(Mathf.Repeat(.36f+i*.217f,1),.53f,.92f);
        void Fixtures()
        {
            var values=new List<(float,Color)>();
            int remove=-1;
            for(int i=0;i<setup.fixtures.Count;i++)
            {
                var f=setup.fixtures[i];
                using(new EditorGUILayout.HorizontalScope())
                {
                    EditorGUI.DrawRect(GUILayoutUtility.GetRect(12,12),Segment(i));
                    f.prefab=(GameObject)EditorGUILayout.ObjectField(f.prefab,typeof(GameObject),false);
                    if(GUILayout.Button("−",GUILayout.Width(24))) remove=i;
                }
                f.emissiveMaterial=(Material)EditorGUILayout.ObjectField("Emissive Material",f.emissiveMaterial,typeof(Material),false);
                if(f.prefab&&f.emissiveMaterial&&!System.Array.Exists(f.prefab.GetComponentsInChildren<Renderer>(true),
                    r=>System.Array.IndexOf(r.sharedMaterials,f.emissiveMaterial)>=0))
                    EditorGUILayout.HelpBox("This material is not used by the selected prefab.",MessageType.Warning);
                f.weight=EditorGUILayout.IntSlider("Weight",f.weight,0,100);
                if(f.prefab) values.Add((f.weight,Segment(i)));
            }
            if(remove>=0){ setup.fixtures.RemoveAt(remove); GUI.changed=true; }
            if(GUILayout.Button("Add streetlight variant")){ setup.fixtures.Add(new TownshipBake.Options.Fixture()); GUI.changed=true; }
            Bar(values);
            GUILayout.Label("Placement follows plot boundaries only.",EditorStyles.miniLabel);
        }

        void VegetationControls(UrbanDecorationLibrary cfg)
        {
            if(category==0)
            {
                setup.wind=EditorGUILayout.Slider("Plant wind",setup.wind,0,.4f);
                return;
            }
            if(category>=8)
            {
                EditorGUILayout.HelpBox(category==8?"Uses small bush visibility distances.":"Uses long grass visibility distances. Higher edge bias keeps more plants in the shallows.",MessageType.Info);
                return;
            }
            int k=category-1;
            if(k>0)
            {
                var v=setup.ranges[k];
                v.x=EditorGUILayout.Slider("Full density (m)",v.x,0,1000);
                v.y=EditorGUILayout.Slider("Cull (m)",v.y,v.x,1200);
                setup.ranges[k]=v;
                setup.zoomLimits[k]=EditorGUILayout.Slider("Zoom cutoff",setup.zoomLimits[k],5,600);
                EditorGUILayout.HelpBox("Density thins with distance from the camera’s ground focus and orthographic zoom. Only loaded chunks render.",MessageType.None);
            }
            var values=new List<(float,Color)>();
            if(k==6)
            {
                if(cfg.trees!=null) foreach(var tree in cfg.trees)
                    if(tree!=null && tree.prefab) values.Add((tree.weight,Segment(values.Count)));
            }
            else
            {
                var cat=new[]{cfg.dirtPatches,cfg.largeBushes,cfg.smallBushes,cfg.longGrass,cfg.shortGrass,cfg.weeds}[k];
                if(cat?.textures!=null) foreach(var tex in cat.textures)
                {
                    if(!tex) continue;
                    var variant=cat.variants==null?null:Array.Find(cat.variants,x=>x!=null && x.texture==tex);
                    values.Add((variant?.weight??1,Segment(values.Count)));
                }
            }
            Bar(values);
        }

        // A small schematic, independent of the full seeded preview.
        void Illustration()
        {
            Rect r=EditorGUILayout.GetControlRect(false,88);
            if(Event.current.type!=EventType.Repaint) return;
            EditorGUI.DrawRect(r,new Color(.08f,.15f,.14f));
            Handles.BeginGUI();
            var previous=Handles.color;
            Vector3 Point(float t)=>new Vector3(r.x+r.width*t,r.center.y+Mathf.Sin(t*Mathf.PI*2)*draft.bend*12);
            Handles.color=new Color(1,.66f,.24f);
            for(int n=0;n<40;n++) Handles.DrawAAPolyLine(4,Point(n/40f),Point((n+1)/40f));
            int steps=tab==1?Mathf.Clamp(draft.streets/30,1,12):Mathf.Clamp((int)(r.width/(draft.frontage*1.5f)),2,28);
            for(int i=0;i<steps;i++)
            {
                var p=Point((i+.5f)/steps);
                int side=i%2==0?1:-1;
                if(tab==1)
                {
                    Handles.color=Color.grey;
                    Handles.DrawAAPolyLine(2,p,p+new Vector3(8,side*draft.length*.08f));
                }
                else
                {
                    if(Mathf.Repeat(i*.618f,1)>(tab==3?setup.fill*.01f:draft.density)) continue;
                    float d=tab==3?Mathf.Min(26,setup.depth*.45f):draft.gardenDepth*.8f;
                    float gap=tab==3?setup.setback*2+3:4;
                    EditorGUI.DrawRect(new Rect(p.x-4,p.y+(side>0?gap:-d-gap),8,d),Palette[4]);
                }
            }
            Handles.color=previous;
            Handles.EndGUI();
        }
    }
}
