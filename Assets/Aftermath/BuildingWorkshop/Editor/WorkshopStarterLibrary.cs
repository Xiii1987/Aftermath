using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Aftermath.Buildings;
using Aftermath.Buildings.Editor;
using Aftermath.Prototype;
using Object=UnityEngine.Object;

namespace Aftermath.BuildingWorkshop.Editor
{
    internal static class WorkshopStarterLibrary
    {
        internal const string PlanningFolder=WorkshopAssets.Root+"/StarterDesigns/Town Planning";
        static string NamedFile(BuildingTemplate t)=>BuildingAssetFactory.SafeName(t.name.Replace('_',' '));
        static bool Eligible(BuildingTemplate t)=>t!=null&&t.formatVersion==StarterBuildings.Version&&t.displayName.StartsWith("Starter ",StringComparison.Ordinal)&&t.frontage==Frontage.South&&t.width<=40&&t.height<=40;
        internal static BuildingTemplate FindTemplateForName(string name)
        {
            foreach(var guid in AssetDatabase.FindAssets("t:BuildingTemplate")){
                var t=AssetDatabase.LoadAssetAtPath<BuildingTemplate>(AssetDatabase.GUIDToAssetPath(guid));
                if(Eligible(t)&&NamedFile(t)==name)return t;
            }return null;
        }
        static bool House(BuildingCategory c)=>c!=BuildingCategory.Shop&&c!=BuildingCategory.Industrial&&c!=BuildingCategory.Other;

        static void SetMaterials(WorkshopDesign d,BuildingTemplate t)
        {
            if(House(t.category)){
                // Keep the residential/commercial distinction with the roof toggle on too.
                if(d.roofMaterial==null)d.roofMaterial=WorkshopAssets.MaterialAsset("Residential terracotta roof",new Color(.43f,.24f,.19f));
                return;
            }
            // Separate material assets: never recolour the shared residential brick.
            var brick=WorkshopAssets.MaterialAsset("Commercial grey exterior",new Color(.45f,.47f,.48f));
            var plaster=WorkshopAssets.MaterialAsset("Commercial grey interior",new Color(.67f,.68f,.69f));
            var cap=WorkshopAssets.MaterialAsset("Commercial grey cap",new Color(.36f,.37f,.38f));
            var floor=WorkshopAssets.MaterialAsset("Commercial grey floor",new Color(.57f,.58f,.59f));
            var frame=WorkshopAssets.MaterialAsset("Commercial grey frame",new Color(.78f,.79f,.80f));
            var door=WorkshopAssets.MaterialAsset("Commercial grey door",new Color(.30f,.31f,.32f));
            var glass=WorkshopAssets.MaterialAsset("Commercial grey glass",new Color(.52f,.56f,.58f));
            // Replace only materials that came from the design's default palette.
            foreach(var w in d.walls){
                if(w.faceA==d.brick)w.faceA=brick;else if(w.faceA==d.plaster)w.faceA=plaster;
                if(w.faceB==d.brick)w.faceB=brick;else if(w.faceB==d.plaster)w.faceB=plaster;
                if(w.cap==d.cap)w.cap=cap;
            }
            foreach(var f in d.floors)if(f.material==d.floor)f.material=floor;
            d.brick=brick;d.plaster=plaster;d.cap=cap;d.floor=floor;d.frame=frame;d.door=door;d.glass=glass;
            d.roofMaterial=WorkshopAssets.MaterialAsset("Commercial grey roof",new Color(.40f,.41f,.42f));
            if(d.paintPalette==null)d.paintPalette=new List<Material>();
            foreach(var m in new[]{brick,plaster,cap,floor,frame,door,glass,d.roofMaterial})if(!d.paintPalette.Contains(m))d.paintPalette.Add(m);
        }

        static WorkshopDesign Draft(BuildingTemplate t)
        {
            var d=ScriptableObject.CreateInstance<WorkshopDesign>();
            d.buildingName=t.displayName+" 3D";d.width=t.width;d.depth=t.height;WorkshopAssets.Defaults(d);
            if(t.category==BuildingCategory.Industrial){d.wallHeight=t.width>=24?4.5f:3.5f;d.doorHeight=2.4f;d.doorWidth=.9f;}
            SetMaterials(d,t);
            var floor=new bool[t.width,t.height];
            var doors=new Dictionary<Vector2Int,BuildingPlacement>();
            foreach(var p in t.placements){
                if(p.piece.layer==BuildingLayer.Floor){floor[p.x,p.y]=true;d.floors.Add(new WorkshopFloor{x=p.x,y=p.y,material=d.floor});}
                if(p.piece.layer==BuildingLayer.Structure&&p.piece.isDoor)doors[new Vector2Int(p.x,p.y)]=p;
            }
            bool Has(int x,int y)=>x>=0&&y>=0&&x<t.width&&y<t.height&&floor[x,y];
            void Edge(int x,int y,bool vertical,WallFace outside,int cx,int cy){
                var cell=new Vector2Int(cx,cy);bool primary=t.entranceCell==cell;
                bool hasDoor=doors.TryGetValue(cell,out var placement);
                // Imported logical door rotation distinguishes front-facing
                // compact units from the old warehouse's side-facing entrance.
                bool entrance=primary&&hasDoor&&((placement.rotation&1)==1?vertical&&outside==WallFace.B:!vertical&&outside==WallFace.B);
                bool secondary=hasDoor&&!primary&&((placement.rotation&1)==1?vertical:!vertical);
                bool party=vertical&&(x==0||x==t.width)&&!entrance&&!secondary;
                bool allowWindow=!party&&(!vertical||t.category!=BuildingCategory.Terraced)&&(t.category!=BuildingCategory.Industrial||(x+y)%2==0);
                var kind=entrance||secondary?WallKind.Door:allowWindow&&(x+y)%3==1?WallKind.Window:WallKind.Solid;
                d.walls.Add(new WorkshopWall{x=x,y=y,vertical=vertical,exterior=true,partyWall=party,kind=kind,faceA=outside==WallFace.A?d.brick:d.plaster,faceB=outside==WallFace.B?d.brick:d.plaster,cap=d.cap});
                if(entrance){d.hasEntrance=true;d.entranceX=x;d.entranceY=y;d.entranceVertical=vertical;d.entranceOutside=outside;}
            }
            for(int y=0;y<t.height;y++)for(int x=0;x<t.width;x++)if(floor[x,y]){
                if(!Has(x,y-1))Edge(x,y,false,WallFace.B,x,y);
                if(!Has(x,y+1))Edge(x,y+1,false,WallFace.A,x,y);
                if(!Has(x-1,y))Edge(x,y,true,WallFace.A,x,y);
                if(!Has(x+1,y))Edge(x+1,y,true,WallFace.B,x,y);
            }
            if(!d.hasEntrance){Object.DestroyImmediate(d);throw new InvalidOperationException("No exterior entrance: "+t.name);}
            return d;
        }
        static bool Current(WorkshopDesign d)
        {
            var meta=d.lastBakedPrefab==null?null:d.lastBakedPrefab.GetComponent<WorkshopBuilding>();
            return meta!=null&&meta.geometryVersion==WorkshopGeometry.GeometryVersion;
        }

