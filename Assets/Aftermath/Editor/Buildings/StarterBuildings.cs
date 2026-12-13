using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
namespace Aftermath.Buildings.Editor
{
    // Existing untouched starter assets are updated in place; edited templates are never overwritten.
    internal static class StarterBuildings
    {
        const string Flag="Aftermath.StarterBuildings.V154";
        internal static void EnsureOnce(){if(EditorPrefs.GetBool(Flag+Application.dataPath,false))return;Create();EditorPrefs.SetBool(Flag+Application.dataPath,true);}
        struct Spec{
            public string label;public BuildingCategory category;public int w,h,x,y,bw,bh,weight;public bool side,rear;
            public Spec(string n,BuildingCategory c,int w,int h,int x,int y,int bw,int bh,int weight,bool side,bool rear){label="Starter "+n;category=c;this.w=w;this.h=h;this.x=x;this.y=y;this.bw=bw;this.bh=bh;this.weight=weight;this.side=side;this.rear=rear;}
        }
        static readonly Spec[] Old={
            new Spec("Terrace Narrow",BuildingCategory.Terraced,5,11,0,1,5,7,18,false,true),
            new Spec("Terrace Wide",BuildingCategory.Terraced,6,12,0,1,6,8,16,false,true),
            new Spec("Semi",BuildingCategory.SemiDetached,8,13,1,2,6,8,10,true,true),
            new Spec("Detached",BuildingCategory.Detached,10,14,1,2,8,9,5,true,true),
            new Spec("Corner Shop",BuildingCategory.Shop,7,10,0,1,7,8,4,false,false),
            new Spec("Warehouse",BuildingCategory.Industrial,14,15,1,4,11,10,3,true,true)};
        // Keep the original dimensions so existing stock templates can be upgraded in place.
        static readonly Spec[] Previous={
            new Spec("Terrace Narrow",BuildingCategory.Terraced,4,12,0,0,4,9,22,false,false),
            new Spec("Terrace Wide",BuildingCategory.Terraced,6,15,0,0,6,11,22,false,false),
            new Spec("Semi",BuildingCategory.SemiDetached,9,18,1,1,7,11,8,false,false),
            new Spec("Detached",BuildingCategory.Detached,13,22,2,2,9,12,4,false,false),
            new Spec("Corner Shop",BuildingCategory.Shop,8,14,0,0,8,12,5,false,false),
            new Spec("Warehouse",BuildingCategory.Industrial,24,28,2,3,18,20,3,false,false),
            new Spec("Terrace Standard",BuildingCategory.Terraced,5,14,0,0,5,10,26,false,false)};
        static readonly Spec[] New={
            new Spec("Terrace Narrow",BuildingCategory.Terraced,4,12,0,0,4,9,13,false,false),
            new Spec("Terrace Wide",BuildingCategory.Terraced,6,15,0,0,6,11,13,false,false),
            new Spec("Semi",BuildingCategory.SemiDetached,9,18,1,1,7,11,6,false,false),
            new Spec("Detached",BuildingCategory.Detached,13,22,2,2,9,12,3,false,false),
            new Spec("Corner Shop",BuildingCategory.Shop,8,14,0,0,8,12,12,false,false),
            new Spec("Warehouse",BuildingCategory.Industrial,24,28,2,3,18,20,15,false,false),
            new Spec("Terrace Standard",BuildingCategory.Terraced,5,14,0,0,5,10,15,false,false),
            // Compact industrial and retail units compete for the same frontage
            // as terraces instead of requiring a whole city block to fit.
            new Spec("Lockup Unit",BuildingCategory.Industrial,4,12,0,0,4,9,22,false,false),
            new Spec("Repair Workshop",BuildingCategory.Industrial,5,14,0,0,5,10,24,false,false),
            new Spec("Light Industrial Unit",BuildingCategory.Industrial,6,15,0,0,6,11,24,false,false),
            new Spec("Trade Counter",BuildingCategory.Shop,5,14,0,0,5,10,12,false,false),
            new Spec("Convenience Shop",BuildingCategory.Shop,6,15,0,0,6,11,12,false,false),
            new Spec("Small Depot",BuildingCategory.Industrial,8,14,0,0,8,12,24,false,false),
            new Spec("Distribution Store",BuildingCategory.Industrial,12,18,1,1,10,14,20,false,false),
            new Spec("Factory Unit",BuildingCategory.Industrial,16,22,1,2,14,17,20,false,false),
            new Spec("Bungalow",BuildingCategory.Bungalow,10,15,1,2,8,9,5,false,false)};
        internal static void Create(){
            BuildingAssetFactory.EnsureStarterPieces();BuildingAssetFactory.EnsureFolder(BuildingAssetFactory.Templates);var pieces=BuildingAssetFactory.Find<BuildingPiece>();
            for(int i=0;i<New.Length;i++){
                var spec=New[i];string path=BuildingAssetFactory.Templates+"/"+spec.label.Replace(' ','_')+".asset";
                var existing=AssetDatabase.LoadAssetAtPath<BuildingTemplate>(path);var fresh=Draft(pieces,spec,true);
                if(!Aftermath.Prototype.DesignerPlotPacker.IsSpawnable(fresh)){Object.DestroyImmediate(fresh);throw new System.InvalidOperationException("Scaled starter is not reachable: "+spec.label+". Check starter piece movement flags.");}
                if(existing==null&&AssetDatabase.LoadMainAssetAtPath(path)==null){AssetDatabase.CreateAsset(fresh,path);continue;}
                if(existing!=null&&existing.formatVersion==154){
                    // Only the shipped logical layout is eligible for a stock weight upgrade.
                    // Keep authored edits and the current baked prefab reference.
                    if(i<Previous.Length){
                        var previous=Draft(pieces,Previous[i],true);
                        bool untouched=Same(existing,previous,true);
                        Object.DestroyImmediate(previous);
                        if(untouched&&existing.placementWeight!=spec.weight){
                            Undo.RecordObject(existing,"Update starter placement weight");existing.placementWeight=spec.weight;EditorUtility.SetDirty(existing);
                        }
                    }
                    Object.DestroyImmediate(fresh);continue;
                }
                bool stock=false;if(existing!=null&&i<Old.Length){var old=Draft(pieces,Old[i],false);stock=Same(existing,old);Object.DestroyImmediate(old);}
                if(stock){Undo.RecordObject(existing,"Upgrade stock building");EditorUtility.CopySerialized(fresh,existing);EditorUtility.SetDirty(existing);Object.DestroyImmediate(fresh);continue;}
                // An edited starter (or unrelated asset) stays as it is. Add a separate scaled design once.
                string alt=BuildingAssetFactory.Templates+"/"+spec.label.Replace(' ','_')+"_Scaled154.asset";
                if(AssetDatabase.LoadMainAssetAtPath(alt)==null){fresh.displayName+=" (scaled)";AssetDatabase.CreateAsset(fresh,alt);Debug.Log("Aftermath: kept edited starter "+path+"; created scaled alternative.");}else Object.DestroyImmediate(fresh);
            }
            AssetDatabase.SaveAssets();
        }
        static bool Same(BuildingTemplate a,BuildingTemplate b,bool ignoreWorkshopVisual=false){
            if((a.visualPrefab!=null&&(!ignoreWorkshopVisual||a.visualPrefab.GetComponent<Aftermath.BuildingWorkshop.WorkshopBuilding>()==null))||a.width!=b.width||a.height!=b.height||a.displayName!=b.displayName||a.category!=b.category||a.frontage!=b.frontage||a.accessCell!=b.accessCell||a.entranceCell!=b.entranceCell||a.placementWeight!=b.placementWeight||a.allowSideExpansion!=b.allowSideExpansion||a.allowRearExpansion!=b.allowRearExpansion||a.extraSideTiles!=b.extraSideTiles||a.extraRearTiles!=b.extraRearTiles||a.expansionGround!=b.expansionGround||a.placements==null||a.placements.Count!=b.placements.Count)return false;
            for(int i=0;i<a.placements.Count;i++){var x=a.placements[i];var y=b.placements[i];if(x==null||x.x!=y.x||x.y!=y.y||x.rotation!=y.rotation||x.piece!=y.piece)return false;}return true;
        }
        static BuildingTemplate Draft(List<BuildingPiece> pieces,Spec s,bool scaled){
            int w=s.w,h=s.h,x0=s.x,y0=s.y,bw=s.bw,bh=s.bh;var category=s.category;var t=ScriptableObject.CreateInstance<BuildingTemplate>();t.formatVersion=scaled?154:2;t.displayName=s.label;t.category=category;t.width=w;t.height=h;t.frontage=Frontage.South;t.placementWeight=s.weight;t.allowSideExpansion=s.side;t.extraSideTiles=s.side?2:0;t.allowRearExpansion=s.rear;t.extraRearTiles=scaled?0:8;t.accessCell=new Vector2Int(x0+bw/2,0);bool sideEntrance=category==BuildingCategory.Industrial&&x0+bw<w;t.entranceCell=sideEntrance?new Vector2Int(x0+bw-1,y0+bh/2):new Vector2Int(x0+bw/2,y0);
            bool paved=category==BuildingCategory.Industrial||category==BuildingCategory.Shop,terrace=category==BuildingCategory.Terraced;BuildingPiece Find(string n)=>pieces.Find(p=>p.Label==n);
            t.expansionGround=Find(paved||scaled&&terrace?"Paving":"Grass");var floor=Find(paved?"Concrete floor":"Wood floor");var wall=Find("Brick wall");var door=Find("Door");var roof=Find("Slate roof");var ground=Find(paved||scaled&&terrace?"Paving":"Grass");var paving=Find("Paving");
            void Add(int x,int y,BuildingPiece p,int rot=0){if(p!=null)t.placements.Add(new BuildingPlacement{x=x,y=y,piece=p,rotation=rot});}
            for(int y=0;y<h;y++)for(int x=0;x<w;x++)Add(x,y,x==t.accessCell.x&&y<y0?paving:ground);
            for(int y=0;y<bh;y++)for(int x=0;x<bw;x++){
                int xx=x+x0,yy=y+y0;Add(xx,yy,floor);Add(xx,yy,roof);
                if(xx==t.entranceCell.x&&yy==t.entranceCell.y)Add(xx,yy,door,sideEntrance?1:0);
                else if(scaled&&terrace&&y==bh-1&&x==bw/2)Add(xx,yy,door);
                else if(y==0||y==bh-1)Add(xx,yy,wall);
                else if(x==0||x==bw-1)Add(xx,yy,wall,1);
            }
            if(!paved){int fy=y0+bh-(scaled&&terrace?3:2);Add(x0+1,fy,Find("Bed"));Add(x0+bw-2,scaled&&terrace?fy-2:fy,Find("Cupboard"));}
            else Add(x0+1,y0+bh-2,Find("Counter"));
            return t;
        }
    }
}
