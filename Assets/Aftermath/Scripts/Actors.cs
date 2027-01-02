using System;
using System.Collections.Generic;
using UnityEngine;
namespace Aftermath.Prototype
{
    public enum Activity { Idle, Move, Scavenge, Return, Eat, Drink, Rest, Flee, Dead, Fight }
    public enum SurvivorGender { Unspecified=0, Male=1, Female=2 }
    [Serializable] public sealed class SurvivorState
    {
        public string profession;
        public int age;
        public int[] attributes;
        public List<LabSkill> skills;
        public LabMovement motion;
        public float stamina;
        public bool exhausted;
        public int id; public string appearanceId; public string name; public SurvivorGender gender;public Vector2 position;public float hunger,thirst,fatigue,health=100,rate=1;
        public int[] carried=new int[5];public bool automatic=true;public Activity activity;public int targetBuilding=-1;public Vector2Int destination;
        public int CarryTotal { get {int n=0;foreach(int x in carried)n+=x;return n;} }
    }
    public sealed class SurvivorActor
    {
        public SurvivorState state;public GameObject view;public CharacterSpriteAnimator visual;public CharacterHumanoidAnimator humanoid;public readonly List<Vector2> path=new List<Vector2>();public int next;public float think,work,attack,repath;public bool defensive;public bool manual,arrived;public float stalled;
        internal Navigation.Request pending;
        internal readonly SurvivorRouteSmoother.Job smoothing=new SurvivorRouteSmoother.Job();
        internal bool queued;
        internal int retries;
        internal readonly Dictionary<Vector2Int,(float until,int exits,Vector2Int origin)> failed=new Dictionary<Vector2Int,(float,int,Vector2Int)>();
        public SurvivorActor(SurvivorState s){state=s;}
    }
    public sealed class ZombieActor
    {
        public CharacterPoolEntry profile;
        public ZombieRecord record;public string appearanceId;public Vector2 position;public GameObject view;public CharacterSpriteAnimator visual;public CharacterHumanoidAnimator humanoid;public readonly List<Vector2> path=new List<Vector2>();public int next,region,id;public float think,attack;public float health=100;public float memory,stalled;public Vector2 lastSeen;public Vector2Int routeGoal;public bool hasRouteGoal;
    }
    // Round route corners only; never replace the underlying navigation decisions.
    public static class ActorPathSmoothing
    {
        public static bool NearDoor(Town town,Vector2 point)
        {
            var c=Town.Cell(point);
            for(int y=-1;y<=1;y++)for(int x=-1;x<=1;x++){
                int xx=c.x+x,yy=c.y+y;
                if(town.Contains(xx,yy)&&town.tiles[town.Offset(xx,yy)]==Tile.Door)return true;
            }
            return false;
        }
        public static bool Clear(Town town,Vector2 a,Vector2 b)
        {
            var previous=Town.Cell(a);if(!town.Walk(previous.x,previous.y))return false;
            int steps=Mathf.Max(1,Mathf.CeilToInt(Vector2.Distance(a,b)*16));
            for(int i=1;i<=steps;i++){
                var c=Town.Cell(Vector2.Lerp(a,b,i/(float)steps));
                if(!town.CanTraverse(previous,c))return false;
                previous=c;
            }
            return true;
        }
        static bool WithClearance(Town town,Vector2 a,Vector2 b)
        {
            var delta=b-a;var normal=new Vector2(-delta.y,delta.x).normalized*.18f;
            return Clear(town,a,b)&&Clear(town,a+normal,b+normal)&&Clear(town,a-normal,b-normal);
        }
        public static void Polish(Town town,Vector2 start,List<Vector2> path)
        {
            if(path.Count<2)return;
            var result=new List<Vector2>(path.Count);
            for(int i=0;i<path.Count-1;i++){
                Vector2 a=i==0?start:path[i-1],b=path[i],c=path[i+1];
                float incoming=Vector2.Distance(a,b),outgoing=Vector2.Distance(b,c);
                if(incoming<.12f||outgoing<.12f||NearDoor(town,a)||NearDoor(town,b)||NearDoor(town,c)){
                    result.Add(b);continue;
                }
                var u=(b-a)/incoming;var v=(c-b)/outgoing;
                float dot=Vector2.Dot(u,v);
                if(dot>.995f||dot<-.8f){result.Add(b);continue;}
                float radius=Mathf.Min(.48f,.45f*Mathf.Min(incoming,outgoing));
                var entry=b-u*radius;var exit=b+v*radius;
                // Quadratic Bezier, with tangents aligned to the original grid segments.
                var q1=Vector2.Lerp(Vector2.Lerp(entry,b,1f/3),Vector2.Lerp(b,exit,1f/3),1f/3);
                var q2=Vector2.Lerp(Vector2.Lerp(entry,b,2f/3),Vector2.Lerp(b,exit,2f/3),2f/3);
                if(WithClearance(town,entry,q1)&&WithClearance(town,q1,q2)&&WithClearance(town,q2,exit)){
                    result.Add(entry);result.Add(q1);result.Add(q2);result.Add(exit);
                }else result.Add(b);
            }
            result.Add(path[path.Count-1]);path.Clear();path.AddRange(result);
        }
    }
    // Survivor A* post-processing only. Work is resumed by PumpRoutes, not by locomotion.
    internal sealed class SurvivorRouteSmoother
    {
        const int Lookahead=64, AttemptReserve=800, MaxCurveAttempts=12;
        internal const int ChecksPerUpdate=4096, ChecksPerJob=1536;
        static readonly Unity.Profiling.ProfilerMarker profile=new Unity.Profiling.ProfilerMarker("Aftermath.Navigation.SurvivorSmoothing");
        // One reusable job per survivor; no new route arrays or per-cell allocations.
        internal sealed class Job
        {
            internal readonly List<Vector2> raw=new List<Vector2>();
            internal readonly List<Vector2> result=new List<Vector2>();
            internal readonly List<int> retained=new List<int>();
            internal bool found;
            internal Vector2 start;
            internal int anchor,candidate,curveIndex,curveAttempt;
            internal int centreRejected,terrainRejected,clearanceRejected,fallbackSteps,protectedStops,curves,shrunkCurves;
            internal float curveDistance;
            internal void Reset(){
                raw.Clear();result.Clear();retained.Clear();found=false;anchor=candidate=-1;
                curveIndex=curveAttempt=centreRejected=terrainRejected=clearanceRejected=fallbackSteps=protectedStops=curves=shrunkCurves=0;
                curveDistance=-1;
            }
        }
        readonly Dictionary<int,int> original=new Dictionary<int,int>(Lookahead+1);
        readonly int[] maximum=new int[Lookahead+1];
        readonly int[] total=new int[Lookahead+1];

