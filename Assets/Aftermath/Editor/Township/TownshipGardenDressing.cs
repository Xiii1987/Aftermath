using System.Collections.Generic;
using UnityEngine;
using Aftermath.Buildings;
using Row=Aftermath.Prototype.Editor.TownshipBake.Row;
using Instance=Aftermath.Prototype.TownshipPayload.GardenProp;

namespace Aftermath.Prototype.Editor
{
    // All distances are in the individual member's frontage frame.
    internal static class TownshipGardenDressing
    {
        internal const float Strip=2;
        internal static Vector2[] Outline(Row row,int member){
            if(row.gardens!=null)foreach(var g in row.gardens)if(g.member==member)return g.outline;
            return null;
        }

        // First outward crossing of the CCW ownership loop. At a step use
        // the nearer edge so a tree never jumps across a gap to another lobe.
        internal static float Rear(Vector2[] loop,float x,float depth){
            float nearest=float.PositiveInfinity;
            if(loop!=null)for(int i=0;i<loop.Length;i++){
                var a=loop[i];var b=loop[(i+1)%loop.Length];
                if(a.x-b.x<.00001f||x>a.x+.0001f||x<b.x-.0001f)continue;
                float y=Mathf.Lerp(a.y,b.y,(a.x-x)/(a.x-b.x));
                if(y>=depth-.001f)nearest=Mathf.Min(nearest,y);
            }
            return float.IsInfinity(nearest)?depth:Mathf.Max(depth,nearest);
        }

        // Break at real vertices so a step in the rear line never turns into
        // a diagonal surface across a neighbour. Identify each segment inside
        // its interval, then evaluate that same line at both ends.
        internal static IEnumerable<Vector4> StripSpans(Vector2[] loop,int x,int depth){
            var cuts=new List<float>{x,x+1};
            foreach(var v in loop)if(v.x>x&&v.x<x+1)cuts.Add(v.x);
            cuts.Sort();
            for(int k=1;k<cuts.Count;k++){
                float l=cuts[k-1],r=cuts[k];
                if(r-l<.00001f)continue;
                float mid=(l+r)*.5f,best=float.PositiveInfinity,left=0,right=0;
                for(int j=0;j<loop.Length;j++){
                    var a=loop[j];var b=loop[(j+1)%loop.Length];
                    if(a.x<=mid||b.x>=mid)continue;
                    float Rise(float u)=>Mathf.Lerp(a.y,b.y,(a.x-u)/(a.x-b.x))-depth;
                    float y=Rise(mid);
                    if(y<-.001f||y>=best)continue;
                    best=y;left=Mathf.Max(0,Rise(l));right=Mathf.Max(0,Rise(r));
                }
                yield return new Vector4(l,r,left,right);
            }
        }

        internal static Vector2 Follow(Vector2 point,float depth,Vector2[] loop){
            point.y+=Rear(loop,point.x,depth)-depth;
            return point;
        }

