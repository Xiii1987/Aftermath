using System;
using System.Collections.Generic;
using Aftermath.Buildings;
using Aftermath.Prototype;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

namespace Aftermath.BuildingWorkshop.Editor
{
    internal static class WorkshopBoundaryModels
    {
        internal struct Part
        {
            public GameObject model;
            public FenceGroup group;
            public Vector2Int a,b; // grid vertices; bollard uses cell (and is not shared)
            public Vector3 position;
            public Vector3 scale;
            public Quaternion rotation;
            public bool post, bollard, blocks;
            public Matrix4x4 Matrix=>Matrix4x4.TRS(position,rotation,scale);
        }
        static Quaternion Basis(bool vertical)=>Quaternion.AngleAxis(vertical?90:0,Vector3.forward)*Quaternion.Euler(-90,0,0);
        static Vector3 Position(Vector2 p)=>new Vector3(p.x,p.y,WorldPlane.TerrainLocalZ);
        internal static string Validate(WorkshopDesign d,IList<BuildingBoundary> list,int width,int depth){
            var rect=BuildingSurfaceMaskCell.GardenRect(width,depth,d.roadFrontage,d.rearGardenMask);
            var shifted=list==null?null:new List<BuildingBoundary>();
            if(list!=null)foreach(var b in list){
                if(b==null){shifted.Add(null);continue;}
                var copy=b.Copy();copy.x-=rect.xMin;copy.y-=rect.yMin;shifted.Add(copy);
            }
            var error=BuildingBoundary.Validate(shifted,rect.width,rect.height);if(error!=null||list==null)return error;
            var ground=d.Snapshot(0);
            foreach(var b in list){
                if(!AssetDatabase.Contains(b.style)||!PrefabUtility.IsPartOfPrefabAsset(b.Model)||
                    (b.kind!=BoundaryKind.Bollard&&b.style.usePosts&&!PrefabUtility.IsPartOfPrefabAsset(b.style.post)))
                    return "Use saved boundary styles and imported prefab assets.";
                if(b.kind==BoundaryKind.Bollard){
                    if(ground.floors.Exists(f=>f!=null&&f.x==b.x&&f.y==b.y))return "Bollards must be outdoors.";
                    continue;
                }
                for(int i=0;i<b.span;i++){
                    var q=b.Start+b.Direction*i;
                    if(ground.walls.Exists(w=>w!=null&&w.x==q.x&&w.y==q.y&&w.vertical==b.vertical))
                        return "Boundary overlaps a building wall. Erase the boundary or wall first.";
                    b.Cells(i,out var a,out var z);
                    if(d.ContainsCell(0,a.x,a.y)&&d.ContainsCell(0,z.x,z.y))return "Boundaries must be outdoors.";
                }
            }
            return null;
        }

        // Identical model poses in preview and baked prefab. Posts are shared at every join.
        internal static IEnumerable<Part> Parts(WorkshopDesign d){
            if(d.boundaries==null)yield break;
            var posts=new HashSet<Vector2Int>();
            foreach(var b in d.boundaries){
                if(b==null||b.Model==null)continue;
                if(b.kind==BoundaryKind.Bollard){
                    yield return new Part{model=b.Model,scale=b.ModelScale,a=b.Start,b=b.Start,bollard=true,
                        position=Position((Vector2)b.Start+Vector2.one*.5f),rotation=Basis(false)*Quaternion.Euler(b.style.modelRotationX,0,0)};
                    continue;
                }
                var rotation=Basis(b.vertical);
                // Reverse the panel around its centre before applying the import correction.
                if(b.kind==BoundaryKind.Fence&&b.flipDirection)
                    rotation*=Quaternion.AngleAxis(180,Vector3.up);
                Vector2 anchor=(Vector2)b.Start+(Vector2)b.Direction*(b.kind==BoundaryKind.Gate?b.style.hingeInset:b.span*.5f);
                if(b.kind==BoundaryKind.Gate&&b.open)rotation*=Quaternion.AngleAxis(b.reverseSwing?90:-90,Vector3.up);
                yield return new Part{model=b.Model,scale=b.ModelScale,a=b.Start,b=b.End,group=b.kind==BoundaryKind.Fence?b.fenceGroup:FenceGroup.None,position=Position(anchor),rotation=rotation*Quaternion.Euler(b.style.modelRotationX,0,0),blocks=b.Blocks};
                // Corner, straight and end posts use the same reusable model.
                foreach(var v in new[]{b.Start,b.End})if(b.style.usePosts&&b.style.post!=null&&posts.Add(v)){
                    // End posts sit against the wall face, not half inside its thickness.
                    var ground=d.Snapshot(0);float inset=0;
                    foreach(var wall in ground.walls)if(wall!=null&&wall.vertical!=b.vertical&&(wall.Start==v||wall.End==v))
                        inset=Mathf.Max(inset,d.Thickness(wall)*.5f+.015f);
                    var point=(Vector2)v+(Vector2)b.Direction*(v==b.Start?inset:-inset);
                    yield return new Part{model=b.style.post,scale=b.style.post.transform.localScale,a=v,b=v,post=true,position=Position(point),rotation=Basis(b.vertical)*Quaternion.Euler(b.style.modelRotationX,0,0)};
                }
            }
        }

        internal static void Bake(WorkshopDesign d,Scene scene,Transform root,WorkshopBuilding meta){
            if(d.boundaries==null||d.boundaries.Count==0)return;
            var group=new GameObject("Boundaries");SceneManager.MoveGameObjectToScene(group,scene);group.transform.SetParent(root,false);
            var records=new List<WorkshopBuilding.BoundaryVisual>();
            foreach(var part in Parts(d)){
                var go=PrefabUtility.InstantiatePrefab(part.model,scene) as GameObject;
                if(go==null)throw new InvalidOperationException("Unable to instantiate boundary "+part.model.name);
                go.transform.SetParent(group.transform,false);
                go.transform.localPosition=part.position;go.transform.localRotation=part.rotation;go.transform.localScale=part.scale;
                foreach(var body in go.GetComponentsInChildren<Rigidbody>(true)){body.useGravity=false;body.isKinematic=true;}
                foreach(var body in go.GetComponentsInChildren<Rigidbody2D>(true))body.simulated=false;
                records.Add(new WorkshopBuilding.BoundaryVisual{a=part.a,b=part.b,post=part.post,bollard=part.bollard,blocks=part.blocks,visual=go});
            }
            meta.boundaryVisuals=records.ToArray();
            meta.bakedBoundaries=d.boundaries.ConvertAll(b=>b.Copy()).ToArray();
        }
        internal static bool Matches(WorkshopDesign d,WorkshopBuilding meta){
            return BuildingBoundary.SameList(d.boundaries,meta.bakedBoundaries);
        }
    }
}
