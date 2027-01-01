using System;
using System.Collections.Generic;
using UnityEngine;
using static Aftermath.Prototype.TownshipPlan;

namespace Aftermath.Prototype.Editor
{
    // Grow routes in metres. The 125m storage boundaries never enter the layout rules.
    internal sealed partial class TownshipPlanner
    {
        readonly int Size,Width,Across,Total,Columns;
        readonly float scale;
        const int Bin = 50;
        readonly List<Vector2>[] nearby;
        readonly List<Route> roads = new List<Route>();
        readonly List<Plot> plots = new List<Plot>();
        readonly List<District> districts = new List<District>();
        readonly Rules r;
        readonly TownshipRiver river;
        readonly Vector2 core;
        readonly Use[] map;
        readonly bool[] occupied;
        uint state;

        public TownshipPlanner(Rules rules)
        {
            r = rules;
            river=TownshipRiver.Generate(r);
            Across=r.Across;
            Total=r.Total;
            Size=r.Size;
            scale=Size/2000f;
            Width=Across*Cells;
            Columns=Size/Bin;
            nearby=new List<Vector2>[Columns*Columns];
            map=new Use[Width*Width];
            occupied=new bool[Size*Size];
            if (r.mains<1) throw new ArgumentException("Township needs a main road.");
            state = unchecked((uint)r.seed * 2654435761u + 12345u);
            core = new Vector2(Range(850,1150), Range(850,1150))*scale;
        }

        float Range(float lo, float hi)
        {
            state = unchecked(state * 1664525u + 1013904223u);
            return lo + (hi-lo) * ((state >> 8) / 16777216f);
        }

        float Density(Vector2 p) => r.density * Mathf.Clamp01(1 - (p-core).magnitude*r.falloff/(1190*scale));
        static Vector2 Normal(Vector2 v) => new Vector2(-v.y,v.x);
        static Vector2 Turn(Vector2 v, float a) => v*Mathf.Cos(a) + Normal(v)*Mathf.Sin(a);
        bool Inside(Vector2 p) => p.x>=0 && p.y>=0 && p.x<Size && p.y<Size;

        Vector2 Nearest(Vector2 p, float radius)
        {
            Vector2 best = new Vector2(-500,-500);
            float limit = radius*radius;
            for (int y=Mathf.Max(0,(int)(p.y-radius)/Bin); y<=Mathf.Min(Columns-1,(int)(p.y+radius)/Bin); y++)
            for (int x=Mathf.Max(0,(int)(p.x-radius)/Bin); x<=Mathf.Min(Columns-1,(int)(p.x+radius)/Bin); x++)
            {
                var bucket = nearby[y*Columns+x];
                if (bucket == null) continue;
                foreach (var q in bucket)
                {
                    float dist = (q-p).sqrMagnitude;
                    if (dist < limit) { best=q; limit=dist; }
                }
            }
            return best;
        }

        // Buffer the entire street, including pavement and the rounded end of a close.
        // With <=8m between stations, this also covers the unsampled bank between them.
        bool CrossRiver(List<Vector2> path,Use use,Route route)
        {
            float margin=ReserveWidth(use)*1.55f+5;
            int first=path.FindIndex(p=>river.Clearance(p)<margin);
            if(first<0)return true;
            if(use!=Use.Arterial && use!=Use.Secondary || first==0)return false;
            int end=path.FindLastIndex(p=>river.Clearance(p)<margin)+1;
            if(end>=path.Count)return false;
            int begin=first-1;
            var a=path[begin]; var b=path[end];
            var dir=(b-a).normalized;
            if((a.x<river.Banks(a.y).x)==(b.x<river.Banks(b.y).x) || Mathf.Abs(dir.x)<.8f)return false;
            for(int i=first;i<end;i++)
                if(river.Clearance(path[i])>=margin)return false;
            if(begin>0 && Vector2.Dot(dir,(a-path[begin-1]).normalized)<.7f ||
                end+1<path.Count && Vector2.Dot(dir,(path[end+1]-b).normalized)<.7f)return false;
            int steps=Mathf.CeilToInt((b-a).magnitude/6);
            var span=new List<Vector2>();
            for(int i=0;i<=steps;i++)
            {
                var p=Vector2.Lerp(a,b,i/(float)steps);
                if(p.y<margin || p.y>Size-margin ||
                    (Nearest(p,margin+10)-p).sqrMagnitude<(margin+10)*(margin+10))return false;
                if(i>0 && i<steps)span.Add(p);
            }
            path.RemoveRange(first,end-first);
            path.InsertRange(first,span);
            route.bridgeStart=a; route.bridgeEnd=b;
            return true;
        }

