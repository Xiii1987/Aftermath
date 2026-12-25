using System;
using System.Collections.Generic;
using UnityEngine;
using Aftermath.Buildings;
using Aftermath.BuildingWorkshop;
using static Aftermath.Prototype.TownshipPlan;
using static Aftermath.Prototype.Editor.TownshipBake;

namespace Aftermath.Prototype.Editor
{
    internal sealed partial class TownshipPlanner
    {
        sealed class Design
        {
            public BuildingTemplate asset;
            public string edge;
            public int weight;
            public int w,h,gap,min=1;
            public Use zone;
            public bool pair,mirror;
            public Vector2Int Norm(Vector2Int p) => UrbanSurfaceConnections.NormalCell(asset,p.x,p.y);
        }

        static int PartySide(Design d){
            var meta=d.asset.visualPrefab?d.asset.visualPrefab.GetComponent<WorkshopBuilding>():null;
            if(meta==null||meta.storeys==null||meta.storeys.Length==0||meta.storeys[0]?.walls==null)return 0;
            int side=0;
            foreach(var wall in meta.storeys[0].walls){
                if(wall==null||!wall.partyWall)continue;
                var a=d.Norm(wall.Start);var b=d.Norm(wall.Start-(wall.vertical?Vector2Int.right:Vector2Int.up));
                int next=a.x==-1||b.x==-1?-1:a.x==d.w||b.x==d.w?1:0;
                if(next==0||side!=0&&next!=side)return 0;side=next;
            }
            return side;
        }
        static string TerraceEdge(Design d){
            var meta=d.asset.visualPrefab?d.asset.visualPrefab.GetComponent<WorkshopBuilding>():null;
            if(!meta||meta.storeys==null||meta.storeys.Length==0)return null;
            var signature=new System.Text.StringBuilder();
            foreach(var level in meta.storeys){
                if(level?.walls==null)return null;
                var left=new SortedSet<int>();var right=new SortedSet<int>();
                foreach(var wall in level.walls){
                    if(wall==null||!wall.partyWall)continue;
                    var a=d.Norm(wall.Start);var b=d.Norm(wall.Start-(wall.vertical?Vector2Int.right:Vector2Int.up));
                    if(a.x==-1||b.x==-1)left.Add(Mathf.Clamp(Mathf.Min(a.y,b.y),0,d.h-1));
                    else if(a.x==d.w||b.x==d.w)right.Add(Mathf.Clamp(Mathf.Min(a.y,b.y),0,d.h-1));
                }
                if(!left.SetEquals(right))return null;
                if(signature.Length==0&&left.Count==0)return null;
                signature.Append('|').Append(string.Join(",",left));
            }
            return meta.storeyHeight+signature.ToString();
        }

        static Design Read(BuildingTemplate t)
        {
            if (!t || !UrbanBuildingVisuals.ValidPrefab(t) || !DesignerPlotPacker.IsSpawnable(t)) return null;
            bool sideways=t.frontage==Frontage.East || t.frontage==Frontage.West;
            var d=new Design { asset=t,w=sideways?t.height:t.width,h=sideways?t.width:t.height,
                zone=t.category==BuildingCategory.Shop?Use.Shops:t.category==BuildingCategory.Industrial?Use.Industry:Use.Housing };
            if (t.TerracedPlacement)
            {
                d.edge=TerraceEdge(d);
                if (d.edge==null || t.uniquePerChunk) return null;
                d.min=Mathf.Max(3,t.minimumTerraceLength);
                d.pair=t.allowMirroredPlots;
                if (d.pair && d.min%2==1) d.min++;
            }
            else if (t.allowMirroredPlots || t.category==BuildingCategory.SemiDetached)
            {
                int side=PartySide(d);
                if (t.uniquePerChunk || (side==0 && t.category==BuildingCategory.SemiDetached)) return null;
                d.min=2; d.pair=true; d.mirror=side<0;
                if (t.category==BuildingCategory.SemiDetached) d.gap=Mathf.Clamp(t.semiDetachedGap,1,8);
            }
            return d;
        }

