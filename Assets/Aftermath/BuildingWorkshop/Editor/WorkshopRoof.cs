using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Aftermath.Buildings;

namespace Aftermath.BuildingWorkshop.Editor
{
    // Height-field roofs split at exact plane intersections. Nonrectangular
    // footprints are partitioned into disjoint rectangles (separate roof bays).
    internal static class WorkshopRoof
    {
        internal struct Plane2
        {
            internal Vector2 n;internal float c;
            internal Plane2(float x,float y,float c){n=new Vector2(x,y);this.c=c;}
            internal float At(Vector2 p)=>Vector2.Dot(n,p)+c;
        }
        internal static List<Vector2> Clip(List<Vector2> poly,Plane2 a,Plane2 b){
            var output=new List<Vector2>();
            for(int i=0;i<poly.Count;i++){
                var p=poly[i];var q=poly[(i+1)%poly.Count];float dp=a.At(p)-b.At(p),dq=a.At(q)-b.At(q);
                if(dp<=0)output.Add(p);
                if((dp<0&&dq>0)||(dp>0&&dq<0))output.Add(Vector2.Lerp(p,q,dp/(dp-dq)));
            }return output;
        }
        // Profiles are clockwise cross-sections: X is inward from the finished roof
        // perimeter, Y is a vertical offset from the roof plane at that point.
        static Plane2[] StandardPlanes(WorkshopRoofType type,WorkshopRoofDirection direction,Frontage frontage,WorkshopRoofDetail detail,float l0,float r0,float b0,float t0){
            direction=ResolveDirection(direction,frontage);
            bool axis=direction==WorkshopRoofDirection.North||direction==WorkshopRoofDirection.South;
            bool rev=direction==WorkshopRoofDirection.South||direction==WorkshopRoofDirection.West;
            var west0=new Plane2(1,0,-l0);var east0=new Plane2(-1,0,r0);var south0=new Plane2(0,1,-b0);var north0=new Plane2(0,-1,t0);
            switch(type){
                case WorkshopRoofType.SingleHip:return axis
                    ?new[]{south0,north0,detail.hipHigh?east0:west0}
                    :new[]{west0,east0,detail.hipHigh?north0:south0};
                case WorkshopRoofType.Hipped:return new[]{west0,east0,south0,north0};
                case WorkshopRoofType.GabledTerrace:return axis?new[]{south0,north0}:new[]{west0,east0};
                case WorkshopRoofType.MonoPitch:return axis?new[]{rev?north0:south0}:new[]{rev?east0:west0};
                default:return new[]{new Plane2(0,0,0)};
            }
        }

