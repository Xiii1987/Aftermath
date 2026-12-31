using System;
using System.Collections.Generic;
using UnityEngine;

namespace Aftermath.BuildingWorkshop.Editor
{
    // Generator only. One exposed face plus a narrow painted joint, no tile backs.
    internal readonly struct TileSpan
    {
        internal readonly float left,right;
        readonly float foot,head;
        TileSpan(float l,float r,float bottom,float top){left=l;right=r;foot=bottom;head=top;}

        // Reserve B/A as a signature so imported vertex colours remain untouched.
        internal Color32 Tint(float height){
            byte value=(byte)Mathf.Clamp(Mathf.RoundToInt(128*Mathf.Lerp(foot,head,height)),0,255);
            return new Color32(value,0,173,57);
        }
        internal static IEnumerable<TileSpan> Across(WorkshopTileFinish t,int row,float min,float max){
            float width=Mathf.Clamp(t.width,.12f,.8f),shift=(row&1)*width*t.stagger;
            for(int i=Mathf.FloorToInt((min-shift)/width);;i++){
                float start=i*width+shift;
                if(start>=max)yield break;
                float end=Mathf.Min(max,(i+1)*width+shift);
                float left=Mathf.Max(min,start);
                float split=Mathf.Clamp(start+t.joint,left,end);
                // Stable in wall/roof coordinates, including pieces clipped by openings.
                uint hash=unchecked((uint)(i*73856093 ^ row*19349663));
                hash=unchecked((hash^(hash>>16))*2246822519u);
                float tint=1+((hash>>16)/32767.5f-1)*t.variation;
                float foot=tint*(1+t.highlight),head=tint*(1-t.ao);
                if(split-left>.00001f)yield return new TileSpan(left,split,foot*.53f,head*.53f);
                if(end-split>.00001f)yield return new TileSpan(split,end,foot,head);
            }
        }
    }

    internal static partial class WorkshopGeometry
    {
        internal sealed class FacadeInfo
        {
            internal WorkshopFacade settings;
            internal float left,right,bottom,top,recess,lip,spacing,sign;
            internal bool Contains(float x,float y)=>x>=left-.00001f&&x<=right+.00001f&&y>=bottom-.00001f&&y<=top+.00001f;
            internal float Depth(float half,bool panel,float y,float rowSample)
            {
                if(!panel)return half;
                float row=Mathf.Floor((rowSample-bottom)/spacing)*spacing+bottom;
                return half-recess+lip*(1-Mathf.Clamp01((y-row)/spacing));
            }
        }

        static void FinishRunLimits(WorkshopDesign d,WorkshopWall w,out float min,out float max){
            if(!w.partyWall){WorkshopOpenings.RunLimits(d,w,d.Span(w),out min,out max);return;}
            int left=0,right=d.Span(w);
            WorkshopWall At(int i)=>d.FindWall(w.x+(w.vertical?0:i),w.y+(w.vertical?i:0),w.vertical);
            while(At(left-1) is WorkshopWall a&&a.partyWall&&a.exterior)left--;
            while(At(right) is WorkshopWall b&&b.partyWall&&b.exterior)right++;
            min=left;max=right;
        }
        static bool FacadeEligible(WorkshopDesign d,WorkshopWall w,ExteriorTopology topology)
            =>w!=null&&topology.FinishOutside(w,out _)&&WorkshopShopfront.Leader(d,w)==null;

        // Leaders are the geometry units, including openings spanning multiple cells.
        internal static List<WorkshopWall> FacadeRun(WorkshopDesign d,WorkshopWall edge,ExteriorTopology topology)
        {
            var result=new List<WorkshopWall>();
            var w=d.OpeningLeader(edge);
            if(!FacadeEligible(d,w,topology))return result;
            FinishRunLimits(d,w,out float min,out float max);
            for(int i=Mathf.FloorToInt(min);i<Mathf.CeilToInt(max);i++){
                var q=d.OpeningLeader(d.FindWall(w.x+(w.vertical?0:i),w.y+(w.vertical?i:0),w.vertical));
                if(q!=null&&!result.Contains(q)&&FacadeEligible(d,q,topology))result.Add(q);
            }
            // A shopfront divides a run. Retain only the contiguous group containing w.
            int at=result.IndexOf(w);if(at<0){result.Clear();return result;}
            int first=at,last=at;
            while(first>0&&WorkshopOpenings.Along(result[first-1])+d.Span(result[first-1])==WorkshopOpenings.Along(result[first]))first--;
            while(last+1<result.Count&&WorkshopOpenings.Along(result[last])+d.Span(result[last])==WorkshopOpenings.Along(result[last+1]))last++;
            return result.GetRange(first,last-first+1);
        }

