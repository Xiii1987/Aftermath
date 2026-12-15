using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace Aftermath.BuildingWorkshop.Editor
{
    internal static class WorkshopGeometry
    {
        internal enum Surface { Shell, Frame, Insert }
        internal struct Pick { public Surface surface; public WorkshopWall wall; public WorkshopFloor floor; public WorkshopPlotItem ground,prop; public WorkshopAnchor anchor; public WallFace face; public bool cap; }
        internal sealed class Part : IDisposable
        {
            internal string name; internal Mesh mesh; internal Material[] materials; internal Matrix4x4 matrix=Matrix4x4.identity;
            public void Dispose(){if(mesh!=null)Object.DestroyImmediate(mesh);mesh=null;}
        }
        internal sealed class Result : IDisposable
        {
            internal Part shell,ground; internal readonly List<Part> inserts=new List<Part>();
            internal readonly List<Custom> customs=new List<Custom>();
            internal readonly List<Triangle> picks=new List<Triangle>();
            public void Dispose(){shell?.Dispose();ground?.Dispose();foreach(var p in inserts)p.Dispose();}
            internal bool Raycast(Ray ray,out Pick pick)=>Raycast(ray,out pick,out _);
            internal bool Raycast(Ray ray,out Pick pick,out float best){best=float.PositiveInfinity;pick=default;bool hit=false;foreach(var t in picks){if(t.Hit(ray,out float d)&&d<best){best=d;pick=t.pick;hit=true;}}if(hit&&pick.wall!=null&&pick.surface!=Surface.Shell)pick.face=Vector3.Dot(ray.direction,Normal(pick.wall))<0?WallFace.A:WallFace.B;return hit;}
        }
        internal struct Custom {internal GameObject prefab; internal Vector3 position; internal Quaternion rotation; internal string name; internal float depthScale;internal WorkshopWall wall;
            internal Matrix4x4 Matrix=>Matrix4x4.TRS(position,rotation,new Vector3(1,1,depthScale))*Matrix4x4.Rotate(Quaternion.Euler(wall.openingRotation))*Matrix4x4.Scale(prefab.transform.localScale);
        }
        internal struct Triangle
        {
            internal Vector3 a,b,c; internal Pick pick;
            internal bool Hit(Ray ray,out float d){d=0;var e=b-a;var f=c-a;var p=Vector3.Cross(ray.direction,f);float det=Vector3.Dot(e,p);if(Mathf.Abs(det)<1e-7f)return false;var s=ray.origin-a;float u=Vector3.Dot(s,p)/det;if(u<0||u>1)return false;var q=Vector3.Cross(s,e);float v=Vector3.Dot(ray.direction,q)/det;if(v<0||u+v>1)return false;d=Vector3.Dot(f,q)/det;return d>0;}
        }
        sealed class Builder
        {
            readonly List<Vector3> vertices=new List<Vector3>(),normals=new List<Vector3>(); readonly List<Vector2> uv=new List<Vector2>();
            readonly List<Material> materials=new List<Material>(); readonly List<List<int>> indices=new List<List<int>>();
            readonly List<Triangle> picks; readonly Material fallback;
            internal Builder(Material fallback,List<Triangle> picks=null){this.fallback=fallback;this.picks=picks;}
            internal void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Vector3 normal,Material material,Pick pick,Func<Vector3,Vector2> map)
            {
                if(Vector3.Cross(b-a,c-a).sqrMagnitude<1e-12f)return;
                if(Vector3.Dot(Vector3.Cross(b-a,c-a),normal)<0){var t=b;b=d;d=t;}
                material=material!=null?material:fallback;int sub=materials.IndexOf(material);if(sub<0){sub=materials.Count;materials.Add(material);indices.Add(new List<int>());}
                int i=vertices.Count;foreach(var p in new[]{a,b,c,d}){vertices.Add(p);normals.Add(normal);var tex=map(p);if(pick.wall!=null&&pick.surface==Surface.Shell&&!pick.cap){var scale=pick.wall.uvScale==Vector2.zero?Vector2.one:pick.wall.uvScale;tex=Vector2.Scale(tex,scale)+pick.wall.uvOffset;}uv.Add(tex);}
                indices[sub].AddRange(new[]{i,i+1,i+2,i,i+2,i+3});
                if(picks!=null){picks.Add(new Triangle{a=a,b=b,c=c,pick=pick});picks.Add(new Triangle{a=a,b=c,c=d,pick=pick});}
            }
            internal Part Finish(string name){var m=new Mesh{name=name,indexFormat=vertices.Count>65535?IndexFormat.UInt32:IndexFormat.UInt16};m.SetVertices(vertices);m.SetNormals(normals);m.SetUVs(0,uv);m.subMeshCount=indices.Count;for(int i=0;i<indices.Count;i++)m.SetTriangles(indices[i],i,false);m.RecalculateBounds();if(vertices.Count>0)m.RecalculateTangents();return new Part{name=name,mesh=m,materials=materials.ToArray()};}
        }
        internal static Vector3 Direction(WorkshopWall w)=>w.vertical?Vector3.up:Vector3.right;
        internal static Vector3 Normal(WorkshopWall w)=>w.vertical?Vector3.left:Vector3.up;
        internal static Vector3 Point(WorkshopWall w,float t,float side,float height)=>new Vector3(w.x,w.y,0)+Direction(w)*t+Normal(w)*side+Vector3.back*height;
        internal static Quaternion Orientation(WorkshopWall w,WallFace face)=>Quaternion.LookRotation(Normal(w)*(face==WallFace.A?1:-1),Vector3.back);
        // The logical wall remains on its authored grid edge. Only the geometry
        // is remapped: a shared plot boundary has one half-wall on either side.
        // Use a continuous monotonic map, not clipping, to preserve jambs,
        // junctions, UVs, floor seams and non-degenerate triangles.
        internal const int GeometryVersion=2;
        internal const float BoundaryClearance=.002f;
        internal readonly struct BoundaryFit
        {
            readonly float width,depth,half;
            internal BoundaryFit(WorkshopDesign d):this(d,d.walls){}
            internal BoundaryFit(WorkshopDesign d,List<WorkshopWall> walls){
                width=d.width;depth=d.depth;half=.02f;
                foreach(var w in walls)if(w!=null)half=Mathf.Max(half,d.Thickness(w)*.5f);
            }
            float Axis(float p,float extent){
                float scale=(half-BoundaryClearance)/(2*half);
                if(p<half)return BoundaryClearance+(p+half)*scale;
                if(p>extent-half)return extent-BoundaryClearance+(p-extent-half)*scale;
                return p;
            }
            internal Vector3 Map(Vector3 p)=>new Vector3(Axis(p.x,width),Axis(p.y,depth),p.z);
            internal float InsertDepthScale(Vector3 p,Vector3 normal){
                bool boundary=Mathf.Abs(normal.x)>.5f?(p.x<half||p.x>width-half):(p.y<half||p.y>depth-half);
                return boundary?(half-BoundaryClearance)/(2*half):1;
            }
        }
        internal static Vector3 FittedPoint(WorkshopDesign d,WorkshopWall w,float t,float side,float height)=>new BoundaryFit(d).Map(Point(w,t,side,height));
        internal static Vector3 AnchorPosition(WorkshopDesign d,WorkshopWall w,WallFace face,float along,float height)=>FittedPoint(d,w,Mathf.Clamp01(along),(face==WallFace.A?1:-1)*(d.Thickness(w)*.5f+.003f),Mathf.Clamp(height,0,d.wallHeight));
        static void FitPart(Part part,BoundaryFit fit){
            var old=part.matrix;var position=fit.Map(old.GetColumn(3));var rot=old.rotation;
            var next=Matrix4x4.TRS(position,rot,Vector3.one);var inverse=next.inverse;
            var vertices=part.mesh.vertices;
            for(int i=0;i<vertices.Length;i++)vertices[i]=inverse.MultiplyPoint3x4(fit.Map(old.MultiplyPoint3x4(vertices[i])));
            part.mesh.vertices=vertices;
            part.mesh.RecalculateBounds();if(vertices.Length>0){part.mesh.RecalculateNormals();part.mesh.RecalculateTangents();}
            part.matrix=next;
        }
        static Material Face(WorkshopDesign d,WorkshopWall w,WallFace face){var m=face==WallFace.A?w.faceA:w.faceB;return m!=null?m:d.plaster;}
        static Material Cap(WorkshopDesign d,WorkshopWall w)=>d.cap;
        static Pick P(WorkshopWall w,WallFace face,bool cap=false)=>new Pick{wall=w,face=face,cap=cap};
        static Vector2 HorizontalUV(Vector3 p)=>new Vector2(p.x,p.y);
        static Vector2 WallUV(WorkshopWall w,Vector3 p)=>new Vector2(Vector3.Dot(p,Direction(w)),-p.z/WorkshopDesign.StandardStoreyHeight);
        // A wall strip: face A is left of the canonical direction; both faces have
        // continuous metre-based UVs. End faces can be omitted against a junction.
        static void Strip(Builder b,WorkshopWall w,float t0,float t1,float half,float h0,float h1,Material a,Material other,Material cap,bool start,bool end,bool bottom,bool top,Pick? surfacePick=null)
        {
            if(t1-t0<.0001f||h1-h0<.0001f)return;
            Vector3 p(float t,float s,float h)=>Point(w,t,s,h);var n=Normal(w);var dir=Direction(w);Func<Vector3,Vector2> uv=q=>WallUV(w,q);Pick SurfacePick(WallFace f,bool capFace=false)=>surfacePick??P(w,f,capFace);
            b.Quad(p(t0,half,h0),p(t1,half,h0),p(t1,half,h1),p(t0,half,h1),n,a,SurfacePick(WallFace.A),uv);
            b.Quad(p(t0,-half,h0),p(t1,-half,h0),p(t1,-half,h1),p(t0,-half,h1),-n,other,SurfacePick(WallFace.B),uv);
            if(start)b.Quad(p(t0,-half,h0),p(t0,half,h0),p(t0,half,h1),p(t0,-half,h1),-dir,cap,SurfacePick(WallFace.A,true),q=>new Vector2(Vector3.Dot(q,n),-q.z));
            if(end)b.Quad(p(t1,-half,h0),p(t1,half,h0),p(t1,half,h1),p(t1,-half,h1),dir,cap,SurfacePick(WallFace.A,true),q=>new Vector2(Vector3.Dot(q,n),-q.z));
            if(top)b.Quad(p(t0,-half,h1),p(t1,-half,h1),p(t1,half,h1),p(t0,half,h1),Vector3.back,cap,SurfacePick(WallFace.A,true),HorizontalUV);
            if(bottom)b.Quad(p(t0,-half,h0),p(t1,-half,h0),p(t1,half,h0),p(t0,half,h0),Vector3.forward,cap,SurfacePick(WallFace.A,true),HorizontalUV);
        }
        sealed class Node {internal readonly List<WorkshopWall> edges=new List<WorkshopWall>();internal float half;}
        static bool StraightJoin(WorkshopDesign d,Vector2Int pos,Node n){
            if(n.edges.Count!=2)return false;
            var a=n.edges[0];var b=n.edges[1];
            return a.vertical==b.vertical&&(a.Start==pos)!=(b.Start==pos)&&Mathf.Approximately(d.Thickness(a),d.Thickness(b));
        }
        // Junction is a single square core, with only the uncovered side intervals
        // emitted. This avoids coplanar faces and holes when thicknesses differ.
        static void Junction(Builder b,WorkshopDesign d,Vector2Int pos,Node node)
        {
            if(node.edges.Count<2||StraightJoin(d,pos,node))return;float h=node.half,H=d.wallHeight;var c=new Vector3(pos.x,pos.y,0);Vector3 Q(float x,float y,float z)=>c+new Vector3(x,y,-z);
            var first=node.edges[0];var cap=Cap(d,first);
            b.Quad(Q(-h,-h,H),Q(h,-h,H),Q(h,h,H),Q(-h,h,H),Vector3.back,cap,P(first,WallFace.A,true),HorizontalUV);
            b.Quad(Q(-h,-h,0),Q(h,-h,0),Q(h,h,0),Q(-h,h,0),Vector3.forward,cap,P(first,WallFace.A,true),HorizontalUV);
            foreach(var dir in new[]{Vector3.right,Vector3.up,Vector3.left,Vector3.down}){
                WorkshopWall attached=null;foreach(var w in node.edges){var v=Direction(w)*(w.Start==pos?1:-1);if(v==dir){attached=w;break;}}
                var tangent=new Vector3(-dir.y,dir.x,0);float inner=attached==null?0:d.Thickness(attached)*.5f;
                // Prefer an adjoining wall parallel to this face for consistent brick/plaster.
                WorkshopWall source=null;foreach(var w in node.edges)if(Mathf.Abs(Vector3.Dot(Normal(w),dir))>.9f){source=w;break;}
                source=source??attached??first;WallFace face=Vector3.Dot(Normal(source),dir)>=0?WallFace.A:WallFace.B;
                Material mat=attached!=null?Cap(d,attached):Face(d,source,face);
                void Side(float lo,float hi){if(hi-lo<.0001f)return;Vector3 At(float t,float z)=>c+dir*h+tangent*t+Vector3.back*z;b.Quad(At(lo,0),At(hi,0),At(hi,H),At(lo,H),dir,mat,P(source,face,attached!=null),q=>WallUV(source,q));}
                if(attached==null)Side(-h,h);else{Side(-h,-inner);Side(inner,h);}
            }
        }
        internal static void Opening(WorkshopDesign d,WorkshopWall w,float start,float end,out float l,out float r,out float low,out float high){float span=d.Span(w),mid=span*.5f;float width=w.openingWidth>0?w.openingWidth:w.kind==WallKind.Door?d.doorWidth:d.windowWidth;width=Mathf.Clamp(width,.1f,Mathf.Max(.1f,2*Mathf.Min(mid-start,end-mid)));l=mid-width*.5f;r=mid+width*.5f;low=w.kind==WallKind.Door?0:Mathf.Clamp((w.openingWidth>0||w.openingHeight>0)&&w.openingSill>=0?w.openingSill:d.windowSill,0,d.wallHeight-.15f);high=Mathf.Clamp(low+(w.openingHeight>0?w.openingHeight:w.kind==WallKind.Door?d.doorHeight:d.windowHeight),low+.1f,d.wallHeight-.05f);}
        internal static Result Build(WorkshopDesign d,Material fallback,Func<WorkshopPlotItem,Material> groundPreview=null)
        {
            var result=new Result();try{
            var b=new Builder(fallback,result.picks);var nodes=new Dictionary<Vector2Int,Node>();
            void Add(Vector2Int p,WorkshopWall w){if(!nodes.TryGetValue(p,out var n)){n=new Node();nodes.Add(p,n);}n.edges.Add(w);n.half=Mathf.Max(n.half,d.Thickness(w)*.5f);}
            Vector2Int End(WorkshopWall w)=>w.Start+(w.vertical?Vector2Int.up:Vector2Int.right)*d.Span(w);
            foreach(var w in d.walls){if(w.openingOffset>0)continue;Add(w.Start,w);Add(End(w),w);}
            if(d.RenderFloor)foreach(var f in d.floors){float x=f.x,y=f.y;const float z=.001f;b.Quad(new Vector3(x,y,z),new Vector3(x+1,y,z),new Vector3(x+1,y+1,z),new Vector3(x,y+1,z),Vector3.back,f.material!=null?f.material:d.floor,new Pick{floor=f},HorizontalUV);}
            foreach(var kv in nodes)Junction(b,d,kv.Key,kv.Value);
            foreach(var w in d.walls){if(w.openingOffset>0)continue;var n0=nodes[w.Start];var n1=nodes[End(w)];bool open0=n0.edges.Count==1,open1=n1.edges.Count==1;float s=open0||StraightJoin(d,w.Start,n0)?0:n0.half,e=open1||StraightJoin(d,End(w),n1)?d.Span(w):d.Span(w)-n1.half;float h=d.Thickness(w)*.5f,H=d.wallHeight;var a=Face(d,w,WallFace.A);var other=Face(d,w,WallFace.B);var cap=Cap(d,w);
                if(w.kind==WallKind.Solid){Strip(b,w,s,e,h,0,H,a,other,cap,open0,open1,true,true);continue;}
                Opening(d,w,s,e,out float l,out float r,out float low,out float high);
                // jambs are continuous; sill/lintel only emit faces facing the opening.
                Strip(b,w,s,l,h,0,H,a,other,cap,open0,false,true,true);
                Strip(b,w,r,e,h,0,H,a,other,cap,false,open1,true,true);
                Strip(b,w,l,r,h,0,low,a,other,cap,false,false,true,true);
                Strip(b,w,l,r,h,high,H,a,other,cap,false,false,true,true);
                // jamb reveals, just the open vertical interval.
                foreach(float t in new[]{l,r}){
                    bool isLeftJamb=t==l;var node=isLeftJamb?n0:n1;var pos=isLeftJamb?w.Start:End(w);
                    if((isLeftJamb?Mathf.Abs(l-s):Mathf.Abs(r-e))<.0001f&&(isLeftJamb?open0:open1))continue;
                    if((isLeftJamb?Mathf.Abs(l):Mathf.Abs(r-d.Span(w)))<.0001f&&StraightJoin(d,pos,node)){
                        var neighbor=node.edges[0]==w?node.edges[1]:node.edges[0];
                        if(neighbor.kind!=WallKind.Solid){
                            Opening(d,neighbor,0,d.Span(neighbor),out float nl,out float nr,out float nlow,out float nhigh);
                            if((neighbor.Start==pos?nl<.0001f:nr>d.Span(neighbor)-.0001f)&&Mathf.Abs(low-nlow)<.0001f&&Mathf.Abs(high-nhigh)<.0001f)continue;
                        }
                    }
                    var dir=Direction(w)*(t==l?1:-1);b.Quad(Point(w,t,-h,low),Point(w,t,h,low),Point(w,t,h,high),Point(w,t,-h,high),dir,cap,P(w,WallFace.A,true),q=>new Vector2(Vector3.Dot(q,Normal(w)),-q.z));}
                string label=w.kind+"_"+w.x+"_"+w.y+(w.vertical?"_V":"_H");
                if(w.insertPrefab!=null){result.customs.Add(new Custom{prefab=w.insertPrefab,wall=w,name=label,position=Point(w,d.Span(w)*.5f,0,low),rotation=Orientation(w,WallFace.A)});continue;}
                float frame=Mathf.Min(.045f,(r-l)*.18f);float depth=Mathf.Min(h,.055f);
                // Default frame is part of the static shell. Its own cap/side material is uniform.
                var frameMat=w.openingFrameMaterial!=null?w.openingFrameMaterial:d.frame;
                void Frame(float x0,float x1,float y0,float y1)=>Strip(b,w,x0,x1,depth,y0,y1,frameMat,frameMat,frameMat,true,true,true,true,new Pick{wall=w,surface=Surface.Frame});
                Frame(l,l+frame,low,high);Frame(r-frame,r,low,high);Frame(l+frame,r-frame,high-frame,high);
                float bottom=low;if(w.kind==WallKind.Window){Frame(l+frame,r-frame,low,low+frame);bottom+=frame;}
                // Multi-segment panels, separate double-door hinges and shutter ribs.
                // Default inserts participate in surface picking.
                float left=l+frame+.006f,right=r-frame-.006f,lo=bottom+.006f,hi=high-frame-.006f;
                bool glass=w.kind==WallKind.Window||w.openingStyle==WorkshopOpeningStyle.GlassDouble;
                bool doubleDoor=w.kind==WallKind.Door&&(w.openingStyle==WorkshopOpeningStyle.Double||w.openingStyle==WorkshopOpeningStyle.GlassDouble);
                var material=w.openingInsertMaterial!=null?w.openingInsertMaterial:glass?d.glass:d.door;
                var rot=Orientation(w,WallFace.A);var pick=new Pick{wall=w,surface=Surface.Insert};
                void Leaf(float a0,float a1,float pivotT,string suffix){
                    if(a1-a0<.015f||hi-lo<.015f)return;
                    var triangles=new List<Triangle>();var leaf=new Builder(fallback,triangles);
                    float thickness=glass?.004f:.018f;
                    BoxLocal(leaf,new Vector3(a0-pivotT,0,-thickness),new Vector3(a1-pivotT,hi-lo,thickness),material,pick);
                    if(w.openingStyle==WorkshopOpeningStyle.Shutter){
                        for(float y=.12f;y<hi-lo-.04f;y+=.15f)BoxLocal(leaf,new Vector3(a0-pivotT+.006f,y,thickness-.003f),new Vector3(a1-pivotT-.006f,y+.018f,thickness+.012f),material,pick);
                    }
                    var part=leaf.Finish(label+suffix);part.matrix=Matrix4x4.TRS(Point(w,pivotT,0,lo),rot,Vector3.one);result.inserts.Add(part);
                    foreach(var tri in triangles){var t=tri;t.a=part.matrix.MultiplyPoint3x4(t.a);t.b=part.matrix.MultiplyPoint3x4(t.b);t.c=part.matrix.MultiplyPoint3x4(t.c);result.picks.Add(t);}
                }
                if(doubleDoor){float mid=(left+right)*.5f;Leaf(left,mid-.006f,left,"_LeftLeaf");Leaf(mid+.006f,right,right,"_RightLeaf");}
                else Leaf(left,right,w.kind==WallKind.Door?left:(left+right)*.5f,glass?"_Glass":"_Leaf");
            }
            result.shell=b.Finish("Combined shell");
            // Only explicitly painted ground is baked; unpainted ground uses the
            // world surface library. The editor may supply a preview fallback.
            var gb=new Builder(fallback,result.picks);
            if(d.plotItems!=null)foreach(var item in d.plotItems){
                if(item==null||item.piece==null||item.piece.layer!=Aftermath.Buildings.BuildingLayer.Ground)continue;
                var m=item.material!=null?item.material:groundPreview?.Invoke(item);if(m==null)continue;
                float x=item.x,y=item.y,z=.015f;
                gb.Quad(new Vector3(x,y,z),new Vector3(x+1,y,z),new Vector3(x+1,y+1,z),new Vector3(x,y+1,z),Vector3.back,m,new Pick{ground=item},HorizontalUV);
            }
            result.ground=gb.Finish("Authored ground");
            // Ground covers the full property; only wall/floor geometry is inset.
            
            var fit=new BoundaryFit(d);
            // Shell vertices are in root space, so retain an identity transform
            // for the shell (including its floor and original mesh origin).
            var shellVertices=result.shell.mesh.vertices;
            for(int i=0;i<shellVertices.Length;i++)shellVertices[i]=fit.Map(shellVertices[i]);
            result.shell.mesh.vertices=shellVertices;result.shell.mesh.RecalculateBounds();
            if(shellVertices.Length>0){result.shell.mesh.RecalculateNormals();result.shell.mesh.RecalculateTangents();}
            foreach(var part in result.inserts)FitPart(part,fit);
            for(int i=0;i<result.picks.Count;i++){
                var tri=result.picks[i];if(tri.pick.ground!=null)continue;tri.a=fit.Map(tri.a);tri.b=fit.Map(tri.b);tri.c=fit.Map(tri.c);result.picks[i]=tri;
            }
            for(int i=0;i<result.customs.Count;i++){
                var item=result.customs[i];item.depthScale=fit.InsertDepthScale(item.position,item.rotation*Vector3.forward);
                item.position=fit.Map(item.position);result.customs[i]=item;AddCustomPicks(result,item);
            }
            AddEditorObjectPicks(d,result);
            return result;
            }catch{result.Dispose();throw;}
        }
        internal static Vector3 SafeScale(Vector3 scale)=>scale==Vector3.zero?Vector3.one:scale;
        internal static Vector3 PropPosition(WorkshopPlotItem p)=>new Vector3(p.x+.5f,p.y+.5f,-.005f)+p.offset;
        internal static Quaternion PropRotation(WorkshopPlotItem p)=>Quaternion.Euler(0,0,-90*p.rotation)*Quaternion.Inverse(Aftermath.Prototype.WorldPlane.GridRotation)*Quaternion.Euler(p.visualRotation);
        internal static Matrix4x4 PropMatrix(WorkshopPlotItem p)=>Matrix4x4.TRS(PropPosition(p),PropRotation(p),Vector3.Scale(p.prefab!=null?p.prefab.transform.localScale:Vector3.one,SafeScale(p.visualScale)));
        internal static float PropHeight(WorkshopPlotItem p)=>p.piece.Label=="Cupboard"?1.15f:p.piece.Label=="Counter"?.85f:.42f;
        internal static Matrix4x4 PlaceholderMatrix(WorkshopPlotItem p){
            var size=p.piece.SafeVisualSize;float height=PropHeight(p);
            return PropMatrix(p)*Matrix4x4.TRS(Vector3.up*height*.5f,Quaternion.identity,new Vector3(size.x,height,size.y));
        }
        internal static Quaternion AttachmentRotation(WorkshopDesign d,WorkshopAnchor a)=>Orientation(d.FindWall(a.x,a.y,a.vertical),a.face)*Quaternion.AngleAxis(a.roll,Vector3.forward)*Quaternion.Euler(a.rotation);
        internal static Vector3 AttachmentPosition(WorkshopDesign d,WorkshopAnchor a)=>AnchorPosition(d,d.FindWall(a.x,a.y,a.vertical),a.face,a.along,a.height)+Orientation(d.FindWall(a.x,a.y,a.vertical),a.face)*a.offset;
        internal static Matrix4x4 AttachmentMatrix(WorkshopDesign d,WorkshopAnchor a)=>Matrix4x4.TRS(AttachmentPosition(d,a),AttachmentRotation(d,a),Vector3.Scale(a.prefab!=null?a.prefab.transform.localScale:Vector3.one,SafeScale(a.scale)));
        static void BoundsPicks(Result result,Bounds bounds,Matrix4x4 m,Pick pick){
            var lo=bounds.min;var hi=bounds.max;
            Vector3 V(int x,int y,int z)=>m.MultiplyPoint3x4(new Vector3(x==0?lo.x:hi.x,y==0?lo.y:hi.y,z==0?lo.z:hi.z));
            void Tri(Vector3 a,Vector3 b,Vector3 c)=>result.picks.Add(new Triangle{a=a,b=b,c=c,pick=pick});
            void Q(Vector3 a,Vector3 b,Vector3 c,Vector3 d){Tri(a,b,c);Tri(a,c,d);}
            Q(V(0,0,0),V(1,0,0),V(1,1,0),V(0,1,0));Q(V(0,0,1),V(0,1,1),V(1,1,1),V(1,0,1));
            Q(V(0,0,0),V(0,1,0),V(0,1,1),V(0,0,1));Q(V(1,0,0),V(1,0,1),V(1,1,1),V(1,1,0));
            Q(V(0,0,0),V(0,0,1),V(1,0,1),V(1,0,0));Q(V(0,1,0),V(1,1,0),V(1,1,1),V(0,1,1));
        }
        static void ModelPicks(Result result,GameObject prefab,Matrix4x4 matrix,Pick pick){
            var root=prefab.transform;
            foreach(var mf in prefab.GetComponentsInChildren<MeshFilter>(true)){
                if(mf.sharedMesh==null||mf.GetComponent<MeshRenderer>()==null)continue;
                BoundsPicks(result,mf.sharedMesh.bounds,matrix*root.worldToLocalMatrix*mf.transform.localToWorldMatrix,pick);
            }
        }
        static void AddEditorObjectPicks(WorkshopDesign d,Result result){
            foreach(var p in d.plotItems){
                if(p==null||p.piece==null||p.piece.layer!=Aftermath.Buildings.BuildingLayer.Props)continue;
                var pick=new Pick{prop=p};
                if(p.prefab!=null)ModelPicks(result,p.prefab,PropMatrix(p),pick);
                else BoundsPicks(result,new Bounds(Vector3.zero,Vector3.one),PlaceholderMatrix(p),pick);
            }
            foreach(var a in d.anchors){
                if(a==null||d.FindWall(a.x,a.y,a.vertical)==null)continue;
                if(a.prefab!=null)ModelPicks(result,a.prefab,AttachmentMatrix(d,a),new Pick{anchor=a});
            }
        }
        static void AddCustomPicks(Result result,Custom item){
            var root=item.prefab.transform;
            var transform=item.Matrix;
            var pick=new Pick{wall=item.wall,surface=Surface.Insert};
            foreach(var mf in item.prefab.GetComponentsInChildren<MeshFilter>(true)){
                var mesh=mf.sharedMesh;if(mesh==null||mf.GetComponent<MeshRenderer>()==null)continue;
                var m=transform*root.worldToLocalMatrix*mf.transform.localToWorldMatrix;
                void Tri(Vector3 a,Vector3 b,Vector3 c){result.picks.Add(new Triangle{a=m.MultiplyPoint3x4(a),b=m.MultiplyPoint3x4(b),c=m.MultiplyPoint3x4(c),pick=pick});}
                if(mesh.isReadable){
                    var v=mesh.vertices;
                    for(int sub=0;sub<mesh.subMeshCount;sub++){
                        if(mesh.GetTopology(sub)!=MeshTopology.Triangles)continue;
                        var indices=mesh.GetTriangles(sub);for(int i=0;i+2<indices.Length;i+=3)Tri(v[indices[i]],v[indices[i+1]],v[indices[i+2]]);
                    }
                }else{
                    // Read/Write disabled imported meshes use a preview-only bounds proxy.
                    var lo=mesh.bounds.min;var hi=mesh.bounds.max;
                    Vector3 V(int x,int y,int z)=>new Vector3(x==0?lo.x:hi.x,y==0?lo.y:hi.y,z==0?lo.z:hi.z);
                    void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d){Tri(a,b,c);Tri(a,c,d);}
                    Quad(V(0,0,0),V(1,0,0),V(1,1,0),V(0,1,0));Quad(V(0,0,1),V(0,1,1),V(1,1,1),V(1,0,1));
                    Quad(V(0,0,0),V(0,1,0),V(0,1,1),V(0,0,1));Quad(V(1,0,0),V(1,0,1),V(1,1,1),V(1,1,0));
                    Quad(V(0,0,0),V(0,0,1),V(1,0,1),V(1,0,0));Quad(V(0,1,0),V(1,1,0),V(1,1,1),V(0,1,1));
                }
            }
        }
        static void BoxLocal(Builder b,Vector3 lo,Vector3 hi,Material mat,Pick pick=default){Vector3 Pnt(int x,int y,int z)=>new Vector3(x==0?lo.x:hi.x,y==0?lo.y:hi.y,z==0?lo.z:hi.z);Vector2 UV(Vector3 p)=>new Vector2(p.x,p.y);
            b.Quad(Pnt(0,0,1),Pnt(1,0,1),Pnt(1,1,1),Pnt(0,1,1),Vector3.forward,mat,pick,UV);
            b.Quad(Pnt(0,0,0),Pnt(1,0,0),Pnt(1,1,0),Pnt(0,1,0),Vector3.back,mat,pick,UV);
            b.Quad(Pnt(0,0,0),Pnt(0,0,1),Pnt(0,1,1),Pnt(0,1,0),Vector3.left,mat,pick,p=>new Vector2(p.z,p.y));
            b.Quad(Pnt(1,0,0),Pnt(1,0,1),Pnt(1,1,1),Pnt(1,1,0),Vector3.right,mat,pick,p=>new Vector2(p.z,p.y));
            b.Quad(Pnt(0,0,0),Pnt(1,0,0),Pnt(1,0,1),Pnt(0,0,1),Vector3.down,mat,pick,p=>new Vector2(p.x,p.z));
            b.Quad(Pnt(0,1,0),Pnt(1,1,0),Pnt(1,1,1),Pnt(0,1,1),Vector3.up,mat,pick,p=>new Vector2(p.x,p.z));}
    }
}
