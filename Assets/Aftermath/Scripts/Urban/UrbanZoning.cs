using System;
using System.Collections.Generic;
using UnityEngine;
using Aftermath.Buildings;

namespace Aftermath.Prototype
{
    public enum UrbanZone : byte { None, Residential, LowDensity, Commercial, Industrial, Green }
    public sealed class UrbanBlock
    {
        public int id,area;
        public Vector2Int min,max;
        public Vector2 center;
        public float mainRoadDistance;
        public bool industrialFit,commercialFit,cornerShop,cornerUsed;
        public UrbanZone zone;
        public readonly List<int> neighbours=new List<int>();
    }

    // Plan land use before allocating any plots. All random choices are local
    // to this pass, so changing zone weights never changes the road RNG.
    public static class UrbanZoning
    {
        const int N=UrbanChunk.Size;
        static readonly Vector2Int[] Dirs={Vector2Int.up,Vector2Int.right,Vector2Int.down,Vector2Int.left};
        static bool Land(UrbanChunk c,int i)=>c.navigation[i]==Tile.Grass&&c.surface[i]==UrbanSurface.None;
        public static void Plan(UrbanChunk c,UrbanWorldProfile p)
        {
            c.blockIds=new int[UrbanChunk.Count];for(int i=0;i<c.blockIds.Length;i++)c.blockIds[i]=-1;
            c.blocks.Clear();
            var queue=new int[UrbanChunk.Count];
            for(int start=0;start<queue.Length;start++){
                if(c.blockIds[start]>=0||!Land(c,start))continue;
                var b=new UrbanBlock{id=c.blocks.Count,min=new Vector2Int(N,N),max=new Vector2Int(-1,-1),zone=UrbanZone.Residential};
                c.blocks.Add(b);int read=0,write=0;queue[write++]=start;c.blockIds[start]=b.id;long sx=0,sy=0;
                while(read<write){
                    int i=queue[read++],x=i%N,y=i/N;var q=new Vector2Int(x,y);
                    b.area++;sx+=x;sy+=y;b.min=Vector2Int.Min(b.min,q);b.max=Vector2Int.Max(b.max,q);
                    foreach(var dir in Dirs){
                        var next=q+dir;if(!UrbanChunk.In(next))continue;int j=UrbanChunk.I(next);
                        if(c.blockIds[j]>=0||!Land(c,j))continue;
                        c.blockIds[j]=b.id;queue[write++]=j;
                    }
                }
                b.center=new Vector2((float)sx/b.area+.5f,(float)sy/b.area+.5f);
                b.mainRoadDistance=N;
                foreach(var route in c.roadGeometry.routes)if(route.road.radius>=2)b.mainRoadDistance=Mathf.Min(b.mainRoadDistance,route.Nearest(b.center,out _));
            }
            // Blocks separated by one road are neighbours. Row/column sweeps
            // avoid pairwise polygon operations or per-cell distance searches.
            void Link(int a,int b){
                if(a==b||a<0||b<0)return;
                if(!c.blocks[a].neighbours.Contains(b))c.blocks[a].neighbours.Add(b);
                if(!c.blocks[b].neighbours.Contains(a))c.blocks[b].neighbours.Add(a);
            }
            for(int axis=0;axis<2;axis++)for(int line=0;line<N;line++){
                int previous=-1,gap=0;
                for(int k=0;k<N;k++){
                    int i=axis==0?line*N+k:k*N+line;int id=c.blockIds[i];
                    if(id<0){gap++;continue;}
                    if(previous>=0&&gap>0&&gap<=20)Link(previous,id);
                    previous=id;gap=0;
                }
            }

            // Prefer blocks with an uninterrupted frontage for the largest
            // enabled warehouse. Packing still checks actual solid clearance.
            int warehouseWidth=0,warehouseDepth=0;
            if(p.templates!=null)foreach(var template in p.templates){
                if(template==null||template.category!=BuildingCategory.Industrial||
                   (template.uniquePerChunk&&template.allowMirroredPlots)||!DesignerPlotPacker.IsSpawnable(template))continue;
                bool turned=template.frontage==Frontage.East||template.frontage==Frontage.West;
                int width=(turned?template.height:template.width)*(template.allowMirroredPlots?2:1);
                int requiredDepth=turned?template.width:template.height;
                if(width*requiredDepth<=warehouseWidth*warehouseDepth)continue;
                warehouseWidth=width;warehouseDepth=requiredDepth;
            }
            var warehouseFit=new bool[c.blocks.Count];
            // Test real straight road frontage and usable depth, not just bounding
            // rectangles. A large but narrow or curved block is not a factory site.
            foreach(var away in Dirs){
                var right=new Vector2Int(away.y,-away.x);
                for(int line=0;line<N;line++){
                    int industrialRun=0,commercialRun=0,warehouseRun=0,last=-1;
                    for(int u=0;u<N;u++){
                        int v=right.x+right.y>0?u:N-1-u;
                        var f=away.x==0?new Vector2Int(v,line):new Vector2Int(line,v);
                        int id=c.blockIds[UrbanChunk.I(f)];
                        if(id<0||!UrbanChunkGenerator.RoadAccess(c,f,away,out _)){industrialRun=commercialRun=warehouseRun=0;last=-1;continue;}
                        if(id!=last){industrialRun=commercialRun=warehouseRun=0;last=id;}
                        int depth=0;
                        while(depth<Mathf.Max(18,warehouseDepth)){
                            var q=f+away*depth;if(!UrbanChunk.In(q)||c.blockIds[UrbanChunk.I(q)]!=id||!UrbanChunkGenerator.SafePlotCell(c,q,depth))break;
                            depth++;
                        }
                        warehouseRun=depth>=warehouseDepth?warehouseRun+1:0;
                        if(warehouseWidth>0&&warehouseRun>=warehouseWidth)warehouseFit[id]=true;
                        industrialRun=depth>=18?industrialRun+1:0;
                        commercialRun=depth>=12?commercialRun+1:0;
                        if(industrialRun>=12)c.blocks[id].industrialFit=true;
                        if(commercialRun>=6)c.blocks[id].commercialFit=true;
                    }
                }
            }
            int total=0;foreach(var b in c.blocks)total+=b.area;
            if(total==0)return;
            uint salt=unchecked((uint)c.seed*16777619u^(uint)c.coordinate.x*73856093u^(uint)c.coordinate.y*19349663u^0x71e57u);
            var rng=new System.Random((int)(salt&0x7fffffff));
            var noise=new float[c.blocks.Count];foreach(var b in c.blocks)noise[b.id]=(float)rng.NextDouble();
            float residential=Mathf.Max(0,p.residentialZoneWeight),commercial=Mathf.Max(0,p.commercialZoneWeight),industrial=Mathf.Max(0,p.industrialZoneWeight),green=Mathf.Max(0,p.greenZoneWeight);
            float sum=residential+commercial+industrial+green;if(sum<=0){residential=1;sum=1;}
            int remaining=c.blocks.Count;
            // A coherent industrial district grows from a feasible seed; further
            // districts are allowed if adjacent blocks cannot meet the target.
            void Allocate(UrbanZone zone,float weight,Func<UrbanBlock,bool> eligible,Func<UrbanBlock,float> score){
                if(weight<=0)return;float target=total*weight/sum;int assigned=0;
                while(assigned<target&&remaining>(residential>0?1:0)){
                    UrbanBlock best=null;float bestScore=float.NegativeInfinity;
                    foreach(var b in c.blocks){
                        if(b.zone!=UrbanZone.Residential||!eligible(b))continue;
                        float value=score(b)+noise[b.id]*.15f;
                        if(value>bestScore){best=b;bestScore=value;}
                    }
                    if(best==null)break;
                    best.zone=zone;assigned+=best.area;remaining--;
                }
            }
            int Adjacent(UrbanBlock b,UrbanZone zone){int n=0;foreach(int j in b.neighbours)if(c.blocks[j].zone==zone)n++;return n;}
            float cluster=Mathf.Clamp01(p.industrialClustering/100f);
            Allocate(UrbanZone.Industrial,industrial,b=>b.industrialFit||warehouseFit[b.id],
                b=>(warehouseFit[b.id]?3f:0f)+Mathf.Min(2,b.area/1500f)-b.mainRoadDistance/N+Adjacent(b,UrbanZone.Industrial)*cluster*5);
            Allocate(UrbanZone.Commercial,commercial,b=>b.commercialFit,
                b=>2-b.mainRoadDistance/45f+Adjacent(b,UrbanZone.Commercial)*.6f);
            Allocate(UrbanZone.Green,green,b=>true,
                b=>b.mainRoadDistance/N+Adjacent(b,UrbanZone.Green)*.3f+(b.commercialFit?0:.5f));
            foreach(var b in c.blocks){
                if(b.zone!=UrbanZone.Residential)continue;
                if(b.commercialFit&&rng.Next(100)<p.residentialCornerShopChance)b.cornerShop=true;
                if(b.industrialFit&&rng.Next(100)<p.lowDensityResidentialChance)b.zone=UrbanZone.LowDensity;
            }
        }

