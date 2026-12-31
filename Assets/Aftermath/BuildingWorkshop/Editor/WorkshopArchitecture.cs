using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;

namespace Aftermath.BuildingWorkshop.Editor
{
    internal static partial class WorkshopGeometry
    {
        internal sealed class BayRun {
            internal WorkshopWall wall;
            internal float l,r,low,high,reach;
            internal Vector3 normal;
            internal readonly List<Vector2Int> cells=new();
            internal WorkshopRoof.BayRoofJoin roofJoin;
            internal bool Covers(WorkshopWall segment){
                float t=WorkshopOpenings.Along(segment)-WorkshopOpenings.Along(wall);
                return t<r&&t+1>l;
            }
        }

        // One cell deep. The projecting glazing occupies the outside cells and
        // the former window cells become part of the accessible room.
        internal static List<BayRun> BayRuns(WorkshopDesign d,out string error,WorkshopWall explain=null){
            error=null;
            string failure=null;
            void Reject(WorkshopWall w,string reason){if(explain==null||explain==w)failure??=$"Bay at ({w.x}, {w.y}): {reason}";}
            var result=new List<BayRun>();
            int level=d.activeStorey;
            if(level>1)return result;
            var ground=d.Snapshot(0);
            if(!ground.walls.Exists(w=>w?.kind==WallKind.Window&&w.architecturalDetail?.extension?.bay==true))return result;
            var topology=new ExteriorTopology(d,0);
            var taken=new HashSet<Vector2Int>();
            foreach(var w in ground.walls){
                var opt=w?.architecturalDetail?.extension;
                if(w==null||w.kind!=WallKind.Window||w.openingOffset!=0||opt?.bay!=true)continue;
                if(w.insertPrefab!=null){Reject(w,"Imported window requires explicit conversion to a procedural window.");continue;}
                if(!topology.Outside(w,out var n)||w.hasShop){
                    Reject(w,"Use an exterior non-party wall without a shop.");continue;
                }
                if(float.IsNaN(opt.depth)||float.IsInfinity(opt.depth)||float.IsNaN(opt.angle)||float.IsInfinity(opt.angle)||opt.angle<25||opt.angle>85||float.IsNaN(opt.band)||float.IsInfinity(opt.band)||float.IsNaN(opt.pitch)||float.IsInfinity(opt.pitch)){
                    Reject(w,"Enter a finite projection, side angle (25–85°) and band height.");continue;
                }
                var run=new BayRun{wall=w,normal=n};
                try{
                    d.activeStorey=0;
                    Opening(d,w,0,d.Span(w),out run.l,out run.r,out run.low,out run.high);
                    run.reach=d.Thickness(w)*.5f+Mathf.Clamp(d.WallDetail.outwardProjection,0,.3f)+opt.depth;
                }finally{d.activeStorey=level;}
                if(run.low<.06f||run.r-run.l<.55f||run.high>d.wallHeight||run.high-run.low<.2f||run.reach>.999f||opt.depth<.15f){
                    Reject(w,"Needs a wider single-storey opening with a sill and projection fitting one clear metre including wall thickness.");continue;
                }
                string why=null;
                int first=Mathf.FloorToInt(run.l),last=Mathf.CeilToInt(run.r);
                for(int i=first;i<last;i++){
                    var p=w.Start+(w.vertical?Vector2Int.up:Vector2Int.right)*i;
                    var cell=p+new Vector2Int(n.x<0?-1:0,n.y<0?-1:0);
                    var inside=cell-new Vector2Int((int)n.x,(int)n.y);
                    if(cell.x<0||cell.y<0||cell.x>=d.width||cell.y>=d.depth )why??="Projection needs a clear exterior cell within the plot.";
                    else if(taken.Contains(cell)||d.ContainsCell(0,cell.x,cell.y))why??="Exterior cell is occupied by floor or another bay.";
                    else if(!d.ContainsCell(0,inside.x,inside.y))why??="An interior floor is required behind every bay segment.";
                    if(opt.twoStoreys){
                        if(d.StoreyCount<2){why??="Add a matching upper storey first.";break;}
                        var upper=d.Snapshot(1);
                        var edge=upper.walls.Find(q=>q.Start==p&&q.vertical==w.vertical);
                        if(edge==null||d.Thickness(edge,1)*.5f+Mathf.Clamp(upper.wallDetail?.outwardProjection??0,0,.3f)>run.reach-.1f||!edge.exterior||edge.partyWall||edge.kind!=WallKind.Solid||edge.hasShop||
                           !d.ContainsCell(1,inside.x,inside.y)||d.ContainsCell(1,cell.x,cell.y)||
                           upper.walls.Exists(q=>q.vertical!=w.vertical&&i>first&&(q.Start==p||q.End==p)))why??="Two storeys need matching solid exterior walls, interior floors and empty exterior cells above.";
                    }
                    run.cells.Add(cell);
                }
                if(opt.twoStoreys&&d.StoreyCount>=2){
                    var upper=d.Snapshot(1);
                    foreach(var other in upper.walls)if(other.kind!=WallKind.Solid&&other.openingOffset==0&&WorkshopOpenings.SameLine(w,other)){
                        try{
                            d.activeStorey=1;Opening(d,other,0,d.Span(other),out float a,out float c,out _,out _);
                            float shift=WorkshopOpenings.Along(other)-WorkshopOpenings.Along(w);
                            if(a+shift<run.r&&c+shift>run.l)why??="Two-storey bay overlaps an upper opening.";
                        }finally{d.activeStorey=level;}
                    }
                }
                if(why!=null){Reject(w,why);continue;}
                if(opt.integratedRoof){
                    if(WorkshopRoof.TryBayRoof(d,run,out var join,out string issue)){
                        if(result.Exists(prior=>prior.roofJoin!=null&&WorkshopRoof.BayRoofsOverlap(prior.roofJoin,join)))
                            Reject(w,"Integrated bay roof intersects another bay roof; reduce projection or pitch.");
                        else run.roofJoin=join;
                    }else Reject(w,issue);
                }
                foreach(var cell in run.cells)taken.Add(cell);
                if(level==0||opt.twoStoreys)result.Add(run);
            }
            error=failure;
            return result;
        }

        // Probe the copied inspector settings without changing serialized state or undo.
        internal static string BayEligibility(WorkshopDesign d,WorkshopWall w,OpeningExtension proposed){
            if(d.activeStorey!=0||w.kind!=WallKind.Window||w.openingOffset!=0)return "Select a ground-storey window leader.";
            var saved=w.architecturalDetail;
            var existing=BayRuns(d,out _);
            try{
                w.architecturalDetail=saved?.Copy()??new WorkshopOpeningDetail();
                w.architecturalDetail.extension=proposed.Copy();
                w.architecturalDetail.extension.bay=true;
                var runs=BayRuns(d,out var reason,w);
                if(reason!=null||!runs.Exists(r=>r.wall==w))return reason??"Bay cannot be built here.";
                foreach(var prior in existing)if(prior.wall!=w&&!runs.Exists(r=>r.wall==prior.wall))
                    return "Bay would occupy the exterior cells of another valid bay.";
                return null;
            }finally{w.architecturalDetail=saved;}
        }