        bool Add(List<Vector2> path, Use use)
        {
            var route=new Route{use=use};
            if(river.Active)
            {
                if(path.Count<5 || !CrossRiver(path,use,route))return false;
                foreach(var other in roads)
                {
                    if(!other.HasBridge)continue;
                    var d=other.bridgeEnd-other.bridgeStart;
                    float limit=ReserveWidth(use)+ReserveWidth(other.use)+5;
                    foreach(var p in path)
                    {
                        var v=p-other.bridgeStart;
                        if((v-d*Mathf.Clamp01(Vector2.Dot(v,d)/d.sqrMagnitude)).sqrMagnitude<limit*limit)return false;
                    }
                }
            }
            route.points=path.ToArray();
            roads.Add(route);
            foreach (var p in path)
            {
                int index = (int)p.y/Bin*Columns+(int)p.x/Bin;
                if (nearby[index]==null) nearby[index]=new List<Vector2>();
                nearby[index].Add(p);
            }
            return true;
        }

        void ThroughRoads()
        {
            float bearing = Range(0,Mathf.PI);
            for (int i=0;i<r.mains;i++)
            {
                var axis = Turn(Vector2.right,bearing + i*Mathf.PI/r.mains + Range(-.14f,.14f));
                var lateral = Normal(axis);
                float offset = i==0 ? 0 : Range(-260,260);
                float phase = Range(-3,3);
                var path = new List<Vector2>();
                for (int t=-1800;t<=1800;t+=6)
                {
                    float wave = 105*Mathf.Sin(t/290f+phase)+32*Mathf.Sin(t/116f-phase);
                    var p = core+axis*t+lateral*((offset+r.bend*wave)*scale);
                    if (Inside(p)) path.Add(p);
                    else if (path.Count>0)
                    {
                        if (t>=0) break;
                        path.Clear();
                    }
                }
                if(river.Active && i==0)path.Clear(); // Guarantee a through crossing on the first trunk.
                if(Add(path,Use.Arterial))continue;
                for(int attempt=0;attempt<32;attempt++)
                {
                    path.Clear();
                    float y=attempt==0 && i==0 ? core.y : Range(.09f,.91f)*Size;
                    float slope=Range(-.32f,.32f);
                    for(int x=1;x<Size;x+=6)
                    {
                        float t=x-Size*.5f;
                        var p=new Vector2(x,y+slope*t+scale*r.bend*35*Mathf.Sin(t/160+phase));
                        if(Inside(p))path.Add(p);
                    }
                    if(path.Count>0 && path[0].x<5 && path[path.Count-1].x>Size-8 && Add(path,Use.Arterial))break;
                }
            }
        }