        public static UrbanBlock At(UrbanChunk c,Vector2Int cell){
            if(c.blockIds==null||!UrbanChunk.In(cell))return null;
            int id=c.blockIds[UrbanChunk.I(cell)];return id>=0?c.blocks[id]:null;
        }
        public static bool Allows(UrbanZone zone,BuildingCategory category,bool cornerShop=false){
            switch(zone){
                case UrbanZone.Industrial:return category==BuildingCategory.Industrial;
                case UrbanZone.Commercial:return category==BuildingCategory.Shop;
                case UrbanZone.Green:return false;
                case UrbanZone.LowDensity:
                    return category!=BuildingCategory.Industrial&&category!=BuildingCategory.Shop&&category!=BuildingCategory.Terraced||cornerShop&&category==BuildingCategory.Shop;
                case UrbanZone.Residential:
                    return category!=BuildingCategory.Industrial&&category!=BuildingCategory.Shop||cornerShop&&category==BuildingCategory.Shop;
                default:return true;
            }
        }
        public static Color Colour(UrbanZone zone){
            switch(zone){
                case UrbanZone.Residential:return new Color(.67f,.39f,.26f);
                case UrbanZone.LowDensity:return new Color(.82f,.62f,.43f);
                case UrbanZone.Commercial:return new Color(.85f,.68f,.23f);
                case UrbanZone.Industrial:return new Color(.40f,.56f,.73f);
                case UrbanZone.Green:return new Color(.31f,.61f,.33f);
                default:return new Color(.20f,.23f,.25f);
            }
        }
        public static string Summary(UrbanChunk c){
            var counts=new int[6];var area=new int[6];int total=0;
            foreach(var b in c.blocks){counts[(int)b.zone]++;area[(int)b.zone]+=b.area;total+=b.area;}
            string Part(UrbanZone z)=>counts[(int)z]+" ("+Mathf.RoundToInt(100f*area[(int)z]/Mathf.Max(1,total))+"%)";
            return c.blocks.Count+" blocks: residential "+Part(UrbanZone.Residential)+", low density "+Part(UrbanZone.LowDensity)+", commercial "+Part(UrbanZone.Commercial)+", industrial "+Part(UrbanZone.Industrial)+", green "+Part(UrbanZone.Green);
        }
    }
}
