using System;
using System.Collections.Generic;
using UnityEngine;

namespace Aftermath.Prototype
{
    public enum UrbanSurface : byte { None, Pavement, Garden, Yard, Path, FrontagePaving }
    public enum UrbanWall : byte { None, Horizontal, Vertical, Cross, DoorHorizontal, DoorVertical }
    [Serializable] public sealed class UrbanRoad
    {
        public Vector2Int[] points; public int radius;
        public UrbanRoad(Vector2Int[] points,int radius){this.points=points;this.radius=radius;}
    }
    [Serializable] public sealed class UrbanPlot
    {
        public int id,width,depth;public Vector2Int front,away,right,roadAccess,plotAccess,door,interior,exit,min,max;
        public BuildingKind kind;public bool paved,mirrored;public string definitionName,businessName;
        // Authored visual reference; intentionally excluded from layout hashing and saves.
        public Aftermath.Buildings.BuildingTemplate template;
        public Vector2Int At(int u,int v)=>front+right*u+away*v;
    }
    public sealed class UrbanChunk
    {
        public const int Size=UrbanWorldProfile.ChunkSize, Count=Size*Size;
        public readonly Vector2Int coordinate;public readonly int seed;
        public readonly Tile[] navigation=new Tile[Count];
        public readonly byte[] boundaryEdges=new byte[Count];
        public readonly UrbanSurface[] surface=new UrbanSurface[Count];
        public readonly UrbanSurfaceDefinition[] surfaceOverrides=new UrbanSurfaceDefinition[Count];
        public readonly bool[] floor=new bool[Count],roof=new bool[Count];
        public readonly UrbanWall[] wall=new UrbanWall[Count];
        public readonly bool[] authoredGround=new bool[Count];
        public readonly Aftermath.Buildings.BuildingPiece[] groundPieces=new Aftermath.Buildings.BuildingPiece[Count],floorPieces=new Aftermath.Buildings.BuildingPiece[Count],wallPieces=new Aftermath.Buildings.BuildingPiece[Count],propPieces=new Aftermath.Buildings.BuildingPiece[Count],roofPieces=new Aftermath.Buildings.BuildingPiece[Count];
        public readonly byte[] wallRotation=new byte[Count],propRotation=new byte[Count];
        public readonly int[] plotIds=new int[Count],buildingIds=new int[Count];
        public UrbanRoadGeometry roadGeometry;
        public readonly bool[] roadOverlap=new bool[Count];
        public readonly List<UrbanRoad> roads=new List<UrbanRoad>();
        public readonly List<UrbanPlot> plots=new List<UrbanPlot>();
        public int[] blockIds;
        public readonly List<UrbanTreePlacement> trees=new List<UrbanTreePlacement>();
        public readonly List<UrbanBlock> blocks=new List<UrbanBlock>();
        public UrbanChunk(int seed,Vector2Int coordinate){this.seed=seed;this.coordinate=coordinate;for(int i=0;i<Count;i++)plotIds[i]=buildingIds[i]=-1;}
        public static bool In(Vector2Int p)=>p.x>=0&&p.y>=0&&p.x<Size&&p.y<Size;
        public static int I(Vector2Int p)=>p.y*Size+p.x;
        public bool IsRoad(Vector2Int p)=>In(p)&&navigation[I(p)]==Tile.Road;
        public bool IsPavement(Vector2Int p)=>In(p)&&navigation[I(p)]==Tile.Pavement;
        public bool Free(Vector2Int p)=>In(p)&&navigation[I(p)]==Tile.Grass&&surface[I(p)]==UrbanSurface.None&&plotIds[I(p)]<0;
        public int LayoutHash(){unchecked{int h=17;for(int i=0;i<Count;i++){h=h*31+(int)navigation[i];h=h*31+(int)surface[i];h=h*31+(int)wall[i];h=h*31+(floor[i]?1:0);h=h*31+(roof[i]?1:0);h=h*31+plotIds[i];h=h*31+buildingIds[i];}for(int i=0;i<Count;i++)if(boundaryEdges[i]!=0){h=h*31+19381;h=h*31+i;h=h*31+boundaryEdges[i];}foreach(var p in plots){h=h*31+(int)p.kind;h=h*31+I(p.door);h=h*31+I(p.interior);h=h*31+I(p.exit);h=h*31+I(p.roadAccess);h=h*31+p.width;h=h*31+p.depth;if(p.mirrored){h=h*31+78237;}foreach(char ch in p.definitionName??"")h=h*31+ch;}return h;}}
    }
    // Generates geometry in local chunk coordinates. No Unity objects, no NPC state, no mutable global RNG.
    public static class UrbanChunkGenerator
    {
        const int N=UrbanChunk.Size;
        static readonly Vector2Int[] Dirs={Vector2Int.up,Vector2Int.down,Vector2Int.right,Vector2Int.left};
        static uint Hash(int seed,int x,int y,int salt){unchecked{uint h=(uint)seed;h=(h^(uint)x)*16777619u;h=(h^(uint)y)*16777619u;h=(h^(uint)salt)*16777619u;h^=h>>16;h*=0x7feb352du;h^=h>>15;h*=0x846ca68bu;return h^(h>>16);}}
        static int Range(uint h,int radius)=>radius<=0?0:(int)(h%(uint)(2*radius+1))-radius;
        // Boundary coordinates and ordered lanes are independent of chunk generation order.
        // A shared profile is required for adjoining chunks. Variation is bounded so lanes cannot cross.
        public static int RoadCount(UrbanWorldProfile profile,bool horizontal){
            bool auto=profile==null||profile.automaticRoadSpacing;
            int spacing=profile==null?(horizontal?42:65):(horizontal?profile.horizontalRoadSpacing:profile.verticalRoadSpacing);
            int manual=profile==null?(horizontal?6:4):(horizontal?profile.horizontalRoadCount:profile.verticalRoadCount);
            return Mathf.Clamp(auto?Mathf.RoundToInt(N/(float)Mathf.Max(30,spacing)):manual,2,7);
        }
        public static int Portal(int seed,int boundaryX,int boundaryY,bool horizontal,int lane,int count,int jitter,int variation){
            float spacing=N/(float)count;int middle=Mathf.FloorToInt((lane+.5f)*spacing);
            int shift=Mathf.Min(Mathf.FloorToInt(spacing*.20f),Mathf.Clamp(jitter,0,8)+Mathf.RoundToInt(spacing*Mathf.Clamp(variation,0,40)/200f));
            return middle+Range(Hash(seed,boundaryX,boundaryY,(horizontal?100:200)+lane),shift);
        }
        public static UrbanChunk Generate(int seed,Vector2Int coordinate,UrbanWorldProfile profile=null,bool zonesOnly=false)
        {
            var c=new UrbanChunk(seed,coordinate);var random=new System.Random((int)(Hash(seed,coordinate.x,coordinate.y,555)&0x7fffffff));
            using(UrbanGenerationProfile.Measure("Road routes and portals")){int jitter=profile==null?4:profile.edgeJitter,variation=profile==null?15:profile.roadSpacingVariation,bend=profile==null?4:Mathf.Clamp(profile.roadBend,0,12);
            int h=RoadCount(profile,true),v=RoadCount(profile,false);
            for(int i=0;i<h;i++){
                int a=Portal(seed,coordinate.x,coordinate.y,true,i,h,jitter,variation),b=Portal(seed,coordinate.x+1,coordinate.y,true,i,h,jitter,variation);
                AddRoad(c,Route(random,true,a,b,bend,h),i==h/2?2:1);
            }
            for(int i=0;i<v;i++){
                int a=Portal(seed,coordinate.x,coordinate.y,false,i,v,jitter,variation),b=Portal(seed,coordinate.x,coordinate.y+1,false,i,v,jitter,variation);
                AddRoad(c,Route(random,false,a,b,bend,v),i==v/2?2:1);
            }
            // Optional side streets between adjacent through streets, away from existing north/south routes.
            for(int band=0;band<h-1;band++){
                if(random.Next(100)>=(profile==null?45:profile.accessStreetChance))continue;
                int gap=random.Next(v-1),x=-1,y0=0,y1=0;
                for(int attempt=0;attempt<8;attempt++){
                    int candidate=Mathf.RoundToInt((gap+1)*N/(float)v)+random.Next(-5,6);
                    int a=AtAxis(c.roads[band],candidate,true),b=AtAxis(c.roads[band+1],candidate,true);
                    if(b-a<32)continue;
                    bool clear=true;for(int y=a;y<=b;y+=2)if(candidate-AtAxis(c.roads[h+gap],y,false)<16||AtAxis(c.roads[h+gap+1],y,false)-candidate<16){clear=false;break;}
                    if(clear){x=candidate;y0=a;y1=b;break;}
                }
                if(x<0)continue;int end=random.Next(100)<(profile==null?15:profile.culDeSacChance)?y0+(y1-y0)*2/3:y1;
                AddRoad(c,new[]{new Vector2Int(x,y0),new Vector2Int(x,end)},1);
            }
            }
            // The original asphalt widths are authoritative for both packing and visuals.
            using(UrbanGenerationProfile.Measure("Build spline routes"))c.roadGeometry=new UrbanRoadGeometry(c,profile);using(UrbanGenerationProfile.Measure("Rasterize road grid"))c.roadGeometry.Rasterize(c);
            using(UrbanGenerationProfile.Measure("Plot clearance mask"))for(int y=0;y<N;y++)for(int x=0;x<N;x++){var q=new Vector2Int(x,y);c.roadOverlap[UrbanChunk.I(q)]=c.roadGeometry.TouchesPavement(q);}
            if(profile!=null&&profile.enableZoning&&(zonesOnly||profile.templates!=null&&profile.templates.Length>0))
                using(UrbanGenerationProfile.Measure("Detect and allocate town zones"))UrbanZoning.Plan(c,profile);
            if(zonesOnly)return c;
            if(profile!=null&&profile.templates!=null&&profile.templates.Length>0){
                using(UrbanGenerationProfile.Measure("Designer plot packing"))DesignerPlotPacker.Pack(c,profile.templates,random,Mathf.Clamp(profile.maximumPlotDepth,8,40),Mathf.Clamp(profile.plotFillPercent,0,100),Mathf.Clamp(profile.rearAlleyWidth,0,2),Mathf.Clamp(profile.terraceRowChance,0,100));FinalizeRoads(c,profile==null?null:profile.surfaceLibrary);using(UrbanGenerationProfile.Measure("Rear alleys"))DesignerPlotPacker.PaintRearAlleys(c,Mathf.Clamp(profile.rearAlleyWidth,0,2));UrbanBuildingVisuals.ReconcileDoorBoundaries(c);UrbanTrees.Plan(c,profile.surfaceLibrary);return c;
            }
            UrbanBuildingDefinition temp=null;var defs=new List<UrbanBuildingDefinition>();
            try{
                if(profile!=null&&profile.buildings!=null&&profile.buildings.Length>0){foreach(var def in profile.buildings){if(def==null)continue;if(!def.Valid(out string error))throw new ArgumentException(def.name+": "+error);if(def.placementWeight>0)defs.Add(def);}if(defs.Count==0)throw new ArgumentException("No enabled building definitions in world profile.");}
                else {temp=UrbanBuildingDefinition.Default();temp.name="Placeholder building";defs.Add(temp);}
                using(UrbanGenerationProfile.Measure("Fallback plot packing"))Pack(c,defs,random,profile==null?40:Mathf.Clamp(profile.maximumPlotDepth,8,40),profile==null?100:Mathf.Clamp(profile.plotFillPercent,0,100));
            }finally{if(temp!=null){if(Application.isPlaying)UnityEngine.Object.Destroy(temp);else UnityEngine.Object.DestroyImmediate(temp);}}
            FinalizeRoads(c,profile==null?null:profile.surfaceLibrary);
            UrbanTrees.Plan(c,profile==null?null:profile.surfaceLibrary);return c;
        }
        static void FinalizeRoads(UrbanChunk c,UrbanSurfaceLibrary library){
            using(UrbanGenerationProfile.Measure("Finalize navigation and plot surfaces"))for(int y=0;y<N;y++)for(int x=0;x<N;x++){int i=y*N+x;bool plot=c.plotIds[i]>=0;float d=c.roadGeometry.CellDistance(x,y);
                if(c.floor[i]||c.wall[i]!=UrbanWall.None||c.propPieces[i]!=null||c.navigation[i]==Tile.Wall||c.navigation[i]==Tile.Door)continue;
                if(d<=.0001f){c.navigation[i]=Tile.Road;if(!plot)c.surface[i]=UrbanSurface.None;}
                else if(d<=c.roadGeometry.pavementWidth||(!plot&&(c.roadOverlap[i]||c.roadGeometry.CellPavementDistance(x,y)<0))){c.navigation[i]=Tile.Pavement;if(!plot)c.surface[i]=UrbanSurface.Pavement;}
                else if(!plot){c.navigation[i]=Tile.Grass;c.surface[i]=UrbanSurface.None;}
            }
            using(UrbanGenerationProfile.Measure("Apply authored external surface masks"))UrbanSurfaceConnections.Apply(c,library);
            if(c.blockIds!=null)for(int i=0;i<c.blockIds.Length;i++){
                int id=c.blockIds[i];
                // Rasterised kerbs are outside the zoning flood fill. Back the
                // uncovered portion of each neighbouring pavement cell as well.
                if(id<0&&c.surface[i]==UrbanSurface.Pavement){
                    int x=i%N,y=i/N;
                    for(int dy=-1;dy<=1&&id<0;dy++)for(int dx=-1;dx<=1;dx++){
                        if(x+dx<0||x+dx>=N||y+dy<0||y+dy>=N)continue;
                        int neighbour=c.blockIds[i+dy*N+dx];
                        if(neighbour>=0&&c.blocks[neighbour].zone==UrbanZone.Industrial){id=neighbour;break;}
                    }
                }
                if(id<0||c.blocks[id].zone!=UrbanZone.Industrial||c.authoredGround[i]||
                   c.surfaceOverrides[i]!=null||c.groundPieces[i]!=null||c.navigation[i]==Tile.Road)continue;
                // Cover the backing tile even under a fractional pavement edge.
                if(c.surface[i]==UrbanSurface.None||c.surface[i]==UrbanSurface.Pavement||c.surface[i]==UrbanSurface.Garden){
                    c.surface[i]=UrbanSurface.FrontagePaving;
                    if(c.navigation[i]==Tile.Grass)c.navigation[i]=Tile.Pavement;
                }
            }

            using(UrbanGenerationProfile.Measure("Resolve plot road access"))foreach(var p in c.plots){var q=p.plotAccess;for(int k=0;k<12&&UrbanChunk.In(q);k++,q-=p.away){if(c.IsRoad(q)){p.roadAccess=q;break;}}}
        }
        // Solid placement clearance remains conservative. No plot is shifted after packing.
        internal static bool SafePlotCell(UrbanChunk c,Vector2Int q,int depth)=>depth==0||!c.roadOverlap[UrbanChunk.I(q)];
        static Vector2Int[] Route(System.Random r,bool horizontal,int a,int b,int bend,int count){
            // Same longitudinal breakpoints across parallel lanes; bounded offsets preserve ordering.
            int t1=N/4,t2=N*2/3,transition=N/12;
            int safeBend=Mathf.Min(bend,Mathf.FloorToInt(N/(float)count*.12f));
            int mid=Mathf.Clamp(Mathf.RoundToInt((a+b)*.5f)+r.Next(-safeBend,safeBend+1),9,N-10);
            var p=new[]{new Vector2Int(0,a),new Vector2Int(t1,a),new Vector2Int(t1+transition,mid),new Vector2Int(t2,mid),new Vector2Int(t2+transition,b),new Vector2Int(N-1,b)};
            if(!horizontal)for(int i=0;i<p.Length;i++)p[i]=new Vector2Int(p[i].y,p[i].x);return p;
        }
        static int AtAxis(UrbanRoad road,int value,bool horizontal){var ps=road.points;for(int i=1;i<ps.Length;i++){int a=horizontal?ps[i-1].x:ps[i-1].y,b=horizontal?ps[i].x:ps[i].y;if(value>b)continue;return Mathf.RoundToInt(Mathf.Lerp(horizontal?ps[i-1].y:ps[i-1].x,horizontal?ps[i].y:ps[i].x,(value-a)/(float)Mathf.Max(1,b-a)));}return horizontal?ps[ps.Length-1].y:ps[ps.Length-1].x;}
        static void AddRoad(UrbanChunk c,Vector2Int[] points,int radius){c.roads.Add(new UrbanRoad(points,radius));}
        public static bool RoadAccess(UrbanChunk c,Vector2Int front,Vector2Int away,out Vector2Int road){road=front-away;if(!c.IsPavement(road))return false;for(int k=0;k<8&&c.IsPavement(road);k++)road-=away;return c.IsRoad(road);}
        static bool Frontage(UrbanChunk c,Vector2Int f,Vector2Int away,Vector2Int right,int w){for(int u=0;u<w;u++){var p=f+right*u;if(!c.Free(p)||!RoadAccess(c,p,away,out _))return false;}return true;}
        static bool FreeRow(UrbanChunk c,Vector2Int f,Vector2Int away,Vector2Int right,int w,int v){for(int u=0;u<w;u++)if(!c.Free(f+right*u+away*v)||!SafePlotCell(c,f+right*u+away*v,v))return false;return true;}
        static int Depth(UrbanChunk c,Vector2Int f,Vector2Int away,Vector2Int right,UrbanBuildingDefinition def,int max){int available=0;while(available<N&&FreeRow(c,f,away,right,def.plotWidth,available))available++;
            if(available<def.minimumPlotDepth)return 0;
            // If another road bounds the block, reserve half for its opposing frontages.
            bool opposite=true;for(int u=0;u<def.plotWidth;u++){var p=f+right*u+away*available;if(!RoadAccess(c,p-away,-away,out _)){opposite=false;break;}}
            if(opposite&&available>=2*def.minimumPlotDepth)available=(available+1)/2;
            return Mathf.Min(available,Mathf.Max(def.minimumPlotDepth,max));}
        static void Pack(UrbanChunk c,List<UrbanBuildingDefinition> defs,System.Random rng,int maxDepth,int fill){int first=rng.Next(2),second=rng.Next(2);var order=new[]{first,1-first,2+second,3-second};for(int d=0;d<4;d++){var away=Dirs[order[d]];var right=new Vector2Int(away.y,-away.x);
                // Rows processed in a stable order. Traverse each frontage in its local right direction.
                for(int line=0;line<N;line++)for(int u=0;u<N;u++){int v=(right.x+right.y)>0?u:N-1-u;var f=away.x==0?new Vector2Int(v,line):new Vector2Int(line,v);if(!c.Free(f)||!RoadAccess(c,f,away,out _))continue;
                    if(rng.Next(100)>=fill)continue;var valid=new List<UrbanBuildingDefinition>();var depths=new List<int>();int sum=0;
                    foreach(var def in defs){if(!Frontage(c,f,away,right,def.plotWidth))continue;int depth=Depth(c,f,away,right,def,maxDepth);if(depth<=0)continue;bool clear=true;for(int yy=0;yy<def.Height&&clear;yy++)for(int xx=0;xx<def.Width;xx++)if(def.floorRows[yy][xx]=='#'&&c.roadOverlap[UrbanChunk.I(f+right*(xx+def.footprintOffset.x)+away*(yy+def.footprintOffset.y))]){clear=false;break;}if(!clear)continue;valid.Add(def);depths.Add(depth);sum+=Mathf.Clamp(def.placementWeight,1,100000);}
                    if(sum==0)continue;int roll=rng.Next(sum),pick=0;for(;pick<valid.Count-1;pick++){roll-=Mathf.Clamp(valid[pick].placementWeight,1,100000);if(roll<0)break;}
                    Stamp(c,f,away,right,valid[pick],depths[pick],rng);
                }}}
        static UrbanUse PickUse(UrbanBuildingDefinition def,System.Random rng){int total=0;foreach(var u in def.uses)if(u!=null&&u.weight>0&&Enum.IsDefined(typeof(BuildingKind),u.kind))total+=Mathf.Clamp(u.weight,1,100000);int r=rng.Next(total);foreach(var u in def.uses)if(u!=null&&u.weight>0&&Enum.IsDefined(typeof(BuildingKind),u.kind)){r-=Mathf.Clamp(u.weight,1,100000);if(r<0)return u;}throw new InvalidOperationException("No valid building use");}
        static void Stamp(UrbanChunk c,Vector2Int f,Vector2Int away,Vector2Int right,UrbanBuildingDefinition def,int depth,System.Random rng){var use=PickUse(def,rng);RoadAccess(c,f+right*def.frontageAnchorX,away,out var access);var p=new UrbanPlot{id=c.plots.Count,front=f,away=away,right=right,width=def.plotWidth,depth=depth,kind=use.kind,paved=use.pavedPlot,definitionName=def.name,roadAccess=access,plotAccess=f+right*def.frontageAnchorX,min=new Vector2Int(N,N),max=new Vector2Int(-1,-1)};
            for(int v=0;v<depth;v++)for(int u=0;u<p.width;u++){int i=UrbanChunk.I(p.At(u,v));c.plotIds[i]=p.id;c.surface[i]=p.paved?UrbanSurface.Yard:UrbanSurface.Garden;c.navigation[i]=Tile.Garden;if(v==0&&u==def.frontageAnchorX)c.surface[i]=UrbanSurface.Path;}
            for(int y=0;y<def.Height;y++)for(int x=0;x<def.Width;x++){var local=new Vector2Int(x,y);var world=p.At(x+def.footprintOffset.x,y+def.footprintOffset.y);int i=UrbanChunk.I(world);char w=def.wallRows[y][x];if(def.floorRows[y][x]!='#')continue;
                p.min=Vector2Int.Min(p.min,world);p.max=Vector2Int.Max(p.max,world);c.buildingIds[i]=p.id;c.floor[i]=true;c.roof[i]=def.roofRows[y][x]=='#';c.navigation[i]=Tile.Floor;
                if(w=='H'||w=='V'){bool h=(w=='H')==(away.x==0);c.wall[i]=h?UrbanWall.Horizontal:UrbanWall.Vertical;c.navigation[i]=Tile.Wall;}else if(w=='X'){c.wall[i]=UrbanWall.Cross;c.navigation[i]=Tile.Wall;}else if(w=='D'){bool horizontal=local==def.primaryDoor?((right*def.doorOutward.x+away*def.doorOutward.y).y!=0):((y==0||y==def.Height-1)==(away.x==0));c.wall[i]=horizontal?UrbanWall.DoorHorizontal:UrbanWall.DoorVertical;c.navigation[i]=Tile.Door;}}
            var a=def.footprintOffset+def.primaryDoor;var b=def.footprintOffset+def.interior;p.door=p.At(a.x,a.y);p.interior=p.At(b.x,b.y);var e=a+def.doorOutward;p.exit=p.At(e.x,e.y);c.plots.Add(p);
        }
    }
    // Future chunk provider; origin only by default. The existing V1 simulation consumes just origin.
    public sealed class UrbanChunkSource
    {
        readonly int seed;readonly UrbanWorldProfile profile;
        public UrbanChunkSource(int seed,UrbanWorldProfile profile){this.seed=seed;this.profile=profile;}
        public bool TryGenerate(Vector2Int coordinate,out UrbanChunk chunk){if(coordinate!=Vector2Int.zero&&(profile==null||!profile.allowAdditionalChunkData)){chunk=null;return false;}chunk=UrbanChunkGenerator.Generate(seed,coordinate,profile);return true;}
    }
}