        // Offset T junctions, then follow a changing heading until a link or a close.
        void Grow(int target, Use use)
        {
            bool local = use==Use.Local;
            var starts = new List<Vector2>();
            int made = 0;
            for (int attempt=0;attempt<target*35 && made<target;attempt++)
            {
                var parent = roads[(int)Range(0,roads.Count)].points;
                int k = (int)Range(2,parent.Length-2);
                var start = parent[k];
                if (!local && (start-core).magnitude>730*scale) continue;
                if (local && Range(0,1)>Density(start)) continue;
                bool crowded = false;
                foreach (var j in starts)
                    if ((j-start).magnitude<r.spacing*.78f) { crowded=true; break; }
                if (crowded) continue;
                var tangent = (parent[k+1]-parent[k-1]).normalized;
                var dir = Turn(Normal(tangent),Range(-.38f,.38f)) * (Range(0,1)<.5f ? -1 : 1);
                float curve = Range(-1,1);
                bool close = local && Range(0,1)<r.closes;
                float length = local ? r.length*Range(.6f,1.6f) : use==Use.Link ? Range(230,490) : Range(440,960);
                if (local && r.layout==Layout.ShortCloses) close=true;
                if (close) length = Mathf.Min(length,Range(68,142));
                if (local && r.layout==Layout.Crescents && !close)
                    curve = curve<0 ? -1.15f : 1.15f;
                var path = new List<Vector2> { start };
                var p = start;
                for (int s=8;s<=length;s+=8)
                {
                    if (s>24)
                    {
                        float rate = local ? .105f : .042f;
                        dir = Turn(dir,rate*r.bend*(curve+.58f*Mathf.Sin(s/45f)));
                        if (s%120==0 && (!local || r.layout!=Layout.Crescents)) curve=Range(-1,1);
                    }
                    p += dir*8;
                    if (!Inside(p)) break;
                    var q = Nearest(p,r.spacing);
                    float gap = (p-q).magnitude;
                    if (s>32 && gap<r.spacing*.80f && (q-start).magnitude>r.spacing*.55f)
                    {
                        if (!close && Vector2.Dot(q-p,dir)>gap*.68f && s>=56)
                        {
                            int steps = Mathf.CeilToInt(gap/8);
                            path.Add(p);
                            for (int a=1;a<=steps;a++) path.Add(Vector2.Lerp(p,q,a/(float)steps));
                        }
                        break;
                    }
                    if (s>64 && (p-start).magnitude<48) break;
                    path.Add(p);
                }
                if (path.Count<(local ? 8 : 20)) continue;
                if(!Add(path,use))continue;
                starts.Add(start);
                made++;
            }
        }

        void PlaceDistricts(Use use, int count, float radius)
        {
            bool shops = use==Use.Shops;
            for (int i=0;i<count;i++)
            {
                float best = float.MaxValue;
                Vector2 chosen = Vector2.zero;
                foreach (var road in roads)
                {
                    if (road.use==Use.Local) continue;
                    for (int k=0;k<road.points.Length;k+=5)
                    {
                        var p = road.points[k];
                        if(river.Active && river.Clearance(p)<12)continue;
                        if (p.x<radius || p.y<radius || p.x>Size-radius || p.y>Size-radius) continue;
                        float score = Mathf.Abs((p-core).magnitude-(shops ? (i==0 ? 0 : 405) : 645)*scale)+Range(0,150);
                        foreach (var d in districts)
                            if ((d.centre-p).magnitude<radius+d.radius) score+=10000;
                        if (score<best) { chosen=p; best=score; }
                    }
                }
                if (best>=10000) break;
                districts.Add(new District { use=use, centre=chosen, radius=radius });
            }
        }

        Use Zone(Vector2 p, Use road)
        {
            foreach (var d in districts)
            {
                float weight = d.use==Use.Shops ? r.shops : r.industry;
                float factor = Mathf.Clamp(1.55f*weight/(weight+r.housing*.14f+1),.35f,1.2f);
                if (d.use==Use.Shops && road==Use.Local) factor*=.52f;
                if ((p-d.centre).magnitude<d.radius*factor) return d.use;
            }
            if (r.shops>0 && r.centres>0 && Range(0,1)<r.mixed) return Use.Shops;
            return r.housing>0 ? Use.Housing : Use.Green;
        }

        void Paint(int x,int y,Use use)
        {
            occupied[y*Size+x]=true;
            int index=y/Metres*Width+x/Metres;
            var old=map[index];
            if (old==Use.Green || (old==Use.Link && (use==Use.Arterial || use==Use.Secondary)) ||
                (old!=Use.Link && (use==Use.Link ? (int)old>=3 : (int)use<(int)old))) map[index]=use;
        }

        // Reject an entire oriented lot on contact with a road or an earlier garden.
        bool FitsBoundary(Plot lot)
        {
            // Project the whole oriented plot onto both map axes, including
            // the garden and the full frontage of a joined row.
            var a=lot.along;
            float x=(Mathf.Abs(a.x)*lot.frontage+Mathf.Abs(a.y)*lot.depth)*.5f+r.plotBuffer;
            float y=(Mathf.Abs(a.y)*lot.frontage+Mathf.Abs(a.x)*lot.depth)*.5f+r.plotBuffer;
            return lot.centre.x>=x && lot.centre.x<=Size-x &&
                   lot.centre.y>=y && lot.centre.y<=Size-y;
        }

