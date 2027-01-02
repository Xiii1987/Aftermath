using System;
using System.Collections.Generic;
using UnityEngine;

namespace Aftermath.Prototype
{
    // Existing simulation contract. Additional surface/floor/wall/roof layers live in Geometry.
    public enum Tile : byte { Grass, Road, Garden, Floor, Wall, Door, Divider, Pavement }
    [Serializable] public sealed class BuildingState
    {
        public string businessName,streetAddress;
        public string DisplayName=>string.IsNullOrEmpty(streetAddress)?(string.IsNullOrEmpty(businessName)?kind+" #"+id:businessName):
            string.IsNullOrEmpty(businessName)?streetAddress:businessName+", "+streetAddress;
        public int id,x,y,w,h,doorX,doorY,region,interiorX,interiorY,exitX,exitY;
        public Vector2[] plotOutline; // Exact world-space boundary; legacy saves retain the grid fallback.
        public BuildingKind kind;
        public float condition=1,lootPotential=1,fire;
        public bool revealed,colony;
        public int[] stock=new int[5];
        public int lastLootDay=-1;
        public int Total { get { int n=0;foreach(int v in stock)n+=v;return n; } }
        public Vector2Int Door=>new Vector2Int(doorX,doorY);
        public Vector2Int Interior=>new Vector2Int(interiorX,interiorY);
        public Vector2Int Exit=>new Vector2Int(exitX,exitY);
    }
    [Serializable] public sealed class RegionState
    {
        public int id,zombies,survivors,wildlife,factionStock;
        public float vegetation,power,water,contamination,noise;
    }
    public sealed partial class Town
    {
        public const int Width=UrbanChunk.Size,Height=UrbanChunk.Size,RegionSize=20,RegionCols=(Width+RegionSize-1)/RegionSize,RegionRows=(Height+RegionSize-1)/RegionSize;
        public readonly UrbanChunk Geometry;
        public readonly Tile[] tiles;
        public readonly int[] buildingIds;
        public readonly List<BuildingState> buildings=new List<BuildingState>();
        public readonly List<RegionState> regions=new List<RegionState>();
        public int seed,colonyId,initialZombies,zombieKills;
        public int LayoutHash=>Geometry==null?townshipHash:Geometry.LayoutHash();
        public readonly int Side=Width;
        public int Columns=>(Side+RegionSize-1)/RegionSize;
        readonly byte[] boundaries;
        int townshipHash;
        public bool Contains(int x,int y)=>x>=0 && y>=0 && x<Side && y<Side;
        public int Offset(int x,int y)=>y*Side+x;
        public int Region(Vector2 p)=>Mathf.Clamp(Mathf.FloorToInt(p.y/RegionSize),0,Columns-1)*Columns+
            Mathf.Clamp(Mathf.FloorToInt(p.x/RegionSize),0,Columns-1);
        public BuildingState Colony=>buildings[colonyId];
        Town(UrbanChunk geometry){Geometry=geometry;boundaries=geometry.boundaryEdges;tiles=geometry.navigation;buildingIds=geometry.buildingIds;seed=geometry.seed;}
        public static bool In(int x,int y)=>x>=0&&x<Width&&y>=0&&y<Height;
        public static int Index(int x,int y)=>y*Width+x;
        public static Vector2Int Cell(Vector2 p)=>new Vector2Int(Mathf.FloorToInt(p.x),Mathf.FloorToInt(p.y));
        public static Vector2 Center(Vector2Int p)=>new Vector2(p.x+.5f,p.y+.5f);
        public static int RegionAt(int x,int y)=>Mathf.Clamp(y/RegionSize,0,RegionRows-1)*RegionCols+Mathf.Clamp(x/RegionSize,0,RegionCols-1);
        public static int RegionAt(Vector2 p)=>RegionAt(Mathf.FloorToInt(p.x),Mathf.FloorToInt(p.y));
        public bool Walk(int x,int y)=>Contains(x,y)&&tiles[Offset(x,y)]!=Tile.Wall&&tiles[Offset(x,y)]!=Tile.Divider;
        public bool CanTraverse(Vector2Int a,Vector2Int b){
            if(!Walk(a.x,a.y)||!Walk(b.x,b.y))return false;
            var d=b-a;if(d==Vector2Int.zero)return true;
            if(Mathf.Abs(d.x)>1||Mathf.Abs(d.y)>1)return false;
            if(d.x!=0&&d.y!=0){
                var x=new Vector2Int(b.x,a.y);var y=new Vector2Int(a.x,b.y);
                return CanTraverse(a,x)&&CanTraverse(a,y)&&CanTraverse(x,b)&&CanTraverse(y,b);
            }
            return !BoundaryTraversal.Blocked(boundaries,Side,Side,a,b);
        }
        // Open edge flanked by authored boundary panels: retain the gate approach
        // and departure cells even if a shortcut would technically fit through it.
        internal bool GatePassage(Vector2Int a,Vector2Int b){
            var d=b-a;
            if(boundaries==null||Mathf.Abs(d.x)+Mathf.Abs(d.y)!=1||!CanTraverse(a,b))return false;
            var side=new Vector2Int(-d.y,d.x);
            return BoundaryTraversal.Blocked(boundaries,Side,Side,a+side,b+side)||
                BoundaryTraversal.Blocked(boundaries,Side,Side,a-side,b-side);
        }
        // Survivor-only soft preference. At grid centres the nearest blocked
        // side is .5m away, and the nearest corner is .707m away. The default
        // .6m needs only four neighbours; larger settings check the local corners.
        internal int SurvivorClearanceCost(int x,int y,float preferred){
            if(preferred<=.5f)return 0;
            int id=Offset(x,y);
            bool near=boundaries!=null&&boundaries[id]!=0||
                !Walk(x-1,y)||!Walk(x+1,y)||!Walk(x,y-1)||!Walk(x,y+1);
            float distance=near ? .5f : 1f;
            if(!near&&preferred>.7071068f){
                bool Corner(int sx,int sy){
                    if(!Walk(x+sx,y+sy))return true;
                    if(boundaries==null)return false;
                    byte horizontal=boundaries[Offset(x+sx,y)],vertical=boundaries[Offset(x,y+sy)];
                    return (horizontal&(sy>0?4:8))!=0||(vertical&(sx>0?1:2))!=0;
                }
                if(Corner(1,1)||Corner(1,-1)||Corner(-1,1)||Corner(-1,-1))distance=.7071068f;
            }
            return distance<preferred?Mathf.Clamp(3+Mathf.CeilToInt(10*(preferred-distance)/preferred),0,10):0;
        }

