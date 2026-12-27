using System;
using System.Collections.Generic;
using UnityEngine;

namespace Aftermath.Prototype
{
    public sealed partial class TownshipStream
    {
        [Serializable] public sealed class Footprint
        {
            public int width,depth;
            public Tile[] tiles;
            public byte[] edges;
            public Vector2Int door,inside,exit;
            public BuildingKind kind;
            public string label;
        }
        [Serializable] public struct Site
        {
            public Vector2 origin,right;
            public int shape,owner;
            public float rearLink,garden;
            public int frontOffset;
            public Vector2 rearFit,linkDirection;
            public Vector4[] gardenEdges;
            public Vector2[] plotLoop;
            public TownshipPayload.SideJoin[] sideJoins;
        }
        [HideInInspector] public Vector2Int[] outdoorObstacles;
        [HideInInspector] public Site[] sites;
        [HideInInspector] public Footprint[] shapes;
        [HideInInspector] public TownshipRiver river;
        [HideInInspector] public TownshipPlan.Route[] routes;
        [HideInInspector] public TownshipPlan.Rules rules;
        public string townName;
        public int seed;
        public UrbanTilePalette palette;
    }

    public sealed partial class Town
    {
        // The durable grid contains simulation state only. Chunk leases own the visuals.
        public Town(TownshipStream stream,SandboxSettings settings)
        {
            Side=stream.chunksAcross*TownshipPlan.ChunkSize;
            seed=stream.seed;
            tiles=new Tile[Side*Side];
            boundaries=new byte[tiles.Length];
            buildingIds=new int[tiles.Length];
            Array.Fill(buildingIds,-1);
            var rng=new System.Random(seed);
            for(int i=0;i<Columns*Columns;i++)
                regions.Add(new RegionState{id=i,survivors=rng.Next(6),wildlife=rng.Next(3,14),
                    factionStock=rng.Next(8,25),vegetation=settings.initialVegetation,
                    power=settings.initialPower,water=settings.initialWater});
            // Roads subsequently reopen the continuous deck and both footways.
            if(stream.river?.Active==true)
            for(int y=0;y<Side;y++)
            {
                var b=stream.river.Banks(y+.5f);
                for(int x=(int)b.x;x<b.y;x++)tiles[y*Side+x]=Tile.Divider;
            }
            foreach(var road in stream.routes)
            {
                float half=TownshipPlan.Asphalt(stream.rules,road.use)*.5f;
                float outer=half+stream.rules.pavement;
                for(int j=1;j<road.points.Length;j++)
                {
                    var a=road.points[j-1]; var b=road.points[j]; var d=b-a;
                    var lo=Vector2Int.FloorToInt(Vector2.Min(a,b)-Vector2.one*outer);
                    var hi=Vector2Int.CeilToInt(Vector2.Max(a,b)+Vector2.one*outer);
                    for(int y=Math.Max(0,lo.y);y<=Math.Min(Side-1,hi.y);y++)
                    for(int x=Math.Max(0,lo.x);x<=Math.Min(Side-1,hi.x);x++)
                    {
                        var p=new Vector2(x+.5f,y+.5f)-a;
                        float dist=(p-d*Mathf.Clamp01(Vector2.Dot(p,d)/Mathf.Max(.00001f,d.sqrMagnitude))).sqrMagnitude;
                        int i=Offset(x,y);
                        if(dist<=half*half) tiles[i]=Tile.Road;
                        else if(dist<=outer*outer && tiles[i]!=Tile.Road) tiles[i]=Tile.Pavement;
                    }
                }
            }
            float best=float.PositiveInfinity;
            var home=WorldPlane.ToLogical(stream.home);
            foreach(var site in stream.sites)
            {
                var shape=stream.shapes[site.shape];
                var centre=site.origin+site.right*(shape.width*.5f)+new Vector2(-site.right.y,site.right.x)*(shape.depth*.5f);
                if(shape.kind==BuildingKind.House && site.owner==stream.start &&
                    (centre-home).sqrMagnitude<best)
                {
                    best=(centre-home).sqrMagnitude;
                    colonyId=buildings.Count;
                }
                StampSite(site,shape,settings);
            }
            if(float.IsInfinity(best)) throw new InvalidOperationException("Choose a residential colony chunk in Town review.");
            Colony.colony=Colony.revealed=true;
            if(stream.outdoorObstacles!=null)foreach(var cell in stream.outdoorObstacles){
                if(!Contains(cell.x,cell.y))continue;
                int k=Offset(cell.x,cell.y);
                if(tiles[k]==Tile.Garden||tiles[k]==Tile.Grass)tiles[k]=Tile.Divider;
            }
            Colony.condition=1; Colony.lootPotential=0;
            int hash=unchecked(seed*397+Side+colonyId);
            for(int i=0;i<tiles.Length;i++)
                hash=unchecked(hash*31+(int)tiles[i]+boundaries[i]*256+buildingIds[i]*4096);
            foreach(var site in stream.sites)
                foreach(char c in stream.shapes[site.shape].label??"") hash=unchecked(hash*31+c);
            townshipHash=hash;
            // Keep the configured population per baseline area, even with smaller streaming cells.
            int target=Mathf.Max(0,Mathf.RoundToInt(settings.zombiesPerChunk*(float)tiles.Length/(Width*Height)));
            var used=new HashSet<int>();
            for(int attempt=0;attempt<tiles.Length && initialZombies<target;attempt++)
            {
                int i=rng.Next(tiles.Length);
                if(!Walk(i%Side,i/Side) || !used.Add(i)) continue;
                var pos=new Vector2(i%Side+.5f,i/Side+.5f);
                if(!ZombieSpacing.OutsideColony(pos,Colony,Mathf.Max(0,settings.zombieColonySpawnRadius))) continue;
                regions[Region(pos)].zombies++;
                initialZombies++;
            }
        }