        bool Stamp(Plot lot, bool write)
        {
            if(!FitsBoundary(lot)) return false;
            float w=lot.frontage*.5f, h=lot.depth*.5f;
            var normal=Normal(lot.along);
            int span=Mathf.CeilToInt(Mathf.Sqrt(w*w+h*h))+1;
            for (int y=(int)lot.centre.y-span;y<=(int)lot.centre.y+span;y++)
            for (int x=(int)lot.centre.x-span;x<=(int)lot.centre.x+span;x++)
            {
                var delta = new Vector2(x+.5f,y+.5f)-lot.centre;
                if (Mathf.Abs(Vector2.Dot(delta,lot.along))>=w-.0005f || Mathf.Abs(Vector2.Dot(delta,normal))>=h-.0005f) continue;
                if ((uint)x>=Size || (uint)y>=Size || occupied[y*Size+x]) return false;
                if (write) Paint(x,y,lot.use);
            }
            return true;
        }

        float ReserveWidth(Use use) => Asphalt(r,use)*.5f+r.pavement+r.rounding*.25f;

        void Frontages(int index, int side)
        {
            var road=roads[index];
            var line=road.points;
            float distance=0, next=6;
            for (int i=1;i<line.Length;i++)
            {
                var segment=line[i]-line[i-1];
                distance+=segment.magnitude;
                if (distance<next) continue;
                var along=segment.normalized;
                var p=line[i]-along*(distance-next);
                var zone=Zone(p,road.use);
                float width=zone==Use.Industry ? Range(21,34) : zone==Use.Housing ? Range(r.frontage-2,r.frontage+2) : Range(7,11);
                float depth=zone==Use.Industry ? 30 : zone==Use.Shops ? 15 : r.gardenDepth;
                next+=width+1.2f;
                float chance=Density(p)*(zone==Use.Housing ? 2.2f : 4);
                if (zone==Use.Green || Range(0,1)>=chance) continue;
                var centre=p+Normal(along)*(side*(ReserveWidth(road.use)+depth*.5f+1.2f));
                var lot=new Plot { centre=centre, frontage=width, depth=depth, along=along, use=zone, route=index };
                if (!Stamp(lot,false)) continue;
                Stamp(lot,true);
                plots.Add(lot);
            }
        }