        // Project solid prefab colliders into the same frame used by the
        // simulation. Keep the actual Unity colliders on the pooled model.
        static List<Rect> Footprints(Instance item){
            var result=new List<Rect>();
            var root=item.prefab.transform;
            var matrix=Matrix4x4.TRS(Vector3.zero,item.rotation,item.scale)*root.worldToLocalMatrix;
            foreach(var c in root.GetComponentsInChildren<Collider>()){
                if(!c.enabled||c.isTrigger)continue;
                Bounds bounds;
                if(c is BoxCollider box)bounds=new Bounds(box.center,box.size);
                else if(c is SphereCollider sphere)bounds=new Bounds(sphere.center,Vector3.one*(2*sphere.radius));
                else if(c is CapsuleCollider capsule){
                    var size=Vector3.one*(2*capsule.radius);
                    size[capsule.direction]=Mathf.Max(capsule.height,2*capsule.radius);
                    bounds=new Bounds(capsule.center,size);
                }else if(c is MeshCollider mesh&&mesh.sharedMesh)bounds=mesh.sharedMesh.bounds;
                else continue;
                var pose=matrix*c.transform.localToWorldMatrix;
                Vector2 lo=pose.MultiplyPoint3x4(bounds.min),hi=lo;
                for(int k=1;k<8;k++){
                    Vector2 v=pose.MultiplyPoint3x4(new Vector3((k&1)==0?bounds.min.x:bounds.max.x,
                        (k&2)==0?bounds.min.y:bounds.max.y,(k&4)==0?bounds.min.z:bounds.max.z));
                    lo=Vector2.Min(lo,v);hi=Vector2.Max(hi,v);
                }
                result.Add(Rect.MinMaxRect(lo.x,lo.y,hi.x,hi.y));
            }
            return result;
        }
        static bool Inside(Rect box,Vector2[] loop,int width,int depth){
            if(loop==null)return box.xMin>=-.001f&&box.yMin>=-.001f&&box.xMax<=width+.001f&&box.yMax<=depth+.001f;
            var inset=Vector2.Min(Vector2.one*.001f,box.size*.25f);
            var lo=box.min+inset;var hi=box.max-inset;
            if(!TownshipPayload.InPolygon(loop,lo)||!TownshipPayload.InPolygon(loop,hi)||
                !TownshipPayload.InPolygon(loop,new Vector2(lo.x,hi.y))||!TownshipPayload.InPolygon(loop,new Vector2(hi.x,lo.y)))return false;
            // Also reject concave notches crossing the footprint between corners.
            for(int i=0;i<loop.Length;i++){
                var a=loop[i];var d=loop[(i+1)%loop.Length]-a;
                float start=0,end=1;
                for(int axis=0;axis<2;axis++){
                    if(Mathf.Abs(d[axis])<.000001f){
                        if(a[axis]<lo[axis]||a[axis]>hi[axis]){end=-1;break;}
                    }else{
                        float u=(lo[axis]-a[axis])/d[axis],v=(hi[axis]-a[axis])/d[axis];
                        start=Mathf.Max(start,Mathf.Min(u,v));end=Mathf.Min(end,Mathf.Max(u,v));
                    }
                }
                if(start<end)return false;
            }
            return true;
        }

