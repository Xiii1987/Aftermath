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
        // Survivor-only soft preference: one cardinal cell from a blocked edge
        // or an unwalkable tile. Constant work, no neighbour-radius search or
        // new baked grid, and never changes whether an entrance is traversable.
        internal int SurvivorClearanceCost(int x,int y){
            if(boundaries!=null&&boundaries[Offset(x,y)]!=0)return 3;
            return !Walk(x-1,y)||!Walk(x+1,y)||!Walk(x,y-1)||!Walk(x,y+1)?3:0;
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