        internal sealed class BayPatch {
            internal int face,row;
            internal float start,end,low,high;
            internal Plane2 surface,mainSurface;
            internal List<Vector2> polygon;
        }
        internal sealed class BayCut {
            internal Plane2[] limits;
            internal Plane2 surface;
            internal float clearance;
        }
        internal sealed class FlashPatch {
            internal bool channel;
            internal Plane2 rim,rimSurface;
            internal Plane2 surface;
            internal List<Vector2> polygon;
        }
        internal sealed class BayRoofJoin {
            internal float mainCourseStep;
            internal readonly List<BayPatch> patches=new List<BayPatch>();
            internal readonly List<FlashPatch> flashing=new List<FlashPatch>();
            internal Rect patchBounds;
            internal Plane2? front;
            internal readonly List<BayCut> cuts=new List<BayCut>();
            internal WorkshopGeometry.BayRun bay;
            internal WorkshopRoofSection section;
            internal RectInt rect;
            internal Vector2[] contour;
            internal Plane2[] planes;
            internal Plane2 main;
            internal List<Vector2> domain;
            internal float Height(Vector2 p){float h=float.PositiveInfinity;foreach(var plane in planes)h=Mathf.Min(h,plane.At(p));return h;}
        }
        internal static Plane2[] BayPlanes(Vector2[] contour,float slope,bool gabled){
            var mid=(contour[0]+contour[1]+contour[2]+contour[3])*.25f;
            if(gabled)return new[]{ScalePlane(InwardPlane(contour[0],contour[1],mid),slope),
                ScalePlane(InwardPlane(contour[2],contour[3],mid),slope)};
            return new[]{ScalePlane(InwardPlane(contour[0],contour[1],mid),slope),
                ScalePlane(InwardPlane(contour[1],contour[2],mid),slope),
                ScalePlane(InwardPlane(contour[2],contour[3],mid),slope)};
        }
        internal static Vector2 GutterOffset(Vector2 a,Vector2 b,float da,float db){
            // Intersection of the two offset eave lines, one per profile vertex.
            float det=a.x*b.y-a.y*b.x;
            if(Mathf.Abs(det)<.00001f)return a*da;
            return new Vector2(da*b.y-db*a.y,db*a.x-da*b.x)/det;
        }
        static readonly Plane2 Zero=new Plane2(0,0,0);
        internal static Plane2 ScalePlane(Plane2 p,float scale)=>new Plane2(p.n.x*scale,p.n.y*scale,p.c*scale);
        internal static Plane2 InwardPlane(Vector2 a,Vector2 b,Vector2 inside){
            var e=(b-a).normalized;var n=new Vector2(-e.y,e.x);
            if(Vector2.Dot(n,inside-a)<0)n=-n;
            return new Plane2(n.x,n.y,-Vector2.Dot(n,a));
        }
        static List<Vector2> Rectangle(Rect r)=>new List<Vector2>{new Vector2(r.xMin,r.yMin),new Vector2(r.xMax,r.yMin),new Vector2(r.xMax,r.yMax),new Vector2(r.xMin,r.yMax)};
        static float Area(List<Vector2> p){
            float area=0;for(int i=0;i<p.Count;i++)area+=Cross(p[i],p[(i+1)%p.Count]);return Mathf.Abs(area)*.5f;
        }
        internal static bool BayRoofsOverlap(BayRoofJoin a,BayRoofJoin b){
            var p=new List<Vector2>(a.domain);
            var centre=Vector2.zero;foreach(var v in b.domain)centre+=v;centre/=b.domain.Count;
            for(int i=0;i<b.domain.Count;i++)p=Clip(p,Zero,InwardPlane(b.domain[i],b.domain[(i+1)%b.domain.Count],centre));
            return Area(p)>.0001f;
        }
        internal static WorkshopRoofDetail MainCourses(WorkshopDesign d,WorkshopWall wall,int level,out float pitch){
            pitch=35;
            if(level>=d.StoreyCount)return null;
            var data=d.Snapshot(level);
            pitch=data.roofPitch;
            if(!data.manualRoofs)return data.roofEnabled?data.roofDetail:null;
            if(data.roofSections==null)return null;
            var n=new WorkshopGeometry.ExteriorTopology(d,level);
            // Select the section over the bay's supporting interior cell.
            n.FinishOutside(wall,out var outward);
            var cell=wall.Start+new Vector2Int(outward.x>0||outward.y>0?-1:0,
                outward.x>0||outward.y>0?-1:0);
            if(wall.vertical)cell=wall.Start+new Vector2Int(outward.x>0?-1:0,0);
            else cell=wall.Start+new Vector2Int(0,outward.y>0?-1:0);
            foreach(var section in data.roofSections)
                if(section!=null&&section.type!=WorkshopRoofType.None&&section.rect.Contains(cell)){pitch=section.pitch;return section.detail;}
            return null;
        }
        internal static bool TryBayRoof(WorkshopDesign d,WorkshopGeometry.BayRun bay,out BayRoofJoin join,out string reason){
            join=null;reason=null;
            var opt=bay.wall.architecturalDetail.extension;
            if(!opt.twoStoreys||opt.flat||d.StoreyCount!=2){reason="Integrated bay requires a pitched cap on the top storey of a two-storey building.";return false;}
            var data=d.Snapshot(1);
            WorkshopRoofSection section=null;
            if(data.manualRoofs){
                if(data.roofSections==null||data.roofSections.Count!=1||data.roofSections[0]==null){reason="Integrated bay needs one unjoined rectangular main roof.";return false;}
                section=data.roofSections[0];
            }else if(!data.roofEnabled){reason="Enable the upper main roof before integrating the bay.";return false;}
            var type=section?.type??data.roofType;
            if(type==WorkshopRoofType.Flat||type==WorkshopRoofType.None){reason="Integrated bay needs a pitched main roof.";return false;}
            var cells=AvailableCells(d,1,section==null);
            if(section!=null){var coverage=EffectiveSectionRect(d,1,section);cells.RemoveWhere(c=>!coverage.Contains(c));}
            var rects=Rectangles(cells,d.width,d.depth);
            if(rects.Count!=1){reason="Integrated bay currently requires one rectangular roof footprint.";return false;}
            var rect=rects[0];var detail=section?.detail??data.roofDetail??new WorkshopRoofDetail();
            var fit=new WorkshopGeometry.BoundaryFit(d,data.walls,1);
            float Offset(int edge){
                bool vertical=edge==1||edge==3;int count=vertical?rect.height:rect.width;
                int x=edge==1?rect.xMax:rect.xMin,y=edge==2?rect.yMax:rect.yMin;
                float half=float.PositiveInfinity;
                for(int i=0;i<count;i++){
                    int ex=x+(vertical?0:i),ey=y+(vertical?i:0);
                    var outside=new Vector2Int(ex+(edge==3?-1:0),ey+(edge==0?-1:0));
                    var wall=data.walls.Find(w=>w!=null&&w.x==ex&&w.y==ey&&w.vertical==vertical);
                    if(wall==null||!wall.exterior||d.ContainsCell(1,outside.x,outside.y))return 0;
                    half=Mathf.Min(half,d.Thickness(wall,1)*.5f+(wall.partyWall?0:Mathf.Clamp(data.wallDetail?.outwardProjection??0,0,.3f)));
                }
                return float.IsInfinity(half)?0:half;
            }
            var lo=fit.Map(new Vector3(rect.xMin-Offset(3),rect.yMin-Offset(0),0));
            var hi=fit.Map(new Vector3(rect.xMax+Offset(1),rect.yMax+Offset(2),0));
            var bounds=Rect.MinMaxRect(lo.x,lo.y,hi.x,hi.y);
            float mainSlope=Mathf.Tan(Mathf.Clamp(section?.pitch??data.roofPitch,5,60)*Mathf.Deg2Rad);
            float baySlope=Mathf.Tan(Mathf.Clamp(opt.pitch,5,45)*Mathf.Deg2Rad);
            var main=StandardPlanes(type,section?.direction??data.roofDirection,d.roadFrontage,detail,bounds.xMin,bounds.xMax,bounds.yMin,bounds.yMax);
            var contour=WorkshopGeometry.BayContour(d,bay,1);
            var outsideN=new Vector2(bay.normal.x,bay.normal.y);
            int facing=System.Array.FindIndex(main,p=>Vector2.Dot(p.n,-outsideN)>.999f&&Mathf.Abs(p.At(contour[0]))<.005f&&Mathf.Abs(p.At(contour[3]))<.005f);
            if(facing<0){reason="Bay must meet a main-roof eave, not a gable or internal roof edge.";return false;}
            if(mainSlope<=baySlope+.001f){reason="Bay pitch must be shallower than the main eave slope for a three-face hip join.";return false;}
            bool gabled=opt.roofProfile==BayRoofProfile.Gabled;
            var centre=(contour[0]+contour[1]+contour[2]+contour[3])*.25f;
            var planes=BayPlanes(contour,baySlope,gabled);
            var front=InwardPlane(contour[1],contour[2],centre);
            var mainPlane=ScalePlane(main[facing],mainSlope);
            // Higher-envelope competition, using the very same clipping as
            // the existing cross-gable roof. The domain is convex and bounded
            // by the three bay eaves and the three exact slope intersections.
            var domain=Rectangle(new Rect(0,0,d.width,d.depth));
            foreach(var plane in planes){domain=Clip(domain,Zero,plane);domain=Clip(domain,mainPlane,plane);}
            if(gabled)domain=Clip(domain,Zero,front);
            for(int i=domain.Count-1;i>=0&&domain.Count>1;i--)
                if(Vector2.Distance(domain[i],domain[(i+1)%domain.Count])<.00001f)domain.RemoveAt(i);
            if(Area(domain)<.001f){reason="No usable intersection between bay and main roof.";return false;}
            var inside=Clip(Clip(Clip(Clip(domain,new Plane2(-1,0,bounds.xMin),Zero),new Plane2(1,0,-bounds.xMax),Zero),new Plane2(0,-1,bounds.yMin),Zero),new Plane2(0,1,-bounds.yMax),Zero);
            if(Area(inside)<.001f){reason="Bay roof does not reach the main roof slope.";return false;}
            foreach(var v in inside){
                for(int k=0;k<main.Length;k++)if(k!=facing&&main[k].At(v)<main[facing].At(v)+.002f){reason="Bay roof would cross a main ridge, hip or corner; reduce bay pitch/projection.";return false;}
                if(v.x<=bounds.xMin+.001f&&outsideN.x>-.5f||v.x>=bounds.xMax-.001f&&outsideN.x<.5f||
                   v.y<=bounds.yMin+.001f&&outsideN.y>-.5f||v.y>=bounds.yMax-.001f&&outsideN.y<.5f){reason="Bay roof reaches a different main roof edge.";return false;}
            }
            if(detail.stacks!=null)foreach(var stack in detail.stacks){
                var margin=new Vector2(stack.width,stack.depth)*.5f+Vector2.one*.15f;
                var box=Rect.MinMaxRect(stack.center.x-margin.x,stack.center.y-margin.y,stack.center.x+margin.x,stack.center.y+margin.y);
                var overlap=Clip(Clip(Clip(Clip(domain,new Plane2(-1,0,box.xMin),Zero),new Plane2(1,0,-box.xMax),Zero),new Plane2(0,-1,box.yMin),Zero),new Plane2(0,1,-box.yMax),Zero);
                if(Area(overlap)>.0001f){reason="Bay roof would intersect a chimney stack.";return false;}
            }
            float spacing=Mathf.Clamp(detail.courseSpacing,.15f,.6f)/Mathf.Sqrt(1+mainSlope*mainSlope);
            // The main generator anchors its courses to the clipped wall face.
            var mainFace=Rectangle(bounds);
            for(int i=0;i<main.Length;i++)if(i!=facing)mainFace=Clip(mainFace,main[facing],main[i]);
            float minHeight=float.PositiveInfinity,maxHeight=float.NegativeInfinity;
            foreach(var p in mainFace){float h=mainPlane.At(p);minHeight=Mathf.Min(minHeight,h);maxHeight=Mathf.Max(maxHeight,h);}
            float step=spacing*mainSlope;
            if(type!=WorkshopRoofType.SingleHip&&maxHeight>minHeight+.0001f)
                step=(maxHeight-minHeight)/Mathf.Max(1,Mathf.RoundToInt((maxHeight-minHeight)/step));
            join=new BayRoofJoin{bay=bay,section=section,rect=rect,contour=contour,planes=planes,main=mainPlane,domain=domain,mainCourseStep=step};
            var mainDetail=section?.detail??data.roofDetail;
            float Eave(int edge){
                bool vertical=edge==1||edge==3;int count=vertical?rect.height:rect.width;
                int x=edge==1?rect.xMax:rect.xMin,y=edge==2?rect.yMax:rect.yMin;
                bool exposed=false;
                for(int i=0;i<count;i++){
                    int ex=x+(vertical?0:i),ey=y+(vertical?i:0);
                    var wall=data.walls.Find(w=>w!=null&&w.x==ex&&w.y==ey&&w.vertical==vertical);
                    var outside=new Vector2Int(ex+(edge==3?-1:0),ey+(edge==0?-1:0));
                    if(wall!=null&&wall.partyWall)return 0;
                    if(wall!=null&&wall.exterior&&!d.ContainsCell(1,outside.x,outside.y))exposed=true;
                    else return 0;
                }
                return exposed?Mathf.Clamp(detail.Overhang(edge),detail.edgeStyle==WorkshopRoofEdgeStyle.None?0:.003f,.5f):0;
            }
            var roofBounds=Rect.MinMaxRect(bounds.xMin-Eave(3),bounds.yMin-Eave(0),bounds.xMax+Eave(1),bounds.yMax+Eave(2));
            BuildBayPatches(join,opt,mainDetail,type,new Rect(0,0,d.width,d.depth),minHeight,main,facing,gabled?front:(Plane2?)null,roofBounds);
            return true;
        }
        internal static Vector2[] RidgeProfile(WorkshopRoofDetail detail){
            float half=Mathf.Clamp(detail.ridgeWidth,.05f,.8f)*.5f,high=Mathf.Clamp(detail.ridgeHeight,.02f,.4f);
            var top=new List<Vector2>();
            if(detail.ridgeProfile==RidgeTileProfile.HalfRound){
                for(int i=0;i<=8;i++){float x=-1+2*i/8f;top.Add(new Vector2(x*half,.008f+high*Mathf.Sqrt(Mathf.Max(0,1-x*x))));}
            }else if(detail.ridgeProfile==RidgeTileProfile.Angled){
                top.Add(new Vector2(-half,.008f));top.Add(new Vector2(0,high));top.Add(new Vector2(half,.008f));
            }else{
                top.Add(new Vector2(-half,.008f));top.Add(new Vector2(-half*.65f,high*.65f));top.Add(new Vector2(0,high));
                top.Add(new Vector2(half*.65f,high*.65f));top.Add(new Vector2(half,.008f));
            }
            int count=top.Count;
            for(int i=count-1;i>=0;i--)top.Add(new Vector2(top[i].x,-.008f));
            return top.ToArray();
        }
        // Visible tile exposure = tile length minus covered overlap. A folded
        // lap at every station gives individual tiles without buried coplanar
        // surfaces. Both physical ends remain at the same reference height.
        internal static IEnumerable<(float start,float end,float low,float high)> RidgeBands(float length,WorkshopRoofDetail detail){
            if(!detail.ridgeTiles||length<.02f){yield return (0,1,0,0);yield break;}
            float tile=Mathf.Clamp(detail.ridgeTileLength,.15f,1),lap=Mathf.Clamp(detail.ridgeTileOverlap,0,tile*.45f);
            int count=Mathf.Max(1,Mathf.RoundToInt(length/Mathf.Max(.08f,tile-lap)));
            float lip=Mathf.Min(.018f,detail.ridgeHeight*.2f);
            for(int i=0;i<count;i++){
                float a=(float)i/count,b=(float)(i+1)/count;
                float peak=Mathf.Lerp(a,b,Mathf.Clamp(lap/Mathf.Max(.08f,tile-lap),.025f,.4f));
                yield return (a,peak,0,lip);yield return (peak,b,lip,0);
            }
        }
        internal static bool IsFascia(WorkshopRoofEdgeStyle style)=>style!=WorkshopRoofEdgeStyle.None&&style!=WorkshopRoofEdgeStyle.Flashing&&style!=WorkshopRoofEdgeStyle.Parapet;
        internal static Vector2[] EdgeProfile(WorkshopRoofEdgeStyle style,float width,float height,float drop){
            float top=-.002f-Mathf.Max(0,drop),bottom=top-height;
            Vector2 V(float x,float y)=>new Vector2(x,y);
            switch(style){
                case WorkshopRoofEdgeStyle.None:return System.Array.Empty<Vector2>();
                case WorkshopRoofEdgeStyle.Flashing:
                    // Thin flashing above the roof, with a narrow folded drip lip
                    // at the perimeter. Only the lip crosses the roof edge.
                    float lip=Mathf.Min(.008f,width*.25f);
                    return new[]{V(0,.008f),V(width,.008f),V(width,.002f),V(lip,.002f),V(lip,bottom),V(0,bottom)};
                case WorkshopRoofEdgeStyle.Parapet:
                    return new[]{V(0,height),V(width,height),V(width,-.015f),V(0,-.015f)};
                case WorkshopRoofEdgeStyle.BevelledFascia:
                    return new[]{V(0,top),V(width,top),V(width,bottom),V(width*.30f,bottom),V(0,bottom+height*.22f)};
                case WorkshopRoofEdgeStyle.SteppedFascia:
                    return new[]{V(0,top),V(width,top),V(width,bottom),V(width*.35f,bottom),V(width*.35f,top-height*.30f),V(0,top-height*.30f)};
                case WorkshopRoofEdgeStyle.MouldedFascia:
                    return new[]{V(0,top),V(width,top),V(width,bottom),V(0,bottom),V(0,bottom+height*.18f),V(width*.40f,bottom+height*.26f),
                        V(width*.40f,top-height*.26f),V(0,top-height*.18f)};
                default:return new[]{V(0,top),V(width,top),V(width,bottom),V(0,bottom)};
            }
        }
        struct ProfileVertex {
            internal Vector2 p,uv; internal float offset;
            internal ProfileVertex(Vector2 p,float offset,Vector2 uv){this.p=p;this.offset=offset;this.uv=uv;}
            internal static ProfileVertex Lerp(ProfileVertex a,ProfileVertex b,float t)=>new ProfileVertex(Vector2.Lerp(a.p,b.p,t),Mathf.Lerp(a.offset,b.offset,t),Vector2.Lerp(a.uv,b.uv,t));
        }
        static float Cross(Vector2 a,Vector2 b)=>a.x*b.y-a.y*b.x;
        // Ear clipping keeps the caps of non-convex moulded profiles solid.
        static List<int> CapTriangles(Vector2[] profile){
            var result=new List<int>();var remaining=new List<int>();
            for(int i=0;i<profile.Length;i++)remaining.Add(i);
            while(remaining.Count>2){
                bool ear=false;
                for(int k=0;k<remaining.Count;k++){
                    int a=remaining[(k+remaining.Count-1)%remaining.Count],b=remaining[k],c=remaining[(k+1)%remaining.Count];
                    if(Cross(profile[b]-profile[a],profile[c]-profile[b])>=-1e-9f)continue;
                    bool contains=false;
                    foreach(int j in remaining){
                        if(j==a||j==b||j==c)continue;
                        var p=profile[j];
                        if(Cross(profile[b]-profile[a],p-profile[a])<=1e-9f&&Cross(profile[c]-profile[b],p-profile[b])<=1e-9f&&Cross(profile[a]-profile[c],p-profile[c])<=1e-9f){contains=true;break;}
                    }
                    if(contains)continue;
                    result.Add(a);result.Add(b);result.Add(c);remaining.RemoveAt(k);ear=true;break;
                }
                if(!ear)break;
            }
            return result;
        }
        // The stored cardinal direction is the uphill slope, not the ridge.
        internal static WorkshopRoofDirection ResolveDirection(WorkshopRoofDirection direction,Frontage frontage){
            if(direction!=WorkshopRoofDirection.RoadAligned)return direction;
            return frontage==Frontage.North||frontage==Frontage.South?WorkshopRoofDirection.North:WorkshopRoofDirection.East;
        }
        internal static bool RidgeRunsNorthSouth(WorkshopRoofDirection direction,Frontage frontage){
            var rise=ResolveDirection(direction,frontage);
            return rise==WorkshopRoofDirection.East||rise==WorkshopRoofDirection.West;
        }
        internal static WorkshopRoofDirection RotateDirection(WorkshopRoofDirection direction,Frontage frontage){
            switch(ResolveDirection(direction,frontage)){
                case WorkshopRoofDirection.North:return WorkshopRoofDirection.East;
                case WorkshopRoofDirection.East:return WorkshopRoofDirection.South;
                case WorkshopRoofDirection.South:return WorkshopRoofDirection.West;
                default:return WorkshopRoofDirection.North;
            }
        }
        internal static WorkshopRoofDirection RotateSingleHip(WorkshopRoofDirection direction,Frontage frontage,ref bool hipHigh){
            if(!RidgeRunsNorthSouth(direction,frontage))hipHigh=!hipHigh;
            return RotateDirection(direction,frontage);
        }
        // Both full roofs and small architectural canopies use the same
        // short rising lap and long falling course profile.
        internal static IEnumerable<(float start,float end,float low,float high)> CourseBands(float start,float end,float lip){
            float peak=Mathf.Lerp(start,end,.07f);
            yield return (start,peak,0,lip);
            yield return (peak,end,lip,0);
        }
        internal static IEnumerable<float> HipStations(Vector2 a,Vector2 c,Plane2 plane,float step){
            var cuts=new SortedSet<float>{0,1};
            float lo=plane.At(a),hi=plane.At(c);
            if(step>.00001f&&Mathf.Abs(hi-lo)>.00001f){
                int first=Mathf.FloorToInt(Mathf.Min(lo,hi)/step)-1;
                int last=Mathf.CeilToInt(Mathf.Max(lo,hi)/step)+1;
                for(int row=first;row<=last;row++)foreach(float phase in new[]{0f,.07f}){
                    float t=((row+phase)*step-lo)/(hi-lo);
                    if(t>0&&t<1)cuts.Add(t);
                }
            }
            return cuts;
        }
        static Plane2 CoursePlane(Plane2 p,float start,float end,float low,float high){
            if(end-start<.000001f)return new Plane2(p.n.x,p.n.y,p.c+low);
            float m=(high-low)/(end-start);
            return new Plane2(p.n.x*(1+m),p.n.y*(1+m),p.c+(p.c-start)*m+low);
        }
        static IEnumerable<(List<Vector2> poly,Plane2 height,float start,float end,float low,float high,int row)> Bands(
            List<Vector2> poly,Plane2 plane,bool enabled,float step,float lip,float origin){
            if(poly.Count<3)yield break;
            if(!enabled||step<.00001f){
                yield return (poly,plane,0,1,0,0,0);yield break;
            }
            float min=float.PositiveInfinity,max=float.NegativeInfinity;
            foreach(var p in poly){min=Mathf.Min(min,plane.At(p));max=Mathf.Max(max,plane.At(p));}
            int first=Mathf.FloorToInt((min-origin)/step),last=Mathf.CeilToInt((max-origin)/step);
            for(int row=first;row<last;row++)foreach(var band in CourseBands(origin+row*step,origin+(row+1)*step,lip)){
                var part=Clip(Clip(poly,new Plane2(0,0,band.start),plane),plane,new Plane2(0,0,band.end));
                if(part.Count<3||Area(part)<.00000001f)continue;
                yield return (part,CoursePlane(plane,band.start,band.end,band.low,band.high),
                    band.start,band.end,band.low,band.high,row);
            }
        }
        static void BuildBayPatches(BayRoofJoin join,OpeningExtension authored,WorkshopRoofDetail main,WorkshopRoofType type,Rect limits,float mainOrigin,Plane2[] mainPlanes,int facing,Plane2? front,Rect roofBounds){
            join.front=front;
            bool inherit=authored.followMainRoofCourses&&main!=null;
            bool bayCourses=inherit?main.tileCourses:authored.tileCourses;
            float bayLip=bayCourses?Mathf.Clamp(inherit?main.courseLip:authored.courseLip,0,.06f):0;
            bool mainCourses=main!=null&&main.tileCourses&&(type==WorkshopRoofType.SingleHip||type==WorkshopRoofType.GabledTerrace||type==WorkshopRoofType.MonoPitch);
            float mainLip=mainCourses?Mathf.Clamp(main.courseLip,0,.06f):0;
            Plane2 Neg(Plane2 p)=>new Plane2(-p.n.x,-p.n.y,-p.c);
            Plane2 Diff(Plane2 a,Plane2 b)=>new Plane2(a.n.x-b.n.x,a.n.y-b.n.y,a.c-b.c);
            Plane2 Shift(Plane2 p,float h)=>new Plane2(p.n.x,p.n.y,p.c+h);
            var roofEdges=new[]{new Plane2(1,0,-roofBounds.xMin),new Plane2(-1,0,roofBounds.xMax),
                new Plane2(0,1,-roofBounds.yMin),new Plane2(0,-1,roofBounds.yMax)};
            List<Vector2> InRoof(List<Vector2> poly){
                foreach(var edge in roofEdges)poly=Clip(poly,Zero,edge);
                return poly;
            }
            IEnumerable<List<Vector2>> OutsideRoof(List<Vector2> poly){
                foreach(var edge in roofEdges){
                    var outside=Clip(poly,edge,Zero);
                    if(outside.Count>=3&&Area(outside)>=.00000001f)yield return outside;
                    poly=Clip(poly,Zero,edge);
                }
            }
            var domain=Rectangle(limits);
            foreach(var p in join.planes)domain=Clip(domain,Zero,p);
            if(front.HasValue)domain=Clip(domain,Zero,front.Value);
            for(int i=0;i<mainPlanes.Length;i++)if(i!=facing)domain=Clip(domain,mainPlanes[facing],mainPlanes[i]);
            // Bound the course enumeration only. The actual cut uses the planes
            // below and the height of each incoming main-roof triangle.
            foreach(var p in join.planes)domain=Clip(domain,join.main,Shift(p,1f));
            if(domain.Count<3)return;
            float x0=float.PositiveInfinity,y0=float.PositiveInfinity,x1=float.NegativeInfinity,y1=float.NegativeInfinity;
            foreach(var p in domain){x0=Mathf.Min(x0,p.x);y0=Mathf.Min(y0,p.y);x1=Mathf.Max(x1,p.x);y1=Mathf.Max(y1,p.y);}
            join.patchBounds=Rect.MinMaxRect(x0,y0,x1,y1);
            var mains=new List<(List<Vector2> poly,Plane2 height,float start,float end,float low,float high,int row)>();
            foreach(var band in Bands(domain,join.main,mainCourses,join.mainCourseStep,mainLip,
                type==WorkshopRoofType.SingleHip?0:mainOrigin))mains.Add(band);
            for(int i=0;i<join.planes.Length;i++){
                var plane=join.planes[i];var face=new List<Vector2>(domain);
                for(int j=0;j<join.planes.Length;j++)if(i!=j)face=Clip(face,plane,join.planes[j]);
                float scale=Mathf.Sqrt(1+plane.n.sqrMagnitude)/Mathf.Max(.001f,plane.n.magnitude);
                float step=inherit?join.mainCourseStep:Mathf.Clamp(authored.courseSpacing,.15f,.6f)/scale;
                bool channel=authored.valleyTreatment==BayValleyTreatment.Valley;
                bool metal=authored.valleyTreatment!=BayValleyTreatment.None;
                float half=channel?Mathf.Clamp(authored.valleyWidth,.04f,.3f)*.5f:
                    Mathf.Clamp(authored.flashingWidth,.04f,.3f)*.5f;
                float width=metal?half*(plane.n-join.main.n).magnitude:0;
                foreach(var band in Bands(face,plane,bayCourses,step,bayLip,0)){
                    // Positive half-planes describe the actual bay face and its
                    // course. Never derive a cutting plane from a tiny polygon.
                    var limitsForCut=new List<Plane2>{
                        new Plane2(1,0,-limits.xMin),new Plane2(-1,0,limits.xMax),
                        new Plane2(0,1,-limits.yMin),new Plane2(0,-1,limits.yMax)};
                    foreach(var p in join.planes)limitsForCut.Add(p);
                    for(int j=0;j<join.planes.Length;j++)if(i!=j)limitsForCut.Add(Diff(join.planes[j],plane));
                    for(int j=0;j<mainPlanes.Length;j++)if(j!=facing)limitsForCut.Add(Diff(mainPlanes[j],mainPlanes[facing]));
                    if(front.HasValue)limitsForCut.Add(front.Value);
                    if(bayCourses){
                        limitsForCut.Add(Shift(plane,-band.start));
                        limitsForCut.Add(Shift(Neg(plane),band.end));
                    }
                    join.cuts.Add(new BayCut{limits=limitsForCut.ToArray(),surface=band.height,clearance=channel?width:0});
                    // Beyond the physical main eave there is no valley to cut.
                    foreach(var outside in OutsideRoof(band.poly))
                        join.patches.Add(new BayPatch{face=i,row=band.row,start=band.start,end=band.end,
                            low=band.low,high=band.high,surface=band.height,mainSurface=join.main,polygon=outside});
                    foreach(var m in mains){
                        var poly=InRoof(new List<Vector2>(band.poly));
                        if(mainCourses){
                            poly=Clip(poly,new Plane2(0,0,m.start),join.main);
                            poly=Clip(poly,join.main,new Plane2(0,0,m.end));
                        }
                        var delta=Diff(band.height,m.height);
                        var visible=Clip(poly,new Plane2(0,0,channel?width:0),delta);
                        if(visible.Count>=3&&Area(visible)>=.00000001f)
                            join.patches.Add(new BayPatch{face=i,row=band.row,start=band.start,end=band.end,
                                low=band.low,high=band.high,surface=band.height,mainSurface=m.height,polygon=visible});
                        if(!metal||width<.00001f)continue;
                        var bayLead=Clip(Clip(poly,Zero,delta),delta,new Plane2(0,0,width));
                        var mainLead=Clip(Clip(poly,delta,Zero),Neg(Shift(delta,width)),Zero);
                        void Lead(List<Vector2> poly,Plane2 actual,Plane2 rim){
                            void Add(List<Vector2> part,Plane2 surface){
                                if(part.Count>=3&&Area(part)>=.00000001f)
                                    join.flashing.Add(new FlashPatch{surface=surface,rimSurface=actual,polygon=part,channel=channel,rim=rim});
                            }
                            if(!channel){Add(poly,actual);return;}
                            // A smooth lead bed follows the base slopes rather
                            // than copying the tiles' sawtooth course lifts.
                            var baseDelta=Diff(plane,join.main);
                            Add(Clip(poly,Zero,baseDelta),plane);
                            Add(Clip(poly,baseDelta,Zero),join.main);
                        }
                        Lead(bayLead,band.height,Shift(delta,-width));
                        Lead(mainLead,m.height,Shift(Neg(delta),-width));
                    }
                }
            }
        }
        internal static float CourseLift(float height,float step,float lip){
            if(step<=0||lip<=0)return 0;
            float phase=height/step-Mathf.Floor(height/step);
            return lip*(phase<.07f?phase/.07f:(1-phase)/.93f);
        }
        // Subdivide only the falling face. The short rising lip is continuous.
        internal static void TileFace(List<Vector2> polygon,Vector2 tangent,Plane2 plane,
            float start,float finish,int row,WorkshopTileFinish tiles,
            System.Action<List<Vector2>,System.Func<Vector3,Color32>> draw){
            if(polygon.Count<3)return;
            var axis=new Plane2(tangent.x,tangent.y,0);
            float left=float.PositiveInfinity,right=float.NegativeInfinity;
            foreach(var pt in polygon){left=Mathf.Min(left,axis.At(pt));right=Mathf.Max(right,axis.At(pt));}
            foreach(var span in TileSpan.Across(tiles,row,left,right)){
                var piece=Clip(Clip(polygon,new Plane2(0,0,span.left),axis),axis,new Plane2(0,0,span.right));
                if(piece.Count>=3)draw(piece,p=>span.Tint(Mathf.InverseLerp(start,finish,plane.At(new Vector2(p.x,p.y)))));
            }
        }
        // Same canonical horizontal and storey-height UV frame as shell walls.
        internal static Vector2 RoofWallUV(Vector3 point,bool vertical)=>new Vector2(vertical?point.y:point.x,-point.z/WorkshopDesign.StandardStoreyHeight);
        internal static HashSet<Vector2Int> BlockedCells(WorkshopDesign d,int level){
            var blocked=new HashSet<Vector2Int>();
            if(level+1>=d.StoreyCount)return blocked;
            foreach(var f in d.FloorsAt(level+1))if(f!=null)blocked.Add(new Vector2Int(f.x,f.y));
            var footprint=new HashSet<Vector2Int>();foreach(var f in d.FloorsAt(level))if(f!=null)footprint.Add(new Vector2Int(f.x,f.y));
            blocked.IntersectWith(footprint);return blocked;
        }
        internal static HashSet<Vector2Int> AvailableCells(WorkshopDesign d,int level,bool legacyMask){
            var data=d.Snapshot(level);var cells=new HashSet<Vector2Int>();var blocked=BlockedCells(d,level);
            foreach(var f in data.floors){
                if(f==null)continue;var p=new Vector2Int(f.x,f.y);
                if((!legacyMask||data.roofExcluded==null||!data.roofExcluded.Contains(p))&&!blocked.Contains(p))cells.Add(p);
            }
            return cells;
        }
        internal static bool StackFits(RectInt area,RoofStack stack){
            var margin=new Vector2(stack.width,stack.depth)*.5f+Vector2.one*.1f;
            var low=stack.center-margin;var high=stack.center+margin;
            return low.x>=area.xMin&&high.x<=area.xMax&&low.y>=area.yMin&&high.y<=area.yMax;
        }
        internal static List<RectInt> Rectangles(HashSet<Vector2Int> cells,int width,int depth){
            var remaining=new HashSet<Vector2Int>(cells);var result=new List<RectInt>();
            for(int y=0;y<depth;y++)for(int x=0;x<width;x++){
                if(!remaining.Contains(new Vector2Int(x,y)))continue;
                int w=1,h=1;while(remaining.Contains(new Vector2Int(x+w,y)))w++;
                bool row=true;while(row){for(int j=0;j<w;j++)if(!remaining.Contains(new Vector2Int(x+j,y+h))){row=false;break;}if(row)h++;}
                for(int j=0;j<w;j++)for(int k=0;k<h;k++)remaining.Remove(new Vector2Int(x+j,y+k));
                result.Add(new RectInt(x,y,w,h));
            }
            return result;
        }
        internal static WorkshopRoofSection FromLegacy(WorkshopStorey data,RectInt rect)=>new WorkshopRoofSection{
            rect=rect,type=data.roofType==WorkshopRoofType.None?WorkshopRoofType.GabledTerrace:data.roofType,pitch=data.roofPitch,direction=data.roofDirection,
            material=data.roofMaterial,wallMaterial=data.roofWallMaterial,uvScale=data.roofUVScale,uvOffset=data.roofUVOffset,detail=data.roofDetail?.Copy()??new WorkshopRoofDetail()};
        internal static List<WorkshopRoofSection> ConvertLegacy(WorkshopDesign d,int level){
            var data=d.Snapshot(level);var sections=new List<WorkshopRoofSection>();
            if(data.roofEnabled&&data.roofType!=WorkshopRoofType.None)
                foreach(var rect in Rectangles(AvailableCells(d,level,true),d.width,d.depth)){
                    var section=FromLegacy(data,rect);
                    section.detail.stacks.RemoveAll(stack=>!rect.Contains(Vector2Int.FloorToInt(stack.center)));
                    sections.Add(section);
                }
            return sections;
        }
        // Adding a storey copies the entire lower footprint. Offer an explicit,
        // undoable way to remove the copied cells outside an enclosed upper shell.
        internal static bool TryFootprintTrim(WorkshopDesign d,int level,out HashSet<Vector2Int> remove,out string reason){
            remove=new HashSet<Vector2Int>();
            if(level<=0||level>=d.StoreyCount){reason="Choose an upper storey.";return false;}
            var topology=new WorkshopGeometry.ExteriorTopology(d,level);
            if(!topology.HasClosedShell){reason="Close the upper exterior wall loop before fitting its footprint.";return false;}
            var data=d.Snapshot(level);
            var kept=new HashSet<Vector2Int>();
            foreach(var f in data.floors)if(f!=null){
                var q=new Vector2Int(f.x,f.y);
                if(topology.Encloses(q))kept.Add(q);else remove.Add(q);
            }
            if(remove.Count==0){reason="The footprint already fits the enclosed walls.";return false;}
            if(kept.Count==0){reason="The enclosed upper shell has no floor cells.";return false;}
            foreach(var w in data.walls)if(w!=null&&!kept.Contains(w.Start)&&!kept.Contains(w.Start-(w.vertical?Vector2Int.right:Vector2Int.up))){
                reason="Some walls outside the enclosed shell still need their floor cells.";return false;
            }
            if(level+1<d.StoreyCount)foreach(var f in d.FloorsAt(level+1))if(f!=null&&remove.Contains(new Vector2Int(f.x,f.y))){
                reason="Fit the footprint of the higher storey first.";return false;
            }
            reason=null;return true;
        }
        internal static void TrimFootprint(WorkshopDesign d,int level,HashSet<Vector2Int> remove){
            var data=d.Snapshot(level);
            data.floors.RemoveAll(f=>f!=null&&remove.Contains(new Vector2Int(f.x,f.y)));
            data.roofExcluded?.RemoveAll(q=>remove.Contains(q));
            // Keep authored settings on the surviving pieces of each rectangle.
            if(data.roofSections!=null&&data.roofSections.Count>0){
                var sections=new List<WorkshopRoofSection>();
                foreach(var section in data.roofSections){
                    if(section==null)continue;
                    var cells=new HashSet<Vector2Int>();
                    foreach(var q in section.rect.allPositionsWithin)if(!remove.Contains(q))cells.Add(q);
                    foreach(var rect in Rectangles(cells,d.width,d.depth)){
                        var piece=section.Copy();piece.rect=rect;
                        if(!rect.Equals(section.rect)){piece.mergeId=null;piece.mergeInto=null;}
                        sections.Add(piece);
                    }
                }
                data.roofSections.Clear();data.roofSections.AddRange(sections);
            }
        }
        internal static bool CrossGable(WorkshopDesign d,WorkshopRoofSection a,WorkshopRoofSection b){
            return a.type==WorkshopRoofType.GabledTerrace&&b.type==a.type&&
                RidgeRunsNorthSouth(a.direction,d.roadFrontage)!=RidgeRunsNorthSouth(b.direction,d.roadFrontage);
        }
        // Keep authored rectangles intact. A branch joining a perpendicular
        // host is extended into the host to its logical ridge for generation.
        internal static bool TryMergeRect(WorkshopDesign d,int level,WorkshopRoofSection branch,WorkshopRoofSection host,out RectInt result){
            result=branch.rect;
            if(host==null||host==branch||!CrossGable(d,branch,host))return false;
            var a=branch.rect;var b=host.rect;
            bool ns=RidgeRunsNorthSouth(branch.direction,d.roadFrontage);
            bool transverse=ns?a.xMin<b.xMax&&a.xMax>b.xMin:a.yMin<b.yMax&&a.yMax>b.yMin;
            if(!transverse)return false;
            int low=ns?a.yMin:a.xMin,high=ns?a.yMax:a.xMax;
            int hostLow=ns?b.yMin:b.xMin,hostHigh=ns?b.yMax:b.xMax;
            if(high<hostLow||low>hostHigh)return false;
            int start=low,end=high;
            if(low<hostLow&&high<=hostHigh)end=Mathf.Max(high,Mathf.CeilToInt((hostLow+hostHigh)*.5f));
            else if(high>hostHigh&&low>=hostLow)start=Mathf.Min(low,Mathf.FloorToInt((hostLow+hostHigh)*.5f));
            var candidate=ns?new RectInt(a.xMin,start,a.width,end-start):new RectInt(start,a.yMin,end-start,a.height);
            if(!candidate.Overlaps(b))return false;
            if(ValidSection(d,level,candidate,branch,out _)){result=candidate;return true;}
            return a.Overlaps(b)&&ValidSection(d,level,a,branch,out _);
        }
        internal static RectInt EffectiveSectionRect(WorkshopDesign d,int level,WorkshopRoofSection section){
            if(string.IsNullOrEmpty(section.mergeInto))return section.rect;
            var sections=d.Snapshot(level).roofSections;
            var host=sections?.Find(q=>q!=null&&q!=section&&q.mergeId==section.mergeInto);
            return TryMergeRect(d,level,section,host,out var r)?r:section.rect;
        }
        internal static bool ValidSection(WorkshopDesign d,int level,RectInt rect,WorkshopRoofSection ignore,out string reason){
            if(level<0||level>=d.StoreyCount){reason="Choose a valid roof storey.";return false;}
            if(rect.width<1||rect.height<1||rect.xMin<0||rect.yMin<0||rect.xMax>d.width||rect.yMax>d.depth){reason="Roof rectangle must fit inside the plot.";return false;}
            var cells=AvailableCells(d,level,false);
            foreach(var q in rect.allPositionsWithin)if(!cells.Contains(q)){
                reason=d.ContainsCell(level,q.x,q.y)?$"Cell {q.x}, {q.y} is blocked by the footprint above. Use Fit upper footprint to walls or shrink it in Floors > Footprint.":$"Cell {q.x}, {q.y} is outside this storey footprint. Extend it in the Floors tool.";return false;
            }
            var data=d.Snapshot(level);
            if(data.manualRoofs&&data.roofSections!=null)foreach(var other in data.roofSections)if(other!=null&&other!=ignore&&other.rect.Overlaps(rect)&&!CrossGable(d,ignore??FromLegacy(data,rect),other)){reason="Only perpendicular gables can overlap. Rotate the ridge in New section defaults.";return false;}
            reason=null;return true;
        }
        internal static List<WorkshopRoofSection> Cut(List<WorkshopRoofSection> sections,RectInt cut){
            var result=new List<WorkshopRoofSection>();
            foreach(var section in sections){
                if(section==null)continue;
                var r=section.rect;
                if(!r.Overlaps(cut)){result.Add(section);continue;}
                int l=Mathf.Max(r.xMin,cut.xMin),b=Mathf.Max(r.yMin,cut.yMin),rr=Mathf.Min(r.xMax,cut.xMax),t=Mathf.Min(r.yMax,cut.yMax);
                void Add(int x,int y,int w,int h){if(w<1||h<1)return;var piece=section.Copy();piece.rect=new RectInt(x,y,w,h);piece.mergeId=null;piece.mergeInto=null;result.Add(piece);}
                Add(r.xMin,r.yMin,r.width,b-r.yMin);Add(r.xMin,t,r.width,r.yMax-t);
                Add(r.xMin,b,l-r.xMin,t-b);Add(rr,b,r.xMax-rr,t-b);
            }
            return result;
        }
        internal static WorkshopGeometry.Part Build(WorkshopDesign d,int level){
            var data=d.Snapshot(level);
            if(!data.manualRoofs)return BuildSingle(d,level,null);
            var parts=new List<WorkshopGeometry.Part>();
            try{
                if(data.roofSections!=null)foreach(var section in data.roofSections){
                    if(section==null||section.type==WorkshopRoofType.None)continue;
                    var part=BuildSingle(d,level,section);if(part!=null)parts.Add(part);
                }
                if(parts.Count==0)return null;
                // Keep all material buckets/editable roof geometry in one baked part.
                var shades=new List<Color32>();var vertices=new List<Vector3>();var uv=new List<Vector2>();var materials=new List<Material>();var buckets=new List<List<int>>();
                foreach(var part in parts){
                    int offset=vertices.Count;vertices.AddRange(part.mesh.vertices);uv.AddRange(part.mesh.uv);
                    var colors=part.mesh.colors32;
                    if(colors.Length==0)while(shades.Count<vertices.Count)shades.Add(Color.white);
                    else shades.AddRange(colors);
                    for(int i=0;i<part.mesh.subMeshCount;i++){
                        var material=part.materials[i];int slot=materials.IndexOf(material);
                        if(slot<0){slot=materials.Count;materials.Add(material);buckets.Add(new List<int>());}
                        foreach(int index in part.mesh.GetTriangles(i))buckets[slot].Add(index+offset);
                    }
                }
                var mesh=new Mesh{name="Authored roof sections",indexFormat=vertices.Count>65535?IndexFormat.UInt32:IndexFormat.UInt16};
                mesh.SetVertices(vertices);if(shades.Exists(c=>c.a==57))mesh.SetColors(shades);mesh.SetUVs(0,uv);mesh.subMeshCount=buckets.Count;
                for(int i=0;i<buckets.Count;i++)mesh.SetTriangles(buckets[i],i);
                mesh.RecalculateNormals();mesh.RecalculateBounds();if(vertices.Count>0)mesh.RecalculateTangents();
                return new WorkshopGeometry.Part{name=mesh.name,mesh=mesh,materials=materials.ToArray()};
            }finally{foreach(var part in parts)part.Dispose();}
        }
        internal static WorkshopGeometry.Part BuildSingle(WorkshopDesign d,int level,WorkshopRoofSection section){
            var data=d.Snapshot(level);
            var roofType=section!=null?section.type:data.roofType;
            if(roofType==WorkshopRoofType.None||(section==null&&!data.roofEnabled))return null;
            var cells=AvailableCells(d,level,section==null);
            var effective=new Dictionary<WorkshopRoofSection,RectInt>();
            if(data.roofSections!=null)foreach(var q in data.roofSections)if(q!=null)effective[q]=EffectiveSectionRect(d,level,q);
            RectInt Coverage(WorkshopRoofSection q)=>effective.TryGetValue(q,out var area)?area:q.rect;
            if(section!=null)cells.RemoveWhere(q=>!Coverage(section).Contains(q));
            if(cells.Count==0)return null;
            var detail=(section!=null?section.detail:data.roofDetail)??new WorkshopRoofDetail();
            var roofPitch=section!=null?section.pitch:data.roofPitch;
            var roofUVScale=section!=null?section.uvScale:data.roofUVScale;
            var roofUVOffset=section!=null?section.uvOffset:data.roofUVOffset;
            var roofMaterial=section!=null?section.material:data.roofMaterial;
            var roofWallMaterial=section!=null?section.wallMaterial:data.roofWallMaterial;
            var orientation=section!=null?section.direction:data.roofDirection;
            var footprint=new HashSet<Vector2Int>();foreach(var floor in data.floors)footprint.Add(new Vector2Int(floor.x,floor.y));
            var wallByEdge=new Dictionary<Vector3Int,WorkshopWall>();foreach(var wall in data.walls)if(wall!=null)wallByEdge[new Vector3Int(wall.x,wall.y,wall.vertical?1:0)]=wall;
            var fit=new WorkshopGeometry.BoundaryFit(d,data.walls,level);
            // A cross gable can hide only part of an edge. Classify each
            // logical wall segment, and allow the roof envelope to extend across
            // the hidden segments when the intersecting roof covers them.
            Vector2Int OutsideCell(int ex,int ey,bool vertical,int outside)=>
                new Vector2Int(ex+(vertical&&outside<0?-1:0),ey+(!vertical&&outside<0?-1:0));
            bool ExposedCell(int ex,int ey,bool vertical,int outside){
                return !footprint.Contains(OutsideCell(ex,ey,vertical,outside))&&
                    wallByEdge.TryGetValue(new Vector3Int(ex,ey,vertical?1:0),out var wall)&&wall.exterior&&!wall.partyWall;
            }
            bool JoinedCell(WorkshopRoofSection owner,Vector2Int neighbour){
                return owner!=null&&data.roofSections!=null&&data.roofSections.Exists(other=>other!=null&&other!=owner&&
                    Coverage(owner).Overlaps(Coverage(other))&&CrossGable(d,owner,other)&&Coverage(other).Contains(neighbour));
            }
            float EdgeOffset(WorkshopRoofSection owner,int x,int y,int count,bool vertical,int outside){
                float half=float.PositiveInfinity;
                for(int i=0;i<count;i++){
                    int ex=x+(vertical?0:i),ey=y+(vertical?i:0);
                    var neighbour=OutsideCell(ex,ey,vertical,outside);
                    if(!footprint.Contains(neighbour)&&wallByEdge.TryGetValue(new Vector3Int(ex,ey,vertical?1:0),out var wall)&&wall.exterior)
                        half=Mathf.Min(half,d.Thickness(wall,level)*.5f+(wall.partyWall?0:Mathf.Clamp(data.wallDetail?.outwardProjection??0,0,.3f)));
                    else if(!JoinedCell(owner,neighbour))return 0;
                }
                return float.IsInfinity(half)?0:half;
            }
            // Edges are south, east, north, west, in counterclockwise order.
            (int x,int y,int count,bool vertical,int outside) Edge(RectInt rect,int edge){
                switch(edge){
                    case 0:return (rect.xMin,rect.yMin,rect.width,false,-1);
                    case 1:return (rect.xMax,rect.yMin,rect.height,true,1);
                    case 2:return (rect.xMin,rect.yMax,rect.width,false,1);
                    default:return (rect.xMin,rect.yMin,rect.height,true,-1);
                }
            }
            bool CanExtend(WorkshopRoofSection owner,RectInt rect,int edge){
                var e=Edge(rect,edge);bool exposed=false;
                for(int i=0;i<e.count;i++){
                    int ex=e.x+(e.vertical?0:i),ey=e.y+(e.vertical?i:0);
                    if(wallByEdge.TryGetValue(new Vector3Int(ex,ey,e.vertical?1:0),out var wall)&&wall.partyWall)return false;
                    if(ExposedCell(ex,ey,e.vertical,e.outside))exposed=true;
                    else if(!JoinedCell(owner,OutsideCell(ex,ey,e.vertical,e.outside)))return false;
                }
                return exposed;
            }
            Rect WallBounds(WorkshopRoofSection owner,RectInt rect){
                float Offset(int edge){var e=Edge(rect,edge);return EdgeOffset(owner,e.x,e.y,e.count,e.vertical,e.outside);}
                var low=fit.Map(new Vector3(rect.xMin-Offset(3),rect.yMin-Offset(0),0));
                var high=fit.Map(new Vector3(rect.xMax+Offset(1),rect.yMax+Offset(2),0));
                return Rect.MinMaxRect(low.x,low.y,high.x,high.y);
            }
            Rect RoofBounds(WorkshopRoofSection owner,RectInt rect,WorkshopRoofDetail opt){
                var wall=WallBounds(owner,rect);opt=opt??new WorkshopRoofDetail();
                float Extension(int edge)=>Mathf.Clamp(opt.Overhang(edge),opt.edgeStyle==WorkshopRoofEdgeStyle.None?0:.003f,.5f);
                return Rect.MinMaxRect(
                    CanExtend(owner,rect,3)?wall.xMin-Extension(3):wall.xMin,
                    CanExtend(owner,rect,0)?wall.yMin-Extension(0):wall.yMin,
                    CanExtend(owner,rect,1)?wall.xMax+Extension(1):wall.xMax,
                    CanExtend(owner,rect,2)?wall.yMax+Extension(2):wall.yMax);
            }
            Plane2[] FittedPlanes(WorkshopRoofSection owner,RectInt rect,WorkshopRoofType type,WorkshopRoofDirection direction,Rect bounds){
                var result=StandardPlanes(type,direction,d.roadFrontage,detail,bounds.xMin,bounds.xMax,bounds.yMin,bounds.yMax);
                if(owner==null||type!=WorkshopRoofType.MonoPitch||data.roofSections==null)return result;
                var rise=ResolveDirection(direction,d.roadFrontage);
                int highEdge=rise==WorkshopRoofDirection.North?2:rise==WorkshopRoofDirection.East?1:rise==WorkshopRoofDirection.South?0:3;
                // Opposing mono-pitches that meet along their high edge must
                // retain a common datum, even with different wall clearances.
                float Setback(RectInt logical,Rect physical,int high){
                    switch(high){
                        case 0:return Mathf.Max(0,physical.yMax-logical.yMax);
                        case 1:return Mathf.Max(0,logical.xMin-physical.xMin);
                        case 2:return Mathf.Max(0,logical.yMin-physical.yMin);
                        default:return Mathf.Max(0,physical.xMax-logical.xMax);
                    }
                }
                float setback=Setback(rect,bounds,highEdge);bool paired=false;
                foreach(var other in data.roofSections){
                    if(other==null||other==owner||other.type!=WorkshopRoofType.MonoPitch)continue;
                    var otherRise=ResolveDirection(other.direction,d.roadFrontage);
                    if((highEdge==0&&otherRise!=WorkshopRoofDirection.North)||(highEdge==1&&otherRise!=WorkshopRoofDirection.West)||
                        (highEdge==2&&otherRise!=WorkshopRoofDirection.South)||(highEdge==3&&otherRise!=WorkshopRoofDirection.East))continue;
                    var q=other.rect;
                    bool adjacent=highEdge==0?q.yMax==rect.yMin:highEdge==1?q.xMin==rect.xMax:highEdge==2?q.yMin==rect.yMax:q.xMax==rect.xMin;
                    bool overlaps=highEdge%2==0?q.xMin<rect.xMax&&q.xMax>rect.xMin:q.yMin<rect.yMax&&q.yMax>rect.yMin;
                    if(!adjacent||!overlaps)continue;
                    paired=true;setback=Mathf.Max(setback,Setback(q,WallBounds(other,q),(highEdge+2)%4));
                }
                if(!paired)return result;
                result=StandardPlanes(type,direction,d.roadFrontage,detail,rect.xMin,rect.xMax,rect.yMin,rect.yMax);
                result[0].c+=setback;
                return result;
            }
            Plane2[] SectionPlanes(WorkshopRoofSection other)=>FittedPlanes(other,Coverage(other),other.type,other.direction,WallBounds(other,Coverage(other)));
            float Surface(Plane2[] pp,float pitch,Vector2 p){
                float z=float.PositiveInfinity;foreach(var plane in pp)z=Mathf.Min(z,plane.At(p));
                return d.wallHeight+.025f+z*Mathf.Tan(Mathf.Clamp(pitch,5,60)*Mathf.Deg2Rad);
            }
            var shades=new List<Color32>();var verts=new List<Vector3>();var uv=new List<Vector2>();var roof=new List<int>();var ends=new List<int>();
            var flashingTris=new List<int>();var edgeTris=new List<int>();var ridgeTris=new List<int>();var gutterTris=new List<int>();var cornerBuckets=new List<(Material material,List<int> tris)>();var soffitTris=new List<int>();
            float slope=Mathf.Tan(Mathf.Clamp(roofPitch,5,60)*Mathf.Deg2Rad);
            // Subtract the other gable's convex volume. Split UVs at precisely
            // the same fraction as positions, including on raised tile courses.
            var joins=new List<(Rect bounds,Rect wallBounds,Plane2[] planes,float slope,float lip)>();
            float Lip(WorkshopRoofDetail opt)=>opt!=null&&opt.tileCourses?Mathf.Clamp(opt.courseLip,0,.06f):0;
            if(section!=null&&data.roofSections!=null)foreach(var other in data.roofSections)
                if(other!=null&&other!=section&&Coverage(section).Overlaps(Coverage(other))&&CrossGable(d,section,other))
                    joins.Add((RoofBounds(other,Coverage(other),other.detail),WallBounds(other,Coverage(other)),SectionPlanes(other),Mathf.Tan(Mathf.Clamp(other.pitch,5,60)*Mathf.Deg2Rad),Lip(other.detail)));
            var valleys=new List<int>();
            var bayJoins=new List<BayRoofJoin>();
            if(level==1){
                int active=d.activeStorey;
                try{d.activeStorey=1;foreach(var bay in WorkshopGeometry.BayRuns(d,out _))
                    if(bay.roofJoin!=null&&bay.roofJoin.section==section)bayJoins.Add(bay.roofJoin);
                }finally{d.activeStorey=active;}
            }
            Rect currentWall=default,currentBounds=default;
            Plane2 tilePlane=default;
            bool joinedGutter=false;
            void Tri(Vector3 a,Vector3 b,Vector3 c,Vector3 desired,List<int> triangles,Vector2 ua,Vector2 ub,Vector2 uc,System.Func<Vector3,Color32> shade=null){
                void Split(Vector3 p,Vector3 q,Vector3 r,Vector2 u,Vector2 v,Vector2 w,int index){
                    if(index>=joins.Count){CutBays(p,q,r,u,v,w,0);return;}
                    var join=joins[index];var box=triangles==ends?join.wallBounds:join.bounds;
                    bool Same(float lhs,float rhs)=>Mathf.Abs(lhs-rhs)<.002f;
                    // Along a shared exterior wall the higher slope owns its
                    // overhang and trim, including when the lower roof has a
                    // wider authored overhang than the higher roof.
                    if(triangles!=ends){
                        float extra=(triangles==gutterTris||triangles==edgeTris||triangles==soffitTris)?.4f+Mathf.Clamp(detail.fasciaProjection,0,.25f):0;
                        if(Same(currentWall.xMin,join.wallBounds.xMin))box.xMin=Mathf.Min(box.xMin,currentBounds.xMin-extra);
                        if(Same(currentWall.xMax,join.wallBounds.xMax))box.xMax=Mathf.Max(box.xMax,currentBounds.xMax+extra);
                        if(Same(currentWall.yMin,join.wallBounds.yMin))box.yMin=Mathf.Min(box.yMin,currentBounds.yMin-extra);
                        if(Same(currentWall.yMax,join.wallBounds.yMax))box.yMax=Mathf.Max(box.yMax,currentBounds.yMax+extra);
                    }
                    float Distance(Vector3 pt,int k){
                        if(k==0)return pt.x-box.xMin;
                        if(k==1)return box.xMax-pt.x;
                        if(k==2)return pt.y-box.yMin;
                        if(k==3)return box.yMax-pt.y;
                        float height=triangles==roof?tilePlane.At(pt)*slope:-pt.z-d.wallHeight-.025f;
                        return join.planes[k-4].At(pt)*join.slope-height;
                    }
                    // Most tiles miss the overlap entirely. Avoid allocations and
                    // unnecessary splits for wholly exposed or buried triangles.
                    bool buried=true;
                    for(int k=0;k<6;k++){
                        float dp=Distance(p,k),dq=Distance(q,k),dr=Distance(r,k);
                        if(dp<0&&dq<0&&dr<0){Split(p,q,r,u,v,w,index+1);return;}
                        if(dp<0||dq<0||dr<0)buried=false;
                    }
                    if(buried)return;
                    var inside=new List<(Vector3 pt,Vector2 tex)>(9){(p,u),(q,v),(r,w)};
                    var outside=new List<(Vector3 pt,Vector2 tex)>(9);
                    var keep=new List<(Vector3 pt,Vector2 tex)>(9);
                    for(int k=0;k<6&&inside.Count>=3;k++){
                        keep.Clear();outside.Clear();
                        for(int j=0;j<inside.Count;j++){
                            var start=inside[j];var end=inside[(j+1)%inside.Count];
                            float ds=Distance(start.pt,k),de=Distance(end.pt,k);
                            if(ds>=0)keep.Add(start);else outside.Add(start);
                            if((ds>=0)==(de>=0))continue;
                            float t=ds/(ds-de);
                            var cut=(Vector3.Lerp(start.pt,end.pt,t),Vector2.Lerp(start.tex,end.tex,t));
                            keep.Add(cut);outside.Add(cut);
                        }
                        for(int j=2;j<outside.Count;j++)Split(outside[0].pt,outside[j-1].pt,outside[j].pt,
                            outside[0].tex,outside[j-1].tex,outside[j].tex,index+1);
                        var temp=inside;inside=keep;keep=temp;
                    }
                }
                void CutBays(Vector3 p,Vector3 q,Vector3 r,Vector2 u,Vector2 v,Vector2 w,int index){
                    if(joinedGutter||index>=bayJoins.Count||(triangles!=roof&&triangles!=ends&&triangles!=edgeTris&&triangles!=gutterTris&&triangles!=soffitTris&&triangles!=ridgeTris&&triangles!=flashingTris)){
                        Emit(p,q,r,desired,triangles,u,v,w,shade);return;
                    }
                    var join=bayJoins[index];
                    var centre=Vector2.zero;foreach(var x in join.domain)centre+=x;centre/=join.domain.Count;
                    for(int k=0;triangles!=roof&&k<join.domain.Count;k++){
                        var edge=InwardPlane(join.domain[k],join.domain[(k+1)%join.domain.Count],centre);
                        if(edge.At(p)<0&&edge.At(q)<0&&edge.At(r)<0){CutBays(p,q,r,u,v,w,index+1);return;}
                    }
                    var inside=new List<(Vector3 pt,Vector2 tex)>{(p,u),(q,v),(r,w)};
                    if(triangles==roof&&(join.cuts.Count==0||
                        Mathf.Max(p.x,Mathf.Max(q.x,r.x))<join.patchBounds.xMin||
                        Mathf.Min(p.x,Mathf.Min(q.x,r.x))>join.patchBounds.xMax||
                        Mathf.Max(p.y,Mathf.Max(q.y,r.y))<join.patchBounds.yMin||
                        Mathf.Min(p.y,Mathf.Min(q.y,r.y))>join.patchBounds.yMax)){
                        CutBays(p,q,r,u,v,w,index+1);return;
                    }
                    if(triangles==roof){
                        // Subtract only the volume above this main-roof triangle.
                        // Course settings never independently define the hole.
                        var pieces=new List<List<(Vector3 pt,Vector2 tex)>>{inside};
                        foreach(var cut in join.cuts){
                            float Height(Vector3 v)=>cut.surface.At(v)+v.z+d.wallHeight+.025f+cut.clearance;
                            bool Miss(List<(Vector3 pt,Vector2 tex)> poly){
                                foreach(var edge in cut.limits){
                                    bool allOut=true;foreach(var vtx in poly)if(edge.At(vtx.pt)>=0){allOut=false;break;}
                                    if(allOut)return true;
                                }
                                foreach(var vtx in poly)if(Height(vtx.pt)>=0)return false;
                                return true;
                            }
                            var next=new List<List<(Vector3 pt,Vector2 tex)>>();
                            foreach(var piece in pieces){
                                if(Miss(piece)){next.Add(piece);continue;}
                                var remainder=piece;
                                for(int k=0;k<=cut.limits.Length&&remainder.Count>=3;k++){
                                    float Distance(Vector3 v)=>k==cut.limits.Length?Height(v):cut.limits[k].At(v);
                                    var kept=new List<(Vector3 pt,Vector2 tex)>();var outside=new List<(Vector3 pt,Vector2 tex)>();
                                    for(int j=0;j<remainder.Count;j++){
                                        var s=remainder[j];var e=remainder[(j+1)%remainder.Count];
                                        float ds=Distance(s.pt),de=Distance(e.pt);
                                        if(ds>=0)kept.Add(s);else outside.Add(s);
                                        if((ds>=0)==(de>=0))continue;
                                        float t=ds/(ds-de);
                                        var clipped=(Vector3.Lerp(s.pt,e.pt,t),Vector2.Lerp(s.tex,e.tex,t));
                                        kept.Add(clipped);outside.Add(clipped);
                                    }
                                    if(outside.Count>=3)next.Add(outside);
                                    remainder=kept;
                                }
                            }
                            pieces=next;if(pieces.Count==0)return;
                        }
                        foreach(var piece in pieces)for(int j=2;j<piece.Count;j++)
                            CutBays(piece[0].pt,piece[j-1].pt,piece[j].pt,piece[0].tex,piece[j-1].tex,piece[j].tex,index+1);
                        return;
                    }
                    for(int k=0;k<join.domain.Count&&inside.Count>=3;k++){
                        var edge=InwardPlane(join.domain[k],join.domain[(k+1)%join.domain.Count],centre);
                        var kept=new List<(Vector3 pt,Vector2 tex)>();var outside=new List<(Vector3 pt,Vector2 tex)>();
                        for(int i=0;i<inside.Count;i++){
                            var start=inside[i];var end=inside[(i+1)%inside.Count];
                            float ds=edge.At(start.pt),de=edge.At(end.pt);
                            if(ds>=0)kept.Add(start);else outside.Add(start);
                            if((ds>=0)==(de>=0))continue;
                            float t=ds/(ds-de);
                            var cut=(Vector3.Lerp(start.pt,end.pt,t),Vector2.Lerp(start.tex,end.tex,t));

                            kept.Add(cut);outside.Add(cut);
                        }
                        for(int j=2;j<outside.Count;j++)CutBays(outside[0].pt,outside[j-1].pt,outside[j].pt,outside[0].tex,outside[j-1].tex,outside[j].tex,index+1);
                        inside=kept;
                    }
                }
                Split(a,b,c,ua,ub,uc,0);
            }
            void Emit(Vector3 a,Vector3 b,Vector3 c,Vector3 desired,List<int> triangles,Vector2 ua,Vector2 ub,Vector2 uc,System.Func<Vector3,Color32> shade=null){
                var cross=Vector3.Cross(b-a,c-a);if(cross.sqrMagnitude<1e-10f)return;
                if(Vector3.Dot(cross,desired)<0){var t=b;b=c;c=t;var u=ub;ub=uc;uc=u;}
                if(shade==null){shades.Add(Color.white);shades.Add(Color.white);shades.Add(Color.white);}
                else {shades.Add(shade(a));shades.Add(shade(b));shades.Add(shade(c));}
                Vector2 Map(Vector2 p){
                    Vector2 scale=Vector2.one,offset=Vector2.zero;
                    if(triangles==edgeTris){scale=detail.edgeUVScale;offset=detail.edgeUVOffset;}
                    else if(triangles==gutterTris){scale=detail.gutterUVScale;offset=detail.gutterUVOffset;}
                    else if(triangles==soffitTris){scale=detail.soffitUVScale;offset=detail.soffitUVOffset;}
                    else if(triangles==flashingTris){scale=detail.flashingUVScale;offset=detail.flashingUVOffset;}
                    else if(triangles==valleys&&section!=null){scale=section.valleyUVScale;offset=section.valleyUVOffset;}
                    return Vector2.Scale(p,scale==Vector2.zero?Vector2.one:scale)+offset;
                }
                int k=verts.Count;verts.Add(a);verts.Add(b);verts.Add(c);uv.Add(Map(ua));uv.Add(Map(ub));uv.Add(Map(uc));triangles.Add(k);triangles.Add(k+1);triangles.Add(k+2);
            }
            // Extrude a cross-section along one straight run. Profile coordinates
            // are metres across the run and metres vertically above its reference.
            // Clockwise profile viewed in (across, up); UVs use physical distances.
            void Sweep(Vector3[] a,Vector3[] b,List<int> bucket,bool cap,bool capStart=true,bool capEnd=true,float station=0){
                Vector2 UV(Vector2 p)=>bucket==ridgeTris?Vector2.Scale(p+new Vector2(station,0),detail.ridgeUVScale==Vector2.zero?Vector2.one:detail.ridgeUVScale)+detail.ridgeUVOffset:p;
                float length=Vector3.Distance(a[0],b[0]),v=0;
                for(int k=0;k<a.Length;k++){
                    int j=(k+1)%a.Length;
                    float next=v+Vector3.Distance(a[k],a[j]);
                    var normal=Vector3.Cross(a[j]-a[k],b[k]-a[k]);
                    if(normal.sqrMagnitude<1e-10f)normal=Vector3.Cross(a[j]-a[k],b[j]-a[k]);
                    Tri(a[k],a[j],b[j],normal,bucket,UV(new Vector2(0,v)),UV(new Vector2(0,next)),UV(new Vector2(length,next)));
                    Tri(a[k],b[j],b[k],normal,bucket,UV(new Vector2(0,v)),UV(new Vector2(length,next)),UV(new Vector2(length,v)));
                    v=next;
                }
                if(!cap)return;
                var dir=b[0]-a[0];
                // Project the top contour down to the roof-following underside.
                // A single triangle fan would bridge across a pitched underside.
                void End(Vector3[] section,Vector3 outward){
                    Vector3 Lower(int index)=>section[section.Length-1-index];
                    var across=Vector3.Cross(Vector3.forward,outward).normalized;
                    Vector2 Map(Vector3 point)=>UV(new Vector2(Vector3.Dot(point,across),-point.z));
                    for(int i=0;i<section.Length/2-1;i++){
                        var l=section[i];var r=section[i+1];
                        var lb=Lower(i);var rb=Lower(i+1);
                        Tri(l,r,rb,outward,bucket,Map(l),Map(r),Map(rb));
                        Tri(l,rb,lb,outward,bucket,Map(l),Map(rb),Map(lb));
                    }
                }
                if(capStart)End(a,-dir);if(capEnd)End(b,dir);
            }
            int pipeIndex=0;
            for(int y=0;y<d.depth;y++)for(int x=0;x<d.width;x++){
                if(!cells.Contains(new Vector2Int(x,y)))continue;
                int w=1,h=1;while(cells.Contains(new Vector2Int(x+w,y)))w++;
                bool row=true;while(row){for(int j=0;j<w;j++)if(!cells.Contains(new Vector2Int(x+j,y+h))){row=false;break;}if(row)h++;}
                for(int j=0;j<w;j++)for(int k=0;k<h;k++)cells.Remove(new Vector2Int(x+j,y+k));
                var rect=new RectInt(x,y,w,h);
                var wallBounds=WallBounds(section,rect);var bounds=RoofBounds(section,rect,detail);
                int partyEnd=-1;
                if(roofType==WorkshopRoofType.SingleHip){
                    int edge=RidgeRunsNorthSouth(orientation,d.roadFrontage)?(detail.hipHigh?0:2):(detail.hipHigh?3:1);
                    var endEdge=Edge(rect,edge);
                    bool party=true;
                    for(int k=0;k<endEdge.count;k++)
                        if(!wallByEdge.TryGetValue(new Vector3Int(endEdge.x+(endEdge.vertical?0:k),endEdge.y+(endEdge.vertical?k:0),endEdge.vertical?1:0),out var wall)||!wall.partyWall)party=false;
                    if(party){
                        partyEnd=edge;
                        if(edge==0)bounds.yMin=rect.yMin;
                        if(edge==1)bounds.xMax=rect.xMax;
                        if(edge==2)bounds.yMax=rect.yMax;
                        if(edge==3)bounds.xMin=rect.xMin;
                    }
                }
                currentWall=wallBounds;currentBounds=bounds;
                float l=wallBounds.xMin,r=wallBounds.xMax,b=wallBounds.yMin,t=wallBounds.yMax;
                float L=bounds.xMin,R=bounds.xMax,B=bounds.yMin,T=bounds.yMax;
                var wallPolygon=new List<Vector2>{new Vector2(l,b),new Vector2(r,b),new Vector2(r,t),new Vector2(l,t)};
                var polygon=new List<Vector2>{new Vector2(L,B),new Vector2(R,B),new Vector2(R,T),new Vector2(L,T)};
                bool[] exposed={CanExtend(section,rect,0),CanExtend(section,rect,1),CanExtend(section,rect,2),CanExtend(section,rect,3)};

                // All slopes reference the fitted wall face, independent of
                // overhang. In particular the low mono-pitch eave must meet
                // the exterior face, not the wall centreline.
                var planes=FittedPlanes(section,rect,roofType,orientation,wallBounds);
                List<(Vector2 start,Vector2 end,bool atStart,bool atEnd)> Runs(int edge,bool parapet=false){
                    var e=Edge(rect,edge);var result=new List<(Vector2,Vector2,bool,bool)>();
                    if(!parapet&&!exposed[edge])return result;
                    var a=polygon[edge];var c=polygon[(edge+1)%4];
                    bool reversed=edge>=2;
                    Vector2 Point(int index){
                        if(index==0)return a;
                        if(index==e.count)return c;
                        int grid=reversed?e.count-index:index;
                        var mapped=fit.Map(new Vector3(e.x+(e.vertical?0:grid),e.y+(e.vertical?grid:0),0));
                        return e.vertical?new Vector2(a.x,mapped.y):new Vector2(mapped.x,a.y);
                    }
                    bool IsExposed(int index){
                        int cell=reversed?e.count-1-index:index;
                        if(parapet){
                            int ex=e.x+(e.vertical?0:cell),ey=e.y+(e.vertical?cell:0);
                            var outside=OutsideCell(ex,ey,e.vertical,e.outside);
                            if(footprint.Contains(outside)||JoinedCell(section,outside))return false;
                            return !wallByEdge.TryGetValue(new Vector3Int(ex,ey,e.vertical?1:0),out var boundary)||!boundary.partyWall;
                        }
                        return ExposedCell(e.x+(e.vertical?0:cell),e.y+(e.vertical?cell:0),e.vertical,e.outside);
                    }
                    for(int i=0;i<e.count;){
                        if(!IsExposed(i)){i++;continue;}
                        int start=i;while(i<e.count&&IsExposed(i))i++;
                        result.Add((Point(start),Point(i),start==0,i==e.count));
                    }
                    return result;
                }
                var runs=new[]{Runs(0),Runs(1),Runs(2),Runs(3)};
                if(joins.Count>0)for(int edge=0;edge<4;edge++){
                    var visible=new List<(Vector2 start,Vector2 end,bool atStart,bool atEnd)>();
                    foreach(var run in runs[edge]){
                        Vector2 OnWall(Vector2 p)=>edge==0?new Vector2(p.x,b):edge==1?new Vector2(r,p.y):edge==2?new Vector2(p.x,t):new Vector2(l,p.y);
                        var a=OnWall(run.start);var c=OnWall(run.end);
                        var actualA=run.start;var actualC=run.end;
                        var cuts=new List<float>{0,1};
                        void Cut(float f,float g){if(f*g<0)cuts.Add(f/(f-g));}
                        foreach(var join in joins){
                            var box=join.wallBounds;
                            Cut(a.x-box.xMin,c.x-box.xMin);Cut(a.x-box.xMax,c.x-box.xMax);
                            Cut(a.y-box.yMin,c.y-box.yMin);Cut(a.y-box.yMax,c.y-box.yMax);
                            var roofBox=join.bounds;
                            Cut(actualA.x-roofBox.xMin,actualC.x-roofBox.xMin);Cut(actualA.x-roofBox.xMax,actualC.x-roofBox.xMax);
                            Cut(actualA.y-roofBox.yMin,actualC.y-roofBox.yMin);Cut(actualA.y-roofBox.yMax,actualC.y-roofBox.yMax);
                            for(int i=0;i<planes.Length;i++){
                                for(int j=i+1;j<planes.Length;j++)Cut(planes[i].At(a)-planes[j].At(a),planes[i].At(c)-planes[j].At(c));
                                foreach(var other in join.planes){
                                    Cut(planes[i].At(a)*slope-other.At(a)*join.slope,planes[i].At(c)*slope-other.At(c)*join.slope);
                                    Cut(planes[i].At(actualA)*slope-other.At(actualA)*join.slope,planes[i].At(actualC)*slope-other.At(actualC)*join.slope);
                                }
                            }
                            Cut(join.planes[0].At(a)-join.planes[1].At(a),join.planes[0].At(c)-join.planes[1].At(c));
                        }
                        cuts.Sort();
                        for(int k=cuts.Count-1;k>0;k--)if(Mathf.Abs(cuts[k]-cuts[k-1])<.00001f)cuts.RemoveAt(k);
                        float start=-1;
                        for(int j=0;j<cuts.Count-1;j++){
                            if(cuts[j+1]-cuts[j]<.00001f)continue;
                            var p=Vector2.Lerp(a,c,(cuts[j]+cuts[j+1])*.5f);
                            float height=Surface(planes,roofPitch,p);
                            bool hidden=joins.Exists(join=>p.x>=join.wallBounds.xMin-.001f&&p.x<=join.wallBounds.xMax+.001f&&
                                p.y>=join.wallBounds.yMin-.001f&&p.y<=join.wallBounds.yMax+.001f&&
                                d.wallHeight+.025f+Mathf.Min(join.planes[0].At(p),join.planes[1].At(p))*join.slope>height+.0001f);
                            var actual=Vector2.Lerp(actualA,actualC,(cuts[j]+cuts[j+1])*.5f);
                            hidden|=joins.Exists(join=>join.bounds.Contains(actual)&&
                                d.wallHeight+.025f+Mathf.Min(join.planes[0].At(actual),join.planes[1].At(actual))*join.slope>Surface(planes,roofPitch,actual)+.0001f);
                            if(!hidden&&start<0)start=cuts[j];
                            if(start>=0&&(hidden||j==cuts.Count-2)){
                                float end=hidden?cuts[j]:cuts[j+1];
                                if(end-start>.00001f)visible.Add((Vector2.Lerp(run.start,run.end,start),Vector2.Lerp(run.start,run.end,end),run.atStart&&start==0,run.atEnd&&end==1));
                                start=-1;
                            }
                        }
                    }
                    runs[edge]=visible;
                }
                bool TouchStart(int edge)=>runs[edge].Count>0&&runs[edge][0].atStart;
                bool TouchEnd(int edge)=>runs[edge].Count>0&&runs[edge][runs[edge].Count-1].atEnd;
                float Height(Vector2 p)=>Surface(planes,roofPitch,p);
                Vector3 P(Vector2 p)=>new Vector3(p.x,p.y,-Height(p));
                // Split flashing exactly where the active pitch changes, including
                // stacks straddling a ridge. All coordinates are plot metres.
                if(detail.stacks!=null)foreach(var stack in detail.stacks){
                    var centre=stack.center;
                    if(!StackFits(rect,stack))continue;
                    var size=new Vector2(stack.width,stack.depth)*.5f;

                    List<int> Bucket(Material mat){
                        var bucket=new List<int>();cornerBuckets.Add((mat,bucket));return bucket;
                    }
                    var brick=Bucket(stack.brick??d.brick);var lead=Bucket(stack.lead??detail.flashingMaterial??d.cap);
                    var coping=Bucket(stack.cap??d.cap);var pots=Bucket(stack.clay??d.brick);
                    Vector3 At(Vector2 p,float z)=>new Vector3(p.x,p.y,-z);
                    void Quad(Vector3 a,Vector3 c,Vector3 e,Vector3 g,Vector3 normal,List<int> bucket,bool brickFace=false){
                        var u=(c-a).normalized;var v=Vector3.Cross(normal,u).normalized;
                        Vector2 UV(Vector3 p){
                            if(!brickFace)return new Vector2(Vector3.Dot(p,u),Vector3.Dot(p,v));
                            var along=Vector3.Cross(Vector3.forward,normal);
                            return Vector2.Scale(new Vector2(Vector3.Dot(p,along),-p.z/WorkshopDesign.StandardStoreyHeight),
                                stack.brickScale==Vector2.zero?Vector2.one:stack.brickScale)+stack.brickOffset;
                        }
                        Tri(a,c,e,normal,bucket,UV(a),UV(c),UV(e));Tri(a,e,g,normal,bucket,UV(a),UV(e),UV(g));
                    }
                    Vector2 Corner(int k,float margin)=>centre+new Vector2(k%4==0||k%4==3?-size.x-margin:size.x+margin,k%4<2?-size.y-margin:size.y+margin);
                    float peak=Height(centre);
                    var splits=new List<float>[4];
                    for(int side=0;side<4;side++){
                        var stops=splits[side]=new List<float>{0,1};
                        foreach(float margin in new[]{0f,.085f}){
                            var a=Corner(side,margin);var c=Corner(side+1,margin);
                            for(int i=0;i<planes.Length;i++)for(int j=i+1;j<planes.Length;j++){
                                float da=planes[i].At(a)-planes[j].At(a),dc=planes[i].At(c)-planes[j].At(c);
                                if(da*dc<0)stops.Add(da/(da-dc));
                            }
                        }
                        stops.Sort();
                        foreach(float s in stops)peak=Mathf.Max(peak,Height(Vector2.Lerp(Corner(side,0),Corner(side+1,0),s)));
                    }
                    float top=peak+stack.height,capTop=top+stack.coping;
                    for(int side=0;side<4;side++){
                        var a=Corner(side,0);var c=Corner(side+1,0);
                        var normal=new Vector3(c.y-a.y,a.x-c.x,0).normalized;
                        var stops=splits[side];
                        for(int j=1;j<stops.Count;j++){
                            if(stops[j]-stops[j-1]<.00001f)continue;
                            var p=Vector2.Lerp(a,c,stops[j-1]);var q=Vector2.Lerp(a,c,stops[j]);
                            var outerA=Vector2.Lerp(Corner(side,.085f),Corner(side+1,.085f),stops[j-1]);
                            var outerB=Vector2.Lerp(Corner(side,.085f),Corner(side+1,.085f),stops[j]);
                            Quad(At(p,Height(p)-.03f),At(q,Height(q)-.03f),At(q,top),At(p,top),normal,brick,true);
                            Quad(At(outerA,Height(outerA)+.018f),At(outerB,Height(outerB)+.018f),
                                At(q,Height(q)+.14f),At(p,Height(p)+.14f),Vector3.back,lead);
                        }
                        var ca=Corner(side,.04f);var cb=Corner(side+1,.04f);
                        Quad(At(ca,top),At(cb,top),At(cb,capTop),At(ca,capTop),normal,coping);
                        Quad(At(a,top),At(c,top),At(cb,top),At(ca,top),Vector3.forward,coping);
                    }
                    Quad(At(Corner(0,.04f),capTop),At(Corner(1,.04f),capTop),At(Corner(2,.04f),capTop),At(Corner(3,.04f),capTop),Vector3.back,coping);
                    for(int pot=0;pot<stack.pots;pot++){
                        float spacing=stack.width/stack.pots;
                        var axis=centre+Vector2.right*((pot+.5f)*spacing-size.x);
                        float radius=Mathf.Min(.115f,spacing*.42f,size.y*.85f);
                        Vector3 Ring(int j,float scale,float z){
                            float angle=j*Mathf.PI*.2f;
                            return At(axis+new Vector2(Mathf.Cos(angle),Mathf.Sin(angle))*radius*scale,capTop+z);
                        }
                        for(int j=0;j<10;j++){
                            var a=Ring(j,1,0);var c=Ring(j+1,1,0);
                            var normal=((a+c)*.5f-At(axis,capTop)).normalized;
                            var e=Ring(j+1,.92f,.3f);var g=Ring(j,.92f,.3f);
                            var innerA=Ring(j,.68f,.3f);var innerB=Ring(j+1,.68f,.3f);
                            Quad(a,c,e,g,normal,pots);
                            Quad(g,e,innerB,innerA,Vector3.back,pots);
                            Quad(innerA,innerB,Ring(j+1,.68f,0),Ring(j,.68f,0),-normal,pots);
                        }
                    }
                }
                // Mono-pitch roof wall is above the standard shell. Continue the
                // shell's corner wings in this roof mesh so they hide with it.
                var wallDetail=data.wallDetail;
                if(roofType==WorkshopRoofType.MonoPitch&&wallDetail!=null&&(wallDetail.corners||data.cornerOverrides?.Count>0)){
                    var topology=new WorkshopGeometry.ExteriorTopology(d,level);
                    var corners=new[]{new Vector2Int(x,y),new Vector2Int(x+w,y),new Vector2Int(x+w,y+h),new Vector2Int(x,y+h)};
                    float baseHigh=d.wallHeight-(wallDetail.stringCourse&&level+1<d.StoreyCount?Mathf.Clamp(wallDetail.courseHeight,.03f,d.wallHeight*.25f):0);
                    bool Outside(WorkshopWall wall,out Vector3 normal)=>topology.Outside(wall,out normal);
                    float Projection(WorkshopWall wall,Vector3 n,float projection){
                        bool boundary=wall.vertical?(wall.x==0&&n.x<0||wall.x==d.width&&n.x>0):(wall.y==0&&n.y<0||wall.y==d.depth&&n.y>0);
                        return boundary?Mathf.Min(.002f,Mathf.Clamp(projection,.003f,.12f)):Mathf.Clamp(projection,.003f,.12f);
                    }
                    void Wing(Vector2Int corner,WorkshopWall wall,WorkshopWall other,WorkshopCornerDetail settings){
                        if(!Outside(wall,out var n)||!Outside(other,out var on))return;
                        bool start=wall.Start==corner;
                        var mat=settings.material??d.cap??d.brick;var cornerTris=new List<int>();cornerBuckets.Add((mat,cornerTris));
                        float maxHeight=d.wallHeight+.025f+Mathf.Max(R-L,T-B)*slope;
                        foreach(var band in WorkshopGeometry.CornerCourses(settings,wall.vertical,d.wallHeight,maxHeight,d.wallHeight)){
                        float wing=band.width;
                        float length=WorkshopGeometry.CornerWingWidth(d,level,wall,start,wing,wallDetail.PlinthFor(wall).Top,baseHigh);
                        float otherLength=WorkshopGeometry.CornerWingWidth(d,level,other,other.Start==corner,wing,wallDetail.PlinthFor(other).Top,baseHigh);
                        if(length<.005f||otherLength<.005f)continue;
                        float a=start?0:1-length,c=start?length:1;
                        float half=d.Thickness(wall,level)*.5f+(wall.partyWall?0:Mathf.Clamp(data.wallDetail?.outwardProjection??0,0,.3f)),depth=Projection(wall,n,band.depth);
                        float ext=d.Thickness(other,level)*.5f+Mathf.Clamp(data.wallDetail?.outwardProjection??0,0,.3f),outer=ext+Projection(other,on,band.depth);
                        float ai=a-(start?ext:0),ci=c+(start?0:ext);a-=start?outer:0;c+=start?0:outer;
                        var origin=new Vector3(wall.x,wall.y,0);var dir=WorkshopGeometry.Direction(wall);
                        Vector3 At(float along,float side,bool top){
                            var p=fit.Map(origin+dir*along+n*side);
                            float limit=Mathf.Max(d.wallHeight,Height(new Vector2(Mathf.Clamp(p.x,L,R),Mathf.Clamp(p.y,B,T)))-.002f);float height=Mathf.Min(top?band.hi:band.lo,limit);
                            return new Vector3(p.x,p.y,-height);
                        }
                        Vector2 UV(float along,Vector3 p){
                            float u=Mathf.Abs(along-(start?a:c))*(wall.vertical?1:-1);
                            return new Vector2(u,-p.z/WorkshopDesign.StandardStoreyHeight);
                        }
                        void Face(Vector3 p0,Vector3 p1,Vector3 p2,Vector3 p3,Vector3 normal,float u0,float u1){
                            Tri(p0,p1,p2,normal,cornerTris,UV(u0,p0),UV(u1,p1),UV(u1,p2));
                            Tri(p0,p2,p3,normal,cornerTris,UV(u0,p0),UV(u1,p2),UV(u0,p3));
                        }
                        var da=band.bevel&&!start?depth*.4f:depth;var dc=band.bevel&&start?depth*.4f:depth;var a0=At(a,half+da,false);var a1=At(a,half+da,true);
                        var c0=At(c,half+dc,false);var c1=At(c,half+dc,true);
                        var ia0=At(ai,half,false);var ia1=At(ai,half,true);
                        var ic0=At(ci,half,false);var ic1=At(ci,half,true);
                        Face(a0,c0,c1,a1,n,a,c);
                        if(start)Face(c0,ic0,ic1,c1,dir,c,ci);else Face(ia0,a0,a1,ia1,-dir,ai,a);
                        // Horizontal footprint UVs for the sloping top.
                        Vector2 TopUV(Vector3 p)=>new Vector2(p.x,p.y);
                        Tri(ia1,a1,c1,Vector3.back,cornerTris,TopUV(ia1),TopUV(a1),TopUV(c1));
                        Tri(ia1,c1,ic1,Vector3.back,cornerTris,TopUV(ia1),TopUV(c1),TopUV(ic1));
                    }
                    }
                    foreach(var p in corners){
                        if(!topology.Corner(p,out var hw,out var vw))continue;
                        var settings=d.CornerSettings(level,p);if(!settings.enabled)continue;
                        Wing(p,hw,vw,settings);Wing(p,vw,hw,settings);
                    }
                }
                // Profile vertices conform to the actual roof height field. Clamp
                // across the ends at hips/plot boundaries rather than overshooting.
                Vector3[] Section(Vector2 p,Vector2 across,Vector2[] profile,bool followRoof){
                    var result=new Vector3[profile.Length];
                    for(int k=0;k<profile.Length;k++){
                        var q=p+across*profile[k].x;q=new Vector2(Mathf.Clamp(q.x,L,R),Mathf.Clamp(q.y,B,T));
                        result[k]=new Vector3(q.x,q.y,-(followRoof?Height(q):Height(p))-profile[k].y);
                    }return result;
                }
                void Ridge(Vector2 a,Vector2 c){
                    if(!detail.ridge||Vector2.Distance(a,c)<.005f)return;
                    var dir=(c-a).normalized;var across=new Vector2(-dir.y,dir.x);
                    var profile=RidgeProfile(detail);
                    bool Party(Vector2 p)=>partyEnd==0&&Mathf.Abs(p.y-B)<.0005f||partyEnd==1&&Mathf.Abs(p.x-R)<.0005f||
                        partyEnd==2&&Mathf.Abs(p.y-T)<.0005f||partyEnd==3&&Mathf.Abs(p.x-L)<.0005f;
                    float length=Vector3.Distance(P(a),P(c));
                    Vector3[] At(float t,float lift){
                        var ring=Section(Vector2.Lerp(a,c,t),across,profile,true);
                        // lift only the exposed tile profile; underside stays
                        // attached to roof independent of lap height.
                        for(int j=0;j<ring.Length/2;j++)ring[j]+=Vector3.back*lift;
                        return ring;
                    }
                    foreach(var band in RidgeBands(length,detail))
                        Sweep(At(band.start,band.low),At(band.end,band.high),ridgeTris,true,
                            band.start==0&&!Party(a),band.end==1&&!Party(c),length*band.start);
                }
                for(int i=0;i<planes.Length;i++){
                    var poly=new List<Vector2>(polygon);
                    for(int j=0;j<planes.Length&&poly.Count>0;j++)if(i!=j)poly=Clip(poly,planes[i],planes[j]);
                    tilePlane=planes[i];
                    // The valley is the zero contour of the height difference.
                    // Each section supplies its own half, clipped to both ridges.
                    if(section!=null&&section.valleyFlashing)foreach(var join in joins){
                        var box=join.bounds;
                        var zero=new Plane2(0,0,0);
                        var area=Clip(Clip(Clip(Clip(poly,new Plane2(-1,0,box.xMin),zero),
                            new Plane2(1,0,-box.xMax),zero),new Plane2(0,-1,box.yMin),zero),new Plane2(0,1,-box.yMax),zero);
                        for(int side=0;side<2;side++){
                            var facing=join.planes[side];
                            var region=Clip(area,facing,join.planes[1-side]);
                            var gradient=tilePlane.n*slope-facing.n*join.slope;
                            var delta=new Plane2(gradient.x,gradient.y,tilePlane.c*slope-facing.c*join.slope);
                            if(!region.Exists(pt=>delta.At(pt)<=.00001f)||!region.Exists(pt=>delta.At(pt)>.00001f))continue;
                            float width=Mathf.Clamp(section.valleyWidth,.03f,.5f);
                            // Extend the overlap only across the strip, then let the
                            // receiving roof plane/eave trim the end instead of the
                            // neighbouring roof's rectangular footprint.
                            var extended=Clip(Clip(Clip(Clip(poly,new Plane2(-1,0,box.xMin-width),zero),
                                new Plane2(1,0,-box.xMax-width),zero),new Plane2(0,-1,box.yMin-width),zero),new Plane2(0,1,-box.yMax-width),zero);
                            extended=Clip(extended,facing,join.planes[1-side]);
                            var strip=Clip(Clip(extended,zero,delta),delta,new Plane2(0,0,gradient.magnitude*width));
                            float lift=Mathf.Max(Lip(detail),join.lip)+.003f;
                            Vector3 Metal(Vector2 pt)=>P(pt)+Vector3.back*lift;
                            for(int j=2;j<strip.Count;j++)Emit(Metal(strip[0]),Metal(strip[j-1]),Metal(strip[j]),Vector3.back,valleys,strip[0],strip[j-1],strip[j]);
                        }
                    }
                    Vector2 RoofUV(Vector2 p){
                        var n=planes[i].n;
                        Vector2 raw=n.sqrMagnitude<.5f?p:new Vector2(n.y!=0?p.x:p.y,planes[i].At(p)*Mathf.Sqrt(1+slope*slope));
                        return Vector2.Scale(raw,roofUVScale)+roofUVOffset;
                    }
                    // Shared edges of clipped planes are the exact ridge/hip lines.
                    // Emit once per pair, excluding duplicate zero-length edges.
                    if(detail.ridge)for(int j=0;j<poly.Count;j++){
                        var a=poly[j];var c=poly[(j+1)%poly.Count];
                        for(int k=i+1;k<planes.Length;k++)if(Mathf.Abs(planes[i].At(a)-planes[k].At(a))<.0005f&&Mathf.Abs(planes[i].At(c)-planes[k].At(c))<.0005f){Ridge(a,c);break;}
                    }
                    if(poly.Count<3)continue;
                    // Close the bed beneath courses where two different lip
                    // heights meet, even if both flashing strips are disabled.
                    if(detail.tileCourses&&(joins.Count>0||roofType==WorkshopRoofType.SingleHip)){
                        Vector3 Bed(Vector2 pt)=>P(pt)+Vector3.forward*.002f;
                        for(int j=2;j<poly.Count;j++)Tri(Bed(poly[0]),Bed(poly[j-1]),Bed(poly[j]),Vector3.back,roof,
                            RoofUV(poly[0]),RoofUV(poly[j-1]),RoofUV(poly[j]));
                    }
                    if(detail.tileCourses&&(roofType==WorkshopRoofType.GabledTerrace||roofType==WorkshopRoofType.MonoPitch||roofType==WorkshopRoofType.SingleHip)){
                        // Split along the pitch. A short steep return creates a hard lower tile edge.
                        var plane=planes[i];
                        float spacing=Mathf.Clamp(detail.courseSpacing,.15f,.6f)/Mathf.Sqrt(1+slope*slope);
                        float lip=Mathf.Clamp(detail.courseLip,0,.06f);
                        float min=float.PositiveInfinity,max=float.NegativeInfinity;
                        foreach(var pt in poly){min=Mathf.Min(min,plane.At(pt));max=Mathf.Max(max,plane.At(pt));}
                        void Strip(float start,float finish,float low,float high,int rowIndex){
                            var band=Clip(Clip(poly,new Plane2(0,0,start),plane),plane,new Plane2(0,0,finish));
                            Vector3 Tile(Vector2 pt)=>P(pt)+Vector3.back*Mathf.Lerp(low,high,Mathf.InverseLerp(start,finish,plane.At(pt)));
                            if(band.Count<3)return;
                            for(int edgeIndex=0;edgeIndex<band.Count;edgeIndex++){
                                var p0=band[edgeIndex];var p1=band[(edgeIndex+1)%band.Count];
                                if(Mathf.Abs(plane.At(p0)-plane.At(p1))<.00001f)continue;
                                if(roofType==WorkshopRoofType.SingleHip){
                                    bool shared=false;
                                    for(int k=0;k<planes.Length;k++)if(k!=i&&Mathf.Abs(plane.At(p0)-planes[k].At(p0))<.0005f&&Mathf.Abs(plane.At(p1)-planes[k].At(p1))<.0005f){shared=true;break;}
                                    if(shared)continue;
                                    if(partyEnd==0&&Mathf.Abs(p0.y-bounds.yMin)<.0005f&&Mathf.Abs(p1.y-bounds.yMin)<.0005f||
                                       partyEnd==1&&Mathf.Abs(p0.x-bounds.xMax)<.0005f&&Mathf.Abs(p1.x-bounds.xMax)<.0005f||
                                       partyEnd==2&&Mathf.Abs(p0.y-bounds.yMax)<.0005f&&Mathf.Abs(p1.y-bounds.yMax)<.0005f||
                                       partyEnd==3&&Mathf.Abs(p0.x-bounds.xMin)<.0005f&&Mathf.Abs(p1.x-bounds.xMin)<.0005f)continue;
                                }
                                var outward=new Vector3(p1.y-p0.y,p0.x-p1.x,0);
                                Vector2 SideUV(Vector3 point)=>new Vector2(Vector2.Dot(new Vector2(point.x,point.y),plane.n),-point.z);
                                Tri(P(p0),P(p1),Tile(p1),outward,roof,SideUV(P(p0)),SideUV(P(p1)),SideUV(Tile(p1)));
                                Tri(P(p0),Tile(p1),Tile(p0),outward,roof,SideUV(P(p0)),SideUV(Tile(p1)),SideUV(Tile(p0)));
                            }
                            // The short exposed lip is continuous. Split only the sloping face.
                            void Face(List<Vector2> points,System.Func<Vector3,Color32> shade){
                                for(int v=1;v+1<points.Count;v++)
                                    Tri(Tile(points[0]),Tile(points[v]),Tile(points[v+1]),Vector3.back,roof,
                                        RoofUV(points[0]),RoofUV(points[v]),RoofUV(points[v+1]),shade);
                            }
                            if(low<high){Face(band,null);return;}
                            TileFace(band,plane.n.y!=0?Vector2.right:Vector2.up,plane,start,finish,rowIndex,detail.tiles,Face);
                        }
                        // Anchor rows to the supporting roof plane so changing
                        // overhang only exposes more tiles; existing lips stay put.
                        float wallMin=float.PositiveInfinity,wallMax=float.NegativeInfinity;
                        var wallFace=new List<Vector2>(wallPolygon);
                        for(int j=0;j<planes.Length&&wallFace.Count>0;j++)if(i!=j)wallFace=Clip(wallFace,plane,planes[j]);
                        foreach(var pt in wallFace){wallMin=Mathf.Min(wallMin,plane.At(pt));wallMax=Mathf.Max(wallMax,plane.At(pt));}
                        if(wallFace.Count==0){wallMin=min;wallMax=max;}
                        int count=Mathf.Max(1,Mathf.RoundToInt((wallMax-wallMin)/spacing));
                        float rowSize=Mathf.Max(.001f,(wallMax-wallMin)/count);
                        if(roofType==WorkshopRoofType.SingleHip){
                            // Same height station on every clipped plane so laps
                            // join the hip instead of climbing at different rates.
                            wallMin=0;rowSize=spacing;
                        }
                        int first=Mathf.FloorToInt((min-wallMin)/rowSize),last=Mathf.CeilToInt((max-wallMin)/rowSize);
                        for(int courseIndex=first;courseIndex<last;courseIndex++){
                            float start=wallMin+courseIndex*rowSize,end=start+rowSize;
                            foreach(var band in CourseBands(start,end,lip))Strip(band.start,band.end,band.low,band.high,courseIndex);
                        }
                    }else for(int j=1;j+1<poly.Count;j++)Tri(P(poly[0]),P(poly[j]),P(poly[j+1]),Vector3.back,roof,RoofUV(poly[0]),RoofUV(poly[j]),RoofUV(poly[j+1]));
                }
                // Emit a triangle of a roof-relative profile, split on the
                // same height-field planes as the roof. Linear interpolation
                // across a hip must not put flashing below the roof surface.
                void ProfileTriangle(ProfileVertex a,ProfileVertex c,ProfileVertex e,List<int> bucket){
                    for(int i=0;i<planes.Length;i++){
                        var poly=new List<ProfileVertex>{a,c,e};
                        for(int j=0;j<planes.Length&&poly.Count>0;j++){
                            if(i==j)continue;
                            var clipped=new List<ProfileVertex>();
                            bool coincident=j<i;
                            for(int k=0;k<poly.Count;k++){
                                var p=poly[k];var q=poly[(k+1)%poly.Count];
                                float f=planes[i].At(p.p)-planes[j].At(p.p),g=planes[i].At(q.p)-planes[j].At(q.p);
                                if(Mathf.Abs(f)<1e-6f)f=0;if(Mathf.Abs(g)<1e-6f)g=0;
                                if(f!=0)coincident=false;
                                if(f<=0)clipped.Add(p);
                                if(f*g<0)clipped.Add(ProfileVertex.Lerp(p,q,f/(f-g)));
                            }
                            // Vertical faces on the exact ridge/hip belong to
                            // just one plane; don't emit coincident triangles.
                            if(coincident){poly.Clear();break;}
                            poly=clipped;
                        }
                        Vector3 Point(ProfileVertex v)=>new Vector3(v.p.x,v.p.y,-Height(v.p)-v.offset);
                        for(int j=1;j+1<poly.Count;j++){
                            var p=Point(poly[0]);var q=Point(poly[j]);var r0=Point(poly[j+1]);
                            Tri(p,q,r0,Vector3.Cross(q-p,r0-p),bucket,poly[0].uv,poly[j].uv,poly[j+1].uv);
                        }
                    }
                }
                float maxWidth=.45f*Mathf.Min(R-L,T-B);
                float ew=Mathf.Min(maxWidth,Mathf.Clamp(detail.edgeWidth,.02f,.5f));
                float eh=Mathf.Clamp(detail.edgeHeight,.02f,.8f);
                float drop=detail.edgeStyle==WorkshopRoofEdgeStyle.Flashing||detail.edgeStyle==WorkshopRoofEdgeStyle.Parapet?0:Mathf.Clamp(detail.edgeDrop,0,.3f);
                // Miter the ends of each section into the neighbouring exposed
                // run. One continuous ring at convex corners, no overlapping end caps.
                void SweepEdge(Vector2 a,Vector2 c,Vector2[] profile,List<int> bucket,bool joinStart,bool joinEnd,bool capStart,bool capEnd,float projection=0,float startProjection=0,float endProjection=0){
                    if(profile.Length<3||Vector2.Distance(a,c)<.001f)return;
                    var dir=(c-a).normalized;var inward=new Vector2(-dir.y,dir.x);
                    float length=Vector2.Distance(a,c),v=0;
                    ProfileVertex At(Vector2 vtx,bool end,Vector2 uv0){
                        // Stretch the cross section outward while retaining its
                        // inner edge. At a miter, use the adjoining edge's
                        // actual clearance rather than assuming equal offsets.
                        float weight=1-Mathf.Clamp01(vtx.x/Mathf.Max(.001f,ew));
                        float depth=vtx.x-projection*weight;
                        float adjacent=vtx.x-(end?endProjection:startProjection)*weight;
                        var p=end?c+inward*depth-dir*(joinEnd?adjacent:0):a+inward*depth+dir*(joinStart?adjacent:0);
                        return new ProfileVertex(p,vtx.y,uv0);
                    }
                    for(int k=0;k<profile.Length;k++){
                        int j=(k+1)%profile.Length;
                        Vector2 Expanded(Vector2 point)=>new Vector2(point.x-projection*(1-Mathf.Clamp01(point.x/Mathf.Max(.001f,ew))),point.y);
                        float next=v+Vector2.Distance(Expanded(profile[k]),Expanded(profile[j]));
                        var p=At(profile[k],false,new Vector2(0,v));var q=At(profile[j],false,new Vector2(0,next));
                        var m=At(profile[j],true,new Vector2(length,next));var n=At(profile[k],true,new Vector2(length,v));
                        ProfileTriangle(p,q,m,bucket);ProfileTriangle(p,m,n,bucket);
                        v=next;
                    }
                    if(!capStart&&!capEnd)return;
                    var caps=CapTriangles(profile);
                    for(int i=0;i<caps.Count;i+=3){
                        var p=profile[caps[i]];var q=profile[caps[i+1]];var m=profile[caps[i+2]];
                        if(capStart)ProfileTriangle(At(p,false,p),At(m,false,m),At(q,false,q),bucket);
                        if(capEnd)ProfileTriangle(At(p,true,p),At(q,true,q),At(m,true,m),bucket);
                    }
                }
                int highEdge=-1;
                if(roofType==WorkshopRoofType.MonoPitch){
                    var rise=ResolveDirection(orientation,d.roadFrontage);
                    highEdge=rise==WorkshopRoofDirection.North?2:rise==WorkshopRoofDirection.East?1:rise==WorkshopRoofDirection.South?0:3;
                }
                if(detail.ridge&&highEdge>=0&&section!=null){
                    var a=wallPolygon[highEdge];var c=wallPolygon[(highEdge+1)%4];var dir=(c-a).normalized;var across=new Vector2(dir.y,-dir.x);
                    var mid=(a+c)*.5f;var cell=new Vector2Int(Mathf.FloorToInt(mid.x+across.x*.06f),Mathf.FloorToInt(mid.y+across.y*.06f));
                    var other=data.roofSections.Find(q=>q!=null&&q!=section&&q.type==WorkshopRoofType.MonoPitch&&q.rect.Contains(cell));
                    if(other!=null){
                        var otherPlanes=SectionPlanes(other);
                        bool same=Mathf.Abs(Height(a)-Surface(otherPlanes,other.pitch,a))<.005f&&Mathf.Abs(Height(c)-Surface(otherPlanes,other.pitch,c))<.005f;
                        bool opposing=Vector2.Dot(planes[0].n,otherPlanes[0].n)<-.99f;
                        if(same&&opposing&&(!(other.detail?.ridge??false)||highEdge==1||highEdge==2)){
                            var profile=RidgeProfile(detail);
                            Vector3[] JoinSection(Vector2 at){
                                var result=new Vector3[profile.Length];
                                for(int i=0;i<profile.Length;i++){var q=at+across*profile[i].x;result[i]=new Vector3(q.x,q.y,-(profile[i].x<=0?Height(q):Surface(otherPlanes,other.pitch,q))-profile[i].y);}
                                return result;
                            }
                            float length=Vector3.Distance(P(a),P(c));
                            Vector3[] At(float t,float lift){
                                var ring=JoinSection(Vector2.Lerp(a,c,t));
                                for(int j=0;j<ring.Length/2;j++)ring[j]+=Vector3.back*lift;
                                return ring;
                            }
                            foreach(var band in RidgeBands(length,detail))Sweep(At(band.start,band.low),At(band.end,band.high),ridgeTris,true,
                                band.start==0,band.end==1,length*band.start);
                        }
                    }
                }
                if((detail.topFlashing||detail.edgeStyle==WorkshopRoofEdgeStyle.Flashing)&&level+1<d.StoreyCount){
                    var above=d.Snapshot(level+1);
                    var upperFit=new WorkshopGeometry.BoundaryFit(d,above.walls,level+1);
                    for(int edge=0;edge<4;edge++){
                        bool vertical=edge==1||edge==3;int count=vertical?h:w;
                        int ex=edge==1?x+w:x,ey=edge==2?y+h:y;
                        var dir=(wallPolygon[(edge+1)%4]-wallPolygon[edge]).normalized;
                        var inward=new Vector2(-dir.y,dir.x);
                        // Each adjoining wall segment, including sloping verges and partial runs.
                        for(int i=0;i<count;i++){
                            int wx=ex+(vertical?0:i),wy=ey+(vertical?i:0);
                            var wall=above.walls.Find(q=>q!=null&&q.exterior&&q.x==wx&&q.y==wy&&q.vertical==vertical);
                            if(wall==null)continue;
                            float half=d.Thickness(wall,level+1)*.5f+(wall.partyWall?0:Mathf.Clamp(above.wallDetail?.outwardProjection??0,0,.3f));
                            // Stay outside even where the panel is recessed (brick borders may remain).
                            float offset=half+.004f;
                            var aa=new Vector2(wx,wy)+inward*offset;
                            var bb=aa+(vertical?Vector2.up:Vector2.right);
                            Vector2 Fit(Vector2 q){var p=upperFit.Map(new Vector3(q.x,q.y,0));return new Vector2(p.x,p.y);}
                            aa=Fit(aa);bb=Fit(bb);bool reversed=Vector2.Dot(bb-aa,dir)<0;if(reversed){var swap=aa;aa=bb;bb=swap;}
                            bool HasWall(int j)=>j>=0&&j<count&&above.walls.Exists(q=>q!=null&&q.exterior&&q.x==ex+(vertical?0:j)&&q.y==ey+(vertical?j:0)&&q.vertical==vertical);
                            // Extend only at the two ends of the uninterrupted run. ProfileTriangle clips to roof planes.
                            if(!HasWall(i+(reversed?1:-1)))aa-=dir*Mathf.Clamp(detail.flashingStartExtension,0,.5f);
                            if(!HasWall(i+(reversed?-1:1)))bb+=dir*Mathf.Clamp(detail.flashingEndExtension,0,.5f);
                            float fw=Mathf.Clamp(detail.flashingWidth,.04f,.5f),fh=Mathf.Clamp(detail.flashingHeight,.03f,.4f);
                            // A sloped run is clipped at roof plane intersections by ProfileTriangle.
                            float thickness=Mathf.Clamp(detail.flashingThickness<=0?.012f:detail.flashingThickness,.002f,.08f);
                            float baseHeight=.003f,top=baseHeight+Lip(detail)+thickness;
                            float upstand=Mathf.Max(baseHeight+fh,top+.005f);
                            float fold=Mathf.Min(thickness,fw*.45f);
                            var profile=new[]{new Vector2(0,upstand),new Vector2(fold,upstand),new Vector2(fold,top),new Vector2(fw,top),new Vector2(fw,baseHeight),new Vector2(0,baseHeight)};
                            for(int n=0;n<profile.Length;n++){
                                int m=(n+1)%profile.Length;
                                ProfileVertex At(Vector2 p,int k,float u)=>new ProfileVertex(p+inward*profile[k].x,profile[k].y,new Vector2(u,k));
                                ProfileTriangle(At(aa,n,0),At(aa,m,0),At(bb,m,1),flashingTris);
                                ProfileTriangle(At(aa,n,0),At(bb,m,1),At(bb,n,1),flashingTris);
                            }
                        }
                    }
                }
                // Parapets follow the full mono roof perimeter, including the high edge.
                // Keep gutter and fascia eligibility independent of these runs.
                bool wrapParapet=roofType==WorkshopRoofType.MonoPitch&&detail.edgeStyle==WorkshopRoofEdgeStyle.Parapet;
                if(wrapParapet){
                    var rim=new[]{Runs(0,true),Runs(1,true),Runs(2,true),Runs(3,true)};
                    var profile=EdgeProfile(detail.edgeStyle,ew,eh,drop);
                    for(int side=0;side<4;side++){
                        var before=rim[(side+3)%4];var after=rim[(side+1)%4];
                        foreach(var segment in rim[side]){
                            bool startJoin=segment.atStart&&before.Count>0&&before[before.Count-1].atEnd;
                            bool endJoin=segment.atEnd&&after.Count>0&&after[0].atStart;
                            SweepEdge(segment.start,segment.end,profile,edgeTris,startJoin,endJoin,!startJoin,!endJoin);
                        }
                    }
                }
                float[] soffitWidth={b-B,R-r,T-t,l-L};
                float ProjectionFor(int edge)=>IsFascia(detail.edgeStyle)&&edge!=highEdge&&exposed[edge]&&runs[edge].Count>0?
                    Mathf.Clamp(detail.fasciaProjection,0,.25f):0;
                bool HasSoffit(int edge)=>exposed[edge]&&detail.edgeStyle==WorkshopRoofEdgeStyle.FasciaAndSoffit&&Mathf.Min(maxWidth,soffitWidth[edge])>ew+.002f;
                // Collect only exposed eaves. Splice the bay contour before sweeping
                // so all eight vertices, including the inside lip, share each mitre.
                var gutters=new List<(Vector2 a,Vector2 c,Vector2 normal,float projection,float height)>();
                var spliced=new HashSet<BayRoofJoin>();
                for(int edge=0;edge<4;edge++){
                    if(!exposed[edge])continue;
                    int previous=(edge+3)%4,next=(edge+1)%4;
                    foreach(var run in runs[edge]){
                        bool joinStart=run.atStart&&TouchEnd(previous),joinEnd=run.atEnd&&TouchStart(next);
                        float projection=ProjectionFor(edge);
                        if(!wrapParapet&&detail.edgeStyle!=WorkshopRoofEdgeStyle.None&&edge!=highEdge){
                            bool fasciaStart=joinStart&&previous!=highEdge,fasciaEnd=joinEnd&&next!=highEdge;
                            SweepEdge(run.start,run.end,EdgeProfile(detail.edgeStyle,ew,eh,drop),edgeTris,fasciaStart,fasciaEnd,!fasciaStart,!fasciaEnd,
                                projection,ProjectionFor(previous),ProjectionFor(next));
                        }
                        if(HasSoffit(edge)){
                            float width=Mathf.Min(maxWidth,soffitWidth[edge]),bottom=-.002f-drop-eh;
                            var soffit=new[]{new Vector2(ew,bottom+.012f),new Vector2(width,bottom+.012f),new Vector2(width,bottom),new Vector2(ew,bottom)};
                            bool JoinSoffit(int neighbour)=>HasSoffit(neighbour)&&Mathf.Abs(soffitWidth[edge]-soffitWidth[neighbour])<.001f;
                            SweepEdge(run.start,run.end,soffit,soffitTris,joinStart,joinEnd,!joinStart||!JoinSoffit(previous),!joinEnd||!JoinSoffit(next));
                        }
                        // Drain only on exposed horizontal eave runs.
                        var a=run.start;var c=run.end;var dir=(c-a).normalized;var inward=new Vector2(-dir.y,dir.x);
                        var cuts=new List<float>{0,1};
                        for(int i=0;i<planes.Length;i++)for(int j=i+1;j<planes.Length;j++){
                            float f=planes[i].At(a)-planes[j].At(a),g=planes[i].At(c)-planes[j].At(c);
                            if(f*g<0)cuts.Add(f/(f-g));
                        }
                        cuts.Sort();
                        float gw=Mathf.Clamp(detail.gutterWidth,.04f,.4f),gh=Mathf.Clamp(detail.gutterDepth,.03f,.3f);
                        for(int k=0;k+1<cuts.Count;k++){
                            var p=Vector2.Lerp(a,c,cuts[k]);var q=Vector2.Lerp(a,c,cuts[k+1]);
                            if(Vector2.Distance(p,q)<.001f)continue;
                            var mid=(p+q)*.5f;
                            if(detail.gutter&&Mathf.Abs(Height(p)-Height(q))<.001f&&Height(mid+inward*.02f)>Height(mid)+.0001f){
                                // Fascia profiles extend INWARD from the roof perimeter.
                                // Gutters belong on its outside, underneath the drip edge.
                                // Do not use Section(), which clips everything to the roof.
                                var outward=-inward;
                                float width=gw; // Exposed edges can project beyond plot lines.
                                float upper=-Mathf.Max(.025f,drop+.012f),lower=upper-gh;
                                var intervals=new List<(float lo,float hi)>();
                                float distance=Vector2.Distance(p,q);
                                float elevation=Height(mid+outward*projection);
                                foreach(var join in bayJoins){
                                    if(join.rect!=rect||Vector2.Dot(outward,join.bay.normal)<.999f)continue;
                                    var path=(Vector2[])join.contour.Clone();
                                    // Intersect side eaves with the overhung perimeter, not the wall datum.
                                    float setback=Vector2.Dot(p-path[0],outward);
                                    float reach=Vector2.Dot(path[1]-path[0],outward);
                                    if(setback<-.005f||reach<=setback+.0001f)continue;
                                    path[0]=Vector2.Lerp(path[0],path[1],setback/reach);
                                    path[3]=Vector2.Lerp(path[3],path[2],setback/reach);
                                    float left=Vector2.Dot(path[0]-p,dir),right=Vector2.Dot(path[3]-p,dir);
                                    if(Mathf.Min(left,right)>=distance||Mathf.Max(left,right)<=0)continue;
                                    intervals.Add((Mathf.Max(0,Mathf.Min(left,right)),Mathf.Min(distance,Mathf.Max(left,right))));
                                    if(spliced.Add(join))for(int j=0;j<3;j++){
                                        if(join.front.HasValue&&j==1)continue;
                                        var v=path[left<right?j:3-j];var u=path[left<right?j+1:2-j];
                                        var along=(u-v).normalized;
                                        gutters.Add((v,u,new Vector2(along.y,-along.x),0,elevation));
                                    }
                                }
                                intervals.Sort((u,v)=>u.lo.CompareTo(v.lo));
                                float cursor=0;
                                foreach(var cut in intervals){
                                    if(cut.lo-cursor>.0001f)gutters.Add((p+dir*cursor,p+dir*cut.lo,outward,projection,elevation));
                                    cursor=Mathf.Max(cursor,cut.hi);
                                }
                                if(distance-cursor>.0001f)gutters.Add((p+dir*cursor,q,outward,projection,elevation));
                                if(detail.downpipes&&Vector2.Distance(p,q)>.25f){
                                    float radius=Mathf.Clamp(detail.downpipeDiameter,.04f,.12f)*.5f;
                                    float length=Vector2.Distance(p,q);
                                    float offset=detail.pipeOffsets!=null&&pipeIndex<detail.pipeOffsets.Count?detail.pipeOffsets[pipeIndex]:0;
                                    pipeIndex++;
                                    var end=Vector2.Lerp(p,q,Mathf.Clamp(Mathf.Min(length*.5f,.16f)+offset,radius,length-radius)/length);
                                // Keep the authored station unless it falls in the removed eave.
                                    if(intervals.Count>0){
                                        float wanted=Vector2.Dot(end-p,dir),closest=float.PositiveInfinity,station=0;
                                        void Consider(float left,float right){
                                            if(right-left<radius*2)return;
                                            float candidate=Mathf.Clamp(wanted,left+radius,right-radius);
                                            float delta=Mathf.Abs(candidate-wanted);
                                            if(delta<closest){closest=delta;station=candidate;}
                                        }
                                        float from=0;
                                        foreach(var cut in intervals){
                                            Consider(from,cut.lo);
                                            from=Mathf.Max(from,cut.hi);
                                        }
                                        Consider(from,length);
                                        if(float.IsInfinity(closest))continue;
                                        end=p+dir*station;
                                    }
                                    var start=end+outward*(projection+width*.5f);
                                    var against=end+inward*(soffitWidth[edge]-radius-.015f);
                                    var v0=new Vector3(start.x,start.y,-Height(end+outward*projection)-lower);
                                    var v1=v0+Vector3.forward*.10f;
                                    var v2=new Vector3(against.x,against.y,v1.z+Vector2.Distance(start,against));
                                    int descent=detail.downpipeStoreys==0?level+1:Mathf.Clamp(detail.downpipeStoreys,1,level+1);
                                    var v3=new Vector3(against.x,against.y,(descent-1)*d.wallHeight-.06f);
                                    var points=new List<Vector3>{v0,v1,v2,v3};
                                    for(int n=points.Count-1;n>0;n--)if((points[n]-points[n-1]).sqrMagnitude<.000001f)points.RemoveAt(n);
                                    // Miter cross-sections are shared at bends; a fixed sideways
                                    // axis avoids twisting the octagonal pipe between segments.
                                    var sideways=new Vector3(dir.x,dir.y,0);
                                    var rings=new List<Vector3[]>();
                                    for(int n=0;n<points.Count;n++){
                                        var before=(points[n]-points[Mathf.Max(0,n-1)]).normalized;
                                        var after=(points[Mathf.Min(points.Count-1,n+1)]-points[n]).normalized;
                                        if(n==0)before=after;if(n==points.Count-1)after=before;
                                        var axis=(before+after).normalized;
                                        if(axis.sqrMagnitude<.01f)axis=before;
                                        var across=Vector3.Cross(axis,sideways).normalized;
                                        float miter=1/Mathf.Max(.4f,Vector3.Dot(axis,before));
                                        var ring=new Vector3[8];
                                        for(int j=0;j<8;j++){
                                            float angle=j*Mathf.PI*.25f;
                                            ring[j]=points[n]+radius*(sideways*Mathf.Cos(angle)+across*Mathf.Sin(angle)*miter);
                                        }
                                        rings.Add(ring);
                                    }
                                    for(int n=0;n+1<rings.Count;n++)Sweep(rings[n],rings[n+1],gutterTris,false);

                                }
                            }
                        }
                    }
                }
                if(gutters.Count>0){
                    float width=Mathf.Clamp(detail.gutterWidth,.04f,.4f),gh=Mathf.Clamp(detail.gutterDepth,.03f,.3f);
                    float upper=-Mathf.Max(.025f,drop+.012f),lower=upper-gh;
                    float thick=Mathf.Min(.012f,Mathf.Min(gh*.25f,width*.25f));
                    var profile=new[]{new Vector2(0,upper),new Vector2(thick,upper),new Vector2(thick,lower+thick),new Vector2(width-thick,lower+thick),new Vector2(width-thick,upper),new Vector2(width,upper),new Vector2(width,lower),new Vector2(0,lower)};
                    System.Array.Reverse(profile);
                    var endsByPoint=new Dictionary<Vector2Int,Vector3[]>();
                    Vector2Int Key(Vector2 pt)=>Vector2Int.RoundToInt(pt*10000);
                    Vector3[] Ring(int index,bool start){
                        var run=gutters[index];var at=start?run.a:run.c;
                        if(endsByPoint.TryGetValue(Key(at),out var shared))return shared;
                        var ring=new Vector3[profile.Length];endsByPoint[Key(at)]=ring;
                        var adjacent=gutters.Find(other=>Key(start?other.c:other.a)==Key(at));
                        var n=run.normal;var m=adjacent.normal;
                        for(int k=0;k<ring.Length;k++){
                            float offset=profile[k].x;
                            var v=GutterOffset(n,m,run.projection+offset,adjacent.projection+offset);
                            ring[k]=new Vector3(at.x+v.x,at.y+v.y,-run.height-profile[k].y);
                        }
                        return ring;
                    }
                    joinedGutter=true;
                    for(int j=0;j<gutters.Count;j++)Sweep(Ring(j,true),Ring(j,false),gutterTris,false);
                    joinedGutter=false;
                }
                // Close the exposed portion of each roof wall. On a manual
                // shared edge, only the taller roof emits the exposed difference.
                // Split at tile boundaries, pitch changes and height crossings.
                for(int edge=0;edge<4;edge++){
                    if(edge==partyEnd)continue;
                    var a=wallPolygon[edge];var c=wallPolygon[(edge+1)%4];var tangent=(c-a).normalized;var normal=new Vector3(tangent.y,-tangent.x,0);
                    var outer=new Vector2(tangent.y,-tangent.x);
                    void Close(Vector2 aa,Vector2 bb,float baHeight,float bcHeight){
                        var pa=P(aa);var pb=P(bb);
                        float ha=-pa.z-baHeight,hb=-pb.z-bcHeight;
                        if(ha<=.0001f&&hb<=.0001f)return;
                        if(ha*hb<0){float k=ha/(ha-hb);var cross=Vector2.Lerp(aa,bb,k);float low=Mathf.Lerp(baHeight,bcHeight,k);
                            if(ha<0){aa=cross;baHeight=low;pa=P(aa);}else{bb=cross;bcHeight=low;pb=P(bb);}
                        }
                        var ba=new Vector3(aa.x,aa.y,-baHeight);var bc=new Vector3(bb.x,bb.y,-bcHeight);
                        bool vertical=edge==1||edge==3;
                        Vector2 UV(Vector3 v)=>RoofWallUV(v,vertical);
                        Tri(ba,bc,pb,normal,ends,UV(ba),UV(bc),UV(pb));Tri(ba,pb,pa,normal,ends,UV(ba),UV(pb),UV(pa));
                    }
                    var cuts=new List<float>{0,1,.5f};
                    void Cuts(Plane2[] pp,Vector2 p0,Vector2 p1,List<float> into){
                        for(int i=0;i<pp.Length;i++)for(int j=i+1;j<pp.Length;j++){
                            float f=pp[i].At(p0)-pp[j].At(p0),g=pp[i].At(p1)-pp[j].At(p1);
                            if(f*g<0)into.Add(f/(f-g));
                        }
                    }
                    Cuts(planes,a,c,cuts);
                    if(section!=null){
                        bool horizontal=edge==0||edge==2;
                        float from=horizontal?a.x:a.y,to=horizontal?c.x:c.y;
                        for(int i=Mathf.CeilToInt(Mathf.Min(from,to));i<Mathf.Max(from,to);i++){
                            float k=(i-from)/(to-from);if(k>0&&k<1)cuts.Add(k);
                        }
                    }
                    cuts.Sort();
                    for(int j=0;j+1<cuts.Count;j++){
                        var aa=Vector2.Lerp(a,c,cuts[j]);var bb=Vector2.Lerp(a,c,cuts[j+1]);
                        if(Vector2.Distance(aa,bb)<.0001f)continue;
                        WorkshopRoofSection neighbour=null;
                        if(section!=null&&data.roofSections!=null){
                            var mid=(aa+bb)*.5f;
                            // Query the adjacent logical cell, not the protruding fascia.
                            var cell=new Vector2Int(Mathf.FloorToInt(mid.x+outer.x*.05f),Mathf.FloorToInt(mid.y+outer.y*.05f));
                            neighbour=data.roofSections.Find(q=>q!=null&&q!=section&&q.type!=WorkshopRoofType.None&&Coverage(q).Contains(cell));
                        }
                        if(neighbour==null){Close(aa,bb,d.wallHeight,d.wallHeight);continue;}
                        var otherPlanes=SectionPlanes(neighbour);var localCuts=new List<float>{0,1};Cuts(otherPlanes,aa,bb,localCuts);localCuts.Sort();
                        for(int k=0;k+1<localCuts.Count;k++){
                            var p0=Vector2.Lerp(aa,bb,localCuts[k]);var p1=Vector2.Lerp(aa,bb,localCuts[k+1]);
                            Close(p0,p1,Mathf.Max(d.wallHeight,Surface(otherPlanes,neighbour.pitch,p0)),Mathf.Max(d.wallHeight,Surface(otherPlanes,neighbour.pitch,p1)));
                        }
                    }
                }
            }
            foreach(var join in bayJoins){
                var authored=join.bay.wall.architecturalDetail.extension;
                var opt=authored.Copy();
                var main=join.section?.detail??detail;
                if(opt.followMainRoofCourses&&main!=null){
                    opt.tileCourses=main.tileCourses;opt.courseSpacing=main.courseSpacing;
                    opt.courseLip=main.courseLip;opt.tiles=main.tiles;
                }
                var bayRoof=new List<int>();var bayFascia=new List<int>();var bayHip=new List<int>();
                cornerBuckets.Add((opt.roof??roofMaterial??d.cap,bayRoof));
                cornerBuckets.Add((opt.fascia??detail.edgeMaterial??d.cap,bayFascia));

                cornerBuckets.Add((detail.ridgeMaterial??opt.roof??roofMaterial??d.cap,bayHip));
                float H=d.wallHeight+.025f;
                Vector3 Point(Vector2 p,float lift=0)=>new Vector3(p.x,p.y,-H-join.Height(p)-lift);
                void Face(Vector3 a,Vector3 b,Vector3 c,Vector3 normal,List<int> bucket,Vector2 u,Vector2 v,Vector2 w){
                    if(bucket!=bayHip){Emit(a,b,c,normal,bucket,u,v,w);return;}
                    // Terminate only the bay ridge at the valley, keeping its
                    // existing section and UVs intact.
                    var poly=new List<(Vector3 pt,Vector2 uv)>{(a,u),(b,v),(c,w)};
                    foreach(var plane in join.planes){
                        float margin=opt.valleyTreatment==BayValleyTreatment.Valley?
                            Mathf.Clamp(opt.valleyWidth,.04f,.3f)*.5f*(plane.n-join.main.n).magnitude:0;
                        float D(Vector3 p)=>plane.At(p)-join.main.At(p)-margin;
                        var clipped=new List<(Vector3 pt,Vector2 uv)>();
                        for(int k=0;k<poly.Count;k++){
                            var p=poly[k];var q=poly[(k+1)%poly.Count];float x=D(p.pt),y=D(q.pt);
                            if(x>=0)clipped.Add(p);
                            if((x>=0)!=(y>=0)){
                                float t=x/(x-y);
                                clipped.Add((Vector3.Lerp(p.pt,q.pt,t),Vector2.Lerp(p.uv,q.uv,t)));
                            }
                        }
                        poly=clipped;if(poly.Count<3)return;
                    }
                    for(int k=2;k<poly.Count;k++)Emit(poly[0].pt,poly[k-1].pt,poly[k].pt,normal,bucket,poly[0].uv,poly[k-1].uv,poly[k].uv);
                }
                void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 e,List<int> bucket,Vector3 normal){
                    var dir=(b-a).normalized;var across=Vector3.Cross(normal,dir).normalized;
                    Vector2 UV(Vector3 p)=>new Vector2(Vector3.Dot(p,dir),Vector3.Dot(p,across));
                    Face(a,b,c,normal,bucket,UV(a),UV(b),UV(c));Face(a,c,e,normal,bucket,UV(a),UV(c),UV(e));
                }
                for(int i=0;i<join.planes.Length;i++){
                    var plane=join.planes[i];var face=new List<Vector2>(join.domain);
                    for(int j=0;j<join.planes.Length;j++)if(i!=j)face=Clip(face,plane,join.planes[j]);
                    if(face.Count<3)continue;
                    var n=plane.n.normalized;var tangent=new Vector2(n.y,-n.x);
                    float scale=Mathf.Sqrt(1+plane.n.sqrMagnitude)/Mathf.Max(.001f,plane.n.magnitude);
                    Vector2 UV(Vector2 p)=>Vector2.Scale(Vector2.Scale(new Vector2(Vector2.Dot(p,tangent),plane.At(p)*scale),roofUVScale)+roofUVOffset,
                        opt.roofScale==Vector2.zero?Vector2.one:opt.roofScale)+opt.roofOffset;
                    foreach(var patch in join.patches){
                        if(patch.face!=i)continue;
                        void Draw(List<Vector2> points,System.Func<Vector3,Color32> shade){
                            Vector3 P(Vector2 p)=>new Vector3(p.x,p.y,-H-patch.surface.At(p));
                            for(int j=2;j<points.Count;j++)Emit(P(points[0]),P(points[j-1]),P(points[j]),Vector3.back,bayRoof,
                                UV(points[0]),UV(points[j-1]),UV(points[j]),shade);
                        }
                        if(patch.low>patch.high)TileFace(patch.polygon,tangent,plane,patch.start,patch.end,patch.row,opt.tiles,Draw);
                        else Draw(patch.polygon,null);
                    }
                    if(detail.ridge)for(int j=0;j<face.Count;j++){
                        var a=face[j];var c=face[(j+1)%face.Count];
                        for(int k=i+1;k<join.planes.Length;k++)if(Vector2.Distance(a,c)>.005f&&Mathf.Abs(plane.At(a)-join.planes[k].At(a))<.0002f&&Mathf.Abs(plane.At(c)-join.planes[k].At(c))<.0002f){
                            var axis=(c-a).normalized;var across=new Vector2(-axis.y,axis.x);
                            var profile=RidgeProfile(detail);
                            float length=Vector3.Distance(Point(a),Point(c));
                            Vector3[] Ring(float t,float lift){
                                var at=Vector2.Lerp(a,c,t);var ring=new Vector3[profile.Length];
                                for(int m=0;m<profile.Length;m++){
                                    var step=across*profile[m].x;float limit=1;
                                    var centre=Vector2.zero;foreach(var v in join.domain)centre+=v;centre/=join.domain.Count;
                                    for(int e=0;e<join.domain.Count;e++){
                                        var edge=InwardPlane(join.domain[e],join.domain[(e+1)%join.domain.Count],centre);
                                        float start=edge.At(at),end=edge.At(at+step);
                                        if(end<0)limit=Mathf.Min(limit,Mathf.Clamp01(start/(start-end)));
                                    }
                                    ring[m]=Point(at+step*limit,profile[m].y+(m<profile.Length/2?lift:0));
                                }
                                return ring;
                            }
                            foreach(var band in RidgeBands(length,detail)){
                                var first=Ring(band.start,band.low);var last=Ring(band.end,band.high);float station=0;
                                Vector2 RidgeUV(float u,float v)=>Vector2.Scale(new Vector2(u,v),detail.ridgeUVScale==Vector2.zero?Vector2.one:detail.ridgeUVScale)+detail.ridgeUVOffset;
                                for(int m=0;m<profile.Length;m++){
                                    int next=(m+1)%profile.Length;float end=station+Vector2.Distance(profile[m],profile[next]);
                                    var normal=Vector3.Cross(first[next]-first[m],last[m]-first[m]);
                                    Face(first[m],first[next],last[next],normal,bayHip,RidgeUV(band.start*length,station),RidgeUV(band.start*length,end),RidgeUV(band.end*length,end));
                                    Face(first[m],last[next],last[m],normal,bayHip,RidgeUV(band.start*length,station),RidgeUV(band.end*length,end),RidgeUV(band.end*length,station));
                                    station=end;
                                }
                            }
                            break;
                        }
                    }
                }

                // Hip vertices come from the same height planes on both faces.
                // Lead follows the clipped course surfaces on either side of the seam.
                var bayLead=new List<int>();
                cornerBuckets.Add((opt.flashing??detail.flashingMaterial??d.cap,bayLead));
                foreach(var patch in join.flashing){
                    Vector2 ScaleUV(Vector2 p)=>Vector2.Scale(p,detail.flashingUVScale==Vector2.zero?Vector2.one:detail.flashingUVScale)+detail.flashingUVOffset;
                    float metalLift=patch.channel?.001f:.003f;
                    Vector3 Metal(Vector2 p)=>new Vector3(p.x,p.y,-H-patch.surface.At(p)-metalLift);
                    Vector3 Rim(Vector2 p)=>new Vector3(p.x,p.y,-H-patch.rimSurface.At(p)-.0005f);
                    for(int j=2;j<patch.polygon.Count;j++)Face(Metal(patch.polygon[0]),Metal(patch.polygon[j-1]),Metal(patch.polygon[j]),
                        Vector3.back,bayLead,ScaleUV(patch.polygon[0]),ScaleUV(patch.polygon[j-1]),ScaleUV(patch.polygon[j]));
                    if(patch.channel)for(int k=0;k<patch.polygon.Count;k++){
                        var a=patch.polygon[k];var c=patch.polygon[(k+1)%patch.polygon.Count];
                        if(Mathf.Abs(patch.rim.At(a))>.0001f||Mathf.Abs(patch.rim.At(c))>.0001f)continue;
                        var p=Metal(a);var q=Metal(c);var n=Vector3.Cross(q-p,Rim(a)-p);
                        Quad(p,q,Rim(c),Rim(a),bayLead,n.normalized);
                    }
                }
                if(join.front.HasValue){
                    var infill=new List<int>();cornerBuckets.Add((opt.masonry??d.brick??d.cap,infill));
                    var front=join.front.Value;var outward=-front.n;
                    var normal=new Vector3(outward.x,outward.y,0);
                    foreach(var patch in join.patches)for(int k=0;k<patch.polygon.Count;k++){
                        var a=patch.polygon[k];var c=patch.polygon[(k+1)%patch.polygon.Count];
                        if(Mathf.Abs(front.At(a))>.0001f||Mathf.Abs(front.At(c))>.0001f||Vector2.Distance(a,c)<.0001f)continue;
                        Vector3 p=new Vector3(a.x,a.y,-H-patch.surface.At(a));
                        Vector3 q=new Vector3(c.x,c.y,-H-patch.surface.At(c));
                        var bottomA=new Vector3(a.x,a.y,-d.wallHeight);
                        var bottomC=new Vector3(c.x,c.y,-d.wallHeight);
                        Quad(bottomA,bottomC,q,p,infill,normal);
                        Quad(p,q,q+Vector3.forward*.045f,p+Vector3.forward*.045f,bayFascia,normal);
                    }
                }
                // Only the exposed authored eaves receive trim; the
                // cut main roof supplies none beneath the new bay.
                for(int i=0;i<3;i++){
                    if(join.front.HasValue&&i==1)continue;
                    var a=join.contour[i];var c=join.contour[i+1];var plane=join.planes[i];
                    var outward=-plane.n.normalized;var n=new Vector3(outward.x,outward.y,0);
                    var p=Point(a);var q=Point(c);
                    float fascia=detail.edgeStyle==WorkshopRoofEdgeStyle.None?.025f:Mathf.Clamp(detail.edgeHeight,.03f,.3f);
                    Quad(p,q,q+Vector3.forward*fascia,p+Vector3.forward*fascia,bayFascia,n);

                }
            }
            var mesh=new Mesh{name="Generated "+roofType+" roof",indexFormat=verts.Count>65535?IndexFormat.UInt32:IndexFormat.UInt16};
            var materials=new List<Material>{roofMaterial!=null?roofMaterial:d.cap!=null?d.cap:d.plaster,roofWallMaterial!=null?roofWallMaterial:WorkshopAssets.WallUVChecker()};
            var buckets=new List<List<int>>{roof,ends};
            void AddDetail(List<int> tris,Material material){
                if(tris.Count==0)return;
                if(material==null)material=d.cap!=null?d.cap:materials[0];
                int slot=materials.IndexOf(material);
                if(slot<0){materials.Add(material);buckets.Add(tris);}else buckets[slot].AddRange(tris);
            }
            if(section!=null)AddDetail(valleys,section.valleyMaterial??detail.flashingMaterial??detail.edgeMaterial);
            AddDetail(edgeTris,detail.edgeMaterial);AddDetail(flashingTris,detail.flashingMaterial??detail.edgeMaterial);AddDetail(soffitTris,detail.soffitMaterial);AddDetail(ridgeTris,detail.ridgeMaterial);AddDetail(gutterTris,detail.gutterMaterial);
            foreach(var bucket in cornerBuckets)AddDetail(bucket.tris,bucket.material);
            mesh.SetVertices(verts);if(shades.Exists(c=>c.a==57))mesh.SetColors(shades);mesh.SetUVs(0,uv);mesh.subMeshCount=buckets.Count;
            for(int i=0;i<buckets.Count;i++)mesh.SetTriangles(buckets[i],i);
            mesh.RecalculateNormals();mesh.RecalculateBounds();if(verts.Count>0)mesh.RecalculateTangents();
            return new WorkshopGeometry.Part{name=mesh.name,mesh=mesh,materials=materials.ToArray()};
        }
    }
}