        static Vector2 Point(Job job,int i)=>i<0?job.start:job.raw[i];
        static int Building(Town town,Vector2 p){
            var c=Town.Cell(p);return town.Contains(c.x,c.y)?town.buildingIds[town.Offset(c.x,c.y)]:-1;
        }
        static bool Protected(Town town,Job job,int i){
            Vector2 p=job.raw[i];
            if(ActorPathSmoothing.NearDoor(town,p))return true;
            var cell=Town.Cell(p);
            if(town.GatePassage(Town.Cell(Point(job,i-1)),cell)||
                (i+1<job.raw.Count&&town.GatePassage(cell,Town.Cell(job.raw[i+1]))))return true;
            int building=Building(town,p);
            return building!=Building(town,Point(job,i-1))||
                (i+1<job.raw.Count&&building!=Building(town,job.raw[i+1]));
        }
        static bool Fire(Town town,int id){
            int building=town.buildingIds[id];
            return building>=0&&town.buildings[building].fire>.05f;
        }
        // Only the road/pavement distinction is relaxed during smoothing. The
        // A* surface weights, grass/floor/garden costs and all hazard checks stay intact.
        static int TerrainCost(Town town,Vector2Int c)=>
            town.tiles[town.Offset(c.x,c.y)]==Tile.Pavement?10:town.Cost(c.x,c.y);
        bool Allowed(Town town,Navigation.Request request,Vector2Int c,int end,ref int budget){
            if(budget<=0)return false;
            --budget;
            if(!town.Walk(c.x,c.y))return false;
            int id=town.Offset(c.x,c.y);
            // Never introduce a risky cell omitted by A*, including cells touched at a corner
            // or by the clearance probes. Unexpected doorways must not be shortcut either.
            if((request.DangerAt(id)>0||Fire(town,id)||town.tiles[id]==Tile.Door)&&
                (!original.TryGetValue(id,out int index)||index>end))return false;
            return true;
        }
        // Exact grid-boundary traversal rather than fixed-distance sampling. At a corner
        // both side cells and all four incident edges must be clear (CanTraverse diagonal).
        bool Trace(Town town,Navigation.Request request,Vector2 a,Vector2 b,int end,
            int maxTerrain,double average,bool weighted,ref int budget)=>
            TraceMeasured(town,request,a,b,end,maxTerrain,average,weighted,ref budget,out _,out _,out _);
        bool TraceMeasured(Town town,Navigation.Request request,Vector2 a,Vector2 b,int end,
            int maxTerrain,double average,bool weighted,ref int budget,out double integral,out int highest,out bool terrainRejected){
            integral=0;highest=0;terrainRejected=false;
            var c=Town.Cell(a);var goal=Town.Cell(b);
            double dx=(double)b.x-a.x,dy=(double)b.y-a.y;
            const double epsilon=1e-9;
            // A line lying on a grid boundary is ambiguous: keep the original route instead.
            if((dx==0&&a.x==Mathf.Floor(a.x))||(dy==0&&a.y==Mathf.Floor(a.y)))return false;
            int sx=System.Math.Sign(dx),sy=System.Math.Sign(dy);
            double tx=sx==0?double.PositiveInfinity:((sx>0?c.x+1:c.x)-a.x)/dx;
            double ty=sy==0?double.PositiveInfinity:((sy>0?c.y+1:c.y)-a.y)/dy;
            double ix=sx==0?double.PositiveInfinity:1/System.Math.Abs(dx);
            double iy=sy==0?double.PositiveInfinity:1/System.Math.Abs(dy);
            double t=0;
            while(true){
                if(!Allowed(town,request,c,end,ref budget))return false;
                int terrain=weighted?TerrainCost(town,c):0;
                if(weighted){
                    if(terrain>maxTerrain){terrainRejected=true;return false;}
                    highest=Mathf.Max(highest,terrain);
                }
                if(c==goal){
                    if(weighted)integral+=(1-t)*terrain;
                    terrainRejected=weighted&&integral>average+1e-6;
                    return !terrainRejected;
                }
                double x=c.x==goal.x?double.PositiveInfinity:tx;
                double y=c.y==goal.y?double.PositiveInfinity:ty;
                double crossing=System.Math.Min(x,y);
                if(crossing>1+epsilon||crossing<t-epsilon)return false;
                if(weighted)integral+=System.Math.Max(0,crossing-t)*terrain;
                bool stepX=x<=y+epsilon,stepY=y<=x+epsilon;
                var next=new Vector2Int(c.x+(stepX?sx:0),c.y+(stepY?sy:0));
                if(stepX&&stepY){
                    if(!Allowed(town,request,new Vector2Int(next.x,c.y),end,ref budget)||
                       !Allowed(town,request,new Vector2Int(c.x,next.y),end,ref budget))return false;
                }
                if(!town.CanTraverse(c,next))return false;
                if(end==int.MinValue){
                    if(stepX&&stepY){
                        var sideX=new Vector2Int(next.x,c.y);var sideY=new Vector2Int(c.x,next.y);
                        if(town.GatePassage(c,sideX)||town.GatePassage(c,sideY)||
                           town.GatePassage(sideX,next)||town.GatePassage(sideY,next))return false;
                    }else if(town.GatePassage(c,next))return false;
                }
                if(stepX)tx+=ix;if(stepY)ty+=iy;
                c=next;t=System.Math.Min(1,crossing);
            }
        }
        bool Shortcut(Town town,Navigation.Request request,Job job,int end,float clearance,float preferred,float body,ref int budget){
            Vector2 a=Point(job,job.anchor),b=job.raw[end],delta=b-a;
            if(delta.sqrMagnitude<.0001f)return false;
            int n=end-job.anchor;
            // Compare distance-normalised surface cost, not just the (shorter) geometric
            // total: a straight shortcut across a garden must not beat an intentional road detour.
            double average=(double)total[n]/n;
            int maxTerrain=maximum[n];
            var normal=new Vector2(-delta.y,delta.x).normalized*clearance;
            if(!TraceMeasured(town,request,a,b,end,maxTerrain,average,true,ref budget,out _,out _,out bool terrainRejected)){
                if(terrainRejected)job.terrainRejected++;else job.centreRejected++;
                return false;
            }
            if(clearance>0&&(!Trace(town,request,a+normal,b+normal,end,maxTerrain,average,false,ref budget)||
                !Trace(town,request,a-normal,b-normal,end,maxTerrain,average,false,ref budget))){
                job.clearanceRejected++;return false;
            }
            if(!town.SurvivorPreferredSegment(a,b,preferred,body,true,ref budget)){
                job.clearanceRejected++;return false;
            }
            return true;
        }
        // Second pass operates on the completed string-pulled route. At most
        // 60 chords for the 12m control maximum, with no per-attempt allocations.
        readonly Vector2[] arc=new Vector2[61];
        bool TryCurve(Town town,Navigation.Request request,Vector2 b,Vector2 u,Vector2 v,
            float distance,int count,float clearance,float preferred,float body,ref int budget){
            Vector2 entry=b-u*distance,exit=b+v*distance;
            // Compare with the actual local incoming/outgoing portions, rather than
            // the corner cell alone or the entire (possibly much longer) route.
            // int.MinValue also excludes all fire, threat, door and gate crossings.
            if(!TraceMeasured(town,request,entry,b,int.MinValue,int.MaxValue,double.PositiveInfinity,true,ref budget,
                out double inCost,out int inMax,out _)||
                !TraceMeasured(town,request,b,exit,int.MinValue,int.MaxValue,double.PositiveInfinity,true,ref budget,
                out double outCost,out int outMax,out _))return false;
            int maxTerrain=Mathf.Max(inMax,outMax);
            double allowedAverage=(inCost+outCost)*.5;
            double cost=0,length=0;
            arc[0]=entry;
            for(int i=1;i<=count;i++){
                float t=i/(float)count;
                arc[i]=Vector2.Lerp(Vector2.Lerp(entry,b,t),Vector2.Lerp(b,exit,t),t);
                Vector2 a=arc[i-1],c=arc[i],delta=c-a;
                float chord=delta.magnitude;
                if(chord<.00001f)return false;
                Vector2 normal=new Vector2(-delta.y,delta.x)*(clearance/chord);
                if(!TraceMeasured(town,request,a,c,int.MinValue,maxTerrain,double.PositiveInfinity,true,ref budget,
                    out double chordCost,out _,out _)||
                    (clearance>0&&(!Trace(town,request,a+normal,c+normal,int.MinValue,maxTerrain,0,false,ref budget)||
                    !Trace(town,request,a-normal,c-normal,int.MinValue,maxTerrain,0,false,ref budget))))return false;
                if(!town.SurvivorPreferredSegment(a,c,preferred,body,false,ref budget))return false;
                cost+=chordCost*chord;length+=chord;
            }
            return length>0&&cost/length<=allowedAverage+1e-6;
        }
        void Retain(Job job,int end){
            if(end==job.anchor+1)job.fallbackSteps++;
            job.retained.Add(end);job.anchor=end;job.candidate=-1;
        }
        static void FinishCorner(Job job){
            job.curveIndex++;job.curveDistance=-1;job.curveAttempt=0;
        }
        bool Round(Town town,Navigation.Request request,Job job,CharacterLibrary library,float clearance,float preferred,float body,ref int budget){
            while(job.curveIndex<job.retained.Count){
                if(budget<32)return false;
                --budget;
                int i=job.curveIndex,rawIndex=job.retained[i];
                Vector2 b=job.raw[rawIndex];
                if(i==job.retained.Count-1||Protected(town,job,rawIndex)){
                    job.result.Add(b);FinishCorner(job);continue;
                }
                Vector2 a=i==0?job.start:job.raw[job.retained[i-1]],c=job.raw[job.retained[i+1]];
                Vector2 incoming=b-a,outgoing=c-b;
                float il=incoming.magnitude,ol=outgoing.magnitude;
                if(il<.01f||ol<.01f){job.result.Add(b);FinishCorner(job);continue;}
                Vector2 u=incoming/il,v=outgoing/ol;
                float dot=Mathf.Clamp(Vector2.Dot(u,v),-1,1);
                if(job.curveDistance<0){
                    // Straight runs need no extra points; a reversal cannot be
                    // rounded without changing the topology of the route.
                    if(dot>=.999999f||dot<=-.999999f){
                        job.result.Add(b);FinishCorner(job);continue;
                    }
                    float angle=Mathf.Acos(dot)*Mathf.Rad2Deg;
                    // Equal trim on both legs; each adjacent corner may use
                    // 45% of their shared run, leaving at least 10% between arcs.
                    job.curveDistance=Mathf.Min(CharacterLibrary.CurveDistance(library,angle),.45f*Mathf.Min(il,ol));
                }
                bool accepted=false;
                while(job.curveDistance>=.10f&&job.curveAttempt<MaxCurveAttempts){
                    float distance=job.curveDistance;
                    int count=Mathf.Clamp(Mathf.CeilToInt(2*distance/.4f),2,60);
                    // The two measured legs plus three supercover rays per chord.
                    // Reserve before attempting so a frame boundary cannot force
                    // a smaller curve; a resumed job retries exactly the same radius.
                    int reserve=48+20*count+Mathf.CeilToInt(distance*8);
                    if(budget<reserve)return false;
                    if(TryCurve(town,request,b,u,v,distance,count,clearance,preferred,body,ref budget)){
                        for(int j=0;j<=count;j++)job.result.Add(arc[j]);
                        job.curves++;if(job.curveAttempt>0)job.shrunkCurves++;
                        accepted=true;break;
                    }
                    job.curveAttempt++;job.curveDistance*=.65f;
                }
                if(!accepted)job.result.Add(b);
                FinishCorner(job);
            }
            return true;
        }
        internal bool Step(Town town,Navigation.Request request,Job job,CharacterLibrary library,float clearance,ref int budget){
            using(profile.Auto()){
                float preferred=CharacterLibrary.ObstacleClearance(library),body=CharacterLibrary.BodyClearance(library);
                while(job.anchor+1<job.raw.Count){
                    if(budget<AttemptReserve)return false;
                    original.Clear();
                    Vector2Int from=Town.Cell(Point(job,job.anchor));
                    if(!town.Walk(from.x,from.y)){
                        // The search's fallback is unchanged; no speculative shortcut.
                        Retain(job,job.anchor+1);--budget;continue;
                    }
                    original[town.Offset(from.x,from.y)]=job.anchor;
                    maximum[0]=TerrainCost(town,from);total[0]=0;
                    int last=Mathf.Min(job.raw.Count-1,job.anchor+Lookahead);
                    bool lastProtected=false;
                    for(int i=job.anchor+1;i<=last;i++){
                        --budget;
                        var cell=Town.Cell(job.raw[i]);int id=town.Offset(cell.x,cell.y);
                        if(!original.ContainsKey(id))original.Add(id,i);
                        int n=i-job.anchor,cost=TerrainCost(town,cell);
                        maximum[n]=Mathf.Max(maximum[n-1],cost);total[n]=total[n-1]+cost;
                        if(Protected(town,job,i)){last=i;lastProtected=true;break;}
                    }
                    int candidate=job.candidate<0?last:Mathf.Min(last,job.candidate);
                    while(candidate>job.anchor+1){
                        if(budget<AttemptReserve){job.candidate=candidate;return false;}
                        --budget;
                        if(Shortcut(town,request,job,candidate,clearance,preferred,body,ref budget))break;
                        candidate--;
                    }
                    // If no preferred shortcut is safe, retain the exact next A* waypoint.
                    // Cardinal centre-to-centre traversals have .5m grid clearance. The
                    // off-centre first leg is handled when the search completes.
                    if(lastProtected&&candidate==last)job.protectedStops++;
                    Retain(job,candidate);--budget;
                }
                return Round(town,request,job,library,clearance,preferred,body,ref budget);
            }
        }
    }
    // Individual needs are here, never in the world simulation.
    public sealed class LocalActors
    {
        // Shared across accelerated substeps. Deferred zombies keep moving and retry next update.
        const int ZombieRoutesPerUpdate=6, WanderSearchLimit=256, PursuitSearchLimit=1024;
        int routesLeft, routeStart;
        readonly List<int> touchedDanger=new List<int>();
        int[] dangerMap;
        static readonly Unity.Profiling.ProfilerMarker profileSurvivors=new Unity.Profiling.ProfilerMarker("Aftermath.Actors.Survivors");
        static readonly Unity.Profiling.ProfilerMarker profileZombies=new Unity.Profiling.ProfilerMarker("Aftermath.Actors.Zombies");
        static readonly Unity.Profiling.ProfilerMarker profileReconcile=new Unity.Profiling.ProfilerMarker("Aftermath.Actors.Reconcile");
        static readonly Unity.Profiling.ProfilerMarker profileCombat=new Unity.Profiling.ProfilerMarker("Aftermath.Actors.Combat");
        static readonly Unity.Profiling.ProfilerMarker profileAvoidance=new Unity.Profiling.ProfilerMarker("Aftermath.Actors.Avoidance");
        static readonly Unity.Profiling.ProfilerMarker profileThreatMap=new Unity.Profiling.ProfilerMarker("Aftermath.Actors.ThreatMap");
        static readonly Unity.Profiling.ProfilerMarker profileZombieRoute=new Unity.Profiling.ProfilerMarker("Aftermath.Actors.ZombieRoute");
        static readonly Unity.Profiling.ProfilerMarker profileSeparation=new Unity.Profiling.ProfilerMarker("Aftermath.Actors.Separation");
        readonly Town town;readonly WorldSimulation sim;readonly Navigation nav;readonly SandboxSettings settings;readonly System.Random rng;
        readonly Func<string,Vector2,Color,float,GameObject> make;readonly Action<GameObject> release;readonly Dictionary<string,Stack<GameObject>> zombiePools=new Dictionary<string,Stack<GameObject>>();readonly Dictionary<GameObject,string> viewKeys=new Dictionary<GameObject,string>();readonly Dictionary<GameObject,ZombieRecord> retiringRecords=new Dictionary<GameObject,ZombieRecord>();
        readonly Func<Vector2,GameObject> makeZombie;readonly Func<ZombieRecord,GameObject> makeRecordedZombie;readonly Func<SurvivorState,string> pickSurvivor;readonly Func<SurvivorState,GameObject> makeSurvivor;bool zombieMarkers;
        readonly ZombieSpacing zombieSpacing;
        public readonly List<SurvivorActor> survivors=new List<SurvivorActor>(); public readonly List<ZombieActor> zombies=new List<ZombieActor>();
        static readonly float[] AvoidanceAngles={0,35,-35,70,-70,110,-110,180};
        readonly HashSet<string> usedNames=new HashSet<string>();readonly System.Random nameRng;int nextZombieId;
        float reconcile,humanoidPlaybackRate=1f;
        readonly CharacterLibrary library;
        public LocalActors(Town town,WorldSimulation sim,Navigation nav,Func<string,Vector2,Color,float,GameObject> make,Action<GameObject> release,Func<Vector2,GameObject> makeZombie=null,Func<SurvivorState,GameObject> makeSurvivor=null,Func<ZombieRecord,GameObject> makeRecordedZombie=null,Func<SurvivorState,string> pickSurvivor=null,CharacterLibrary library=null){this.library=library;this.makeRecordedZombie=makeRecordedZombie;this.pickSurvivor=pickSurvivor;this.makeZombie=makeZombie;this.makeSurvivor=makeSurvivor;this.town=town;zombieSpacing=new ZombieSpacing(WalkSegment);this.sim=sim;this.nav=nav;settings=sim.settings;this.make=make;this.release=release;rng=new System.Random(town.seed^71357);nameRng=settings.randomizeNamesEachRun?new System.Random():new System.Random(town.seed^96713);sim.ActiveZombieCount=CountRegion;
            foreach(var b in town.buildings){
                var key=Bin(b.Interior);
                if(!nearby.TryGetValue(key,out var list))nearby[key]=list=new List<BuildingState>();
                list.Add(b);
            }
        }
        public void Start(List<SurvivorState> saved=null){if(saved!=null){foreach(var s in saved){
                var activity=s.activity;Add(s);
                var a=survivors[survivors.Count-1];
                if(s.health<=0)s.activity=Activity.Dead;
                else if(activity!=Activity.Idle&&activity!=Activity.Fight&&activity!=Activity.Dead&&town.Walk(s.destination.x,s.destination.y)&&
                    (activity!=Activity.Scavenge||(s.targetBuilding>=0&&s.targetBuilding<town.buildings.Count))){
                    if(!Route(a,activity,s.destination,s.targetBuilding,!s.automatic,false))s.activity=Activity.Idle;
                }else s.activity=Activity.Idle;
            }return;}var b=town.Colony;b.stock[(int)Resource.Food]=18;b.stock[(int)Resource.Water]=20;b.stock[(int)Resource.Medicine]=5;b.stock[(int)Resource.Materials]=12;
            var spawn=new List<Vector2Int>();for(int y=b.y;y<b.y+b.h;y++)for(int x=b.x;x<b.x+b.w;x++){var p=new Vector2Int(x,y);if(town.BuildingAt(p)==b&&town.tiles[town.Offset(x,y)]==Tile.Floor)spawn.Add(p);}if(spawn.Count==0)spawn.Add(b.Interior);
            for(int i=0;i<Mathf.Clamp(settings.survivors,1,12);i++){var p=spawn[i%spawn.Count];var gender=nameRng.Next(2)==0?SurvivorGender.Male:SurvivorGender.Female;Add(new SurvivorState{id=i,gender=gender,position=Town.Center(p),hunger=16+i*3,thirst=22+i*2,fatigue=10+i*2,rate=.85f+(float)rng.NextDouble()*.3f});Note(survivors[survivors.Count-1].state," joined the colony.","arrival");}}
        string RandomName(int id,SurvivorGender gender){var first=settings.FirstNamesFor(gender);var last=settings.surnames;for(int i=0;i<40;i++){string f=first!=null&&first.Length>0?first[nameRng.Next(first.Length)]:null;if(string.IsNullOrWhiteSpace(f))continue;string l=last!=null&&last.Length>0?last[nameRng.Next(last.Length)]:"";string name=(f+" "+l).Trim();if(!string.IsNullOrEmpty(name)&&usedNames.Add(name))return name;}string fallback=gender==SurvivorGender.Female?"Emily":"George";if(first!=null)foreach(var candidate in first)if(!string.IsNullOrWhiteSpace(candidate)){fallback=candidate;break;}
            string unique;int suffix=id+1;do{unique=fallback+" "+suffix++;}while(!usedNames.Add(unique));return unique;}
        void Add(SurvivorState s){if(s.gender!=SurvivorGender.Male&&s.gender!=SurvivorGender.Female)s.gender=settings.InferLegacyGender(s.name,s.id);if(s.appearanceId==null)s.appearanceId=pickSurvivor?.Invoke(s)??"";
            var profile=library?library.Resolve(s.appearanceId,s.gender==SurvivorGender.Female?CharacterPool.FemaleSurvivor:CharacterPool.MaleSurvivor):null;
            if(library)library.Initialise(s,profile,town.seed);
            if(profile==null||!profile.overrideMovement)s.motion?.UpgradeLegacyTiming();
            if(s.motion==null){s.motion=library&&library.defaults!=null?library.defaults.Copy():new LabMovement();s.stamina=s.motion.capacity;}
            if(string.IsNullOrWhiteSpace(s.name))s.name=profile!=null&&profile.fixedName?profile.Label:RandomName(s.id,s.gender);
            usedNames.Add(s.name);
            var a=new SurvivorActor(s);a.view=makeSurvivor!=null?makeSurvivor(s):make(s.name,s.position,new Color(.24f,.79f,.97f),.64f);a.visual=a.view.GetComponent<CharacterSpriteAnimator>();a.humanoid=a.view.GetComponent<CharacterHumanoidAnimator>();if(a.visual!=null)a.visual.ResetForSpawn(s.id,ActorSurfaceHeight(s.position));if(a.humanoid!=null)a.humanoid.ResetForSpawn(s.id,ActorSurfaceHeight(s.position));if(s.health<=0)a.view.SetActive(false);a.think=(float)rng.NextDouble();survivors.Add(a);}
        public void Minute(){foreach(var a in survivors){var s=a.state;if(s.health<=0)continue;s.hunger=Mathf.Clamp(s.hunger+settings.hungerPerHour*s.rate/60,0,100);s.thirst=Mathf.Clamp(s.thirst+settings.thirstPerHour*s.rate/60,0,100);s.fatigue=Mathf.Clamp(s.fatigue+settings.fatiguePerHour*s.rate/60,0,100);if(s.activity==Activity.Rest&&a.arrived)s.fatigue=Mathf.Max(0,s.fatigue-1.6f);
                if(s.hunger>=99||s.thirst>=99)s.health-=.12f;var b=town.BuildingAt(Town.Cell(s.position));if(b!=null&&b.fire>.1f)s.health-=b.fire*.8f;if(s.health<80&&s.activity==Activity.Rest&&a.arrived&&town.Colony.stock[(int)Resource.Medicine]>0&&sim.minute%30==0){town.Colony.stock[(int)Resource.Medicine]--;s.health=Mathf.Min(100,s.health+12);Note(s," received medical treatment.","need");}
                if(s.health<=0)Die(a);}}
        void Die(SurvivorActor a){if(a.state.activity==Activity.Dead)return;a.state.health=0;a.state.activity=Activity.Dead;a.view.SetActive(false);a.path.Clear();Note(a.state," died.","death");}
        // One index per immutable town layout. A new simulation builds a fresh index and failure cache.
        const int Bucket=32;
        readonly Dictionary<Vector2Int,List<BuildingState>> nearby=new Dictionary<Vector2Int,List<BuildingState>>();
        static Vector2Int Bin(Vector2Int p)=>new Vector2Int(p.x/Bucket,p.y/Bucket);
        IEnumerable<BuildingState> LocalTargets(Vector2 position){
            float radius=Mathf.Clamp(settings.scavengeRadius,10,300);
            var centre=Bin(Town.Cell(position));
            for(int r=0;r<=Mathf.CeilToInt(radius/Bucket);r++)
            for(int y=-r;y<=r;y++)for(int x=-r;x<=r;x++){
                if(Mathf.Max(Mathf.Abs(x),Mathf.Abs(y))!=r)continue;
                if(!nearby.TryGetValue(centre+new Vector2Int(x,y),out var list))continue;
                foreach(var b in list)if((Town.Center(b.Interior)-position).sqrMagnitude<=radius*radius)yield return b;
            }
        }
        int cursor,escapeBudget;
        readonly SurvivorRouteSmoother survivorSmoother=new SurvivorRouteSmoother();
        float clock;
        int Exits(Vector2Int p)=>(town.CanTraverse(p,p+Vector2Int.up)?1:0)|
            (town.CanTraverse(p,p+Vector2Int.down)?2:0)|(town.CanTraverse(p,p+Vector2Int.left)?4:0)|
            (town.CanTraverse(p,p+Vector2Int.right)?8:0);
        bool Cooling(SurvivorActor a,Vector2Int goal)=>a.failed.TryGetValue(goal,out var failure)&&
            failure.until>clock&&failure.exits==Exits(goal)&&(Town.Cell(a.state.position)-failure.origin).sqrMagnitude<256;
        void Schedule(SurvivorActor a){
            a.pending=null;a.queued=true;a.next=0;a.path.Clear();a.arrived=false;
        }
        void PumpRoutes(float dt){
            clock+=dt;escapeBudget=2;
            int budget=Mathf.Clamp(settings.survivorRouteBudget,64,2048);
            int smoothingBudget=SurvivorRouteSmoother.ChecksPerUpdate;
            for(int left=survivors.Count;left>0&&budget>0;left--){
                cursor%=survivors.Count;
                var a=survivors[cursor++];var s=a.state;
                if(!a.queued)continue;
                if(s.health<=0||s.activity==Activity.Idle||a.defensive){a.queued=false;a.pending=null;continue;}
                long started=System.Diagnostics.Stopwatch.GetTimestamp();
                if(a.pending==null){
                    int distance=Mathf.CeilToInt(Vector2.Distance(s.position,Town.Center(s.destination)));
                    int limit=!a.manual&&s.activity==Activity.Scavenge?8192:
                        s.activity==Activity.Flee?512:Mathf.Clamp(distance*128,8192,262144);
                    a.smoothing.Reset();
                    a.pending=new Navigation.Request(nav,s.position,s.destination,limit,ThreatMap(a),touchedDanger,CharacterLibrary.ObstacleClearance(library));
                }
                var q=a.pending;
                var job=a.smoothing;
                var result=Navigation.Outcome.Found;
                if(!job.found){
                    int before=q.pops;
                    result=q.Step(Mathf.Min(budget,256),job.raw);
                    budget-=Mathf.Max(1,q.pops-before);
                    q.milliseconds+=(System.Diagnostics.Stopwatch.GetTimestamp()-started)*1000.0/System.Diagnostics.Stopwatch.Frequency;
                    if(settings.traceSurvivorRoutes&&(result!=Navigation.Outcome.Pending||before==0))
                        Debug.Log($"Route {s.activity} manual={a.manual} {Town.Cell(q.start)}->{s.destination} {result} explored={q.explored} pops={q.pops} elapsed={q.milliseconds:F2}ms retries={a.retries}");
                    if(result==Navigation.Outcome.Pending)continue;
                    if(result==Navigation.Outcome.Found){
                        job.found=true;job.start=s.position;
                        // Grid-centre fallback legs have at least .5m clearance.
                        // Re-centre only when the actual off-centre start cannot
                        // safely join the first raw leg (including old saved routes).
                        float body=CharacterLibrary.BodyClearance(library);
                        if(job.raw.Count>0&&!town.SurvivorBodySegment(job.start,job.raw[0],body)){
                            Vector2 centre=Town.Center(Town.Cell(job.start));
                            if((centre-job.start).sqrMagnitude>.000001f&&
                                town.SurvivorBodySegment(job.start,centre,body)){
                                job.result.Add(centre);job.start=centre;
                            }
                        }
                    }
                }
                if(result==Navigation.Outcome.Found){
                    int allowance=Mathf.Min(smoothingBudget,SurvivorRouteSmoother.ChecksPerJob),leftover=allowance;
                    bool ready=survivorSmoother.Step(town,q,job,library,
                        library?Mathf.Clamp(library.pathClearance,0,.45f):.18f,ref leftover);
                    smoothingBudget-=allowance-leftover;
                    if(!ready)continue;
                    if(settings.traceSurvivorRoutes)
                        Debug.Log($"Route smoothing raw={job.raw.Count} retained={job.retained.Count} final={job.result.Count} centre rejects={job.centreRejected} terrain rejects={job.terrainRejected} clearance rejects={job.clearanceRejected} protected={job.protectedStops} single steps={job.fallbackSteps} curves={job.curves} shrunk={job.shrunkCurves}");
                    a.path.Clear();a.path.AddRange(job.result);job.Reset();
                }
                a.queued=false;a.pending=null;
                if(result==Navigation.Outcome.Found){
                    a.retries=0;a.failed.Remove(s.destination);a.repath=Mathf.Max(.2f,settings.repathInterval);
                }else{
                    if(a.failed.Count>=32)a.failed.Clear();
                    a.failed[s.destination]=(clock+Mathf.Min(60,10+5*a.retries),Exits(s.destination),Town.Cell(s.position));
                    a.retries=Mathf.Min(10,a.retries+1);
                    Cancel(a);a.think=.75f;
                }
            }
        }
        bool Route(SurvivorActor a,Activity activity,Vector2Int goal,int building=-1,bool manual=false,bool logAction=true){var s=a.state;if(s.health<=0)return false;if(!manual&&Cooling(a,goal)){if(a.arrived){Cancel(a);a.think=1;}return false;}
            Schedule(a);s.activity=activity;s.destination=goal;s.targetBuilding=building;a.manual=manual;a.defensive=false;a.next=0;a.arrived=false;a.work=0;a.stalled=0;a.repath=Mathf.Max(.2f,settings.repathInterval);if(logAction)Note(s," started "+activity.ToString().ToLowerInvariant()+(building>=0&&building<town.buildings.Count?" at "+town.buildings[building].DisplayName:"")+".","activity");return true;}
        public void MoveOrder(SurvivorActor a,Vector2Int p){Route(a,Activity.Move,town.NearestWalk(p),-1,true);}
        public void ScavengeOrder(SurvivorActor a,BuildingState b){if(b==null||b.colony)return;Route(a,Activity.Scavenge,b.Interior,b.id,true);}
        public void Rally(SurvivorActor a){Route(a,Activity.Return,town.Colony.Interior,town.colonyId,true);}
        public void Cancel(SurvivorActor a){a.queued=false;a.pending=null;a.manual=false;a.defensive=false;a.next=0;a.arrived=false;a.path.Clear();a.state.activity=Activity.Idle;a.think=0;a.stalled=0;}
        public void Update(float dt,Vector2 camera){if(dt<=0)return;
            routesLeft=ZombieRoutesPerUpdate;
            PumpRoutes(dt);
            // Substeps keep local avoidance and melee stable at accelerated game speeds.
            int steps=Mathf.Max(1,Mathf.CeilToInt(dt/.08f));float step=dt/steps;
            for(int sub=0;sub<steps;sub++){
                using(profileSurvivors.Auto())
                foreach(var a in survivors){var s=a.state;if(s.health<=0)continue;Vector2 before=s.position;a.attack-=step;a.repath-=step;a.think-=step;
                    if(s.motion!=null&&a.next>=a.path.Count)Recover(s,step);
                    bool defensive;
                    using(profileCombat.Auto()) defensive=RespondToThreat(a,step);
                    if(!defensive&&!a.queued){
                        if(a.next<a.path.Count){
                            // Change route at tile centers instead of reversing halfway through each step.
                            if(settings.threatAvoidance&&a.repath<=0&&(AtCellCenter(s.position)||Vector2.Distance(s.position,a.path[a.next])<.25f)&&PathThreatened(a)){
                                a.repath=Mathf.Max(.2f,settings.repathInterval);Repath(a);
                            }
                            if(!a.queued)using(profileAvoidance.Auto()) FollowSurvivor(a,step);
                            if(a.stalled>=1.5f){
                                a.stalled=0;a.repath=Mathf.Max(.2f,settings.repathInterval);
                                Repath(a);
                            }
                        }
                        if(!a.queued&&a.next>=a.path.Count&&s.activity!=Activity.Idle){
                            if(Vector2.Distance(s.position,Town.Center(s.destination))<.35f){a.arrived=true;a.work+=step;Complete(a);}
                            else if(a.repath<=0){a.repath=Mathf.Max(.2f,settings.repathInterval);Repath(a);}
                        }
                        if(!a.queued&&a.think<=0){a.think=.65f+(float)rng.NextDouble()*.35f;if(s.automatic&&!a.manual)Decide(a);}
                    }
                    a.view.transform.position=WorldPlane.ToWorld(s.position,WorldPlane.MarkerHeight);
                    if(s.health>0){
                        if(a.visual!=null)a.visual.Tick(s.position-before,step,ActorSurfaceHeight(s.position));
                        else if(a.humanoid!=null)a.humanoid.Tick(s.position-before,step,ActorSurfaceHeight(s.position));
                    }
                }
                reconcile-=step;
                if(reconcile<=0){
                    reconcile=1.2f;
                    using(profileReconcile.Auto()) Reconcile(camera);
                }
                using(profileZombies.Auto()) UpdateZombies(step);
            }}
        public void SetHumanoidPlaybackRate(float rate)
        {
            // Called every rendered frame including pause, unlike movement substeps.
            humanoidPlaybackRate=rate;
            foreach(var a in survivors)
                if(a.state.health>0&&a.humanoid!=null)a.humanoid.SetPlaybackRate(rate);
            foreach(var z in zombies)
                if(z.humanoid!=null)z.humanoid.SetPlaybackRate(rate);
        }
        // Conservative grid traversal: crossing a diagonal corner requires both adjacent cells.
        // Actors must not use separation/steering to slip through an obstacle.
        bool Visible(Vector2 a,Vector2 b){
            var previous=Town.Cell(a);if(!town.Walk(previous.x,previous.y))return false;
            float distance=Vector2.Distance(a,b);int steps=Mathf.Max(1,Mathf.CeilToInt(distance*8));
            for(int i=1;i<=steps;i++){
                var p=Town.Cell(Vector2.Lerp(a,b,i/(float)steps));if(!town.CanTraverse(previous,p))return false;
                previous=p;
            }return true;
        }
        bool WalkSegment(Vector2 a,Vector2 b)=>Visible(a,b);
        bool SurvivorWalkSegment(Vector2 a,Vector2 b)=>WalkSegment(a,b)&&
            town.SurvivorBodySegment(a,b,CharacterLibrary.BodyClearance(library));
        bool AtCellCenter(Vector2 p)=>Vector2.Distance(p,Town.Center(Town.Cell(p)))<.20f;
        ZombieActor ClosestThreat(Vector2 position,float radius,out float distance){distance=radius;ZombieActor best=null;foreach(var z in zombies){float d=Vector2.Distance(position,z.position);if(d<distance&&Visible(position,z.position)){best=z;distance=d;}}return best;}
        // Navigation consumes this scratch map synchronously before the next route.
        int[] ThreatMap(SurvivorActor a){
            if(!settings.threatAvoidance)return null;
            using(profileThreatMap.Auto()){
                if(dangerMap==null)dangerMap=new int[town.Side*town.Side];
                foreach(int index in touchedDanger)dangerMap[index]=0;
                touchedDanger.Clear();
                float radius=Mathf.Max(.2f,settings.avoidanceRadius);
                int r=Mathf.CeilToInt(radius);
                foreach(var z in zombies){
                    if(Vector2.Distance(a.state.position,z.position)>settings.threatDetection||!Visible(a.state.position,z.position))continue;
                    var c=Town.Cell(z.position);
                    for(int y=-r;y<=r;y++)for(int x=-r;x<=r;x++){
                        int xx=c.x+x,yy=c.y+y;
                        if(!town.Contains(xx,yy))continue;
                        float d=Vector2.Distance(Town.Center(new Vector2Int(xx,yy)),z.position);
                        if(d>=radius)continue;
                        int cost=Mathf.RoundToInt(settings.threatCost*(1-d/radius));
                        if(cost==0)continue;
                        int index=town.Offset(xx,yy);
                        if(dangerMap[index]==0)touchedDanger.Add(index);
                        dangerMap[index]+=cost;
                    }
                }
                return dangerMap;
            }
        }
        bool PathThreatened(SurvivorActor a){
            if(a.next>=a.path.Count)return false;
            foreach(var z in zombies){
                if(Vector2.Distance(a.state.position,z.position)>settings.threatDetection||!Visible(a.state.position,z.position))continue;
                float remaining=7;Vector2 last=a.state.position;
                // A single pulled segment may now span many cells; inspect the route's
                // existing seven-metre lookahead, not just the distant waypoint.
                for(int i=a.next;i<a.path.Count&&remaining>0;i++){
                    Vector2 delta=a.path[i]-last;float length=delta.magnitude;
                    if(length<.0001f)continue;
                    Vector2 direction=delta/length;
                    float along=Mathf.Clamp(Vector2.Dot(z.position-last,direction),0,Mathf.Min(length,remaining));
                    if(Vector2.Distance(last+direction*along,z.position)<settings.avoidanceRadius)return true;
                    remaining-=length;last=a.path[i];
                }
            }
            return false;
        }
        void Repath(SurvivorActor a)=>Schedule(a);
        static void Recover(SurvivorState s,float dt){
            s.stamina=Mathf.Min(s.motion.capacity,s.stamina+s.motion.recovery*dt);
            if(s.stamina>=s.motion.capacity*s.motion.resume)s.exhausted=false;
        }
        void FollowSurvivor(SurvivorActor a,float dt){
            var state=a.state;var motion=state.motion;
            float speed=settings.survivorSpeed;
            if(motion!=null){
                if(state.exhausted){speed=motion.walk;Recover(state,dt);}
                else{
                    bool flee=state.activity==Activity.Flee;
                    speed=flee?(motion.sprint>0?motion.sprint:speed):motion.jog;
                    state.stamina=Mathf.Max(0,state.stamina-motion.drain*dt*(flee?1.5f:1));
                    if(state.stamina<=0)state.exhausted=true;
                }
            }
            float budget=Mathf.Max(0,speed)*dt;
            for(int iteration=0;iteration<12&&budget>0&&a.next<a.path.Count;iteration++){
                var before=a.state.position;int waypoint=a.next;
                FollowSurvivorStep(a,dt,budget);
                if(a.next==waypoint)break;
                budget-=Vector2.Distance(before,a.state.position);
            }
        }
        void FollowSurvivorStep(SurvivorActor a,float dt,float step){
            var s=a.state;Vector2 target=a.path[a.next];float before=Vector2.Distance(s.position,target);
            if(before<=.005f){a.next++;a.stalled=0;return;}
            Vector2 preferred=Vector2.MoveTowards(s.position,target,step);
            Vector2 best=s.position;float bestScore=float.NegativeInfinity;
            // Do not steer away from the waypoint being followed. A* handles the large detour;
            // steering only chooses a safe, forward step. In a narrow doorway take the valid step.
            if(!settings.threatAvoidance||ActorPathSmoothing.NearDoor(town,s.position)||ActorPathSmoothing.NearDoor(town,target)){if(SurvivorWalkSegment(s.position,preferred))best=preferred;}
            else{
                Vector2 forward=(target-s.position).normalized;
                foreach(float angle in AvoidanceAngles){
                    Vector2 dir=Quaternion.Euler(0,0,angle)*forward;
                    Vector2 candidate=angle==0?preferred:s.position+dir*Mathf.Min(step,before);
                    float progress=before-Vector2.Distance(candidate,target);
                    if(progress<Mathf.Min(step,before)*.25f||!SurvivorWalkSegment(s.position,candidate))continue;
                    float score=progress*10;
                    foreach(var z in zombies){
                        float old=Vector2.Distance(s.position,z.position);
                        if(old>settings.avoidanceRadius+1||!Visible(s.position,z.position))continue;
                        float d=Vector2.Distance(candidate,z.position);score+=(d-old)*8;
                        if(d<.65f&&d<old)score-=30;
                    }
                    foreach(var other in survivors){
                        if(other==a||other.state.health<=0)continue;
                        float old=Vector2.Distance(s.position,other.state.position),d=Vector2.Distance(candidate,other.state.position);
                        if(d<.65f&&d<old)score-=3*(old-d);
                    }
                    if(score>bestScore){bestScore=score;best=candidate;}
                }
                // Reaching a waypoint must not be prevented by avoidance pushing sideways forever.
                if(before<=step&&SurvivorWalkSegment(s.position,target))best=target;
            }
            s.position=best;
            float remaining=Vector2.Distance(s.position,target);
            if(remaining<.005f){a.next++;a.stalled=0;}
            else if(before-remaining<Mathf.Max(.0001f,step*.10f))a.stalled+=dt;
            else a.stalled=0;
        }
        void EndDefense(SurvivorActor a){a.defensive=false;a.state.activity=Activity.Idle;a.path.Clear();a.next=0;a.think=0;a.manual=false;a.arrived=false;a.stalled=0;}
        bool RespondToThreat(SurvivorActor a,float dt){
            var s=a.state;var z=ClosestThreat(s.position,settings.threatDetection,out float d);float range=Mathf.Max(.2f,settings.meleeRange);
            // Commit to an escape route even when the threat disappears behind a corner.
            // Only replace it if it cannot be followed or is finished, not every decision tick.
            if(a.defensive&&s.activity==Activity.Flee){
                if(a.next<a.path.Count&&a.stalled<1.5f){FollowSurvivor(a,dt);return true;}
                EndDefense(a);a.repath=0;
            }
            if(z==null){if(a.defensive)EndDefense(a);return false;}
            int nearby=0,allies=0;
            foreach(var other in zombies)if(Vector2.Distance(other.position,s.position)<3&&Visible(s.position,other.position))nearby++;
            foreach(var other in survivors)if(other.state.health>0&&Vector2.Distance(other.state.position,s.position)<3&&Visible(s.position,other.state.position))allies++;
            bool retreat=s.health<settings.retreatHealth||nearby>allies+2;
            if(settings.threatAvoidance&&retreat&&d<Mathf.Max(3,settings.avoidanceRadius)&&a.repath<=0){
                a.repath=Mathf.Max(.2f,settings.repathInterval);
                if(TryEscape(a,z)){FollowSurvivor(a,dt);return true;}
            }
            if(settings.survivorCombat&&d<=range){
                a.pending=null;a.queued=false;a.defensive=true;a.manual=false;if(s.activity!=Activity.Fight)Note(s," engaged a zombie.","combat");s.activity=Activity.Fight;a.path.Clear();a.next=0;a.arrived=false;a.stalled=0;
                using(profileCombat.Auto()) if(a.attack<=0){a.attack=Mathf.Max(.1f,settings.survivorAttackCooldown);z.health-=Mathf.Max(0,settings.survivorAttackDamage);if(z.record!=null)z.record.health=z.health;sim.Submit(new WorldRequest(RequestKind.Noise,z.region,.08f));if(z.health<=0)KillZombie(z,s);}
                return true;
            }
            if(a.defensive)EndDefense(a);return false;
        }
        bool TryEscape(SurvivorActor a,ZombieActor z){
            if(escapeBudget<=0)return false;
            escapeBudget--;
            var s=a.state;var origin=Town.Cell(s.position);
            var parent=new Dictionary<Vector2Int,Vector2Int>();
            // Search only reachable escape cells. This avoids picking a 'safe' point behind a solid wall.
            var threats=new List<ZombieActor>();foreach(var other in zombies)if(Vector2.Distance(other.position,s.position)<settings.threatDetection&&Visible(s.position,other.position))threats.Add(other);
            float Safety(Vector2Int p){float d=20;var center=Town.Center(p);foreach(var other in threats)d=Mathf.Min(d,Vector2.Distance(center,other.position));return d-.12f*Vector2.Distance(s.position,center);}
            var candidates=new List<Vector2Int>();var queue=new Queue<Vector2Int>();var steps=new Dictionary<Vector2Int,int>();
            queue.Enqueue(origin);steps[origin]=0;var dirs=new[]{Vector2Int.up,Vector2Int.down,Vector2Int.left,Vector2Int.right};
            while(queue.Count>0){var p=queue.Dequeue();int n=steps[p];if(n>=3)candidates.Add(p);if(n>=8)continue;
                foreach(var dir in dirs){var q=p+dir;if(!town.CanTraverse(p,q)||steps.ContainsKey(q))continue;
                    int building=town.buildingIds[town.Offset(q.x,q.y)];
                    if(building>=0&&town.buildings[building].fire>.05f&&town.BuildingAt(origin)!=town.buildings[building])continue;
                    parent[q]=p;steps[q]=n+1;queue.Enqueue(q);}}
            candidates.Sort((x,y)=>Safety(y).CompareTo(Safety(x)));var path=new List<Vector2>();
            foreach(var p in candidates){
                if(Safety(p)<=Vector2.Distance(s.position,z.position)+.25f)break;
                for(var cell=p;cell!=origin;cell=parent[cell])path.Add(Town.Center(cell));
                path.Reverse();a.pending=null;a.queued=false;
                a.path.Clear();a.path.AddRange(path);
                ActorPathSmoothing.Polish(town,s.position,path);
                Vector2 last=s.position;bool safe=true;
                foreach(var point in path){if(!SurvivorWalkSegment(last,point)){safe=false;break;}last=point;}
                if(safe){a.path.Clear();a.path.AddRange(path);}
                else if(a.path.Count>0&&!SurvivorWalkSegment(s.position,a.path[0])){
                    Vector2 centre=Town.Center(origin);
                    if((centre-s.position).sqrMagnitude>.000001f&&SurvivorWalkSegment(s.position,centre))
                        a.path.Insert(0,centre);
                }
                a.next=0;a.arrived=false;a.manual=false;a.defensive=true;a.stalled=0;
                if(s.activity!=Activity.Flee)Note(s," fled from zombies.","combat");s.activity=Activity.Flee;s.destination=p;return true;
            }return false;
        }
        void KillZombie(ZombieActor z,SurvivorState killer){if(!zombies.Remove(z))return;
            if(z.record!=null)sim.PopulationRecords.Kill(z.record);
            else{town.regions[z.region].zombies=Mathf.Max(0,town.regions[z.region].zombies-1);town.zombieKills++;}
            ReturnView(z.view);sim.dirty=true;Note(killer," killed a zombie.","combat");
        }
        void Note(SurvivorState s,string message,string kind){
            var b=town.BuildingAt(Town.Cell(s.position));
            sim.Note(s.name+message,new[]{s.id},kind,b!=null?b.DisplayName:("Tile "+Town.Cell(s.position)),true);
        }
        void Complete(SurvivorActor a){var s=a.state;switch(s.activity){case Activity.Rest:if(s.fatigue<=15&&(s.health>=80||town.Colony.stock[(int)Resource.Medicine]==0)){Note(s," finished resting.","need");s.activity=Activity.Idle;a.manual=false;}return;case Activity.Idle:return;case Activity.Scavenge:
                    if(a.work<1.3f)return;var b=town.buildings[s.targetBuilding];sim.Reveal(b);int capacity=18-s.CarryTotal;Resource[] order=town.Colony.stock[1]<town.Colony.stock[0]?new[]{Resource.Water,Resource.Food,Resource.Medicine,Resource.Materials,Resource.Fuel}:new[]{Resource.Food,Resource.Water,Resource.Medicine,Resource.Materials,Resource.Fuel};
                    // Split the carry load between essential resources first.
                    foreach(var r in order){int n=sim.Take(b,r,Mathf.Min(capacity,r==Resource.Food||r==Resource.Water?9:4));s.carried[(int)r]+=n;capacity-=n;}
                    Note(s," searched "+b.DisplayName+" (carrying "+s.CarryTotal+").","loot");sim.Submit(new WorldRequest(RequestKind.Noise,b.region,.12f));if(town.Colony.fire<.15f)Route(a,Activity.Return,town.Colony.Interior,town.colonyId,a.manual);else {s.activity=Activity.Idle;a.manual=false;}return;
                case Activity.Return:Note(s," returned to the colony with "+s.CarryTotal+" supplies.","return");for(int i=0;i<s.carried.Length;i++){town.Colony.stock[i]+=s.carried[i];s.carried[i]=0;}sim.dirty=true;break;
                case Activity.Eat:Consume(s,Resource.Food);break;case Activity.Drink:Consume(s,Resource.Water);break;}
            s.activity=Activity.Idle;a.manual=false;a.think=0;a.arrived=false;}
        bool Consume(SurvivorState s,Resource r){int i=(int)r;if(s.carried[i]>0)s.carried[i]--;else if(town.BuildingAt(Town.Cell(s.position))==town.Colony&&town.Colony.stock[i]>0)town.Colony.stock[i]--;else return false;if(r==Resource.Food)s.hunger=Mathf.Max(0,s.hunger-43);else s.thirst=Mathf.Max(0,s.thirst-55);Note(s,r==Resource.Food?" ate food.":" drank water.","need");return true;}
        void Decide(SurvivorActor a){var s=a.state;var here=town.BuildingAt(Town.Cell(s.position));if(here!=null&&here.fire>.15f&&s.activity!=Activity.Flee){var escape=town.NearestWalk(here.Exit);Route(a,Activity.Flee,escape);return;}
            if(s.thirst>42&&s.carried[1]>0)Consume(s,Resource.Water);if(s.hunger>48&&s.carried[0]>0)Consume(s,Resource.Food);
            if(here==town.Colony){if(s.thirst>42)Consume(s,Resource.Water);if(s.hunger>48)Consume(s,Resource.Food);}
            // Finish current assignments unless a critical need becomes actionable.
            if(s.activity!=Activity.Idle){if(s.thirst>85&&town.Colony.fire<.15f&&town.Colony.stock[1]>0&&s.activity!=Activity.Drink&&s.activity!=Activity.Return)Route(a,Activity.Drink,town.Colony.Interior,town.colonyId);return;}
            float thirst=s.thirst>42&&town.Colony.stock[1]>0?s.thirst*1.5f:0,hunger=s.hunger>48&&town.Colony.stock[0]>0?s.hunger:0,rest=s.health<75&&town.Colony.stock[(int)Resource.Medicine]>0?90:s.fatigue>58?s.fatigue*.8f:0;
            if(town.Colony.fire<.15f){if(thirst>=hunger&&thirst>=rest&&thirst>0){Route(a,Activity.Drink,town.Colony.Interior,town.colonyId);return;}if(hunger>=rest&&hunger>0){Route(a,Activity.Eat,town.Colony.Interior,town.colonyId);return;}if(rest>0){Route(a,Activity.Rest,town.Colony.Interior,town.colonyId);return;}if(s.CarryTotal>0){Route(a,Activity.Return,town.Colony.Interior,town.colonyId);return;}}
            BuildingState best=null;float score=float.MinValue;foreach(var b in LocalTargets(s.position)){if(Cooling(a,b.Interior)||!town.Walk(b.Interior.x,b.Interior.y)||b.colony||b.fire>.1f||b.condition<.08f||(!b.revealed&&b.lootPotential<.03f)||(b.revealed&&b.Total==0))continue;
                bool claimed=false;foreach(var other in survivors)if(other!=a&&other.state.health>0&&other.state.activity==Activity.Scavenge&&other.state.targetBuilding==b.id){claimed=true;break;}if(claimed)continue;
                float v=40-Vector2.Distance(s.position,Town.Center(b.Door))*.7f-town.regions[b.region].zombies*.12f;
                if(b.kind==BuildingKind.Shop||b.kind==BuildingKind.House||b.kind==BuildingKind.Warehouse)v+=10;if(b.revealed){v+=Mathf.Min(18,b.stock[0]+b.stock[1]);if(s.thirst>70&&b.stock[1]==0)v-=22;}else v+=b.lootPotential*8;if(v>score){score=v;best=b;}}
            if(best!=null)Route(a,Activity.Scavenge,best.Interior,best.id);}
        internal Func<ZombieActor,bool> fadeOnUnload;
        internal bool MarkerMode=>zombieMarkers;
        internal void ReturnView(GameObject view){
            view.SetActive(false);
            if(retiringRecords.TryGetValue(view,out var record)){record.active=false;retiringRecords.Remove(view);}
            if(!viewKeys.TryGetValue(view,out var key))key="";
            if(!zombiePools.TryGetValue(key,out var pool)){pool=new Stack<GameObject>();zombiePools[key]=pool;}
            pool.Push(view);
        }
        int CountRegion(int id){int n=0;foreach(var z in zombies)if(z.region==id)n++;return n;}
        bool ActiveRegion(int id,Vector2 focus){if(DistanceRegion(id,focus)<43)return true;foreach(var a in survivors)if(a.state.health>0&&DistanceRegion(id,a.state.position)<24)return true;return false;}
        public void Reconcile(Vector2 focus){int cap=Mathf.Clamp(settings.visibleZombieCap,0,100);int[] actual=new int[town.regions.Count];foreach(var z in zombies)actual[z.region]++;
            // Do not despawn a group just because it crosses an abstract region boundary.
            for(int i=zombies.Count-1;i>=0;i--){var z=zombies[i];if(ActiveRegion(z.region,focus)&&actual[z.region]<=town.regions[z.region].zombies&&zombies.Count<=cap)continue;actual[z.region]--;if(z.record!=null){z.record.position=z.position;z.record.health=z.health;retiringRecords[z.view]=z.record;}
                if(fadeOnUnload?.Invoke(z)!=true)ReturnView(z.view);zombies.RemoveAt(i);}
            var ids=new List<int>();for(int i=0;i<actual.Length;i++)ids.Add(i);ids.Sort((a,b)=>DistanceRegion(a,focus).CompareTo(DistanceRegion(b,focus)));
            foreach(int id in ids){if(!ActiveRegion(id,focus))continue;int target=Mathf.Min(town.regions[id].zombies,6);while(actual[id]<target&&zombies.Count<cap){if(!SpawnZombie(id))break;actual[id]++;}if(zombies.Count>=cap)break;}}
        float DistanceRegion(int id,Vector2 p){int x=id%town.Columns,y=id/town.Columns;return Vector2.Distance(p,new Vector2(Mathf.Min(town.Side-1,x*Town.RegionSize+10),Mathf.Min(town.Side-1,y*Town.RegionSize+10)));}
        bool SpawnCellAllowed(Vector2Int cell)
        {
            if(!town.Walk(cell.x,cell.y))return false;
            var p=Town.Center(cell);
            return ZombieSpacing.OutsideColony(p,town.Colony,Mathf.Max(0,settings.zombieColonySpawnRadius))
                &&(!settings.zombieSeparationEnabled||ZombieSpacing.SpawnClear(p,zombies,Mathf.Clamp(settings.zombieSeparation,.1f,2f)));
        }
        float SpawnSurvivorDistance(Vector2Int cell)
        {
            float distance=100;var p=Town.Center(cell);
            foreach(var a in survivors)if(a.state.health>0)distance=Mathf.Min(distance,Vector2.Distance(p,a.state.position));
            return distance;
        }
        bool ChooseZombieSpawn(int region,out Vector2Int p)
        {
            int x=region%town.Columns*Town.RegionSize,y=region/town.Columns*Town.RegionSize;
            int xmax=Mathf.Min(x+Town.RegionSize,town.Side),ymax=Mathf.Min(y+Town.RegionSize,town.Side);
            p=default;float best=-1;
            // Fully excluded regions can be rejected by testing the farthest corners.
            float radius=Mathf.Max(0,settings.zombieColonySpawnRadius);
            if(!ZombieSpacing.OutsideColony(new Vector2(x+.5f,y+.5f),town.Colony,radius)
                &&!ZombieSpacing.OutsideColony(new Vector2(xmax-.5f,y+.5f),town.Colony,radius)
                &&!ZombieSpacing.OutsideColony(new Vector2(x+.5f,ymax-.5f),town.Colony,radius)
                &&!ZombieSpacing.OutsideColony(new Vector2(xmax-.5f,ymax-.5f),town.Colony,radius))return false;
            for(int i=0;i<50;i++){
                var test=new Vector2Int(rng.Next(x,xmax),rng.Next(y,ymax));
                if(!SpawnCellAllowed(test))continue;
                float distance=SpawnSurvivorDistance(test);
                if(distance>best){best=distance;p=test;}
                if(distance>=9)break;
            }
            if(best>=0)return true;
            // A narrow valid strip on the edge of the exclusion area may have
            // been missed by random sampling; never relax the distance rule.
            for(int yy=y;yy<ymax;yy++)for(int xx=x;xx<xmax;xx++){
                var test=new Vector2Int(xx,yy);if(!SpawnCellAllowed(test))continue;
                float distance=SpawnSurvivorDistance(test);
                if(distance>best){best=distance;p=test;}
            }
            return best>=0;
        }
        public void AddZombiePopulationNearColony(int count)
        {
            if(sim.PopulationRecords!=null)return; // finite production populations cannot be replenished
            // Debug population injection: pick eligible regions just outside
            // the buffer, rather than adding to a region that cannot spawn.
            var candidates=new List<int>();
            var distances=new Dictionary<int,float>();
            var center=Town.Center(town.Colony.Interior);
            float radius=Mathf.Max(0,settings.zombieColonySpawnRadius);
            for(int id=0;id<town.regions.Count;id++){
                int x=id%town.Columns*Town.RegionSize,y=id/town.Columns*Town.RegionSize;
                int xmax=Mathf.Min(x+Town.RegionSize,town.Side),ymax=Mathf.Min(y+Town.RegionSize,town.Side);
                float best=float.PositiveInfinity;
                for(int yy=y;yy<ymax;yy++)for(int xx=x;xx<xmax;xx++){
                    if(!town.Walk(xx,yy))continue;
                    var p=Town.Center(new Vector2Int(xx,yy));
                    if(ZombieSpacing.OutsideColony(p,town.Colony,radius))best=Mathf.Min(best,(p-center).sqrMagnitude);
                }
                if(!float.IsInfinity(best)){candidates.Add(id);distances[id]=best;}
            }
            candidates.Sort((a,b)=>{int c=distances[a].CompareTo(distances[b]);return c!=0?c:a.CompareTo(b);});
            int n=Mathf.Min(4,candidates.Count);
            if(n==0)return;
            for(int i=0;i<count;i++)town.regions[candidates[i%n]].zombies++;
            sim.dirty=true;
        }
        bool SpawnZombie(int region)
        {
            ZombieRecord record=null;Vector2 position;
            if(sim.PopulationRecords!=null){
                foreach(var candidate in sim.PopulationRecords.InRegion(region))
                    if(!candidate.active&&(!settings.zombieSeparationEnabled||ZombieSpacing.SpawnClear(candidate.position,zombies,Mathf.Clamp(settings.zombieSeparation,.1f,2f)))){record=candidate;break;}
                if(record==null)return false;
                record.active=true;position=record.position;
            }else{
                if(!ChooseZombieSpawn(region,out var p))return false;position=Town.Center(p);
            }
            var z=new ZombieActor{record=record,id=record==null?nextZombieId++:record.id,appearanceId=record?.appearanceId??"",position=position,health=record?.health??100,region=region,think=(float)rng.NextDouble()*2};
            string key=z.appearanceId;
            bool recycled=zombiePools.TryGetValue(key,out var pool)&&pool.Count>0;
            if(recycled){
                z.view=pool.Pop();
                z.view.transform.position=WorldPlane.ToWorld(z.position,WorldPlane.MarkerHeight);
                z.view.SetActive(true);
            }else z.view=record!=null&&makeRecordedZombie!=null?makeRecordedZombie(record):makeZombie!=null?makeZombie(z.position):make("Zombie",z.position,new Color(.83f,.24f,.22f),.55f);
            viewKeys[z.view]=key;
            if(library)z.profile=library.Resolve(z.appearanceId,CharacterPool.Zombie);
            z.visual=z.view.GetComponent<CharacterSpriteAnimator>();
            z.humanoid=z.view.GetComponent<CharacterHumanoidAnimator>();
            float surface=ActorSurfaceHeight(z.position);
            if(z.visual!=null){z.visual.ResetForSpawn(z.id,surface);z.visual.SetDebugMode(zombieMarkers);}
            else if(z.humanoid!=null){
                z.humanoid.ResetForSpawn(z.id,surface,recycled);
                z.humanoid.SetDebugMode(zombieMarkers);
                z.humanoid.SetPlaybackRate(humanoidPlaybackRate);
            }
            zombies.Add(z);
            return true;
        }
        public void SetZombieMarkers(bool show)
        {
            zombieMarkers=show;
            foreach(var z in zombies){
                if(z.visual!=null)z.visual.SetDebugMode(show);
                else if(z.humanoid!=null)z.humanoid.SetDebugMode(show);
            }
        }
        internal float ActorSurfaceHeight(Vector2 position)
        {
            var cell=Town.Cell(position);
            if(!town.Contains(cell.x,cell.y))return -WorldPlane.TerrainLocalZ;
            int i=town.Offset(cell.x,cell.y);
            var tile=town.tiles[i];
            // Visual height only: interior floors use world zero; road and
            // pavement meshes have their own existing elevations.
            if((town.Geometry!=null?town.Geometry.floor[i]:tile==Tile.Floor)||tile==Tile.Door)return 0f;
            if(tile==Tile.Road)return -WorldPlane.GroundOverlayLocalZ(-4);
            if(tile==Tile.Pavement)return town.Geometry!=null && town.Geometry.surface[i]==UrbanSurface.FrontagePaving?-WorldPlane.TerrainLocalZ:-WorldPlane.GroundOverlayLocalZ(-5);
            return -WorldPlane.TerrainLocalZ;
        }
        void MoveZombie(ZombieActor z,Vector2 desired,float step)
        {
            if(settings.zombieSeparationEnabled)using(profileSeparation.Auto()) zombieSpacing.Move(z,desired,step,settings.zombieSeparation,settings.zombieSeparationStrength,settings.zombieNeighborRadius);
            else if(WalkSegment(z.position,desired))z.position=desired;
        }
        void UpdateZombies(float dt){
            if(settings.zombieSeparationEnabled)using(profileSeparation.Auto()) zombieSpacing.Rebuild(zombies);
            // Resume after the last budgeted search so a busy group cannot monopolise routing.
            int start=routeStart;
            for(int offset=0;offset<zombies.Count;offset++){
                int index=(start+offset)%zombies.Count;
                var z=zombies[index];
                z.think-=dt;z.attack-=dt;z.memory=Mathf.Max(0,z.memory-dt);
                SurvivorActor prey=null;float dist=z.profile?.sight>0?z.profile.sight:settings.zombieDetection;
                foreach(var a in survivors){if(a.state.health<=0)continue;float d=Vector2.Distance(a.state.position,z.position);if(d<dist&&Visible(z.position,a.state.position)){dist=d;prey=a;}}
                Vector2 before=z.position;
                float pace=prey!=null||z.memory>0?z.profile?.zombieRun??0:z.profile?.zombieWalk??0;
                float step=(pace>0?pace:Mathf.Max(0,settings.zombieSpeed))*dt;
                if(prey!=null){
                    // A visible target is a continuous position, not the center of its tile.
                    // All movement states share local spacing; melee can still act without moving.
                    z.lastSeen=prey.state.position;z.memory=3;z.path.Clear();z.next=0;z.hasRouteGoal=false;z.think=0;z.stalled=0;
                    if(dist<=settings.meleeRange){
                        using(profileCombat.Auto()) if(z.attack<=0){z.attack=Mathf.Max(.1f,z.profile?.cooldown>0?z.profile.cooldown:settings.zombieAttackCooldown);float damage=z.profile?.damage>0?z.profile.damage:settings.zombieAttackDamage;prey.state.health-=Mathf.Max(0,damage);if(damage>0)Note(prey.state," was injured by a zombie (health "+Mathf.Max(0,prey.state.health).ToString("0")+").","injury");sim.Submit(new WorldRequest(RequestKind.Noise,z.region,.16f));if(prey.state.health<=0)Die(prey);}
                        MoveZombie(z,z.position,step);
                    }else{
                        Vector2 desired=Vector2.MoveTowards(z.position,prey.state.position,step);
                        MoveZombie(z,desired,step);
                    }
                }else{
                    bool remembering=z.memory>0;
                    if(z.think<=0&&routesLeft>0){
                        z.think=remembering?.5f:1.6f+(float)rng.NextDouble();
                        Vector2Int goal=Town.Cell(z.position);bool move=true;
                        if(remembering)goal=Town.Cell(z.lastSeen);
                        else{
                            ZombieActor leader=null;int neighbors=0;
                            if(settings.zombieGrouping){foreach(var other in zombies){if(other==z||Vector2.Distance(other.position,z.position)>settings.zombieGatherRadius)continue;neighbors++;if(other.id<z.id&&(leader==null||other.id<leader.id))leader=other;}}
                            if(leader!=null){if(Vector2.Distance(z.position,leader.position)>settings.zombieGroupSpacing||!Visible(z.position,leader.position))goal=Town.Cell(leader.position);else move=false;}
                            else if(neighbors>0)move=false;
                            else if(z.next<z.path.Count&&z.stalled<1.5f){goal=z.routeGoal;}
                            else goal+=new Vector2Int(rng.Next(-5,6),rng.Next(-5,6));
                        }
                        if(!move){z.path.Clear();z.next=0;z.hasRouteGoal=false;z.stalled=0;}
                        else if(!z.hasRouteGoal||goal!=z.routeGoal||z.next>=z.path.Count||z.stalled>=1.5f){
                            if(--routesLeft==0)routeStart=index+1;
                            using(profileZombieRoute.Auto()){
                                z.hasRouteGoal=nav.Find(z.position,goal,z.path,false,
                                    maxPops:remembering?PursuitSearchLimit:WanderSearchLimit);
                                if(z.hasRouteGoal)ActorPathSmoothing.Polish(town,z.position,z.path);
                            }
                            z.routeGoal=goal;z.next=0;z.stalled=0;
                        }
                    }
                    if(z.next>=z.path.Count)MoveZombie(z,z.position,step);
                    else{
                        float budget=step;
                        for(int iteration=0;iteration<12&&budget>0&&z.next<z.path.Count;iteration++){
                            Vector2 target=z.path[z.next],origin=z.position;
                            float distance=Vector2.Distance(origin,target);
                            if(distance<.01f){z.next++;z.stalled=0;continue;}
                            float advance=Mathf.Min(budget,distance);
                            Vector2 desired=Vector2.MoveTowards(origin,target,advance);
                            // Door approaches keep the original center-line.
                            MoveZombie(z,desired,advance);
                            float remaining=Vector2.Distance(z.position,target);
                            if(remaining<.04f){z.next++;z.stalled=0;budget-=Mathf.Max(advance,Vector2.Distance(origin,z.position));}
                            else{
                                if(distance-remaining<Mathf.Max(.0001f,advance*.1f))z.stalled+=dt;else z.stalled=0;
                                break;
                            }
                        }
                        if(z.stalled>=1.5f)z.think=0;
                    }
                    if(remembering&&Vector2.Distance(z.position,z.lastSeen)<.6f){z.memory=0;z.think=0;}
                }
                int newRegion=town.Region(z.position);
                if(z.record!=null){sim.PopulationRecords.Move(z.record,newRegion,z.position);z.record.health=z.health;z.region=newRegion;}
                else if(newRegion!=z.region){town.regions[z.region].zombies=Mathf.Max(0,town.regions[z.region].zombies-1);town.regions[newRegion].zombies++;z.region=newRegion;}
                z.view.transform.position=WorldPlane.ToWorld(z.position,WorldPlane.MarkerHeight);
                if(z.visual!=null)z.visual.Tick(z.position-before,dt,ActorSurfaceHeight(z.position));
                else if(z.humanoid!=null)z.humanoid.Tick(z.position-before,dt,ActorSurfaceHeight(z.position));
            }
        }
        public List<SurvivorState> Snapshot(){var result=new List<SurvivorState>();foreach(var a in survivors)result.Add(a.state);return result;}
    }
}
