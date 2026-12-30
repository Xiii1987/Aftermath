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
                if(!topology.Outside(w,out var n)||w.hasShop||w.facade?.enabled==true){
                    Reject(w,"Use an exterior non-party wall without a shop or recessed panel.");continue;
                }
                if(float.IsNaN(opt.depth)||float.IsInfinity(opt.depth)||float.IsNaN(opt.angle)||float.IsInfinity(opt.angle)||opt.angle<25||opt.angle>85||float.IsNaN(opt.band)||float.IsInfinity(opt.band)){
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
                if(!runs.Exists(r=>r.wall==w))return reason??"Bay cannot be built here.";
                foreach(var prior in existing)if(prior.wall!=w&&!runs.Exists(r=>r.wall==prior.wall))
                    return "Bay would occupy the exterior cells of another valid bay.";
                return null;
            }finally{w.architecturalDetail=saved;}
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
                    a+=lift;c+=lift;
                    Panel(a,c,c+up*.12f,a+up*.12f,lead,n);
                    Panel(a,c,c+down,a+down,lead,up);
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
                        Beam(a,c,dir*.06f,up*.05f,opt.support??trim);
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
                void FacePanel(Vector3 a,Vector3 c,Vector3 outward){
                    void Fill(float low,float high,Material m){
                        if(high-low>.0001f)Panel(a+up*low,c+up*low,c+up*high,a+up*high,m,outward,true);
                    }
                    Fill(0,lo,upper?opt.bandFinish??masonry:masonry);
                    Fill(hi,H,continues?opt.bandFinish??masonry:masonry);
                    Fill(lo+.045f,hi-.045f,glass);
                }
                var contour=new[]{backL,frontL,frontR,backR};
                var normals=new[]{(-dir*depth+n*(h-f)).normalized,n,(dir*depth+n*(h-f)).normalized};
                for(int i=0;i<3;i++)FacePanel(contour[i],contour[i+1],normals[i]);
                // Continuous open contour. Offset the shared joints by the
                // intersection of the adjacent parallel lines, not two caps.
                void MitredBand(float z,float height,float projection,Material material,bool posts=false){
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
                            b.Quad(a,c,e,g,-up,material,pick,SurfaceUV);
                            b.Quad(a+rise,c+rise,e+rise,g+rise,up,material,pick,SurfaceUV);
                            b.Quad(g,e,e+rise,g+rise,normals[i],material,pick,FaceUV);
                            b.Quad(a,c,c+rise,a+rise,-normals[i],material,pick,FaceUV);
                            if(capFirst)Panel(a,g,g+rise,a+rise,material,-tangent);
                            if(capLast)Panel(c,e,e+rise,c+rise,material,tangent);
                        }
                        if(posts){
                            float t=Mathf.Min(.045f/length,.45f);
                            Span(0,t,i==0,true);Span(1-t,1,true,i==2);
                        }else Span(0,1,i==0,i==2);
                        station+=length;
                    }
                }
                foreach(float z in new[]{lo,hi-.045f})MitredBand(z,.045f,.035f,frame);
                if(hi-lo>.09f)MitredBand(lo+.045f,hi-lo-.09f,.035f,frame,true);
                MitredBand(lo-.055f,.055f,.075f,opt.sill??trim);
                Panel(backL,backR,frontR,frontL,d.floor,up);
                Panel(backL,backR,backR-n*face,backL-n*face,d.floor,up);
                Panel(backL+up*H,backR+up*H,frontR+up*H,frontL+up*H,d.plaster,-up);
                if(continues)return;
                if(opt.flat){
                    Panel(backL+up*(H+.04f),backR+up*(H+.04f),frontR+up*(H+.04f),frontL+up*(H+.04f),roof,up);
                    void Rim(Vector3 a,Vector3 c,Vector3 normal)=>Panel(a+up*H,c+up*H,c+up*(H+.04f),a+up*(H+.04f),trim,normal);
                    Rim(backL,frontL,-dir);Rim(frontL,frontR,n);Rim(frontR,backR,dir);
                    Flash(backL+up*(H+.04f),backR+up*(H+.04f),n*Mathf.Min(.12f,depth));
                    return;
                }
                float rise=Mathf.Min(.28f,depth*.32f);
                var ridgeL=P(-f,0,H+rise);var ridgeR=P(f,0,H+rise);
                Panel(backL+up*H,backR+up*H,ridgeR,ridgeL,trim,-n);
                Panel(frontL+up*H,frontR+up*H,ridgeR,ridgeL,roof,up);
                // Split triangular hips at the midpoint of the long edge.
                void Hip(Vector3 a,Vector3 c,Vector3 peak){
                    a+=up*H;c+=up*H;
                    var middle=(a+c)*.5f;
                    Panel(middle,c,peak,a,roof,up);
                }
                Hip(backL,frontL,ridgeL);Hip(frontR,backR,ridgeR);
                // Follow the actual three roof planes at the wall, including
                // the taper on each hip. Inset stations rather than extruding
                // the side apron outside the bay contour.
                float amount=Mathf.Min(.12f,depth)/depth;
                var rear=new[]{backL+up*H,ridgeL,ridgeR,backR+up*H};
                var apron=new[]{Vector3.Lerp(rear[0],frontL+up*H,amount),Vector3.Lerp(ridgeL,frontL+up*H,amount),
                    Vector3.Lerp(ridgeR,frontR+up*H,amount),Vector3.Lerp(rear[3],frontR+up*H,amount)};
                for(int i=0;i<3;i++){
                    var a=rear[i]+up*.004f;var c=rear[i+1]+up*.004f;
                    Panel(a,c,c+up*.12f,a+up*.12f,lead,n);
                    Panel(a,c,apron[i+1]+up*.004f,apron[i]+up*.004f,lead,up);
                }
            }
        }
    }
}

