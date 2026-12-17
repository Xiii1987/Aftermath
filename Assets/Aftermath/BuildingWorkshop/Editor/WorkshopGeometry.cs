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
            internal void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Vector3 normal,Material material,Pick pick,Func<Vector3,Vector2> map,bool pickable=true)
            {
                if(Vector3.Cross(b-a,c-a).sqrMagnitude<1e-12f)return;
                if(Vector3.Dot(Vector3.Cross(b-a,c-a),normal)<0){var t=b;b=d;d=t;}
                material=material!=null?material:fallback;int sub=materials.IndexOf(material);if(sub<0){sub=materials.Count;materials.Add(material);indices.Add(new List<int>());}
                int i=vertices.Count;foreach(var p in new[]{a,b,c,d}){vertices.Add(p);normals.Add(normal);var tex=map(p);if(pick.wall!=null&&pick.surface==Surface.Shell&&!pick.cap){var scale=pick.wall.uvScale==Vector2.zero?Vector2.one:pick.wall.uvScale;tex=Vector2.Scale(tex,scale)+pick.wall.uvOffset;}uv.Add(tex);}
                indices[sub].AddRange(new[]{i,i+1,i+2,i,i+2,i+3});
                if(picks!=null&&pickable){picks.Add(new Triangle{a=a,b=b,c=c,pick=pick});picks.Add(new Triangle{a=a,b=c,c=d,pick=pick});}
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
        internal static void Opening(WorkshopDesign d,WorkshopWall w,float start,float end,out float l,out float r,out float low,out float high){float span=d.Span(w),mid=span*.5f+w.openingAlignment;float width=w.openingWidth>0?w.openingWidth:w.kind==WallKind.Door?d.doorWidth:d.windowWidth;WorkshopOpenings.RunLimits(d,w,(int)span,out float min,out float max);width=Mathf.Clamp(width,.1f,Mathf.Max(.1f,2*Mathf.Min(mid-min,max-mid)));l=mid-width*.5f;r=mid+width*.5f;low=w.kind==WallKind.Door?0:Mathf.Clamp((w.openingWidth>0||w.openingHeight>0)&&w.openingSill>=0?w.openingSill:d.windowSill,0,d.wallHeight-.15f);high=Mathf.Clamp(low+(w.openingHeight>0?w.openingHeight:w.kind==WallKind.Door?d.doorHeight:d.windowHeight),low+.1f,d.wallHeight-.05f);}
        // Cut the union of the actual openings from each wall strip. The logical
        // reservation stays on the grid, but a shifted hole may span adjoining strips.
        static void CutStrip(Builder b,WorkshopWall w,float start,float end,float half,float height,Material a,Material other,Material cap,bool openStart,bool openEnd,bool straightStart,bool straightEnd,List<(float l,float r,float low,float high)> holes){
            float origin=WorkshopOpenings.Along(w);
            var cuts=new List<float>{start,end};
            foreach(var hole in holes){
                float l=hole.l-origin,r=hole.r-origin;
                if(l>start+.0001f&&l<end-.0001f)cuts.Add(l);
                if(r>start+.0001f&&r<end-.0001f)cuts.Add(r);
            }
            cuts.Sort();
            List<(float low,float high)> SolidAt(float t){
                var solids=new List<(float low,float high)>();var active=new List<(float low,float high)>();
                foreach(var hole in holes)if(origin+t>hole.l&&origin+t<hole.r)active.Add((hole.low,hole.high));
                active.Sort((x,y)=>x.low.CompareTo(y.low));float cursor=0;
                foreach(var hole in active){if(hole.low>cursor+.0001f)solids.Add((cursor,hole.low));cursor=Mathf.Max(cursor,hole.high);}
                if(height>cursor+.0001f)solids.Add((cursor,height));return solids;
            }
            void Reveal(float t,float low,float high,bool atStart,List<(float low,float high)> neighbor){
                void Emit(float lo,float hi){
                    if(hi-lo<.0001f)return;var normal=Direction(w)*(atStart?-1:1);
                    b.Quad(Point(w,t,-half,lo),Point(w,t,half,lo),Point(w,t,half,hi),Point(w,t,-half,hi),normal,cap,P(w,WallFace.A,true),q=>new Vector2(Vector3.Dot(q,Normal(w)),-q.z));
                }
                float cursor=low;
                foreach(var segment in neighbor){
                    if(segment.high<=cursor)continue;if(segment.low>=high)break;
                    Emit(cursor,Mathf.Min(high,segment.low));cursor=Mathf.Max(cursor,segment.high);if(cursor>=high)return;
                }
                Emit(cursor,high);
            }
            for(int i=0;i+1<cuts.Count;i++){
                float l=cuts[i],r=cuts[i+1];if(r-l<.0001f)continue;
                var solid=SolidAt((l+r)*.5f);
                bool first=Mathf.Abs(l-start)<.0001f,last=Mathf.Abs(r-end)<.0001f;
                var before=first&&openStart?new List<(float low,float high)>():SolidAt(l-.00005f);
                var after=last&&openEnd?new List<(float low,float high)>():SolidAt(r+.00005f);
                foreach(var section in solid){
                    Strip(b,w,l,r,half,section.low,section.high,a,other,cap,false,false,true,true);
                    if(!first||openStart||straightStart)Reveal(l,section.low,section.high,true,before);
                    if(!last||openEnd||straightEnd)Reveal(r,section.low,section.high,false,after);
                }
            }
        }
        internal static Result Build(WorkshopDesign d,Material fallback,Func<WorkshopPlotItem,Material> groundPreview=null)
        {
            var result=new Result();try{
            var b=new Builder(fallback,result.picks);var nodes=new Dictionary<Vector2Int,Node>();
            void Add(Vector2Int p,WorkshopWall w){if(!nodes.TryGetValue(p,out var n)){n=new Node();nodes.Add(p,n);}n.edges.Add(w);n.half=Mathf.Max(n.half,d.Thickness(w)*.5f);}
            Vector2Int End(WorkshopWall w)=>w.Start+(w.vertical?Vector2Int.up:Vector2Int.right)*d.Span(w);
            foreach(var w in d.walls){if(w.openingOffset>0)continue;Add(w.Start,w);Add(End(w),w);}
            if(d.RenderFloor)foreach(var f in d.floors){float x=f.x,y=f.y;const float z=.001f;b.Quad(new Vector3(x,y,z),new Vector3(x+1,y,z),new Vector3(x+1,y+1,z),new Vector3(x,y+1,z),Vector3.back,f.material!=null?f.material:d.floor,new Pick{floor=f},HorizontalUV);}
            foreach(var kv in nodes)Junction(b,d,kv.Key,kv.Value);
            var holesByLine=new Dictionary<(bool vertical,int line),List<(float l,float r,float low,float high)>>();
            (bool vertical,int line) Key(WorkshopWall w)=>(w.vertical,w.vertical?w.x:w.y);
            foreach(var w in d.walls){
                if(w.kind==WallKind.Solid||w.openingOffset>0)continue;
                Opening(d,w,0,d.Span(w),out float l,out float r,out float low,out float high);
                if(!holesByLine.TryGetValue(Key(w),out var holes)){holes=new List<(float l,float r,float low,float high)>();holesByLine.Add(Key(w),holes);}
                float origin=WorkshopOpenings.Along(w);holes.Add((origin+l,origin+r,low,high));
            }
            foreach(var w in d.walls){if(w.openingOffset>0)continue;var n0=nodes[w.Start];var n1=nodes[End(w)];bool open0=n0.edges.Count==1,open1=n1.edges.Count==1;float s=open0||StraightJoin(d,w.Start,n0)?0:n0.half,e=open1||StraightJoin(d,End(w),n1)?d.Span(w):d.Span(w)-n1.half;float h=d.Thickness(w)*.5f,H=d.wallHeight;var a=Face(d,w,WallFace.A);var other=Face(d,w,WallFace.B);var cap=Cap(d,w);
                if(holesByLine.TryGetValue(Key(w),out var lineHoles))
                    CutStrip(b,w,s,e,h,H,a,other,cap,open0,open1,StraightJoin(d,w.Start,n0),StraightJoin(d,End(w),n1),lineHoles);
                else Strip(b,w,s,e,h,0,H,a,other,cap,open0,open1,true,true);
                if(w.kind==WallKind.Solid)continue;
                Opening(d,w,s,e,out float l,out float r,out float low,out float high);
                string label=w.kind+"_"+w.x+"_"+w.y+(w.vertical?"_V":"_H");
                if(w.insertPrefab!=null){result.customs.Add(new Custom{prefab=w.insertPrefab,wall=w,name=label,position=Point(w,(l+r)*.5f,0,low),rotation=Orientation(w,WallFace.A)});continue;}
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
            BuildWallDetails(d,b,holesByLine);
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
        // Preserve a continuous corner wing up to the nearest opening. A
        // shifted/multi-tile opening is measured in the shared wall-line frame,
        // and a small reveal gap keeps the decorative mesh away from the insert.
        internal static float CornerWingWidth(WorkshopDesign d,int level,WorkshopWall w,bool start,float requested,float low,float high){
            int previous=d.activeStorey;
            try{
                d.activeStorey=level;
                float origin=WorkshopOpenings.Along(w),corner=origin+(start?0:1),width=requested;
                foreach(var opening in d.walls){
                    if(opening==null||opening.kind==WallKind.Solid||opening.openingOffset>0||!WorkshopOpenings.SameLine(w,opening))continue;
                    Opening(d,opening,0,d.Span(opening),out float l,out float r,out float lo,out float hi);
                    if(hi<=low+.0001f||lo>=high-.0001f)continue;
                    float at=WorkshopOpenings.Along(opening);l+=at;r+=at;
                    if(start&&r>corner+.0001f)width=Mathf.Min(width,Mathf.Max(0,l-corner-.005f));
                    if(!start&&l<corner-.0001f)width=Mathf.Min(width,Mathf.Max(0,corner-r-.005f));
                }
                return width;
            }finally{d.activeStorey=previous;}
        }
        // Decorative geometry shares the shell material buckets and is excluded
        // from logical placement/raycast data. Coordinates remain pre-BoundaryFit.
        static void BuildWallDetails(WorkshopDesign d,Builder b,Dictionary<(bool vertical,int line),List<(float l,float r,float low,float high)>> holes){
            var settings=d.WallDetail;
            if(!settings.corners&&!settings.plinth&&!settings.stringCourse)return;
            var cells=new HashSet<Vector2Int>();
            foreach(var f in d.floors)if(f!=null)cells.Add(new Vector2Int(f.x,f.y));
            if(cells.Count==0)return;
            var walls=new Dictionary<Vector3Int,WorkshopWall>();
            foreach(var w in d.walls)if(w!=null)walls[new Vector3Int(w.x,w.y,w.vertical?1:0)]=w;
            bool Outside(WorkshopWall w,out Vector3 normal){
                bool a=cells.Contains(w.Start),z=cells.Contains(w.Start-(w.vertical?Vector2Int.right:Vector2Int.up));
                normal=Normal(w)*(w.vertical?(a?1:-1):(a?-1:1));
                return w.exterior&&!w.partyWall&&a!=z;
            }
            // Fit preserves a tiny physical gap even at plot edges. Limit
            // outward protrusion there; never extend into a neighbouring plot.
            float Projection(WorkshopWall w,Vector3 n){
                bool boundary=w.vertical?(w.x==0&&n.x<0||w.x==d.width&&n.x>0):(w.y==0&&n.y<0||w.y==d.depth&&n.y>0);
                return boundary?Mathf.Min(.002f,Mathf.Clamp(settings.projection,.003f,.12f)):Mathf.Clamp(settings.projection,.003f,.12f);
            }
            WorkshopWall Get(int x,int y,bool vertical){walls.TryGetValue(new Vector3Int(x,y,vertical?1:0),out var w);return w;}
            bool Corner(Vector2Int p,out WorkshopWall h,out WorkshopWall v){
                h=null;v=null;
                bool sw=cells.Contains(p+new Vector2Int(-1,-1)),se=cells.Contains(p+new Vector2Int(0,-1)),nw=cells.Contains(p+new Vector2Int(-1,0)),ne=cells.Contains(p);
                if((sw?1:0)+(se?1:0)+(nw?1:0)+(ne?1:0)!=1)return false;
                h=Get(p.x-(sw||nw?1:0),p.y,false);v=Get(p.x,p.y-(sw||se?1:0),true);
                return h!=null&&v!=null&&Outside(h,out _)&&Outside(v,out _);
            }
            float Extension(WorkshopWall w,Vector2Int p,bool outer){
                if(!Corner(p,out var h,out var v))return 0;
                var other=w.vertical?h:v;
                Outside(other,out var normal);
                return d.Thickness(other)*.5f+(outer?Projection(other,normal):0);
            }
            float H=d.wallHeight;
            float plinth=d.activeStorey==0&&settings.plinth?Mathf.Clamp(settings.plinthHeight,.03f,H*.35f):0;
            float course=settings.stringCourse&&d.activeStorey+1<d.StoreyCount?Mathf.Clamp(settings.courseHeight,.03f,H*.25f):0;
            float wing=Mathf.Clamp(settings.cornerWidth,.06f,.45f);
            // Subtract all aligned opening intervals intersecting the detail's
            // vertical range, including openings shifted into adjacent cells.
            List<Vector2> Solid(WorkshopWall w,float start,float end,float low,float high){
                var result=new List<Vector2>{new Vector2(start,end)};
                if(!holes.TryGetValue((w.vertical,w.vertical?w.x:w.y),out var line))return result;
                float origin=WorkshopOpenings.Along(w);
                foreach(var hole in line){
                    if(hole.high<=low+.0001f||hole.low>=high-.0001f)continue;
                    float l=hole.l-origin,r=hole.r-origin;
                    for(int i=result.Count-1;i>=0;i--){
                        var span=result[i];if(r<=span.x||l>=span.y)continue;
                        result.RemoveAt(i);if(l>span.x+.0001f)result.Add(new Vector2(span.x,Mathf.Min(l,span.y)));
                        if(r<span.y-.0001f)result.Add(new Vector2(Mathf.Max(r,span.x),span.y));
                    }
                }return result;
            }
            void StripDetail(WorkshopWall w,float start,float end,float low,float high,Material material,bool joinStart,bool joinEnd,bool cornerUV){
                if(end-start<.0001f||high-low<.0001f||!Outside(w,out var n))return;
                float half=d.Thickness(w)*.5f,depth=Projection(w,n);
                var origin=new Vector3(w.x,w.y,0);var dir=Direction(w);
                float a=start-(joinStart?Extension(w,w.Start,true):0),c=end+(joinEnd?Extension(w,w.End,true):0);
                float ai=start-(joinStart?Extension(w,w.Start,false):0),ci=end+(joinEnd?Extension(w,w.End,false):0);
                Vector3 P(float t,float side,float z)=>origin+dir*t+n*side+Vector3.back*z;
                Vector2 UV(Vector3 p){
                    float u=Vector3.Dot(p-origin,dir);
                    if(cornerUV){float endpoint=joinStart?a:c;u=w.vertical?Mathf.Abs(u-endpoint):-Mathf.Abs(u-endpoint);}
                    else u=Vector3.Dot(p,dir);
                    return new Vector2(u,-p.z/WorkshopDesign.StandardStoreyHeight);
                }
                var a0=P(a,half+depth,low);var a1=P(a,half+depth,high);var c0=P(c,half+depth,low);var c1=P(c,half+depth,high);
                var ia0=P(ai,half,low);var ia1=P(ai,half,high);var ic0=P(ci,half,low);var ic1=P(ci,half,high);
                b.Quad(a0,c0,c1,a1,n,material,default,UV,false);
                b.Quad(ia1,a1,c1,ic1,Vector3.back,material,default,p=>new Vector2(Vector3.Dot(p,dir),Vector3.Dot(p,n)),false);
                b.Quad(ia0,ic0,c0,a0,Vector3.forward,material,default,p=>new Vector2(Vector3.Dot(p,dir),Vector3.Dot(p,n)),false);
                if(!joinStart)b.Quad(ia0,a0,a1,ia1,-dir,material,default,p=>new Vector2(Vector3.Dot(p,n),-p.z/WorkshopDesign.StandardStoreyHeight),false);
                if(!joinEnd)b.Quad(c0,ic0,ic1,c1,dir,material,default,p=>new Vector2(Vector3.Dot(p,n),-p.z/WorkshopDesign.StandardStoreyHeight),false);
            }
            foreach(var w in d.walls){
                if(w==null||!Outside(w,out _))continue;
                void Band(float low,float high,Material m){
                    if(high-low<.0001f)return;
                    foreach(var span in Solid(w,0,1,low,high)){
                        bool j0=span.x<.0001f&&Corner(w.Start,out _,out _),j1=span.y>.9999f&&Corner(w.End,out _,out _);
                        StripDetail(w,span.x,span.y,low,high,m??d.cap??d.brick,j0,j1,false);
                    }
                }
                Band(0,plinth,settings.plinthMaterial);Band(H-course,H,settings.courseMaterial);
                if(!settings.corners)continue;
                void CornerWing(bool start){
                    var p=start?w.Start:w.End;
                    if(!Corner(p,out var horizontal,out var vertical))return;
                    var other=w.vertical?horizontal:vertical;
                    float length=CornerWingWidth(d,d.activeStorey,w,start,wing,plinth,H-course);
                    float otherLength=CornerWingWidth(d,d.activeStorey,other,other.Start==p,wing,plinth,H-course);
                    if(length<.005f||otherLength<.005f)return;
                    float a=start?0:1-length,c=start?length:1;
                    StripDetail(w,a,c,plinth,H-course,settings.cornerMaterial??d.cap??d.brick,start,!start,true);
                }
                CornerWing(true);CornerWing(false);
            }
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