        readonly List<Row> placed=new List<Row>();
        readonly HashSet<(int,BuildingTemplate)> exclusive=new HashSet<(int,BuildingTemplate)>();
        readonly List<Design> library=new List<Design>();
        readonly List<Design> choices=new List<Design>();
        readonly Dictionary<int,List<Plot>> footprints=new Dictionary<int,List<Plot>>();
        TownshipBake manifest;
        readonly Dictionary<BuildingTemplate,int> counts=new Dictionary<BuildingTemplate,int>();

        static bool Separated(Plot a, Plot b, Vector2 axis)
        {
            float Extent(Plot p) => .5f*(Mathf.Abs(Vector2.Dot(axis,p.along))*p.frontage+
                Mathf.Abs(Vector2.Dot(axis,Normal(p.along)))*p.depth);
            return Mathf.Abs(Vector2.Dot(a.centre-b.centre,axis))>=Extent(a)+Extent(b)+.05f;
        }

        bool Overlap(Plot lot,bool insert)
        {
            float pad=(lot.frontage+lot.depth)*.5f;
            for (int y=(int)(lot.centre.y-pad)/Bin;y<=(int)(lot.centre.y+pad)/Bin;y++)
            for (int x=(int)(lot.centre.x-pad)/Bin;x<=(int)(lot.centre.x+pad)/Bin;x++)
            {
                int key=y*100+x;
                if (!footprints.TryGetValue(key,out var others))
                {
                    if (!insert) continue;
                    footprints[key]=others=new List<Plot>();
                }
                if (insert) { others.Add(lot); continue; }
                foreach (var other in others)
                    if (!Separated(lot,other,lot.along) && !Separated(lot,other,Normal(lot.along)) &&
                        !Separated(lot,other,other.along) && !Separated(lot,other,Normal(other.along))) return true;
            }
            return false;
        }

        sealed class Street
        {
            readonly Vector2[] path;
            readonly float[] arc;
            public float Length=>arc[arc.Length-1];
            public Street(Vector2[] points)
            {
                path=points; arc=new float[points.Length];
                for(int i=1;i<points.Length;i++) arc[i]=arc[i-1]+Vector2.Distance(points[i-1],points[i]);
            }
            public Vector2 At(float metres)
            {
                int i=Array.BinarySearch(arc,metres);
                if (i>=0) return path[i];
                i=Mathf.Clamp(~i,1,path.Length-1);
                return Vector2.Lerp(path[i-1],path[i],Mathf.InverseLerp(arc[i-1],arc[i],metres));
            }
        }

        bool Fit(Street street,int id,float start,int side,Design d,int count,out float span)
        {
            Design[] mix=null;
            if (d.zone==Use.Housing && d.edge!=null)
            {
                // Keep a separate stream so cosmetic choices do not consume the layout RNG.
                var rng=new System.Random(unchecked(r.seed*397+id*731+side*19+Mathf.RoundToInt(start*100)));
                mix=new Design[count];
                mix[0]=d;
                int step=d.pair?2:1;
                if (d.pair) mix[1]=d;
                for(int j=step;j<count;j+=step)
                {
                    double total=0;
                    foreach(var candidate in library)
                    {
                        if (candidate.zone!=d.zone || candidate.edge!=d.edge || candidate.pair!=d.pair || candidate.min>count) continue;
                        if (j==step && candidate.asset==d.asset) continue;
                        double weight=Math.Max(1,candidate.weight);
                        total+=weight;
                        if (rng.NextDouble()*total<weight) mix[j]=candidate;
                    }
                    if (mix[j]==null) mix[j]=d;
                    if (d.pair) mix[j+1]=mix[j];
                }
                if (TryRow(street,id,start,side,d,count,mix,out span)) return true;
            }
            return TryRow(street,id,start,side,d,count,null,out span);
        }