        void StampSite(TownshipStream.Site site,TownshipStream.Footprint shape,SandboxSettings settings)
        {
            var right=site.right;
            var away=new Vector2(-right.y,right.x);
            Vector2Int Map(Vector2Int local)=>Cell(site.origin+right*(local.x+.5f)+away*(local.y+.5f));
            Vector2Int Local(int x,int y)
            {
                var p=new Vector2(x+.5f,y+.5f)-site.origin;
                return Cell(new Vector2(Vector2.Dot(p,right),Vector2.Dot(p,away)));
            }
            bool Inside(Vector2Int p)=>p.x>=0 && p.x<shape.width && p.y>=0 && p.y<shape.depth;
            var centre=site.origin+(right*shape.width+away*shape.depth)*.5f;
            var extent=new Vector2(Mathf.Abs(right.x)*shape.width+Mathf.Abs(away.x)*shape.depth,
                Mathf.Abs(right.y)*shape.width+Mathf.Abs(away.y)*shape.depth)*.5f;
            var lo=Vector2Int.Max(Vector2Int.zero,Cell(centre-extent));
            var hi=Vector2Int.Min(Vector2Int.one*(Side-1),Cell(centre+extent));
            int id=buildings.Count;
            for(int y=lo.y;y<=hi.y;y++)
            for(int x=lo.x;x<=hi.x;x++)
            {
                var p=Local(x,y);
                if(!Inside(p)) continue;
                if(site.garden>0){
                    var delta=new Vector2(x+.5f,y+.5f)-site.origin;
                    float depth=TownshipPayload.GardenAt(site.garden,site.rearFit,site.frontOffset+Vector2.Dot(delta,right));
                    if(Vector2.Dot(delta,away)>=shape.depth-Mathf.CeilToInt(site.garden)+depth)continue;
                }
                int i=Offset(x,y),k=p.y*shape.width+p.x;
                tiles[i]=shape.tiles[k];
                if(tiles[i]==Tile.Floor || tiles[i]==Tile.Door) buildingIds[i]=id;
                if(shape.edges[k]==0) continue;
                void Edge(int dx,int dy)
                {
                    var q=Local(x+dx,y+dy);
                    if(BoundaryTraversal.Blocked(shape.edges,shape.width,shape.depth,p,new Vector2Int(q.x,p.y)) ||
                       BoundaryTraversal.Blocked(shape.edges,shape.width,shape.depth,p,new Vector2Int(p.x,q.y)))
                        BoundaryTraversal.Block(boundaries,Side,Side,new Vector2Int(x,y),new Vector2Int(x+dx,y+dy));
                }
                Edge(1,0); Edge(-1,0); Edge(0,1); Edge(0,-1);
            }
            void Raster(Vector2 start,Vector2 end)
            {
                float length=Vector2.Distance(start,end);
                if(length<.001f)return;
                var tangent=(end-start)/length;
                var normal=new Vector2(-tangent.y,tangent.x);
                var lower=Cell(Vector2.Min(start,end)-Vector2.one);
                var upper=Cell(Vector2.Max(start,end)+Vector2.one);
                for(int y=lower.y;y<=upper.y;y++)
                for(int x=lower.x;x<=upper.x;x++){
                    var p=new Vector2(x+.5f,y+.5f)-start;
                    void Cross(Vector2Int dir){
                        float step=Vector2.Dot(dir,normal);
                        if(Mathf.Abs(step)<.00001f) return;
                        float t=-Vector2.Dot(p,normal)/step;
                        if(t<0 || t>=1) return;
                        float s=Vector2.Dot(p+(Vector2)dir*t,tangent);
                        var cell=new Vector2Int(x,y);
                        if(s>=-.0001f && s<=length+.0001f && Contains(x,y) && Contains(x+dir.x,y+dir.y)) BoundaryTraversal.Block(boundaries,Side,Side,cell,cell+dir);
                    }
                    Cross(Vector2Int.right);Cross(Vector2Int.up);
                }
            }
            if(site.gardenEdges!=null)foreach(var line in site.gardenEdges)
                Raster(new Vector2(line.x,line.y),new Vector2(line.z,line.w));
            if(site.rearLink>0){
                var start=site.origin+right*shape.width+away*(shape.depth-Mathf.CeilToInt(site.garden)+TownshipPayload.GardenAt(site.garden,site.rearFit,site.frontOffset+shape.width));
                var axis=site.linkDirection==Vector2.zero?Vector2.right:site.linkDirection;
                Raster(start,start+(right*axis.x+away*axis.y)*site.rearLink);
            }
            // Join the authored entrance cells to keep diagonal doors connected on a four-way grid.
            var door=Map(shape.door); var interior=Map(shape.inside); var exit=Map(shape.exit);
            void Set(Vector2Int p,Tile tile)
            {
                if(!Contains(p.x,p.y)) return;
                int i=Offset(p.x,p.y);
                tiles[i]=tile;
                buildingIds[i]=tile==Tile.Garden?-1:id;
            }
            void Join(Vector2Int a,Vector2Int b,Tile tile)
            {
                var mid=new Vector2Int(a.x,b.y);
                if(mid!=a && mid!=b) Set(mid,tile);
                BoundaryTraversal.Clear(boundaries,Side,Side,a,mid);
                BoundaryTraversal.Clear(boundaries,Side,Side,mid,b);
            }
            Join(door,exit,Tile.Garden); Join(door,interior,Tile.Floor);
            Set(exit,Tile.Garden); Set(interior,Tile.Floor); Set(door,Tile.Door);
            float baseDepth=shape.depth-Mathf.CeilToInt(site.garden);
            Vector2 Point(float x,float y)=>site.origin+right*x+away*y;
            float Rear(float x)=>baseDepth+TownshipPayload.GardenAt(site.garden,site.rearFit,site.frontOffset+x);
            var outline=new List<Vector2>{Point(0,0),Point(shape.width,0)};
            TownshipPayload.SideJoin? left=null,rightJoin=null;
            if(site.sideJoins!=null)foreach(var j in site.sideJoins){
                if(j.x==site.frontOffset)left=j;
                if(j.x==site.frontOffset+shape.width)rightJoin=j;
            }
            Vector2 JoinPoint(Vector2 p)=>Point(p.x-site.frontOffset,p.y);
            if(rightJoin.HasValue){var j=rightJoin.Value;outline.Add(JoinPoint(j.anchor));outline.Add(JoinPoint(j.join));outline.Add(JoinPoint(j.target));}
            outline.Add(Point(shape.width,Rear(shape.width)));outline.Add(Point(0,Rear(0)));
            if(left.HasValue){var j=left.Value;outline.Add(JoinPoint(j.target));outline.Add(JoinPoint(j.join));outline.Add(JoinPoint(j.anchor));}
            if(site.plotLoop!=null&&site.plotLoop.Length>=3){
                outline.Clear();
                foreach(var p in site.plotLoop){
                    var v=Point(p.x,p.y);outline.Add(v);
                    lo=Vector2Int.Min(lo,Cell(v));hi=Vector2Int.Max(hi,Cell(v));
                }
                lo=Vector2Int.Max(Vector2Int.zero,lo);hi=Vector2Int.Min(Vector2Int.one*(Side-1),hi);
                for(int y=lo.y;y<=hi.y;y++)for(int x=lo.x;x<=hi.x;x++){
                    var delta=new Vector2(x+.5f,y+.5f)-site.origin;
                    var local=new Vector2(Vector2.Dot(delta,right),Vector2.Dot(delta,away));
                    if(tiles[Offset(x,y)]==Tile.Grass&&TownshipPayload.InPolygon(site.plotLoop,local))
                        tiles[Offset(x,y)]=Tile.Garden;
                }
            }
            buildings.Add(new BuildingState{id=id,kind=shape.kind,businessName=shape.label,plotOutline=outline.ToArray(),
                x=lo.x,y=lo.y,w=hi.x-lo.x+1,h=hi.y-lo.y+1,doorX=door.x,doorY=door.y,
                interiorX=interior.x,interiorY=interior.y,exitX=exit.x,exitY=exit.y,
                region=Region(Center(interior)),condition=settings.initialCondition,lootPotential=settings.initialLoot});
        }
    }
}
