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

        // All rows compete for the same land before the chunk split. Reduce both
        // extensions together until the separating axis test permits contact.
        static Plot Parcel(Row row,float extra) => new Plot {
            centre=row.origin+(row.right*row.span+row.Away*(row.depth+extra))*.5f,
            along=row.right,frontage=row.span,depth=row.depth+extra,use=Use.Housing
        };

        void ReserveGarden(Row row)
        {
            var lot=Parcel(row,row.garden);
            float radius=(lot.frontage+lot.depth)*.5f+6;
            for(int y=Mathf.Max(0,(int)(lot.centre.y-radius));y<Size && y<=lot.centre.y+radius;y++)
            for(int x=Mathf.Max(0,(int)(lot.centre.x-radius));x<Size && x<=lot.centre.x+radius;x++)
            {
                var d=new Vector2(x+.5f,y+.5f)-lot.centre;
                float along=Vector2.Dot(d,row.right)+row.span*.5f;
                float depth=Vector2.Dot(d,row.Away)+lot.depth*.5f;
                if((along>=0 && along<=row.span && depth>=0 &&
                   depth<=row.depth+TownshipPayload.GardenAt(row.garden,row.rearFit,along))||
                   (row.sideJoins!=null&&Array.Exists(row.sideJoins,j=>j.Contains(new Vector2(along,depth)))))
                    occupied[y*Size+x]=true;
            }
        }

        static bool Touches(Plot a,Plot b)
        {
            var delta=a.centre-b.centre;
            bool Apart(Vector2 axis,float length) =>
                2*Mathf.Abs(Vector2.Dot(delta,axis))>=length+
                Mathf.Abs(Vector2.Dot(b.along,axis))*b.frontage+Mathf.Abs(Vector2.Dot(Normal(b.along),axis))*b.depth;
            if(Apart(a.along,a.frontage)||Apart(Normal(a.along),a.depth)) return false;
            var tmp=a;a=b;b=tmp;
            return !Apart(a.along,a.frontage)&&!Apart(Normal(a.along),a.depth);
        }

        // Each joined row shares a rear datum. Use the smallest permitted depth.
        // An attached fixed end must never be torn away from a moving run.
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

        // A fixed residential rear fence can be a target, provided it is
        // continuous. It is never moved or removed to accommodate a neighbour.
        static bool ContinuousRearFence(Row row){
            for(int j=0;j<row.count;j++){
                var t=row.At(j);
                if(t.category==BuildingCategory.Shop||t.category==BuildingCategory.Industrial||
                    t.category==BuildingCategory.Other||t.boundaries==null||Row.DepthOf(t)!=row.depth)return false;
                int h=Row.DepthOf(t),w=Row.WidthOf(t),count=0;
                foreach(var panel in t.boundaries){
                    if(panel==null||!panel.Model||panel.kind==BoundaryKind.Bollard)continue;
                    for(int k=0;k<panel.span;k++){
                        panel.Cells(k,out var a,out var b);
                        a=UrbanSurfaceConnections.NormalCell(t,a.x,a.y);
                        b=UrbanSurfaceConnections.NormalCell(t,b.x,b.y);
                        if(Mathf.Max(a.y,b.y)!=h)continue;
                        if(panel.kind!=BoundaryKind.Fence)return false;
                        count++;
                    }
                }
                if(count!=w)return false;
            }
            return true;
        }

        void PlanGardens(bool[] roadsOnly)
        {
            var bins=new Dictionary<Vector2Int,List<Row>>();
            var pairs=new List<(Row a,Row b)>();
            var adjacent=new List<(Row left,Row right)>();
            var limits=new Dictionary<Row,float>();
            var flexible=new HashSet<Row>();
            var owners=new HashSet<Row>();
            var nearby=new Dictionary<Row,List<Row>>();
            foreach(var row in placed)
            {
                nearby[row]=new List<Row>();
                int permitted=GardenLimit(row,out bool continuous);
                if(continuous && permitted>0)flexible.Add(row);
                if(ContinuousRearFence(row))owners.Add(row);
                if(permitted>0)
                {
                    // Check the road and plot mask beyond the existing rear line.
                    for(int m=1;m<=permitted;m++){
                        bool free=FitsBoundary(Parcel(row,m));
                        for(float x=.25f;free && x<row.span;x+=.5f)
                        for(float y=m-.75f;y<m;y+=.5f){
                            var p=row.origin+row.right*x+row.Away*(row.depth+y);
                            var cell=Vector2Int.FloorToInt(p);
                            if((uint)cell.x>=Size || (uint)cell.y>=Size ||
                               roadsOnly[cell.y*Size+cell.x])
                                free=false;
                        }
                        if(!free) break;
                        row.garden=m;
                    }
                }
                limits[row]=row.garden;
                var box=Parcel(row,5);
                var pad=Vector2.one*((box.frontage+box.depth)*.5f+6);
                var lo=Vector2Int.FloorToInt((box.centre-pad)/Bin);
                var hi=Vector2Int.FloorToInt((box.centre+pad)/Bin);
                var seen=new HashSet<Row>();
                for(int y=lo.y;y<=hi.y;y++)
                for(int x=lo.x;x<=hi.x;x++){
                    var key=new Vector2Int(x,y);
                    if(!bins.TryGetValue(key,out var list)) bins[key]=list=new List<Row>();
                    foreach(var other in list)
                        if(seen.Add(other)){
                            var area=Parcel(row,5.01f);area.frontage+=10;
                            var otherArea=Parcel(other,5.01f);otherArea.frontage+=10;
                            if(Touches(area,otherArea)){
                                pairs.Add((other,row));
                                nearby[row].Add(other);nearby[other].Add(row);
                            }
                            if(Vector2.Dot(other.right,row.right)>.86f){
                                if(Vector2.Dot(row.origin-other.origin,row.right)>0) adjacent.Add((other,row));
                                else adjacent.Add((row,other));
                            }
                        }
                    list.Add(row);
                }
            }
            foreach(var (a,b) in pairs){
                float low=0,high=Mathf.Max(a.garden,b.garden);
                if(!Touches(Parcel(a,a.garden),Parcel(b,b.garden))) continue;
                for(int k=0;k<16;k++){
                    float mid=(low+high)*.5f;
                    if(Touches(Parcel(a,Mathf.Min(a.garden,mid)),Parcel(b,Mathf.Min(b.garden,mid)))) high=mid;
                    else low=mid;
                }
                a.garden=Mathf.Min(a.garden,low);
                b.garden=Mathf.Min(b.garden,low);
            }
            // Pairwise shrinking is only a collision-free starting point. Recover
            // unused space independently before choosing the shared lines.
            foreach(var row in placed){
                float low=row.garden,high=limits[row];
                bool Clear(float depth){
                    foreach(var other in nearby[row])
                        if(Touches(Parcel(row,depth),Parcel(other,other.garden)))return false;
                    return true;
                }
                if(Clear(high))row.garden=high;
                else{
                    for(int k=0;k<14;k++){
                        float mid=(low+high)*.5f;
                        if(Clear(mid))low=mid;else high=mid;
                    }
                    row.garden=low;
                }
            }
            var retainedSides=new HashSet<(Row,int)>();
            ResolveRearRuns(placed,pairs,limits,flexible,nearby,owners,retainedSides,roadsOnly,Size);
            ResolveSideRuns(pairs,nearby,roadsOnly,Size,retainedSides);
            // Connect consecutive detached and semi-detached rear runs on the
            // same street, including gentle bends. Never bridge an authored opening.
            foreach(var (left,right) in adjacent){
                if(left.garden<=0 || right.garden<=0 || left.route!=right.route) continue;
                if(Array.Exists(left.sideJoins??Array.Empty<TownshipPayload.SideJoin>(),j=>j.x==left.span-left.gap)||
                   Array.Exists(right.sideJoins??Array.Empty<TownshipPayload.SideJoin>(),j=>j.x==right.gap))continue;
                // Do not bridge across a run where the rear corner is already
                // owned by a neighbouring fence.
                bool Covered(Row row,float x)=>row.sharedRear!=null&&Array.Exists(row.sharedRear,c=>x>=c.x-.001f&&x<=c.y+.001f);
                if(Covered(left,left.span-left.gap)||Covered(right,right.gap))continue;
                var start=RearPoint(left,left.span-left.gap);
                var end=RearPoint(right,right.gap);
                float gap=Vector2.Distance(start,end);
                var axis=(end-start).normalized;
                if(gap<.01f || gap>Mathf.Min(limits[left],limits[right]) ||
                   Vector2.Dot(axis,left.right)<.8f || Vector2.Dot(axis,right.right)<.8f)continue;
                if(!RearCorner(left,left.count-1,true) || !RearCorner(right,0,false)) continue;
                bool clear=true;
                for(float s=.1f;s<gap;s+=.25f){
                    var sample=start+axis*s;
                    var cell=Vector2Int.FloorToInt(sample);
                    foreach(var other in nearby[left]){
                        if(other==right)continue;
                        var d=sample-other.origin;
                        float x=Vector2.Dot(d,other.right),y=Vector2.Dot(d,other.Away);
                        if(x>=0 && x<=other.span && y>=0 && y<=other.depth+TownshipPayload.GardenAt(other.garden,other.rearFit,x)){clear=false;break;}
                    }
                    if(!clear)break;
                    if((uint)cell.x>=Size || (uint)cell.y>=Size || roadsOnly[cell.y*Size+cell.x]){clear=false;break;}
                }
                if(clear && (left.rearLink==0 || gap<left.rearLink)){
                    left.rearLink=gap;
                    left.linkDirection=new Vector2(Vector2.Dot(axis,left.right),Vector2.Dot(axis,left.Away));
                }
            }
            foreach(var row in placed) ReserveGarden(row);
        }

        // Find the continuous authored side fence running back from its last
        // fixed anchor. A gate, opening or change of style terminates the run.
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

        // A run is an authored, continuous side fence between its fixed wall
        // anchor and its fitted rear corner. Propose a lateral sweep for each
        // end, rather than requiring either fence to reach the other's old line.
        sealed class SideRunPlan
        {
            public Row row;
            public int side,x,from,allowance,order;
            public Vector2 anchor,rear,outward,rearOutward,axis;
            public (Row,int) Key=>(row,side);
        }

        sealed class SideMove
        {
            public SideRunPlan run;
            public Vector2 join,target;
            public float lo,hi,first,last;
            public readonly List<TownshipPayload.SideSpan> spans=new List<TownshipPayload.SideSpan>();
            public Vector2[] Strip()=>new[]{run.anchor,join,target,run.rear};
        }

        static Vector2 SideWorld(Row row,Vector2 p)=>row.origin+row.right*p.x+row.Away*p.y;
        static Vector2 SideLocal(Row row,Vector2 p){
            p-=row.origin;
            return new Vector2(Vector2.Dot(p,row.right),Vector2.Dot(p,row.Away));
        }

        static Vector2[] GardenPolygon(Row row){
            float left=row.gap,right=row.span-row.gap;
            return new[]{SideWorld(row,new Vector2(left,0)),SideWorld(row,new Vector2(right,0)),
                RearPoint(row,right),RearPoint(row,left)};
        }

        static Vector2[] SideStrip(Row row,TownshipPayload.SideJoin j)=>
            new[]{SideWorld(row,j.anchor),SideWorld(row,j.join),SideWorld(row,j.target),SideWorld(row,j.rear)};

        static float StripArea(Vector2[] p){
            float Cross(Vector2 a,Vector2 b)=>a.x*b.y-a.y*b.x;
            return Mathf.Abs(Cross(p[1]-p[0],p[2]-p[0])+Cross(p[2]-p[0],p[3]-p[0]))*.5f;
        }

        // Positive-area overlap only. Shared edges and exact junctions are
        // legal, but a proposed garden may not claim a neighbour's land.
        static bool GardenOverlap(Vector2[] a,Vector2[] b){
            if(StripArea(a)<.0001f||StripArea(b)<.0001f)return false;
            bool Separates(Vector2[] source){
                for(int i=0;i<source.Length;i++){
                    var edge=source[(i+1)%source.Length]-source[i];
                    if(edge.sqrMagnitude<.000001f)continue;
                    var axis=Normal(edge.normalized);
                    float alo=float.PositiveInfinity,ahi=float.NegativeInfinity,blo=float.PositiveInfinity,bhi=float.NegativeInfinity;
                    foreach(var p in a){float d=Vector2.Dot(p-a[0],axis);alo=Mathf.Min(alo,d);ahi=Mathf.Max(ahi,d);}
                    foreach(var p in b){float d=Vector2.Dot(p-a[0],axis);blo=Mathf.Min(blo,d);bhi=Mathf.Max(bhi,d);}
                    if(ahi<=blo+.002f||bhi<=alo+.002f)return true;
                }
                return false;
            }
            return !Separates(a)&&!Separates(b);
        }

        static bool SideStripClear(Row row,Vector2[] strip,Dictionary<Row,List<Row>> nearby,bool[] roadsOnly,int size){
            if(StripArea(strip)<.0001f)return true;
            Vector2 lo=strip[0],hi=lo;
            foreach(var p in strip){lo=Vector2.Min(lo,p);hi=Vector2.Max(hi,p);}
            if(lo.x<0||lo.y<0||hi.x>size||hi.y>size)return false;
            // Test occupied road cells against the whole proposed polygon,
            // not just a few fence samples that could miss a thin road corner.
            for(int y=Mathf.FloorToInt(lo.y);y<Mathf.CeilToInt(hi.y);y++)
            for(int x=Mathf.FloorToInt(lo.x);x<Mathf.CeilToInt(hi.x);x++){
                if(!roadsOnly[y*size+x])continue;
                var p=new Vector2(x,y);
                if(GardenOverlap(strip,new[]{p,p+Vector2.right,p+Vector2.one,p+Vector2.up}))return false;
            }
            if(nearby.TryGetValue(row,out var others))foreach(var other in others){
                if(other==row)continue;
                if(GardenOverlap(strip,GardenPolygon(other)))return false;
                if(other.sideJoins!=null)foreach(var j in other.sideJoins)
                    if(GardenOverlap(strip,SideStrip(other,j)))return false;
            }
            return true;
        }

        static bool FaceEachOther(SideRunPlan a,SideRunPlan b){
            if(a.row==b.row||Vector2.Dot(a.outward,b.outward)>-.8f||
                Mathf.Abs(Vector2.Dot(a.axis,b.axis))<.866f)return false;
            var axis=a.axis;
            float a0=Vector2.Dot(a.anchor,axis),a1=Vector2.Dot(a.rear,axis);
            float b0=Vector2.Dot(b.anchor,axis),b1=Vector2.Dot(b.rear,axis);
            return Mathf.Min(Mathf.Max(a0,a1),Mathf.Max(b0,b1))-
                Mathf.Max(Mathf.Min(a0,a1),Mathf.Min(b0,b1))>.25f;
        }

        // Solve a single straight line through the intersection of every
        // run's two swept endpoint ranges. The ranges independently respect
        // each plot's configured allowance, including asymmetric allowances.
        static bool FitSharedSide(List<SideRunPlan> runs,Vector2 axis,Dictionary<Row,List<Row>> nearby,
            bool[] roadsOnly,int size,out List<SideMove> moves,out float overlap,out float quality){
            moves=null;overlap=0;quality=float.PositiveInfinity;
            if(axis.sqrMagnitude<.5f)return false;
            axis.Normalize();
            var normal=Normal(axis);
            var reference=runs[0].anchor;
            float Project(Vector2 p)=>Vector2.Dot(p-reference,normal);
            float Along(Vector2 p)=>Vector2.Dot(p-reference,axis);
            float lo=float.NegativeInfinity,hi=float.PositiveInfinity;
            float positive=float.NegativeInfinity,negative=float.PositiveInfinity;
            foreach(var r in runs){
                // The common direction may bisect two slightly angled runs.
                if(Mathf.Abs(Vector2.Dot(r.axis,axis))<Mathf.Cos(15*Mathf.Deg2Rad)-.001f)return false;
                float a=Project(r.anchor),b=Project(r.rear);
                float da=Vector2.Dot(r.outward,normal),db=Vector2.Dot(r.rearOutward,normal);
                if(Mathf.Abs(da)<.8f||Mathf.Abs(db)<.5f||da*db<=0)return false;
                float aEnd=a+da*r.allowance,bEnd=b+db*r.allowance;
                lo=Mathf.Max(lo,Mathf.Max(Mathf.Min(a,aEnd),Mathf.Min(b,bEnd)));
                hi=Mathf.Min(hi,Mathf.Min(Mathf.Max(a,aEnd),Mathf.Max(b,bEnd)));
                if(da>0)positive=Mathf.Max(positive,Mathf.Max(a,b));
                else negative=Mathf.Min(negative,Mathf.Min(a,b));
            }
            if(lo>hi+.001f||float.IsInfinity(positive)||float.IsInfinity(negative))return false;
            // Equal reach => halfway. If one side has less room, clamp the
            // centre line to that side's allowance (not the original fence).
            float offset=Mathf.Clamp((positive+negative)*.5f,lo,Mathf.Max(lo,hi));
            var result=new List<SideMove>(runs.Count);
            float cost=0;
            foreach(var r in runs){
                Vector2 Endpoint(Vector2 p,Vector2 dir){
                    float distance=(offset-Project(p))/Vector2.Dot(dir,normal);
                    var q=p+dir*distance;
                    return reference+axis*Along(q)+normal*offset;
                }
                var join=Endpoint(r.anchor,r.outward);
                var target=Endpoint(r.rear,r.rearOutward);
                float da=Vector2.Distance(r.anchor,join),db=Vector2.Distance(r.rear,target);
                if(da>r.allowance+.002f||db>r.allowance+.002f||
                    Vector2.Dot(join-r.anchor,r.outward)<-.002f||Vector2.Dot(target-r.rear,r.rearOutward)<-.002f||
                    Vector2.Dot(target-join,r.axis)<.25f)return false;
                float first=Along(join),last=Along(target);
                var move=new SideMove{run=r,join=join,target=target,first=first,last=last,
                    lo=Mathf.Min(first,last),hi=Mathf.Max(first,last)};
                if(!SideStripClear(r.row,move.Strip(),nearby,roadsOnly,size))return false;
                foreach(var prior in result)
                    if(GardenOverlap(move.Strip(),prior.Strip()))return false;
                result.Add(move);
                cost+=Mathf.Max(da,db)+(1-Mathf.Abs(Vector2.Dot(r.axis,axis)))*2;
            }
            // Every run must actually meet an opposing run, not just an
            // extrapolated infinite line. This permits partial overlap and
            // staggered gardens, while keeping unrelated plots independent.
            for(int i=0;i<result.Count;i++){
                bool meets=false;
                var a=result[i];
                for(int j=0;j<result.Count;j++){
                    if(i==j||!FaceEachOther(a.run,result[j].run))continue;
                    var b=result[j];
                    float shared=Mathf.Min(a.hi,b.hi)-Mathf.Max(a.lo,b.lo);
                    if(shared>.25f){meets=true;if(j>i)overlap+=shared;}
                }
                if(!meets)return false;
            }
            moves=result;quality=cost;return true;
        }

        static bool TrySharedSide(List<SideRunPlan> runs,Dictionary<Row,List<Row>> nearby,bool[] roadsOnly,int size,
            out List<SideMove> best,out float overlap,out float score){
            List<SideMove> chosen=null;float chosenOverlap=0,chosenScore=float.PositiveInfinity;
            var average=Vector2.zero;
            foreach(var r in runs)average+=Vector2.Dot(r.axis,runs[0].axis)<0?-r.axis:r.axis;
            void Try(Vector2 axis){
                if(FitSharedSide(runs,axis,nearby,roadsOnly,size,out var fit,out float shared,out float quality)&&
                    quality<chosenScore-.001f){
                    chosen=fit;chosenOverlap=shared;chosenScore=quality;
                }
            }
            Try(average.normalized);
            foreach(var r in runs)Try(r.axis);
            best=chosen;overlap=chosenOverlap;score=chosenScore;
            return best!=null;
        }

        // Cut the union at every junction and give each elementary interval
        // exactly one visual/navigation owner. Adjacent gardens can therefore
        // attach to the middle of a long run without copying a fence or post.
        static void PublishSharedSide(List<SideMove> moves,HashSet<(Row,int)> locked){
            var breaks=new List<float>();
            foreach(var m in moves){breaks.Add(m.lo);breaks.Add(m.hi);}
            breaks.Sort();
            var unique=new List<float>();
            foreach(float v in breaks)if(unique.Count==0||v-unique[unique.Count-1]>.001f)unique.Add(v);
            var intervals=new List<(SideMove owner,float lo,float hi)>();
            for(int i=1;i<unique.Count;i++){
                float a=unique[i-1],b=unique[i],mid=(a+b)*.5f;
                SideMove owner=null;
                foreach(var m in moves){
                    if(mid<m.lo||mid>m.hi)continue;
                    if(owner==null||m.hi-m.lo>owner.hi-owner.lo+.001f||
                        (Mathf.Abs((m.hi-m.lo)-(owner.hi-owner.lo))<=.001f&&m.run.order<owner.run.order))owner=m;
                }
                if(owner!=null)intervals.Add((owner,a,b));
            }
            for(int i=0;i<intervals.Count;i++){
                var entry=intervals[i];var m=entry.owner;
                float a=Mathf.Clamp01((entry.lo-m.first)/(m.last-m.first));
                float b=Mathf.Clamp01((entry.hi-m.first)/(m.last-m.first));
                bool end=i==intervals.Count-1||intervals[i+1].lo-entry.hi>.001f;
                m.spans.Add(new TownshipPayload.SideSpan{from=Mathf.Min(a,b),to=Mathf.Max(a,b),
                    startPost=a<=b||end,endPost=a>b||end});
            }
            foreach(var m in moves){
                var r=m.run;
                var list=new List<TownshipPayload.SideJoin>(r.row.sideJoins??Array.Empty<TownshipPayload.SideJoin>());
                list.Add(new TownshipPayload.SideJoin{x=r.x,fromY=r.from,
                    anchor=SideLocal(r.row,r.anchor),rear=SideLocal(r.row,r.rear),
                    join=SideLocal(r.row,m.join),target=SideLocal(r.row,m.target),
                    usesSharedLine=true,sharedSpans=m.spans.ToArray()});
                r.row.sideJoins=list.ToArray();
                locked.Add(r.Key);
            }
        }

        // Start with the longest viable pair, then grow the same line into
        // every compatible overlapping neighbour before committing either
        // garden. A side is locked only after the whole group has passed.
        static void ResolveSharedSideRuns(List<(Row a,Row b)> pairs,Dictionary<Row,List<Row>> nearby,
            bool[] roadsOnly,int size,HashSet<(Row,int)> locked){
            var runs=new Dictionary<(Row,int),SideRunPlan>();
            SideRunPlan Get(Row row,int side){
                var key=(row,side);
                if(locked.Contains(key))return null;
                if(runs.TryGetValue(key,out var existing))return existing;
                SideRunPlan result=null;
                if(SideRun(row,side==1,out int x,out int from,out int allowance)&&allowance>0){
                    var anchor=SideWorld(row,new Vector2(x,from));var rear=RearPoint(row,x);
                    var outward=row.right*(side==1?1:-1);
                    // Rear connectors follow the fitted rear boundary, not
                    // an arbitrary perpendicular that would create a kink.
                    var rearOutward=(row.right+row.Away*row.rearFit.y).normalized*(side==1?1:-1);
                    if((rear-anchor).sqrMagnitude>.25f)
                        result=new SideRunPlan{row=row,side=side,x=x,from=from,allowance=allowance,
                            anchor=anchor,rear=rear,axis=(rear-anchor).normalized,outward=outward,
                            rearOutward=rearOutward,order=runs.Count};
                }
                runs[key]=result;return result;
            }
            var candidates=new List<(SideRunPlan a,SideRunPlan b,float overlap,float cost,int order)>();
            foreach(var (ra,rb) in pairs)for(int i=0;i<2;i++)for(int j=0;j<2;j++){
                var a=Get(ra,i);var b=Get(rb,j);
                if(a==null||b==null||!FaceEachOther(a,b))continue;
                var group=new List<SideRunPlan>{a,b};
                if(TrySharedSide(group,nearby,roadsOnly,size,out _,out float overlap,out float cost))
                    candidates.Add((a,b,overlap,cost,candidates.Count));
            }
            candidates.Sort((a,b)=>{
                int c=b.overlap.CompareTo(a.overlap);if(c!=0)return c;
                c=a.cost.CompareTo(b.cost);return c!=0?c:a.order.CompareTo(b.order);
            });
            var links=new Dictionary<SideRunPlan,List<SideRunPlan>>();
            void Link(SideRunPlan a,SideRunPlan b){
                if(!links.TryGetValue(a,out var list))links[a]=list=new List<SideRunPlan>();
                list.Add(b);
            }
            foreach(var c in candidates){Link(c.a,c.b);Link(c.b,c.a);}
            foreach(var c in candidates){
                if(locked.Contains(c.a.Key)||locked.Contains(c.b.Key))continue;
                var group=new List<SideRunPlan>{c.a,c.b};
                if(!TrySharedSide(group,nearby,roadsOnly,size,out var best,out _,out _))continue;
                bool changed;
                do{
                    changed=false;
                    // Revisit earlier candidates when the common line shifts.
                    // Only spatially connected runs are considered.
                    for(int i=0;i<group.Count;i++){
                        if(!links.TryGetValue(group[i],out var list))continue;
                        foreach(var next in list){
                            if(locked.Contains(next.Key)||group.Contains(next))continue;
                            group.Add(next);
                            if(TrySharedSide(group,nearby,roadsOnly,size,out var fit,out _,out _)){
                                best=fit;changed=true;
                            }else group.RemoveAt(group.Count-1);
                        }
                    }
                }while(changed);
                PublishSharedSide(best,locked);
            }
        }

        // Resolve bilateral runs first. Fall back to a fixed receiver only
        // when there is no viable shared expansion (e.g. a fixed boundary).
        internal static void ResolveSideRuns(List<(Row a,Row b)> pairs,Dictionary<Row,List<Row>> nearby,bool[] roadsOnly,int size,HashSet<(Row,int)> fixedSides=null){
            var retained=fixedSides??new HashSet<(Row,int)>();
            ResolveSharedSideRuns(pairs,nearby,roadsOnly,size,retained);
            var candidates=new List<(Row moving,Row owner,bool right,int receiver,float cost,TownshipPayload.SideJoin join)>();
            void Try(Row moving,Row owner,bool right,int receiver){
                if(retained.Contains((moving,right?1:0))||retained.Contains((owner,receiver))||
                    !SideRun(moving,right,out int x,out int start,out int allowance)||allowance<=0)return;
                var anchor=moving.origin+moving.right*x+moving.Away*start;
                var rear=RearPoint(moving,x);
                Vector2 oa,ob;
                if(receiver==2){
                    if(!ContinuousRearFence(owner))return;
                    oa=RearPoint(owner,owner.gap);ob=RearPoint(owner,owner.span-owner.gap);
                }else{
                    if(!SideRun(owner,receiver==1,out int ox,out int os,out _))return;
                    oa=owner.origin+owner.right*ox+owner.Away*os;ob=RearPoint(owner,ox);
                }
                if(Vector2.Dot(ob-oa,moving.Away)<0){var swap=oa;oa=ob;ob=swap;}
                var axis=(ob-oa).normalized;
                float length=Vector2.Distance(oa,ob);
                if(length<.5f||Vector2.Dot(axis,moving.Away)<.8f)return;
                float p=Vector2.Dot(anchor-oa,axis),q=Vector2.Dot(rear-oa,axis);
                if(q-p<.5f||q<0||p>length)return;
                var join=oa+axis*Mathf.Clamp(p,0,length);
                var target=oa+axis*Mathf.Clamp(q,0,length);
                if(Vector2.Distance(join,target)<.5f)return;
                if(receiver==2&&owner.sharedRear!=null){
                    float a=Vector2.Dot(join-owner.origin,owner.right),b=Vector2.Dot(target-owner.origin,owner.right);
                    if(Array.Exists(owner.sharedRear,c=>Mathf.Max(a,b)>c.x+.001f&&Mathf.Min(a,b)<c.y-.001f))return;
                }
                float d0=Vector2.Distance(anchor,join),d1=Vector2.Distance(rear,target);
                if(Mathf.Max(d0,d1)>allowance+.001f||d0+d1<.05f)return;
                var outward=moving.right*(right?1:-1);
                if(Vector2.Dot(join-anchor,outward)<-.01f||Vector2.Dot(target-rear,outward)<-.01f)return;
                // A join must not enter a third plot or cross a road. Also
                // prevent an angled run from cutting into either house's plot.
                bool Clear(Vector2 sample){
                    var cell=Vector2Int.FloorToInt(sample);
                    if((uint)cell.x>=size||(uint)cell.y>=size||roadsOnly[cell.y*size+cell.x])return false;
                    foreach(var other in nearby[moving]){
                        var delta=sample-other.origin;
                        float a=Vector2.Dot(delta,other.right),b=Vector2.Dot(delta,other.Away);
                        if(a>other.gap+.02f&&a<other.span-other.gap-.02f&&b>.02f&&
                           b<other.depth+TownshipPayload.GardenAt(other.garden,other.rearFit,a)-.02f)return false;
                    }
                    return true;
                }
                // Sample the entire strip, not just endpoints.
                int steps=Mathf.Max(1,Mathf.CeilToInt(Vector2.Distance(anchor,rear)*4));
                for(int i=0;i<=steps;i++){
                    float t=(float)i/steps;
                    var a=Vector2.Lerp(anchor,rear,t);var b=Vector2.Lerp(join,target,t);
                    int across=Mathf.Max(1,Mathf.CeilToInt(Vector2.Distance(a,b)*4));
                    for(int k=0;k<across;k++)if(!Clear(Vector2.Lerp(a,b,(k+.5f)/across)))return;
                }
                // Corner already on an opposing shared rear: do not pull the
                // side away from that exact line into the neighbour's garden.
                if(moving.sharedRear!=null&&Array.Exists(moving.sharedRear,c=>x>=c.x-.002f&&x<=c.y+.002f)&&
                    Mathf.Abs(Vector2.Dot(target-rear,moving.Away)-moving.rearFit.y*Vector2.Dot(target-rear,moving.right))>.02f)return;
                Vector2 Local(Vector2 v){
                    v-=moving.origin;return new Vector2(Vector2.Dot(v,moving.right),Vector2.Dot(v,moving.Away));
                }
                float parallel=Vector2.Dot(axis,moving.Away);
                bool close=parallel>=Mathf.Cos(15*Mathf.Deg2Rad)&&Mathf.Max(d0,d1)<=2.001f;
                // Nearby parallel runs win over longer dog-leg connectors.
                candidates.Add((moving,owner,right,receiver,(close?0:20)+d0+d1+(1-parallel)*4,new TownshipPayload.SideJoin{
                    x=x,fromY=start,anchor=Local(anchor),join=Local(join),rear=Local(rear),target=Local(target)}));
            }
            foreach(var (a,b) in pairs)
                for(int side=0;side<2;side++)for(int receiver=0;receiver<3;receiver++){
                    Try(a,b,side==1,receiver);Try(b,a,side==1,receiver);
                }
            candidates.Sort((a,b)=>{
                int cmp=a.cost.CompareTo(b.cost);
                if(cmp!=0)return cmp;
                return b.owner.span.CompareTo(a.owner.span);
            });
            var removed=new HashSet<(Row,int)>();
            foreach(var c in candidates){
                var moving=(c.moving,c.right?1:0);var owner=(c.owner,c.receiver);
                if(removed.Contains(moving)||retained.Contains(moving)||removed.Contains(owner)||
                    !SideStripClear(c.moving,SideStrip(c.moving,c.join),nearby,roadsOnly,size))continue;
                // More than one moving garden may use a retained line only
                // if their strips cannot overlap. Keep one per receiving side
                // for now; the independent rear solver handles long rear runs.
                if(retained.Contains(owner))continue;
                removed.Add(moving);retained.Add(owner);
                var list=new List<TownshipPayload.SideJoin>(c.moving.sideJoins??Array.Empty<TownshipPayload.SideJoin>());
                list.Add(c.join);c.moving.sideJoins=list.ToArray();
            }
        }

        static Vector2 RearPoint(Row row,float x)=>row.origin+row.right*x+
            row.Away*(row.depth+TownshipPayload.GardenAt(row.garden,row.rearFit,x));

        internal static void ResolveRearRuns(IList<Row> placed,List<(Row a,Row b)> pairs,
            Dictionary<Row,float> limits,HashSet<Row> flexible,Dictionary<Row,List<Row>> nearby,HashSet<Row> owners=null,HashSet<(Row,int)> retainedSides=null,bool[] roadsOnly=null,int size=0)
        {
            // The first pass only establishes a safe rectangular baseline.
            // Compare proposed angled gardens as actual trapezoids, not their
            // enclosing rectangles. One retained run may receive many gardens.
            owners=owners??flexible;
            var retained=new HashSet<Row>();
            var adapted=new HashSet<Row>();
            Vector2[] Polygon(Row row,float depth,Vector2 fit){
                // Include the reserved side margins in the collision test.
                float At(float x)=>row.depth+TownshipPayload.GardenAt(depth,fit,x);
                return new[]{row.origin,row.origin+row.right*row.span,
                    row.origin+row.right*row.span+row.Away*At(row.span),
                    row.origin+row.Away*At(0)};
            }
            bool Overlaps(Vector2[] a,Vector2[] b){
                bool Separated(Vector2[] source){
                    for(int i=0;i<source.Length;i++){
                        var delta=source[(i+1)%source.Length]-source[i];
                        if(delta.sqrMagnitude<.000001f)continue;
                        var axis=Normal(delta.normalized);
                        float alo=float.PositiveInfinity,ahi=float.NegativeInfinity;
                        float blo=float.PositiveInfinity,bhi=float.NegativeInfinity;
                        foreach(var p in a){float d=Vector2.Dot(p-a[0],axis);alo=Mathf.Min(alo,d);ahi=Mathf.Max(ahi,d);}
                        foreach(var p in b){float d=Vector2.Dot(p-a[0],axis);blo=Mathf.Min(blo,d);bhi=Mathf.Max(bhi,d);}
                        // Touching is allowed, with tolerance for large world coordinates.
                        if(ahi<=blo+.001f || bhi<=alo+.001f)return true;
                    }
                    return false;
                }
                return !Separated(a)&&!Separated(b);
            }
            bool FitTo(Row owner,Row moving){
                float dot=Vector2.Dot(moving.Away,owner.Away);
                if(dot>-.5f || adapted.Contains(owner)||retained.Contains(moving)||adapted.Contains(moving)||
                   !owners.Contains(owner)||!flexible.Contains(moving) ||
                   limits[moving]<=0)return false;
                var rear=moving.origin+moving.Away*moving.depth;
                var baseStart=owner.origin+owner.Away*owner.depth;
                float slope=-Vector2.Dot(moving.right,owner.Away)/dot;
                float baseIntercept=Vector2.Dot(baseStart-rear,owner.Away)/dot;
                // For a new owner, solve the range of rear offsets that the
                // whole adapting run can reach. A previously retained line
                // must stay fixed for every garden already joined to it.
                float minimum=Mathf.Min(baseIntercept,baseIntercept+slope*moving.span);
                float maximum=Mathf.Max(baseIntercept,baseIntercept+slope*moving.span);
                float lo=Mathf.Max(0,(limits[moving]-maximum)*dot);
                float hi=Mathf.Min(limits[owner],(.001f-minimum)*dot);
                if(hi<lo)return false;
                float ownerDepth=retained.Contains(owner)?owner.garden:Mathf.Clamp(owner.garden,lo,hi);
                if(ownerDepth<lo-.001f||ownerDepth>hi+.001f)return false;
                var start=baseStart+owner.Away*ownerDepth;
                float intercept=Vector2.Dot(start-rear,owner.Away)/dot;
                float x0=moving.gap,x1=moving.span-moving.gap;
                float low=intercept+slope*x0,high=intercept+slope*x1;
                // Use the maximum of the full reserved width, so the collision
                // envelope remains a convex trapezoid including side margins.
                float max=Mathf.Max(intercept,intercept+slope*moving.span);
                if(Mathf.Min(intercept,intercept+slope*moving.span)<-.001f ||
                   Mathf.Min(low,high)<-.001f || max<.0005f || max>limits[moving]+.001f)return false;
                max=Mathf.Min(max,limits[moving]);
                float Project(float x)=>Vector2.Dot(start+owner.right*x-rear,moving.right);
                float left=Mathf.Max(x0,Mathf.Min(Project(owner.gap),Project(owner.span-owner.gap)));
                float right=Mathf.Min(x1,Mathf.Max(Project(owner.gap),Project(owner.span-owner.gap)));
                if(right-left<.25f)return false;
                var fit=new Vector2(intercept-max,slope);
                var polygon=Polygon(moving,max,fit);
                foreach(var other in nearby[moving])
                    if(other!=owner && Overlaps(polygon,Polygon(other,other.garden,other.rearFit)))return false;
                var ownerPolygon=Polygon(owner,ownerDepth,Vector2.zero);
                foreach(var other in nearby[owner])
                    if(other!=moving && Overlaps(ownerPolygon,Polygon(other,other.garden,other.rearFit)))return false;
                if(Overlaps(ownerPolygon,polygon))return false;
                // Full-depth road/terrain clearance was checked before any fits.
                owner.garden=ownerDepth;
                moving.garden=max;
                moving.rearFit=fit;
                retained.Add(owner);adapted.Add(moving);
                return true;
            }
            // Prefer longer retained runs; unlike a one-to-one pairing, several
            // small gardens can now extend onto the same continuous rear fence.
            var candidates=new List<(Row owner,Row moving,int order)>();
            for(int i=0;i<pairs.Count;i++){
                var (a,b)=pairs[i];
                if(Vector2.Dot(a.Away,b.Away)>-.5f)continue;
                candidates.Add((a,b,i*2));candidates.Add((b,a,i*2+1));
            }
            candidates.Sort((a,b)=>{
                int c=(b.owner.span-2*b.owner.gap).CompareTo(a.owner.span-2*a.owner.gap);
                return c!=0?c:a.order.CompareTo(b.order);
            });
            foreach(var pair in candidates)FitTo(pair.owner,pair.moving);

            // Same-facing adjoining gardens should finish on one straight
            // rear datum, even if the initial overlap pass shortened one.
            // Never move a line already supplying an opposing shared garden.
            bool Align(Row owner,Row moving){
                if(!owners.Contains(owner)||!flexible.Contains(moving)||adapted.Contains(moving)||
                    retained.Contains(moving)||owner.garden<=0||owner.route!=moving.route)return false;
                float dot=Vector2.Dot(moving.Away,owner.Away);
                if(dot<Mathf.Cos(15*Mathf.Deg2Rad))return false;
                var a=RearPoint(owner,owner.gap);var b=RearPoint(owner,owner.span-owner.gap);
                var axis=(b-a).normalized;var normal=Normal(axis);
                float d=Vector2.Dot(moving.Away,normal);
                if(Mathf.Abs(d)<.8f)return false;
                var rear=moving.origin+moving.Away*moving.depth;
                float intercept=Vector2.Dot(a-rear,normal)/d;
                float slope=-Vector2.Dot(moving.right,normal)/d;
                float max=Mathf.Max(intercept,intercept+moving.span*slope);
                if(max<=0||max>limits[moving]+.001f||Mathf.Min(intercept,intercept+moving.span*slope)<-.001f)return false;
                var c=RearPoint(moving,moving.gap);var e=RearPoint(moving,moving.span-moving.gap);
                if(Mathf.Max(Mathf.Abs(Vector2.Dot(c-a,normal)),Mathf.Abs(Vector2.Dot(e-a,normal)))>2.001f)return false;
                float lo=Mathf.Min(Vector2.Dot(c-a,axis),Vector2.Dot(e-a,axis));
                float hi=Mathf.Max(Vector2.Dot(c-a,axis),Vector2.Dot(e-a,axis));
                float len=Vector2.Distance(a,b);
                if(lo<len-.05f&&hi>.05f || Mathf.Max(lo-len,-hi)>5)return false;
                var fit=new Vector2(intercept-max,slope);
                var polygon=Polygon(moving,max,fit);
                foreach(var other in nearby[moving])
                    if(Overlaps(polygon,Polygon(other,other.garden,other.rearFit)))return false;
                moving.garden=Mathf.Min(max,limits[moving]);moving.rearFit=fit;
                adapted.Add(moving);retained.Add(owner);
                return true;
            }
            foreach(var (a,b) in pairs){
                if(a.garden>=b.garden){if(!Align(a,b))Align(b,a);}
                else if(!Align(b,a))Align(a,b);
            }

            if(retainedSides!=null&&roadsOnly!=null){
                ResolveSharedSideRuns(pairs,nearby,roadsOnly,size,retainedSides);
                // These rear corners now support a shared side line. Do not
                // move them in the later rear-to-side adjustments.
                foreach(var row in placed)if(row.sideJoins!=null&&row.sideJoins.Length>0)retained.Add(row);
            }
            var sideCuts=new Dictionary<Row,List<Vector2>>();
            if(retainedSides!=null){
                // A rear boundary can also meet the side of a perpendicular
                // neighbour. Fit the whole run to that existing straight line,
                // suppress just the overlapping portion, and lock its owner.
                bool MeetSide(Row owner,Row moving,bool right){
                    if(!flexible.Contains(moving)||adapted.Contains(moving)||retained.Contains(moving)||
                        adapted.Contains(owner)||retainedSides.Contains((owner,right?1:0))||
                        !SideRun(owner,right,out int x,out int start,out _))return false;
                    var a=owner.origin+owner.right*x+owner.Away*start;
                    var b=RearPoint(owner,x);
                    var axis=(b-a).normalized;var normal=Normal(axis);
                    if(Mathf.Abs(Vector2.Dot(axis,moving.right))<Mathf.Cos(15*Mathf.Deg2Rad))return false;
                    float d=Vector2.Dot(moving.Away,normal);
                    if(Mathf.Abs(d)<.8f)return false;
                    var rear=moving.origin+moving.Away*moving.depth;
                    float intercept=Vector2.Dot(a-rear,normal)/d,slope=-Vector2.Dot(moving.right,normal)/d;
                    float max=Mathf.Max(intercept,intercept+slope*moving.span);
                    if(max<=.0005f||max>limits[moving]+.001f||Mathf.Min(intercept,intercept+slope*moving.span)<-.001f)return false;
                    float gap=Mathf.Max(Mathf.Abs(Vector2.Dot(RearPoint(moving,moving.gap)-a,normal)),
                        Mathf.Abs(Vector2.Dot(RearPoint(moving,moving.span-moving.gap)-a,normal)));
                    if(gap>2.001f)return false;
                    float p=Vector2.Dot(a-moving.origin,moving.right),q=Vector2.Dot(b-moving.origin,moving.right);
                    float left=Mathf.Max(moving.gap,Mathf.Min(p,q)),end=Mathf.Min(moving.span-moving.gap,Mathf.Max(p,q));
                    if(end-left<.25f)return false;
                    var fit=new Vector2(intercept-max,slope);
                    var poly=Polygon(moving,max,fit);
                    foreach(var other in nearby[moving]){
                        if(Overlaps(poly,Polygon(other,other.garden,other.rearFit)))return false;
                        if(other.sideJoins!=null)foreach(var join in other.sideJoins)
                            if(GardenOverlap(poly,SideStrip(other,join)))return false;
                    }
                    moving.garden=Mathf.Min(max,limits[moving]);moving.rearFit=fit;
                    adapted.Add(moving);retained.Add(owner);
                    retainedSides.Add((owner,right?1:0));
                    sideCuts[moving]=new List<Vector2>{new Vector2(left,end)};
                    return true;
                }
                foreach(var (a,b) in pairs){
                    MeetSide(a,b,false);MeetSide(a,b,true);
                    MeetSide(b,a,false);MeetSide(b,a,true);
                }
            }

            // Resolve all overlapping portions only after the garden shapes are
            // final. A retained run can own several disjoint cuts. A moved run
            // may also meet another retained run on the same line.
            var cuts=sideCuts;
            var rank=new Dictionary<Row,int>();
            for(int i=0;i<placed.Count;i++)rank[placed[i]]=i;
            void Suppress(Row owner,Row moving){
                if(!owners.Contains(owner)||!flexible.Contains(moving)||moving.garden<=0 ||
                    Vector2.Dot(owner.Away,moving.Away)>-.5f)return;
                var a=RearPoint(owner,owner.gap);var b=RearPoint(owner,owner.span-owner.gap);
                var c=RearPoint(moving,moving.gap);var d=RearPoint(moving,moving.span-moving.gap);
                var axis=(b-a).normalized;var normal=Normal(axis);
                // Exact shared line, including the angled case. Never remove
                // an authored opening or a fence across an unclosed gap.
                if(Mathf.Abs(Vector2.Dot(c-a,normal))>.006f||Mathf.Abs(Vector2.Dot(d-a,normal))>.006f)return;
                float x0=Vector2.Dot(a-moving.origin,moving.right);
                float x1=Vector2.Dot(b-moving.origin,moving.right);
                float left=Mathf.Max(moving.gap,Mathf.Min(x0,x1));
                float right=Mathf.Min(moving.span-moving.gap,Mathf.Max(x0,x1));
                if(right-left<.001f)return;
                if(!cuts.TryGetValue(moving,out var list))cuts[moving]=list=new List<Vector2>();
                list.Add(new Vector2(left,right));
            }
            foreach(var (a,b) in pairs){
                // Orient ownership consistently so two coincident fences can
                // never both be deleted, including overlapping retained runs.
                bool OwnsA=flexible.Contains(a)!=flexible.Contains(b)?!flexible.Contains(a):
                    retained.Contains(a)!=retained.Contains(b)?retained.Contains(a):
                    adapted.Contains(a)!=adapted.Contains(b)?!adapted.Contains(a):rank[a]<rank[b];
                if(OwnsA)Suppress(a,b);else Suppress(b,a);
            }
            foreach(var entry in cuts){
                entry.Value.Sort((a,b)=>a.x.CompareTo(b.x));
                var merged=new List<Vector2>();
                foreach(var cut in entry.Value){
                    int last=merged.Count-1;
                    if(last<0||cut.x>merged[last].y+.001f)merged.Add(cut);
                    else merged[last]=new Vector2(merged[last].x,Mathf.Max(merged[last].y,cut.y));
                }
                entry.Key.sharedRear=merged.ToArray();
            }
        }

        static bool RearCorner(Row row,int j,bool right)
        {
            var t=row.At(j);
            if(Row.DepthOf(t)!=row.depth) return false;
            bool mirror=row.pair && ((j%2==1)^row.firstMirrored);
            int x=right!=mirror?Row.WidthOf(t)-1:0;
            foreach(var panel in t.boundaries){
                if(panel==null || panel.kind!=BoundaryKind.Fence || !panel.expandable || !panel.Model) continue;
                for(int k=0;k<panel.span;k++){
                    panel.Cells(k,out var u,out var v);
                    u=UrbanSurfaceConnections.NormalCell(t,u.x,u.y);
                    v=UrbanSurfaceConnections.NormalCell(t,v.x,v.y);
                    if(u.x==x && v.x==x && Mathf.Max(u.y,v.y)==row.depth) return true;
                }
            }
            return false;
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
            var roadsOnly=(bool[])occupied.Clone();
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
            PlanGardens(roadsOnly);
            for(int i=0;i<placed.Count;i++)
            {
                var row=placed[i];
                Vector2 centre=row.origin+(row.right*row.span+row.Away*row.depth)*.5f;
                Vector2 extent=new Vector2(Mathf.Abs(row.right.x)*row.span+Mathf.Abs(row.right.y)*row.depth,
                    Mathf.Abs(row.right.y)*row.span+Mathf.Abs(row.right.x)*row.depth)*.5f+Vector2.one*11;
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
