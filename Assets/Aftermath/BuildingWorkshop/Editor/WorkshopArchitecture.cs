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
        internal static List<BayRun> BayRuns(WorkshopDesign d,out string error){
            error=null;
            var result=new List<BayRun>();
            int level=d.activeStorey;
            if(level>1)return result;
            var ground=d.Snapshot(0);
            if(!ground.walls.Exists(w=>w?.kind==WallKind.Window&&w.architecturalDetail?.extension?.bay==true))return result;
            var topology=new ExteriorTopology(d,0);
            var taken=new HashSet<Vector2Int>();
            foreach(var w in ground.walls){
                var opt=w?.architecturalDetail?.extension;
                if(w==null||w.kind!=WallKind.Window||w.openingOffset!=0||opt?.bay!=true||level==1&&!opt.twoStoreys)continue;
                if(!topology.Outside(w,out var n)||w.hasShop||w.insertPrefab!=null||w.facade?.enabled==true){
                    error="Use a procedural exterior window without a shop or recessed panel for a bay.";continue;
                }
                var run=new BayRun{wall=w,normal=n};
                try{
                    d.activeStorey=0;
                    Opening(d,w,0,d.Span(w),out run.l,out run.r,out run.low,out run.high);
                    run.reach=d.Thickness(w)*.5f+Mathf.Clamp(d.WallDetail.outwardProjection,0,.3f)+opt.depth;
                }finally{d.activeStorey=level;}
                if(run.low<.06f||run.r-run.l<.55f||run.high>d.wallHeight||run.high-run.low<.2f||run.reach>.999f||opt.depth<.15f){
                    error="Bay needs a wider window, a single-level opening and up to one clear metre including wall thickness.";continue;
                }
                bool valid=true;
                int first=Mathf.FloorToInt(run.l),last=Mathf.CeilToInt(run.r);
                for(int i=first;i<last;i++){
                    var p=w.Start+(w.vertical?Vector2Int.up:Vector2Int.right)*i;
                    var cell=p+new Vector2Int(n.x<0?-1:0,n.y<0?-1:0);
                    var inside=cell-new Vector2Int((int)n.x,(int)n.y);
                    if(cell.x<0||cell.y<0||cell.x>=d.width||cell.y>=d.depth||!taken.Add(cell)||
                       d.ContainsCell(0,cell.x,cell.y)||!d.ContainsCell(0,inside.x,inside.y))valid=false;
                    if(opt.twoStoreys){
                        if(d.StoreyCount<2){valid=false;break;}
                        var upper=d.Snapshot(1);
                        var edge=upper.walls.Find(q=>q.Start==p&&q.vertical==w.vertical);
                        if(edge==null||d.Thickness(edge,1)*.5f+Mathf.Clamp(upper.wallDetail?.outwardProjection??0,0,.3f)>run.reach-.1f||!edge.exterior||edge.partyWall||edge.kind!=WallKind.Solid||edge.hasShop||
                           !d.ContainsCell(1,inside.x,inside.y)||d.ContainsCell(1,cell.x,cell.y)||
                           upper.walls.Exists(q=>q.vertical!=w.vertical&&i>first&&(q.Start==p||q.End==p)))valid=false;
                    }
                    run.cells.Add(cell);
                }
                if(opt.twoStoreys&&d.StoreyCount>=2){
                    var upper=d.Snapshot(1);
                    foreach(var other in upper.walls)if(other.kind!=WallKind.Solid&&other.openingOffset==0&&WorkshopOpenings.SameLine(w,other)){
                        try{
                            d.activeStorey=1;Opening(d,other,0,d.Span(other),out float a,out float c,out _,out _);
                            float shift=WorkshopOpenings.Along(other)-WorkshopOpenings.Along(w);
                            if(a+shift<run.r&&c+shift>run.l)valid=false;
                        }finally{d.activeStorey=level;}
                    }
                }
                if(!valid){error="Bay needs unoccupied plot cells outside and matching solid exterior walls above for two storeys.";continue;}
                result.Add(run);
            }
            return result;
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
                if(bay==null){
                    float half=Mathf.Max(opt.width,right-left+.16f)*.5f;
                    float z=head+Mathf.Max(.04f,opt.offset);
                    bool gable=opt.porch==PorchProfile.Gabled;
                    float slope=Mathf.Tan(opt.pitch*Mathf.Deg2Rad);
                    void Cover(float a,float c,float h0,float h1,float fall){
                        var p=P(a,0,h0+fall);var q=P(c,0,h1+fall);
                        var r=P(c,depth,h1);var s=P(a,depth,h0);
                        var thick=up*.075f;
                        Panel(p,q,r,s,trim,-up);
                        Panel(p+thick,q+thick,r+thick,s+thick,roof,up);
                        Panel(s,r,r+thick,s+thick,trim,n);
                        if(a<0)Panel(p,s,s+thick,p+thick,trim,-dir);
                        if(c>0)Panel(q,r,r+thick,q+thick,trim,dir);
                    }
                    if(gable){Cover(-half,0,z,z+half*slope,0);Cover(0,half,z+half*slope,z,0);}
                    else Cover(-half,half,z,z,opt.porch==PorchProfile.MonoPitch?depth*slope:0);
                    if(opt.brackets||opt.porch==PorchProfile.Bracketed)foreach(int sign in new[]{-1,1}){
                        float x=sign*(half-.04f)-.03f;
                        var a=P(x,0,z-.38f);var c=P(x,depth*.73f,z-.05f);
                        Beam(a,c,dir*.06f,up*.05f,opt.support??trim);
                        Beam(P(x,0,z-.05f),P(x,depth*.82f,z-.05f),dir*.06f,up*.05f,opt.support??trim);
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
                    var tangent=(c-a).normalized;
                    void Fill(float low,float high,Material m){
                        if(high-low>.0001f)Panel(a+up*low,c+up*low,c+up*high,a+up*high,m,outward,true);
                    }
                    Fill(0,lo,upper?opt.bandFinish??masonry:masonry);
                    Fill(hi,H,continues?opt.bandFinish??masonry:masonry);
                    Fill(lo+.045f,hi-.045f,glass);
                    foreach(var point in new[]{a,c-tangent*.045f})
                        Beam(point+up*lo,point+tangent*.045f+up*lo,outward*.035f,up*(hi-lo),frame);
                    foreach(float z in new[]{lo,hi-.045f})
                        Beam(a+up*z,c+up*z,outward*.035f,up*.045f,frame);
                    Beam(a+up*(lo-.055f),c+up*(lo-.055f),outward*.075f,up*.055f,opt.sill??trim);
                }
                FacePanel(backL,frontL,(-dir*depth+n*(h-f)).normalized);
                FacePanel(frontL,frontR,n);
                FacePanel(frontR,backR,(dir*depth+n*(h-f)).normalized);
                Panel(backL,backR,frontR,frontL,d.floor,up);
                Panel(backL,backR,backR-n*face,backL-n*face,d.floor,up);
                Panel(backL+up*H,backR+up*H,frontR+up*H,frontL+up*H,d.plaster,-up);
                if(continues)return;
                if(opt.flat){
                    Panel(backL+up*(H+.04f),backR+up*(H+.04f),frontR+up*(H+.04f),frontL+up*(H+.04f),roof,up);
                    void Rim(Vector3 a,Vector3 c,Vector3 normal)=>Panel(a+up*H,c+up*H,c+up*(H+.04f),a+up*(H+.04f),trim,normal);
                    Rim(backL,frontL,-dir);Rim(frontL,frontR,n);Rim(frontR,backR,dir);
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
                opt.bay=EditorGUILayout.Toggle("Bay window",opt.bay);
                if(!opt.bay)return;
                EditorGUILayout.HelpBox("Use Opening width, Sill and Opening height above. Allow one empty cell outside. Two storeys need solid walls above.",MessageType.Info);
                opt.twoStoreys=EditorGUILayout.Toggle("Two storeys",opt.twoStoreys);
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
                if(opt.porch==PorchProfile.MonoPitch||opt.porch==PorchProfile.Gabled)
                    opt.pitch=EditorGUILayout.Slider("Cover pitch (°)",opt.pitch,5,45);
                if(opt.porch!=PorchProfile.Bracketed)opt.brackets=EditorGUILayout.Toggle("Brackets",opt.brackets);
                Slot("Fascia",v=>v.fascia,(v,m)=>v.fascia=m,draft.cap);
                if(opt.brackets||opt.porch==PorchProfile.Bracketed)Slot("Brackets",v=>v.support,(v,m)=>v.support=m,opt.fascia??draft.cap);
            }
            Slot("Cover roof",v=>v.roof,(v,m)=>v.roof=m,draft.roofMaterial);
        }

        void StackControls(WorkshopRoofSection section,WorkshopRoofDetail detail,WorkshopRoofType type){
            if(type==WorkshopRoofType.None)return;
            if(type==WorkshopRoofType.SingleHip){
                bool ns=WorkshopRoof.RidgeRunsNorthSouth(section?.direction??draft.RoofDirection,draft.roadFrontage);
                detail.hipHigh=EditorGUILayout.Popup("Hipped end",detail.hipHigh?1:0,ns?new[]{"South","North"}:new[]{"West","East"})==1;
            }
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
