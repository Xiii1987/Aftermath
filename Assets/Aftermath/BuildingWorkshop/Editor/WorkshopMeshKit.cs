using System;
using UnityEditor;
using UnityEngine;
namespace Aftermath.BuildingWorkshop.Editor
{
    // Optional standalone sample modules; the editor itself uses the same parametric
    // generator, so there is no need to drag individual wall prefabs into a scene.
    internal static class WorkshopMeshKit
    {
        [MenuItem("Window/Aftermath Utilities/Export Workshop Starter Mesh Kit",false,7)] static void Export(){if(EditorApplication.isPlayingOrWillChangePlaymode)return;var d=ScriptableObject.CreateInstance<WorkshopDesign>();try{WorkshopAssets.Defaults(d);d.width=2;d.depth=2;
            void W(int x,int y,bool v,bool ext=true,WallKind kind=WallKind.Solid)=>d.walls.Add(new WorkshopWall{x=x,y=y,vertical=v,exterior=ext,kind=kind,faceA=ext?d.brick:d.plaster,faceB=d.plaster,cap=d.cap});
            void ExportOne(string name){d.buildingName=name;WorkshopAssets.Bake(d,false,WorkshopAssets.Root+"/StarterMeshKit");d.walls.Clear();d.floors.Clear();}
            W(0,0,false);ExportOne("Exterior wall 1m");W(0,0,false,false);ExportOne("Interior wall 1m");W(0,0,false);W(0,0,true);ExportOne("Exterior corner");W(0,0,false);W(1,0,false);W(1,0,true,false);ExportOne("Wall T junction");W(0,0,false,true,WallKind.Door);ExportOne("Door module");W(0,0,false,true,WallKind.Window);ExportOne("Window module");d.floors.Add(new WorkshopFloor{x=0,y=0,material=d.floor});ExportOne("Floor 1m");
            EditorUtility.DisplayDialog("Workshop starter kit","Seven sample mesh prefabs exported to Assets/Aftermath/BuildingWorkshopData/StarterMeshKit. Each has persistent mesh assets. Use the Workshop to create complete buildings.","OK");
        }catch(Exception ex){Debug.LogException(ex);EditorUtility.DisplayDialog("Workshop starter kit",ex.Message,"OK");}finally{UnityEngine.Object.DestroyImmediate(d);}}
    }
}