        bool TryRow(Street street,int id,float start,int side,Design d,int count,Design[] mix,out float span)
        {
            span=2*d.gap;
            int depth=d.h;
            for(int j=0;j<count;j++)
            {
                var item=mix==null?d:mix[j];
                int limit=manifest.settings.weights?.Find(w=>w.template==item.asset)?.maximum??0;
                if (limit>0)
                {
                    counts.TryGetValue(item.asset,out int used);
                    for(int k=0;k<=j;k++) if ((mix==null?d:mix[k]).asset==item.asset) used++;
                    if (used>limit) return false;
                }
                span+=item.w;
                depth=Mathf.Max(depth,item.h);
            }
            if (span>220 || start+span>street.Length) return false;
            var a=street.At(start); var b=street.At(start+span);
            var right=(b-a).normalized*side;
            var away=Normal(right);
            var opt=manifest.settings;
            float lo=0,hi=0;
            for(float s=2;s<span;s+=2)
            {
                float delta=Vector2.Dot(street.At(start+s)-a,away);
                lo=Mathf.Min(lo,delta); hi=Mathf.Max(hi,delta);
            }
            if (hi-lo>opt.tolerance || (b-a).magnitude<span-.8f) return false;
            float reserve=ReserveWidth(roads[id].use);
            float apron=hi+Mathf.Max(opt.setback,Mathf.Ceil(reserve)-reserve+.25f)+r.rounding*.25f;
            float offset=Asphalt(r,roads[id].use)*.5f+r.pavement+apron;
            var front=(a+b)*.5f+away*offset;
            var lot=new Plot{centre=front+away*(depth*.5f),along=right,frontage=span,depth=depth,route=id,use=d.zone};
            int owner=manifest.Owner(lot.centre);
            if (d.asset.uniquePerChunk && exclusive.Contains((owner,d.asset))) return false;
            if (!Stamp(lot,false) || Overlap(lot,false)) return false;
            Overlap(lot,true); Stamp(lot,true);
            var row=new Row{owner=owner,route=id,count=count,width=d.w,depth=depth,span=span,gap=d.gap,
                origin=front-right*(span*.5f),right=right,pair=d.pair,firstMirrored=d.mirror,template=d.asset,
                apron=new float[(int)span+1]};
            // Sample the curved pavement along the common straight frontage.
            for (int x=0;x<row.apron.Length;x++)
            {
                float along=side>0 ? x : span-x;
                float delta=Vector2.Dot(street.At(start+along)-a,away);
                row.apron[x]=Mathf.Max(.2f,apron-delta+.4f);
            }
            if (mix!=null) row.members=Array.ConvertAll(mix,item=>item.asset);
            placed.Add(row);
            if (d.asset.uniquePerChunk) exclusive.Add((owner,d.asset));
            int cursor=d.gap;
            for(int j=0;j<count;j++)
            {
                var item=mix==null?d:mix[j];
                counts.TryGetValue(item.asset,out int already);
                counts[item.asset]=already+1;
                lot.frontage=item.w;
                lot.depth=item.h;
                lot.centre=row.origin+right*(cursor+.5f*item.w)+away*(item.h*.5f);
                cursor+=item.w;
                plots.Add(lot);
            }
            return true;
        }

        void Pack(int id,int side,Street street)
        {
            var opt=manifest.settings;
            var use=roads[id].use;
            for(float s=4;s<street.Length-4;)
            {
                var p=street.At(s);
                Use zone=Zone(p,use);
                if (zone==Use.Green || Range(0,1)>=Density(p)*(zone==Use.Housing?2.2f:4) || Range(0,100)>=opt.fill)
                { s+=6; continue; }
                choices.Clear();
                bool terrace=Range(0,100)<opt.terraceChance;
                foreach(var d in library)
                    if (d.zone==zone && d.w*d.min+2*d.gap<=street.Length-s) choices.Add(d);
                float Weight(Design d) => Mathf.Max(1,d.weight)*(terrace==d.asset.TerracedPlacement?4f:1f);
                float advance=0;
                while(choices.Count>0 && advance==0)
                {
                    float total=0;
                    foreach(var d in choices) total+=Weight(d);
                    float pick=Range(0,total);
                    int i=0;
                    while(i<choices.Count-1 && (pick-=Weight(choices[i]))>0) i++;
                    var candidate=choices[i]; choices.RemoveAt(i);
                    int step=candidate.pair?2:1;
                    int extra=candidate.asset.TerracedPlacement ? (int)Range(0,4)*step : 0;
                    for(int n=candidate.min+extra;n>=candidate.min;n-=step)
                        if (Fit(street,id,s,side,candidate,n,out float used)) { advance=used+Range(.35f,1.6f); break; }
                }
                if (advance==0) { manifest.unfilled++; advance=4; }
                s+=advance;
            }
        }