        [UnityEditor.MenuItem("Aftermath/Checks/Township layouts")]
        static void CheckLayouts()
        {
            var a=ScriptableObject.CreateInstance<TownshipPlan>();
            var b=ScriptableObject.CreateInstance<TownshipPlan>();
            try
            {
                foreach (var settings in new[] {
                    new Rules { chunksAcross=4 }, new Rules { chunksAcross=8 },
                    new Rules { seed=5616, chunksAcross=8, enableRiver=true },
                    new Rules(), new Rules { seed=11588, layout=Layout.Crescents },
                    new Rules { mains=1, feeders=0, streets=0, density=0 },
                    new Rules { seed=-1, mains=4, layout=Layout.ShortCloses, industry=0, shops=0 }
                })
                {
                    a.rules=b.rules=settings;
                    var planner=new TownshipPlanner(settings);
                    planner.Build(a);
                    new TownshipPlanner(settings).Build(b);
                    if (JsonUtility.ToJson(a)!=JsonUtility.ToJson(b) ||
                        Array.FindAll(a.routes,x=>x.use==Use.Arterial).Length!=settings.mains ||
                        a.chunks.Length!=settings.Total || (settings.density==0 && a.plots.Length!=0))
                        throw new InvalidOperationException("Township regression at seed "+settings.seed);
                    new TownshipPlanner(settings).Build(b,null,true);
                    if(b.plots.Length!=0 || b.routes.Length!=a.routes.Length)
                        throw new InvalidOperationException("Road preview included estates or lost roads.");
                    new TownshipPlanner(settings).Build(b,b.routes);
                    for(int i=0;i<a.routes.Length;i++)
                    {
                        var original=a.routes[i]; var updated=b.routes[i];
                        if(original.use!=updated.use || original.points.Length!=updated.points.Length)
                            throw new InvalidOperationException("Estates replaced road geometry.");
                        for(int j=0;j<original.points.Length;j++)
                            if(original.points[j]!=updated.points[j]) throw new InvalidOperationException("Estates moved road points.");
                    }
                    if(settings.enableRiver)
                    {
                        if(!a.river.Active || !Array.Exists(a.routes,x=>x.HasBridge))
                            throw new InvalidOperationException("Missing river crossing");
                        foreach(var road in a.routes)
                        {
                            if(road.HasBridge && (road.use!=Use.Arterial && road.use!=Use.Secondary ||
                                a.river.Clearance(road.bridgeStart)<5 || a.river.Clearance(road.bridgeEnd)<5))
                                throw new InvalidOperationException("Invalid bridge approaches");
                            float outer=Asphalt(settings,road.use)*.5f+settings.pavement;
                            var span=road.bridgeEnd-road.bridgeStart;
                            for(int i=1;i<road.points.Length;i++)
                            for(int j=0;j<=8;j++)
                            {
                                var p=Vector2.Lerp(road.points[i-1],road.points[i],j/8f);
                                if(a.river.Clearance(p)>outer)continue;
                                var v=p-road.bridgeStart;
                                if(!road.HasBridge || (v-span*Mathf.Clamp01(Vector2.Dot(v,span)/span.sqrMagnitude)).magnitude>.001f)
                                    throw new InvalidOperationException("Unbridged water contact");
                            }
                        }
                    }
                    var points=new HashSet<Vector2>();
                    foreach (var route in a.routes)
                    {
                        if (route.points.Length<2 || (route.use!=Use.Arterial && !points.Contains(route.points[0])))
                            throw new InvalidOperationException("Missing parent junction");
                        foreach (var p in route.points)
                        {
                            if (!planner.Inside(p)) throw new InvalidOperationException("Route outside town");
                            points.Add(p);
                        }
                    }
                    foreach (var plot in a.plots)
                        if (!planner.FitsBoundary(plot) || plot.route>=a.routes.Length ||
                            (settings.industry==0 && plot.use==Use.Industry) ||
                            (settings.shops==0 && plot.use==Use.Shops))
                            throw new InvalidOperationException("Invalid plot");
                }
                Debug.Log("Township layout checks passed.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(a);
                UnityEngine.Object.DestroyImmediate(b);
            }
        }

        public void Build(TownshipPlan output, Route[] preserve=null, bool roadsOnly=false)
        {
            output.river=river;
            if (preserve!=null) roads.AddRange(preserve);
            else
            {
            ThroughRoads();
            Grow(r.feeders,Use.Secondary);
            Grow(r.links,Use.Link);
            Grow(r.streets,Use.Local);
            }
            if (roadsOnly) { ReserveRoads(); Export(output); return; }
            if (r.shops>0) PlaceDistricts(Use.Shops,r.centres,r.retailRadius);
            if (r.industry>0) PlaceDistricts(Use.Industry,r.estates,r.industrialRadius);
            ReserveRoads();
            for (int i=0;i<roads.Count;i++) { Frontages(i,1); Frontages(i,-1); }
            Export(output);
        }

        void ReserveRoads()
        {
            if(river.Active)
            for(int y=0;y<Size;y++)
            {
                var b=river.Banks(y+.5f);
                for(int x=(int)b.x-4;x<=b.y+4;x++)occupied[y*Size+x]=true;
            }
            foreach (var road in roads)
            {
                int radius=Mathf.CeilToInt(ReserveWidth(road.use));
                for (int i=1;i<road.points.Length;i++)
                for (int j=0;j<=4;j++)
                {
                    var p=Vector2.Lerp(road.points[i-1],road.points[i],j*.25f);
                    if (road.use==Use.Local && !road.plainLocalEnd && i==road.points.Length-1 && j==4) radius+=3;
                    for (int y=(int)p.y-radius;y<=(int)p.y+radius;y++)
                    for (int x=(int)p.x-radius;x<=(int)p.x+radius;x++)
                        if ((uint)x<Size && (uint)y<Size && (new Vector2(x+.5f,y+.5f)-p).sqrMagnitude<=radius*radius)
                            Paint(x,y,road.use);
                }
            }
        }

        void Export(TownshipPlan output)
        {
            output.routes=roads.ToArray();
            output.plots=plots.ToArray();
            output.districts=districts.ToArray();
            output.chunks=new Chunk[Across*Across];
            for (int i=0;i<output.chunks.Length;i++)
            {
                var chunk=output.chunks[i]=new Chunk();
                for (int j=0;j<Cells*Cells;j++)
                    chunk.cells[j]=(byte)map[(i/Across*Cells+j/Cells)*Width+i%Across*Cells+j%Cells];
            }
        }
    }
}
