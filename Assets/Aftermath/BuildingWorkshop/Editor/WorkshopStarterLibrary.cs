using System;
using UnityEditor;
using UnityEngine;
using Aftermath.Buildings;
using Aftermath.Prototype;
namespace Aftermath.BuildingWorkshop.Editor {
 internal static class WorkshopStarterLibrary {
  internal static void Create(){
   int count=0; string folder=WorkshopAssets.Root+"/StarterDesigns"; WorkshopAssets.Folder(folder);
   foreach(string guid in AssetDatabase.FindAssets("t:BuildingTemplate")){
    var t=AssetDatabase.LoadAssetAtPath<BuildingTemplate>(AssetDatabase.GUIDToAssetPath(guid));
    if(t==null||t.formatVersion!=154||!t.displayName.StartsWith("Starter ",StringComparison.Ordinal)||t.frontage!=Frontage.South||!DesignerPlotPacker.IsSpawnable(t)||t.width>40||t.height>40)continue;
    string path=folder+"/"+guid+".asset"; var d=AssetDatabase.LoadAssetAtPath<WorkshopDesign>(path);
    if(d==null){d=ScriptableObject.CreateInstance<WorkshopDesign>();d.buildingName=t.displayName+" 3D";d.width=t.width;d.depth=t.height;WorkshopAssets.Defaults(d);
     var floor=new bool[t.width,t.height];foreach(var p in t.placements)if(p.piece.layer==BuildingLayer.Floor){floor[p.x,p.y]=true;d.floors.Add(new WorkshopFloor{x=p.x,y=p.y,material=d.floor});}
     bool Has(int x,int y)=>x>=0&&y>=0&&x<t.width&&y<t.height&&floor[x,y];
     void Edge(int x,int y,bool vertical,WallFace outside,int cx,int cy){bool door=false;foreach(var p in t.placements)if(p.x==cx&&p.y==cy&&p.piece.layer==BuildingLayer.Structure&&p.piece.isDoor){door=true;break;}
      bool primary=t.entranceCell==new Vector2Int(cx,cy);bool entrance=primary&&(t.category==BuildingCategory.Industrial?vertical&&outside==WallFace.B:!vertical&&outside==WallFace.B);
      var kind=entrance||(door&&!primary&&!vertical)?WallKind.Door:((!vertical||t.category!=BuildingCategory.Terraced)&&(x+y)%3==1?WallKind.Window:WallKind.Solid);
      d.walls.Add(new WorkshopWall{x=x,y=y,vertical=vertical,exterior=true,kind=kind,faceA=outside==WallFace.A?d.brick:d.plaster,faceB=outside==WallFace.B?d.brick:d.plaster,cap=d.cap});
      if(entrance){d.hasEntrance=true;d.entranceX=x;d.entranceY=y;d.entranceVertical=vertical;d.entranceOutside=outside;}}
     for(int y=0;y<t.height;y++)for(int x=0;x<t.width;x++)if(floor[x,y]){if(!Has(x,y-1))Edge(x,y,false,WallFace.B,x,y);if(!Has(x,y+1))Edge(x,y+1,false,WallFace.A,x,y);if(!Has(x-1,y))Edge(x,y,true,WallFace.A,x,y);if(!Has(x+1,y))Edge(x+1,y,true,WallFace.B,x,y);}
     if(!d.hasEntrance){DestroyDraft(d);Debug.LogWarning("No exterior entrance: "+t.name);continue;}AssetDatabase.CreateAsset(d,path);
    }
    if(d.worldTemplate!=null){if(d.worldTemplate==t&&UrbanBuildingVisuals.ValidPrefab(t))count++;continue;}
    if(d.width!=t.width||d.depth!=t.height){Debug.LogWarning("Workshop plot size differs: "+t.name);continue;}
    if(d.lastBakedPrefab==null){d.lastBakedPrefab=WorkshopAssets.Bake(d,false,WorkshopAssets.Root+"/StarterPrefabs");EditorUtility.SetDirty(d);}
    if(t.visualPrefab!=null&&t.visualPrefab.GetComponent<WorkshopBuilding>()==null){Debug.LogWarning("Kept existing custom visual prefab on "+t.name);continue;}
    if(WorkshopWorldLibrary.AdoptStarter(d,t))count++;else Debug.LogWarning("Could not link 3D starter safely: "+t.name);
   }AssetDatabase.SaveAssets();Debug.Log("Aftermath: linked "+count+" 3D starter buildings. Regenerate the World Builder preview.");
  }
  static void DestroyDraft(WorkshopDesign d)=>UnityEngine.Object.DestroyImmediate(d);
 }
}