        void Lamps(int id,Street street)
        {
            var opt=manifest.settings;
            if (!opt.lights) return;
            var use=roads[id].use;
            float spacing=opt.spacing[4-Priority(use)];
            if (spacing<1) return;
            // Project each actual plot boundary to the pavement along the row normal.
            // The apron overlaps the pavement by .4 m. Never fall back to mid-frontage.
            var candidates=new List<(Vector2 point,Vector2 inward)>();
            foreach(var row in manifest.rows)
            {
                if(row.route!=id) continue;
                int x=row.gap;
                for(int j=0;j<=row.count;j++)
                {
                    var edge=row.origin+row.right*x;
                    var point=edge-row.Away*(row.apron[x]-.4f+r.pavement*.4f);
                    candidates.Add((point,-row.Away));
                    if(j<row.count) x+=Row.WidthOf(row.At(j));
                }
            }
            for(float s=spacing*.5f;s<street.Length-5;s+=spacing)
            {
                var target=street.At(s);
                float best=spacing*spacing*.36f+100;
                int pick=-1;
                for(int j=0;j<candidates.Count;j++)
                {
                    float d=(target-candidates[j].point).sqrMagnitude;
                    if(d<best){ pick=j; best=d; }
                }
                if(pick<0) continue;
                var (at,direction)=candidates[pick];
                candidates.RemoveAt(pick);
                if (!Inside(at)) continue;
                int owner=manifest.Owner(at);
                bool clear=true;
                foreach(int other in manifest.slices[owner].routes)
                {
                    if (other==id) continue;
                    foreach(var point in roads[other].points)
                        if ((point-at).sqrMagnitude<144) { clear=false; break; }
                    if (!clear) break;
                }
                if (!clear) continue;
                manifest.slices[owner].lamps.Add(new Lamp{point=at,inward=direction});
                manifest.lampCount++;
            }
        }

        // Bake tree choices from the same metre mask as the frontage pass.
        // Copy only the compact placements into the manifest.
        void Trees(int i)
        {
            if (!manifest.settings.trees || !manifest.settings.surfaces.decorations) return;
            var cfg=manifest.settings.surfaces.decorations;
            if (!cfg.enableDecorations || !cfg.enableTrees || cfg.trees==null) return;
            int ox=i%Across*ChunkSize,oy=i/Across*ChunkSize;
            var trees=manifest.slices[i].trees;
            bool Eligible(Vector2Int cell)
            {
                int x=ox+cell.x,y=oy+cell.y;
                return (uint)x<Size && (uint)y<Size && !occupied[y*Size+x];
            }
            double total=0;
            foreach(var v in cfg.trees)if(v!=null&&v.prefab&&v.weight>0)total+=v.weight;
            if(total<=0)return;
            var random=new System.Random(unchecked(r.seed*16777619^(i%Across)*73856093^(i/Across)*19349663^19319));
            int n=ChunkSize,clear=Mathf.Clamp(cfg.treeClearance,0,20);
            float spacing=Mathf.Max(1,cfg.treeSpacing);
            for(int y=0;y<n;y++)for(int x=0;x<n;x++){
                var cell=new Vector2Int(x,y);
                if(!Eligible(cell)||random.NextDouble()>=cfg.treeDensity)continue;
                bool fit=true;
                for(int dy=-clear;dy<=clear&&fit;dy++)for(int dx=-clear;dx<=clear;dx++)
                    if(!Eligible(cell+new Vector2Int(dx,dy))){fit=false;break;}
                if(!fit)continue;
                foreach(var tree in trees)if((tree.cell-cell).sqrMagnitude<spacing*spacing){fit=false;break;}
                if(!fit)continue;
                double roll=random.NextDouble()*total;
                UrbanDecorationLibrary.TreeVariant selected=null;
                foreach(var v in cfg.trees){
                    if(v==null||!v.prefab||v.weight<=0)continue;
                    selected=v;roll-=v.weight;if(roll<0)break;
                }
                if(selected==null)continue;
                float scale=Mathf.Lerp(Mathf.Max(.1f,cfg.treeMinScale),Mathf.Max(.1f,cfg.treeMaxScale),(float)random.NextDouble());
                trees.Add(new UrbanTreePlacement{cell=cell,prefab=selected.prefab,scale=scale,height=selected.height*scale,yaw=(float)random.NextDouble()*360});
            }
        }