        internal static void AssignFacade(WorkshopDesign d,WorkshopWall wall,WorkshopFacade settings)
        {
            var w=d.OpeningLeader(wall);if(w==null)return;
            for(int i=0;i<d.Span(w);i++){
                var segment=d.FindWall(w.x+(w.vertical?0:i),w.y+(w.vertical?i:0),w.vertical);
                if(segment!=null)segment.facade=settings.Copy();
            }
        }

        internal static FacadeInfo FacadeFor(WorkshopDesign d,WorkshopWall w,ExteriorTopology topology)
        {
            var settings=w?.facade;
            if(settings==null||!settings.enabled||!FacadeEligible(d,w,topology)||!topology.FinishOutside(w,out var n))return null;
            var run=FacadeRun(d,w,topology);
            int at=run.IndexOf(w);if(at<0)return null;
            int first=at,last=at;
            while(first>0&&settings.Matches(run[first-1].facade))first--;
            while(last+1<run.Count&&settings.Matches(run[last+1].facade))last++;
            float origin=WorkshopOpenings.Along(w),half=d.Thickness(w)*.5f;
            FinishRunLimits(d,w,out float min,out float max);
            float start=Mathf.Max(origin+min,WorkshopOpenings.Along(run[first]));
            float end=Mathf.Min(origin+max,WorkshopOpenings.Along(run[last])+d.Span(run[last]));
            float width=end-start,H=d.wallHeight;
            if(width<.02f)return null;
            float left=start+Mathf.Clamp(settings.leftBorder,0,width*.48f);
            float right=end-Mathf.Clamp(settings.rightBorder,0,width*.48f);
            float bottom=Mathf.Clamp(settings.bottomBorder,0,H*.48f),top=H-Mathf.Clamp(settings.topBorder,0,H*.48f);
            // Existing plinths and storey bands must not hang over a recessed face.
            for(int i=first;i<=last;i++){
                var plinth=d.WallDetail.PlinthFor(run[i]);
                if(plinth.enabled)bottom=Mathf.Max(bottom,plinth.Top);
            }
            if(d.WallDetail.stringCourse&&d.activeStorey+1<d.StoreyCount)
                top=Mathf.Min(top,H-Mathf.Clamp(d.WallDetail.courseHeight,.03f,H*.25f));
            if(right-left<.005f||top-bottom<.005f)return null;
            float recess=Mathf.Clamp(settings.recess,0,Mathf.Max(0,half-.015f));
            float lip=settings.courses?Mathf.Clamp(settings.courseLip,0,Mathf.Min(.06f,Mathf.Max(0,recess-.001f))):0;
            return new FacadeInfo{settings=settings,left=left,right=right,bottom=bottom,top=top,recess=recess,
                lip=lip,spacing=Mathf.Clamp(settings.courseSpacing,.08f,.6f),sign=Vector3.Dot(n,Normal(w))>0?1:-1};
        }

        static float OpeningFacadeInset(WorkshopWall w,FacadeInfo f,float l,float r,float low,float high,float half,float depth)
        {
            float origin=WorkshopOpenings.Along(w);
            if(f==null||!f.Contains(origin+l,low)||!f.Contains(origin+r,high))return 0;
            // Keep the existing interior clearance; larger custom frames are still
            // fitted by their authored depth, not scaled or moved through the wall.
            return -f.sign*Mathf.Min(f.recess-f.lip,Mathf.Max(0,half-depth-.002f));
        }