        internal static Vector2[] BayContour(WorkshopDesign d,BayRun bay,int level){
            var w=bay.wall;var opt=w.architecturalDetail.extension;
            var upper=d.Snapshot(level);var host=upper.walls.Find(q=>q.x==w.x&&q.y==w.y&&q.vertical==w.vertical)??w;
            var fit=new BoundaryFit(d,upper.walls,level);
            var dir=Direction(w);var n=bay.normal;
            float h=(bay.r-bay.l)*.5f;
            float face=d.Thickness(host,level)*.5f+Mathf.Clamp(upper.wallDetail?.outwardProjection??0,0,.3f);
            float depth=bay.reach-face;float f=h-Mathf.Min(h-.14f,depth/Mathf.Tan(opt.angle*Mathf.Deg2Rad));
            var origin=fit.Map(Point(w,(bay.l+bay.r)*.5f,0,0)+n*face);
            Vector2 P(float x,float y){var p=origin+dir*x+n*y;return new Vector2(p.x,p.y);}
            return new[]{P(-h,0),P(-f,depth),P(f,depth),P(h,0)};
        }
        internal static Vector2[] WindowSection(WindowFrameProfile profile,float width,float depth,float bevel){
            float x=Mathf.Min(width*.35f,Mathf.Max(.001f,bevel))/width;
            float y=Mathf.Min(depth*.45f,Mathf.Max(.001f,bevel))/depth;
            switch(profile){
                case WindowFrameProfile.BevelledTimber:return new[]{new Vector2(0,0),new Vector2(1,0),new Vector2(1,1-y),new Vector2(1-x,1),new Vector2(x,1),new Vector2(0,1-y)};
                case WindowFrameProfile.SteppedUPVC:return new[]{new Vector2(0,0),new Vector2(1,0),new Vector2(1,1-y),new Vector2(1-x,1-y),new Vector2(1-x,1),new Vector2(x,1),new Vector2(x,1-y),new Vector2(0,1-y)};
                case WindowFrameProfile.SlimAluminium:return new[]{new Vector2(0,0),new Vector2(1,0),new Vector2(1,1-y),new Vector2(1-x*.5f,1),new Vector2(0,1)};
                default:return new[]{new Vector2(0,0),new Vector2(1,0),new Vector2(1,1),new Vector2(0,1)};
            }
        }
        // Straight extrusions share one profile regardless of the orientation
        // of the wall/window. Bars are decorative shell geometry, not openings.
        static void WindowRail(Builder b,Pick pick,Material mat,Vector3 a,Vector3 c,Vector3 across,Vector3 normal,float width,float depth,WindowFrameSettings f){
            if((c-a).sqrMagnitude<.000001f||width<.001f||depth<.001f)return;
            var section=WindowSection(f.profile,width,depth,f.bevel);
            var dir=(c-a).normalized;
            Vector3 P(Vector3 p,Vector2 q)=>p+across*((q.x-.5f)*width)+normal*(q.y*depth);
            Vector2 UV(Vector3 p)=>new Vector2(Vector3.Dot(p,dir),Vector3.Dot(p,across)+Vector3.Dot(p,normal));
            for(int i=0;i<section.Length;i++){
                var p=section[i];var q=section[(i+1)%section.Length];
                var p0=P(a,p);var p1=P(a,q);var p2=P(c,q);var p3=P(c,p);
                // Determine the outward direction from the section's clockwise
                // coordinates, independent of the direction the opening faces.
                var outward=across*(q.y-p.y)*depth-normal*(q.x-p.x)*width;
                b.Quad(p0,p1,p2,p3,outward.normalized,mat,pick,UV);
            }
            // Fan from the interior of the stepped or bevelled profile.
            var centre=new Vector2(.5f,.35f);
            for(int i=0;i<section.Length;i++){
                var p=section[i];var q=section[(i+1)%section.Length];
                var low=P(a,p);var high=P(a,q);var tip=P(a,centre);
                b.Quad((low+high)*.5f,high,tip,low,-dir,mat,pick,UV);
                low=P(c,p);high=P(c,q);tip=P(c,centre);
                b.Quad((low+high)*.5f,high,tip,low,dir,mat,pick,UV);
            }
        }
        static List<float> BarStations(int count,float offset,int index,float min,float max,float width){
            var result=new List<float>();count=Mathf.Clamp(count,0,8);
            if(count==0||max-min<(count+1)*width)return result;
            float step=(max-min)/(count+1);
            float shift=Mathf.Clamp(offset,-.45f,.45f)*(max-min);
            if(index<0)shift=Mathf.Clamp(shift,-step+width*.5f,step-width*.5f);
            for(int i=0;i<count;i++){
                float station=min+step*(i+1);
                if(index<0)station+=shift;
                else if(index==i){
                    float lower=i==0?min+width*.5f:station-step+width;
                    float upper=i==count-1?max-width*.5f:station+step-width;
                    station=Mathf.Clamp(station+shift,lower,upper);
                }
                result.Add(station);
            }
            return result;
        }
        static void GlazingBars(Builder b,Pick pick,Material mat,WindowFrameSettings f,Vector3 origin,Vector3 dir,Vector3 up,Vector3 normal,float width,float height,float overlap=.01f){
            if(f==null||f.verticalBars+f.horizontalBars==0||width<.03f||height<.03f)return;
            float limit=Mathf.Min(width/(Mathf.Clamp(f.verticalBars,0,8)+1),height/(Mathf.Clamp(f.horizontalBars,0,8)+1))*.8f;
            float bar=Mathf.Min(Mathf.Clamp(f.barWidth,.004f,.08f),limit);
            if(bar<.001f)return;
            float depth=Mathf.Clamp(f.barDepth,.005f,.08f);
            var vertical=BarStations(f.verticalBars,f.verticalOffset,f.verticalBarIndex,0,width,bar);
            var horizontal=BarStations(f.horizontalBars,f.horizontalOffset,f.horizontalBarIndex,0,height,bar);
            foreach(float x in vertical)
                WindowRail(b,pick,mat,origin+dir*x-up*.001f,origin+dir*x+up*(height+.001f),dir,normal,bar,depth,f);
            foreach(float z in horizontal)
                WindowRail(b,pick,mat,origin-dir*overlap+up*z+normal*.0005f,
                    origin+dir*(width+overlap)+up*z+normal*.0005f,up,normal,bar,depth,f);
        }
        static float FrameWidth(WindowFrameSettings f,float width,float height,float legacy){
            if(f==null||f.profile==WindowFrameProfile.Legacy)return legacy;
            float desired=f.profile==WindowFrameProfile.Minimal?Mathf.Min(.008f,f.width):f.profile==WindowFrameProfile.SlimAluminium?Mathf.Min(.025f,f.width):f.width;
            return Mathf.Clamp(desired,.003f,Mathf.Max(.003f,Mathf.Min(width,height)*.22f));
        }
        static void BuildExtensions(WorkshopDesign d,Builder b,List<BayRun> bays){
            if(bays.Count==0&&!d.walls.Exists(w=>w.kind==WallKind.Door&&w.architecturalDetail?.extension!=null&&w.architecturalDetail.extension.porch!=PorchProfile.None))return;
            var fit=new BoundaryFit(d);
            var topology=new ExteriorTopology(d,d.activeStorey);
            foreach(var bay in bays)Build(bay.wall,bay.normal,bay.l,bay.r,bay.high,bay);
            foreach(var wall in d.walls){
                if(wall.kind!=WallKind.Door||wall.openingOffset!=0||wall.architecturalDetail?.extension==null||
                   wall.architecturalDetail.extension.porch==PorchProfile.None||!topology.Outside(wall,out var outward))continue;
                Opening(d,wall,0,d.Span(wall),out float left,out float right,out _,out float head);
                Build(wall,outward,left,right,head,null);
            }
            void Build(WorkshopWall w,Vector3 n,float left,float right,float head,BayRun bay){
                var opt=w.architecturalDetail.extension;
                var dir=Direction(w);var up=Vector3.back;
                var host=d.FindWall(w.x,w.y,w.vertical)??w;
                var pick=new Pick{wall=host,surface=bay==null?Surface.Frame:Surface.Insert};
                float mid=(left+right)*.5f;
                float face=d.Thickness(host)*.5f+Mathf.Clamp(d.WallDetail.outwardProjection,0,.3f);
                var origin=fit.Map(Point(w,mid,0,0)+n*face);
                float depth=bay==null?opt.depth:bay.reach-face;
                Vector3 P(float x,float y,float z)=>origin+dir*x+n*y+up*z;
                void Panel(Vector3 a,Vector3 c,Vector3 e,Vector3 g,Material m,Vector3 normal,bool reverse=false){
                    var u=(c-a).normalized;var v=Vector3.Cross(normal,u).normalized;
                    Vector2 Map(Vector3 p)=>new Vector2(Vector3.Dot(p,u),Vector3.Dot(p,v));
                    b.Quad(a,c,e,g,normal,m,pick,Map);
                    if(reverse)b.Quad(a,c,e,g,-normal,m,pick,Map);
                }
                void Beam(Vector3 a,Vector3 c,Vector3 side,Vector3 rise,Material m){
                    var along=(c-a).normalized;
                    Panel(a,c,c+rise,a+rise,m,-side.normalized);
                    Panel(a+side,c+side,c+side+rise,a+side+rise,m,side.normalized);
                    Panel(a,c,c+side,a+side,m,-rise.normalized);
                    Panel(a+rise,c+rise,c+side+rise,a+side+rise,m,rise.normalized);
                    Panel(a,a+side,a+side+rise,a+rise,m,-along);
                    Panel(c,c+side,c+side+rise,c+rise,m,along);
                }
                var trim=opt.fascia??d.cap;var roof=opt.roof??d.roofMaterial??d.cap;
                var lead=opt.flashing??d.RoofDetail.flashingMaterial??d.cap;
                // Wall abutments follow each roof plane; a narrow apron lies
                // just above the roof with a continuous upstand on the wall.
                void Flash(Vector3 a,Vector3 c,Vector3 down){
                    var lift=up*(.004f+(bay==null&&opt.tileCourses&&(opt.porch==PorchProfile.Gabled||opt.porch==PorchProfile.MonoPitch)?Mathf.Clamp(opt.courseLip,.005f,.06f):0));
                    var offset=n*.004f;
                    // Step along the actual surface rather than mapping a second
                    // coplanar point through BoundaryFit.
                    float fraction=Mathf.Min(.5f,.004f/Mathf.Max(.004f,Vector3.Dot(down,n)));
                    var toeA=a+down*fraction;var toeC=c+down*fraction;
                    var start=toeA+lift;var end=toeC+lift;
                    Panel(toeA,toeC,end+up*.12f,start+up*.12f,lead,n);
                    Panel(start,end,c+down+lift,a+down+lift,lead,up);
                    Panel(a+down,c+down,c+down+lift,a+down+lift,lead,n);
                }
                void Triangle(Vector3 a,Vector3 c,Vector3 peak,Material mat,Vector3 normal){
                    Panel((a+c)*.5f,c,peak,a,mat,normal);
                }
                if(bay==null){
                    float half=Mathf.Max(opt.width,right-left+.16f)*.5f;
                    float z=head+Mathf.Max(.04f,opt.offset);
                    bool gable=opt.porch==PorchProfile.Gabled,mono=opt.porch==PorchProfile.MonoPitch;
                    float slope=Mathf.Tan(opt.pitch*Mathf.Deg2Rad);
                    const float fasciaHeight=.075f;
                    // Same pitched-distance course spacing and short rising lip
                    // as the main roof. The surface spans the whole slope.
                    void Courses(Vector3 a,Vector3 c,Vector3 e,Vector3 g){
                        var across=c-a;var rise=g-a;float length=rise.magnitude;
                        var normal=Vector3.Cross(across,rise).normalized;
                        if(Vector3.Dot(normal,up)<0)normal=-normal;
                        if(!opt.tileCourses||(!gable&&!mono)||length<.01f){
                            Panel(a,c,e,g,roof,normal);return;
                        }
                        int count=Mathf.Max(1,Mathf.RoundToInt(length/Mathf.Clamp(opt.courseSpacing,.15f,.6f)));
                        float lip=Mathf.Clamp(opt.courseLip,.005f,.06f);
                        // A continuous bed closes the edges beneath the raised tile courses.
                        Panel(a-up*.002f,c-up*.002f,e-up*.002f,g-up*.002f,roof,normal);
                        Vector2 UV(Vector3 p)=>new Vector2(Vector3.Dot(p-a,across.normalized),Vector3.Dot(p-a,rise.normalized));
                        void Strip(float first,float last,float low,float high){
                            var p=a+rise*first;var q=c+rise*first;
                            var r=c+rise*last;var t=a+rise*last;
                            var p1=p+up*low;var q1=q+up*low;var r1=r+up*high;var t1=t+up*high;
                            var slopeNormal=Vector3.Cross(q1-p1,t1-p1).normalized;
                            if(Vector3.Dot(slopeNormal,up)<0)slopeNormal=-slopeNormal;
                            b.Quad(p1,q1,r1,t1,slopeNormal,roof,pick,UV);
                            // Each lip tapers to zero at one end: use actual triangles
                            // instead of publishing a degenerate fourth corner.
                            if(low==0){
                                Triangle(t,t1,p,trim,-across.normalized);
                                Triangle(q,r1,r,trim,across.normalized);
                            }else{
                                Triangle(p,p1,t,trim,-across.normalized);
                                Triangle(q,r,q1,trim,across.normalized);
                            }
                        }
                        for(int row=0;row<count;row++){
                            float first=(float)row/count,last=(float)(row+1)/count;
                            foreach(var band in WorkshopRoof.CourseBands(first,last,lip))Strip(band.start,band.end,band.low,band.high);
                        }
                    }
                    var l=P(-half,depth,z);var r=P(half,depth,z);
                    var bl=P(-half,0,z);var br=P(half,0,z);
                    var thick=up*fasciaHeight;
                    Panel(bl,br,r,l,trim,-up);
                    Panel(l,r,r+thick,l+thick,trim,n);
                    Panel(bl,l,l+thick,bl+thick,trim,-dir);
                    Panel(r,br,br+thick,r+thick,trim,dir);
                    if(gable){
                        var peak=P(0,depth,z+half*slope);var backPeak=P(0,0,z+half*slope);
                        Triangle(l+thick,r+thick,peak+thick,trim,n);
                        Courses(l+thick,bl+thick,backPeak+thick,peak+thick);
                        Courses(br+thick,r+thick,peak+thick,backPeak+thick);
                        Flash(bl+thick,backPeak+thick,n*Mathf.Min(.12f,depth));
                        Flash(backPeak+thick,br+thick,n*Mathf.Min(.12f,depth));
                    }else{
                        float fall=mono?depth*slope:0;
                        var highL=bl+up*fall;var highR=br+up*fall;
                        if(mono){
                            Triangle(bl+thick,l+thick,highL+thick,trim,-dir);
                            Triangle(r+thick,br+thick,highR+thick,trim,dir);
                        }
                        Courses(l+thick,r+thick,highR+thick,highL+thick);
                        var step=Mathf.Min(.12f,depth);
                        Flash(highL+thick,highR+thick,n*step-up*(mono?step*slope:0));
                    }
                    if(opt.brackets||opt.porch==PorchProfile.Bracketed)foreach(int sign in new[]{-1,1}){
                        float x=sign*(half-.085f)-.03f;
                        var a=P(x,0,z-.38f);var c=P(x,depth*.78f,z-.05f);
                        var support=opt.support??trim;
                        if(opt.brace==CanopyBrace.Straight)Beam(a,c,dir*.06f,up*.05f,support);
                        else{
                            int steps=opt.brace==CanopyBrace.SolidCorbel?1:14;
                            var side=dir*.06f;
                            Vector3 Lower(float t){
                                float bow=opt.brace==CanopyBrace.Scroll?.065f*Mathf.Sin(2*Mathf.PI*t):.085f*Mathf.Sin(Mathf.PI*t);
                                return Vector3.Lerp(a,c,t)+up*bow;
                            }
                            Vector3 Upper(float t)=>opt.brace==CanopyBrace.SolidCorbel?P(x,depth*.78f*t,z-.05f):Lower(t)+up*.05f;
                            for(int j=0;j<steps;j++){
                                float t=j/(float)steps,u=(j+1f)/steps;
                                var a0=Lower(t);var a1=Lower(u);var b0=Upper(t);var b1=Upper(u);
                                if(opt.brace==CanopyBrace.SolidCorbel){
                                    Triangle(a0,a1,b0,support,-dir);Triangle(a0+side,a1+side,b0+side,support,dir);
                                }else{
                                    Panel(a0,a1,b1,b0,support,-dir);Panel(a0+side,a1+side,b1+side,b0+side,support,dir);
                                }
                                Panel(a0,a1,a1+side,a0+side,support,-up);
                                if(opt.brace!=CanopyBrace.SolidCorbel)Panel(b0,b1,b1+side,b0+side,support,up);
                            }
                        }
                        Beam(P(x,0,z-.05f),P(x,depth*.86f,z-.05f),dir*.06f,up*.05f,opt.support??trim);
                    }
                    return;
                }
                float h=(right-left)*.5f,H=d.wallHeight;
                float f=h-Mathf.Min(h-.14f,depth/Mathf.Tan(opt.angle*Mathf.Deg2Rad));
                var backL=P(-h,0,0);var backR=P(h,0,0);
                var frontL=P(-f,depth,0);var frontR=P(f,depth,0);
                bool upper=d.activeStorey==1,continues=opt.twoStoreys&&!upper;
                float lo=upper?Mathf.Clamp(opt.band-(H-head),.10f,H-.35f):bay.low;
                float hi=upper?Mathf.Min(H-.1f,lo+head-bay.low):head;
                var frame=opt.frame??w.openingFrameMaterial??d.frame;
                var glass=opt.glass??w.openingInsertMaterial??d.glass;
                var masonry=opt.masonry??d.brick;
                var wf=w.architecturalDetail.windowFrame;
                float frameWidth=FrameWidth(wf,Mathf.Min(2*f,depth),hi-lo,.045f);
                float frameDepth=wf==null||wf.profile==WindowFrameProfile.Legacy?.035f:Mathf.Clamp(wf.depth,.008f,.15f);
                float glassRecess=wf==null||wf.profile==WindowFrameProfile.Legacy?0:Mathf.Clamp(wf.glassRecess,-frameDepth*.5f,frameDepth*.75f);
                float faceStation=0;
                void FacePanel(Vector3 a,Vector3 c,Vector3 outward,Vector3 glassStart,Vector3 glassEnd){
                    var tangent=(c-a).normalized;float length=Vector3.Distance(a,c);
                    void Fill(float low,float high,Material m,bool band=false,bool glazing=false){
                        if(high-low<=.0001f)return;
                        var start=glazing?glassStart:a;var end=glazing?glassEnd:c;
                        Vector2 UV(Vector3 p){
                            var raw=new Vector2(faceStation+Vector3.Dot(p-a,tangent),-p.z/WorkshopDesign.StandardStoreyHeight);
                            if(glazing)return raw;
                            var scale=band?opt.bandUVScale:opt.masonryUVScale;
                            return Vector2.Scale(raw,scale==Vector2.zero?Vector2.one:scale)+(band?opt.bandUVOffset:opt.masonryUVOffset);
                        }
                        var p0=start+up*low;var p1=end+up*low;var p2=end+up*high;var p3=start+up*high;
                        b.Quad(p0,p1,p2,p3,outward,m,pick,UV);
                        b.Quad(p0,p1,p2,p3,-outward,m,pick,UV);
                    }
                    Fill(0,lo,upper?opt.bandFinish??masonry:masonry,upper);
                    Fill(hi,H,continues?opt.bandFinish??masonry:masonry,continues);
                    Fill(lo+frameWidth,hi-frameWidth,glass,false,true);
                    var bars=wf;
                    if(wf!=null){bars=wf.Copy();bars.horizontalBars=0;
                        if(outward!=n&&opt.sideBars>=0)bars.verticalBars=opt.sideBars;}
                    GlazingBars(b,pick,frame,bars,a+tangent*frameWidth+up*(lo+frameWidth)-outward*glassRecess,
                        tangent,up,outward,length-2*frameWidth,hi-lo-2*frameWidth);
                    faceStation+=length;
                }
                var contour=new[]{backL,frontL,frontR,backR};
                var normals=new[]{(-dir*depth+n*(h-f)).normalized,n,(dir*depth+n*(h-f)).normalized};
                var glazingContour=new Vector3[4];
                for(int i=0;i<4;i++){
                    var a=normals[Mathf.Max(0,i-1)];var c=normals[Mathf.Min(2,i)];
                    glazingContour[i]=contour[i]-(a+c)*(glassRecess/(1+Vector3.Dot(a,c)));
                }
                for(int i=0;i<3;i++)FacePanel(contour[i],contour[i+1],normals[i],glazingContour[i],glazingContour[i+1]);
                if(wf!=null){
                    float bar=Mathf.Clamp(wf.barWidth,.004f,.08f),depthBar=Mathf.Clamp(wf.barDepth,.005f,.08f);
                    bar=Mathf.Min(bar,(hi-lo-2*frameWidth)/(Mathf.Clamp(wf.horizontalBars,0,8)+1)*.8f);
                    var transomStations=BarStations(wf.horizontalBars,wf.horizontalOffset,wf.horizontalBarIndex,0,hi-lo-2*frameWidth,bar);
                    var section=WindowSection(wf.profile,bar,depthBar,wf.bevel);
                    foreach(float station in transomStations){
                        Vector3 Ring(int i,Vector2 q){
                            var a=normals[Mathf.Max(0,i-1)];var c=normals[Mathf.Min(2,i)];
                            return glazingContour[i]+up*(lo+frameWidth+station+(q.x-.5f)*bar)
                                +(a+c)*((q.y*depthBar+.0005f)/(1+Vector3.Dot(a,c)));
                        }
                        for(int i=0;i<3;i++)for(int j=0;j<section.Length;j++){
                            var p=section[j];var q=section[(j+1)%section.Length];
                            var a=Ring(i,p);var c=Ring(i+1,p);var e=Ring(i+1,q);var g=Ring(i,q);
                            var normal=(up*(q.y-p.y)*depthBar-normals[i]*(q.x-p.x)*bar).normalized;
                            Vector2 UV(Vector3 v)=>new Vector2(Vector3.Dot(v,(contour[i+1]-contour[i]).normalized),-v.z);
                            b.Quad(a,c,e,g,normal,frame,pick,UV);
                        }
                    }
                }
                Vector3 OffsetCorner(int i,float amount,bool wallJoin){
                    var a=i==0?(wallJoin?n:normals[0]):normals[i-1];
                    var c=i==3?(wallJoin?n:normals[2]):normals[i];
                    return contour[i]+(a+c)*(amount/(1+Vector3.Dot(a,c)));
                }
                // Both storeys use the lower head as their common course datum.
                if(opt.hangingTiles&&(upper||continues)){
                    float low=upper?0:hi,high=upper?lo:H;
                    float datum=upper?bay.high-H:hi;
                    float spacing=Mathf.Clamp(opt.bandSpacing,.08f,.6f),lip=Mathf.Clamp(opt.bandLip,.003f,.06f);
                    var finish=opt.bandFinish??masonry;
                    const float baseLift=.001f;
                    for(int row=Mathf.FloorToInt((low-datum)/spacing);datum+row*spacing<high;row++){
                        float foot=datum+row*spacing;
                        foreach(var band in WorkshopRoof.CourseBands(foot,foot+spacing,lip)){
                            float bottom=Mathf.Max(low,band.start),top=Mathf.Min(high,band.end);
                            if(top-bottom<.00001f)continue;
                            float station=0;
                            for(int i=0;i<3;i++){
                                float length=Vector3.Distance(contour[i],contour[i+1]);
                                Vector3 At(float distance,float z){
                                    float amount=baseLift+Mathf.Lerp(band.low,band.high,Mathf.InverseLerp(band.start,band.end,z));
                                    return Vector3.Lerp(OffsetCorner(i,amount,false),OffsetCorner(i+1,amount,false),(distance-station)/length)+up*z;
                                }
                                foreach(var tile in TileSpan.Across(opt.bandTiles,row,station,station+length)){
                                    var a=At(tile.left,bottom);var c=At(tile.right,bottom);
                                    var e=At(tile.right,top);var g=At(tile.left,top);
                                    Vector2 UV(Vector3 p)=>Vector2.Scale(new Vector2(p==a||p==g?tile.left:tile.right,
                                        (-p.z-datum)/WorkshopDesign.StandardStoreyHeight),opt.bandUVScale==Vector2.zero?Vector2.one:opt.bandUVScale)+opt.bandUVOffset;
                                    b.Quad(a,c,e,g,(normals[i]*(top-bottom)+up*Vector3.Dot(a-g,normals[i])).normalized,finish,pick,UV,
                                        shade:p=>tile.Tint((-p.z-foot)/spacing));
                                }
                                if(i==0)Panel(contour[0]+up*bottom,At(0,bottom),At(0,top),contour[0]+up*top,finish,-dir);
                                if(i==2)Panel(contour[3]+up*bottom,At(station+length,bottom),At(station+length,top),contour[3]+up*top,finish,dir);
                                if(!upper&&bottom==low)Panel(contour[i]+up*low,contour[i+1]+up*low,At(station+length,low),At(station,low),finish,-up);
                                if(upper&&top==high)Panel(contour[i]+up*high,contour[i+1]+up*high,At(station+length,high),At(station,high),finish,up);
                                station+=length;
                            }
                        }
                    }
                }
                // Continuous open contour. Offset the shared joints by the
                // intersection of the adjacent parallel lines, not two caps.
                void MitredBand(float z,float height,float projection,Material material,bool posts=false,bool profileFrame=false){
                    var outer=new Vector3[4];var inner=new Vector3[4];
                    for(int i=0;i<4;i++){
                        inner[i]=contour[i]+up*z;
                        var a=normals[Mathf.Max(0,i-1)];var c=normals[Mathf.Min(2,i)];
                        outer[i]=inner[i]+(a+c)*(projection/(1+Vector3.Dot(a,c)));
                    }
                    var rise=up*height;float station=0;
                    for(int i=0;i<3;i++){
                        float length=(inner[i+1]-inner[i]).magnitude;
                        var tangent=(inner[i+1]-inner[i]).normalized;
                        void Span(float first,float last,bool capFirst,bool capLast){
                            var a=first==0?inner[i]:Vector3.Lerp(inner[i],inner[i+1],first);
                            var c=last==1?inner[i+1]:Vector3.Lerp(inner[i],inner[i+1],last);
                            var g=first==0?outer[i]:Vector3.Lerp(outer[i],outer[i+1],first);
                            var e=last==1?outer[i+1]:Vector3.Lerp(outer[i],outer[i+1],last);
                            float left=station+first*length,right=station+last*length;
                            // Exact same UV stations on both sides of each mitre.
                            Vector2 SurfaceUV(Vector3 p){
                                if(p==a||p==a+rise)return new Vector2(left,0);
                                if(p==c||p==c+rise)return new Vector2(right,0);
                                if(p==g||p==g+rise)return new Vector2(left,projection);
                                return new Vector2(right,projection);
                            }
                            Vector2 FaceUV(Vector3 p)=>new Vector2(p==a||p==a+rise||p==g||p==g+rise?left:right,
                                Vector3.Dot(p-a,up));
                            if(posts&&wf!=null&&wf.profile!=WindowFrameProfile.Legacy){
                                float width=Mathf.Max(.001f,(last-first)*length);
                                var section=WindowSection(wf.profile,width,projection,wf.bevel);
                                // Keep the profile square on the shared mitre
                                // edge; bevel/step only the visible post edges.
                                float inset=Mathf.Min(.35f,wf.bevel/width)+.00001f;
                                Vector2 Corner(Vector2 p){
                                    if(p.y>0&&!capFirst&&p.x<=inset)return new Vector2(0,1);
                                    if(p.y>0&&!capLast&&p.x>=1-inset)return new Vector2(1,1);
                                    return p;
                                }
                                Vector3 At(Vector2 p)=>Vector3.Lerp(Vector3.Lerp(a,c,p.x),Vector3.Lerp(g,e,p.x),p.y);
                                for(int k=0;k<section.Length;k++){
                                    var p=Corner(section[k]);var q=Corner(section[(k+1)%section.Length]);
                                    if(p==q||!capFirst&&p.x==0&&q.x==0||!capLast&&p.x==1&&q.x==1)continue;
                                    var outward=tangent*(q.y-p.y)*projection-normals[i]*(q.x-p.x)*width;
                                    Vector2 UV(Vector3 point)=>new Vector2(left+Vector3.Dot(point-a,tangent),Vector3.Dot(point-a,up));
                                    b.Quad(At(p),At(q),At(q)+rise,At(p)+rise,outward.normalized,material,pick,UV);
                                }
                                return; // rails above/below already close the post.
                            }
                            if(profileFrame&&!posts&&wf!=null&&wf.profile!=WindowFrameProfile.Legacy){
                                var section=WindowSection(wf.profile,height,projection,wf.bevel);
                                Vector3 At(Vector3 p,Vector3 q,Vector2 v)=>Vector3.Lerp(p,q,v.y)+rise*v.x;
                                for(int j=0;j<section.Length;j++){
                                    var p=section[j];var q=section[(j+1)%section.Length];
                                    var normal=up*(q.y-p.y)*projection-normals[i]*(q.x-p.x)*height;
                                    // ProfileSection is height X / outward Y.
                                    b.Quad(At(a,g,p),At(c,e,p),At(c,e,q),At(a,g,q),normal.normalized,material,pick,FaceUV);
                                }
                                // Ends meet the exterior wall; only outer ends are capped.
                                if(capFirst)Panel(a,g,g+rise,a+rise,material,-tangent);
                                if(capLast)Panel(c,e,e+rise,c+rise,material,tangent);
                                return;
                            }
                            b.Quad(a,c,e,g,-up,material,pick,SurfaceUV);
                            b.Quad(a+rise,c+rise,e+rise,g+rise,up,material,pick,SurfaceUV);
                            b.Quad(g,e,e+rise,g+rise,normals[i],material,pick,FaceUV);
                            b.Quad(a,c,c+rise,a+rise,-normals[i],material,pick,FaceUV);
                            if(capFirst)Panel(a,g,g+rise,a+rise,material,-tangent);
                            if(capLast)Panel(c,e,e+rise,c+rise,material,tangent);
                        }
                        if(posts){
                            float t=Mathf.Min(frameWidth/length,.45f);
                            Span(0,t,i==0,true);Span(1-t,1,true,i==2);
                        }else Span(0,1,i==0,i==2);
                        station+=length;
                    }
                }
                var plinth=d.WallDetail.PlinthFor(host);
                if(plinth.enabled){
                    float top=Mathf.Min(plinth.Top,lo-(opt.sillThickness>0?opt.sillThickness:.055f));
                    float projection=Mathf.Clamp(plinth.projection,.003f,.12f);
                    var material=plinth.material??d.cap??d.brick;
                    for(int i=0;i<3&&top>plinth.Bottom;i++){
                        Vector3 At(int j,float z,float fraction)=>OffsetCorner(j,projection*fraction,true)+up*z;
                        var along=(contour[i+1]-contour[i]).normalized;
                        Vector2 UV(Vector3 p)=>new Vector2(Vector3.Dot(p,along),-p.z/WorkshopDesign.StandardStoreyHeight);
                        void Shelf(float a,float c,float z){
                            if(a==c)return;
                            b.Quad(At(i,z,a),At(i+1,z,a),At(i+1,z,c),At(i,z,c),a>c?up:-up,material,default,HorizontalUV,false);
                        }
                        float last=0;
                        foreach(var seg in PlinthSegments(plinth.profile)){
                            float bottom=Mathf.Lerp(plinth.Bottom,top,seg.x),end=Mathf.Lerp(plinth.Bottom,top,seg.y);
                            Shelf(last,seg.z,bottom);
                            b.Quad(At(i,bottom,seg.z),At(i+1,bottom,seg.z),At(i+1,end,seg.w),At(i,end,seg.w),
                                (normals[i]*(end-bottom)+up*((seg.z-seg.w)*projection)).normalized,material,default,UV,false);
                            last=seg.w;
                        }
                        Shelf(last,0,top);
                    }
                }
                foreach(float z in new[]{lo,hi-frameWidth})MitredBand(z,frameWidth,frameDepth,frame,false,true);
                if(hi-lo>2*frameWidth)MitredBand(lo+frameWidth,hi-lo-2*frameWidth,frameDepth,frame,true);
                float sillDepth=Mathf.Min(lo,opt.sillThickness>0?opt.sillThickness:.055f);
                MitredBand(lo-sillDepth,sillDepth,opt.sillProjection>0?opt.sillProjection:.075f,opt.sill??trim);
                Panel(backL,backR,frontR,frontL,d.floor,up);
                Panel(backL,backR,backR-n*face,backL-n*face,d.floor,up);
                Panel(backL+up*H,backR+up*H,frontR+up*H,frontL+up*H,d.plaster,-up);
                if(continues||bay.roofJoin!=null)return;
                if(opt.flat){
                    Panel(backL+up*(H+.04f),backR+up*(H+.04f),frontR+up*(H+.04f),frontL+up*(H+.04f),roof,up);
                    void Rim(Vector3 a,Vector3 c,Vector3 normal)=>Panel(a+up*H,c+up*H,c+up*(H+.04f),a+up*(H+.04f),trim,normal);
                    Rim(backL,frontL,-dir);Rim(frontL,frontR,n);Rim(frontR,backR,dir);
                    Flash(backL+up*(H+.04f),backR+up*(H+.04f),n*Mathf.Min(.12f,depth));
                    return;
                }
                // Three planes meeting at exact hips; clip each plane to
                // the actual bay footprint. Independent cap remains available.
                var ground=new[]{new Vector2(backL.x,backL.y),new Vector2(frontL.x,frontL.y),new Vector2(frontR.x,frontR.y),new Vector2(backR.x,backR.y)};
                var centre=(ground[0]+ground[1]+ground[2]+ground[3])*.25f;
                float capSlope=Mathf.Tan(Mathf.Clamp(opt.pitch,5,45)*Mathf.Deg2Rad);
                var courses=opt.Copy();
                float mainPitch=35;
                var mainCourses=opt.followMainRoofCourses?WorkshopRoof.MainCourses(d,w,opt.twoStoreys?1:d.activeStorey,out mainPitch):null;
                if(mainCourses!=null){courses.tileCourses=mainCourses.tileCourses;courses.courseSpacing=mainCourses.courseSpacing;
                    courses.courseLip=mainCourses.courseLip;courses.tiles=mainCourses.tiles;}
                bool gabled=opt.roofProfile==BayRoofProfile.Gabled;
                var planes=WorkshopRoof.BayPlanes(ground,capSlope,gabled);
                var front=WorkshopRoof.InwardPlane(ground[1],ground[2],centre);
                var zero=new WorkshopRoof.Plane2(0,0,0);
                float Height(Vector2 p){float h=float.PositiveInfinity;foreach(var plane in planes)h=Mathf.Min(h,plane.At(p));return h;}
                Vector3 RoofPoint(Vector2 p,float lift=0)=>new Vector3(p.x,p.y,-H-Height(p)-lift);
                for(int i=0;i<planes.Length;i++){
                    var plane=planes[i];var polygon=new List<Vector2>(ground);
                    for(int k=0;k<planes.Length;k++)if(k!=i)polygon=WorkshopRoof.Clip(polygon,plane,planes[k]);
                    if(polygon.Count<3)continue;
                    var normal=plane.n.normalized;var tangent=new Vector2(normal.y,-normal.x);
                    float factor=Mathf.Sqrt(1+capSlope*capSlope)/capSlope;
                    Vector2 UV(Vector3 p)=>Vector2.Scale(new Vector2(Vector3.Dot(p,tangent),plane.At(p)*factor),
                        opt.roofScale==Vector2.zero?Vector2.one:opt.roofScale)+opt.roofOffset;
                    void Surface(List<Vector2> poly,float first,float last,float low,float high,int row=0){
                        Vector3 At(Vector2 p)=>RoofPoint(p,Mathf.Lerp(low,high,Mathf.InverseLerp(first,last,plane.At(p))));
                        if(gabled)for(int k=0;k<poly.Count;k++){
                            var a=poly[k];var c=poly[(k+1)%poly.Count];
                            if(Mathf.Abs(front.At(a))>.0001f||Mathf.Abs(front.At(c))>.0001f||Vector2.Distance(a,c)<.0001f)continue;
                            var p=At(a);var q=At(c);
                            Panel(new Vector3(a.x,a.y,-H),new Vector3(c.x,c.y,-H),q,p,masonry,n);
                            Panel(p,q,q+Vector3.forward*.045f,p+Vector3.forward*.045f,trim,n);
                        }
                        void Draw(List<Vector2> points,Func<Vector3,Color32> shade){
                            for(int j=2;j<points.Count;j++){
                                var a=At(points[0]);var c=At(points[j-1]);var e=At(points[j]);
                                if(Vector3.Cross(c-a,e-a).sqrMagnitude<1e-12f)continue;
                                b.Quad((a+c)*.5f,c,e,a,up,roof,pick,UV,shade:shade);
                            }
                        }
                        if(low>high)WorkshopRoof.TileFace(poly,tangent,plane,first,last,row,courses.tiles,Draw);
                        else Draw(poly,null);
                    }
                    if(courses.tileCourses){
                        float max=0;foreach(var p in polygon)max=Mathf.Max(max,plane.At(p));
                        float mainSlope=Mathf.Tan(Mathf.Clamp(mainPitch,5,60)*Mathf.Deg2Rad);
                        float step=opt.followMainRoofCourses&&mainCourses!=null?
                            Mathf.Clamp(courses.courseSpacing,.15f,.6f)*mainSlope/Mathf.Sqrt(1+mainSlope*mainSlope):
                            Mathf.Clamp(courses.courseSpacing,.15f,.6f)/factor;
                        for(int row=0;row<Mathf.CeilToInt(max/step);row++)foreach(var band in WorkshopRoof.CourseBands(row*step,(row+1)*step,Mathf.Clamp(courses.courseLip,0,.06f))){
                            var poly=WorkshopRoof.Clip(WorkshopRoof.Clip(polygon,new WorkshopRoof.Plane2(0,0,band.start),plane),plane,new WorkshopRoof.Plane2(0,0,band.end));
                            Surface(poly,band.start,band.end,band.low,band.high,row);
                        }
                    }else Surface(polygon,0,1,0,0);
                }
                // Along the wall the cap is the lower envelope of the three
                // planes. Split the upstand at each pitch change, and sample
                // the corresponding roof height at the apron edge.
                var stations=new List<float>{0,1};
                for(int i=0;i<planes.Length;i++)for(int j=i+1;j<planes.Length;j++){
                    float a=planes[i].At(ground[0])-planes[j].At(ground[0]);
                    float c=planes[i].At(ground[3])-planes[j].At(ground[3]);
                    if(a*c<0)stations.Add(a/(a-c));
                }
                stations.Sort();
                var normal2=new Vector2(n.x,n.y);
                float lift=.004f+(courses.tileCourses?Mathf.Clamp(courses.courseLip,0,.06f):0);
                for(int i=0;i+1<stations.Count;i++){
                    float s=stations[i],t=stations[i+1];if(t-s<.00001f)continue;
                    Vector2 At(float u,float step){
                        // Shrink to the matching front edge so the apron never
                        // projects through a sloping return at either end.
                        return Vector2.Lerp(Vector2.Lerp(ground[0],ground[3],u),Vector2.Lerp(ground[1],ground[2],u),step/depth);
                    }
                    float start=Mathf.Min(.004f,depth*.2f),end=Mathf.Min(.12f,depth);
                    var a=RoofPoint(At(s,start),lift);var c=RoofPoint(At(t,start),lift);
                                        Panel(RoofPoint(At(s,start)),RoofPoint(At(t,start)),c+up*.12f,a+up*.12f,lead,n);
                    var strip=new List<Vector2>{At(s,start),At(t,start),At(t,end),At(s,end)};
                    for(int k=0;k<planes.Length;k++){
                        var poly=new List<Vector2>(strip);
                        for(int j=0;j<planes.Length;j++)if(k!=j)poly=WorkshopRoof.Clip(poly,planes[k],planes[j]);
                        for(int j=2;j<poly.Count;j++){
                            var p=RoofPoint(poly[0],lift);var q=RoofPoint(poly[j-1],lift);var r=RoofPoint(poly[j],lift);
                            if(Vector3.Cross(q-p,r-p).sqrMagnitude>1e-12f)Triangle(p,q,r,lead,up);
                        }
                    }
                    var baseA=backL+dir*((backR-backL).magnitude*s)+up*H;
                    var baseC=backL+dir*((backR-backL).magnitude*t)+up*H;
                    var topA=RoofPoint(At(s,0));var topC=RoofPoint(At(t,0));
                    if((topA-baseA).sqrMagnitude<1e-10f&&(topC-baseC).sqrMagnitude<1e-10f)continue;
                    if((topA-baseA).sqrMagnitude<1e-10f)Triangle(baseC,topC,baseA,trim,-n);
                    else if((topC-baseC).sqrMagnitude<1e-10f)Triangle(baseA,topA,baseC,trim,-n);
                    else Panel(baseA,baseC,topC,topA,trim,-n);
                }
            }
        }
    }
}

