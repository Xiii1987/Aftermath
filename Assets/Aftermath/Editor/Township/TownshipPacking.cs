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

        // Original footprint, including legacy rectangular rear extensions.
        static Plot Parcel(Row row,float extra) => new Plot {
            centre=row.origin+(row.right*row.span+row.Away*(row.depth+extra))*.5f,
            along=row.right,frontage=row.span,depth=row.depth+extra,use=Use.Housing
        };

        void ReserveGarden(Row row)
        {
            var lot=Parcel(row,row.garden);
            float radius=(lot.frontage+lot.depth)*.5f+row.GardenPadding;
            for(int y=Mathf.Max(0,(int)(lot.centre.y-radius));y<Size && y<=lot.centre.y+radius;y++)
            for(int x=Mathf.Max(0,(int)(lot.centre.x-radius));x<Size && x<=lot.centre.x+radius;x++)
            {
                var d=new Vector2(x+.5f,y+.5f)-lot.centre;
                float along=Vector2.Dot(d,row.right)+row.span*.5f;
                float depth=Vector2.Dot(d,row.Away)+lot.depth*.5f;
                if(TownshipPayload.InGarden(row.gardens,new Vector2(along,depth))||(along>=0 && along<=row.span && depth>=0 &&
                   depth<=row.depth+TownshipPayload.GardenAt(row.garden,row.rearFit,along))||
                   (row.sideJoins!=null&&Array.Exists(row.sideJoins,j=>j.Contains(new Vector2(along,depth)))))
                    occupied[y*Size+x]=true;
            }
        }

        // Validation of older saved bakes only. New plans use per-panel permissions.
        internal static int GardenLimit(Row row,out bool continuous)
        {
            continuous=true;
            int limit=5;
            for(int j=0;j<row.count;j++){
                var t=row.At(j);
                if(!t.allowRearExpansion || t.category==BuildingCategory.Shop ||
                   t.category==BuildingCategory.Industrial || t.category==BuildingCategory.Other || t.boundaries==null)return 0;
                limit=Mathf.Min(limit,t.extraRearTiles);
                int w=Row.WidthOf(t),h=Row.DepthOf(t),covered=0;
                if(h!=row.depth)continuous=false;
                foreach(var panel in t.boundaries){
                    if(panel==null || !panel.Model || panel.kind==BoundaryKind.Bollard)continue;
                    for(int k=0;k<panel.span;k++){
                        panel.Cells(k,out var a,out var b);
                        a=UrbanSurfaceConnections.NormalCell(t,a.x,a.y);
                        b=UrbanSurfaceConnections.NormalCell(t,b.x,b.y);
                        if(Mathf.Max(a.y,b.y)==h){
                            if(panel.kind!=BoundaryKind.Fence || !panel.expandable)return 0;
                            covered++;
                            // A movable rear run can be retained or replaced by
                            // a single shared fence. Only its attached side ends
                            // require Extendable permission.
                        }else if(a.y==h-1 && b.y==a.y && (Mathf.Min(a.x,b.x)<0 || Mathf.Max(a.x,b.x)==w)){
                            if(panel.kind!=BoundaryKind.Fence || !panel.extendable)return 0;
                        }
                    }
                }
                if(covered==0)return 0;
                if(covered!=w)continuous=false;
            }
            return Mathf.Max(0,limit);
        }

        internal static bool SideRun(Row row,bool right,out int x,out int from,out int allowance){
            x=(int)(right?row.span-row.gap:row.gap);from=0;allowance=0;
            int j=right?row.count-1:0;
            var t=row.At(j);int w=Row.WidthOf(t),h=Row.DepthOf(t);
            if(t.category==BuildingCategory.Shop||t.category==BuildingCategory.Industrial||
                t.category==BuildingCategory.Other||t.boundaries==null||h!=row.depth)return false;
            bool mirror=row.pair&&((j%2==1)^row.firstMirrored);
            int side=right!=mirror?w:0;
            var units=new BuildingBoundary[h];
            foreach(var panel in t.boundaries){
                if(panel==null||panel.kind==BoundaryKind.Bollard||!panel.Model)continue;
                for(int n=0;n<panel.span;n++){
                    panel.Cells(n,out var a,out var b);
                    a=UrbanSurfaceConnections.NormalCell(t,a.x,a.y);
                    b=UrbanSurfaceConnections.NormalCell(t,b.x,b.y);
                    if(a.y==b.y&&a.y>=0&&a.y<h&&Mathf.Max(a.x,b.x)==side)
                        units[a.y]=panel;
                }
            }
            var end=units[h-1];
            if(end==null||end.kind!=BoundaryKind.Fence)return false;
            from=h-1;
            while(from>0&&units[from-1]!=null&&units[from-1].kind==BoundaryKind.Fence&&
                 units[from-1].style==end.style&&units[from-1].flipDirection==end.flipDirection)from--;
            var meta=t.visualPrefab?t.visualPrefab.GetComponent<WorkshopBuilding>():null;
            if(meta&&meta.storeys!=null&&meta.storeys.Length>0&&meta.storeys[0]?.walls!=null)
                foreach(var wall in meta.storeys[0].walls){
                    if(wall==null)continue;
                    var a=UrbanSurfaceConnections.NormalCell(t,wall.x,wall.y);
                    var raw=wall.Start-(wall.vertical?Vector2Int.right:Vector2Int.up);
                    var b=UrbanSurfaceConnections.NormalCell(t,raw.x,raw.y);
                    if(a.y==b.y&&Mathf.Max(a.x,b.x)==side&&a.y>=from&&a.y<h)
                        from=Mathf.Max(from,a.y+1);
                }
            if(from>=h)return false;
            if(end.extendable||end.expandable)
                allowance=Mathf.Clamp(t.allowSideExpansion?t.extraSideTiles:
                    t.allowRearExpansion?t.extraRearTiles:0,0,5);
            return true;
        }

        // The Workshop grid is used only to identify enclosed outdoor regions.
        // All expansion, overlap and clipping takes place in world metres.
        const float Eps=.001f;
        sealed class GardenLot
        {
            public Row row;
            public int member,offset,w,h,id;
            public Vector2[] core,approach;
            public Vector2 low,high;
            public readonly List<Vector2[]> access=new List<Vector2[]>();
            public readonly List<Growth> runs=new List<Growth>();
            public readonly List<Piece> pieces=new List<Piece>();
            public readonly List<GardenLot> neighbours=new List<GardenLot>();
            public readonly List<Border> perimeter=new List<Border>();
            public readonly List<Border> fixedEdges=new List<Border>();
            public readonly List<Border> wallEdges=new List<Border>();
            public readonly List<Border> interiorEdges=new List<Border>();
            public Vector2 World(Vector2 p)=>row.origin+row.right*(offset+p.x)+row.Away*p.y;
            public Vector2 Local(Vector2 p){
                var q=p-row.origin;
                return new Vector2(Vector2.Dot(q,row.right)-offset,Vector2.Dot(q,row.Away));
            }
        }
        sealed class Growth
        {
            public GardenLot lot;
            public Vector2 a,b,normal;
            public float limit;
            public int source,first,last;
            public Vector2[] shape;
            public readonly List<Claim> targets=new List<Claim>();
            public readonly List<Border> authored=new List<Border>();
            public Piece move;
            public Vector2 Axis=>(b-a).normalized;
            public float Distance(Vector2 p)=>Vector2.Dot(p-a,normal);
        }
        sealed class Piece
        {
            public Growth run;
            public Vector2[] points;
            public bool connected;
            public Border target,support;
            public Growth cornerNext;
        }
        struct Border
        {
            public Vector2 a,b;
            public Growth run;
            public int source;
            public Border(Vector2 a,Vector2 b,Growth run=null,int source=-1){
                this.a=a;this.b=b;this.run=run;this.source=source;
            }
        }
        static float Cross2(Vector2 a,Vector2 b)=>a.x*b.y-a.y*b.x;
        static float Area2(Vector2[] p){
            float sum=0;
            for(int i=2;i<p.Length;i++)sum+=Cross2(p[i-1]-p[0],p[i]-p[0]);
            return sum;
        }
        static bool HasWidth(Vector2[] p){
            // Clipping coplanar edges at distant world coordinates can leave
            // sub-millimetre slivers. They must not cancel a real perimeter.
            if(p.Length<3)return false;
            float longest=0;
            for(int i=0;i<p.Length;i++)longest=Mathf.Max(longest,(p[(i+1)%p.Length]-p[i]).sqrMagnitude);
            return Area2(p)>.002f*Mathf.Sqrt(longest);
        }
        static bool SamePoint(Vector2 a,Vector2 b)=>(a-b).sqrMagnitude<=Eps*Eps*4;
        static bool Separate(Vector2[] a,Vector2[] b){
            for(int i=0;i<a.Length;i++){
                var d=a[(i+1)%a.Length]-a[i];
                if(d.sqrMagnitude<Eps*Eps)continue;
                var n=Normal(d.normalized);
                bool outside=true;
                foreach(var q in b)if(Vector2.Dot(q-a[i],n)>Eps){outside=false;break;}
                if(outside)return true;
            }
            return false;
        }
        static void ReadGarden(GardenLot lot,float sideLimit,float rearLimit){
            var row=lot.row;int member=lot.member;
            var t=row.At(member);
            // Per-panel permissions and Township search limits supersede the
            // legacy template tile budgets. Orientation is normalised below.
            bool movable=t.boundaries!=null&&
                t.boundaries.Exists(item=>item!=null&&item.kind==BoundaryKind.Fence&&item.expandable);
            int w=lot.w,h=lot.h;
            bool mirror=row.pair&&((member%2==1)^row.firstMirrored);
            Vector2Int Cell(Vector2Int p){
                var q=UrbanSurfaceConnections.NormalCell(t,p.x,p.y);
                if(mirror)q.x=w-1-q.x;
                return q;
            }
            var walls=new HashSet<(Vector2Int,Vector2Int)>();
            var fences=new Dictionary<(Vector2Int,Vector2Int),int>();
            (Vector2Int,Vector2Int) Key(Vector2Int a,Vector2Int b)=>a.x<b.x||a.y<b.y?(a,b):(b,a);
            var meta=t.visualPrefab?t.visualPrefab.GetComponent<WorkshopBuilding>():null;
            if(meta&&meta.storeys!=null&&meta.storeys.Length>0&&meta.storeys[0]?.walls!=null)
                foreach(var wall in meta.storeys[0].walls){
                    if(wall==null)continue;
                    var p=wall.Start;
                    walls.Add(Key(Cell(p),Cell(p-(wall.vertical?Vector2Int.right:Vector2Int.up))));
                }
            for(int i=0;t.boundaries!=null&&i<t.boundaries.Count;i++){
                var panel=t.boundaries[i];
                if(panel==null||panel.kind==BoundaryKind.Bollard||!panel.Model)continue;
                for(int k=0;k<panel.span;k++){
                    panel.Cells(k,out var a,out var b);
                    fences[Key(Cell(a),Cell(b))]=i;
                }
            }
            // Gates are closure edges even when open. Walls (including doors)
            // close a region but never become fence sources.
            var dirs=new[]{Vector2Int.right,Vector2Int.up,Vector2Int.left,Vector2Int.down};
            var floors=new HashSet<Vector2Int>();
            if(movable&&t.placements!=null)foreach(var p in t.placements)
                if(p!=null&&p.piece&&p.piece.layer==BuildingLayer.Floor)floors.Add(Cell(new Vector2Int(p.x,p.y)));
            var seen=new HashSet<Vector2Int>();
            var enclosed=new HashSet<Vector2Int>();
            var queue=new Queue<Vector2Int>();
            var region=new List<Vector2Int>();
            for(int y=0;movable&&y<h;y++)for(int x=0;x<w;x++){
                var seed=new Vector2Int(x,y);
                if(!seen.Add(seed))continue;
                bool closed=true;region.Clear();queue.Enqueue(seed);
                while(queue.Count>0){
                    var p=queue.Dequeue();region.Add(p);
                    if(floors.Contains(p))closed=false;
                    foreach(var d in dirs){
                        var q=p+d;var key=Key(p,q);
                        if(walls.Contains(key)||fences.ContainsKey(key))continue;
                        if(q.x<0||q.x>=w||q.y<0||q.y>=h){closed=false;continue;}
                        if(seen.Add(q))queue.Enqueue(q);
                    }
                }
                if(closed)enclosed.UnionWith(region);
            }
            // Walk the plot counterclockwise, splitting at fixed panels, gates,
            // wall anchors and internal dividers between different gardens.
            var corners=new[]{new Vector2Int(0,0),new Vector2Int(w,0),new Vector2Int(w,h),new Vector2Int(0,h)};
            for(int side=0;side<4;side++){
                var start=corners[side];var along=dirs[side];var inward=dirs[(side+1)%4];
                int length=side%2==0?w:h;
                float limit=side==2?rearLimit:sideLimit;
                // A party boundary between members of one row stays put.
                if(side==0||side==1&&member+1<row.count||side==3&&member>0)limit=0;
                var cell=start+new Vector2Int(Mathf.Min(0,along.x)+Mathf.Min(0,inward.x),
                    Mathf.Min(0,along.y)+Mathf.Min(0,inward.y));
                Growth active=null;
                for(int i=0;i<length;i++,cell+=along){
                    var key=Key(cell,cell-inward);
                    var a=lot.World(start+along*i);var b=lot.World(start+along*(i+1));
                    if(walls.Contains(key)){lot.wallEdges.Add(new Border(a,b));active=null;continue;}
                    if(!fences.TryGetValue(key,out int source)){active=null;continue;}
                    var panel=t.boundaries[source];
                    if(panel.kind==BoundaryKind.Gate){
                        // Keep the full opening and one metre of landing clear.
                        var outwards=-Normal((b-a).normalized);
                        lot.access.Add(new[]{a,a+outwards,b+outwards,b});
                    }
                    if(limit==0||!enclosed.Contains(cell)||panel.kind!=BoundaryKind.Fence||!panel.expandable){
                        lot.fixedEdges.Add(new Border(a,b,null,source));active=null;continue;
                    }
                    var seam=Key(cell-along,cell);
                    if(active==null||walls.Contains(seam)||fences.ContainsKey(seam)||
                        t.boundaries[active.source].extendable!=panel.extendable){
                        active=new Growth{lot=lot,a=a,normal=-Normal((b-a).normalized),source=source,
                            first=source,last=source,limit=limit};
                        lot.runs.Add(active);
                    }
                    active.b=b;
                    active.authored.Add(new Border(a,b,null,source));
                    // Extendable controls the artwork used to continue a side.
                    // The original fixed connector itself is never displaced.
                    int Connector(Vector2Int p,Vector2Int q){
                        if(fences.TryGetValue(Key(p,q),out int index)){
                            var item=t.boundaries[index];
                            return item.kind==BoundaryKind.Fence&&item.extendable?index:-1;
                        }
                        return panel.extendable?source:-1;
                    }
                    if(SamePoint(active.a,a))active.first=Connector(cell,cell-along);
                    active.last=Connector(cell,cell+along);
                }
            }
            // Interior authored boundaries and walls are not expansion
            // candidates, but still constrain the cleanup.
            void Interior(Vector2Int first,Vector2Int second,int source){
                if(first.x<0||first.y<0||second.x<0||second.y<0||
                    first.x>=w||second.x>=w||first.y>=h||second.y>=h)return;
                var d=second-first;var mid=((Vector2)first+(Vector2)second)*.5f+Vector2.one*.5f;
                var tangent=new Vector2(-d.y,d.x)*.5f;
                lot.interiorEdges.Add(new Border(lot.World(mid-tangent),lot.World(mid+tangent),null,source));
            }
            foreach(var edge in fences)Interior(edge.Key.Item1,edge.Key.Item2,edge.Value);
            foreach(var edge in walls)Interior(edge.Item1,edge.Item2,-1);
            foreach(var run in lot.runs){
                var delta=run.normal*run.limit;
                run.shape=new[]{run.a,run.a+delta,run.b+delta,run.b};
            }
        }
        // A road is a swept centreline. Use a supporting line on the garden
        // side of the pavement, including the rounded end of a cul-de-sac.
        // Keeping a continuous cut avoids reproducing the navigation grid.
        internal sealed class GardenRoads
        {
            sealed class Strip
            {
                public Vector2 a,axis;
                public float length,radius;
                public Vector2[] mask;
            }
            readonly Dictionary<Vector2Int,List<Strip>> bins=new Dictionary<Vector2Int,List<Strip>>();
            public void Add(Vector2 a,Vector2 b,float width){
                float length=Vector2.Distance(a,b);
                if(length<.001f)return;
                var strip=new Strip{a=a,axis=(b-a)/length,length=length,radius=width};
                var lo=Vector2Int.FloorToInt((Vector2.Min(a,b)-Vector2.one*width)/Bin);
                var hi=Vector2Int.FloorToInt((Vector2.Max(a,b)+Vector2.one*width)/Bin);
                for(int y=lo.y;y<=hi.y;y++)for(int x=lo.x;x<=hi.x;x++){
                    var key=new Vector2Int(x,y);
                    if(!bins.TryGetValue(key,out var bucket))bins.Add(key,bucket=new List<Strip>());
                    bucket.Add(strip);
                }
            }
            // Circumscribe the end caps. Every chord is a supporting tangent,
            // so even a return at an exposed road end stays off the pavement.
            public IEnumerable<Vector2[]> Obstacles(Vector2[] box){
                Vector2 lo=box[0],hi=lo;
                foreach(var p in box){lo=Vector2.Min(lo,p);hi=Vector2.Max(hi,p);}
                var first=Vector2Int.FloorToInt(lo/Bin);
                var last=Vector2Int.FloorToInt(hi/Bin);
                var seen=new HashSet<Strip>();
                for(int y=first.y;y<=last.y;y++)for(int x=first.x;x<=last.x;x++){
                    if(!bins.TryGetValue(new Vector2Int(x,y),out var bucket))continue;
                    foreach(var road in bucket){
                        if(!seen.Add(road))continue;
                        var end=road.a+road.axis*road.length;
                        var pad=Vector2.one*(road.radius*1.01f);
                        var min=Vector2.Min(road.a,end)-pad;var max=Vector2.Max(road.a,end)+pad;
                        if(max.x<lo.x||max.y<lo.y||min.x>hi.x||min.y>hi.y)continue;
                        if(road.mask==null){
                            const int steps=12;
                            var points=new Vector2[2*steps];
                            float radius=road.radius/Mathf.Cos(Mathf.PI/(2*steps));
                            for(int i=0;i<points.Length;i++){
                                float theta=((i+.5f)/steps-.5f)*Mathf.PI;
                                points[i]=(i<steps?end:road.a)+radius*(road.axis*Mathf.Cos(theta)+Normal(road.axis)*Mathf.Sin(theta));
                            }
                            road.mask=points;
                        }
                        yield return road.mask;
                    }
                }
            }
        }
        static Vector2[] Approach(GardenLot lot){
            var apron=lot.row.apron;
            if(apron==null||apron.Length<=lot.offset+lot.w)return null;
            float depth=0;
            for(int x=lot.offset;x<=lot.offset+lot.w;x++)depth=Mathf.Max(depth,apron[x]);
            // Reserve the full pavement connection, even for mirrored end
            // terraces and neighbours facing a different road. Overlap the
            // pavement margin so a return panel cannot close off the exit.
            float front=-depth-.65f;
            return new[]{lot.World(new Vector2(-.35f,front)),lot.World(new Vector2(lot.w+.35f,front)),
                lot.World(new Vector2(lot.w+.35f,.15f)),lot.World(new Vector2(-.35f,.15f))};
        }
        // One world-space seam, parameterised once for both owners.
        sealed class Claim
        {
            public Growth left,right;
            public Vector2 a,b;
            public Border support;
            public bool retired,bounded,road,constrained;
            public float priority;
            public int order;
        }
        static void Propose(List<Claim> list,Growth run,Vector2 a,Vector2 b,Growth rival=null,bool road=false){
            float lo=0,hi=1;
            bool Inside(Vector2 anchor,Vector2 n,float offset=0){
                float x=Vector2.Dot(a-anchor,n)-offset,y=Vector2.Dot(b-anchor,n)-offset;
                if(x<0&&y<0)return Mathf.Max(x,y)>=-Eps;
                if(x<0)lo=Mathf.Max(lo,x/(x-y));
                if(y<0)hi=Mathf.Min(hi,x/(x-y));
                return hi>lo;
            }
            bool Within(Growth r)=>Inside(r.a,r.Axis)&&Inside(r.b,-r.Axis)&&
                Inside(r.a,r.normal)&&Inside(r.a,-r.normal,-r.limit);
            if(!Within(run)||rival!=null&&!Within(rival))return;
            var p=Vector2.Lerp(a,b,lo);var q=Vector2.Lerp(a,b,hi);
            if(Vector2.Dot(q-p,run.Axis)<.002f||rival!=null&&Vector2.Dot(p-q,rival.Axis)<.002f)return;
            float d=run.Distance((p+q)*.5f);
            if(d<Eps)return;
            list.Add(new Claim{support=new Border(a,b),left=run,right=rival,a=p,b=q,road=road,priority=d+(rival?.Distance((p+q)*.5f)??0),order=list.Count});
        }
        // A fixed target supplies a bearing, not a licence to move just the
        // panels opposite its finite span. Intersect that bearing with BOTH
        // authored end rays and test the entire displaced run.
        static bool WholeTarget(Growth run,Border support,out Vector2 a,out Vector2 b){
            a=b=default;
            var direction=(support.b-support.a).normalized;
            float det=Cross2(run.normal,direction);
            if(Mathf.Abs(det)<Eps)return false;
            float start=Cross2(support.a-run.a,direction)/det;
            float end=Cross2(support.a-run.b,direction)/det;
            if(start< -Eps||end< -Eps||start>run.limit+Eps||end>run.limit+Eps||
                Mathf.Max(start,end)<.005f)return false;
            a=run.a+run.normal*Mathf.Max(0,start);
            b=run.b+run.normal*Mathf.Max(0,end);
            return true;
        }
        // Even when the common seam is shorter than either authored run,
        // join it to the original TWO anchors, never to interior panel cuts.
        static Vector2[] WholeStrip(Growth run,Vector2 a,Vector2 b){
            if(SamePoint(a,b))return new[]{run.a,a,run.b};
            if(SamePoint(run.a,a))return new[]{run.a,b,run.b};
            if(SamePoint(run.b,b))return new[]{run.a,a,run.b};
            return new[]{run.a,a,b,run.b};
        }
        static bool Convex(Vector2[] polygon){
            if(!HasWidth(polygon))return false;
            for(int i=0;i<polygon.Length;i++){
                var a=polygon[i];var b=polygon[(i+1)%polygon.Length];var c=polygon[(i+2)%polygon.Length];
                if(Cross2(b-a,c-b)<-Eps)return false;
            }
            return true;
        }
        // A short movable tail continuing a longer immutable wall can share
        // that wall's bearing. Pin it only if the opposite run can meet the
        // entire tail AND part of the wall, without a blocked approach.
        static bool WallContinuation(Growth run,Growth tail,GardenRoads streets,int size,float margin){
            if(run.first<0||run.last<0||Vector2.Dot(run.normal,tail.normal)>=-Eps||
                (tail.b-tail.a).magnitude*2>=(run.b-run.a).magnitude-Eps)return false;
            bool InRange(Vector2 p){
                float along=Vector2.Dot(p-run.a,run.Axis);
                return along>=-2*Eps&&along<=(run.b-run.a).magnitude+2*Eps&&
                    run.Distance(p)>Eps&&run.Distance(p)<=run.limit+Eps;
            }
            if(!InRange(tail.a)||!InRange(tail.b))return false;
            bool Extends(Border edge){
                if(edge.source>=0&&tail.lot.row.At(tail.lot.member).boundaries[edge.source].kind!=BoundaryKind.Fence)return false;
                return Mathf.Abs(Vector2.Dot((edge.b-edge.a).normalized,tail.Axis))>.99999f&&
                    (SamePoint(edge.a,tail.b)||SamePoint(edge.b,tail.a))&&InRange((edge.a+edge.b)*.5f);
            }
            if(!tail.lot.wallEdges.Exists(Extends)&&!tail.lot.fixedEdges.Exists(Extends))return false;
            foreach(var edge in Edges(tail.lot.core)){
                if(!Covers(edge,tail.a)||!Covers(edge,tail.b))continue;
                var targets=new List<Claim>();
                Propose(targets,run,edge.b,edge.a);
                foreach(var target in targets){
                    if(WholeTarget(run,target.support,out var a,out var b)&&
                        CanMove(run,a,b,WholeStrip(run,a,b),streets,size,margin))return true;
                    if(CompatibleSpan(run,target.a,target.b)&&
                        CanMove(run,target.a,target.b,WholeStrip(run,target.a,target.b),streets,size,margin))return true;
                }
            }
            return false;
        }
        // A bounded seam still moves BOTH original anchors. Requiring at
        // least half the projected run avoids replacing a long fence with
        // a grazing sliver and two very long oblique connectors.
        static bool CompatibleSpan(Growth run,Vector2 a,Vector2 b)=>
            Vector2.Dot(b-a,run.Axis)*2+Eps>=(run.b-run.a).magnitude;
        static void Pair(List<Claim> claims,Growth a,Growth b){
            if(Vector2.Dot(a.normal,b.normal)>=-Eps)return;
            // Equal fractional use of the two search budgets gives a straight
            // angular bisector for equal limits and respects asymmetric limits.
            var n=a.normal/a.limit-b.normal/b.limit;
            Vector2 Meet(Vector2 p)=>p+a.normal*(b.Distance(p)/b.limit/Vector2.Dot(n,a.normal));
            Propose(claims,a,Meet(a.a),Meet(a.b),b);
        }
        static bool ClearWhole(GardenLot lot,Vector2[] polygon,GardenRoads streets,int size,float margin){
            if(!Convex(polygon)||Overlaps(polygon,lot.core)||Overlaps(polygon,lot.approach)||
                lot.access.Exists(m=>Overlaps(polygon,m))||lot.pieces.Exists(p=>Overlaps(polygon,p.points)))return false;
            foreach(var p in polygon)
                if(p.x<margin-Eps||p.y<margin-Eps||p.x>size-margin+Eps||p.y>size-margin+Eps)return false;
            foreach(var other in lot.neighbours)
                if(Overlaps(polygon,other.core)||Overlaps(polygon,other.approach)||
                    other.access.Exists(m=>Overlaps(polygon,m))||other.pieces.Exists(p=>Overlaps(polygon,p.points)))return false;
            if(streets!=null)foreach(var road in streets.Obstacles(polygon))
                if(Overlaps(polygon,road))return false;
            return true;
        }
        static bool CanMove(Growth run,Vector2 a,Vector2 b,Vector2[] polygon,GardenRoads streets,int size,float margin){
            if(run.move!=null)return false;
            if(run.first<0&&!SamePoint(run.a,a)||run.last<0&&!SamePoint(run.b,b))return false;
            // A seam may meet its receiver at an angle, but never move
            // behind the original fence or outside either search envelope.
            foreach(var p in new[]{a,b}){
                float along=Vector2.Dot(p-run.a,run.Axis),depth=run.Distance(p);
                if(along< -2*Eps||along>(run.b-run.a).magnitude+2*Eps||
                    depth< -Eps||depth>run.limit+Eps)return false;
            }
            return ClearWhole(run.lot,polygon,streets,size,margin);
        }
        // If an end of a finite target is obstructed, seek a smaller
        // continuous contact on that SAME target bearing. Every trial is the
        // convex hull of BOTH authored anchors and the proposed contact.
        // No internal base edge is ever clipped out or accepted separately.
        static bool ConstrainTarget(Growth run,Vector2 a,Vector2 b,GardenRoads streets,int size,float margin,
            out Vector2 first,out Vector2 last){
            first=last=(a+b)*.5f;
            if(run.first<0||run.last<0||
                !CanMove(run,first,last,WholeStrip(run,first,last),streets,size,margin))return false;
            if(CanMove(run,a,b,WholeStrip(run,a,b),streets,size,margin))return false; // already tried
            Vector2 centre=first;
            // Bisection is in continuous world space, to millimetre precision.
            Vector2 Extend(Vector2 start,Vector2 end,Vector2 fixedEnd,bool beginning){
                for(int i=0;i<16&&Vector2.Distance(start,end)>.001f;i++){
                    var p=(start+end)*.5f;
                    var x=beginning?p:fixedEnd;var y=beginning?fixedEnd:p;
                    if(CanMove(run,x,y,WholeStrip(run,x,y),streets,size,margin))start=p;
                    else end=p;
                }
                return start;
            }
            // Keep the opposite end fixed and test the entire hull on each
            // iteration. Both endpoint orders are evaluated deterministically.
            var l=Extend(centre,a,centre,true);var r=Extend(centre,b,l,false);
            var r2=Extend(centre,b,centre,false);var l2=Extend(centre,a,r2,true);
            if(Vector2.Distance(l2,r2)>Vector2.Distance(l,r)){l=l2;r=r2;}
            first=l;last=r;
            return CompatibleSpan(run,first,last)&&CanMove(run,first,last,WholeStrip(run,first,last),streets,size,margin);
        }
        // Join two independently valid adjacent runs only as part of the
        // second transaction. No partial corner fill, no clipped pockets.
        static bool JoinCorner(GardenLot lot,Piece left,Piece right,GardenRoads streets,int size,float margin){
            var a=left.run;var b=right.run;
            if(!SamePoint(a.b,b.a))return true;
            var p=left.target.b;var q=right.target.a;var anchor=a.b;
            if(SamePoint(p,q)||SamePoint(p,anchor)||SamePoint(q,anchor))return true;
            if(Mathf.Abs(Vector2.Dot(a.Axis,b.Axis))>.001f)return false;
            // Try the real intersection of the two support lines first.
            // A direct bevel is a clean alternative only if the entire
            // corner is clear. No protected polygon is ever cut into pieces.
            bool AddCorner(Vector2[] polygon){
                foreach(var point in polygon)
                    if(a.Distance(point)>a.limit+Eps||b.Distance(point)>b.limit+Eps)return false;
                if(!ClearWhole(lot,polygon,streets,size,margin))return false;
                lot.pieces.Add(new Piece{run=a,cornerNext=b,points=polygon,
                    target=left.target,support=right.target});
                return true;
            }
            var u=(left.target.b-left.target.a).normalized;
            var v=(right.target.b-right.target.a).normalized;
            float det=Cross2(u,v);
            if(Mathf.Abs(det)>=Eps){
                var corner=p+u*(Cross2(q-p,v)/det);
                if(Vector2.Dot(corner-p,u)>=-Eps&&Vector2.Dot(q-corner,v)>=-Eps&&
                    a.Distance(corner)>=-Eps&&b.Distance(corner)>=-Eps&&
                    Covers(left.support,corner)&&Covers(right.support,corner)&&
                    !SamePoint(corner,p)&&!SamePoint(corner,q)&&
                    AddCorner(new[]{p,corner,q,anchor}))return true;
            }
            return AddCorner(new[]{p,q,anchor});
        }
        static bool AddWhole(Growth run,Vector2 a,Vector2 b,Vector2[] polygon,Claim claim,
            GardenRoads streets,int size,float margin,out Piece move){
            move=new Piece{points=polygon,run=run,target=new Border(a,b),support=claim.support};
            var lot=run.lot;
            int existing=lot.pieces.Count;
            lot.pieces.Add(move);
            for(int i=0;i<existing;i++){
                var other=lot.pieces[i];
                if(other.cornerNext!=null)continue;
                if(!JoinCorner(lot,other,move,streets,size,margin)||
                    !JoinCorner(lot,move,other,streets,size,margin))return false;
            }
            lot.perimeter.Clear();
            if(!Trace(lot))return false;
            foreach(var part in lot.pieces){
                if(part.cornerNext==null){
                    // Nothing on the original run may remain exposed, and
                    // the complete negotiated target must still be present.
                    var authored=new Border(part.run.a,part.run.b);
                    foreach(var edge in lot.perimeter)
                        if(TouchesEdge(new[]{edge.a,edge.b},authored))return false;
                    foreach(var span in Split(part.target,lot.perimeter))
                        if(!lot.perimeter.Exists(e=>Covers(e,span.a)&&Covers(e,span.b)))return false;
                    continue;
                }
                var first=new Border(part.target.b,part.run.b);
                var last=new Border(part.run.b,part.support.a);
                foreach(var edge in lot.perimeter){
                    var span=new[]{edge.a,edge.b};
                    if(TouchesEdge(span,first)||TouchesEdge(span,last))return false;
                }
            }
            return true;
        }

        // Merge consecutive kerb or fixed-boundary fragments before measuring
        // the available span. Keep the finite extent for corner intersections.
        static void CollectTargets(List<Claim> claims){
            foreach(var c in claims){
                if(c.right!=null)continue;
                var targets=c.left.targets;
                for(int i=targets.Count-1;i>=0;i--){
                    var old=targets[i];var axis=c.left.Axis;
                    float Along(Vector2 p)=>Vector2.Dot(p-c.left.a,axis);
                    var dir=(c.support.b-c.support.a).normalized;
                    if(old.road!=c.road||Along(old.a)>Along(c.b)+Eps||Along(c.a)>Along(old.b)+Eps||
                        Mathf.Abs(Cross2(dir,old.support.a-c.support.a))>Eps||
                        Mathf.Abs(Cross2(dir,old.support.b-c.support.a))>Eps)continue;
                    if(Along(old.a)<Along(c.a))c.a=old.a;
                    if(Along(old.b)>Along(c.b))c.b=old.b;
                    if(Along(old.support.a)<Along(c.support.a))c.support.a=old.support.a;
                    if(Along(old.support.b)>Along(c.support.b))c.support.b=old.support.b;
                    targets.RemoveAt(i);old.retired=true;
                }
                c.priority=c.left.Distance((c.a+c.b)*.5f);
                targets.Add(c);
            }
            claims.RemoveAll(c=>c.retired);
        }

        static void ResolveClaims(List<GardenLot> lots,GardenRoads streets,int size,float margin,List<TownshipPayload.PlotDiagnostic> diagnostics){
            var claims=new List<Claim>();
            var pinned=new HashSet<Growth>();
            foreach(var lot in lots)foreach(var run in lot.runs)foreach(var other in lot.neighbours)
                foreach(var tail in other.runs){
                    if(WallContinuation(run,tail,streets,size,margin))pinned.Add(tail);
                }
            foreach(var lot in lots)foreach(var run in lot.runs){
                if(pinned.Contains(run))continue;
                foreach(var other in lot.neighbours){
                    // Split the receiver at permissions. An expandable span is
                    // handled exclusively by Pair, even beyond one owner's reach.
                    var breaks=new List<Border>();
                    foreach(var rival in other.runs){
                        if(pinned.Contains(rival))continue;
                        breaks.Add(new Border(rival.a,rival.b));
                        if(lot.id<other.id)Pair(claims,run,rival);
                    }
                    foreach(var e in other.fixedEdges)
                        if(other.row.At(other.member).boundaries[e.source].kind==BoundaryKind.Gate)breaks.Add(e);
                    foreach(var edge in Edges(other.core)){
                        if(Vector2.Dot(edge.b-edge.a,run.Axis)>=-Eps)continue;
                        foreach(var span in Split(edge,breaks))
                            if(!breaks.Exists(e=>Covers(e,(span.a+span.b)*.5f)))Propose(claims,run,span.b,span.a);
                    }
                }
                if(streets!=null)foreach(var road in streets.Obstacles(run.shape))
                    foreach(var edge in Edges(road))Propose(claims,run,edge.b,edge.a,road:true);
            }
            CollectTargets(claims);
            // Convert finite target contacts into complete run proposals
            // before sorting or rejecting any claim. A shared claim uses
            // exactly one seam, oriented oppositely for its two owners.
            var whole=new List<Claim>();
            foreach(var claim in claims){
                var left=claim.left;var right=claim.right;
                void Offer(Vector2 a,Vector2 b,bool bounded,bool constrained=false){
                    // Do not extrapolate a fixed fragment onto an active
                    // opposing expandable run. It must negotiate bilaterally.
                    if(right==null)foreach(var other in left.lot.neighbours)
                        foreach(var rival in other.runs)
                            if(!pinned.Contains(rival)&&
                                Mathf.Abs(Cross2((claim.support.b-claim.support.a).normalized,rival.a-claim.support.a))<2*Eps&&
                                Mathf.Abs(Cross2((claim.support.b-claim.support.a).normalized,rival.b-claim.support.a))<2*Eps){
                                float u=Vector2.Dot(rival.a-left.a,left.Axis),v=Vector2.Dot(rival.b-left.a,left.Axis);
                                if(Mathf.Min(Mathf.Max(u,v),(left.b-left.a).magnitude)-Mathf.Max(Mathf.Min(u,v),0)>.005f)return;
                            }
                    var candidate=new Claim{left=left,right=right,a=a,b=b,support=claim.support,
                        bounded=bounded,constrained=constrained,road=claim.road,order=whole.Count,
                        priority=left.Distance((a+b)*.5f)+(right?.Distance((a+b)*.5f)??0)};
                    whole.Add(candidate);
                    if(diagnostics!=null&&!constrained){
                        diagnostics[left.lot.id].proposed.Add(new TownshipPayload.DebugLoop{points=WholeStrip(left,a,b)});
                        if(right!=null)diagnostics[right.lot.id].proposed.Add(new TownshipPayload.DebugLoop{points=WholeStrip(right,b,a)});
                    }
                }
                if(right==null){
                    // Prefer the full supporting line. If its finite end
                    // cannot be reached normally, try an inward-directed
                    // connector to the actual contact. Both alternatives
                    // replace every metre of the original run.
                    bool full=WholeTarget(left,claim.support,out var a,out var b);
                    if(full)Offer(a,b,false);
                    if(CompatibleSpan(left,claim.a,claim.b)){
                        if(!full||!SamePoint(a,claim.a)||!SamePoint(b,claim.b))Offer(claim.a,claim.b,true);
                        Offer(claim.a,claim.b,true,true);
                    }
                }else if(CompatibleSpan(left,claim.a,claim.b)&&CompatibleSpan(right,claim.b,claim.a))
                    Offer(claim.a,claim.b,false);
            }
            // At a multi-run junction protect the longer continuous
            // fence first, rather than letting a short tail claim the space
            // it needs. Within one run, ordinary nearer full contacts win;
            // try bounded/constrained alternatives only after them.
            float Span(Claim c)=>Mathf.Max((c.left.b-c.left.a).magnitude,
                c.right==null?0:(c.right.b-c.right.a).magnitude);
            whole.Sort((x,y)=>{
                // Quantise authored length only to remove rotation roundoff,
                // never the candidate geometry or displacement.
                int length=Math.Round(Span(y)*100).CompareTo(Math.Round(Span(x)*100));
                if(length!=0)return length;
                if(x.constrained!=y.constrained)return x.constrained.CompareTo(y.constrained);
                if(x.bounded!=y.bounded)return x.bounded.CompareTo(y.bounded);
                if(x.priority!=y.priority)return x.priority.CompareTo(y.priority);
                return x.order.CompareTo(y.order);
            });
            foreach(var claim in whole){
                var left=claim.left;var right=claim.right;
                if(left.move!=null||right!=null&&right.move!=null)continue;
                var a=claim.a;var b=claim.b;
                if(claim.constrained){
                    if(!ConstrainTarget(left,a,b,streets,size,margin,out a,out b))continue;
                    if(diagnostics!=null)diagnostics[left.lot.id].proposed.Add(new TownshipPayload.DebugLoop{points=WholeStrip(left,a,b)});
                }
                var first=WholeStrip(left,a,b);
                var second=right==null?null:WholeStrip(right,b,a);
                // All blockers veto the complete strip. Try the next nearer
                // or differently angled target, never a surviving interval.
                if(!CanMove(left,a,b,first,streets,size,margin)||
                    right!=null&&(!CanMove(right,b,a,second,streets,size,margin)||Overlaps(first,second)))continue;
                int l=left.lot.pieces.Count,r=right?.lot.pieces.Count??0;
                Piece rightMove=null;
                if(!AddWhole(left,a,b,first,claim,streets,size,margin,out var leftMove)||
                    right!=null&&(!ClearWhole(right.lot,second,streets,size,margin)||
                        !AddWhole(right,b,a,second,claim,streets,size,margin,out rightMove))){
                    Restore(left.lot,l);
                    if(right!=null)Restore(right.lot,r);
                    continue;
                }
                left.move=leftMove;
                if(right!=null)right.move=rightMove;
            }
            foreach(var lot in lots){
                // Leave untouched Workshop modules (including their original posts)
                // in place when only another side of the same plot found a target.
                for(int i=lot.runs.Count-1;i>=0;i--){
                    var run=lot.runs[i];
                    if(run.move!=null)continue;
                    lot.fixedEdges.AddRange(run.authored);
                    lot.runs.RemoveAt(i);
                }
            }
        }
        static void Restore(GardenLot lot,int count){
            lot.pieces.RemoveRange(count,lot.pieces.Count-count);
            lot.perimeter.Clear();
            if(count>0)Trace(lot);
        }
        static bool Covers(Border e,Vector2 p){
            var d=e.b-e.a;
            float length=d.magnitude;
            if(length<Eps)return false;
            d/=length;
            float t=Vector2.Dot(p-e.a,d);
            return t>=-2*Eps&&t<=length+2*Eps&&Mathf.Abs(Cross2(d,p-e.a))<Eps*2;
        }
        static IEnumerable<Border> Edges(Vector2[] p,Growth run=null){
            for(int i=0;i<p.Length;i++)
                if(!SamePoint(p[i],p[(i+1)%p.Length]))yield return new Border(p[i],p[(i+1)%p.Length],run);
        }
        static bool TouchesEdge(Vector2[] p,Border edge){
            var dir=(edge.b-edge.a).normalized;
            foreach(var e in Edges(p)){
                if(Mathf.Abs(Cross2(dir,e.a-edge.a))>.002f||Mathf.Abs(Cross2(dir,e.b-edge.a))>.002f)continue;
                float a=Vector2.Dot(e.a-edge.a,dir),b=Vector2.Dot(e.b-edge.a,dir);
                if(Mathf.Min(Mathf.Max(a,b),(edge.b-edge.a).magnitude)-Mathf.Max(Mathf.Min(a,b),0)>.005f)return true;
            }
            return false;
        }
        static IEnumerable<Border> Split(Border e,List<Border> others){
            float length=(e.b-e.a).magnitude;
            if(length<.002f)yield break;
            var dir=(e.b-e.a)/length;
            var cuts=new List<float>{0,length};
            foreach(var other in others){
                if(Covers(e,other.a))cuts.Add(Mathf.Clamp(Vector2.Dot(other.a-e.a,dir),0,length));
                if(Covers(e,other.b))cuts.Add(Mathf.Clamp(Vector2.Dot(other.b-e.a,dir),0,length));
            }
            cuts.Sort();
            float last=0;
            foreach(var value in cuts){
                if(value-last<.002f)continue;
                yield return new Border(e.a+dir*last,e.a+dir*value,e.run,e.source);
                last=value;
            }
        }
        static bool Trace(GardenLot lot){
            // Connectivity must use a real edge, not just a point at a corner.
            var queue=new Queue<Piece>();
            foreach(var part in lot.pieces)part.connected=false;
            foreach(var part in lot.pieces)
                if(TouchesEdge(part.points,new Border(part.run.a,part.run.b))){
                    part.connected=true;queue.Enqueue(part);
                }
            while(queue.Count>0){
                var part=queue.Dequeue();
                foreach(var edge in Edges(part.points))foreach(var next in lot.pieces)
                    if(!next.connected&&TouchesEdge(next.points,edge)){
                        next.connected=true;queue.Enqueue(next);
                    }
            }
            if(lot.pieces.Count==0||lot.pieces.Exists(piece=>!piece.connected))return false;
            var edges=new List<Border>(Edges(lot.core));
            foreach(var part in lot.pieces){
                if(part.cornerNext==null){edges.AddRange(Edges(part.points,part.run));continue;}
                bool Along(Border edge,Border support)=>
                    Mathf.Abs(Cross2((support.b-support.a).normalized,edge.a-support.a))<2*Eps&&
                    Mathf.Abs(Cross2((support.b-support.a).normalized,edge.b-support.a))<2*Eps;
                foreach(var edge in Edges(part.points,part.run)){
                    var span=edge;
                    if(Along(span,part.support))span.run=part.cornerNext;
                    else if(!Along(span,part.target))span.source=part.run.last;
                    edges.Add(span);
                }
            }
            // Split T junctions before cancelling interior edges. This removes
            // the short closing line that used to trap a pocket between plots.
            var exposed=new List<Border>();
            foreach(var edge in edges)foreach(var span in Split(edge,edges)){
                if(edges.Exists(other=>Vector2.Dot(other.b-other.a,span.b-span.a)<0&&
                    Covers(other,span.a)&&Covers(other,span.b)))continue;
                exposed.Add(span);
            }
            if(exposed.Count<3)return false;
            // Retain one simple outside loop, tolerating 2 mm of rounding.
            // A disconnected hole or ambiguous crossing rejects this proposal.
            var cursor=exposed[0];
            while(true){
                lot.perimeter.Add(cursor);exposed.Remove(cursor);
                if(SamePoint(cursor.b,lot.perimeter[0].a))break;
                int index=exposed.FindIndex(e=>SamePoint(e.a,cursor.b));
                if(index<0)return false;
                cursor=exposed[index];
            }
            if(exposed.Count!=0)return false;
            return Simple(lot.perimeter);
        }
        static bool Simple(List<Border> loop){
            if(loop.Count<3)return false;
            for(int i=0;i<loop.Count;i++){
                var edge=loop[i];
                if(!SamePoint(edge.b,loop[(i+1)%loop.Count].a)||SamePoint(edge.a,edge.b))return false;
            }
            // Catch non-adjacent crossings or a pinched loop before publishing.
            for(int i=0;i<loop.Count;i++)for(int j=i+1;j<loop.Count;j++){
                if(j==i+1||i==0&&j==loop.Count-1)continue;
                var a=loop[i];var b=loop[j];
                if(Covers(a,b.a)||Covers(a,b.b)||Covers(b,a.a)||Covers(b,a.b))return false;
                if(Cross2(a.b-a.a,b.a-a.a)*Cross2(a.b-a.a,b.b-a.a)<0&&
                    Cross2(b.b-b.a,a.a-b.a)*Cross2(b.b-b.a,a.b-b.a)<0)return false;
            }
            return true;
        }
        static bool ProperCross(Border a,Border b)=>
            Cross2(a.b-a.a,b.a-a.a)*Cross2(a.b-a.a,b.b-a.a)<-Eps*Eps&&
            Cross2(b.b-b.a,a.a-b.a)*Cross2(b.b-b.a,a.b-b.a)<-Eps*Eps;
        static bool Overlaps(Vector2[] a,Vector2[] b)=>b!=null&&!Separate(a,b)&&!Separate(b,a);

        // Segments on the same line should not each restart a panel.
        // Only merge matching Workshop artwork and never join across a gap.
        static void AppendLine(List<TownshipPayload.GardenLine> lines,BuildingTemplate template,
            Vector2 a,Vector2 b,int source){
            if(lines.Count>0){
                var last=lines[lines.Count-1];
                var first=template.boundaries[last.source];var next=template.boundaries[source];
                var axis=(last.b-last.a).normalized;
                if(SamePoint(last.b,a)&&first.style==next.style&&first.flipDirection==next.flipDirection&&
                    Vector2.Dot(axis,(b-a).normalized)>.99999f&&Mathf.Abs(Cross2(axis,b-last.a))<.003f){
                    last.b=b;lines[lines.Count-1]=last;return;
                }
            }
            lines.Add(new TownshipPayload.GardenLine{a=a,b=b,source=source});
        }

        // A junction can be shared by different rows, including rows loaded
        // from different chunks. Decide post ownership once in world space.
        internal sealed class GardenPosts
        {
            const float Spacing=.23f;
            readonly Dictionary<Vector2Int,List<Vector2>> buckets=new Dictionary<Vector2Int,List<Vector2>>();
            public bool Claim(Vector2 point){
                var key=Vector2Int.FloorToInt(point/Spacing);
                for(int y=-1;y<=1;y++)for(int x=-1;x<=1;x++)
                    if(buckets.TryGetValue(key+new Vector2Int(x,y),out var near))
                        foreach(var other in near)if((point-other).sqrMagnitude<Spacing*Spacing)return false;
                if(!buckets.TryGetValue(key,out var list))buckets.Add(key,list=new List<Vector2>());
                list.Add(point);return true;
            }
        }
        static TownshipPayload.Garden? Published(GardenLot lot){
            if(lot.row.gardens!=null)foreach(var plan in lot.row.gardens)
                if(plan.member==lot.member)return plan;
            return null;
        }
        static List<Vector2> FixedPosts(GardenLot lot){
            var result=new List<Vector2>();
            var edges=new List<Border>(lot.fixedEdges);
            edges.AddRange(lot.interiorEdges);
            foreach(var e in edges){
                if(e.source<0)continue;
                var style=lot.row.At(lot.member).boundaries[e.source].style;
                if(!style||!style.usePosts||!style.post)continue;
                bool End(Vector2 p)=>!style.twoMetrePanel||
                    !edges.Exists(q=>q.source==e.source&&
                        (SamePoint(q.a,p)||SamePoint(q.b,p))&&
                        !(SamePoint(q.a,e.a)&&SamePoint(q.b,e.b)));
                if(End(e.a))result.Add(e.a);
                if(End(e.b))result.Add(e.b);
            }
            return result;
        }
        // A T junction must divide the through panel as well as the branch.
        // Station positions are calculated once, then consumed by the renderer.
        internal static float[] FenceStations(Vector2 a,Vector2 b,int width,List<Vector2> anchors){
            float length=Vector2.Distance(a,b);
            var axis=(b-a)/length;
            var cuts=new List<float>{0,length};
            foreach(var point in anchors){
                float d=Vector2.Dot(point-a,axis);
                if(d>.002f&&d<length-.002f&&Mathf.Abs(Cross2(axis,point-a))<.002f)cuts.Add(d);
            }
            cuts.Sort();
            var stations=new List<float>{0};
            float last=0;
            foreach(var cut in cuts){
                if(cut-last<.002f)continue;
                int count=TownshipPayload.GardenLine.PanelCount(cut-last,width);
                for(int j=1;j<=count;j++)stations.Add(Mathf.Lerp(last,cut,(float)j/count)/length);
                last=cut;
            }
            stations[stations.Count-1]=1;
            return stations.ToArray();
        }
        static void PlanPosts(List<GardenLot> lots){
            var posts=new GardenPosts();
            var anchors=new Dictionary<GardenLot,List<Vector2>>();
            foreach(var lot in lots){
                var list=FixedPosts(lot);
                foreach(var point in list)posts.Claim(point);
                var plan=Published(lot);
                if(plan.HasValue)foreach(var line in plan.Value.lines){
                    list.Add(lot.World(line.a));list.Add(lot.World(line.b));
                }
                anchors.Add(lot,list);
            }
            // Give every junction priority over regular supports; both
            // incident runs end on exactly the same support station.
            var junctions=new Dictionary<GardenLot,List<Vector2>>();
            foreach(var lot in lots){
                var plan=Published(lot);if(!plan.HasValue)continue;
                var near=new List<Vector2>(anchors[lot]);
                foreach(var other in lot.neighbours)near.AddRange(anchors[other]);
                junctions.Add(lot,near);
                for(int i=0;i<plan.Value.lines.Length;i++){
                    var line=plan.Value.lines[i];
                    var style=lot.row.At(lot.member).boundaries[line.source].style;
                    line.stations=FenceStations(lot.World(line.a),lot.World(line.b),style.twoMetrePanel?2:1,near);
                    plan.Value.lines[i]=line;
                }
            }
            for(int pass=0;pass<2;pass++)foreach(var lot in lots){
                var plan=Published(lot);if(!plan.HasValue)continue;
                for(int i=0;i<plan.Value.lines.Length;i++){
                    var line=plan.Value.lines[i];
                    var style=lot.row.At(lot.member).boundaries[line.source].style;
                    if(!style||!style.usePosts||!style.post)continue;
                    int width=style.twoMetrePanel?2:1,count=line.Panels(width);
                    for(int k=0;k<=count;k++){
                        var point=lot.World(line.Point(k,width));
                        bool junction=k==0||k==count||junctions[lot].Exists(p=>SamePoint(p,point));
                        if((pass==0)!=junction)continue;
                        if(posts.Claim(point))continue;
                        int n=line.omit?.Length??0;
                        Array.Resize(ref line.omit,n+1);line.omit[n]=k;
                    }
                    plan.Value.lines[i]=line;
                }
            }
        }
        static void Publish(GardenLot lot){
            var lines=new List<TownshipPayload.GardenLine>();
            var cuts=new List<Vector4>();
            var splitters=new List<Border>();
            // Already coincident edges need no growth. The ordinary renderer
            // handles party walls within a row. Across rows the baked owner
            // removes only the coincident length, including partial wall ends.
            var retained=new List<Border>();
            foreach(var other in lot.neighbours){
                if(other.row==lot.row)continue;
                retained.AddRange(other.wallEdges);
                if(other.id<lot.id)retained.AddRange(other.fixedEdges);
            }
            foreach(var edge in lot.fixedEdges){
                if(lot.row.At(lot.member).boundaries[edge.source].kind!=BoundaryKind.Fence)continue;
                bool Coincident(Border e)=>retained.Exists(r=>Covers(r,e.a)&&Covers(r,e.b));
                if(!retained.Exists(r=>Mathf.Abs(Cross2((edge.b-edge.a).normalized,(r.b-r.a).normalized))<Eps&&
                    (Covers(r,edge.a)||Covers(r,edge.b)||Covers(edge,r.a)||Covers(edge,r.b))))continue;
                var spans=new List<Border>(Split(edge,retained));
                if(!spans.Exists(Coincident))continue;
                var from=lot.Local(edge.a);var to=lot.Local(edge.b);
                cuts.Add(new Vector4(from.x,from.y,to.x,to.y));
                foreach(var span in spans)if(!Coincident(span))
                    AppendLine(lines,lot.row.At(lot.member),lot.Local(span.a),lot.Local(span.b),edge.source);
            }
            if(lot.pieces.Count==0&&cuts.Count==0)return;
            if(lot.perimeter.Count==0)lot.perimeter.AddRange(Edges(lot.core));
            foreach(var run in lot.runs){
                Vector2 a=Vector2Int.RoundToInt(lot.Local(run.a)),b=Vector2Int.RoundToInt(lot.Local(run.b));
                cuts.Add(new Vector4(a.x,a.y,b.x,b.y));
                splitters.Add(new Border(run.a,run.b,run));
            }
            foreach(var other in lot.neighbours){
                splitters.AddRange(other.perimeter);
                splitters.AddRange(other.fixedEdges);
                splitters.AddRange(other.wallEdges);
            }
            foreach(var edge in lot.perimeter)foreach(var span in Split(edge,splitters)){
                var mid=(span.a+span.b)*.5f;
                var run=span.run??lot.runs.Find(r=>Covers(new Border(r.a,r.b),mid));
                if(run==null)continue;
                // The retained original always owns a fixed fence. Otherwise
                // choose one owner for just the common portion of two loops.
                bool skip=false;
                foreach(var other in lot.neighbours){
                    if(other.fixedEdges.Exists(e=>Covers(e,span.a)&&Covers(e,span.b))||
                        other.wallEdges.Exists(e=>Covers(e,span.a)&&Covers(e,span.b))){skip=true;break;}
                    if(other.id<lot.id&&other.perimeter.Exists(e=>Covers(e,span.a)&&Covers(e,span.b)&&
                        Vector2.Dot(e.b-e.a,span.b-span.a)<0&&(e.run!=null||
                        other.runs.Exists(r=>Covers(new Border(r.a,r.b),mid))))){skip=true;break;}
                }
                if(skip)continue;
                // Rendering permissions and styles remain authored per
                // module. A texture/style change never creates another land
                // claim; split the final straight line only for its artwork.
                if(span.source>=0){
                    AppendLine(lines,lot.row.At(lot.member),lot.Local(span.a),lot.Local(span.b),span.source);
                    continue;
                }
                var move=run.move;
                if(move!=null&&Covers(new Border(run.a,move.target.a),mid)){
                    AppendLine(lines,lot.row.At(lot.member),lot.Local(span.a),lot.Local(span.b),run.first);
                    continue;
                }
                if(move!=null&&Covers(new Border(move.target.b,run.b),mid)){
                    AppendLine(lines,lot.row.At(lot.member),lot.Local(span.a),lot.Local(span.b),run.last);
                    continue;
                }
                if(move==null)continue;
                var seam=move.target;var axis=seam.b-seam.a;
                float Parameter(Vector2 p)=>Vector2.Dot(p-seam.a,axis)/axis.sqrMagnitude;
                var breaks=new List<Border>();
                float length=(run.b-run.a).magnitude;
                // Source boundaries map by fractional station to the moved
                // seam, preserving mixed artwork even on an oblique join.
                foreach(var authored in run.authored){
                    float u=Vector2.Dot(authored.a-run.a,run.Axis)/length;
                    float v=Vector2.Dot(authored.b-run.a,run.Axis)/length;
                    var p=Vector2.Lerp(seam.a,seam.b,u);var q=Vector2.Lerp(seam.a,seam.b,v);
                    breaks.Add(new Border(p,q,null,authored.source));
                }
                foreach(var piece in Split(span,breaks)){
                    float t=Parameter((piece.a+piece.b)*.5f);
                    int source=run.authored[0].source;
                    foreach(var authored in run.authored){
                        if(t<=Vector2.Dot(authored.b-run.a,run.Axis)/length+Eps){source=authored.source;break;}
                        source=authored.source;
                    }
                    AppendLine(lines,lot.row.At(lot.member),lot.Local(piece.a),lot.Local(piece.b),source);
                }
            }
            // Split points are useful for fence ownership and post stations,
            // but collinear module boundaries are not polygon corners.
            var vertices=new List<Vector2>();
            var loop=lot.perimeter;
            for(int i=0;i<loop.Count;i++){
                var a=loop[(i+loop.Count-1)%loop.Count].a;
                var b=loop[i].a;var c=loop[(i+1)%loop.Count].a;
                if(Vector2.Dot(b-a,c-b)>0&&Mathf.Abs(Cross2((c-a).normalized,b-a))<.00025f)continue;
                vertices.Add(lot.Local(b));
            }
            var outline=vertices.ToArray();
            var plans=new List<TownshipPayload.Garden>(lot.row.gardens??Array.Empty<TownshipPayload.Garden>());
            plans.Add(new TownshipPayload.Garden{member=lot.member,offset=lot.offset,outline=outline,
                removed=cuts.ToArray(),lines=lines.ToArray()});
            lot.row.gardens=plans.ToArray();
        }
        internal static void ResolveGardens(IList<Row> rows,GardenRoads streets,int size,float margin=0,float sideLimit=15,float rearLimit=10,List<string> issues=null,List<TownshipPayload.PlotDiagnostic> diagnostics=null){
            diagnostics?.Clear();
            int rowIndex=0;
            var lots=new List<GardenLot>();
            var bins=new Dictionary<Vector2Int,List<GardenLot>>();
            foreach(var row in rows){
                row.gardens=null;
                row.garden=row.rearLink=0;
                row.rearFit=row.linkDirection=Vector2.zero;
                row.sideJoins=null;row.sharedRear=null;
                int x=row.gap;
                for(int j=0;j<row.count;j++){
                    var t=row.At(j);
                    var lot=new GardenLot{row=row,member=j,offset=x,w=Row.WidthOf(t),h=Row.DepthOf(t),id=lots.Count};
                    x+=lot.w;lots.Add(lot);
                    lot.core=new[]{lot.World(Vector2.zero),lot.World(new Vector2(lot.w,0)),
                        lot.World(new Vector2(lot.w,lot.h)),lot.World(new Vector2(0,lot.h))};
                    if(diagnostics!=null)diagnostics.Add(new TownshipPayload.PlotDiagnostic{
                        row=rowIndex,member=j,original=(Vector2[])lot.core.Clone()});
                    lot.approach=Approach(lot);
                    ReadGarden(lot,Mathf.Clamp(sideLimit,0,size),Mathf.Clamp(rearLimit,0,size));
                    Vector2 low=lot.core[0],high=low;
                    foreach(var p in lot.core){low=Vector2.Min(low,p);high=Vector2.Max(high,p);}
                    void Include(Vector2[] points){
                        if(points==null)return;
                        foreach(var p in points){low=Vector2.Min(low,p);high=Vector2.Max(high,p);}
                    }
                    Include(lot.approach);
                    foreach(var landing in lot.access)Include(landing);
                    foreach(var run in lot.runs)Include(run.shape);
                    foreach(var a in lot.runs)foreach(var b in lot.runs)
                        if(SamePoint(a.b,b.a))Include(new[]{a.b+a.normal*a.limit+b.normal*b.limit});
                    lot.low=low-Vector2.one*.01f;lot.high=high+Vector2.one*.01f;
                    var lo=Vector2Int.FloorToInt(lot.low/Bin);
                    var hi=Vector2Int.FloorToInt(lot.high/Bin);
                    var seen=new HashSet<GardenLot>();
                    for(int by=lo.y;by<=hi.y;by++)for(int bx=lo.x;bx<=hi.x;bx++){
                        var key=new Vector2Int(bx,by);
                        if(!bins.TryGetValue(key,out var bucket))bins.Add(key,bucket=new List<GardenLot>());
                        foreach(var other in bucket){
                            if(!seen.Add(other))continue;
                            if(other.high.x<lot.low.x||other.high.y<lot.low.y||
                                other.low.x>lot.high.x||other.low.y>lot.high.y)continue;
                            lot.neighbours.Add(other);other.neighbours.Add(lot);
                        }
                        bucket.Add(lot);
                    }
                }
                rowIndex++;
            }
            ResolveClaims(lots,streets,size,margin,diagnostics);
            // Whole-run transactions already produce the final ownership
            // loop. Publish splits only for shared fence/post ownership and
            // removes collinear vertices; no later pass may move this seam.
            foreach(var lot in lots)Publish(lot);
            PlanPosts(lots);
            if(diagnostics!=null)CaptureOverlaps(lots,diagnostics);
            if(issues!=null)AuditGardens(lots,issues);
        }
        // Intersect final ownership triangles, only for spatially neighbouring lots.
        // Store the intersection under both owners so it survives either chunk unloading.
        static void CaptureOverlaps(List<GardenLot> lots,List<TownshipPayload.PlotDiagnostic> diagnostics){
            var loops=new Vector2[lots.Count][];
            var triangles=new int[lots.Count][];
            foreach(var lot in lots){
                var plan=Published(lot);
                var loop=loops[lot.id]=plan.HasValue?Array.ConvertAll(plan.Value.outline,lot.World):lot.core;
                triangles[lot.id]=TownshipPayload.DebugTriangles(loop);
            }
            foreach(var lot in lots)foreach(var other in lot.neighbours){
                int i=lot.id,j=other.id;
                if(i>=j)continue;
                var a=loops[i];var b=loops[j];var at=triangles[i];var bt=triangles[j];
                for(int x=0;x<at.Length;x+=3)for(int y=0;y<bt.Length;y+=3){
                    var intersection=TownshipPayload.DebugIntersection(
                        a[at[x]],a[at[x+1]],a[at[x+2]],b[bt[y]],b[bt[y+1]],b[bt[y+2]]);
                    if(intersection.Length<3)continue;
                    diagnostics[i].overlaps.Add(new TownshipPayload.DebugLoop{points=intersection,other=j});
                    // Only duplicate across chunks; both copies otherwise draw the same area.
                    if(lot.row.owner!=other.row.owner)
                        diagnostics[j].overlaps.Add(new TownshipPayload.DebugLoop{points=intersection,other=i});
                }
            }
        }
        // Editor checks only. Inspect the actual payload after local conversion,
        // including pairs assigned to different chunks.
        static void AuditGardens(List<GardenLot> lots,List<string> issues){
            var loops=new Vector2[lots.Count][];
            var lines=new List<Border>[lots.Count];
            foreach(var lot in lots){
                var plan=Published(lot);
                var loop=loops[lot.id]=plan.HasValue?Array.ConvertAll(plan.Value.outline,lot.World):lot.core;
                var fences=lines[lot.id]=new List<Border>();
                if(!plan.HasValue)continue;
                if(!Simple(new List<Border>(Edges(loop)))||!HasWidth(loop))issues.Add($"Invalid polygon {lot.id}");
                foreach(var line in plan.Value.lines)fences.Add(new Border(lot.World(line.a),lot.World(line.b)));
                for(int i=0;i<loop.Length;i++){
                    var a=loop[i];var b=loop[(i+1)%loop.Length];var c=loop[(i+2)%loop.Length];var d=loop[(i+3)%loop.Length];
                    float width=Vector2.Distance(b,c),depth=Mathf.Min(Vector2.Distance(a,b),Vector2.Distance(c,d));
                    if(width<1&&width*3<depth&&Vector2.Dot((b-a).normalized,(d-c).normalized)<-.98f&&
                        fences.Exists(e=>Covers(e,(a+b)*.5f)||Covers(e,(c+d)*.5f)))
                        issues.Add($"Inspect narrow return on plot {lot.id} at {b}");
                }
            }
            bool Inside(Vector2[] a,Vector2[] b){
                foreach(var edge in Edges(a)){
                    var p=(edge.a+edge.b)*.5f;
                    if(!TownshipPayload.InPolygon(b,p))continue;
                    bool boundary=false;
                    foreach(var e in Edges(b))if(Covers(e,p)){boundary=true;break;}
                    if(!boundary)return true;
                }
                return false;
            }
            bool Crossed(Vector2[] a,Vector2[] b){
                foreach(var e in Edges(a))foreach(var f in Edges(b))
                    if(ProperCross(e,f)&&!Covers(e,f.a)&&!Covers(e,f.b)&&!Covers(f,e.a)&&!Covers(f,e.b))return true;
                return Inside(a,b)||Inside(b,a);
            }
            foreach(var lot in lots){
                int i=lot.id;
                foreach(var other in lot.neighbours){
                    int j=other.id;
                    if(i>=j||loops[i]==lot.core&&loops[j]==other.core)continue;
                    if(Crossed(loops[i],loops[j]))issues.Add($"Overlap between plots {i} and {j}");
                    foreach(var line in lines[i])foreach(var otherLine in lines[j])
                        if(TouchesEdge(new[]{line.a,line.b},otherLine))issues.Add($"Duplicate fence between plots {i} and {j}");
                }
            }
        }
        internal static GardenRoads BoundaryRoads(IEnumerable<Route> roads,Rules r){
            var streets=new GardenRoads();
            foreach(var road in roads){
                // Smooth junctions extend by at most rounding/4. Leave a
                // further 20 cm for the physical width of the fence posts.
                float width=Asphalt(r,road.use)*.5f+r.pavement+r.rounding*.25f+.2f;
                for(int i=1;i<road.points.Length;i++)
                    streets.Add(road.points[i-1],road.points[i],width);
            }
            return streets;
        }
        void PlanGardens(bool captureDiagnostics){
            var diagnostics=captureDiagnostics?new List<TownshipPayload.PlotDiagnostic>():null;
            ResolveGardens(placed,BoundaryRoads(roads,r),Size,r.plotBuffer,r.sideSearch,r.rearSearch,diagnostics:diagnostics);
            manifest.plotDiagnostics=diagnostics?.ToArray();
            foreach(var row in placed)ReserveGarden(row);
        }

        // Bake tree choices from the same metre mask as the frontage pass.
        // Copy only the compact placements into the manifest.
        UrbanDecorationLibrary.TreeVariant[] variants;
        readonly HashSet<Vector2Int> treeCells=new HashSet<Vector2Int>();
        void SelectTrees()
        {
            treeCells.Clear();
            var cfg=manifest.settings.surfaces.decorations;
            variants=cfg?cfg.trees:null;
            const string folder="Assets/Models/Trees/Prefab";
            if(!manifest.settings.trees || manifest.settings.useTreeCatalogue ||
               !UnityEditor.AssetDatabase.IsValidFolder(folder)) return;
            var paths=Array.ConvertAll(UnityEditor.AssetDatabase.FindAssets("t:Prefab",new[]{folder}),
                id=>UnityEditor.AssetDatabase.GUIDToAssetPath(id));
            Array.Sort(paths,StringComparer.Ordinal);
            var found=new List<UrbanDecorationLibrary.TreeVariant>();
            foreach(var path in paths){
                if(!path.EndsWith("_LOD.prefab",StringComparison.OrdinalIgnoreCase)) continue;
                var prefab=UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if(!prefab) continue;
                var manual=variants==null?null:Array.Find(variants,v=>v!=null && v.prefab==prefab);
                found.Add(manual??new UrbanDecorationLibrary.TreeVariant{prefab=prefab});
            }
            if(found.Count>0) variants=found.ToArray();
        }

        void Trees(int i)
        {
            if (!manifest.settings.trees || !manifest.settings.surfaces.decorations) return;
            var cfg=manifest.settings.surfaces.decorations;
            if (!cfg.enableTrees || variants==null) return;
            int ox=i%Across*ChunkSize,oy=i/Across*ChunkSize;
            var trees=manifest.slices[i].trees;
            bool Eligible(Vector2Int cell)
            {
                int x=ox+cell.x,y=oy+cell.y;
                return (uint)x<Size && (uint)y<Size && !occupied[y*Size+x] && !manifest.plan.IndustrialAt(new Vector2(x+.5f,y+.5f));
            }
            double total=0;
            foreach(var v in variants)if(v!=null&&v.prefab&&v.weight>0)total+=v.weight;
            if(total<=0)return;
            var random=new System.Random(unchecked(r.seed*16777619^(i%Across)*73856093^(i/Across)*19349663^19319));
            int n=ChunkSize,clear=Mathf.Clamp(cfg.treeClearance,0,20);
            float spacing=Mathf.Clamp(cfg.treeSpacing,1,ChunkSize);
            for(int y=0;y<n;y++)for(int x=0;x<n;x++){
                var cell=new Vector2Int(x,y);
                if(!Eligible(cell)||random.NextDouble()>=manifest.settings.greenbeltDensity)continue;
                bool fit=true;
                for(int dy=-clear;dy<=clear&&fit;dy++)for(int dx=-clear;dx<=clear;dx++)
                    if(!Eligible(cell+new Vector2Int(dx,dy))){fit=false;break;}
                if(!fit)continue;
                var point=new Vector2Int(ox+x,oy+y);
                int radius=Mathf.CeilToInt(spacing);
                for(int dy=-radius;dy<=radius && fit;dy++)
                for(int dx=-radius;dx<=radius;dx++)
                    if(dx*dx+dy*dy<spacing*spacing && treeCells.Contains(point+new Vector2Int(dx,dy))){fit=false;break;}
                if(!fit)continue;
                double roll=random.NextDouble()*total;
                UrbanDecorationLibrary.TreeVariant selected=null;
                foreach(var v in variants){
                    if(v==null||!v.prefab||v.weight<=0)continue;
                    selected=v;roll-=v.weight;if(roll<0)break;
                }
                if(selected==null)continue;
                float scale=Mathf.Lerp(Mathf.Max(.1f,cfg.treeMinScale),Mathf.Max(.1f,cfg.treeMaxScale),(float)random.NextDouble());
                treeCells.Add(point);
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
                        ReserveGarden(row);
                }
            }
            if(layer==3)
            {
                SelectTrees();
                for(int i=0;i<Total;i++){ data.slices[i].trees.Clear(); Trees(i); }
            }
            if(layer==4)
            {
                data.lampCount=0;
                foreach(var slice in data.slices) slice.lamps.Clear();
                for(int i=0;i<roads.Count;i++) Lamps(i,new Street(roads[i].points));
            }
        }

        public void Resolve(TownshipBake bake,bool buildDetails=true,bool captureDiagnostics=false)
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
            PlanGardens(captureDiagnostics);
            for(int i=0;i<placed.Count;i++)
            {
                var row=placed[i];
                Vector2 centre=row.origin+(row.right*row.span+row.Away*row.depth)*.5f;
                Vector2 extent=new Vector2(Mathf.Abs(row.right.x)*row.span+Mathf.Abs(row.right.y)*row.depth,
                    Mathf.Abs(row.right.y)*row.span+Mathf.Abs(row.right.x)*row.depth)*.5f+Vector2.one*(row.GardenPadding+3);
                int min=manifest.Owner(centre-extent),max=manifest.Owner(centre+extent);
                for(int y=min/Across;y<=max/Across;y++)
                for(int x=min%Across;x<=max%Across;x++) bake.slices[y*Across+x].rows.Add(i);
            }
            Export(bake.plan);
            if(buildDetails)
            {
                Refresh(bake,3);
                Refresh(bake,4);
            }
        }
    }
}
