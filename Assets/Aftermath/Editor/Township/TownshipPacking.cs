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
            public readonly List<Vector2[]> obstacles=new List<Vector2[]>();
            public readonly List<Claim> targets=new List<Claim>();
            public Vector2 Axis=>(b-a).normalized;
            public Vector2 Foot(Vector2 p)=>p-normal*Distance(p);
            public float Distance(Vector2 p)=>Vector2.Dot(p-a,normal);
        }
        sealed class Piece
        {
            public Growth run;
            public Vector2[] points;
            public bool connected,paired;
            public Border target,support;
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
        static Vector2[] Clip(Vector2[] p,Vector2 origin,Vector2 normal,float shift=0){
            if(p.Length==0)return p;
            var result=new List<Vector2>(p.Length+1);
            var a=p[p.Length-1];float da=Vector2.Dot(a-origin,normal)-shift;
            if(Mathf.Abs(da)<.00025f)da=0;
            foreach(var b in p){
                float db=Vector2.Dot(b-origin,normal)-shift;
                if(Mathf.Abs(db)<.00025f)db=0;
                if(da*db<0)result.Add(Vector2.Lerp(a,b,da/(da-db)));
                if(db>=0)result.Add(b);
                a=b;da=db;
            }
            return result.Count<3?Array.Empty<Vector2>():result.ToArray();
        }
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
        // Subtract only the disputed polygon. A short neighbour cannot
        // truncate an entire long garden along an infinite cut line.
        static void Subtract(List<Vector2[]> cells,Vector2[] mask){
            if(mask.Length<3||Area2(mask)<.0001f)return;
            for(int k=cells.Count-1;k>=0;k--){
                var p=cells[k];
                if(Separate(p,mask)||Separate(mask,p))continue;
                cells.RemoveAt(k);
                for(int i=0;i<mask.Length&&p.Length>0;i++){
                    var n=Normal((mask[(i+1)%mask.Length]-mask[i]).normalized);
                    if(n==Vector2.zero)continue;
                    var outside=Clip(p,mask[i],-n);
                    if(Area2(outside)>.0001f)cells.Add(outside);
                    p=Clip(p,mask[i],n);
                }
            }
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
                        t.boundaries[active.source].style!=panel.style||t.boundaries[active.source].flipDirection!=panel.flipDirection){
                        active=new Growth{lot=lot,a=a,normal=-Normal((b-a).normalized),source=source,
                            first=source,last=source,limit=limit};
                        lot.runs.Add(active);
                    }
                    active.b=b;
                    // Extendable controls the artwork used to continue a side.
                    // The original fixed connector itself is never displaced.
                    int Connector(Vector2Int p,Vector2Int q){
                        if(fences.TryGetValue(Key(p,q),out int index)){
                            var item=t.boundaries[index];
                            if(item.kind==BoundaryKind.Fence&&item.extendable)return index;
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
            public Vector2[] Trim(Vector2[] polygon,Vector2 centre){
                Vector2 lo=polygon[0],hi=lo;
                foreach(var p in polygon){lo=Vector2.Min(lo,p);hi=Vector2.Max(hi,p);}
                var first=Vector2Int.FloorToInt(lo/Bin);
                var last=Vector2Int.FloorToInt(hi/Bin);
                var visited=new HashSet<Strip>();
                for(int y=first.y;y<=last.y;y++)for(int x=first.x;x<=last.x;x++){
                    if(!bins.TryGetValue(new Vector2Int(x,y),out var bucket))continue;
                    foreach(var road in bucket){
                        if(!visited.Add(road))continue;
                        var axis=road.axis;
                        var n=Normal(axis);
                        if(Vector2.Dot(centre-road.a,n)<0)n=-n;
                        float min=float.PositiveInfinity,max=float.NegativeInfinity;
                        float depth=float.PositiveInfinity;
                        foreach(var p in polygon){
                            float along=Vector2.Dot(p-road.a,axis);
                            min=Mathf.Min(min,along);max=Mathf.Max(max,along);
                            depth=Mathf.Min(depth,Vector2.Dot(p-road.a,n));
                        }
                        if(max< -road.radius||min>road.length+road.radius||depth>=road.radius)continue;
                        var point=road.a;
                        if(max<0||min>road.length){
                            if(min>road.length)point+=axis*road.length;
                            var cap=(centre-point).normalized;
                            // Only use a cap tangent on the exposed semicircle.
                            // Otherwise the side tangent still protects the kerb.
                            if(Vector2.Dot(cap,axis)*(max<0?1:-1)<=0)n=cap;
                        }
                        polygon=Clip(polygon,point,n,road.radius);
                        if(polygon.Length==0)return polygon;
                    }
                }
                return polygon;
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
        // One seam, parameterised once for both owners. Every cut is made in
        // this common parameter space, including shadows cast by third plots.
        sealed class Claim
        {
            public Growth left,right;
            public Vector2 a,b;
            public Border support;
            public bool retired;
            public float priority;
            public int order;
        }
        static void Propose(List<Claim> list,Growth run,Vector2 a,Vector2 b,Growth rival=null){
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
            list.Add(new Claim{support=new Border(a,b),left=run,right=rival,a=p,b=q,priority=d+(rival?.Distance((p+q)*.5f)??0),order=list.Count});
        }
        // A short movable tail continuing a longer immutable wall can share
        // that wall's bearing. Pin it only if the opposite run can meet the
        // entire tail AND part of the wall, without a blocked approach.
        static bool WallContinuation(Growth run,Growth tail){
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
            var strip=StripFor(run,tail.b,tail.a);
            if(Overlaps(strip,run.lot.approach)||run.lot.access.Exists(m=>Overlaps(strip,m)))return false;
            foreach(var other in run.lot.neighbours)
                if(Overlaps(strip,other.approach)||other.access.Exists(m=>Overlaps(strip,m))||
                    Overlaps(strip,other.core))return false;
            return true;
        }
        static void Pair(List<Claim> claims,Growth a,Growth b){
            if(Vector2.Dot(a.normal,b.normal)>=-Eps)return;
            // Equal fractional use of the two search budgets gives a straight
            // angular bisector for equal limits and respects asymmetric limits.
            var n=a.normal/a.limit-b.normal/b.limit;
            Vector2 Meet(Vector2 p)=>p+a.normal*(b.Distance(p)/b.limit/Vector2.Dot(n,a.normal));
            Propose(claims,a,Meet(a.a),Meet(a.b),b);
        }
        static Vector2[] StripFor(Growth run,Vector2 a,Vector2 b){
            var first=run.Foot(a);var last=run.Foot(b);
            if(SamePoint(first,a))return new[]{first,b,last};
            if(SamePoint(last,b))return new[]{first,a,last};
            return new[]{first,a,b,last};
        }
        // Project only the portion of a convex blocker inside the proposed
        // strip. Remove the entire occluded interval, never an island behind it.
        static void Shadow(Growth run,Vector2 a,Vector2 b,Vector2[] strip,Vector2[] mask,List<Vector2> blocked){
            if(mask==null||!Overlaps(strip,mask))return;
            foreach(var edge in Edges(strip)){
                mask=Clip(mask,edge.a,Normal((edge.b-edge.a).normalized));
                if(mask.Length==0)return;
            }
            if(!HasWidth(mask))return;
            float lo=1,hi=0;
            var axis=run.Axis/Vector2.Dot(b-a,run.Axis);
            foreach(var p in mask){
                float t=Vector2.Dot(p-a,axis);
                lo=Mathf.Min(lo,t);hi=Mathf.Max(hi,t);
            }
            blocked.Add(new Vector2(Mathf.Clamp01(lo),Mathf.Clamp01(hi)));
        }
        static void Blocked(Growth run,Vector2 a,Vector2 b,List<Vector2> blocked){
            if(run==null)return;
            var strip=StripFor(run,a,b);
            void Check(Vector2[] mask)=>Shadow(run,a,b,strip,mask,blocked);
            foreach(var mask in run.obstacles)Check(mask);
            foreach(var part in run.lot.pieces)Check(part.points);
            foreach(var other in run.lot.neighbours)
                foreach(var part in other.pieces)Check(part.points);
        }
        static bool AddStrip(Growth run,Vector2 a,Vector2 b,Claim claim){
            if(run==null)return true;
            var points=StripFor(run,a,b);
            if(!HasWidth(points))return false;
            // A displaced fence cannot invent a connecting style.
            if(run.first<0&&!SamePoint(run.Foot(a),a)||run.last<0&&!SamePoint(run.Foot(b),b))return false;
            var lot=run.lot;
            lot.pieces.Add(new Piece{points=points,run=run,target=new Border(a,b),support=claim.support,paired=claim.right!=null});
            lot.perimeter.Clear();
            return Trace(lot);
        }
        // Close a pocket only between accepted target edges. On one run the
        // missing edge must already belong to the receiver. Around a corner
        // follow the two actual supports up to their intersection, subtracting
        // protected approaches before testing finite support and connectivity.
        static void JoinReturns(GardenLot lot,GardenRoads streets,int size,float margin){
            int count=lot.pieces.Count;
            for(int i=0;i<count;i++)for(int j=0;j<count;j++){
                if(i==j)continue;
                var left=lot.pieces[i];var right=lot.pieces[j];
                var a=left.run;var b=right.run;
                var p=left.target.b;var q=right.target.a;
                var x=a.Foot(p);var y=b.Foot(q);
                if(SamePoint(p,q)||SamePoint(p,x)||SamePoint(q,y))continue;
                var loop=new List<Vector2>{p};
                if(a==b){
                    if(Vector2.Dot(y-x,a.Axis)<=Eps)continue;
                    bool supported=false;
                    foreach(var other in lot.neighbours)
                        if(other.perimeter.Exists(e=>Covers(e,p)&&Covers(e,q))){supported=true;break;}
                    if(!supported)continue;
                }else{
                    if(!SamePoint(a.b,b.a)||Mathf.Abs(Vector2.Dot(a.Axis,b.Axis))>.001f||
                        left.paired||right.paired)continue;
                    var u=(p-left.target.a).normalized;var v=(right.target.b-q).normalized;
                    float det=Cross2(u,v);
                    if(Mathf.Abs(det)<Eps)continue;
                    var corner=p+u*(Cross2(q-p,v)/det);
                    if(Vector2.Dot(corner-p,u)<-Eps||Vector2.Dot(q-corner,v)<-Eps||
                        a.Distance(corner)>a.limit+Eps||b.Distance(corner)>b.limit+Eps)continue;
                    if(!SamePoint(corner,p)&&!SamePoint(corner,q))loop.Add(corner);
                }
                loop.Add(q);loop.Add(y);
                if(!SamePoint(x,y))loop.Add(x);
                // A partial run can leave its original corner inside this
                // polygon. Keep the two authored base segments in the loop.
                if(a!=b&&!SamePoint(x,a.b)&&!SamePoint(y,a.b))continue;
                var pocket=loop.ToArray();
                bool convex=true;
                for(int k=0;k<loop.Count;k++){
                    var t=loop[(k+1)%loop.Count];
                    if(Cross2(t-loop[k],loop[(k+2)%loop.Count]-t)<-Eps)convex=false;
                }
                if(!convex||!HasWidth(pocket))continue;
                var cells=new List<Vector2[]>{pocket};
                foreach(var other in lot.neighbours)
                    if(other.approach!=null&&Overlaps(pocket,other.approach))Subtract(cells,other.approach);
                bool Clear(Vector2[] poly){
                    if(!HasWidth(poly)||Overlaps(poly,lot.core)||Overlaps(poly,lot.approach)||
                        lot.access.Exists(m=>Overlaps(poly,m))||lot.pieces.Exists(t=>Overlaps(poly,t.points)))return false;
                    foreach(var point in poly){
                        if(point.x<margin||point.y<margin||point.x>size-margin||point.y>size-margin)return false;
                        if(a!=b&&(!OnSupport(left,point)||!OnSupport(right,point)))return false;
                    }
                    foreach(var other in lot.neighbours)
                        if(Overlaps(poly,other.core)||Overlaps(poly,other.approach)||
                            other.access.Exists(m=>Overlaps(poly,m))||other.pieces.Exists(t=>Overlaps(poly,t.points)))return false;
                    if(streets!=null)foreach(var road in streets.Obstacles(poly))if(Overlaps(poly,road))return false;
                    return true;
                }
                bool OnSupport(Piece piece,Vector2 point){
                    var e=piece.support;
                    return Mathf.Abs(Cross2((e.b-e.a).normalized,point-e.a))>2*Eps||Covers(e,point);
                }
                if(cells.Count==0||cells.Exists(t=>!Clear(t)))continue;
                int saved=lot.pieces.Count;
                foreach(var cell in cells)lot.pieces.Add(new Piece{run=a,points=cell});
                lot.perimeter.Clear();
                if(!Trace(lot)||lot.pieces.Count!=saved+cells.Count||
                    lot.perimeter.Exists(e=>Covers(e,(p+x)*.5f)||Covers(e,(q+y)*.5f)))Restore(lot,saved);
            }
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
                    if(Along(old.a)>Along(c.b)+Eps||Along(c.a)>Along(old.b)+Eps||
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

        // A clipped interval needs a real anchor. A slit between blockers
        // cannot justify two long new parallel returns. Full authored spans
        // (even genuinely narrow gardens) are exempt from the aspect check.
        static bool Anchored(Growth run,Vector2 a,Vector2 b){
            var first=run.Foot(a);var last=run.Foot(b);
            bool start=SamePoint(first,run.a),end=SamePoint(last,run.b);
            if(start&&end)return true;
            float depth=Mathf.Max(run.Distance(a),run.Distance(b));
            float width=Vector2.Distance(first,last);
            if(width*3+Eps<depth||width*3<Vector2.Distance(run.a,run.b)&&width*2<depth)return false;
            return start||end||run.lot.pieces.Exists(piece=>piece.run==run&&
                Array.Exists(piece.points,p=>SamePoint(p,first)||SamePoint(p,last)));
        }
        // Two independent targets can each be wide yet leave a long slit
        // back to the original fence. Keep the nearer proposal in that case.
        static bool LeavesSlit(Growth run,Vector2 a,Vector2 b){
            foreach(var part in run.lot.pieces){
                if(part.run!=run)continue;
                var axis=run.Axis;
                bool Narrow(Vector2 x,Vector2 y){
                    float width=Vector2.Dot(y-x,axis);
                    return width>2*Eps&&width<1&&width*3<Mathf.Min(run.Distance(x),run.Distance(y));
                }
                if(Narrow(part.target.b,a)||Narrow(b,part.target.a))return true;
            }
            return false;
        }
        static bool Continues(Growth run,Vector2 a,Vector2 b)=>run.lot.pieces.Exists(p=>
            p.run==run&&(SamePoint(p.target.b,a)||SamePoint(p.target.a,b)));

        static void ResolveClaims(List<GardenLot> lots,GardenRoads streets,int size,float margin,List<TownshipPayload.PlotDiagnostic> diagnostics){
            var claims=new List<Claim>();
            var pinned=new HashSet<Growth>();
            foreach(var lot in lots)foreach(var run in lot.runs)foreach(var other in lot.neighbours)
                foreach(var tail in other.runs){
                    if(!WallContinuation(run,tail))continue;
                    var strip=StripFor(run,tail.b,tail.a);
                    bool blocked=false;
                    if(streets!=null)foreach(var road in streets.Obstacles(strip))if(Overlaps(strip,road)){blocked=true;break;}
                    if(!blocked)pinned.Add(tail);
                }
            foreach(var lot in lots)foreach(var run in lot.runs){
                if(pinned.Contains(run))continue;
                void Obstacle(Vector2[] polygon,bool target){
                    if(polygon==null||Separate(run.shape,polygon)||Separate(polygon,run.shape)){
                        // A target exactly at the limit has zero area in the strip.
                        if(!target||polygon==null)return;
                    }else run.obstacles.Add(polygon);
                    if(target)foreach(var e in Edges(polygon))Propose(claims,run,e.b,e.a);
                }
                Obstacle(lot.approach,false);
                foreach(var landing in lot.access)Obstacle(landing,false);
                foreach(var other in lot.neighbours){
                    Obstacle(other.approach,false);
                    foreach(var landing in other.access)Obstacle(landing,false);
                    Obstacle(other.core,false);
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
                if(streets!=null)foreach(var road in streets.Obstacles(run.shape))Obstacle(road,true);
                // The map boundary is a keep-out, never an expansion target.
                foreach(var p in run.shape)if(p.x<margin||p.y<margin||p.x>size-margin||p.y>size-margin){
                    float m=margin,h=size-margin,z=size;
                    void Outside(Vector2 a,Vector2 b){
                        var d=Normal((b-a).normalized)*z;
                        Obstacle(new[]{a,b,b+d,a+d},false);
                    }
                    Outside(new Vector2(m,-z),new Vector2(m,z*2));
                    Outside(new Vector2(h,z*2),new Vector2(h,-z));
                    Outside(new Vector2(z*2,m),new Vector2(-z,m));
                    Outside(new Vector2(-z,h),new Vector2(z*2,h));
                    break;
                }
            }
            // Snapshot the actual proposal strips before any conflict resolution.
            // The capture never feeds back into the solver.
            if(diagnostics!=null)foreach(var claim in claims){
                diagnostics[claim.left.lot.id].proposed.Add(new TownshipPayload.DebugLoop{points=StripFor(claim.left,claim.a,claim.b)});
                if(claim.right!=null)diagnostics[claim.right.lot.id].proposed.Add(new TownshipPayload.DebugLoop{points=StripFor(claim.right,claim.b,claim.a)});
            }
            CollectTargets(claims);
            claims.Sort((x,y)=>x.priority!=y.priority?x.priority.CompareTo(y.priority):x.order.CompareTo(y.order));
            foreach(var claim in claims){
                var left=claim.left;var right=claim.right;
                var blocked=new List<Vector2>();
                Blocked(left,claim.a,claim.b,blocked);
                int split=blocked.Count;
                Blocked(right,claim.b,claim.a,blocked);
                for(int i=split;i<blocked.Count;i++)blocked[i]=new Vector2(1-blocked[i].y,1-blocked[i].x);
                blocked.Sort((x,y)=>x.x.CompareTo(y.x));
                blocked.Add(Vector2.one);
                float start=0,best=0;
                Vector2 from=default,to=default;
                foreach(var interval in blocked){
                    float end=interval.x;
                    if(end-start>best){
                        var a=Vector2.Lerp(claim.a,claim.b,start);
                        var b=Vector2.Lerp(claim.a,claim.b,end);
                        bool valid=Anchored(left,a,b);
                        if(right!=null){
                            // A single full bisector can end inside the longer run.
                            // Refuse a grazing contact between two long runs.
                            float span=Mathf.Min((left.b-left.a).magnitude,(right.b-right.a).magnitude);
                            bool complete=SamePoint(a,claim.a)&&SamePoint(b,claim.b);
                            bool SafeEnd(Growth run,Vector2 first,Vector2 last)=>
                                Continues(run,first,last)||Vector2.Dot(last-first,run.Axis)*3+Eps>=
                                    Mathf.Max(run.Distance(first),run.Distance(last));
                            valid=complete?Vector2.Distance(a,b)*4+Eps>=span||
                                SafeEnd(left,a,b)&&SafeEnd(right,b,a):valid&&Anchored(right,b,a);
                        }
                        if(valid&&Vector2.Distance(a,b)>.005f&&!LeavesSlit(left,a,b)&&
                            (right==null||!LeavesSlit(right,b,a))){
                            best=end-start;from=a;to=b;
                        }
                    }
                    start=Mathf.Max(start,interval.y);
                }
                if(best<=0)continue;
                int l=left.lot.pieces.Count,r=right?.lot.pieces.Count??0;
                if(!AddStrip(left,from,to,claim)||!AddStrip(right,to,from,claim)){
                    Restore(left.lot,l);
                    if(right!=null)Restore(right.lot,r);
                }
            }
            foreach(var lot in lots){
                JoinReturns(lot,streets,size,margin);
                // Leave untouched Workshop modules (including their original posts)
                // in place when only another side of the same plot found a target.
                for(int i=lot.runs.Count-1;i>=0;i--){
                    var run=lot.runs[i];
                    if(lot.pieces.Exists(piece=>piece.run==run))continue;
                    lot.fixedEdges.Add(new Border(run.a,run.b,null,run.source));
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
                yield return new Border(e.a+dir*last,e.a+dir*value,e.run);
                last=value;
            }
        }
        static bool Trace(GardenLot lot){
            // Connectivity must use a real edge, not just a point at a corner.
            var queue=new Queue<Piece>();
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
            lot.pieces.RemoveAll(piece=>!piece.connected);
            if(lot.pieces.Count==0)return false;
            var edges=new List<Border>(Edges(lot.core));
            foreach(var part in lot.pieces)edges.AddRange(Edges(part.points,part.run));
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
        // Simplify the *ownership loops*, not the individual rendered panels.
        // Split both sides of every shared edge first, so a corner can only
        // be removed simultaneously from the two gardens which own it.
        static void SimplifyGardens(List<GardenLot> lots,GardenRoads streets,int size,float margin){
            foreach(var lot in lots){
                if(lot.perimeter.Count==0)continue;
                var others=new List<Border>(lot.fixedEdges);
                others.AddRange(lot.wallEdges);
                foreach(var other in lot.neighbours){
                    others.AddRange(other.perimeter);
                    others.AddRange(other.fixedEdges);
                    others.AddRange(other.wallEdges);
                }
                var split=new List<Border>();
                foreach(var edge in lot.perimeter)split.AddRange(Split(edge,others));
                lot.perimeter.Clear();lot.perimeter.AddRange(split);
            }
            // Bounded passes; every accepted operation reduces edge count.
            for(int pass=0;pass<3;pass++){
                bool changed=false;
                foreach(var lot in lots){
                    for(int i=0;i<lot.perimeter.Count&&lot.perimeter.Count>3;){
                        if(SimplifyCorner(lot,i,streets,size,margin)){changed=true;i=Mathf.Max(0,i-1);}
                        else i++;
                    }
                }
                if(!changed)break;
            }
        }
        // Synthetic ownership fixtures for the editor checks: empty
        // triangular pocket, shared zigzag, and an immovable anchor.
        internal static bool CheckFenceSimplification(Row row,float angle=0){
            var axis=new Vector2(Mathf.Cos(angle),Mathf.Sin(angle));
            Vector2 P(float x,float y)=>new Vector2(32,32)+axis*(x-12)+Normal(axis)*(y-12);
            GardenLot Make(Vector2[] outline,Vector2[] core,int id){
                var lot=new GardenLot{row=row,core=core,id=id};
                var growth=new Growth{lot=lot,source=0,shape=new[]{P(8,8),P(18,8),P(18,18),P(8,18)}};
                lot.runs.Add(growth);
                lot.perimeter.AddRange(Edges(outline,growth));
                return lot;
            }
            var bottom=new[]{P(10,10),P(14,10),P(14,14),P(12,13.6f),P(10,14)};
            var bottomCore=new[]{P(10,10),P(14,10),P(14,12),P(10,12)};
            var top=new[]{P(10,14),P(12,13.6f),P(14,14),P(14,17),P(10,17)};
            var topCore=new[]{P(10,15),P(14,15),P(14,17),P(10,17)};
            var a=Make(bottom,bottomCore,0);var b=Make(top,topCore,1);
            a.neighbours.Add(b);b.neighbours.Add(a);
            // Both ownership loops lose the same bend.
            if(!SimplifyCorner(a,2,null,64,0)||a.perimeter.Count!=4||b.perimeter.Count!=4)return false;
            var pocket=new[]{P(10,10),P(14,10),P(14,14),P(12,13),P(10,14)};
            a=Make(pocket,bottomCore,0);
            b=Make(new[]{P(10,14),P(12,14),P(14,14),P(14,17),P(10,17)},topCore,1);
            a.neighbours.Add(b);b.neighbours.Add(a);
            // Fill the unowned triangular pocket against a straight fence.
            if(!SimplifyCorner(a,2,null,64,0)||a.perimeter.Count!=4)return false;
            a=Make(bottom,bottomCore,0);
            a.fixedEdges.Add(new Border(P(12,12),P(12,13.6f)));
            if(SimplifyCorner(a,2,null,64,0))return false;
            a=Make(bottom,bottomCore,0);
            var road=new GardenRoads();road.Add(P(8,15),P(18,15),1.2f);
            return !SimplifyCorner(a,2,road,64,0);
        }
        static bool SameEdge(Border a,Border b)=>SamePoint(a.a,b.b)&&SamePoint(a.b,b.a);
        static bool ProperCross(Border a,Border b)=>
            Cross2(a.b-a.a,b.a-a.a)*Cross2(a.b-a.a,b.b-a.a)<-Eps*Eps&&
            Cross2(b.b-b.a,a.a-b.a)*Cross2(b.b-b.a,a.b-b.a)<-Eps*Eps;
        static bool InTriangle(Vector2[] triangle,Vector2 p){
            foreach(var edge in Edges(triangle))
                if(Cross2((edge.b-edge.a).normalized,p-edge.a)<=2*Eps)return false;
            return true;
        }
        static bool CutsTriangle(Vector2[] triangle,Border edge){
            if(InTriangle(triangle,edge.a)||InTriangle(triangle,edge.b)||
                InTriangle(triangle,(edge.a+edge.b)*.5f))return true;
            foreach(var side in Edges(triangle))if(ProperCross(side,edge))return true;
            return false;
        }
        static bool Overlaps(Vector2[] a,Vector2[] b)=>b!=null&&!Separate(a,b)&&!Separate(b,a);
        static bool AllowedTriangle(GardenLot lot,Vector2[] triangle,GardenRoads streets,int size,float margin){
            foreach(var p in triangle)
                if(p.x<margin-Eps||p.y<margin-Eps||p.x>size-margin+Eps||p.y>size-margin+Eps)return false;
            if(streets!=null&&Area2(streets.Trim(triangle,(lot.core[0]+lot.core[2])*.5f))<Area2(triangle)-.005f)
                return false;
            // A cleanup must not expand beyond the authored directional
            // allowance. Unclaimed land stays outside the ownership loop.
            var remaining=new List<Vector2[]>{triangle};
            Subtract(remaining,lot.core);
            if(lot.pieces.Count==0)foreach(var run in lot.runs)Subtract(remaining,run.shape);
            else foreach(var piece in lot.pieces)Subtract(remaining,piece.points);
            foreach(var piece in remaining)if(HasWidth(piece))return false;
            return true;
        }
        static bool MovablePair(GardenLot lot,Border a,Border b){
            if(a.run==null||b.run==null)return false;
            var t=lot.row.At(lot.member);
            var first=t.boundaries[a.run.source];var second=t.boundaries[b.run.source];
            return first.style==second.style&&first.flipDirection==second.flipDirection;
        }
        static bool SimplifyCorner(GardenLot lot,int index,GardenRoads streets,int size,float margin){
            var loop=lot.perimeter;
            int next=(index+1)%loop.Count;
            var a=loop[index];var b=loop[next];
            if(!MovablePair(lot,a,b)||!SamePoint(a.b,b.a))return false;
            var chord=new Border(a.a,b.b,a.run);
            float length=(chord.b-chord.a).magnitude;
            if(length<.05f)return false;
            float turn=Cross2(chord.b-chord.a,a.b-chord.a);
            float displacement=Mathf.Abs(turn)/length;
            // Consider a straight shortcut for doglegs and shallow bends,
            // and a wider shortcut only where it meets an existing boundary.
            if(displacement>2f||Mathf.Abs(turn)<.005f||
                (a.b-a.a).magnitude+(b.b-b.a).magnitude-length<.025f)return false;
            var triangle=turn<0?new[]{a.a,a.b,b.b}:new[]{a.a,b.b,a.b};
            bool grows=turn>0;
            if(Overlaps(triangle,lot.core)||Overlaps(triangle,lot.approach))return false;
            GardenLot shared=null;int sharedIndex=-1;
            var supports=new List<Border>();
            foreach(var other in lot.neighbours){
                var edges=other.perimeter;
                for(int j=0;j<edges.Count;j++){
                    var e=edges[j];var f=edges[(j+1)%edges.Count];
                    if(Covers(chord,e.a)||Covers(chord,e.b)||Covers(e,chord.a))supports.Add(e);
                    if(SameEdge(e,b)&&SameEdge(f,a)){
                        if(shared!=null||edges.Count<=3||!MovablePair(other,e,f))return false;
                        shared=other;sharedIndex=j;
                    }
                }
                foreach(var e in other.fixedEdges)
                    if(Covers(chord,e.a)||Covers(chord,e.b)||Covers(e,chord.a))supports.Add(e);
            }
            // Do not cut back a lone owner's valid wall or kerb contact.
            if(!grows&&shared==null)return false;
            if(displacement>.5f){
                foreach(var span in Split(chord,supports))
                    if(!supports.Exists(e=>Covers(e,span.a)&&Covers(e,span.b)))return false;
            }
            if(grows&&!AllowedTriangle(lot,triangle,streets,size,margin))return false;
            if(shared!=null&&!grows&&!AllowedTriangle(shared,triangle,streets,size,margin))return false;
            // A fixed fence/wall/gate or another garden's junction is an
            // anchor. Never erase it, cut through it or move it independently.
            bool Protected(List<Border> edges){
                foreach(var e in edges)
                    if(Covers(e,a.b)||CutsTriangle(triangle,e)||ProperCross(chord,e))return true;
                return false;
            }
            if(Protected(lot.fixedEdges)||Protected(lot.wallEdges)||Protected(lot.interiorEdges))return false;
            for(int j=0;j<loop.Count;j++){
                if(j==index||j==next)continue;
                var e=loop[j];
                if(CutsTriangle(triangle,e)||ProperCross(chord,e)||Covers(chord,e.a)&&
                    !SamePoint(e.a,chord.a)&&!SamePoint(e.a,chord.b))return false;
                if(j!=(index+loop.Count-1)%loop.Count&&j!=(next+1)%loop.Count&&
                    (Covers(e,chord.a)||Covers(e,chord.b)))return false;
            }
            foreach(var other in lot.neighbours){
                if(Protected(other.fixedEdges)||Protected(other.wallEdges)||Protected(other.interiorEdges)||
                    Overlaps(triangle,other.core)||Overlaps(triangle,other.approach))return false;
                // Other owners cannot be swallowed by the shortcut. A shared
                // pair is a transfer between those two owners, never a gap.
                var edges=other.perimeter;
                for(int j=0;j<edges.Count;j++){
                    if(other==shared&&(j==sharedIndex||j==(sharedIndex+1)%edges.Count))continue;
                    var e=edges[j];
                    if(Covers(e,a.b)||CutsTriangle(triangle,e)||ProperCross(chord,e))return false;
                }
                if(other!=shared&&edges.Count>0&&TownshipPayload.InPolygon(
                    edges.ConvertAll(e=>e.a).ToArray(),(triangle[0]+triangle[1]+triangle[2])/3f))return false;
            }
            void Replace(List<Border> edges,int j){
                int k=(j+1)%edges.Count;
                var first=edges[j];var last=edges[k];
                first.b=last.b;edges[j]=first;edges.RemoveAt(k);
            }
            Replace(loop,index);
            if(shared!=null)Replace(shared.perimeter,sharedIndex);
            return true;
        }

        // Clip fragments on the same line should not each restart a panel.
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
                int source=run.source;
                if(Mathf.Abs(Vector2.Dot((span.b-span.a).normalized,run.normal))>.99999f)
                    source=Vector2.Distance(mid,run.a)<Vector2.Distance(mid,run.b)?run.first:run.last;
                if(source<0)source=run.first>=0?run.first:run.last;
                var a=lot.Local(span.a);var b=lot.Local(span.b);
                AppendLine(lines,lot.row.At(lot.member),a,b,source);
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
            // Cleanup is transactional across owners. If any proposed shortcut
            // pinches a loop, keep the valid pre-cleanup topology for all owners.
            var original=new Dictionary<GardenLot,Border[]>();
            foreach(var lot in lots)if(lot.perimeter.Count>0)original.Add(lot,lot.perimeter.ToArray());
            SimplifyGardens(lots,streets,size,margin);
            if(lots.Exists(l=>l.pieces.Count>0&&!Simple(l.perimeter)))
                foreach(var pair in original){
                    pair.Key.perimeter.Clear();pair.Key.perimeter.AddRange(pair.Value);
                }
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
