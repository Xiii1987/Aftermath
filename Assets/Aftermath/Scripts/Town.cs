using System;
using System.Collections.Generic;
using UnityEngine;

namespace Aftermath.Prototype
{
    // Existing simulation contract. Additional surface/floor/wall/roof layers live in Geometry.
    public enum Tile : byte { Grass, Road, Garden, Floor, Wall, Door, Divider, Pavement }
    [Serializable] public sealed class BuildingState
    {
        public string businessName;
        public string DisplayName=>string.IsNullOrEmpty(businessName)?kind+" #"+id:businessName;
        public int id,x,y,w,h,doorX,doorY,region,interiorX,interiorY,exitX,exitY;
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
    public sealed class Town
    {
        public const int Width=UrbanChunk.Size,Height=UrbanChunk.Size,RegionSize=20,RegionCols=(Width+RegionSize-1)/RegionSize,RegionRows=(Height+RegionSize-1)/RegionSize;
        public readonly UrbanChunk Geometry;
        public readonly Tile[] tiles;
        public readonly int[] buildingIds;
        public readonly List<BuildingState> buildings=new List<BuildingState>();
        public readonly List<RegionState> regions=new List<RegionState>();
        public int seed,colonyId;
        public int LayoutHash=>Geometry.LayoutHash();
        public BuildingState Colony=>buildings[colonyId];
        Town(UrbanChunk geometry){Geometry=geometry;tiles=geometry.navigation;buildingIds=geometry.buildingIds;seed=geometry.seed;}
        public static bool In(int x,int y)=>x>=0&&x<Width&&y>=0&&y<Height;
        public static int Index(int x,int y)=>y*Width+x;
        public static Vector2Int Cell(Vector2 p)=>new Vector2Int(Mathf.FloorToInt(p.x),Mathf.FloorToInt(p.y));
        public static Vector2 Center(Vector2Int p)=>new Vector2(p.x+.5f,p.y+.5f);
        public static int RegionAt(int x,int y)=>Mathf.Clamp(y/RegionSize,0,RegionRows-1)*RegionCols+Mathf.Clamp(x/RegionSize,0,RegionCols-1);
        public static int RegionAt(Vector2 p)=>RegionAt(Mathf.FloorToInt(p.x),Mathf.FloorToInt(p.y));
        public bool Walk(int x,int y)=>In(x,y)&&tiles[Index(x,y)]!=Tile.Wall&&tiles[Index(x,y)]!=Tile.Divider;
        public bool CanTraverse(Vector2Int a,Vector2Int b){
            if(!Walk(a.x,a.y)||!Walk(b.x,b.y))return false;
            var d=b-a;if(d==Vector2Int.zero)return true;
            if(Mathf.Abs(d.x)>1||Mathf.Abs(d.y)>1)return false;
            if(d.x!=0&&d.y!=0){
                var x=new Vector2Int(b.x,a.y);var y=new Vector2Int(a.x,b.y);
                return CanTraverse(a,x)&&CanTraverse(a,y)&&CanTraverse(x,b)&&CanTraverse(y,b);
            }
            return !BoundaryTraversal.Blocked(Geometry.boundaryEdges,Width,Height,a,b);
        }
        public int Cost(int x,int y)=>tiles[Index(x,y)]==Tile.Road?10:tiles[Index(x,y)]==Tile.Pavement?11:tiles[Index(x,y)]==Tile.Garden?15:12;
        public BuildingState BuildingAt(Vector2Int p){if(!In(p.x,p.y))return null;int id=buildingIds[Index(p.x,p.y)];return id>=0?buildings[id]:null;}
        public Vector2Int NearestWalk(Vector2Int p){p.x=Mathf.Clamp(p.x,0,Width-1);p.y=Mathf.Clamp(p.y,0,Height-1);if(Walk(p.x,p.y))return p;for(int r=1;r<12;r++)for(int dy=-r;dy<=r;dy++)for(int dx=-r;dx<=r;dx++)if(Mathf.Abs(dx)==r||Mathf.Abs(dy)==r)if(Walk(p.x+dx,p.y+dy))return p+new Vector2Int(dx,dy);return Colony.Interior;}
        public IEnumerable<int> Neighbors(int id){int x=id%RegionCols,y=id/RegionCols;if(x>0)yield return id-1;if(x<RegionCols-1)yield return id+1;if(y>0)yield return id-RegionCols;if(y<RegionRows-1)yield return id+RegionCols;}
        public static Town Generate(SandboxSettings s,int seed,UrbanWorldProfile profile=null)
        {
            var source=new UrbanChunkSource(seed,profile);source.TryGenerate(Vector2Int.zero,out UrbanChunk geometry);
            return FromGeometry(s,geometry);
        }
        public static Town FromGeometry(SandboxSettings s,UrbanChunk geometry){
            if(geometry==null)throw new ArgumentNullException(nameof(geometry));
            var t=new Town(geometry);var rng=new System.Random(geometry.seed);
            for(int i=0;i<RegionCols*RegionRows;i++)t.regions.Add(new RegionState{id=i,zombies=s.zombiesPerRegion==0?0:rng.Next(Mathf.Max(1,s.zombiesPerRegion/2),Mathf.Max(2,s.zombiesPerRegion*2+1)),survivors=rng.Next(0,6),wildlife=rng.Next(3,14),factionStock=rng.Next(8,25),vegetation=s.initialVegetation,power=s.initialPower,water=s.initialWater});
            foreach(var p in geometry.plots)t.buildings.Add(new BuildingState{id=p.id,businessName=p.businessName,x=p.min.x,y=p.min.y,w=p.max.x-p.min.x+1,h=p.max.y-p.min.y+1,doorX=p.door.x,doorY=p.door.y,interiorX=p.interior.x,interiorY=p.interior.y,exitX=p.exit.x,exitY=p.exit.y,region=RegionAt(p.interior.x,p.interior.y),kind=p.kind,condition=s.initialCondition,lootPotential=s.initialLoot});
            if(t.buildings.Count==0)throw new InvalidOperationException("No valid road-connected plots. Increase plot fill or use smaller building definitions.");
            float best=float.MaxValue;bool foundHouse=false;
            foreach(var b in t.buildings){bool house=b.kind==BuildingKind.House;if(foundHouse&&!house)continue;float d=Vector2.Distance(b.Interior,new Vector2(Width*.5f,Height*.5f));if((house&&!foundHouse)||d<best){best=d;t.colonyId=b.id;foundHouse=house;}}
            t.Colony.colony=true;t.Colony.condition=1;t.Colony.revealed=true;t.Colony.lootPotential=0;
            return t;
        }
    }
}
