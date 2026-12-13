using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Aftermath.Prototype;

namespace Aftermath.Buildings.Editor
{
    // A new stock generation lives in its own folder. Existing artwork and
    // authored layouts are never deleted or overwritten during migration.
    internal static class StarterBuildings
    {
        internal const int Version=222;
        const string Flag="Aftermath.StarterBuildings.TownPlanning";
        static string Folder=>BuildingAssetFactory.Templates+"/Town Planning";
        struct Spec{
            public string label;public BuildingCategory category;
            public int w,h,x,y,bw,bh,weight;
            public Spec(string label,BuildingCategory category,int w,int h,int x,int y,int bw,int bh,int weight){
                this.label="Starter "+label;this.category=category;this.w=w;this.h=h;this.x=x;this.y=y;this.bw=bw;this.bh=bh;this.weight=weight;
            }
        }
        static readonly Spec[] Stock={
            new Spec("Terrace Narrow",BuildingCategory.Terraced,4,11,0,0,4,9,14),
            new Spec("Terrace Standard",BuildingCategory.Terraced,5,12,0,0,5,10,18),
            new Spec("Terrace Wide",BuildingCategory.Terraced,6,13,0,0,6,11,14),
            new Spec("Semi",BuildingCategory.SemiDetached,10,18,1,3,7,11,12),
            new Spec("Detached",BuildingCategory.Detached,14,22,3,4,8,12,12),
            new Spec("Bungalow",BuildingCategory.Bungalow,12,17,2,3,8,9,10),
            new Spec("Corner Shop",BuildingCategory.Shop,8,14,0,2,7,9,14),
            new Spec("High Street Shop",BuildingCategory.Shop,6,12,0,1,6,8,18),
            new Spec("Convenience Shop",BuildingCategory.Shop,10,16,1,2,8,11,12),
            new Spec("Repair Garage",BuildingCategory.Industrial,12,18,2,5,8,10,12),
            new Spec("Small Industrial Unit",BuildingCategory.Industrial,16,22,3,5,10,14,14),
            new Spec("Warehouse",BuildingCategory.Industrial,24,28,4,6,15,18,18),
            new Spec("Factory Unit",BuildingCategory.Industrial,30,34,4,6,21,23,14),
            new Spec("Distribution Depot",BuildingCategory.Industrial,36,40,5,8,24,26,10)
        };
        static readonly HashSet<string> OldNames=new HashSet<string>(StringComparer.OrdinalIgnoreCase){
            "Starter Terrace Narrow","Starter Terrace Standard","Starter Terrace Wide","Starter Semi","Starter Detached","Starter Bungalow",
            "Starter Corner Shop","Starter Trade Counter","Starter Convenience Shop","Starter Lockup Unit","Starter Repair Workshop",
            "Starter Light Industrial Unit","Starter Small Depot","Starter Distribution Store","Starter Factory Unit","Starter Warehouse"
        };
        internal static bool Retired(BuildingTemplate t){
            if(t==null||t.formatVersion==Version||AssetDatabase.GetAssetPath(t).StartsWith(Folder+"/",StringComparison.Ordinal))return false;
            string name=(t.displayName??"").Replace(" 3D","").Replace(" (scaled)","").Trim();
            return OldNames.Contains(name);
        }
        internal static void EnsureOnce(){if(EditorPrefs.GetBool(Flag+Application.dataPath,false))return;Create();EditorPrefs.SetBool(Flag+Application.dataPath,true);}
        internal static void Create(){
            BuildingAssetFactory.EnsureStarterPieces();BuildingAssetFactory.EnsureFolder(Folder);
            var pieces=BuildingAssetFactory.Find<BuildingPiece>();
            foreach(var spec in Stock){
                string path=Folder+"/"+spec.label+".asset";
                var existing=AssetDatabase.LoadAssetAtPath<BuildingTemplate>(path);
                if(existing!=null){if(existing.formatVersion!=Version)Debug.LogWarning("Kept conflicting template "+path);continue;}
                if(AssetDatabase.LoadMainAssetAtPath(path)!=null){Debug.LogWarning("Kept conflicting asset "+path);continue;}
                var fresh=Draft(pieces,spec);
                if(!DesignerPlotPacker.IsSpawnable(fresh)){UnityEngine.Object.DestroyImmediate(fresh);throw new InvalidOperationException("Town planning starter is unreachable: "+spec.label);}
                AssetDatabase.CreateAsset(fresh,path);
            }
            AssetDatabase.SaveAssets();
        }
        static BuildingTemplate Draft(List<BuildingPiece> pieces,Spec s){
            bool industrial=s.category==BuildingCategory.Industrial,shop=s.category==BuildingCategory.Shop,terrace=s.category==BuildingCategory.Terraced,paved=industrial||shop;
            var t=ScriptableObject.CreateInstance<BuildingTemplate>();t.formatVersion=Version;t.displayName=s.label;t.category=s.category;
            t.width=s.w;t.height=s.h;t.frontage=Frontage.South;t.placementWeight=s.weight;t.allowSideExpansion=false;t.allowRearExpansion=false;t.extraRearTiles=t.extraSideTiles=0;
            t.accessCell=new Vector2Int(s.x+s.bw/2,0);t.entranceCell=new Vector2Int(t.accessCell.x,s.y);
            BuildingPiece Find(string name){var p=pieces.Find(q=>q.Label==name);if(p==null)throw new InvalidOperationException("Missing starter piece "+name);return p;}
            var grass=Find("Grass");var concrete=Find("Concrete");var paving=Find("Paving");
            var floor=Find(paved?"Concrete floor":"Wood floor");var wall=Find("Brick wall");var door=Find("Door");var roof=Find("Slate roof");
            t.expansionGround=paved?concrete:grass;
            void Add(int x,int y,BuildingPiece p,int turn=0)=>t.placements.Add(new BuildingPlacement{x=x,y=y,piece=p,rotation=turn});
            for(int y=0;y<s.h;y++)for(int x=0;x<s.w;x++){
                // Whole property is authored: terraces have only a two metre
                // rear garden; other houses have front/side/rear grass and path.
                var ground=paved?concrete:grass;
                if(!paved&&y<s.y&&(x==t.accessCell.x||!terrace&&x==0))ground=paving;
                Add(x,y,ground);
            }
            for(int y=0;y<s.bh;y++)for(int x=0;x<s.bw;x++){
                int xx=x+s.x,yy=y+s.y;Add(xx,yy,floor);Add(xx,yy,roof);
                // Front personnel entrance plus rear delivery/garden door.
                // Side service door opens into the industrial side yard.
                if(xx==t.entranceCell.x&&yy==t.entranceCell.y)Add(xx,yy,door);
                else if(y==s.bh-1&&x==s.bw/2)Add(xx,yy,door);
                else if(industrial&&x==s.bw-1&&y==s.bh/2)Add(xx,yy,door,1);
                else if(y==0||y==s.bh-1)Add(xx,yy,wall);
                else if(x==0||x==s.bw-1)Add(xx,yy,wall,1);
            }
            if(paved)Add(s.x+1,s.y+s.bh-2,Find("Counter"));
            else{
                Add(s.x+1,s.y+s.bh-3,Find("Bed"));
                Add(s.x+s.bw-2,s.y+s.bh-5,Find("Cupboard"));
            }
            return t;
        }
    }
}