        internal static Instance[] Resolve(Row row,int seed,int rowId){
            var output=new List<Instance>();int offset=row.gap;
            for(int m=0;m<row.count;m++){
                var t=row.At(m);int width=Row.WidthOf(t),depth=Row.DepthOf(t),left=offset;
                offset+=width;
                if(t.outdoorProps==null||t.outdoorProps.Count==0)continue;
                bool mirror=row.pair&&((m%2==1)^row.firstMirrored);
                var loop=Outline(row,m);
                Vector2Int Cell(int x,int y){
                    var q=UrbanSurfaceConnections.NormalCell(t,x,y);
                    if(mirror)q.x=width-1-q.x;
                    return q;
                }
                var obstacles=new List<Rect>();
                var occupied=new List<Rect>();
                void Block(Vector2Int q)=>obstacles.Add(new Rect(q.x,q.y,1,1));
                Block(Cell(t.accessCell.x,t.accessCell.y));
                foreach(var p in t.placements)if(p!=null&&p.piece&&
                    (p.piece.layer==BuildingLayer.Floor||p.piece.layer==BuildingLayer.Structure||p.piece.blocksMovement))
                    Block(Cell(p.x,p.y));
                if(t.boundaries!=null)foreach(var fence in t.boundaries)if(fence!=null&&fence.kind==BoundaryKind.Gate)
                    for(int i=0;i<fence.span;i++){
                        fence.Cells(i,out var a,out var b);Block(Cell(a.x,a.y));Block(Cell(b.x,b.y));
                    }
                var plot=new UrbanPlot{right=Vector2Int.right,away=Vector2Int.up,mirrored=mirror};
                UrbanBuildingVisuals.Pose(plot,t,out _,out var frame,out var reflection);
                // Fixed objects get first use of their authored positions.
                for(int pass=0;pass<2;pass++)for(int i=0;i<t.outdoorProps.Count;i++){
                    var p=t.outdoorProps[i];
                    if(p==null||!p.prefab||!t.ContainsGarden(p.cell.x,p.cell.y))continue;
                    bool follow=p.placement==OutdoorProp.Placement.FollowRearBoundary;
                    if(follow!=(pass==1))continue;
                    var original=(Vector2)Cell(p.cell.x,p.cell.y)+Vector2.one*.5f;
                    original+=(Vector2)(frame*Vector3.Scale(reflection,new Vector3(p.offset.x,p.offset.y,0)));
                    var point=follow?Follow(original,depth,loop)-Vector2.up*(t.rearGardenMask?2:0):original;
                    int key=unchecked(((seed*397^rowId)*397^m)*397^i);
                    float yaw=p.randomYaw?(float)(new System.Random(key).NextDouble()*360):0;
                    var rot=p.Orientation(yaw);
                    // Move the reflection through the local rotation, keeping
                    // the same handedness as the mirrored building.
                    if(mirror)rot=Quaternion.LookRotation(Vector3.Scale(reflection,rot*Vector3.forward),
                        Vector3.Scale(reflection,rot*Vector3.up));
                    var instance=new Instance{prefab=p.prefab,rotation=frame*rot,
                        scale=Vector3.Scale(p.prefab.transform.localScale,mirror?new Vector3(-1,1,1):Vector3.one)};
                    var shapes=Footprints(instance);
                    bool solid=shapes.Count>0;
                    if(!solid)shapes.Add(new Rect(-.05f,-.05f,.1f,.1f));
                    bool Legal(Vector2 at){
                        if(loop!=null&&!TownshipPayload.InPolygon(loop,at))return false;
                        foreach(var shape in shapes){
                            var target=new Rect(at+shape.min,shape.size);
                            if(occupied.Exists(o=>o.Overlaps(target)))return false;
                            var from=original+shape.min;
                            var path=Rect.MinMaxRect(Mathf.Min(from.x,target.xMin),Mathf.Min(from.y,target.yMin),
                                Mathf.Max(from.x+shape.width,target.xMax),Mathf.Max(from.y+shape.height,target.yMax));
                            if(!Inside(target,loop,width,depth)||obstacles.Exists(o=>o.Overlaps(path)))return false;
                        }
                        return true;
                    }
                    if(!Legal(point)){
                        if(point==original||!Legal(original))continue;
                        point=original;
                    }
                    instance.position=point+Vector2.right*left;
                    var cells=new HashSet<Vector2Int>();
                    Vector2 World(Vector2 v)=>row.origin+row.right*(left+v.x)+row.Away*v.y;
                    foreach(var shape in shapes){
                        var box=new Rect(point+shape.min,shape.size);occupied.Add(box);
                        if(!solid)continue;
                        var centre=World(box.center);float radius=box.size.magnitude*.5f;
                        var lo=Vector2Int.FloorToInt(centre-Vector2.one*radius);
                        var hi=Vector2Int.FloorToInt(centre+Vector2.one*radius);
                        cells.Add(Vector2Int.FloorToInt(centre));
                        for(int y=lo.y;y<=hi.y;y++)for(int x=lo.x;x<=hi.x;x++){
                            var d=new Vector2(x+.5f,y+.5f)-centre;
                            if(Mathf.Abs(Vector2.Dot(d,row.right))<=box.width*.5f&&Mathf.Abs(Vector2.Dot(d,row.Away))<=box.height*.5f)
                                cells.Add(new Vector2Int(x,y));
                        }
                    }
                    instance.blocked=new List<Vector2Int>(cells).ToArray();output.Add(instance);
                }
            }
            return output.Count>0?output.ToArray():null;
        }
    }
}
