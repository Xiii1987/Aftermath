using System;
using UnityEngine;
namespace Aftermath.BuildingWorkshop.Editor
{
    internal static class WorkshopOpenings
    {
        internal struct Preset {
            internal string name;internal float width,height,sill;internal int span;internal WorkshopOpeningStyle style;internal Vector3 rotation;
            internal Preset(string name,float width,float height,float sill,int span=1,WorkshopOpeningStyle style=WorkshopOpeningStyle.Plain){this.name=name;this.width=width;this.height=height;this.sill=sill;this.span=span;this.style=style;rotation=Vector3.zero;}
        }
        internal static readonly Preset[] Windows={
            new Preset("Standard residential",.7f,1.2f,.9f),new Preset("Small bathroom",.45f,.5f,1.5f),
            new Preset("Large residential",1.6f,1.3f,.75f,2),new Preset("Shopfront",2.7f,1.9f,.25f,3),new Preset("Industrial",1.7f,1.4f,1.1f,2)};
        internal static readonly Preset[] Doors={
            new Preset("Single door",.8f,2.05f,0),new Preset("Double doors",1.65f,2.1f,0,2,WorkshopOpeningStyle.Double),new Preset("Glass shop entrance",1.6f,2.2f,0,2,WorkshopOpeningStyle.GlassDouble),
            new Preset("Garage door",2.65f,2.2f,0,3),new Preset("Roller shutter",3.65f,3f,0,4,WorkshopOpeningStyle.Shutter)};
        static WorkshopWall At(WorkshopDesign d,WorkshopWall w,int offset)=>d.FindWall(w.x+(w.vertical?0:offset),w.y+(w.vertical?offset:0),w.vertical);
        static bool Junction(WorkshopDesign d,WorkshopWall w,int offset){
            int x=w.x+(w.vertical?0:offset),y=w.y+(w.vertical?offset:0);
            return w.vertical?d.FindWall(x,y,false)!=null||d.FindWall(x-1,y,false)!=null:d.FindWall(x,y,true)!=null||d.FindWall(x,y-1,true)!=null;
        }
        internal static string CanPlace(WorkshopDesign d,WorkshopWall w,int span,float width=0){
            if(w==null||w.partyWall)return "Choose a non-party wall.";
            if(span<1||span>Mathf.Max(d.width,d.depth))return "Invalid opening span.";
            if(w.kind!=WallKind.Solid||w.openingOffset!=0)return "Opening overlaps an existing door or window. Erase it first.";
            for(int i=0;i<span;i++){
                var q=At(d,w,i);
                if(q==null||q.partyWall||q.exterior!=w.exterior)return "Opening requires a continuous compatible wall run.";
                if(q.kind!=WallKind.Solid||q.openingOffset!=0)return "Opening overlaps an existing door or window. Erase it first.";
                if(i>0&&Junction(d,w,i))return "Opening cannot cross a wall junction.";
            }
            if(width>0&&width>AvailableWidth(d,w,span)+.0001f)return "Opening is too wide for a corner, junction or change in wall thickness.";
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
        internal static void Clear(WorkshopDesign d,WorkshopWall w){
            w=d.OpeningLeader(w);if(w==null)return;int span=d.Span(w);
            for(int i=0;i<span;i++){var q=At(d,w,i);if(q==null)continue;q.kind=WallKind.Solid;q.openingSpan=1;q.openingOffset=0;q.openingWidth=q.openingHeight=0;q.openingSill=-1;q.insertPrefab=null;q.openingRotation=Vector3.zero;q.openingStyle=WorkshopOpeningStyle.Plain;q.openingFrameMaterial=q.openingInsertMaterial=null;}
            if(d.IsEntrance(w))d.hasEntrance=false;
        }
        internal static WorkshopWall Apply(WorkshopDesign d,WorkshopWall w,WallKind kind,Preset p){
            var error=CanPlace(d,w,p.span,p.width);if(error!=null)throw new InvalidOperationException(error);
            for(int i=0;i<p.span;i++){
                var q=At(d,w,i);q.kind=kind;q.openingOffset=i;q.openingSpan=i==0?p.span:0;q.openingWidth=p.width;q.openingHeight=p.height;q.openingSill=p.sill;q.openingStyle=p.style;q.openingRotation=p.rotation;
            }
            return w;
        }
        internal static string Validate(WorkshopDesign d){
            foreach(var w in d.walls){
                if(w.openingOffset<0||float.IsNaN(w.openingWidth)||float.IsInfinity(w.openingWidth)||float.IsNaN(w.openingHeight)||float.IsInfinity(w.openingHeight)||float.IsNaN(w.openingSill)||float.IsInfinity(w.openingSill))return "Invalid opening dimensions.";
                if(w.openingOffset>0){var leader=d.OpeningLeader(w);if(leader==null||leader.openingOffset!=0||d.Span(leader)<=w.openingOffset||leader.kind!=w.kind)return "Orphaned opening segment.";continue;}
                int span=d.Span(w);if(span==1)continue;
                if(w.kind==WallKind.Solid||span>Mathf.Max(d.width,d.depth)||w.partyWall)return "Invalid multi-segment opening.";
                for(int i=1;i<span;i++){var q=At(d,w,i);if(q==null||q.openingOffset!=i||q.kind!=w.kind||q.partyWall||q.exterior!=w.exterior||Junction(d,w,i))return "Opening crosses an incompatible wall or junction.";}
            }
            if(d.hasEntrance){var w=d.FindWall(d.entranceX,d.entranceY,d.entranceVertical);if(w!=null&&w.openingOffset>0)return "Select the first segment of a wide door for entrance.";}
            return null;
        }
    }
}
