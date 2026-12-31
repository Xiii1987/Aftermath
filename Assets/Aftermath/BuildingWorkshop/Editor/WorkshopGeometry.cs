using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace Aftermath.BuildingWorkshop.Editor
{
    internal static partial class WorkshopGeometry
    {
        internal enum Surface { Shell, Frame, Insert, Facade, ShopFascia, ShopCornice, ShopPilaster, ShopStallriser, ShopFrame, ShopShutter, ShopHousing, ShopPanel, ShopBorder }
        internal struct Pick { public Surface surface; public WorkshopWall wall; public WorkshopFloor floor; public WorkshopPlotItem ground,prop; public WorkshopAnchor anchor; public WallFace face; public bool cap; public FrontPiece piece; public bool imported; public int renderer,slot; }
        internal struct PaletteKey {
            internal WorkshopWall lead;
            internal int role,piece;
            internal Material Resolve(ShopPalette palette,Material original)=>palette.Resolve(role,piece,original);
        }
        internal sealed class Part : IDisposable
        {
            internal PaletteKey[] slots;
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
            internal bool Raycast(Ray ray,out Pick pick,out float best){best=float.PositiveInfinity;pick=default;bool hit=false;foreach(var t in picks){if(t.Hit(ray,out float d)&&d<best){best=d;pick=t.pick;hit=true;}}if(hit&&pick.wall!=null&&pick.surface!=Surface.Shell&&pick.surface!=Surface.Facade)pick.face=Vector3.Dot(ray.direction,Normal(pick.wall))<0?WallFace.A:WallFace.B;return hit;}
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
            internal WorkshopDesign design;
            readonly List<PaletteKey> slots=new List<PaletteKey>();
            readonly Dictionary<WorkshopWall,WorkshopWall> fronts=new Dictionary<WorkshopWall,WorkshopWall>();
            PaletteKey Key(Pick pick){
                if(!design||pick.wall==null||pick.surface==Surface.Shell||pick.surface==Surface.Facade)return default;
                if(pick.surface==Surface.Insert&&pick.wall.kind==WallKind.Door&&
                    pick.wall.openingStyle!=WorkshopOpeningStyle.GlassDouble&&(pick.wall.doorColours?.Count>0||pick.wall.doorTints?.Count>0)&&!(pick.wall.shop?.palettes?.Count>0))
                    return new PaletteKey{lead=pick.wall,role=-1};
                var lead=pick.wall;
                if(pick.surface==Surface.Frame||pick.surface==Surface.Insert){
                    if(!fronts.TryGetValue(pick.wall,out lead))
                        fronts[pick.wall]=lead=WorkshopShopfront.Leader(design,pick.wall);
                }
                if(!(lead?.shop?.palettes?.Count>0))return default;
                return new PaletteKey{lead=lead,role=pick.surface==Surface.Insert?9:
                    pick.surface==Surface.Frame?(int)FrontPart.Frame:(int)pick.surface-(int)Surface.ShopFascia,
                    piece=pick.piece==null?-1:lead.shop.pieces.IndexOf(pick.piece)};
            }
            readonly List<Color32> shades=new();
            readonly List<Vector3> vertices=new List<Vector3>(),normals=new List<Vector3>(); readonly List<Vector2> uv=new List<Vector2>(),cutawayMask=new List<Vector2>();
            readonly List<Material> materials=new List<Material>(); readonly List<List<int>> indices=new List<List<int>>();
            readonly List<Triangle> picks; readonly Material fallback;
            internal Func<Vector3,Vector3> project;
            // Only decorative quads supply attachment points. Keep their authored
            // offsets while the anchors follow the same fit as the structural shell.
            internal Func<Vector3,Vector3> detailAnchor;
            readonly List<(int index,Vector3 anchor,Vector3 offset)> detailVertices=new();
            internal int fittedStart=int.MaxValue;
            internal void BeginFittedGeometry()=>fittedStart=vertices.Count;
            internal void FitShell(Vector3[] points,BoundaryFit fit){
                for(int i=0;i<points.Length&&i<fittedStart;i++)points[i]=fit.Map(points[i]);
                foreach(var v in detailVertices)points[v.index]=fit.Map(v.anchor)+v.offset;
            }
            internal Builder(Material fallback,List<Triangle> picks=null){this.fallback=fallback;this.picks=picks;}
            internal Func<Pick,bool> visible;
            internal bool corners=true;
            internal void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Vector3 normal,Material material,Pick pick,Func<Vector3,Vector2> map,bool pickable=true,Func<Vector3,Color32> shade=null)
            {
                if(visible!=null&&!visible(pick))return;
                var authored=detailAnchor==null?null:new[]{a,b,c,d};
                if(project!=null&&pick.floor==null&&pick.surface!=Surface.Frame&&pick.surface!=Surface.Insert){
                    a=project(a);b=project(b);c=project(c);d=project(d);
                }
                if(Vector3.Cross(b-a,c-a).sqrMagnitude<1e-12f)return;
                if(Vector3.Dot(Vector3.Cross(b-a,c-a),normal)<0){
                    var t=b;b=d;d=t;
                    if(authored!=null){t=authored[1];authored[1]=authored[3];authored[3]=t;}
                }
                if(authored!=null)for(int j=0;j<4;j++){
                    var anchor=detailAnchor(authored[j]);
                    detailVertices.Add((vertices.Count+j,project==null?anchor:project(anchor),authored[j]-anchor));
                }
                material=material!=null?material:fallback;var key=Key(pick);
                int sub=materials.IndexOf(material);
                // Two roles can share today's material but diverge in a different palette.
                while(sub>=0){
                    var old=slots[sub];
                    if(old.lead==key.lead&&old.role==key.role&&old.piece==key.piece)break;
                    sub=materials.IndexOf(material,sub+1);
                }
                if(sub<0){sub=materials.Count;slots.Add(key);materials.Add(material);indices.Add(new List<int>());}
                int i=vertices.Count;foreach(var p in new[]{a,b,c,d}){vertices.Add(p);normals.Add(normal);shades.Add(shade==null?(Color32)Color.white:shade(p));var tex=map(p);if(pick.wall!=null&&(pick.surface==Surface.Shell||pick.surface==Surface.Facade)&&!pick.cap){var scale=pick.wall.uvScale==Vector2.zero?Vector2.one:pick.wall.uvScale;tex=Vector2.Scale(tex,scale)+pick.wall.uvOffset;}uv.Add(tex);cutawayMask.Add(new Vector2(pick.floor!=null||pick.ground!=null? -1:1,0));}
                indices[sub].AddRange(new[]{i,i+1,i+2,i,i+2,i+3});
                if(picks!=null&&pickable){picks.Add(new Triangle{a=a,b=b,c=c,pick=pick});picks.Add(new Triangle{a=a,b=c,c=d,pick=pick});}
            }
            internal Part Finish(string name){var m=new Mesh{name=name,indexFormat=vertices.Count>65535?IndexFormat.UInt32:IndexFormat.UInt16};m.SetVertices(vertices);if(shades.Exists(c=>c.a==57))m.SetColors(shades);m.SetNormals(normals);m.SetUVs(0,uv);m.SetUVs(1,cutawayMask);m.subMeshCount=indices.Count;for(int i=0;i<indices.Count;i++)m.SetTriangles(indices[i],i,false);m.RecalculateBounds();if(vertices.Count>0)m.RecalculateTangents();return new Part{name=name,mesh=m,slots=slots.ToArray(),materials=materials.ToArray()};}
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
            internal BoundaryFit(WorkshopDesign d):this(d,d.walls,d.activeStorey){}
            internal BoundaryFit(WorkshopDesign d,List<WorkshopWall> walls,int level){
                width=d.width;depth=d.depth;half=.02f;
                west=east=south=north=false;
                foreach(var w in walls){
                    if(w==null||!w.hasShop||w.shop==null)continue;
                    if(w.vertical){if(w.x==0)west=true;if(w.x==width)east=true;}
                    else {if(w.y==0)south=true;if(w.y==depth)north=true;}
                }
                foreach(var w in walls)if(w!=null)half=Mathf.Max(half,d.Thickness(w,level)*.5f);
            }
            // Reserve space on shop edges for projected trim. Keep the opening centre
            // and the inner half of the wall fixed so glass, hinges and picks still agree.
            internal const float ShopAllowance=.08f;
            readonly bool west,east,south,north;
            float Edge(float p,bool shop){
                float scale=(half-BoundaryClearance)/(2*half);
                if(shop&&p< -half*.5f)
                    return BoundaryClearance+(p+half+ShopAllowance)*scale*(half*.5f)/(half*.5f+ShopAllowance);
                return BoundaryClearance+(p+half)*scale;
            }
            float Axis(float p,float extent,bool low,bool high){
                if(p<half)return Edge(p,low);
                if(p>extent-half)return extent-Edge(extent-p,high);
                return p;
            }
            internal Vector3 Map(Vector3 p)=>new Vector3(Axis(p.x,width,west,east),Axis(p.y,depth,south,north),p.z);
            internal float InsertDepthScale(Vector3 p,Vector3 normal){
                bool boundary=Mathf.Abs(normal.x)>.5f?(p.x<half||p.x>width-half):(p.y<half||p.y>depth-half);
                return boundary?(half-BoundaryClearance)/(2*half):1;
            }
        }
        internal static Vector3 FittedPoint(WorkshopDesign d,WorkshopWall w,float t,float side,float height){
            if(w.exterior&&!w.partyWall&&d.WallDetail.outwardProjection>0&&Mathf.Abs(side)>=d.Thickness(w)*.5f-.0001f&&
               new ExteriorTopology(d,d.activeStorey).Outside(w,out var n)&&Vector3.Dot(n,Normal(w))*side>0)
                side+=Mathf.Sign(side)*Mathf.Clamp(d.WallDetail.outwardProjection,0,.3f);
            return new BoundaryFit(d).Map(Point(w,t,side,height));
        }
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
        static void Strip(Builder b,WorkshopWall w,float t0,float t1,float half,float h0,float h1,Material a,Material other,Material cap,bool start,bool end,bool bottom,bool top,Pick? surfacePick=null,float inset=0)
        {
            if(t1-t0<.0001f||h1-h0<.0001f)return;
            Vector3 p(float t,float s,float h)=>Point(w,t,s+inset,h);var n=Normal(w);var dir=Direction(w);Func<Vector3,Vector2> uv=q=>WallUV(w,q);Pick SurfacePick(WallFace f,bool capFace=false)=>surfacePick??P(w,f,capFace);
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
        static void Junction(Builder b,WorkshopDesign d,Vector2Int pos,Node node,ExteriorTopology topology)
        {
            if(node.edges.Count<2||StraightJoin(d,pos,node))return;float h=node.half,H=d.wallHeight;var c=new Vector3(pos.x,pos.y,0);Vector3 Q(float x,float y,float z)=>c+new Vector3(x,y,-z);
            var first=node.edges[0];var cap=Cap(d,first);
            if(topology!=null&&node.edges.Count==2&&CladCorner(b,d,pos,node.edges[0],node.edges[1],topology,h,H,cap))return;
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
                // An internal divider splits the opening run. Continue matching cladding
                // over the exposed side of the T without adding an interior face.
                if(attached==null&&node.edges.Count==3&&topology!=null&&source.facade?.enabled==true){
                    var opposite=node.edges.Find(q=>q!=source&&q.vertical==source.vertical);
                    if(opposite!=null&&source.facade.Matches(opposite.facade)&&
                       source.facade.leftBorder==0&&source.facade.rightBorder==0&&
                       topology.Outside(source,out var outward)&&outward==dir&&
                       topology.Outside(opposite,out var otherNormal)&&otherNormal==dir){
                        var panel=FacadeFor(d,source,topology);
                        var next=FacadeFor(d,opposite,topology);
                        if(panel!=null&&next!=null&&panel.top==next.top&&panel.bottom==next.bottom){
                            float along=source.vertical?pos.y:pos.x;
                            panel.left=along-h;panel.right=along+h;
                            float local=along-WorkshopOpenings.Along(source);
                            BuildFacadeStrip(b,source,local-h,local+h,h,H,mat,mat,cap,
                                false,false,false,false,null,panel,true);
                            continue;
                        }
                    }
                }
                if(attached==null&&topology!=null&&source.facade?.enabled==true&&topology.FinishOutside(source,out var shellNormal)&&shellNormal==dir){
                    var panel=FacadeFor(d,source,topology);
                    if(panel!=null){
                        float along=source.vertical?pos.y:pos.x;
                        bool atLeft=Mathf.Abs(panel.left-along)<.0001f&&source.facade.leftBorder<=.00001f;
                        bool atRight=Mathf.Abs(panel.right-along)<.0001f&&source.facade.rightBorder<=.00001f;
                        if(atLeft||atRight){
                            float local=along-WorkshopOpenings.Along(source);
                            if(atLeft)panel.left=along-h;if(atRight)panel.right=along+h;
                            BuildFacadeStrip(b,source,local-h,local+h,h,H,mat,mat,cap,atLeft,atRight,false,false,null,panel,true);
                            continue;
                        }
                    }
                }
                if(attached==null)Side(-h,h);else{Side(-h,-inner);Side(inner,h);}
            }
        }
        internal static void Opening(WorkshopDesign d,WorkshopWall w,float start,float end,out float l,out float r,out float low,out float high){float span=d.Span(w),mid=span*.5f+w.openingAlignment;float width=w.openingWidth>0?w.openingWidth:w.kind==WallKind.Door?d.doorWidth:d.windowWidth;WorkshopOpenings.RunLimits(d,w,(int)span,out float min,out float max);width=Mathf.Clamp(width,.1f,Mathf.Max(.1f,2*Mathf.Min(mid-min,max-mid)));l=mid-width*.5f;r=mid+width*.5f;low=w.kind==WallKind.Door?0:Mathf.Clamp((w.openingWidth>0||w.openingHeight>0)&&w.openingSill>=0?w.openingSill:d.windowSill,0,d.wallHeight-.15f);high=Mathf.Clamp(low+(w.openingHeight>0?w.openingHeight:w.kind==WallKind.Door?d.doorHeight:d.windowHeight),low+.1f,d.OpeningCeiling);}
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
                    bool exposedEnd=(atStart&&openStart&&Mathf.Abs(t-start)<.0001f)||(!atStart&&openEnd&&Mathf.Abs(t-end)<.0001f);
                    if(exposedEnd)b.Quad(Point(w,t,-half,lo),Point(w,t,half,lo),Point(w,t,half,hi),Point(w,t,-half,hi),normal,cap,P(w,WallFace.A,true),q=>new Vector2(Vector3.Dot(q,Normal(w)),-q.z));
                    else{
                        Vector2 UV(Vector3 q)=>new Vector2(Vector3.Dot(q,Direction(w))+Vector3.Dot(q-Point(w,t,0,0),Normal(w)),-q.z/WorkshopDesign.StandardStoreyHeight);
                        b.Quad(Point(w,t,0,lo),Point(w,t,half,lo),Point(w,t,half,hi),Point(w,t,0,hi),normal,a,P(w,WallFace.A),UV);
                        b.Quad(Point(w,t,-half,lo),Point(w,t,0,lo),Point(w,t,0,hi),Point(w,t,-half,hi),normal,other,P(w,WallFace.B),UV);
                    }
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
                    Strip(b,w,l,r,half,section.low,section.high,a,other,cap,false,false,section.low<.0001f,section.high>height-.0001f);
                    void Ledge(float z,bool top){
                        var normal=top?Vector3.back:Vector3.forward;
                        Vector2 UV(Vector3 q)=>new Vector2(Vector3.Dot(q,Direction(w)),(z+Vector3.Dot(q-Point(w,0,0,z),Normal(w)))/WorkshopDesign.StandardStoreyHeight);
                        b.Quad(Point(w,l,0,z),Point(w,r,0,z),Point(w,r,half,z),Point(w,l,half,z),normal,a,P(w,WallFace.A),UV);
                        b.Quad(Point(w,l,-half,z),Point(w,r,-half,z),Point(w,r,0,z),Point(w,l,0,z),normal,other,P(w,WallFace.B),UV);
                    }
                    if(section.low>.0001f)Ledge(section.low,false);
                    if(section.high<height-.0001f)Ledge(section.high,true);
                    if(!first||openStart||straightStart)Reveal(l,section.low,section.high,true,before);
                    if(!last||openEnd||straightEnd)Reveal(r,section.low,section.high,false,after);
                }
            }
        }
        // Clip only the narrow strip of floor crossing the jamb. Logical cells
        // remain intact for room detection, roofs and subsequent edits.
        static void FloorPanel(Builder b,WorkshopDesign d,WorkshopFloor f,List<Rect> slots){
            var pieces=new List<Rect>{new Rect(f.x,f.y,1,1)};
            foreach(var slot in slots){
                for(int i=pieces.Count-1;i>=0;i--){
                    var p=pieces[i];if(!p.Overlaps(slot))continue;
                    pieces.RemoveAt(i);
                    float l=Mathf.Max(slot.xMin,p.xMin),r=Mathf.Min(slot.xMax,p.xMax);
                    float lo=Mathf.Max(slot.yMin,p.yMin),hi=Mathf.Min(slot.yMax,p.yMax);
                    void Keep(float x,float y,float end,float top){
                        if(end-x>.0001f&&top-y>.0001f)pieces.Add(Rect.MinMaxRect(x,y,end,top));
                    }
                    Keep(p.xMin,p.yMin,l,p.yMax);Keep(r,p.yMin,p.xMax,p.yMax);
                    Keep(l,p.yMin,r,lo);Keep(l,hi,r,p.yMax);
                }
            }
            foreach(var p in pieces){
                const float z=.001f;
                b.Quad(new Vector3(p.xMin,p.yMin,z),new Vector3(p.xMax,p.yMin,z),new Vector3(p.xMax,p.yMax,z),new Vector3(p.xMin,p.yMax,z),Vector3.back,f.material!=null?f.material:d.floor,new Pick{floor=f},HorizontalUV);
            }
        }
        // Extend only exposed sides of the shell. Corners inherit both axes.
        // Keep centre-line inserts and the interior face on the authored grid.
        static Func<Vector3,Vector3> ExteriorMap(WorkshopDesign d){
            float amount=Mathf.Clamp(d.WallDetail.outwardProjection,0,.3f);
            if(amount<=0)return null;
            var topology=new ExteriorTopology(d,d.activeStorey);
            var edges=new Dictionary<Vector3Int,Vector3>();
            foreach(var w in d.walls)if(topology.Outside(w,out var n))
                edges[new Vector3Int(w.x,w.y,w.vertical?1:0)]=n;
            float Shift(float cross,float along,bool vertical){
                int line=Mathf.RoundToInt(cross),cell=Mathf.FloorToInt(along);
                float delta=cross-line;
                if(Mathf.Abs(delta)<.00001f)return 0;
                for(int i=cell-1;i<=cell+1;i++){
                    if(along<i-.49f||along>i+1.49f)continue;
                    var key=vertical?new Vector3Int(line,i,1):new Vector3Int(i,line,0);
                    if(!edges.TryGetValue(key,out var outward))continue;
                    float sign=vertical?outward.x:outward.y;
                    if(delta*sign>0)return sign*amount;
                }
                return 0;
            }
            return p=>new Vector3(p.x+Shift(p.x,p.y,true),p.y+Shift(p.y,p.x,false),p.z);
        }
        internal static Result Build(WorkshopDesign d,Material fallback,Func<WorkshopPlotItem,Material> groundPreview=null,Func<Pick,bool> visible=null,bool corners=true)
        {
            var result=new Result();try{
            var b=new Builder(fallback,result.picks){design=d,project=ExteriorMap(d),visible=visible,corners=corners};var nodes=new Dictionary<Vector2Int,Node>();
            void Add(Vector2Int p,WorkshopWall w){if(!nodes.TryGetValue(p,out var n)){n=new Node();nodes.Add(p,n);}n.edges.Add(w);n.half=Mathf.Max(n.half,d.Thickness(w)*.5f);}
            Vector2Int End(WorkshopWall w)=>w.Start+(w.vertical?Vector2Int.up:Vector2Int.right)*d.Span(w);
            foreach(var w in d.walls){if(w.openingOffset>0)continue;Add(w.Start,w);Add(End(w),w);}
            var slots=new List<Rect>();
            var facadeTopology=d.walls.Exists(w=>w?.facade?.enabled==true)?new ExteriorTopology(d,d.activeStorey):null;
            foreach(var kv in nodes)Junction(b,d,kv.Key,kv.Value,facadeTopology);
            var holesByLine=new Dictionary<(bool vertical,int line),List<(float l,float r,float low,float high)>>();
            (bool vertical,int line) Key(WorkshopWall w)=>(w.vertical,w.vertical?w.x:w.y);
            int target=d.activeStorey;
            // Window profiles and glazing bars need an exterior normal even on
            // ordinary walls. Reuse facade topology if present, otherwise create
            // it lazily for this storey. Open/interior walls use the legacy normal.
            var windowTopology=facadeTopology;
            Vector3 WindowNormal(WorkshopWall wall){
                windowTopology??=new ExteriorTopology(d,target);
                return windowTopology.Outside(wall,out var outside)?outside:Normal(wall);
            }
            try{
                for(int level=0;level<=target;level++){
                    d.activeStorey=level;
                    float rise=(target-level)*d.wallHeight;
                    foreach(var w in d.walls){
                        if(w.kind==WallKind.Solid||w.openingOffset>0)continue;
                        Opening(d,w,0,d.Span(w),out float l,out float r,out float low,out float high);
                        if(high<=rise+.0001f)continue;
                        if(!holesByLine.TryGetValue(Key(w),out var holes)){
                            holes=new List<(float l,float r,float low,float high)>();holesByLine.Add(Key(w),holes);
                        }
                        float origin=WorkshopOpenings.Along(w);
                        holes.Add((origin+l,origin+r,Mathf.Max(0,low-rise),Mathf.Min(d.wallHeight,high-rise)));
                        if(level==target)continue;
                        float half=Mathf.Max(d.Thickness(w),d.Thickness(w,target))*.5f;
                        slots.Add(w.vertical?new Rect(w.x-half,origin+l,2*half,r-l):new Rect(origin+l,w.y-half,r-l,2*half));
                    }
                }
            }finally{d.activeStorey=target;}
            var bays=BayRuns(d,out _);
            foreach(var bay in bays){
                var key=Key(bay.wall);
                if(!holesByLine.TryGetValue(key,out var cuts))holesByLine[key]=cuts=new();
                float origin=WorkshopOpenings.Along(bay.wall);
                cuts.Add((origin+bay.l,origin+bay.r,0,d.wallHeight));
            }
            foreach(var f in d.floors)if(d.HasFloorPanel(f))FloorPanel(b,d,f,slots);
            foreach(var w in d.walls){if(w.openingOffset>0)continue;var n0=nodes[w.Start];var n1=nodes[End(w)];bool open0=n0.edges.Count==1,open1=n1.edges.Count==1;float s=open0||StraightJoin(d,w.Start,n0)?0:n0.half,e=open1||StraightJoin(d,End(w),n1)?d.Span(w):d.Span(w)-n1.half;float h=d.Thickness(w)*.5f,H=d.wallHeight;var a=Face(d,w,WallFace.A);var other=Face(d,w,WallFace.B);var cap=Cap(d,w);
                var facade=FacadeFor(d,w,facadeTopology);
                if(facade!=null)
                    BuildFacadeStrip(b,w,s,e,h,H,a,other,cap,open0,open1,StraightJoin(d,w.Start,n0),StraightJoin(d,End(w),n1),holesByLine.TryGetValue(Key(w),out var facadeHoles)?facadeHoles:null,facade,false,bays);
                else if(holesByLine.TryGetValue(Key(w),out var lineHoles))
                    CutStrip(b,w,s,e,h,H,a,other,cap,open0,open1,StraightJoin(d,w.Start,n0),StraightJoin(d,End(w),n1),lineHoles);
                else Strip(b,w,s,e,h,0,H,a,other,cap,open0,open1,true,true);
                if(w.kind==WallKind.Solid||visible!=null&&!visible(new Pick{wall=w,surface=Surface.Insert}))continue;
                Opening(d,w,s,e,out float l,out float r,out float low,out float high);
                if(bays.Exists(q=>q.wall==w))continue;
                string label=w.kind+"_"+w.x+"_"+w.y+(w.vertical?"_V":"_H");
                float facadeInset=OpeningFacadeInset(w,facade,l,r,low,high,h,Mathf.Min(h,.055f));
                if(w.insertPrefab!=null){result.customs.Add(new Custom{prefab=w.insertPrefab,wall=w,name=label,position=Point(w,(l+r)*.5f,facadeInset,low),rotation=Orientation(w,WallFace.A)});continue;}
                var wf=w.kind==WallKind.Window?w.architecturalDetail?.windowFrame:null;
                bool profiled=wf!=null&&wf.profile!=WindowFrameProfile.Legacy;
                float frame=FrameWidth(wf,r-l,high-low,Mathf.Min(.045f,(r-l)*.18f));float depth=Mathf.Min(h,.055f);
                if(profiled)depth=Mathf.Min(h,Mathf.Clamp(wf.depth,.008f,.2f)*.5f);
                // Default frame is part of the static shell. Its own cap/side material is uniform.
                float inset=facadeInset;
                if(w.kind==WallKind.Door){
                    foreach(var front in d.walls){
                        if(front==null||!front.hasShop||front.shop==null||front.shop.surroundOnly||front.shop.recess<=0||
                           WorkshopShopfront.At(d,front,front.shop.door)!=w||!WorkshopShopfront.Intact(d,front,front.shop))continue;
                        if(new ExteriorTopology(d,d.activeStorey).Outside(w,out var exteriorNormal))
                            inset=-Vector3.Dot(exteriorNormal,Normal(w))*Mathf.Clamp(front.shop.recess,0,Mathf.Max(0,h-depth));
                    }
                }
                var frameMat=w.openingFrameMaterial!=null?w.openingFrameMaterial:d.frame;
                void Frame(float x0,float x1,float y0,float y1)=>Strip(b,w,x0,x1,depth,y0,y1,frameMat,frameMat,frameMat,true,true,true,true,new Pick{wall=w,surface=Surface.Frame},inset);
                if(profiled){
                    var framePick=new Pick{wall=w,surface=Surface.Frame};
                    var normal=WindowNormal(w);
                    float sign=Vector3.Dot(normal,Normal(w));
                    var profile=WindowSection(wf.profile,frame,depth*2,wf.bevel);
                    var outer=new[]{new Vector2(l,low),new Vector2(r,low),new Vector2(r,high),new Vector2(l,high)};
                    var inner=new[]{new Vector2(l+frame,low+frame),new Vector2(r-frame,low+frame),new Vector2(r-frame,high-frame),new Vector2(l+frame,high-frame)};
                    Vector3 At(int i,Vector2 q){
                        var p=Vector2.Lerp(outer[i],inner[i],q.x);
                        return Point(w,p.x,inset+sign*(q.y*depth*2-depth),p.y);
                    }
                    for(int j=0;j<4;j++){
                        int next=(j+1)%4;
                        for(int i=0;i<profile.Length;i++){
                            int k=(i+1)%profile.Length;
                            var a0=At(j,profile[i]);var a1=At(next,profile[i]);var c1=At(next,profile[k]);var c0=At(j,profile[k]);
                            var inward=At(j,new Vector2(1,0))-At(j,new Vector2(0,0))+At(next,new Vector2(1,0))-At(next,new Vector2(0,0));
                            var outward=inward.normalized*(profile[k].y-profile[i].y)*depth*2-normal*(profile[k].x-profile[i].x)*frame;
                            b.Quad(a0,a1,c1,c0,outward.normalized,frameMat,framePick,p=>WallUV(w,p));
                        }
                    }
                }else{
                    Frame(l,l+frame,low,high);Frame(r-frame,r,low,high);Frame(l+frame,r-frame,high-frame,high);
                    if(w.kind==WallKind.Window)Frame(l+frame,r-frame,low,low+frame);
                }
                float bottom=low+(w.kind==WallKind.Window?frame:0);
                // Multi-segment panels, separate double-door hinges and shutter ribs.
                // Default inserts participate in surface picking.
                float gap=profiled?.001f:.006f;
                float left=l+frame+gap,right=r-frame-gap,lo=bottom+gap,hi=high-frame-gap;
                float glassInset=inset;
                if(w.kind==WallKind.Window&&wf!=null){
                    var n=WindowNormal(w);
                    float sign=Vector3.Dot(n,Normal(w));
                    if(profiled)glassInset-=sign*Mathf.Clamp(wf.glassRecess,-depth*.75f,depth*.75f);
                    var barOrigin=Point(w,l+frame,glassInset+sign*.004f,bottom);
                    GlazingBars(b,new Pick{wall=w,surface=Surface.Frame},frameMat,wf,barOrigin,Direction(w),Vector3.back,n,r-l-2*frame,high-frame-bottom,frame*.7f);
                }
                bool glass=w.kind==WallKind.Window||w.openingStyle==WorkshopOpeningStyle.GlassDouble;
                bool doubleDoor=w.kind==WallKind.Door&&(w.openingStyle==WorkshopOpeningStyle.Double||w.openingStyle==WorkshopOpeningStyle.GlassDouble);
                var material=w.openingInsertMaterial!=null?w.openingInsertMaterial:glass?d.glass:d.door;
                var rot=Orientation(w,WallFace.A);var pick=new Pick{wall=w,surface=Surface.Insert};
                void Leaf(float a0,float a1,float pivotT,string suffix){
                    if(a1-a0<.015f||hi-lo<.015f)return;
                    var triangles=new List<Triangle>();var leaf=new Builder(fallback,triangles){design=d};
                    float thickness=glass?.004f:.018f;
                    BoxLocal(leaf,new Vector3(a0-pivotT,0,-thickness),new Vector3(a1-pivotT,hi-lo,thickness),material,pick);
                    if(w.openingStyle==WorkshopOpeningStyle.Shutter){
                        for(float y=.12f;y<hi-lo-.04f;y+=.15f)BoxLocal(leaf,new Vector3(a0-pivotT+.006f,y,thickness-.003f),new Vector3(a1-pivotT-.006f,y+.018f,thickness+.012f),material,pick);
                    }
                    var part=leaf.Finish(label+suffix);part.matrix=Matrix4x4.TRS(Point(w,pivotT,glassInset,lo),rot,Vector3.one);result.inserts.Add(part);
                    foreach(var tri in triangles){var t=tri;t.a=part.matrix.MultiplyPoint3x4(t.a);t.b=part.matrix.MultiplyPoint3x4(t.b);t.c=part.matrix.MultiplyPoint3x4(t.c);result.picks.Add(t);}
                }
                if(doubleDoor){float mid=(left+right)*.5f;Leaf(left,mid-.006f,left,"_LeftLeaf");Leaf(mid+.006f,right,right,"_RightLeaf");}
                else Leaf(left,right,w.kind==WallKind.Door?left:(left+right)*.5f,glass?"_Glass":"_Leaf");
            }
            BuildWallDetails(d,b,holesByLine,bays);
            b.detailAnchor=null; // Shopfronts and their inserts retain the original fit.
            foreach(var lead in d.walls)if(lead!=null&&lead.hasShop&&lead.shop!=null)BuildShop(d,b,lead);
            int fittedPicks=result.picks.Count;
            b.BeginFittedGeometry();
            BuildExtensions(d,b,bays);
            result.shell=b.Finish("Combined shell");
            // Only explicitly painted ground is baked; unpainted ground uses the
            // world surface library. The editor may supply a preview fallback.
            var gb=new Builder(fallback,result.picks){visible=visible};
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
            b.FitShell(shellVertices,fit);
            result.shell.mesh.vertices=shellVertices;result.shell.mesh.RecalculateBounds();
            if(shellVertices.Length>0){result.shell.mesh.RecalculateNormals();result.shell.mesh.RecalculateTangents();}
            foreach(var part in result.inserts)FitPart(part,fit);
            for(int i=0;i<fittedPicks;i++){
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
        // Exterior topology is derived from closed exterior wall runs, rather
        // than copied floor cells (which can include an unbuilt rear extension).
        internal sealed class ExteriorTopology{
            readonly Dictionary<Vector3Int,WorkshopWall> walls=new Dictionary<Vector3Int,WorkshopWall>();
            readonly HashSet<Vector2Int> interior=new HashSet<Vector2Int>();
            internal bool HasClosedShell {get; private set;}
            internal bool Encloses(Vector2Int cell)=>interior.Contains(cell);
            internal ExteriorTopology(WorkshopDesign d,int level){
                var data=d.Snapshot(level);
                foreach(var w in data.walls)if(w!=null&&w.exterior)walls[new Vector3Int(w.x,w.y,w.vertical?1:0)]=w;
                var outside=new HashSet<Vector2Int>();var queue=new Queue<Vector2Int>();
                void Visit(Vector2Int p){if(p.x< -1||p.y< -1||p.x>d.width||p.y>d.depth||!outside.Add(p))return;queue.Enqueue(p);}
                Visit(new Vector2Int(-1,-1));
                while(queue.Count>0){
                    var p=queue.Dequeue();
                    if(!walls.ContainsKey(new Vector3Int(p.x,p.y,1)))Visit(p+Vector2Int.left);
                    if(!walls.ContainsKey(new Vector3Int(p.x+1,p.y,1)))Visit(p+Vector2Int.right);
                    if(!walls.ContainsKey(new Vector3Int(p.x,p.y,0)))Visit(p+Vector2Int.down);
                    if(!walls.ContainsKey(new Vector3Int(p.x,p.y+1,0)))Visit(p+Vector2Int.up);
                }
                for(int x=0;x<d.width;x++)for(int y=0;y<d.depth;y++){
                    var p=new Vector2Int(x,y);if(!outside.Contains(p))interior.Add(p);
                }
                HasClosedShell=interior.Count>0;
                // Incomplete shells use the footprint as a temporary fallback.
                if(interior.Count==0)foreach(var f in data.floors)if(f!=null)interior.Add(new Vector2Int(f.x,f.y));
            }
            WorkshopWall Get(int x,int y,bool vertical){walls.TryGetValue(new Vector3Int(x,y,vertical?1:0),out var w);return w;}
            internal bool FinishOutside(WorkshopWall w,out Vector3 normal){
                bool a=interior.Contains(w.Start),z=interior.Contains(w.Start-(w.vertical?Vector2Int.right:Vector2Int.up));
                normal=Normal(w)*(w.vertical?(a?1:-1):(a?-1:1));
                return w.exterior&&a!=z;
            }
            internal bool Outside(WorkshopWall w,out Vector3 normal){
                bool a=interior.Contains(w.Start),z=interior.Contains(w.Start-(w.vertical?Vector2Int.right:Vector2Int.up));
                normal=Normal(w)*(w.vertical?(a?1:-1):(a?-1:1));
                return w.exterior&&!w.partyWall&&a!=z;
            }
            internal bool Corner(Vector2Int p,out WorkshopWall h,out WorkshopWall v){
                h=null;v=null;
                bool sw=interior.Contains(p+new Vector2Int(-1,-1)),se=interior.Contains(p+new Vector2Int(0,-1)),nw=interior.Contains(p+new Vector2Int(-1,0)),ne=interior.Contains(p);
                if((sw?1:0)+(se?1:0)+(nw?1:0)+(ne?1:0)!=1)return false;
                h=Get(p.x-(sw||nw?1:0),p.y,false);v=Get(p.x,p.y-(sw||se?1:0),true);
                return h!=null&&v!=null&&Outside(h,out _)&&Outside(v,out _);
            }
        }
        // Shared vertical courses: both wings use one row index, with opposing
        // long/short alternating widths at a quoin. End height 0 means full height.
        internal static IEnumerable<(float lo,float hi,float width,float depth,bool bevel)> CornerCourses(WorkshopCornerDetail c,bool vertical,float from,float to,float wallHeight){
            float start=Mathf.Clamp(c.startHeight,0,wallHeight),end=c.endHeight<=0?to:Mathf.Min(to,c.endHeight);
            float lo=Mathf.Max(from,start);if(end<=lo+.0001f)yield break;
            float width=Mathf.Clamp(c.width,.06f,.45f),depth=Mathf.Clamp(c.projection,.003f,.12f);
            if(c.profile==WorkshopCornerProfile.Continuous||c.profile==WorkshopCornerProfile.Bevelled){
                yield return (lo,end,width,depth,c.profile==WorkshopCornerProfile.Bevelled);yield break;
            }
            float step=Mathf.Clamp(c.segmentHeight,.05f,.6f),gap=Mathf.Clamp(c.mortarGap,0,step*.35f);
            int i=Mathf.Max(0,Mathf.FloorToInt((lo-start)/step));
            for(float z=start+i*step;z<end-.0001f;z+=step,i++){
                float a=Mathf.Max(lo,z),b=Mathf.Min(end,z+step-gap);
                if(b<=a+.0001f)continue;
                bool longSide=((i&1)==0)^vertical^c.reverse;
                if(c.profile==WorkshopCornerProfile.Stepped){
                    float lip=Mathf.Min(.025f,(b-a)*.25f);
                    yield return (a,a+lip,width,depth,false);
                    yield return (a+lip,b-lip,width*.8f,depth*.6f,false);
                    yield return (b-lip,b,width,depth,false);
                }else{
                    float ratio=c.profile==WorkshopCornerProfile.StoneQuoins?.55f:.70f;
                    yield return (a,b,longSide?width:width*ratio,depth,false);
                }
            }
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
        // Normalised bottom, top, bottom projection and top projection.
        internal static IEnumerable<Vector4> PlinthSegments(PlinthProfile profile){
            switch(profile){
                case PlinthProfile.Chamfered:
                    yield return new Vector4(0,.78f,1,1);
                    yield return new Vector4(.78f,1,1,.18f);break;
                case PlinthProfile.Stepped:
                    yield return new Vector4(0,.6f,1,1);
                    yield return new Vector4(.6f,.8f,.7f,.7f);
                    yield return new Vector4(.8f,1,.4f,.4f);break;
                case PlinthProfile.Rounded:
                    yield return new Vector4(0,.72f,1,1);
                    yield return new Vector4(.72f,.86f,1,.89f);
                    yield return new Vector4(.86f,.96f,.89f,.6f);
                    yield return new Vector4(.96f,1,.6f,.2f);break;
                case PlinthProfile.Banded:
                    yield return new Vector4(0,.15f,1,1);
                    yield return new Vector4(.15f,.7f,.75f,.75f);
                    yield return new Vector4(.7f,.84f,.46f,.46f);
                    yield return new Vector4(.84f,1,1,1);break;
                case PlinthProfile.Recessed:
                    yield return new Vector4(0,.10f,1,1);
                    yield return new Vector4(.10f,.9f,.25f,.25f);
                    yield return new Vector4(.9f,1,1,1);break;
                default:yield return new Vector4(0,1,1,1);break;
            }
        }
        internal static float ShopProjection(ShopFront s,Surface surface){
            float old=Mathf.Max(.03f,s.projection);
            if(s.surroundOnly&&s.independentProjections){
                float value=surface switch{
                    Surface.ShopPanel=>s.panelProjection,Surface.ShopPilaster=>s.pillarProjection,
                    Surface.ShopFrame=>s.frameProjection,Surface.ShopFascia=>s.fasciaProjection,
                    Surface.ShopCornice=>s.corniceProjection,Surface.ShopStallriser=>s.stallriserProjection,
                    Surface.ShopHousing=>Mathf.Min(.3f,s.fasciaProjection+.065f),_=>s.frameProjection};
                return Mathf.Clamp(value,.0015f,.30f);
            }
            return surface switch{Surface.ShopPanel=>old*.65f,Surface.ShopPilaster=>old+.015f,
                Surface.ShopCornice=>old+.04f,Surface.ShopStallriser=>old*.8f,
                Surface.ShopHousing=>old+.065f,_=>old};
        }
        // Cross sections expressed across the strip width and normalised relief.
        internal static Vector2[] ShopProfile(ShopTrimProfile profile,float amount){
            Vector2[] points;
            switch(profile){
                case ShopTrimProfile.Bevelled:points=new[]{new Vector2(0,.3f),new Vector2(.2f,1),new Vector2(.8f,1),new Vector2(1,.3f)};break;
                case ShopTrimProfile.Rounded:
                    points=new Vector2[9];for(int i=0;i<points.Length;i++){
                        float t=i/(float)(points.Length-1);
                        points[i]=new Vector2(t,.25f+.75f*Mathf.Sin(t*Mathf.PI));
                    }break;
                case ShopTrimProfile.Stepped:points=new[]{new Vector2(0,.3f),new Vector2(.15f,.3f),new Vector2(.15f,.65f),new Vector2(.3f,.65f),new Vector2(.3f,1),new Vector2(.7f,1),new Vector2(.7f,.65f),new Vector2(.85f,.65f),new Vector2(.85f,.3f),new Vector2(1,.3f)};break;
                case ShopTrimProfile.Fluted:
                    points=new Vector2[19];for(int i=0;i<points.Length;i++){
                        float t=i/(float)(points.Length-1);
                        points[i]=new Vector2(t,1-.45f*Mathf.Pow(Mathf.Sin(t*3*Mathf.PI),2));
                    }break;
                default:points=new[]{new Vector2(0,1),new Vector2(1,1)};break;
            }
            for(int i=0;i<points.Length;i++)points[i].y=Mathf.Lerp(1,points[i].y,Mathf.Clamp01(amount));
            return points;
        }
        // Both the sign and the mesh use this exact facade projection before boundary fitting.
        static float ShopDepth(WorkshopDesign d,ShopFront s,Vector3 origin,Vector3 n,float depth){
            float reach=n.x>0?d.width-origin.x:n.x<0?origin.x:n.y>0?d.depth-origin.y:origin.y;
            float available=reach<0?BoundaryFit.ShopAllowance:Mathf.Max(.002f,reach-BoundaryClearance);
            float max= Mathf.Max(.03f,s.projection)+.065f;
            if(s.surroundOnly&&s.independentProjections)
                max=Mathf.Max(.0015f,Mathf.Max(s.panelProjection,s.pillarProjection,s.frameProjection,s.fasciaProjection,s.corniceProjection,s.stallriserProjection,s.style==1?Mathf.Min(.30f,s.pillarProjection+.02f):0,s.shutters?Mathf.Min(.30f,s.fasciaProjection+.065f):0));
            if(s.manual&&s.pieces!=null)foreach(var piece in s.pieces)if(!piece.hidden&&s.Visible(piece.part))max=Mathf.Max(max,piece.depth);
            return Mathf.Min(depth,available*depth/Mathf.Max(depth,max));
        }
        // Use the same actual cutout bounds as the wall mesh, including alignment and borrowed tiles.
        internal static List<(float l,float r,float low,float high,bool window)> ShopOpenings(WorkshopDesign d,WorkshopWall lead,ShopFront s){
            var holes=new List<(float l,float r,float low,float high,bool window)>();
            if(!s.surroundOnly)return holes;
            foreach(var w in d.walls){
                if(w==null||w.kind==WallKind.Solid||w.openingOffset>0||!WorkshopOpenings.SameLine(lead,w))continue;
                Opening(d,w,0,d.Span(w),out float l,out float r,out float low,out float high);
                float offset=WorkshopOpenings.Along(w)-WorkshopOpenings.Along(lead);
                l+=offset;r+=offset;
                if(r<.001f||l>s.span-.001f)continue;
                holes.Add((l,r,low,high,w.kind==WallKind.Window));
            }
            holes.Sort((a,b)=>a.l.CompareTo(b.l));return holes;
        }
        internal static void SignBounds(ShopFront s,out float mid,out float width){
            float span=s.span+2*s.overhang;
            width=s.signWidth>0?Mathf.Clamp(s.signWidth,.05f,span):span;
            float shift=(span-width)*.5f;
            mid=s.span*.5f+Mathf.Clamp(s.signOffset,-shift,shift);
        }
        // The authored rectangle is the visible face. Frame width is an
        // outward extension, independent of both face dimensions and lettering.
        static float FrameWidth(ShopFront s)=>
            s.framed&&s.Visible(FrontPart.Border)?Mathf.Clamp(s.borderWidth,.002f,.15f):0;
        static float FaceDepth(ShopFront s,float z)=>z-Mathf.Clamp(s.borderDepth,0,z*.85f);
        static void ShopHeader(WorkshopDesign d,ShopFront s,List<(float l,float r,float low,float high,bool window)> holes,out float head,out float cornice){
            head=d.wallHeight-s.fascia;cornice=s.cornice;
            if(!s.surroundOnly)return;
            head+=s.headerOffset;
            foreach(var h in holes)head=Mathf.Max(head,h.high);
            cornice=s.Visible(FrontPart.Cornice)?Mathf.Min(cornice,Mathf.Max(0,d.wallHeight+s.raiseTop-head-.025f)):0;
        }
        internal static void BakeSigns(WorkshopDesign d,Transform parent,bool editorPreview=false){
            var fit=new BoundaryFit(d);
            var topology=new ExteriorTopology(d,d.activeStorey);
            foreach(var lead in d.walls){
                if(lead==null||!lead.hasShop||lead.shop==null||!lead.shop.lettering)continue;
                var s=lead.shop;
                if(!WorkshopShopfront.Intact(d,lead,s)||!topology.Outside(lead,out var n))continue;
                var origin=new Vector3(lead.x,lead.y,0)+n*d.Thickness(lead)*.5f;
                float z=ShopDepth(d,s,origin,n,ShopProjection(s,Surface.ShopFascia));
                ShopHeader(d,s,ShopOpenings(d,lead,s),out float head,out float cornice);
                SignBounds(s,out float mid,out float width);
                float top=d.wallHeight+s.raiseTop-cornice;
                if(s.manual){
                    var anchor=s.pieces?.Find(p=>p.part==FrontPart.Fascia&&!p.hidden);
                    if(anchor==null)continue;
                    head=anchor.bottom;top=head+anchor.height;mid=anchor.x+anchor.width*.5f;width=anchor.width;
                    z=ShopDepth(d,s,origin,n,anchor.depth);
                }
                if(!s.Visible(FrontPart.Fascia)||top<=head)continue;
                if(z>0&&FrameWidth(s)>0)z=FaceDepth(s,z);
                var centre=origin+Direction(lead)*mid+n*z+Vector3.back*((head+top)*.5f);
                var go=new GameObject("Shop lettering");
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go,parent.gameObject.scene);
                go.transform.SetParent(parent,false);
                go.transform.localPosition=fit.Map(centre)+n*.0015f;
                go.transform.localRotation=Quaternion.LookRotation(-n,Vector3.back);
                var sign=go.AddComponent<ShopSign>();
                sign.settings=s.Copy();sign.previewSource=editorPreview?lead:null;if(!editorPreview)sign.settings.previewText=null;
                if(s.signMode!=ShopSignMode.Legacy){sign.size=new Vector2(width,top-head);continue;}
                sign.size=new Vector2(Mathf.Max(.01f,width-.24f),Mathf.Max(s.surroundOnly?.01f:.04f,(top-head)*.8f))*Mathf.Clamp(s.letteringScale<=0?1:s.letteringScale,.1f,1);
                go.transform.localPosition+=go.transform.right*s.letteringOffset.x+go.transform.up*s.letteringOffset.y;
            }
        }
        internal static List<Vector2> ShopFrontUVs(WorkshopDesign d,WorkshopWall lead){
            var corners=new List<Vector2>();
            BuildShop(d,null,lead,corners);
            return corners;
        }
        internal static List<FrontPiece> EditableFront(WorkshopDesign d,WorkshopWall lead){
            var pieces=new List<FrontPiece>();BuildShop(d,null,lead,null,pieces);return pieces;
        }
        static void BuildShop(WorkshopDesign d,Builder b,WorkshopWall lead,List<Vector2> corners=null,List<FrontPiece> record=null){
            var s=lead.shop;
            if(!WorkshopShopfront.Intact(d,lead,s))return;
            var topology=new ExteriorTopology(d,d.activeStorey);
            if(!topology.Outside(lead,out var n))return;
            var axis=Direction(lead);
            var origin=new Vector3(lead.x,lead.y,0)+n*d.Thickness(lead)*.5f;
            float H=d.wallHeight+s.raiseTop;
            var holes=ShopOpenings(d,lead,s);
            ShopHeader(d,s,holes,out float head,out float cornice);
            float depthFront=Mathf.Max(.03f,s.projection);
            var trim=s.trim?s.trim:d.frame;
            float Projection(Surface surface)=>ShopProjection(s,surface);
            void Panel(float a,float c,float low,float high,float depth,Material material,Surface surface,bool horizontal=false,bool profiled=false,FrontPiece piece=null,float frameWidth=0){
                var kind=(FrontPart)((int)surface-(int)Surface.ShopFascia);
                if(c-a<.001f||high-low<.001f||!s.Visible(kind))return;
                var shape=piece!=null?piece.profile:!profiled?ShopTrimProfile.Square:surface==Surface.ShopPilaster?s.pillarProfile:s.frameProfile;
                float amount=piece!=null?piece.relief:surface==Surface.ShopPilaster?s.pillarProfileAmount:s.frameProfileAmount;
                if(record!=null){
                    record.Add(new FrontPiece{part=kind,x=a,bottom=low,width=c-a,height=high-low,depth=depth,horizontal=horizontal,profile=shape,relief=amount});
                    return;
                }
                float z=ShopDepth(d,s,origin,n,depth);
                if(z<=0&&kind==FrontPart.Border)return;
                if(z>0&&kind==FrontPart.Fascia&&FrameWidth(s)>0){
                    float width=FrameWidth(s);
                    Panel(a-width,c+width,low-width,high+width,depth,s.borderMaterial?s.borderMaterial:trim,Surface.ShopBorder,frameWidth:width);
                    z=FaceDepth(s,z);
                    shape=ShopTrimProfile.Square;
                }
                var pick=new Pick{wall=lead,piece=piece,surface=surface,face=Vector3.Dot(n,Normal(lead))>0?WallFace.A:WallFace.B};
                Vector3 P(float u,float h,float v)=>origin+axis*u+n*v+Vector3.back*h;
                FrontUV Rule(ShopFace face)=>piece?.faces?.Find(f=>f.face==face)??s.faces?.Find(f=>f.part==kind&&f.face==face);
                var front=Rule(ShopFace.Front);var bevel=Rule(ShopFace.Bevel)??front;
                var side=Rule(ShopFace.Side);var cap=Rule(ShopFace.Cap);
                Vector2 MapFront(Vector3 p,FrontUV rule){
                    float u=Vector3.Dot(p-origin,axis);
                    var fit=new Vector2((u-a)/(c-a),(-p.z-low)/(high-low));
                    float x=(u+.025f)/(s.span+.05f);
                    var shared=new Vector2(Vector3.Dot(n,Normal(lead))>0?1-x:x,-p.z/H);
                    var original=s.sharedFrontUV?shared:fit;
                    return rule?.Map(original,new Vector2(u-a,-p.z-low),fit)??original;
                }
                Vector2 Face(Vector3 p)=>MapFront(p,front);
                Vector2 Slope(Vector3 p)=>MapFront(p,bevel);
                Vector2 Side(Vector3 p){
                    var rule=horizontal?cap:side;
                    var v=new Vector2(Vector3.Dot(p-origin,n),-p.z-low);
                    var original=new Vector2(Vector3.Dot(p,n),-p.z);
                    return rule?.Map(original,v,new Vector2(v.x/z,v.y/(high-low)))??original;
                }
                Vector2 Top(Vector3 p){
                    var rule=horizontal?side:cap;
                    var v=new Vector2(Vector3.Dot(p-origin,axis)-a,Vector3.Dot(p-origin,n));
                    var original=new Vector2(Vector3.Dot(p,axis),Vector3.Dot(p,n));
                    return rule?.Map(original,v,new Vector2(v.x/(c-a),v.y/z))??original;
                }
                if(kind==FrontPart.Border){
                    // Concentric rectangles share their mitres. Close the outside
                    // back to the wall and the inside down to the sign face.
                    float inset=frameWidth>0?frameWidth:Mathf.Clamp(s.borderWidth,.002f,.45f*Mathf.Min(c-a,high-low));
                    float baseZ=FaceDepth(s,z);
                    var path=ShopProfile(s.borderProfile,1);
                    Vector3 Corner(int i,Vector2 point){
                        float shift=inset*point.x;
                        return P(i==0||i==3?a+shift:c-shift,i<2?low+shift:high-shift,Mathf.Lerp(baseZ,z,point.y));
                    }
                    for(int edge=0;edge<4;edge++){
                        int next=(edge+1)%4;
                        var outward=edge==0?Vector3.forward:edge==1?axis:edge==2?Vector3.back:-axis;
                        Func<Vector3,Vector2> map=edge%2==0?(Func<Vector3,Vector2>)Top:Side;
                        void Band(Vector2 from,Vector2 to,Vector3 normal,Func<Vector3,Vector2> uvMap){
                            var p0=Corner(edge,from);var p1=Corner(next,from);
                            var p2=Corner(next,to);var p3=Corner(edge,to);
                            if(corners!=null){
                                if(from.x!=to.x){corners.Add(uvMap(p0));corners.Add(uvMap(p1));corners.Add(uvMap(p2));corners.Add(uvMap(p3));}
                            }else if((p3-p0).sqrMagnitude>1e-12f)b.Quad(p0,p1,p2,p3,normal,material,pick,uvMap);
                        }
                        for(int j=1;j<path.Length;j++){
                            var prev=path[j-1];var curr=path[j];
                            if(prev.x==curr.x)Band(prev,curr,curr.y>prev.y?outward:-outward,map);
                            else Band(prev,curr,n,prev.y==curr.y?(Func<Vector3,Vector2>)Face:Slope);
                        }
                        var outer=Corner(edge,path[0]);var end=Corner(next,path[0]);
                        if(corners==null)b.Quad(P(edge==0||edge==3?a:c,edge<2?low:high,0),
                            P(next==0||next==3?a:c,next<2?low:high,0),end,outer,outward,material,pick,map);
                        Band(path[path.Length-1],new Vector2(1,0),-outward,map);
                    }
                    return;
                }
                if(profiled&&shape!=ShopTrimProfile.Square&&amount>0){
                    var profile=ShopProfile(shape,amount);
                    Vector3 Q(float u,float t,float v)=>horizontal?P(Mathf.Lerp(a,c,t),Mathf.Lerp(low,high,u),v):P(Mathf.Lerp(a,c,u),Mathf.Lerp(low,high,t),v);
                    Vector3 cross=horizontal?Vector3.back:axis,longitudinal=horizontal?axis:Vector3.back;
                    // Return to a full rectangular section at both connections. Relief runs
                    // between the two short transitions, never shortening the rail or post.
                    float collar=Mathf.Min(.24f,.012f/(horizontal?c-a:high-low));
                    // A stepped profile has vertical risers. Keep a tiny finite
                    // width at both ends so the return quads cannot collapse.
                    for(int j=1;j<profile.Length;j++)if(profile[j].x==profile[j-1].x){
                        profile[j-1].x-=.003f;profile[j].x+=.003f;
                    }
                    float[] cuts={0,collar,1-collar,1};
                    Vector3 Ring(Vector2 pt,int k)=>Q(pt.x,cuts[k],k==0||k==3?z:pt.y*z);
                    for(int i=1;i<profile.Length;i++){
                        var x=profile[i-1];var y=profile[i];
                        Func<Vector3,Vector2> uv=Mathf.Approximately(x.y,y.y)?Face:Slope;
                        for(int k=0;k<3;k++){
                            var p=Ring(x,k);var q=Ring(y,k);var r1=Ring(y,k+1);var t=Ring(x,k+1);
                            if(corners!=null){corners.Add(uv(p));corners.Add(uv(q));corners.Add(uv(r1));corners.Add(uv(t));continue;}
                            var normal=Vector3.Cross(q-p,t-p);
                            if(Vector3.Dot(normal,n)<0)normal=-normal;
                            b.Quad(p,q,r1,t,normal.normalized,material,pick,uv);
                        }
                    }
                    if(corners!=null)return;
                    for(int k=0;k<3;k++){
                        b.Quad(Q(0,cuts[k],0),Ring(profile[0],k),Ring(profile[0],k+1),Q(0,cuts[k+1],0),-cross,material,pick,horizontal?(Func<Vector3,Vector2>)Top:Side);
                        var last=profile[profile.Length-1];
                        b.Quad(Q(1,cuts[k],0),Q(1,cuts[k+1],0),Ring(last,k+1),Ring(last,k),cross,material,pick,horizontal?(Func<Vector3,Vector2>)Top:Side);
                    }
                    b.Quad(Q(0,0,0),Q(1,0,0),Q(1,0,z),Q(0,0,z),-longitudinal,material,pick,horizontal?(Func<Vector3,Vector2>)Side:Top);
                    b.Quad(Q(0,1,0),Q(0,1,z),Q(1,1,z),Q(1,1,0),longitudinal,material,pick,horizontal?(Func<Vector3,Vector2>)Side:Top);
                    return;
                }
                var l=P(a,low,z);var r=P(c,low,z);var lt=P(a,high,z);var rt=P(c,high,z);
                if(corners!=null){
                    corners.Add(Face(l));corners.Add(Face(r));corners.Add(Face(rt));corners.Add(Face(lt));
                    return;
                }
                b.Quad(l,r,rt,lt,n,material,pick,Face);
                b.Quad(P(a,low,0),l,lt,P(a,high,0),-axis,material,pick,Side);
                b.Quad(r,P(c,low,0),P(c,high,0),rt,axis,material,pick,Side);
                b.Quad(lt,rt,P(c,high,0),P(a,high,0),Vector3.back,material,pick,Top);
                b.Quad(l,r,P(c,low,0),P(a,low,0),Vector3.forward,material,pick,Top);
            }
            if(s.manual){
                foreach(var piece in s.pieces){
                    if(piece.hidden)continue;
                    var surface=(Surface)((int)Surface.ShopFascia+(int)piece.part);
                    var material=piece.material?piece.material:WorkshopShopfront.SectionMaterial(d,s,surface);
                    for(int i=0;i<Mathf.Clamp(piece.count,1,64);i++){
                        float x=piece.x+i*piece.step.x,y=piece.bottom+i*piece.step.y;
                        Panel(x,x+piece.width,y,y+piece.height,piece.depth,material,surface,piece.horizontal,true,piece);
                    }
                }
                return;
            }
            SignBounds(s,out float mid,out float signWidth);
            float signLeft=mid-signWidth*.5f,signRight=mid+signWidth*.5f;
            Panel(signLeft,signRight,head,H-cornice,Projection(Surface.ShopFascia),s.sign?s.sign:trim,Surface.ShopFascia);
            float borderRise=s.Visible(FrontPart.Fascia)&&H-cornice-head>=.001f&&ShopDepth(d,s,origin,n,Projection(Surface.ShopFascia))>0?FrameWidth(s):0;
            // Rest the generated cornice above the outward frame. Manual cornices
            // retain their authored coordinates.
            Panel(s.linkCornice?signLeft-borderRise:-s.overhang,s.linkCornice?signRight+borderRise:s.span+s.overhang,
                H-cornice+borderRise,H+borderRise,Projection(Surface.ShopCornice),s.corniceMaterial?s.corniceMaterial:trim,Surface.ShopCornice);
            if(s.surroundOnly){
                // All trim lies on solid wall outside the cutouts. Clip to the frontage,
                // and subtract every opening even when an opening crosses the run edge.
                void Clipped(float a,float c,float low,float high,float depth,Material mat,Surface surface,int index=0,bool horizontal=false,bool profiled=false){
                    if(index==0){a=Mathf.Max(0,a);c=Mathf.Min(s.span,c);low=Mathf.Max(0,low);high=Mathf.Min(head,high);}
                    if(c-a<.001f||high-low<.001f)return;
                    for(int i=index;i<holes.Count;i++){
                        var h=holes[i];
                        float l=Mathf.Max(a,h.l),r=Mathf.Min(c,h.r),b0=Mathf.Max(low,h.low),t=Mathf.Min(high,h.high);
                        if(r<=l||t<=b0)continue;
                        Clipped(a,l,low,high,depth,mat,surface,i+1,horizontal,profiled);
                        Clipped(r,c,low,high,depth,mat,surface,i+1,horizontal,profiled);
                        Clipped(l,r,low,b0,depth,mat,surface,i+1,horizontal,profiled);
                        Clipped(l,r,t,high,depth,mat,surface,i+1,horizontal,profiled);
                        return;
                    }
                    Panel(a,c,low,high,depth,mat,surface,horizontal,profiled);
                }
                float border=Mathf.Max(.001f,s.frame);
                var pillar=s.pilasterMaterial?s.pilasterMaterial:trim;
                var baseMat=s.stallriserMaterial?s.stallriserMaterial:trim;
                var panelMat=s.panelMaterial?s.panelMaterial:trim;
                void Infill(float a,float c,float low,float high)=>Clipped(a,c,low,high,Projection(Surface.ShopPanel),panelMat,Surface.ShopPanel);
                void Pier(float a,float c,bool left,bool right){
                    a=Mathf.Clamp(a,0,s.span);c=Mathf.Clamp(c,0,s.span);
                    float width=Mathf.Min(s.pier,c-a);
                    if(width<.001f){Infill(a,c,0,head);return;}
                    float start=left?a:right?c-width:(a+c-width)*.5f;
                    // Split backing at the actual pillar footprint so equal projections cannot z-fight.
                    bool cap=s.style==1;float capLow=cap?Mathf.Max(0,head-.12f):head;
                    float capA=cap?Mathf.Max(a,start-.025f):start,capC=cap?Mathf.Min(c,start+width+.025f):start+width;
                    Infill(a,start,0,capLow);Infill(start+width,c,0,capLow);
                    Infill(a,capA,capLow,head);Infill(capC,c,capLow,head);
                    Clipped(start,start+width,0,capLow,Projection(Surface.ShopPilaster),pillar,Surface.ShopPilaster,profiled:true);
                    if(cap)Clipped(capA,capC,capLow,head,Mathf.Min(.30f,Projection(Surface.ShopPilaster)+.02f),pillar,Surface.ShopPilaster,profiled:true);
                }
                float end=0;
                for(int i=0;i<holes.Count;i++){
                    var h=holes[i];
                    float leftBorder=Mathf.Min(border,Mathf.Max(0,(h.l-(i==0?0:holes[i-1].r))*(i==0?1:.5f)));
                    float rightBorder=Mathf.Min(border,Mathf.Max(0,((i==holes.Count-1?s.span:holes[i+1].l)-h.r)*(i==holes.Count-1?1:.5f)));
                    // Side trim reserves space before locating pilasters in the remaining gap.
                    Pier(end,h.l-leftBorder,i==0,false);
                    float a=h.l,c=h.r,low=h.low,high=h.high;
                    if(h.window)Clipped(a,c,0,Mathf.Max(0,low-border),Projection(Surface.ShopStallriser),baseMat,Surface.ShopStallriser);
                    Clipped(a-leftBorder,a,low,high,Projection(Surface.ShopFrame),trim,Surface.ShopFrame,profiled:true);
                    Clipped(c,c+rightBorder,low,high,Projection(Surface.ShopFrame),trim,Surface.ShopFrame,profiled:true);
                    Clipped(a-leftBorder,c+rightBorder,high,high+border,Projection(Surface.ShopFrame),trim,Surface.ShopFrame,horizontal:true,profiled:true);
                    if(low>0){
                        Clipped(a-leftBorder,c+rightBorder,low-border,low,Projection(Surface.ShopFrame),trim,Surface.ShopFrame,horizontal:true,profiled:true);
                        if(h.window){
                            Clipped(a-leftBorder,a,0,low-border,Projection(Surface.ShopFrame),trim,Surface.ShopFrame,profiled:true);
                            Clipped(c,c+rightBorder,0,low-border,Projection(Surface.ShopFrame),trim,Surface.ShopFrame,profiled:true);
                        }
                    }
                    float infillLow=high+border;
                    if(s.shutters&&h.window){
                        float housingTop=Mathf.Min(head,infillLow+.10f);
                        Clipped(a-leftBorder,c+rightBorder,infillLow,housingTop,Projection(Surface.ShopHousing),s.shutterHousingMaterial?s.shutterHousingMaterial:trim,Surface.ShopHousing);
                        infillLow=housingTop;
                    }
                    Infill(a-leftBorder,c+rightBorder,infillLow,head);
                    end=Mathf.Max(end,c+rightBorder);
                }
                if(holes.Count==0){
                    Pier(0,s.pier,true,false);Infill(s.pier,s.span-s.pier,0,head);Pier(s.span-s.pier,s.span,false,true);
                }else Pier(end,s.span,false,true);
                for(int i=1;i<=s.extraPillars;i++){
                    float x=s.span*i/(s.extraPillars+1f);
                    Clipped(x-s.pier*.5f,x+s.pier*.5f,0,head,Projection(Surface.ShopPilaster)+.002f,pillar,Surface.ShopPilaster,profiled:true);
                }
                foreach(var h in holes)if(h.window){
                    float w=Mathf.Min(border,(h.r-h.l)/(s.verticalBars+1), (h.high-h.low)/(s.horizontalBars+1));
                    for(int i=1;i<=s.verticalBars;i++){
                        float x=Mathf.Lerp(h.l,h.r,i/(s.verticalBars+1f));
                        Panel(x-w*.5f,x+w*.5f,h.low,h.high,Projection(Surface.ShopFrame),trim,Surface.ShopFrame,false,true);
                    }
                    for(int i=1;i<=s.horizontalBars;i++){
                        float y=Mathf.Lerp(h.low,h.high,i/(s.horizontalBars+1f));
                        Panel(h.l,h.r,y-w*.5f,y+w*.5f,Projection(Surface.ShopFrame)+.001f,trim,Surface.ShopFrame,true,true);
                    }
                }
                return;
            }
            foreach(int index in new[]{0,s.door,s.door+s.doorSpan,s.span}){
                float start=Mathf.Clamp(index-s.pier*.5f,0,s.span-s.pier);
                Panel(start,start+s.pier,0,head,depthFront+.015f,s.pilasterMaterial?s.pilasterMaterial:trim,Surface.ShopPilaster);
                if(s.style==1)Panel(start-.025f,start+s.pier+.025f,head-.12f,head,depthFront+.035f,s.pilasterMaterial?s.pilasterMaterial:trim,Surface.ShopPilaster);
            }
            void Display(float start,float end){
                float a=start+(start==0?s.pier:s.pier*.5f),c=end-(end==s.span?s.pier:s.pier*.5f);
                Panel(a,c,0,s.baseHeight,depthFront*.8f,s.stallriserMaterial?s.stallriserMaterial:trim,Surface.ShopStallriser);
                if(s.transom)Panel(a,c,head-.34f,head-.34f+s.frame,depthFront*.65f,trim,Surface.ShopFrame);
                for(int j=1;j<s.divisions;j++){
                    float u=Mathf.Lerp(a,c,j/(float)s.divisions);
                    Panel(u-s.frame*.5f,u+s.frame*.5f,s.baseHeight,head,depthFront*.7f,trim,Surface.ShopFrame);
                }
                if(s.shutters){
                    Panel(a,c,head-.10f,head,depthFront+.065f,s.shutterHousingMaterial?s.shutterHousingMaterial:trim,Surface.ShopHousing);
                    if(s.closed)Panel(a,c,0,head-.10f,depthFront+.04f,s.shutter?s.shutter:trim,Surface.ShopShutter);
                }
            }
            Display(0,s.door);Display(s.door+s.doorSpan,s.span);
        }
        // Anchor the normal coordinate to the unprojected wall face, and any
        // projecting end/mitre to the corresponding unadorned run endpoint.
        // Along-wall coordinates within the run still fit with the wall/opening.
        static Func<Vector3,Vector3> DetailAnchor(WorkshopWall w,Vector3 n,float depth,float start,float end){
            var origin=new Vector3(w.x,w.y,0);var dir=Direction(w);
            return p=>{
                float along=Vector3.Dot(p-origin,dir),side=Vector3.Dot(p-origin,n);
                return p+dir*(Mathf.Clamp(along,start,end)-along)+n*(depth-side);
            };
        }
        static void BuildWallDetails(WorkshopDesign d,Builder b,Dictionary<(bool vertical,int line),List<(float l,float r,float low,float high)>> holes,List<BayRun> validBays){
            var settings=d.WallDetail;
            if(settings.topBand?.enabled!=true&&settings.bottomBand?.enabled!=true&&!settings.corners&&!settings.plinth&&!d.walls.Exists(w=>w!=null&&w.overridePlinth)&&!settings.stringCourse&&d.CornerOverrides.Count==0){BuildOpeningDetails(d,b,new ExteriorTopology(d,d.activeStorey),validBays);return;}
            var topology=new ExteriorTopology(d,d.activeStorey);
            bool Outside(WorkshopWall w,out Vector3 normal)=>topology.Outside(w,out normal);
            bool Corner(Vector2Int p,out WorkshopWall h,out WorkshopWall v)=>topology.Corner(p,out h,out v);
            // The trim depth is authored independently of the structural boundary fit.
            float Projection(WorkshopWall w,Vector3 n,float requested){
                return Mathf.Clamp(requested,.003f,.12f);
            }
            float Extension(WorkshopWall w,Vector2Int p,bool outer,float projection){
                if(!Corner(p,out var h,out var v))return 0;
                var other=w.vertical?h:v;
                Outside(other,out var normal);
                return d.Thickness(other)*.5f+(outer?Projection(other,normal,projection):0);
            }
            float H=d.wallHeight;

            // The shopfront supplies its own stall risers, plinth and pilasters.
            // Suppress overlapping masonry plinths only for intact storefronts.
            var shopWalls=WorkshopShopfront.CoveredWalls(d);
            float course=settings.stringCourse&&d.activeStorey+1<d.StoreyCount?Mathf.Clamp(settings.courseHeight,.03f,H*.25f):0;
            // Subtract all aligned opening intervals intersecting the detail's
            // vertical range, including openings shifted into adjacent cells.
            List<Vector2> Solid(WorkshopWall w,float start,float end,float low,float high,float clearance=0){
                var result=new List<Vector2>{new Vector2(start,end)};
                if(!holes.TryGetValue((w.vertical,w.vertical?w.x:w.y),out var line))return result;
                float origin=WorkshopOpenings.Along(w);
                foreach(var hole in line){
                    if(hole.high+clearance<=low+.0001f||hole.low-clearance>=high-.0001f)continue;
                    float l=hole.l-origin-clearance,r=hole.r-origin+clearance;
                    for(int i=result.Count-1;i>=0;i--){
                        var span=result[i];if(r<=span.x||l>=span.y)continue;
                        result.RemoveAt(i);if(l>span.x+.0001f)result.Add(new Vector2(span.x,Mathf.Min(l,span.y)));
                        if(r<span.y-.0001f)result.Add(new Vector2(Mathf.Max(r,span.x),span.y));
                    }
                }return result;
            }
            // Sweep a profile along exposed wall cells. Matching end sections
            // share a mitre at turns and use metre-based UVs along straight runs.
            void EdgeBand(WorkshopWall w,WorkshopWallBand band,bool top,float extendStart=0,float extendEnd=0){
                if(band?.enabled!=true||!Outside(w,out var n))return;
                var dir=Direction(w);
                float height=Mathf.Clamp(band.height,.03f,H*.5f),offset=Mathf.Clamp(band.offset,0,H-height);
                float bottom=top?H-offset-height:offset,upper=bottom+height;
                float depth=Mathf.Clamp(band.projection,.005f,.18f),half=d.Thickness(w)*.5f;
                var mat=band.material??d.cap??d.brick;
                var scale=band.tiling==Vector2.zero?Vector2.one:band.tiling;
                Vector2 UV(Vector3 p)=>Vector2.Scale(new Vector2(Vector3.Dot(p,dir),-p.z),scale)+band.uvOffset;
                Vector2 Flat(Vector3 p)=>Vector2.Scale(new Vector2(Vector3.Dot(p,dir),Vector3.Dot(p,n)),scale)+band.uvOffset;
                Vector2 EndUV(Vector3 p)=>Vector2.Scale(new Vector2(Vector3.Dot(p,n),-p.z),scale)+band.uvOffset;
                // The perpendicular wall normal determines convex vs concave.
                (float turn,bool joined) Join(bool start){
                    var point=start?w.Start:w.End;
                    var same=d.FindWall(point.x-(start&&!w.vertical?1:0),point.y-(start&&w.vertical?1:0),w.vertical);
                    if(same!=null&&Outside(same,out var adjacent)&&adjacent==n)return (0,true);
                    for(int i=0;i<2;i++){
                        var next=d.FindWall(point.x-(w.vertical?i:0),point.y-(w.vertical?0:i),!w.vertical);
                        if(next!=null&&Outside(next,out var side))return (Vector3.Dot(side,dir),true);
                    }
                    return (0,false);
                }
                var left=Join(true);var right=Join(false);
                float bevel=Mathf.Min(depth*.5f,height*.24f);
                var levels=new List<float>{bottom,upper};
                if(band.profile!=WallBandProfile.Square){levels.Add(bottom+bevel);levels.Add(upper-bevel);}
                if(holes.TryGetValue((w.vertical,w.vertical?w.x:w.y),out var line))
                    foreach(var hole in line){
                        if(hole.low>bottom&&hole.low<upper)levels.Add(hole.low);
                        if(hole.high>bottom&&hole.high<upper)levels.Add(hole.high);
                    }
                levels.Sort();
                for(int i=1;i<levels.Count;i++){
                    float lo=levels[i-1],hi=levels[i];if(hi-lo<.0001f)continue;
                    float DepthAt(float z){
                        if(band.profile==WallBandProfile.Stepped)
                            return (hi<=bottom+bevel||lo>=upper-bevel)?depth*.55f:depth;
                        return band.profile==WallBandProfile.Bevelled?depth-Mathf.Max(0,bevel-Mathf.Min(z-bottom,upper-z)):depth;
                    }
                    foreach(var span in Solid(w,0,1,lo,hi)){
                        bool joinL=span.x<.0001f&&left.joined,joinR=span.y>.9999f&&right.joined;
                        Vector3 At(bool start,float extra,float z){
                            float side=half+extra;
                            float t=start?span.x+(joinL?left.turn*side:span.x<.0001f?-extendStart:0):
                                span.y+(joinR?right.turn*side:span.y>.9999f?extendEnd:0);
                            return new Vector3(w.x,w.y,-z)+dir*t+n*side;
                        }
                        b.detailAnchor=DetailAnchor(w,n,half,
                            span.x+(joinL?left.turn*half:0),span.y+(joinR?right.turn*half:0));
                        float dl=DepthAt(lo),dh=DepthAt(hi);
                        var a=At(true,dl,lo);var c=At(false,dl,lo);var e=At(false,dh,hi);var g=At(true,dh,hi);
                        b.Quad(a,c,e,g,n,mat,default,UV,false);
                        if(!joinL)b.Quad(At(true,0,lo),a,g,At(true,0,hi),-dir,mat,default,EndUV,false);
                        if(!joinR)b.Quad(c,At(false,0,lo),At(false,0,hi),e,dir,mat,default,EndUV,false);
                        void CapEdge(float z,float outer,bool up){
                            float sample=z+(up?.0002f:-.0002f);
                            float inner=sample<bottom||sample>upper?0:
                                band.profile==WallBandProfile.Stepped&&(sample<bottom+bevel||sample>upper-bevel)?depth*.55f:outer;
                            var normal=up?Vector3.back:Vector3.forward;
                            if(inner<outer-.0001f)b.Quad(At(true,inner,z),At(false,inner,z),At(false,outer,z),At(true,outer,z),normal,mat,default,Flat,false);
                            // Close the exposed underside or sill where a hole ends within the band.
                            if(inner<=0||line==null)return;
                            foreach(var hole in line){
                                if(sample<=hole.low||sample>=hole.high)continue;
                                float l=Mathf.Max(span.x,hole.l-WorkshopOpenings.Along(w));
                                float r=Mathf.Min(span.y,hole.r-WorkshopOpenings.Along(w));
                                if(r-l<.0001f)continue;
                                Vector3 Lip(float t,float extra)=>new Vector3(w.x,w.y,-z)+dir*t+n*(half+extra);
                                b.Quad(Lip(l,0),Lip(r,0),Lip(r,inner),Lip(l,inner),normal,mat,default,Flat,false);
                            }
                        }
                        CapEdge(lo,dl,false);CapEdge(hi,dh,true);
                    }
                }
            }
            void StripDetail(WorkshopWall w,float start,float end,float low,float high,Material material,bool joinStart,bool joinEnd,bool cornerUV,float projection,bool bevel=false){
                if(end-start<.0001f||high-low<.0001f||!Outside(w,out var n))return;
                float half=d.Thickness(w)*.5f,depth=Projection(w,n,projection);
                var origin=new Vector3(w.x,w.y,0);var dir=Direction(w);
                float a=start-(joinStart?Extension(w,w.Start,true,projection):0),c=end+(joinEnd?Extension(w,w.End,true,projection):0);
                float ai=start-(joinStart?Extension(w,w.Start,false,projection):0),ci=end+(joinEnd?Extension(w,w.End,false,projection):0);
                Vector3 P(float t,float side,float z)=>origin+dir*t+n*side+Vector3.back*z;
                Vector2 UV(Vector3 p){
                    float u=Vector3.Dot(p-origin,dir);
                    if(cornerUV){float endpoint=joinStart?a:c;u=w.vertical?Mathf.Abs(u-endpoint):-Mathf.Abs(u-endpoint);}
                    else u=Vector3.Dot(p,dir);
                    return new Vector2(u,-p.z/WorkshopDesign.StandardStoreyHeight);
                }
                b.detailAnchor=DetailAnchor(w,n,half,ai,ci);
                float da=bevel&&joinEnd?depth*.40f:depth,dc=bevel&&joinStart?depth*.40f:depth;
                var a0=P(a,half+da,low);var a1=P(a,half+da,high);var c0=P(c,half+dc,low);var c1=P(c,half+dc,high);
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
                        StripDetail(w,span.x,span.y,low,high,m??d.cap??d.brick,j0,j1,false,settings.projection);
                    }
                }
                EdgeBand(w,settings.topBand,true);
                EdgeBand(w,settings.bottomBand,false);
                var opt=settings.PlinthFor(w);
                bool shop=shopWalls.Contains(w);
                float plinth=Mathf.Min(opt.Top,H-course);
                if(!shop&&opt.enabled&&plinth>opt.Bottom){
                    Outside(w,out var n);
                    var dir=Direction(w);
                    var origin=new Vector3(w.x,w.y,0);
                    float half=d.Thickness(w)*.5f,depth=Projection(w,n,opt.projection);
                    var mat=opt.material??d.cap??d.brick;
                    // Split just outside the opening heights. A 2 mm reveal avoids
                    // coplanar sill ledges when the user sets the plinth to window height.
                    const float reveal=.002f;
                    var cuts=new SortedSet<float>{opt.Bottom,plinth};
                    if(holes.TryGetValue((w.vertical,w.vertical?w.x:w.y),out var openings))
                        foreach(var opening in openings){
                            float lo=opening.low-reveal,hi=opening.high+reveal;
                            if(lo>opt.Bottom&&lo<plinth)cuts.Add(lo);
                            if(hi>opt.Bottom&&hi<plinth)cuts.Add(hi);
                        }
                    float lower=opt.Bottom;
                    foreach(float upper in cuts){
                        if(upper<=lower)continue;
                        foreach(var span in Solid(w,0,1,lower,upper,reveal)){
                            float BayTurn(float t,bool end){
                                foreach(var bay in validBays){
                                    if(!WorkshopOpenings.SameLine(w,bay.wall))continue;
                                    float station=WorkshopOpenings.Along(w)+t;
                                    float jamb=WorkshopOpenings.Along(bay.wall)+(end?bay.l:bay.r);
                                    if(Mathf.Abs(station-jamb)>reveal+.0001f)continue;
                                    var path=BayContour(d,bay,d.activeStorey);
                                    var side=end?path[1]-path[0]:path[2]-path[3];
                                    return Mathf.Tan(.5f*Mathf.Deg2Rad*Vector2.Angle(side,end?(Vector2)dir:-(Vector2)dir));
                                }
                                return -1;
                            }
                            float startTurn=BayTurn(span.x,false),endTurn=BayTurn(span.y,true);
                            float Extra(bool end){
                                if((end?opt.endExtension:opt.startExtension)<=0)return 0;
                                var pt=end?w.End:w.Start;
                                var neighbor=d.FindWall(pt.x-(!end&&!w.vertical?1:0),pt.y-(!end&&w.vertical?1:0),w.vertical);
                                if(neighbor!=null&&Outside(neighbor,out var adjacent)&&adjacent==n&&settings.PlinthFor(neighbor).enabled)return 0;
                                float extra=end?opt.endExtension:opt.startExtension;
                                // Stop at the shared plane so mirrored halves cannot double up.
                                float axis=w.vertical?pt.y:pt.x;
                                if(axis==0||axis==(w.vertical?d.depth:d.width)){
                                    var across=d.FindWall(pt.x,pt.y,!w.vertical);
                                    var reverse=d.FindWall(pt.x-(w.vertical?1:0),pt.y-(w.vertical?0:1),!w.vertical);
                                    if(across?.partyWall==true||reverse?.partyWall==true)
                                        extra=Mathf.Min(extra,Mathf.Abs(Vector3.Dot(new BoundaryFit(d).Map((Vector2)pt),dir)-axis));
                                }
                                return extra;
                            }
                            float extraStart=Extra(false),extraEnd=Extra(true);
                            float Join(Vector2Int point,float fraction){
                                if(!Corner(point,out var horizontal,out var vertical))return 0;
                                var other=w.vertical?horizontal:vertical;
                                var adjacent=settings.PlinthFor(other);
                                float extra=0;
                                if(!shopWalls.Contains(other)&&adjacent.enabled&&adjacent.profile==opt.profile&&adjacent.Top==opt.Top&&adjacent.Bottom==opt.Bottom&&Outside(other,out var normal))
                                    extra=Projection(other,normal,adjacent.projection)*fraction;
                                return d.Thickness(other)*.5f+extra;
                            }
                            b.detailAnchor=DetailAnchor(w,n,half,
                                span.x-(span.x<.0001f?Join(w.Start,0):0),
                                span.y+(span.y>.9999f?Join(w.End,0):0));
                            Vector3 At(bool end,float fraction,float height){
                                float t=end?span.y:span.x;
                                float turn=end?endTurn:startTurn;
                                if(turn>=0)t+=(end?1:-1)*(reveal-depth*fraction*turn);
                                else if(end&&t>.9999f)t+=Join(w.End,fraction)+extraEnd;
                                else if(!end&&t<.0001f)t-=Join(w.Start,fraction)+extraStart;
                                return origin+dir*t+n*(half+depth*fraction)+Vector3.back*height;
                            }
                            Vector2 Face(Vector3 p)=>new Vector2(Vector3.Dot(p,dir),-p.z/WorkshopDesign.StandardStoreyHeight);
                            Vector2 Flat(Vector3 p)=>new Vector2(Vector3.Dot(p,dir),Vector3.Dot(p,n));
                            Vector2 EndUV(Vector3 p)=>new Vector2(Vector3.Dot(p,n),-p.z);
                            void Ledge(float from,float to,float z){
                                if(from==to)return;
                                b.Quad(At(false,from,z),At(true,from,z),At(true,to,z),At(false,to,z),
                                    from>to?Vector3.back:Vector3.forward,mat,default,Flat,false);
                            }
                            float last=0;
                            foreach(var segment in PlinthSegments(opt.profile)){
                                float bottom=Mathf.Lerp(opt.Bottom,plinth,segment.x);
                                float top=Mathf.Lerp(opt.Bottom,plinth,segment.y);
                                float lo=Mathf.Max(lower,bottom),hi=Mathf.Min(upper,top);
                                if(hi-lo<.00001f)continue;
                                float a=Mathf.Lerp(segment.z,segment.w,Mathf.InverseLerp(bottom,top,lo));
                                float c=Mathf.Lerp(segment.z,segment.w,Mathf.InverseLerp(bottom,top,hi));
                                Ledge(last,a,lo);
                                var l=At(false,a,lo);var r=At(true,a,lo);
                                var lt=At(false,c,hi);var rt=At(true,c,hi);
                                var outward=(n*(hi-lo)+Vector3.back*((a-c)*depth)).normalized;
                                b.Quad(l,r,rt,lt,outward,mat,default,Face,false);
                                if(startTurn<0)b.Quad(At(false,0,lo),l,lt,At(false,0,hi),-dir,mat,default,EndUV,false);
                                if(endTurn<0)b.Quad(At(true,0,lo),r,rt,At(true,0,hi),dir,mat,default,EndUV,false);
                                last=c;
                            }
                            Ledge(last,0,upper);
                        }
                        lower=upper;
                    }
                }
                if(course>0&&settings.courseProfile==WorkshopWallDetail.CourseProfile.FlatBrick&&settings.courseStart==0&&settings.courseEnd==0)Band(H-course,H,settings.courseMaterial);
                else if(course>0){
                    var profile=settings.courseProfile;
                    EdgeBand(w,new WorkshopWallBand{
                        enabled=true,height=course,material=settings.courseMaterial,
                        projection=profile==WorkshopWallDetail.CourseProfile.FlatBrick?settings.projection:Mathf.Max(.04f,settings.projection),
                        profile=profile==WorkshopWallDetail.CourseProfile.BevelledStone?WallBandProfile.Bevelled:
                            profile==WorkshopWallDetail.CourseProfile.SteppedMoulding?WallBandProfile.Stepped:WallBandProfile.Square,
                        tiling=new Vector2(1,1/WorkshopDesign.StandardStoreyHeight)
                    },true,Mathf.Clamp(settings.courseStart,-.25f,.25f),Mathf.Clamp(settings.courseEnd,-.25f,.25f));
                }
                void CornerWing(bool start){
                    var p=start?w.Start:w.End;
                    if(!Corner(p,out var horizontal,out var vertical))return;
                    var c=d.CornerSettings(d.activeStorey,p);if(!c.enabled)return;
                    var other=w.vertical?horizontal:vertical;
                    foreach(var band in CornerCourses(c,w.vertical,plinth,H-course,H)){
                        float length=CornerWingWidth(d,d.activeStorey,w,start,band.width,band.lo,band.hi);
                        float otherLength=CornerWingWidth(d,d.activeStorey,other,other.Start==p,Mathf.Clamp(c.width,.06f,.45f),band.lo,band.hi);
                        if(length<.005f||otherLength<.005f)continue;
                        float a=start?0:1-length,z=start?length:1;
                        StripDetail(w,a,z,band.lo,band.hi,c.material??d.cap??d.brick,start,!start,true,band.depth,band.bevel);
                    }
                }
                if(b.corners){CornerWing(true);CornerWing(false);}
            }
            BuildOpeningDetails(d,b,topology,validBays);
        }
        // Exterior window/door trim follows the leader's real opening dimensions,
        // including shifted and multi-cell openings. No logical wall/pick changes.
        static void BuildOpeningDetails(WorkshopDesign d,Builder b,ExteriorTopology topology,List<BayRun> validBays){
            float H=d.wallHeight;
            foreach(var w in d.walls){
                if(w==null||w.kind==WallKind.Solid||w.openingOffset>0||b.visible!=null&&!b.visible(new Pick{wall=w,surface=Surface.Insert})||w.architecturalDetail==null||!topology.Outside(w,out var n))continue;
                if(validBays.Exists(run=>run.wall==w))continue;
                var settings=w.architecturalDetail;Opening(d,w,0,d.Span(w),out float l,out float r,out float lo,out float hi);
                var facade=FacadeFor(d,w,topology);
                WorkshopOpenings.RunLimits(d,w,d.Span(w),out float min,out float max);
                float origin=WorkshopOpenings.Along(w),half=d.Thickness(w)*.5f;
                // Restrict a projecting detail to solid wall between openings
                // and any enabled corner wing; never cover adjacent glazing.
                void Limits(float low,float high,out float left,out float right){
                    left=min;right=max;
                    // Decorative returns can reach the outer edge of the fitted wall.
                    if(origin+min<=.001f)left-=.18f;
                    if(origin+max>=(w.vertical?d.depth:d.width)-.001f)right+=.18f;
                    foreach(var q in d.walls){
                        if(q==null||!WorkshopOpenings.SameLine(q,w))continue;
                        if(q.kind!=WallKind.Solid&&q.openingOffset==0&&q!=w){
                            Opening(d,q,0,d.Span(q),out float a,out float z,out float qlo,out float qhi);
                            float off=WorkshopOpenings.Along(q)-origin;a+=off;z+=off;
                            if(qhi>low&&qlo<high){if(z<=l+.001f)left=Mathf.Max(left,z+.005f);if(a>=r-.001f)right=Mathf.Min(right,a-.005f);}
                        }
                    }
                    foreach(var q in d.walls){
                        if(q==null||!WorkshopOpenings.SameLine(q,w))continue;
                        foreach(var point in new[]{q.Start,q.End}){
                            if(!topology.Corner(point,out _,out _))continue;
                            var c=d.CornerSettings(d.activeStorey,point);if(!c.enabled||high<=c.startHeight||low>=(c.endHeight<=0?H:c.endHeight))continue;
                            float at=(w.vertical?point.y:point.x)-origin;
                            if(at<=l)left=Mathf.Max(left,Mathf.Min(l,at+c.width+.005f));
                            if(at>=r)right=Mathf.Min(right,Mathf.Max(r,at-c.width-.005f));
                        }
                    }
                }
                float Depth(WorkshopOpeningTrim t){
                    return Mathf.Clamp(t.projection,.003f,.2f);
                }
                void Panel(Vector2[] quad,WorkshopOpeningTrim t,float depth,bool capStart=true,bool bevel=false,bool capEnd=true,bool infill=false){
                    var mat=t.material??d.cap??d.brick;var dir=Direction(w);
                    Vector3 P(Vector2 v,float side)=>Point(w,v.x,0,v.y)+n*side;
                    Vector2 UV(Vector3 p)=>t.MapUV(new Vector2(Vector3.Dot(p,dir),-p.z));
                    var front=new Vector3[4];var back=new Vector3[4];
                    float baseDepth=half;
                    if(facade!=null){bool covered=true;foreach(var point in quad)if(!facade.Contains(origin+point.x,point.y))covered=false;if(covered)baseDepth-=facade.recess-facade.lip;}
                    b.detailAnchor=DetailAnchor(w,n,baseDepth,min,max);
                    for(int i=0;i<4;i++){float amount=bevel&&(i==0||i==1)?depth*.55f:depth;front[i]=P(quad[i],baseDepth+amount);back[i]=P(quad[i],baseDepth);}
                    // Point is in canonical along/up space so winding is fixed by desired normal.
                    Color32 Shade(Vector3 p){
                        float y=-p.z;
                        float upper=Mathf.Max(quad[2].y,quad[3].y);
                        float fade=Mathf.InverseLerp(hi,Mathf.Max(hi+.0001f,upper),y);
                        byte v=(byte)Mathf.RoundToInt(128*(1-Mathf.Clamp01(t.contactShading)*fade));
                        return new Color32(v,0,173,57);
                    }
                    b.Quad(front[0],front[1],front[2],front[3],n,mat,default,UV,false,infill?(System.Func<Vector3,Color32>)Shade:null);
                    for(int i=0;i<4;i++){
                        if(infill&&i!=0)continue;
                        if(i==1&&!capEnd||i==3&&!capStart)continue;
                        int j=(i+1)%4;var desired=Vector3.Cross(front[j]-front[i],back[i]-front[i]);
                        // Orient from the panel centre, regardless of exterior wall side.
                        var centre=(front[0]+front[1]+front[2]+front[3])*.25f;
                        var edgeCentre=(front[i]+front[j])*.5f;
                        if(Vector3.Dot(desired,edgeCentre-centre)<0)desired=-desired;
                        Vector2 ReturnUV(Vector3 p){
                            float depthUV=Vector3.Dot(p,n);
                            return t.MapUV(i%2==0?new Vector2(Vector3.Dot(p,dir),depthUV):new Vector2(depthUV,-p.z));
                        }
                        b.Quad(front[i],back[i],back[j],front[j],desired.normalized,mat,default,ReturnUV,false);
                    }
                }
                void Box(float a,float z,float bottom,float top,WorkshopOpeningTrim t,float dep){
                    if(z-a<.004f||top-bottom<.004f)return;
                    Panel(new[]{new Vector2(a,bottom),new Vector2(z,bottom),new Vector2(z,top),new Vector2(a,top)},t,dep,true,t.profile==WorkshopOpeningTrimProfile.Bevelled);
                }
                void Horizontal(WorkshopOpeningTrim t,bool lintel){
                    if(t==null||t.profile==WorkshopOpeningTrimProfile.None)return;
                    float h=Mathf.Clamp(t.height,.025f,.45f),dep=Depth(t),bottom=lintel?hi:Mathf.Max(0,lo-h),top=lintel?Mathf.Min(H,hi+h):lo;
                    if(!lintel){float shift=Mathf.Clamp(t.verticalOffset,-.1f,.15f);bottom+=shift;top+=shift;}
                    if(top-bottom<.004f)return;
                    Limits(bottom,lintel&&t.profile==WorkshopOpeningTrimProfile.SegmentalArch?Mathf.Min(H,hi+h*1.85f):top,out float left,out float right);
                    float a=Mathf.Max(left,l-Mathf.Clamp(t.extension,0,.35f)),z=Mathf.Min(right,r+Mathf.Clamp(t.extension,0,.35f));
                    if(z-a<.004f)return;
                    if(lintel&&t.profile==WorkshopOpeningTrimProfile.SegmentalArch){
                        float available=H-hi,rise=Mathf.Min(h*.85f,available*.55f,(z-a)*.49f),thick=Mathf.Min(h,available-rise);
                        if(thick<=.004f)return;
                        const int count=12;
                        float radius=((z-a)*(z-a)*.25f+rise*rise)/(2*rise);
                        float Curve(float u){
                            float x=(u-.5f)*(z-a);
                            return hi+rise-x*x/(radius+Mathf.Sqrt(Mathf.Max(0,radius*radius-x*x)));
                        }
                        for(int i=0;i<count;i++){
                            float u0=i/(float)count,u1=(i+1)/(float)count,x0=Mathf.Lerp(a,z,u0),x1=Mathf.Lerp(a,z,u1);
                            float y0=Curve(u0),y1=Curve(u1);
                            Panel(new[]{new Vector2(x0,y0),new Vector2(x1,y1),new Vector2(x1,y1+thick),new Vector2(x0,y0+thick)},t,dep,i==0,false,i==count-1);
                            var fill=new[]{new Vector2(x0,hi),new Vector2(x1,hi),new Vector2(x1,y1),new Vector2(x0,y0)};
                            if(i==0)fill[0]=(fill[1]+fill[3])*.5f;
                            if(i==count-1)fill[2]=(fill[1]+fill[3])*.5f;
                            Panel(fill,t,.0015f,false,false,false,true);
                        }
                    }else if(t.profile==WorkshopOpeningTrimProfile.Stepped){
                        float mid=Mathf.Lerp(bottom,top,.35f);Box(a,z,bottom,mid,t,dep*.7f);Box(a,z,mid,top,t,dep);
                    }else Box(a,z,bottom,top,t,dep);
                }
                if(w.kind==WallKind.Window)Horizontal(settings.sill,false);
                Horizontal(settings.lintel,true);
                var sides=settings.surround;
                if(sides!=null&&sides.profile!=WorkshopOpeningTrimProfile.None){
                    Limits(lo,hi,out float left,out float right);float width=Mathf.Clamp(sides.height,.025f,.45f),dep=Depth(sides);
                    Box(Mathf.Max(left,l-width),l,lo,hi,sides,dep);Box(r,Mathf.Min(right,r+width),lo,hi,sides,dep);
                }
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
        internal static Material OpeningPaintMaterial(WorkshopWall wall,int renderer,int slot,Material original){
            var paint=wall.openingPaint?.Find(p=>p!=null&&p.renderer==renderer&&p.slot==slot);
            return paint!=null&&paint.material!=null?paint.material:original;
        }
        static void AddCustomPicks(Result result,Custom item){
            var root=item.prefab.transform;
            var transform=item.Matrix;
            var pick=new Pick{wall=item.wall,surface=Surface.Insert};
            var renderers=item.prefab.GetComponentsInChildren<MeshRenderer>(true);
            foreach(var mf in item.prefab.GetComponentsInChildren<MeshFilter>(true)){
                var mesh=mf.sharedMesh;var renderer=mf.GetComponent<MeshRenderer>();if(mesh==null||renderer==null)continue;
                pick.renderer=System.Array.IndexOf(renderers,renderer);pick.imported=true;pick.slot=0;
                var m=transform*root.worldToLocalMatrix*mf.transform.localToWorldMatrix;
                void Tri(Vector3 a,Vector3 b,Vector3 c){result.picks.Add(new Triangle{a=m.MultiplyPoint3x4(a),b=m.MultiplyPoint3x4(b),c=m.MultiplyPoint3x4(c),pick=pick});}
                if(mesh.isReadable){
                    var v=mesh.vertices;
                    for(int sub=0;sub<mesh.subMeshCount;sub++){
                        if(mesh.GetTopology(sub)!=MeshTopology.Triangles)continue;
                        pick.slot=sub;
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