namespace Aftermath.BuildingWorkshop.Editor
{
    public sealed partial class WorkshopWindow
    {
        void WindowFrameControls(WindowFrameSettings f,Section section){
            EditorGUILayout.LabelField("Procedural frame & glazing bars",EditorStyles.boldLabel);
            if(section==Section.Frame){
            f.profile=(WindowFrameProfile)EditorGUILayout.EnumPopup("Frame profile",f.profile);
            if(f.profile!=WindowFrameProfile.Legacy){
                f.width=SuiteNavigation.Slider("Frame width (m)",f.width,.005f,.2f);
                f.depth=SuiteNavigation.Slider("Frame depth (m)",f.depth,.008f,.2f);
                f.bevel=SuiteNavigation.Slider("Profile size (m)",f.bevel,.001f,.06f);
                f.glassRecess=SuiteNavigation.Slider("Glass recess (m)",f.glassRecess,-.05f,.08f);
            }
            return;
            }
            f.verticalBars=EditorGUILayout.IntSlider("Vertical bars",f.verticalBars,0,8);
            f.horizontalBars=EditorGUILayout.IntSlider("Horizontal bars",f.horizontalBars,0,8);
            if(f.verticalBars+f.horizontalBars>0){
                f.barWidth=SuiteNavigation.Slider("Bar width (m)",f.barWidth,.004f,.08f);
                f.barDepth=SuiteNavigation.Slider("Bar depth (m)",f.barDepth,.005f,.08f);
                void Offset(string axis,int count,ref int index,ref float offset){
                    if(count==0)return;
                    var labels=new string[count+1];labels[0]="All bars";
                    for(int i=0;i<count;i++)labels[i+1]="Bar "+(i+1);
                    index=EditorGUILayout.Popup(axis+" offset target",Mathf.Clamp(index+1,0,count),labels)-1;
                    offset=SuiteNavigation.Slider(axis+" offset (fraction)",offset,-.45f,.45f);
                }
                Offset("Vertical",f.verticalBars,ref f.verticalBarIndex,ref f.verticalOffset);
                Offset("Horizontal",f.horizontalBars,ref f.horizontalBarIndex,ref f.horizontalOffset);
            }
        }
        void ExtensionControls(WorkshopWall w,OpeningExtension opt,WindowFrameSettings frame){
            void Slot(string label,Func<OpeningExtension,Material> read,Action<OpeningExtension,Material> write,Material fallback){
                BrowseDetailMaterial(label,read(opt),()=>w.architecturalDetail?.extension is OpeningExtension current?read(current):null,m=>{
                    if(w.architecturalDetail?.extension==null)return;
                    if(w!=styleWall)Change("Paint "+label);write(w.architecturalDetail.extension,m);
                },fallback);
            }
            if(w.kind==WallKind.Window){
                if(w!=styleWall&&draft.activeStorey!=0)return;
                string reason=w==styleWall?null:WorkshopGeometry.BayEligibility(draft,w,opt);
                bool requested=EditorGUILayout.Toggle("Bay window",opt.bay);
                if(requested!=opt.bay){
                    if(!requested||reason==null){opt.bay=requested;if(!requested){opt.twoStoreys=false;opt.integratedRoof=false;}}
                    else status=reason;
                }
                if(reason!=null)EditorGUILayout.HelpBox(reason+(opt.bay?" Preview uses a safe fallback until corrected.":""),MessageType.Warning);
                if(w.insertPrefab!=null&&GUILayout.Button("Convert to procedural window")){
                    if(EditorUtility.DisplayDialog("Convert imported window","Replace the imported model with a procedural window? Opening width, height, sill and authored frame/glazing materials are retained. Model-specific paint slots and rotation are removed.","Convert","Cancel")){
                        Change("Convert imported window");
                        w.insertPrefab=null;w.openingPaint?.Clear();w.openingRotation=Vector3.zero;
                        status="Converted to procedural window. Enable Bay window when eligible.";
                    }
                }
                if(!opt.bay)return;
                EditorGUILayout.HelpBox("Use Opening width, Sill and Opening height above. Allow one empty cell outside. Two storeys need solid walls above.",MessageType.Info);
                int centre=EditorGUILayout.IntSlider("Centre vertical bars",frame.verticalBars,0,8);
                if(centre!=frame.verticalBars){
                    if(opt.sideBars<0)opt.sideBars=frame.verticalBars;
                    frame.verticalBars=centre;
                }
                opt.sideBars=EditorGUILayout.IntSlider("Side bars (-1 links centre)",opt.sideBars,-1,8);
                opt.sillThickness=SuiteNavigation.Slider("Sill thickness (m)",opt.sillThickness,.01f,.25f);
                opt.sillProjection=SuiteNavigation.Slider("Sill projection (m)",opt.sillProjection,.01f,.3f);
                var two=opt.Copy();two.twoStoreys=true;
                string upperReason=w==styleWall?null:WorkshopGeometry.BayEligibility(draft,w,two);
                bool requestedUpper=EditorGUILayout.Toggle("Two storeys",opt.twoStoreys);
                if(requestedUpper!=opt.twoStoreys){
                    if(!requestedUpper||upperReason==null)opt.twoStoreys=requestedUpper;
                    else status=upperReason;
                }
                if(upperReason!=null&&!opt.twoStoreys)EditorGUILayout.HelpBox(upperReason,MessageType.Info);
                opt.depth=EditorGUILayout.Slider("Projection (m)",opt.depth,.18f,Mathf.Max(.18f,.99f-draft.Thickness(w)*.5f-draft.WallDetail.outwardProjection));
                opt.angle=EditorGUILayout.Slider("Side angle (°)",opt.angle,25,85);
                if(opt.twoStoreys){
                    opt.band=EditorGUILayout.Slider("Intermediate band (m)",opt.band,.25f,1.8f);
                    opt.hangingTiles=EditorGUILayout.Toggle("Hanging tiles",opt.hangingTiles);
                    if(opt.hangingTiles){
                        opt.bandSpacing=SuiteNavigation.Slider("Band course (m)",opt.bandSpacing,.08f,.6f);
                        opt.bandLip=SuiteNavigation.Slider("Band lip (m)",opt.bandLip,.003f,.06f);
                        TileControls(ref opt.bandTiles);
                    }
                    var proposed=opt.Copy();proposed.integratedRoof=true;proposed.flat=false;
                    var issue=w==styleWall?null:WorkshopGeometry.BayEligibility(draft,w,proposed);
                    bool integrated=EditorGUILayout.Toggle("Integrated with main roof",opt.integratedRoof);
                    if(integrated!=opt.integratedRoof){
                        if(!integrated||issue==null){opt.integratedRoof=integrated;if(integrated)opt.flat=false;}
                        else status=issue;
                    }
                    if(issue!=null)EditorGUILayout.HelpBox(issue,MessageType.Info);
                }else opt.integratedRoof=false;
                if(!opt.integratedRoof)opt.flat=EditorGUILayout.Toggle("Flat cap",opt.flat);
                if(!opt.flat){
                    opt.roofProfile=(BayRoofProfile)EditorGUILayout.EnumPopup("Bay roof profile",opt.roofProfile);
                    if(opt.integratedRoof){
                        opt.valleyTreatment=(BayValleyTreatment)EditorGUILayout.EnumPopup("Roof junction",opt.valleyTreatment);
                        if(opt.valleyTreatment==BayValleyTreatment.Valley)
                            opt.valleyWidth=SuiteNavigation.Slider("Valley channel width (m)",opt.valleyWidth,.04f,.3f);
                        if(opt.valleyTreatment==BayValleyTreatment.Flashing)
                            opt.flashingWidth=SuiteNavigation.Slider("Flashing width (m)",opt.flashingWidth,.04f,.3f);
                    }
                    opt.pitch=SuiteNavigation.Slider("Bay roof pitch (°)",opt.pitch,5,45);
                    RoofPartUV("Bay roof",ref opt.roofScale,ref opt.roofOffset);
                    opt.followMainRoofCourses=EditorGUILayout.Toggle("Follow Main Roof Courses",opt.followMainRoofCourses);
                    using(new EditorGUI.DisabledScope(opt.followMainRoofCourses)){
                    opt.tileCourses=EditorGUILayout.Toggle("Overlapping tile courses",opt.tileCourses);
                    if(opt.tileCourses){
                        CourseControls(ref opt.courseSpacing,ref opt.courseLip,ref opt.tiles);
                    }
                    }
                }
                Slot("Bay masonry",v=>v.masonry,(v,m)=>v.masonry=m,draft.brick);
                opt.masonryUVScale=EditorGUILayout.Vector2Field("Masonry UV tiling",opt.masonryUVScale==Vector2.zero?Vector2.one:opt.masonryUVScale);
                opt.masonryUVOffset=EditorGUILayout.Vector2Field("Masonry UV offset",opt.masonryUVOffset);
                if(opt.twoStoreys){
                    Slot("Intermediate finish",v=>v.bandFinish,(v,m)=>v.bandFinish=m,opt.masonry??draft.brick);
                    opt.bandUVScale=EditorGUILayout.Vector2Field("Band UV tiling",opt.bandUVScale==Vector2.zero?Vector2.one:opt.bandUVScale);
                    opt.bandUVOffset=EditorGUILayout.Vector2Field("Band UV offset",opt.bandUVOffset);
                }
                Slot("Bay frame",v=>v.frame,(v,m)=>v.frame=m,w.openingFrameMaterial??draft.frame);
                Slot("Bay glazing",v=>v.glass,(v,m)=>v.glass=m,w.openingInsertMaterial??draft.glass);
                Slot("Bay sill",v=>v.sill,(v,m)=>v.sill=m,draft.cap);
            }else{
                opt.porch=(PorchProfile)EditorGUILayout.EnumPopup("Door canopy",opt.porch);
                if(opt.porch==PorchProfile.None)return;
                opt.width=EditorGUILayout.Slider("Cover width (m)",opt.width,.7f,4);
                opt.depth=EditorGUILayout.Slider("Cover depth (m)",opt.depth,.2f,1.6f);
                opt.offset=EditorGUILayout.Slider("Above opening (m)",opt.offset,.04f,.65f);
                if(opt.porch==PorchProfile.MonoPitch||opt.porch==PorchProfile.Gabled){
                    opt.pitch=EditorGUILayout.Slider("Cover pitch (°)",opt.pitch,5,45);
                    opt.tileCourses=EditorGUILayout.Toggle("Overlapping tile courses",opt.tileCourses);
                    if(opt.tileCourses){
                        opt.courseSpacing=EditorGUILayout.Slider("Course spacing (m)",opt.courseSpacing,.15f,.6f);
                        opt.courseLip=EditorGUILayout.Slider("Course lip (m)",opt.courseLip,.005f,.06f);
                    }
                }
                if(opt.porch!=PorchProfile.Bracketed)opt.brackets=EditorGUILayout.Toggle("Brackets",opt.brackets);
                if(opt.brackets||opt.porch==PorchProfile.Bracketed)opt.brace=(CanopyBrace)EditorGUILayout.EnumPopup("Bracket profile",opt.brace);
                Slot("Fascia",v=>v.fascia,(v,m)=>v.fascia=m,draft.cap);
                if(opt.brackets||opt.porch==PorchProfile.Bracketed)Slot("Brackets",v=>v.support,(v,m)=>v.support=m,opt.fascia??draft.cap);
            }
            Slot("Cover roof",v=>v.roof,(v,m)=>v.roof=m,draft.roofMaterial);
            if(!opt.bay||!opt.integratedRoof||opt.valleyTreatment!=BayValleyTreatment.None)
                Slot(opt.bay&&opt.integratedRoof?"Bay junction metal":"Abutment flashing",v=>v.flashing,(v,m)=>v.flashing=m,draft.RoofDetail.flashingMaterial??draft.cap);
        }