        internal static void Create()
        {
            int count=0,rebaked=0;string folder=PlanningFolder;WorkshopAssets.Folder(folder);
            var guids=AssetDatabase.FindAssets("t:BuildingTemplate");Array.Sort(guids,StringComparer.Ordinal);
            foreach(string guid in guids){
                var t=AssetDatabase.LoadAssetAtPath<BuildingTemplate>(AssetDatabase.GUIDToAssetPath(guid));
                if(!Eligible(t)||!DesignerPlotPacker.IsSpawnable(t))continue;
                if(t.visualPrefab!=null&&t.visualPrefab.GetComponent<WorkshopBuilding>()==null){Debug.LogWarning("Kept existing custom visual prefab on "+t.name);continue;}
                string path=folder+"/"+NamedFile(t)+".asset",legacyPath=folder+"/"+guid+".asset";
                var d=AssetDatabase.LoadAssetAtPath<WorkshopDesign>(path);
                if(d==null&&AssetDatabase.LoadAssetAtPath<WorkshopDesign>(legacyPath)!=null){
                    string err=AssetDatabase.MoveAsset(legacyPath,path);if(!string.IsNullOrEmpty(err)){Debug.LogWarning(err);continue;}
                    d=AssetDatabase.LoadAssetAtPath<WorkshopDesign>(path);
                }
                try{
                    if(d==null){
                        if(AssetDatabase.LoadMainAssetAtPath(path)!=null)throw new InvalidOperationException("Name already occupied: "+path);
                        d=Draft(t);AssetDatabase.CreateAsset(d,path);
                    }
                    if(d.width!=t.width||d.depth!=t.height||(d.worldTemplate!=null&&d.worldTemplate!=t)){
                        Debug.LogWarning("Kept conflicting or resized Workshop design: "+d.name);continue;
                    }
                    bool rebuilt=!Current(d);
                    if(rebuilt){
                        bool preserve=WorkshopWorldLibrary.ImportedLayoutUnchanged(d);
                        Undo.RecordObject(d,"Upgrade starter geometry");
                        SetMaterials(d,t);
                        foreach(var w in d.walls){
                            if(w==null||!w.exterior||!w.vertical||w.kind==WallKind.Door)continue;
                            if(w.x==0||w.x==d.width){w.partyWall=true;w.kind=WallKind.Solid;w.insertPrefab=null;}
                            else if(t.category==BuildingCategory.Terraced&&w.kind==WallKind.Window){w.kind=WallKind.Solid;w.insertPrefab=null;}
                        }
                        // Window-to-solid and party-wall visual changes do not alter the
                        // legacy blocked cells. Retain the original layout when unchanged.
                        if(preserve)WorkshopWorldLibrary.RebaseImportedGeometry(d);
                        var prefab=WorkshopAssets.Bake(d,false,WorkshopAssets.Root+"/StarterPrefabs/Town Planning");
                        d.lastBakedPrefab=prefab;EditorUtility.SetDirty(d);rebaked++;
                    }
                    if(d.worldTemplate==null){
                        if(!WorkshopWorldLibrary.AdoptStarter(d,t))throw new InvalidOperationException("Could not safely link starter "+t.name);
                    }else{
                        d.placementWeight=t.placementWeight;
                        // Do not let an old saved design weight undo the starter weight upgrade.
                        if(rebuilt||t.visualPrefab!=d.lastBakedPrefab)WorkshopWorldLibrary.Publish(d);
                        EditorUtility.SetDirty(d);
                    }
                    count++;
                }catch(Exception ex){Debug.LogWarning("Aftermath starter "+t.name+": "+ex.Message);}
            }
            AssetDatabase.SaveAssets();
            Debug.Log("Aftermath: "+count+" named 3D starter designs linked; "+rebaked+" baked or upgraded. Regenerate the World Builder preview.");
        }
    }
}