        // Cross-sections of the junction core in the two outward normal axes.
        // Cut the core itself, including its horizontal ledges at course changes.
        static bool CladCorner(Builder b,WorkshopDesign d,Vector2Int point,WorkshopWall a,WorkshopWall c,
            ExteriorTopology topology,float h,float height,Material cap){
            if(a.vertical==c.vertical||!topology.FinishOutside(a,out var x)||!topology.FinishOutside(c,out var y))return false;
            var fa=FacadeFor(d,a,topology);var fc=FacadeFor(d,c,topology);
            bool Meets(WorkshopWall wall,FacadeInfo panel){
                if(panel==null)return false;
                float s=wall.vertical?point.y:point.x;
                // Run limits are on the wall centreline, while strips stop at
                // the junction's trim distance. Test coverage at that cut.
                return wall.Start==point?panel.settings.leftBorder==0&&panel.left<=s+h+.0001f&&panel.right>=s+h-.0001f:
                    panel.settings.rightBorder==0&&panel.right>=s-h-.0001f&&panel.left<=s-h+.0001f;
            }
            if(!Meets(a,fa)||!Meets(c,fc))return false;
            var origin=new Vector3(point.x,point.y,0);
            bool convex=Vector3.Dot(Direction(a)*(a.Start==point?1:-1),y)<0;
            float from=convex?-h:h;
            float ha=d.Thickness(a)*.5f,hc=d.Thickness(c)*.5f;
            var cuts=new SortedSet<float>{0,height};
            foreach(var f in new[]{fa,fc}){
                cuts.Add(f.bottom);cuts.Add(f.top);
                if(f.settings.courses)for(int i=1;f.bottom+i*f.spacing<f.top-.00001f;i++)cuts.Add(f.bottom+i*f.spacing);
            }
            Vector3 Q(float u,float v,float z)=>origin+x*u+y*v+Vector3.back*z;
            void Ledge(float l,float r,float bottom,float top,float z,Vector3 normal){
                if(Mathf.Abs(l-r)<.00001f||Mathf.Abs(bottom-top)<.00001f)return;
                b.Quad(Q(l,bottom,z),Q(r,bottom,z),Q(r,top,z),Q(l,top,z),normal,cap,P(a,WallFace.A,true),HorizontalUV);
            }
            float lastX=convex?from:ha,lastY=convex?from:hc,lo=0;
            foreach(float hi in cuts){
                if(hi<=lo)continue;
                float mid=(lo+hi)*.5f;
                bool Active(FacadeInfo f)=>mid>=f.bottom&&mid<=f.top;
                float X(float z)=>fa.Depth(ha,Active(fa),z,mid);
                float Y(float z)=>fc.Depth(hc,Active(fc),z,mid);
                void Side(WorkshopWall wall,FacadeInfo f,Vector3 n,Vector3 p,Vector3 q,Vector3 r,Vector3 s){
                    var face=f.sign>0?WallFace.A:WallFace.B;
                    var mat=Face(d,wall,face);
                    var pick=Active(f)?new Pick{wall=wall,face=face,surface=Surface.Facade}:P(wall,face);
                    if(Active(f))mat=f.settings.material??mat;
                    if((q-p).sqrMagnitude+(r-s).sqrMagnitude<1e-12f)return;
                    b.Quad(p,q,r,s,(n*(hi-lo)+Vector3.back*Vector3.Dot(p-s,n)).normalized,mat,pick,v=>WallUV(wall,v));
                }
                Side(a,fa,x,Q(X(lo),from,lo),Q(X(lo),Y(lo),lo),Q(X(hi),Y(hi),hi),Q(X(hi),from,hi));
                Side(c,fc,y,Q(from,Y(lo),lo),Q(X(lo),Y(lo),lo),Q(X(hi),Y(hi),hi),Q(from,Y(hi),hi));
                float bridge=X(lo)>lastX?Mathf.Min(lastY,Y(lo)):Mathf.Max(lastY,Y(lo));
                if(!convex)bridge=X(lo)>lastX?Mathf.Max(lastY,Y(lo)):Mathf.Min(lastY,Y(lo));
                if(convex||lo>0)Ledge(lastX,X(lo),from,bridge,lo,X(lo)>lastX?Vector3.forward:Vector3.back);
                if(convex||lo>0)Ledge(from,bridge==lastY?X(lo):lastX,lastY,Y(lo),lo,Y(lo)>lastY?Vector3.forward:Vector3.back);
                lastX=X(hi);lastY=Y(hi);lo=hi;
            }
            if(convex)Ledge(from,lastX,from,lastY,height,Vector3.back);
            if(!convex){
                float x0=fa.bottom>0?ha:fa.Depth(ha,true,0,0),y0=fc.bottom>0?hc:fc.Depth(hc,true,0,0);
                Ledge(-h,x0,-h,h,0,Vector3.forward);Ledge(x0,h,-h,y0,0,Vector3.forward);
                Ledge(-h,lastX,-h,h,height,Vector3.back);Ledge(lastX,h,-h,lastY,height,Vector3.back);
                foreach(var wall in new[]{a,c}){
                    var n=wall==a?-x:-y;var tangent=wall==a?y:x;
                    var face=Vector3.Dot(n,Normal(wall))>0?WallFace.A:WallFace.B;
                    var p=origin+n*(wall==a?ha:hc)-tangent*h;var q=p+tangent*(2*h);
                    b.Quad(p,q,q+Vector3.back*height,p+Vector3.back*height,n,Face(d,wall,face),P(wall,face),v=>WallUV(wall,v));
                }
            }
            return true;
        }
        static void BuildFacadeStrip(Builder b,WorkshopWall w,float start,float end,float half,float H,
            Material a,Material other,Material cap,bool openStart,bool openEnd,bool straightStart,bool straightEnd,
            List<(float l,float r,float low,float high)> holes,FacadeInfo f,bool outsideOnly=false,List<BayRun> bays=null)
        {
            if(end-start<.0001f)return;
            float origin=WorkshopOpenings.Along(w);
            var xs=new SortedSet<float>{start,end};
            var zs=new SortedSet<float>{0,H};
            void Cut(SortedSet<float> set,float value,float lo,float hi){if(value>lo+.00001f&&value<hi-.00001f)set.Add(value);}
            Cut(xs,f.left-origin,start,end);Cut(xs,f.right-origin,start,end);
            Cut(zs,f.bottom,0,H);Cut(zs,f.top,0,H);
            if(f.settings.courses)for(int i=1;f.bottom+i*f.spacing<f.top-.00001f;i++)Cut(zs,f.bottom+i*f.spacing,0,H);
            if(holes!=null)foreach(var h in holes){
                if(h.r<origin+start-.0001f||h.l>origin+end+.0001f)continue;
                Cut(xs,h.l-origin,start,end);Cut(xs,h.r-origin,start,end);
                Cut(zs,h.low,0,H);Cut(zs,h.high,0,H);
            }
            var x=new List<float>(xs);var z=new List<float>(zs);
            bool Solid(float t,float y){
                if(y<0||y>H)return false;
                if(holes!=null)foreach(var h in holes)if(origin+t>h.l&&origin+t<h.r&&y>h.low&&y<h.high)return false;
                return true;
            }
            var face=f.sign>0?WallFace.A:WallFace.B;
            var inside=face==WallFace.A?WallFace.B:WallFace.A;
            var outerMat=f.sign>0?a:other;var innerMat=f.sign>0?other:a;
            var n=Normal(w)*f.sign;var dir=Direction(w);var up=Vector3.back;
            var panelPick=new Pick{wall=w,face=face,surface=Surface.Facade};
            var capPick=P(w,face,true);
            Vector3 At(float t,float depth,float y)=>Point(w,t,depth*f.sign,y);
            Vector2 UV(Vector3 p)=>WallUV(w,p);
            Vector2 RevealUV(Vector3 p){
                var scale=w.uvScale==Vector2.zero?Vector2.one:w.uvScale;
                return Vector2.Scale(new Vector2(Vector3.Dot(p,Direction(w))+Vector3.Dot(p-Point(w,0,0,0),n),-p.z/WorkshopDesign.StandardStoreyHeight),scale)+w.uvOffset;
            }
            bool Panel(float t,float y)=>f.Contains(origin+t,y);
            for(int ix=0;ix<x.Count-1;ix++)for(int iz=0;iz<z.Count-1;iz++){
                float l=x[ix],r=x[ix+1],lo=z[iz],hi=z[iz+1],mid=(l+r)*.5f,row=(lo+hi)*.5f;
                if(!Solid(mid,row))continue;
                bool panel=Panel(mid,row);
                float p0=f.Depth(half,panel,lo,row),p1=f.Depth(half,panel,hi,row);
                if(panel&&f.settings.courses&&f.settings.style==WorkshopFacadeStyle.TileHanging){
                    int course=Mathf.FloorToInt((row-f.bottom)/f.spacing);
                    float baseY=f.bottom+course*f.spacing;
                    foreach(var tile in TileSpan.Across(f.settings.tiles,course,origin+l,origin+r)){
                        float x0=tile.left-origin,x1=tile.right-origin;
                        b.Quad(At(x0,p0,lo),At(x1,p0,lo),At(x1,p1,hi),At(x0,p1,hi),
                            (n*(hi-lo)+up*(p0-p1)).normalized,f.settings.material??outerMat,panelPick,UV,
                            shade:p=>tile.Tint((-p.z-baseY)/f.spacing));
                    }
                }else b.Quad(At(l,p0,lo),At(r,p0,lo),At(r,p1,hi),At(l,p1,hi),
                    (n*(hi-lo)+up*(p0-p1)).normalized,panel?f.settings.material??outerMat:outerMat,panel?panelPick:P(w,face),UV);
                if(!outsideOnly)b.Quad(At(l,-half,lo),At(r,-half,lo),At(r,-half,hi),At(l,-half,hi),-n,innerMat,P(w,inside),UV);
                void Side(bool leftSide){
                    float t=leftSide?l:r;int next=ix+(leftSide?-1:1);
                    bool edge=next<0||next>=x.Count-1;
                    if(edge&&!(leftSide?openStart||straightStart:openEnd||straightEnd))return;
                    float neighbor=edge?t+(leftSide?-.00005f:.00005f):(x[next]+x[next+1])*.5f;
                    bool solid=!(edge&&(leftSide?openStart:openEnd))&&Solid(neighbor,row);
                    // Matching panels meet at the same depth across straight joins.
                    float q0=solid?f.Depth(half,Panel(neighbor,row),lo,row):-half;
                    float q1=solid?f.Depth(half,Panel(neighbor,row),hi,row):-half;
                    if(p0<=q0+.00001f&&p1<=q1+.00001f)return;
                    if(!solid&&(!edge||!(leftSide?openStart:openEnd))){
                        var normal=dir*(leftSide?-1:1);
                        // A cut through a recessed finish has a deeper jamb than a normal opening.
                        bool bayEdge=bays!=null&&bays.Exists(run=>WorkshopOpenings.SameLine(w,run.wall)&&
                            Mathf.Abs(origin+t-WorkshopOpenings.Along(run.wall)-(leftSide?run.r:run.l))<.0001f);
                        var reveal=panel?f.settings.material??outerMat:outerMat;
                        if(bayEdge&&(p0<half||p1<half)){
                            // Split at the real course depths. The outer leg meets the bay's rear edge.
                            b.Quad(At(t,p0,lo),At(t,half,lo),At(t,half,hi),At(t,p1,hi),-normal,reveal,capPick,RevealUV);
                            b.Quad(At(t,p0,lo),At(t,half,lo),At(t,half,hi),At(t,p1,hi),normal,innerMat,capPick,RevealUV);
                        }
                        b.Quad(At(t,0,lo),At(t,p0,lo),At(t,p1,hi),At(t,0,hi),normal,reveal,capPick,RevealUV);
                        b.Quad(At(t,-half,lo),At(t,0,lo),At(t,0,hi),At(t,-half,hi),normal,innerMat,capPick,RevealUV);
                    }else b.Quad(At(t,q0,lo),At(t,p0,lo),At(t,p1,hi),At(t,q1,hi),
                        dir*(leftSide?-1:1),solid?outerMat:cap,capPick,RevealUV);
                }
                void Ledge(bool topSide){
                    float y=topSide?hi:lo;int next=iz+(topSide?1:-1);
                    bool edge=next<0||next>=z.Count-1;
                    if(edge&&outsideOnly)return;
                    float neighbor=edge?y+(topSide?.00005f:-.00005f):(z[next]+z[next+1])*.5f;
                    bool solid=!edge&&Solid(mid,neighbor);
                    float near=topSide?p1:p0,far=solid?f.Depth(half,Panel(mid,neighbor),y,neighbor):-half;
                    if(near<=far+.00001f)return;
                    if(!solid&&!edge){
                        Vector2 SillUV(Vector3 p)=>Vector2.Scale(new Vector2(Vector3.Dot(p,dir),(y+Vector3.Dot(p-At(0,0,y),n))/WorkshopDesign.StandardStoreyHeight),w.uvScale==Vector2.zero?Vector2.one:w.uvScale)+w.uvOffset;
                        var normal=topSide?up:-up;
                        b.Quad(At(l,0,y),At(r,0,y),At(r,near,y),At(l,near,y),normal,panel?f.settings.material??outerMat:outerMat,capPick,SillUV);
                        b.Quad(At(l,-half,y),At(r,-half,y),At(r,0,y),At(l,0,y),normal,innerMat,capPick,SillUV);
                    }else b.Quad(At(l,far,y),At(r,far,y),At(r,near,y),At(l,near,y),
                        topSide?up:-up,solid?(panel&&Panel(mid,neighbor)?f.settings.material??outerMat:outerMat):cap,capPick,HorizontalUV);
                }
                Side(true);Side(false);Ledge(false);Ledge(true);
            }
        }
    }
}