        void StackControls(WorkshopRoofSection section,WorkshopRoofDetail detail,WorkshopRoofType type){
            if(type==WorkshopRoofType.None)return;
            if(detail.gutter&&detail.downpipes){
                EditorGUILayout.HelpBox("Pipe offsets follow generated gutter runs in order. Zero restores the original outlet.",MessageType.None);
                for(int i=0;i<detail.pipeOffsets.Count;i++)
                    detail.pipeOffsets[i]=EditorGUILayout.Slider("Pipe "+(i+1)+" offset (m)",detail.pipeOffsets[i],-.15f,Mathf.Max(draft.width,draft.depth));
                if(GUILayout.Button("Add next pipe offset")){detail.pipeOffsets.Add(0);GUI.changed=true;}
            }
            var cells=WorkshopRoof.AvailableCells(draft,draft.activeStorey,section==null);
            if(section!=null){
                var coverage=WorkshopRoof.EffectiveSectionRect(draft,draft.activeStorey,section);
                cells.RemoveWhere(cell=>!coverage.Contains(cell));
            }
            var areas=WorkshopRoof.Rectangles(cells,draft.width,draft.depth);
            for(int i=0;i<detail.stacks.Count;i++){
                int index=i;var stack=detail.stacks[i];
                EditorGUILayout.LabelField("Chimney "+(i+1),EditorStyles.boldLabel);
                stack.center=EditorGUILayout.Vector2Field("Plot position (m)",stack.center);
                stack.width=EditorGUILayout.Slider("Stack width",stack.width,.3f,2);
                stack.depth=EditorGUILayout.Slider("Stack depth",stack.depth,.3f,1.5f);
                stack.height=EditorGUILayout.Slider("Above roof",stack.height,.3f,3);
                stack.coping=EditorGUILayout.Slider("Coping thickness",stack.coping,.025f,.2f);
                stack.pots=EditorGUILayout.IntSlider("Pots",stack.pots,0,6);
                RoofPartUV("Brick faces",ref stack.brickScale,ref stack.brickOffset);
                if(!areas.Exists(area=>WorkshopRoof.StackFits(area,stack)))
                    EditorGUILayout.HelpBox("Move the stack and flashing fully onto one roof area to generate it.",MessageType.Warning);
                RoofStack Current(){
                    var list=(section==null?draft.RoofDetail:section.detail)?.stacks;
                    return list!=null&&index<list.Count?list[index]:null;
                }
                void Slot(string label,Func<RoofStack,Material> read,Action<RoofStack,Material> write,Material inherited){
                    BrowseDetailMaterial(label,read(stack),()=>Current() is RoofStack s?read(s):null,m=>{
                        var target=Current();if(target==null)return;Change("Paint "+label);write(target,m);
                    },inherited);
                }
                Slot("Stack brick",s=>s.brick,(s,m)=>s.brick=m,draft.brick);
                Slot("Coping slab",s=>s.cap,(s,m)=>s.cap=m,draft.cap);
                Slot("Lead flashing",s=>s.lead,(s,m)=>s.lead=m,detail.flashingMaterial??draft.cap);
                Slot("Clay pots",s=>s.clay,(s,m)=>s.clay=m,draft.brick);
                if(GUILayout.Button("Remove chimney")){ClearDetailMaterialPicker();detail.stacks.RemoveAt(i);GUI.changed=true;break;}
            }
            if(GUILayout.Button("Add chimney")){
                var item=new RoofStack();
                foreach(var area in areas){
                    item.center=area.center;
                    if(WorkshopRoof.StackFits(area,item))break;
                }
                detail.stacks.Add(item);
                GUI.changed=true;
            }
        }
    }
}
