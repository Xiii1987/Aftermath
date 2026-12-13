using System;
using System.Collections.Generic;
using UnityEngine;

namespace Aftermath.Prototype
{
    // Local, deterministic spacing. No physics bodies or navigation changes.
    // Rebuilt once per simulation substep; updated immediately after each move.
    public sealed class ZombieSpacing
    {
        readonly Dictionary<Vector2Int,List<ZombieActor>> buckets=new Dictionary<Vector2Int,List<ZombieActor>>();
        readonly Stack<List<ZombieActor>> spare=new Stack<List<ZombieActor>>();
        readonly List<ZombieActor> nearby=new List<ZombieActor>(16);
        readonly Func<Vector2,Vector2,bool> walk;
        static readonly float[] Angles={30,-30,60,-60,90,-90}, Fractions={1f,.5f};
        const float Epsilon=.00001f;
        public ZombieSpacing(Func<Vector2,Vector2,bool> walkSegment){walk=walkSegment;}
        static Vector2Int Key(Vector2 p)=>new Vector2Int(Mathf.FloorToInt(p.x),Mathf.FloorToInt(p.y));
        void Add(ZombieActor z)
        {
            var key=Key(z.position);
            if(!buckets.TryGetValue(key,out var list)){
                list=spare.Count>0?spare.Pop():new List<ZombieActor>(4);buckets.Add(key,list);
            }
            list.Add(z);
        }
        public void Rebuild(List<ZombieActor> actors)
        {
            foreach(var list in buckets.Values){list.Clear();spare.Push(list);}
            buckets.Clear();
            foreach(var z in actors)Add(z);
        }
        void Relocate(ZombieActor z,Vector2 to)
        {
            var from=Key(z.position);var next=Key(to);
            if(from==next){z.position=to;return;}
            if(buckets.TryGetValue(from,out var list)){
                list.Remove(z);
                if(list.Count==0){buckets.Remove(from);spare.Push(list);}
            }
            z.position=to;Add(z);
        }
        void Gather(ZombieActor z,float range)
        {
            nearby.Clear();var p=z.position;
            var lo=Key(p-Vector2.one*range);var hi=Key(p+Vector2.one*range);
            for(int y=lo.y;y<=hi.y;y++)for(int x=lo.x;x<=hi.x;x++)
                if(buckets.TryGetValue(new Vector2Int(x,y),out var list))
                    foreach(var other in list)if(other!=z&&(other.position-p).sqrMagnitude<=range*range)nearby.Add(other);
        }
        bool Allowed(Vector2 from,Vector2 to,float spacing)
        {
            if(!walk(from,to))return false;
            float limit=spacing*spacing;
            var travel=to-from;float length=travel.sqrMagnitude;
            foreach(var other in nearby){
                var delta=other.position-from;float old=delta.sqrMagnitude;
                float t=length>1e-12f?Mathf.Clamp01(Vector2.Dot(delta,travel)/length):0;
                float closest=(delta-travel*t).sqrMagnitude;
                // Existing overlap can be relieved, but never made worse.
                // Check the entire segment to prevent two agents swapping through one another.
                if(closest+Epsilon<Mathf.Min(old,limit))return false;
            }
            return true;
        }
        float Crowding(Vector2 p,float spacing)
        {
            float result=0;
            foreach(var other in nearby)result+=Mathf.Max(0,spacing-Vector2.Distance(p,other.position));
            return result;
        }
        public void Move(ZombieActor z,Vector2 desired,float maxStep,float spacing,float strength,float radius)
        {
            if(maxStep<=0)return;
            spacing=Mathf.Clamp(spacing,.1f,2f);strength=Mathf.Clamp(strength,0,2);
            var from=z.position;var delta=Vector2.ClampMagnitude(desired-from,maxStep);
            Gather(z,Mathf.Max(spacing,radius)+maxStep);
            // First relieve any pre-existing overlap, including while idle or in melee.
            float crowd=Crowding(from,spacing);
            if(crowd> .001f&&strength>0){
                Vector2 push=Vector2.zero;
                foreach(var other in nearby){
                    Vector2 away=from-other.position;float distance=away.magnitude;
                    if(distance>=spacing)continue;
                    Vector2 dir=distance>.0001f?away/distance:(z.id<other.id?Vector2.left:Vector2.right);
                    push+=dir*(spacing-distance);
                }
                float recovery=Mathf.Min(maxStep,Mathf.Min(push.magnitude,crowd)*strength);
                if(recovery>.0001f){
                    var candidate=from+push.normalized*recovery;
                    if(Allowed(from,candidate,spacing)&&Crowding(candidate,spacing)<crowd-.0001f){Relocate(z,candidate);return;}
                }
            }
            if(delta.sqrMagnitude<1e-12f)return;
            // Keep the requested route whenever clear; only steer when blocked.
            var goal=from+delta;
            if(Allowed(from,goal,spacing)){Relocate(z,goal);return;}
            var best=from;float bestScore=0;
            foreach(float fraction in Fractions){
                foreach(float angle in Angles){
                    float a=angle*Mathf.Deg2Rad,c=Mathf.Cos(a),s=Mathf.Sin(a);
                    var move=new Vector2(delta.x*c-delta.y*s,delta.x*s+delta.y*c)*fraction;
                    float progress=Vector2.Dot(move,delta.normalized);
                    if(progress<=.00001f)continue;
                    var candidate=from+move;
                    if(!Allowed(from,candidate,spacing))continue;
                    float score=progress-.15f*move.magnitude;
                    if(score>bestScore){bestScore=score;best=candidate;}
                }
                // Queue up at a blocked doorway rather than force a path through a body.
                var shortMove=delta*fraction;
                if(Allowed(from,from+shortMove,spacing)&&shortMove.magnitude*.85f>bestScore){
                    bestScore=shortMove.magnitude*.85f;best=from+shortMove;
                }
            }
            if(bestScore>0)Relocate(z,best);
        }
        public static bool OutsideColony(Vector2 p,BuildingState colony,float radius)
        {
            if(colony==null||radius<=0)return true;
            float dx=Mathf.Max(0,Mathf.Max(colony.x-p.x,p.x-(colony.x+colony.w)));
            float dy=Mathf.Max(0,Mathf.Max(colony.y-p.y,p.y-(colony.y+colony.h)));
            return dx*dx+dy*dy>=radius*radius;
        }
        public static bool SpawnClear(Vector2 p,List<ZombieActor> actors,float spacing)
        {
            float squared=spacing*spacing;
            foreach(var z in actors)if((z.position-p).sqrMagnitude<squared)return false;
            return true;
        }
    }
}
