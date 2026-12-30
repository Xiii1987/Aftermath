using System;
using UnityEngine;
namespace Aftermath.BuildingWorkshop.Editor
{
    internal static class WorkshopOpenings
    {
        internal struct Preset {
            internal string name;internal float width,height,sill;internal int span;internal WorkshopOpeningStyle style;internal Vector3 rotation;internal float alignment;
            internal Preset(string name,float width,float height,float sill,int span=1,WorkshopOpeningStyle style=WorkshopOpeningStyle.Plain){this.name=name;this.width=width;this.height=height;this.sill=sill;this.span=span;this.style=style;rotation=Vector3.zero;alignment=0;}
        }
        internal static readonly Preset[] Windows={
            new Preset("Standard residential",.7f,1.2f,.9f),new Preset("Small bathroom",.45f,.5f,1.5f),
            new Preset("Large residential",1.6f,1.3f,.75f,2),new Preset("Shopfront",2.7f,1.9f,.25f,3),new Preset("Industrial",1.7f,1.4f,1.1f,2)};
        internal static readonly Preset[] Doors={
            new Preset("Single door",.8f,2.05f,0),new Preset("Double doors",1.65f,2.1f,0,2,WorkshopOpeningStyle.Double),new Preset("Glass shop entrance",1.6f,2.2f,0,2,WorkshopOpeningStyle.GlassDouble),
            new Preset("Garage door",2.65f,2.2f,0,3),new Preset("Roller shutter",3.65f,2.45f,0,4,WorkshopOpeningStyle.Shutter),
            new Preset("Industrial roller shutter",4.6f,4.4f,0,5,WorkshopOpeningStyle.Shutter)};
        static WorkshopWall At(WorkshopDesign d,WorkshopWall w,int offset)=>d.FindWall(w.x+(w.vertical?0:offset),w.y+(w.vertical?offset:0),w.vertical);
        static bool Junction(WorkshopDesign d,WorkshopWall w,int offset){
            int x=w.x+(w.vertical?0:offset),y=w.y+(w.vertical?offset:0);
            return w.vertical?d.FindWall(x,y,false)!=null||d.FindWall(x-1,y,false)!=null:d.FindWall(x,y,true)!=null||d.FindWall(x,y-1,true)!=null;
        }
        internal static string CanPlace(WorkshopDesign d,WorkshopWall w,int span,float width=0,float alignment=0,float head=0){
            if(w==null||w.partyWall)return "Choose a non-party wall.";
            if(span<1||span>Mathf.Max(d.width,d.depth))return "Invalid opening span.";
            if(w.kind!=WallKind.Solid||w.openingOffset!=0)return "Opening overlaps an existing door or window. Erase it first.";
            for(int i=0;i<span;i++){
                var q=At(d,w,i);
                if(q==null||q.partyWall||q.exterior!=w.exterior)return "Opening requires a continuous compatible wall run.";
                if(q.kind!=WallKind.Solid||q.openingOffset!=0)return "Opening overlaps an existing door or window. Erase it first.";
                if(i>0&&Junction(d,w,i))return "Opening cannot cross a wall junction.";
            }
            if(width>0){var error=CanPosition(d,w,span,width,alignment,head);if(error!=null)return error;}
            return null;
        }
        internal static float AvailableWidth(WorkshopDesign d,WorkshopWall w,int span){
            if(w==null)return 0;
            float Reserve(int offset,int neighborOffset){
                int x=w.x+(w.vertical?0:offset),y=w.y+(w.vertical?offset:0);
                var neighbor=At(d,w,neighborOffset);
                if(neighbor!=null)neighbor=d.OpeningLeader(neighbor);
                var a=w.vertical?d.FindWall(x,y,false):d.FindWall(x,y,true);
                var b=w.vertical?d.FindWall(x-1,y,false):d.FindWall(x,y-1,true);
                float half=d.Thickness(w)*.5f;
                if(a!=null)half=Mathf.Max(half,d.Thickness(a)*.5f);
                if(b!=null)half=Mathf.Max(half,d.Thickness(b)*.5f);
                if(neighbor!=null)half=Mathf.Max(half,d.Thickness(neighbor)*.5f);
                return a!=null||b!=null||neighbor!=null&&!Mathf.Approximately(d.Thickness(neighbor),d.Thickness(w))?half:0;
            }
            return Mathf.Max(.1f,span-2*Mathf.Max(Reserve(0,-1),Reserve(span,span)));
        }
        internal static int Along(WorkshopWall w)=>w.vertical?w.y:w.x;
        internal static bool SameLine(WorkshopWall a,WorkshopWall b)=>a.vertical==b.vertical&&(a.vertical?a.x==b.x:a.y==b.y);
        // Continuous wall bounds relative to the reserved slot. Borrowing part of
        // a neighbouring solid tile is allowed, but not crossing a junction.
        internal static void RunLimits(WorkshopDesign d,WorkshopWall w,int span,out float min,out float max){
            bool Compatible(WorkshopWall q)=>q!=null&&!q.partyWall&&q.exterior==w.exterior;
            int first=0,last=span;
            while(!Junction(d,w,first)&&Compatible(At(d,w,first-1)))first--;
            while(!Junction(d,w,last)&&Compatible(At(d,w,last)))last++;
            float Clearance(int edge,int outside){
                var q=At(d,w,outside);
                int x=w.x+(w.vertical?0:edge),y=w.y+(w.vertical?edge:0);
                var a=w.vertical?d.FindWall(x,y,false):d.FindWall(x,y,true);
                var b=w.vertical?d.FindWall(x-1,y,false):d.FindWall(x,y-1,true);
                float h=d.Thickness(w)*.5f;
                if(q!=null)h=Mathf.Max(h,d.Thickness(q)*.5f);
                if(a!=null)h=Mathf.Max(h,d.Thickness(a)*.5f);
                if(b!=null)h=Mathf.Max(h,d.Thickness(b)*.5f);
                return a!=null||b!=null||q!=null&&!Mathf.Approximately(d.Thickness(q),d.Thickness(w))?h:0;
            }
            min=first+Clearance(first,first-1);max=last-Clearance(last,last);
        }
        internal static string CanPosition(WorkshopDesign d,WorkshopWall w,int span,float width,float alignment,float head=0){
            if(w==null||float.IsNaN(alignment)||float.IsInfinity(alignment)||Mathf.Abs(alignment)>1.0001f||
               float.IsNaN(width)||float.IsInfinity(width)||width<.1f||width>span+.0001f)return "Invalid opening width or alignment.";
            RunLimits(d,w,span,out float min,out float max);
            float mid=span*.5f+alignment,l=mid-width*.5f,r=mid+width*.5f;
            if(l<min-.0001f||r>max+.0001f)return "Opening overlaps a corner, wall end or incompatible wall. Adjust alignment.";
            foreach(var other in d.walls){
                if(other==null||other==w||other.kind==WallKind.Solid||other.openingOffset>0||!SameLine(w,other))continue;
                WorkshopGeometry.Opening(d,other,0,d.Span(other),out float a,out float b,out _,out _);
                float offset=Along(other)-Along(w);
                if(l<b+offset-.0001f&&r>a+offset+.0001f)return "Opening overlaps a neighbouring door or window.";
            }
            if(head<=0)head=w.openingHeight+Mathf.Max(0,w.openingSill);
            return CheckLevels(d,w,l+Along(w),r+Along(w),head);
        }
        // Work in absolute wall coordinates. Upper cells remain ordinary solid walls.
        static string CheckLevels(WorkshopDesign d,WorkshopWall w,float left,float right,float head){
            int home=d.activeStorey;
            try{
                for(int level=0;level<home;level++){
                    d.activeStorey=level;
                    foreach(var lower in d.walls){
                        if(lower==null||lower.kind==WallKind.Solid||lower.openingOffset!=0||!SameLine(w,lower))continue;
                        WorkshopGeometry.Opening(d,lower,0,d.Span(lower),out float a,out float b,out _,out float top);
                        if(top>(home-level)*d.wallHeight+.0001f&&left<Along(lower)+b&&right>Along(lower)+a)
                            return "This space is occupied by an opening from below.";
                    }
                }
                for(int level=home+1;level<d.StoreyCount&&head>(level-home)*d.wallHeight+.0001f;level++){
                    d.activeStorey=level;
                    int first=Mathf.FloorToInt(left+.0001f),last=Mathf.CeilToInt(right-.0001f);
                    var start=At(d,w,first-Along(w));
                    for(int i=first;i<last;i++){
                        var q=At(d,w,i-Along(w));
                        if(q==null||q.partyWall||q.exterior!=w.exterior||q.kind!=WallKind.Solid||q.hasShop||
                           (i>first&&Junction(d,w,i-Along(w))))
                            return "Provide a continuous solid wall above, clear of openings, junctions and party walls.";
                    }
                    RunLimits(d,start,last-first,out float min,out float max);
                    if(left<first+min-.0001f||right>first+max+.0001f)return "Opening conflicts with an upper corner.";
                    foreach(var other in d.walls){
                        if(other==null||other.kind==WallKind.Solid||other.openingOffset!=0||!SameLine(w,other))continue;
                        WorkshopGeometry.Opening(d,other,0,d.Span(other),out float a,out float b,out _,out _);
                        if(left<Along(other)+b&&right>Along(other)+a)return "Opening overlaps a shifted upper opening.";
                    }
                }
                return null;
            }finally{d.activeStorey=home;}
        }
        internal static WorkshopWall OpeningAt(WorkshopDesign d,WorkshopWall edge,float along){
            if(edge==null)return null;
            foreach(var w in d.walls){
                if(w==null||w.kind==WallKind.Solid||w.openingOffset>0||!SameLine(edge,w))continue;
                WorkshopGeometry.Opening(d,w,0,d.Span(w),out float l,out float r,out _,out _);
                float t=along-Along(w);if(t>=l&&t<r)return w;
            }
            return null;
        }
        internal static void SetAlignment(WorkshopDesign d,WorkshopWall w,float alignment){
            for(int i=0;i<d.Span(w);i++){var q=At(d,w,i);if(q!=null)q.openingAlignment=alignment;}
        }
        internal static void Clear(WorkshopDesign d,WorkshopWall w){
            w=d.OpeningLeader(w);if(w==null)return;int span=d.Span(w);
            for(int i=0;i<span;i++){var q=At(d,w,i);if(q==null)continue;q.kind=WallKind.Solid;q.openingSpan=1;q.openingOffset=0;q.openingWidth=q.openingHeight=0;q.openingSill=-1;q.insertPrefab=null;q.openingPaint?.Clear();q.doorColours?.Clear();q.doorTints?.Clear();q.doorColourRenderer=q.doorColourSlot=-1;q.openingRotation=Vector3.zero;q.openingAlignment=0;q.openingStyle=WorkshopOpeningStyle.Plain;q.openingFrameMaterial=q.openingInsertMaterial=null;q.architecturalDetail=null;}
            if(d.IsEntrance(w))d.hasEntrance=false;
        }
        internal static WorkshopWall Apply(WorkshopDesign d,WorkshopWall w,WallKind kind,Preset p){
            var error=CanPlace(d,w,p.span,p.width,p.alignment,p.sill+p.height);if(error!=null)throw new InvalidOperationException(error);
            for(int i=0;i<p.span;i++){
                var q=At(d,w,i);q.kind=kind;q.openingOffset=i;q.openingSpan=i==0?p.span:0;q.openingWidth=p.width;q.openingHeight=p.height;q.openingSill=p.sill;q.openingStyle=p.style;q.openingRotation=p.rotation;q.openingAlignment=p.alignment;
            }
            return w;
        }
        internal static string Validate(WorkshopDesign d,bool allowInvalidBay=false){
            foreach(var w in d.walls){
                if(w.openingOffset<0||float.IsNaN(w.openingAlignment)||float.IsInfinity(w.openingAlignment)||Mathf.Abs(w.openingAlignment)>1.0001f||float.IsNaN(w.openingWidth)||float.IsInfinity(w.openingWidth)||float.IsNaN(w.openingHeight)||float.IsInfinity(w.openingHeight)||float.IsNaN(w.openingSill)||float.IsInfinity(w.openingSill))return "Invalid opening dimensions.";
                if(w.openingOffset>0){var leader=d.OpeningLeader(w);if(leader==null||leader.openingOffset!=0||d.Span(leader)<=w.openingOffset||leader.kind!=w.kind)return "Orphaned opening segment.";continue;}
                int span=d.Span(w);
                if(w.kind!=WallKind.Solid&&Mathf.Abs(w.openingAlignment)>.0001f){var error=CanPosition(d,w,span,w.openingWidth,w.openingAlignment);if(error!=null)return error;}
                if(w.kind!=WallKind.Solid&&w.openingHeight+Mathf.Max(0,w.openingSill)>d.wallHeight){
                    WorkshopGeometry.Opening(d,w,0,span,out float l,out float r,out _,out float top);
                    var conflict=CheckLevels(d,w,Along(w)+l,Along(w)+r,top);
                    if(conflict!=null)return conflict;
                }
                if(span==1)continue;
                if(w.kind==WallKind.Solid||span>Mathf.Max(d.width,d.depth)||w.partyWall)return "Invalid multi-segment opening.";
                for(int i=1;i<span;i++){var q=At(d,w,i);if(q==null||q.openingOffset!=i||q.kind!=w.kind||q.partyWall||q.exterior!=w.exterior||Junction(d,w,i))return "Opening crosses an incompatible wall or junction.";}
            }
            WorkshopGeometry.BayRuns(d,out var bayError);if(bayError!=null&&!allowInvalidBay)return bayError;
            if(d.hasEntrance){var w=d.FindWall(d.entranceX,d.entranceY,d.entranceVertical);if(w!=null&&w.openingOffset>0)return "Select the first segment of a wide door for entrance.";}
            return null;
        }
    }
}