        public void Refresh(TownshipBake data,int layer)
        {
            manifest=data;
            if(roads.Count==0)
            {
                roads.AddRange(data.plan.routes);
                if(layer==3)
                {
                    ReserveRoads();
                    foreach(var row in data.rows)
                        Stamp(new Plot{centre=row.origin+(row.right*row.span+row.Away*row.depth)*.5f,
                            along=row.right,frontage=row.span,depth=row.depth,use=Use.Housing},true);
                }
            }
            if(layer==3)
                for(int i=0;i<Total;i++){ data.slices[i].trees.Clear(); Trees(i); }
            if(layer==4)
            {
                data.lampCount=0;
                foreach(var slice in data.slices) slice.lamps.Clear();
                for(int i=0;i<roads.Count;i++) Lamps(i,new Street(roads[i].points));
            }
        }

        public void Resolve(TownshipBake bake,bool buildDetails=true)
        {
            manifest=bake;
            bake.slices=new Slice[Total];
            roads.AddRange(bake.plan.routes);
            districts.AddRange(bake.plan.districts);
            foreach(var t in bake.settings.catalogue)
            {
                var d=Read(t);
                if (d==null || d.h>bake.settings.depth) bake.rejectedTemplates++;
                else if ((d.weight=bake.settings.WeightOf(t))>0) library.Add(d);
            }
            if (library.Count==0) throw new InvalidOperationException("No eligible Workshop templates. Import the profile or refresh published templates and check maximum depth.");
            ReserveRoads();
            for(int i=0;i<Total;i++)
            {
                var slice=bake.slices[i]=new Slice();
                var origin=bake.Origin(i);
                var area=new Rect(origin.x-40,origin.y-40,ChunkSize+80,ChunkSize+80);
                for(int j=0;j<roads.Count;j++)
                    if (Array.Exists(roads[j].points,p=>area.Contains(p))) slice.routes.Add(j);
            }
            for(int i=0;i<roads.Count;i++)
            {
                var street=new Street(roads[i].points);
                Pack(i,1,street); Pack(i,-1,street);
            }
            bake.rows=placed.ToArray();
            for(int i=0;i<placed.Count;i++)
            {
                var row=placed[i];
                Vector2 centre=row.origin+(row.right*row.span+row.Away*row.depth)*.5f;
                Vector2 extent=new Vector2(Mathf.Abs(row.right.x)*row.span+Mathf.Abs(row.right.y)*row.depth,
                    Mathf.Abs(row.right.y)*row.span+Mathf.Abs(row.right.x)*row.depth)*.5f+Vector2.one*5;
                int min=manifest.Owner(centre-extent),max=manifest.Owner(centre+extent);
                for(int y=min/Across;y<=max/Across;y++)
                for(int x=min%Across;x<=max%Across;x++) bake.slices[y*Across+x].rows.Add(i);
            }
            if(buildDetails)
            {
                Refresh(bake,3);
                Refresh(bake,4);
            }
            Export(bake.plan);
        }
    }
}