namespace Aftermath.BuildingWorkshop.Editor
{
    public sealed partial class WorkshopWindow
    {
        void ExtensionControls(WorkshopWall w,OpeningExtension opt){
            void Slot(string label,Func<OpeningExtension,Material> read,Action<OpeningExtension,Material> write,Material fallback){
                BrowseDetailMaterial(label,read(opt),()=>w.architecturalDetail?.extension is OpeningExtension current?read(current):null,m=>{
                    if(w.architecturalDetail?.extension==null)return;
                    Change("Paint "+label);write(w.architecturalDetail.extension,m);
                },fallback);
            }
            if(w.kind==WallKind.Window){
                if(draft.activeStorey!=0)return;
                string reason=WorkshopGeometry.BayEligibility(draft,w,opt);
                bool requested=EditorGUILayout.Toggle("Bay window",opt.bay);
                if(requested!=opt.bay){
                    if(!requested||reason==null){opt.bay=requested;if(!requested)opt.twoStoreys=false;}
                    else status=reason;
                }
                if(reason!=null)EditorGUILayout.HelpBox(reason+(opt.bay?" Ordinary window shown until corrected.":""),MessageType.Warning);
                if(w.insertPrefab!=null&&GUILayout.Button("Convert to procedural window")){
                    if(EditorUtility.DisplayDialog("Convert imported window","Replace the imported model with a procedural window? Opening width, height, sill and authored frame/glazing materials are retained. Model-specific paint slots and rotation are removed.","Convert","Cancel")){
                        Change("Convert imported window");
                        w.insertPrefab=null;w.openingPaint?.Clear();w.openingRotation=Vector3.zero;
                        status="Converted to procedural window. Enable Bay window when eligible.";
                    }
                }
                if(!opt.bay)return;
                EditorGUILayout.HelpBox("Use Opening width, Sill and Opening height above. Allow one empty cell outside. Two storeys need solid walls above.",MessageType.Info);
                var two=opt.Copy();two.twoStoreys=true;
                string upperReason=WorkshopGeometry.BayEligibility(draft,w,two);
                bool requestedUpper=EditorGUILayout.Toggle("Two storeys",opt.twoStoreys);
                if(requestedUpper!=opt.twoStoreys){
                    if(!requestedUpper||upperReason==null)opt.twoStoreys=requestedUpper;
                    else status=upperReason;
                }
                if(upperReason!=null&&!opt.twoStoreys)EditorGUILayout.HelpBox(upperReason,MessageType.Info);
                opt.depth=EditorGUILayout.Slider("Projection (m)",opt.depth,.18f,Mathf.Max(.18f,.99f-draft.Thickness(w)*.5f-draft.WallDetail.outwardProjection));
                opt.angle=EditorGUILayout.Slider("Side angle (°)",opt.angle,25,85);
                if(opt.twoStoreys)opt.band=EditorGUILayout.Slider("Intermediate band (m)",opt.band,.25f,1.8f);
                opt.flat=EditorGUILayout.Toggle("Flat cap",opt.flat);
                Slot("Bay masonry",v=>v.masonry,(v,m)=>v.masonry=m,draft.brick);
                if(opt.twoStoreys)Slot("Intermediate finish",v=>v.bandFinish,(v,m)=>v.bandFinish=m,opt.masonry??draft.brick);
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
                Slot("Fascia",v=>v.fascia,(v,m)=>v.fascia=m,draft.cap);
                if(opt.brackets||opt.porch==PorchProfile.Bracketed)Slot("Brackets",v=>v.support,(v,m)=>v.support=m,opt.fascia??draft.cap);
            }
            Slot("Cover roof",v=>v.roof,(v,m)=>v.roof=m,draft.roofMaterial);
            Slot("Abutment flashing",v=>v.flashing,(v,m)=>v.flashing=m,draft.RoofDetail.flashingMaterial??draft.cap);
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