        static float PointSegmentDistanceSq(Vector2 point,Vector2 a,Vector2 b){
            Vector2 d=b-a;float n=d.sqrMagnitude;
            return (point-a-d*(n>1e-10f?Mathf.Clamp01(Vector2.Dot(point-a,d)/n):0)).sqrMagnitude;
        }
        static float SegmentDistanceSq(Vector2 a,Vector2 b,Vector2 c,Vector2 d){
            Vector2 u=b-a,v=d-c,w=c-a;float cross=u.x*v.y-u.y*v.x;
            if(Mathf.Abs(cross)>1e-8f){
                float t=(w.x*v.y-w.y*v.x)/cross,s=(w.x*u.y-w.y*u.x)/cross;
                if(t>=0&&t<=1&&s>=0&&s<=1)return 0;
            }
            return Mathf.Min(Mathf.Min(PointSegmentDistanceSq(a,c,d),PointSegmentDistanceSq(b,c,d)),
                Mathf.Min(PointSegmentDistanceSq(c,a,b),PointSegmentDistanceSq(d,a,b)));
        }
        // Exact minimum distance to nearby blocked cell rectangles and mirrored
        // boundary edges, capped at radius. Only short (<=1m) chords call this.
        // Unlike parallel probes, this includes end caps and obstacle corners.
        internal float SurvivorObstacleDistance(Vector2 a,Vector2 b,float radius){
            float best=radius*radius;
            int minX=Mathf.FloorToInt(Mathf.Min(a.x,b.x)-radius),maxX=Mathf.FloorToInt(Mathf.Max(a.x,b.x)+radius);
            int minY=Mathf.FloorToInt(Mathf.Min(a.y,b.y)-radius),maxY=Mathf.FloorToInt(Mathf.Max(a.y,b.y)+radius);
            for(int y=minY;y<=maxY;y++)for(int x=minX;x<=maxX;x++){
                bool solid=!Walk(x,y);
                byte edges=solid?(byte)15:boundaries!=null?boundaries[Offset(x,y)]:(byte)0;
                if(edges==0)continue;
                if(solid&&((a.x>=x&&a.x<=x+1&&a.y>=y&&a.y<=y+1)||
                    (b.x>=x&&b.x<=x+1&&b.y>=y&&b.y<=y+1)))return 0;
                Vector2 bl=new Vector2(x,y),br=new Vector2(x+1,y),tl=new Vector2(x,y+1),tr=new Vector2(x+1,y+1);
                if((edges&1)!=0)best=Mathf.Min(best,SegmentDistanceSq(a,b,br,tr));
                if((edges&2)!=0)best=Mathf.Min(best,SegmentDistanceSq(a,b,bl,tl));
                if((edges&4)!=0)best=Mathf.Min(best,SegmentDistanceSq(a,b,tl,tr));
                if((edges&8)!=0)best=Mathf.Min(best,SegmentDistanceSq(a,b,bl,br));
                if(best<=0)return 0;
            }
            return Mathf.Sqrt(best);
        }
        internal bool SurvivorNarrowPassage(Vector2 point){
            var c=Cell(point);
            if(!Walk(c.x,c.y))return false;
            if(tiles[Offset(c.x,c.y)]==Tile.Door)return true;
            // A one-cell corridor or gate opening may be only 1m wide.
            var l=c+Vector2Int.left;var r=c+Vector2Int.right;var u=c+Vector2Int.up;var d=c+Vector2Int.down;
            return (!CanTraverse(c,l)&&!CanTraverse(c,r))||(!CanTraverse(c,u)&&!CanTraverse(c,d));
        }
        // Budgeted capsule check, with true Euclidean corner distances. Each
        // short piece inspects at most 4x4 cells at the supported radius.
        // Endpoint taper is allowed only for whole pulled legs, never each
        // curve chord (which would let a curve creep towards a wall).
        internal bool SurvivorPreferredSegment(Vector2 a,Vector2 b,float preferred,float body,bool taper,ref int budget){
            float length=Vector2.Distance(a,b);
            int count=Mathf.Max(1,Mathf.CeilToInt(length));
            float start=preferred,end=preferred;
            if(taper){
                if(budget<8)return false;budget-=8;
                start=SurvivorObstacleDistance(a,a,preferred);
                end=SurvivorObstacleDistance(b,b,preferred);
            }
            const float epsilon=.0001f;
            for(int i=0;i<count;i++){
                if(budget<4)return false;budget-=4;
                Vector2 p=Vector2.Lerp(a,b,i/(float)count),q=Vector2.Lerp(a,b,(i+1)/(float)count);
                float radius=Mathf.Max(body,Mathf.Min(preferred,Mathf.Min(start+length*i/count,end+length*(count-i-1)/count)));
                float actual=SurvivorObstacleDistance(p,q,radius);
                if(actual+epsilon>=radius)continue;
                if(actual+epsilon<body)return false;
                // Never relax just because there happens to be a single wall
                // beside the route: require a genuinely constrained passage.
                if(!SurvivorNarrowPassage((p+q)*.5f)&&!GatePassage(Cell(p),Cell(q)))return false;
            }
            return true;
        }
        // Hard body capsule for the actual follower. A legacy position already
        // inside the new clearance envelope may only move without worsening it,
        // and must make progress out of that envelope. Centre traversal remains
        // a separate mandatory check at the caller.
        internal bool SurvivorBodySegment(Vector2 a,Vector2 b,float body){
            const float epsilon=.0001f;
            float length=Vector2.Distance(a,b);
            int count=Mathf.Max(1,Mathf.CeilToInt(length));
            float minimum=body;
            for(int i=0;i<count;i++){
                Vector2 p=Vector2.Lerp(a,b,i/(float)count),q=Vector2.Lerp(a,b,(i+1)/(float)count);
                minimum=Mathf.Min(minimum,SurvivorObstacleDistance(p,q,body));
            }
            if(minimum+epsilon>=body)return true;
            // The usual movement step only needs the single swept check above.
            // Extra queries are reserved for recovering an already-close position.
            float initial=SurvivorObstacleDistance(a,a,body);
            return initial+epsilon<body&&minimum+epsilon>=initial&&
                SurvivorObstacleDistance(b,b,body)>initial+epsilon;
        }
        public int Cost(int x,int y)=>tiles[Offset(x,y)]==Tile.Road?10:tiles[Offset(x,y)]==Tile.Pavement?11:tiles[Offset(x,y)]==Tile.Garden?15:12;
        public BuildingState BuildingAt(Vector2Int p){if(!Contains(p.x,p.y))return null;int id=buildingIds[Offset(p.x,p.y)];return id>=0?buildings[id]:null;}
        public Vector2Int NearestWalk(Vector2Int p){p.x=Mathf.Clamp(p.x,0,Side-1);p.y=Mathf.Clamp(p.y,0,Side-1);if(Walk(p.x,p.y))return p;for(int r=1;r<12;r++)for(int dy=-r;dy<=r;dy++)for(int dx=-r;dx<=r;dx++)if(Mathf.Abs(dx)==r||Mathf.Abs(dy)==r)if(Walk(p.x+dx,p.y+dy))return p+new Vector2Int(dx,dy);return Colony.Interior;}
        public IEnumerable<int> Neighbors(int id){int x=id%Columns,y=id/Columns;if(x>0)yield return id-1;if(x<Columns-1)yield return id+1;if(y>0)yield return id-Columns;if(y<Columns-1)yield return id+Columns;}
        static readonly string[] StreetStems={"Ashfield","Victoria","Station","Church","Oakfield","Mill","Grove","Park","New","High","Beech","Chapel","Queens","Kings","Manor","Hawthorn","Cedar","Briar","Windsor","Rose","Elm","Brook","Market","Birch","Lime","Westfield","Green","Meadow","Willow","Albert","Bridge","Woodland"};
        static readonly string[] StreetSuffixes={"Road","Street","Lane","Avenue","Close","Drive","Way","Crescent"};
        static int StreetHash(int seed,int stripe,int index,int axis){
            unchecked{uint h=(uint)seed;h=(h^(uint)stripe)*16777619u;h=(h^(uint)index)*16777619u;h=(h^(uint)axis)*16777619u;h^=h>>16;return (int)(h&0x7fffffff);}
        }
        static void AssignAddresses(Town town){
            var c=town.Geometry;var roads=UrbanRoadGeometry.For(c).routes;
            var names=new HashSet<string>();var groups=new List<(float along,bool odd,int id)>[roads.Count];
            var street=new string[roads.Count];int horizontal=0,vertical=0,local=0;
            for(int i=0;i<roads.Count;i++){
                var route=roads[i];var a=route.road.points[0];var b=route.road.points[route.road.points.Length-1];
                bool h=a.x==0&&b.x==Width-1,v=a.y==0&&b.y==Height-1;
                string name;
                if(h||v){
                    // Through-road lane ordering is stable across its shared portals.
                    // Separate suffix pools and a lane permutation avoid collisions within a chunk.
                    int lane=h?horizontal++:vertical++,hash=StreetHash(c.seed,h?c.coordinate.y:c.coordinate.x,0,h?0:1);
                    int stem=(hash%StreetStems.Length+lane*7)%StreetStems.Length;
                    name=StreetStems[stem]+" "+StreetSuffixes[(h?0:4)+(hash/StreetStems.Length)%4];
                    names.Add(name);
                }else{
                    int hash=StreetHash(c.seed,c.coordinate.x*397+c.coordinate.y,local++,2),attempt=0;
                    do{int value=(hash+attempt*31)&0x7fffffff;name=StreetStems[value%StreetStems.Length]+" "+StreetSuffixes[(value/StreetStems.Length)%StreetSuffixes.Length];attempt++;}while(!names.Add(name)&&attempt<StreetStems.Length*StreetSuffixes.Length);
                }
                street[i]=name;groups[i]=new List<(float,bool,int)>();
            }
            foreach(var p in c.plots){
                Vector2 access=Center(p.roadAccess),front=Center(p.plotAccess);int best=-1;float bestScore=float.MaxValue,along=0;
                for(int i=0;i<roads.Count;i++){
                    var route=roads[i];float distance=route.Nearest(access,out float at);
                    float score=distance+Mathf.Abs(Vector2.Dot(route.Direction(at),p.away))*3;
                    if(score<bestScore){bestScore=score;best=i;along=at;}
                }
                if(best<0)continue;
                var dir=roads[best].Direction(along);var offset=front-roads[best].Point(along);
                bool odd=dir.x*offset.y-dir.y*offset.x>0;
                groups[best].Add((along,odd,p.id));
            }
            for(int i=0;i<groups.Length;i++){
                groups[i].Sort((a,b)=>a.along==b.along?a.id.CompareTo(b.id):a.along.CompareTo(b.along));
                int odd=1,even=2;foreach(var item in groups[i]){
                    int number=item.odd?odd:even;if(item.odd)odd+=2;else even+=2;
                    town.buildings[item.id].streetAddress=number+" "+street[i];
                }
            }
        }
        public static Town Generate(SandboxSettings s,int seed,UrbanWorldProfile profile=null)
        {
            var source=new UrbanChunkSource(seed,profile);source.TryGenerate(Vector2Int.zero,out UrbanChunk geometry);
            return FromGeometry(s,geometry);
        }
        public static Town FromGeometry(SandboxSettings s,UrbanChunk geometry){
            if(geometry==null)throw new ArgumentNullException(nameof(geometry));
            var t=new Town(geometry);var rng=new System.Random(geometry.seed);
            for(int i=0;i<RegionCols*RegionRows;i++)t.regions.Add(new RegionState{id=i,zombies=0,survivors=rng.Next(0,6),wildlife=rng.Next(3,14),factionStock=rng.Next(8,25),vegetation=s.initialVegetation,power=s.initialPower,water=s.initialWater});
            foreach(var p in geometry.plots)t.buildings.Add(new BuildingState{id=p.id,businessName=p.businessName,x=p.min.x,y=p.min.y,w=p.max.x-p.min.x+1,h=p.max.y-p.min.y+1,doorX=p.door.x,doorY=p.door.y,interiorX=p.interior.x,interiorY=p.interior.y,exitX=p.exit.x,exitY=p.exit.y,region=RegionAt(p.interior.x,p.interior.y),kind=p.kind,condition=s.initialCondition,lootPotential=s.initialLoot});
            if(t.buildings.Count==0)throw new InvalidOperationException("No valid road-connected plots. Increase plot fill or use smaller building definitions.");
            AssignAddresses(t);
            var candidates=new List<int>();
            foreach(var p in geometry.plots)if(p.template==null||p.template.colonyEligible)candidates.Add(p.id);
            if(candidates.Count==0){
                Debug.LogWarning("Aftermath: no colony-eligible buildings; using a reachable building as fallback.");
                foreach(var b in t.buildings)candidates.Add(b.id);
            }
            var populationRng=new System.Random(unchecked(geometry.seed*397+geometry.coordinate.x*7919+geometry.coordinate.y*104729+389));
            t.colonyId=candidates[populationRng.Next(candidates.Count)];
            t.Colony.colony=true;t.Colony.condition=1;t.Colony.revealed=true;t.Colony.lootPotential=0;
            // Sample actual walkable cells without replacement for an exact finite total.
            var cells=new List<int>();
            for(int y=0;y<Height;y++)for(int x=0;x<Width;x++)
                if(t.Walk(x,y)&&ZombieSpacing.OutsideColony(new Vector2(x+.5f,y+.5f),t.Colony,Mathf.Max(0,s.zombieColonySpawnRadius)))cells.Add(Index(x,y));
            t.initialZombies=Mathf.Min(Mathf.Max(0,s.zombiesPerChunk),cells.Count);
            for(int i=0;i<t.initialZombies;i++){
                int j=populationRng.Next(i,cells.Count);int cell=cells[j];cells[j]=cells[i];cells[i]=cell;
                t.regions[RegionAt(cell%Width,cell/Width)].zombies++;
            }
            if(t.initialZombies<s.zombiesPerChunk)Debug.LogWarning("Aftermath: insufficient eligible zombie spawn cells for requested chunk population.");
            return t;
        }
    }
}
