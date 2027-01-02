using System;
using System.Collections.Generic;
using UnityEngine;
using Aftermath.Buildings;
using Aftermath.BuildingWorkshop;
using Aftermath.BuildingWorkshop.Editor;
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
            if (!t || !UrbanBuildingVisuals.ValidPrefab(t) || !DesignerPlotPacker.TownshipGeometryValid(t)) return null;
            bool sideways=t.frontage==Frontage.East || t.frontage==Frontage.West;
            var d=new Design { asset=t,w=sideways?t.height:t.width,h=sideways?t.width:t.height,
                zone=t.category==BuildingCategory.Shop?Use.Shops:t.category==BuildingCategory.Industrial?Use.Industry:Use.Housing };
            if (t.TerracedPlacement)
            {
                d.edge=TerraceEdge(d);
                if (d.edge==null || (t.uniquePerChunk && t.allowMirroredPlots)) return null;
                d.min=Mathf.Max(3,t.minimumTerraceLength);
                d.pair=t.allowMirroredPlots;
                if (d.pair && d.min%2==1) d.min++;
            }
            else if (t.allowMirroredPlots || t.category==BuildingCategory.SemiDetached)
            {
                int side=PartySide(d);
                if (t.uniquePerChunk || (side==0 && t.category==BuildingCategory.SemiDetached)) return null;
                d.min=2; d.pair=true; d.mirror=side<0;
                if (t.category==BuildingCategory.SemiDetached&&!t.rearGardenMask) d.gap=Mathf.Clamp(t.semiDetachedGap,0,8);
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
            return Mathf.Abs(Vector2.Dot(a.centre-b.centre,axis))>=Extent(a)+Extent(b)-.0005f;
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

        static bool SamePrefab(BuildingTemplate a,BuildingTemplate b)=>a==b||a.visualPrefab&&a.visualPrefab==b.visualPrefab;

        internal static bool RepeatedTerrace(Row row){
            for(int i=2;i<row.count;i++){
                var t=row.At(i);
                if(t&&t.TerracedPlacement&&SamePrefab(t,row.At(i-1))&&SamePrefab(t,row.At(i-2)))return true;
            }
            return false;
        }

        WorkshopGroups.Group activeStyle;
        bool SameStyle(Design item) => activeStyle==null || activeStyle.Includes(item.asset);
        bool Fit(Street street,int id,float start,int side,Design d,int count,out float span)
        {
            if(d.edge==null)return TryRow(street,id,start,side,d,count,null,out span);
            span=0;
            int step=d.pair?2:1;
            if(count<d.min||count%step!=0)return false;
            var mix=new Design[count];
            float available=Mathf.Min(220,street.Length-start)-2*d.gap;
            var rng=new System.Random(unchecked(r.seed*397+id*731+side*19+Mathf.RoundToInt(start*100)));
            // Try weighted alternatives when a width, quota or corner prevents
            // completion. Bound work at difficult frontages.
            int budget=64,attempts=4;
            float fitted=0;
            bool Complete(int j,float remaining){
                if(j==count){
                    attempts--;
                    return TryRow(street,id,start,side,d,count,mix,out fitted);
                }
                var options=new List<Design>();
                int total=0;
                foreach(var item in library){
                    if(j==0&&item!=d||!SameStyle(item))continue;
                    if(item.edge!=d.edge||item.zone!=d.zone||item.pair!=d.pair||item.min>count||
                        item.weight<=0||step*item.w>remaining)continue;
                    if(j>0&&SamePrefab(item.asset,mix[j-1].asset)&&
                        (step==2||j>1&&SamePrefab(item.asset,mix[j-2].asset)))continue;
                    int limit=manifest.settings.weights?.Find(w=>w.template==item.asset)?.maximum??0;
                    counts.TryGetValue(item.asset,out int used);
                    int here=0;
                    for(int k=0;k<j;k++)if(mix[k].asset==item.asset)here++;
                    if(item.asset.uniquePerChunk&&here>0||limit>0&&used+here+step>limit)continue;
                    options.Add(item);total+=item.weight;
                }
                while(options.Count>0&&budget>0&&attempts>0){
                    // Try different shopfronts first. Keep repeats for backtracking when
                    // every alternative fails the remaining frontage or quota checks.
                    var pool=options;
                    int weight=total;
                    if(d.zone==Use.Shops&&j>0){
                        var different=options.FindAll(o=>!SamePrefab(o.asset,mix[j-1].asset));
                        if(different.Count>0){
                            pool=different;weight=0;
                            foreach(var choice in pool)weight+=choice.weight;
                        }
                    }
                    int pick=rng.Next(weight),index=0;
                    while(pick>=pool[index].weight)pick-=pool[index++].weight;
                    var item=pool[index];options.Remove(item);total-=item.weight;
                    for(int k=0;k<step;k++)mix[j+k]=item;
                    budget--;
                    if(Complete(j+step,remaining-step*item.w))return true;
                }
                return false;
            }
            if(!Complete(0,available))return false;
            span=fitted;return true;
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
            // On a gentle bend use the previous frontage frame, if still close
            // enough to the road-derived candidate. Stamp still validates road clearance.
            if(d.zone==Use.Housing&&partyPrevious!=null&&Vector2.Angle(right,partyPrevious.right)<=2f){
                var prior=partyPrevious;
                var seam=prior.origin+prior.right*(side>0?prior.span:0);
                var aligned=seam+prior.right*(side*span*.5f);
                if(Vector2.Distance(aligned,front)<=.8f){
                    front=aligned;right=prior.right;away=prior.Away;
                }
            }
            var lot=new Plot{centre=front+away*(depth*.5f),along=right,frontage=span,depth=depth,route=id,use=d.zone};
            int owner=manifest.Owner(lot.centre);
            for(int j=0;j<count;j++){
                var asset=mix==null?d.asset:mix[j].asset;
                if(asset.uniquePerChunk&&exclusive.Contains((owner,asset)))return false;
            }
            if (!Stamp(lot,false) || Overlap(lot,false)) return false;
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
            if(!AcceptPartyPlots(row))return false;
            Overlap(lot,true); Stamp(lot,true);
            placed.Add(row);

            int cursor=d.gap;
            for(int j=0;j<count;j++)
            {
                var item=mix==null?d:mix[j];
                counts.TryGetValue(item.asset,out int already);
                counts[item.asset]=already+1;
                if(item.asset.uniquePerChunk)exclusive.Add((owner,item.asset));
                lot.frontage=item.w;
                lot.depth=item.h;
                lot.centre=row.origin+right*(cursor+.5f*item.w)+away*(item.h*.5f);
                cursor+=item.w;
                plots.Add(lot);
            }
            return true;
        }

        void Pack(int id,int side,Street street,WorkshopGroups.Group style=null)
        {
            var opt=manifest.settings;
            var use=roads[id].use;
            BuildingTemplate previousShop=null;
            partyPrevious=null;
            for(float s=4;s<street.Length-4;)
            {
                var p=street.At(s);
                Use zone=Zone(p,use);
                if (zone==Use.Green || Range(0,1)>=Density(p)*(zone==Use.Housing?2.2f:4) || Range(0,100)>=opt.fill)
                { previousShop=null;partyPrevious=null;s+=6; continue; }
                choices.Clear();
                bool terrace=Range(0,100)<opt.terraceChance;
                foreach(var d in library)
                    if (d.zone==zone && d.w*(d.edge==null?d.min:d.pair?2:1)+2*d.gap<=street.Length-s) choices.Add(d);
                bool RepeatShop(Design d)=>previousShop&&d.zone==Use.Shops&&d.asset.TerracedPlacement&&SamePrefab(previousShop,d.asset);
                float Weight(Design d) => Mathf.Max(1,d.weight)*(terrace==d.asset.TerracedPlacement?4f:1f);
                float advance=0;
                activeStyle=zone==Use.Housing?style:null;
                while(choices.Count>0 && advance==0)
                {
                    // Retry the remaining catalogue only after every preferred fit failed.
                    if(activeStyle!=null&&!choices.Exists(SameStyle))activeStyle=null;
                    bool alternate=previousShop&&choices.Exists(d=>!RepeatShop(d));
                    bool Eligible(Design d)=>SameStyle(d)&&(!alternate||!RepeatShop(d));
                    float total=0;
                    foreach(var d in choices)if(Eligible(d))total+=Weight(d);
                    float pick=Range(0,total);
                    int i=0;
                    while(i<choices.Count-1 && (!Eligible(choices[i]) || (pick-=Weight(choices[i]))>0))i++;
                    if(!Eligible(choices[i]))i=choices.FindLastIndex(Eligible);
                    var candidate=choices[i]; choices.RemoveAt(i);
                    int step=candidate.pair?2:1;
                    int extra=candidate.asset.TerracedPlacement ? (int)Range(0,4)*step : 0;
                    for(int n=candidate.min+extra;n>=candidate.min;n-=step)
                        if (Fit(street,id,s,side,candidate,n,out float used)) { advance=used+(zone==Use.Housing?0:Range(.35f,1.6f)); break; }
                }
                previousShop=null;
                if (advance==0) { partyPrevious=null;manifest.unfilled++; advance=4; }
                else if(zone==Use.Housing)partyPrevious=placed[placed.Count-1];
                else if(zone==Use.Shops){
                    partyPrevious=null;
                    var last=placed[placed.Count-1];
                    if(last.template.TerracedPlacement)previousShop=last.At(last.count-1);
                }
                s+=advance;
            }
        }

        struct LampAccess
        {
            internal Vector2 centre,along,outward;
            internal float half,reach;
            internal bool Blocks(Vector2 point,Vector2 inward){
                var d=point-centre;
                float distance=Vector2.Dot(d,outward);
                return distance>=-.1f&&distance<=reach&&Vector2.Dot(inward,outward)>.5f&&
                    Mathf.Abs(Vector2.Dot(d,along))<=half+.6f;
            }
        }

        // Authored exterior garage/shutter apertures, transformed through the
        // same frontage and mirroring frame as the baked Workshop building.
        List<LampAccess> LampEntrances(){
            var result=new List<LampAccess>();
            foreach(var row in manifest.rows)for(int j=0;j<row.count;j++){
                var t=row.At(j);if(!t||!t.visualPrefab)continue;
                var meta=t.visualPrefab.GetComponent<WorkshopBuilding>();
                if(!meta||meta.storeys==null||meta.storeys.Length==0||meta.storeys[0]?.walls==null)continue;
                var plot=TownshipConstruction.Member(row,j);
                var ground=meta.storeys[0];
                var floors=new HashSet<Vector2Int>();
                if(ground.floors!=null)foreach(var floor in ground.floors)
                    if(floor!=null)floors.Add(new Vector2Int(floor.x,floor.y));
                Vector2 LocalCell(Vector2Int cell){
                    var p=UrbanSurfaceConnections.WorldCell(plot,t,cell.x,cell.y);
                    return (Vector2)p+Vector2.one*.5f;
                }
                Vector2 World(Vector2 local)=>row.origin+row.right*local.x+row.Away*local.y;
                foreach(var wall in ground.walls){
                    if(wall==null||!wall.exterior||wall.partyWall||wall.openingOffset>0)continue;
                    string name=wall.insertPrefab?wall.insertPrefab.name:"";
                    bool vehicle=name.IndexOf("garage",StringComparison.OrdinalIgnoreCase)>=0||
                        name.IndexOf("shutter",StringComparison.OrdinalIgnoreCase)>=0;
                    bool shutter=wall.kind!=WallKind.Solid&&wall.openingStyle==WorkshopOpeningStyle.Shutter;
                    bool wide=wall.kind==WallKind.Door&&(wall.openingSpan>=2||wall.openingWidth>=1.8f);
                    bool shop=wall.hasShop&&wall.shop!=null&&wall.shop.shutters&&!wall.shop.surroundOnly;
                    if(!vehicle&&!shutter&&!wide&&!shop)continue;
                    if(wall.kind==WallKind.Solid&&!shop&&!vehicle)continue;
                    var raw=wall.Start;
                    int span=Math.Max(1,shop?wall.shop.span:wall.openingSpan);
                    var step=wall.vertical?Vector2Int.up:Vector2Int.right;
                    var across=wall.vertical?Vector2Int.right:Vector2Int.up;
                    int a=0,b=0;
                    for(int k=0;k<span;k++){
                        if(floors.Contains(raw+step*k))a++;
                        if(floors.Contains(raw+step*k-across))b++;
                    }
                    var tangent=(LocalCell(raw+step)-LocalCell(raw)).normalized;
                    var side=(LocalCell(raw)-LocalCell(raw-across)).normalized;
                    if(tangent.sqrMagnitude<.5f||side.sqrMagnitude<.5f)continue;
                    // Building floor is on the interior side. A missing legacy
                    // floor snapshot falls back to the closest plot boundary.
                    var start=(LocalCell(raw)+LocalCell(raw-across))*.5f-tangent*.5f;
                    var centre=start+tangent*(span*.5f);
                    if(shop){
                        float startDoor=Mathf.Clamp(wall.shop.door,0,span-1);
                        float doorWidth=Mathf.Clamp(wall.shop.doorSpan,1,span-startDoor);
                        centre=start+tangent*(startDoor+doorWidth*.5f);
                        span=Mathf.CeilToInt(doorWidth);
                    }else centre+=tangent*wall.openingAlignment;
                    float ToEdge(Vector2 dir)=>dir.x>.5f?plot.front.x+plot.width-centre.x:
                        dir.x<-.5f?centre.x-plot.front.x:dir.y>.5f?plot.depth-centre.y:centre.y;
                    var outward=a>b?-side:b>a?side:ToEdge(side)<ToEdge(-side)?side:-side;
                    float width=shop?span:Mathf.Max(span,wall.openingWidth);
                    float apron=0;if(row.apron!=null)foreach(float v in row.apron)apron=Mathf.Max(apron,v);
                    result.Add(new LampAccess{centre=World(centre),along=row.right*tangent.x+row.Away*tangent.y,
                        outward=row.right*outward.x+row.Away*outward.y,half=width*.5f,
                        reach=Mathf.Max(0,ToEdge(outward))+apron+Mathf.Max(r.pavement,2)+2});
                }
            }
            return result;
        }

        void PlanLamps(){
            var opt=manifest.settings;
            if(!opt.lights||r.pavement<=.05f)return;
            var entrances=LampEntrances();
            var geometry=new Dictionary<int,TownshipRoadGeometry>();
            var accepted=new List<Vector2>();
            TownshipRoadGeometry Geometry(int owner){
                if(!geometry.TryGetValue(owner,out var geo)){
                    geo=new TownshipRoadGeometry(manifest.plan,manifest.slices[owner].routes.ToArray(),manifest.Origin(owner));
                    geometry.Add(owner,geo);
                }
                return geo;
            }
            // Higher classes have first refusal at their junctions. Offsets are
            // measured along the continuous route, not per plot or chunk.
            for(int priority=4;priority>=1;priority--)for(int id=0;id<roads.Count;id++){
                var route=roads[id];
                if(Priority(route.use)!=priority||route.points==null||route.points.Length<2)continue;
                float spacing=opt.spacing[4-priority];
                if(spacing<1)continue;
                var street=new Street(route.points);
                if(street.Length<2)continue;
                // Keep the pole just inside the outer pavement edge.
                float pavementOffset=r.pavement-Mathf.Min(.25f,r.pavement*.35f);
                float edge=Asphalt(r,route.use)*.5f+pavementOffset;
                int side=unchecked(r.seed*397+id*7919)%2==0?1:-1,acceptedSide=side;
                bool Try(float station,int sign){
                    if(station<1||station>street.Length-1)return false;
                    var centre=street.At(station);
                    var direction=(street.At(station+.08f)-street.At(station-.08f)).normalized;
                    if(direction.sqrMagnitude<.5f)return false;
                    var inward=-Normal(direction)*sign;
                    var point=centre-inward*edge;
                    if(!Inside(point))return false;
                    int owner=manifest.Owner(point);
                    var slice=manifest.slices[owner];
                    int index=slice.routes.IndexOf(id);
                    // Validate against the very same continuous and rounded
                    // pavement geometry used by the baked chunk.
                    if(index<0)return false;
                    var geo=Geometry(owner);var origin=manifest.Origin(owner);
                    var own=geo.routes[index];
                    own.Nearest(centre-origin,out float along);
                    var actual=own.Direction(along);
                    if(actual.sqrMagnitude<.5f)return false;
                    inward=-Normal(actual)*sign;
                    var localCentre=own.Point(along);
                    var local=localCentre-inward*(own.Half+pavementOffset);
                    point=origin+local;
                    if(!Inside(point)||manifest.Owner(point)!=owner)return false;
                    float margin=Mathf.Min(.12f,r.pavement*.15f);
                    if(geo.Distance(local)<margin||geo.PavementDistance(local)>-margin)return false;
                    foreach(var other in geo.routes){
                        if(other==own)continue;
                        float d=other.Nearest(localCentre,out float t);
                        // Collinear continuations are not junctions; actual
                        // crossing or merging approaches are kept lamp-free.
                        if(d<other.Half+r.pavement+3&&
                            Mathf.Abs(Vector2.Dot(actual,other.Direction(t)))<.98f)return false;
                        if(other.Distance(local)<r.pavement+margin&&
                            Mathf.Abs(Vector2.Dot(actual,other.Direction(t)))<.98f)return false;
                    }
                    foreach(var access in entrances)if(access.Blocks(point,inward))return false;
                    float duplicate=Mathf.Min(8,spacing*.5f);
                    foreach(var prior in accepted)if((prior-point).sqrMagnitude<duplicate*duplicate)return false;
                    accepted.Add(point);acceptedSide=sign;
                    slice.lamps.Add(new Lamp{point=point,inward=inward});
                    manifest.lampCount++;
                    return true;
                }
                // A short street can still have a light at its midpoint.
                // One spacing interval = one staggered lamp, not one per side.
                for(float station=Mathf.Min(spacing*.5f,street.Length*.5f);station<street.Length-1;station+=spacing){
                    bool placed=Try(station,side);
                    float shift=Mathf.Min(5,spacing*.25f);
                    for(float delta=.5f;delta<=shift&&!placed;delta+=.5f)
                        placed=Try(station+delta,side)||Try(station-delta,side);
                    if(!placed)placed=Try(station,-side);
                    for(float delta=.5f;delta<=shift&&!placed;delta+=.5f)
                        placed=Try(station+delta,-side)||Try(station-delta,-side);
                    if(placed)side=-acceptedSide;
                }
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
            public readonly List<Border> authored=new List<Border>();
            public Vector2 Axis=>(b-a).normalized;
            public float Distance(Vector2 p)=>Vector2.Dot(p-a,normal);
        }
        sealed class Piece
        {
            public Growth run;
            public Vector2[] points;
            public bool connected;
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
        // Discovery is independent of competition. Convex cells are a
        // geometric representation, never units of priority or fence panels.
        sealed class LandCell
        {
            public Growth run;
            public Vector2[] polygon;
            public Vector2 anchor,normal;
            public int order;
            public bool fill;
            public float Score(Vector2 p)=>Vector2.Dot(p-anchor,normal);
        }
        static Vector2[] ClipLand(Vector2[] polygon,Vector2 anchor,Vector2 normal){
            if(polygon.Length<3)return Array.Empty<Vector2>();
            var result=new List<Vector2>();
            var a=polygon[polygon.Length-1];float da=Vector2.Dot(a-anchor,normal);
            foreach(var b in polygon){
                float db=Vector2.Dot(b-anchor,normal);
                if((da>=0)!=(db>=0)){
                    var p=a+(b-a)*(da/(da-db));
                    if(result.Count==0||!SamePoint(result[result.Count-1],p))result.Add(p);
                }
                if(db>=0&&(result.Count==0||!SamePoint(result[result.Count-1],b)))result.Add(b);
                a=b;da=db;
            }
            if(result.Count>1&&SamePoint(result[0],result[result.Count-1]))result.RemoveAt(result.Count-1);
            return result.ToArray();
        }
        static Vector2[] Intersection(Vector2[] a,Vector2[] b){
            foreach(var e in Edges(b))a=ClipLand(a,e.a,Normal((e.b-e.a).normalized));
            return a;
        }
        static void SubtractLand(List<Vector2[]> cells,Vector2[] obstacle){
            if(!HasWidth(obstacle))return;
            for(int i=cells.Count-1;i>=0;i--){
                var p=cells[i];
                if(!Overlaps(p,obstacle))continue;
                cells.RemoveAt(i);
                foreach(var e in Edges(obstacle)){
                    var n=Normal((e.b-e.a).normalized);
                    var outside=ClipLand(p,e.a,-n);
                    if(HasWidth(outside))cells.Add(outside);
                    p=ClipLand(p,e.a,n);
                    if(!HasWidth(p))break;
                }
            }
        }
        static Vector2[] Hull(List<Vector2> vertices){
            vertices.Sort((a,b)=>a.x!=b.x?a.x.CompareTo(b.x):a.y.CompareTo(b.y));
            var hull=new List<Vector2>();
            void Append(Vector2 p,int start){
                while(hull.Count>=start+2&&Cross2(hull[hull.Count-1]-hull[hull.Count-2],p-hull[hull.Count-1])<=Eps*Eps)
                    hull.RemoveAt(hull.Count-1);
                hull.Add(p);
            }
            foreach(var p in vertices)Append(p,0);
            int count=hull.Count;
            for(int i=vertices.Count-2;i>=0;i--)Append(vertices[i],count-1);
            if(hull.Count>1)hull.RemoveAt(hull.Count-1);
            return hull.ToArray();
        }
        static Vector2[] Sweep(Growth run,float depth){
            var d=run.normal*depth;return new[]{run.a,run.a+d,run.b+d,run.b};
        }
        // Find the farthest facing edge within the sweep. Static masks later
        // stop each perpendicular ray at its FIRST obstruction.
        static float ContactDepth(Growth run,Vector2[] polygon,List<Vector2> support){
            float depth=0;
            foreach(var e in Edges(polygon)){
                if(Vector2.Dot((e.b-e.a).normalized,run.Axis)>=-Eps)continue;
                float lo=0,hi=1;
                bool Bound(Vector2 anchor,Vector2 normal){
                    float a=Vector2.Dot(e.a-anchor,normal),b=Vector2.Dot(e.b-anchor,normal);
                    if(a<0&&b<0)return false;
                    if(a<0)lo=Mathf.Max(lo,a/(a-b));
                    if(b<0)hi=Mathf.Min(hi,a/(a-b));
                    return hi>lo;
                }
                if(Bound(run.a,run.Axis)&&Bound(run.b,-run.Axis)&&Bound(run.a,run.normal)&&
                    Bound(run.a+run.normal*run.limit,-run.normal))
                {
                    var a=Vector2.Lerp(e.a,e.b,lo);var b=Vector2.Lerp(e.a,e.b,hi);
                    support.Add(a);support.Add(b);
                    depth=Mathf.Max(depth,Mathf.Max(run.Distance(a),run.Distance(b)));
                }
            }
            return depth;
        }
        static IEnumerable<Vector2[]> StaticLand(GardenLot lot,GardenRoads streets,Vector2[] envelope){
            if(lot.approach!=null)yield return lot.approach;
            foreach(var p in lot.access)yield return p;
            foreach(var other in lot.neighbours){
                yield return other.core;
                if(other.approach!=null)yield return other.approach;
                foreach(var p in other.access)yield return p;
            }
            if(streets!=null)foreach(var p in streets.Obstacles(envelope))yield return p;
        }
        static List<Vector2[]> DiscoverLand(Growth run,Vector2[] envelope,Vector2 direction,
            GardenRoads streets,int size,float margin){
            var cells=new List<Vector2[]>();
            var box=new[]{new Vector2(margin,margin),new Vector2(size-margin,margin),
                new Vector2(size-margin,size-margin),new Vector2(margin,size-margin)};
            var inside=Intersection(envelope,box);
            if(!HasWidth(inside))return cells;
            cells.Add(inside);
            foreach(var obstacle in StaticLand(run.lot,streets,envelope)){
                var blocked=Intersection(envelope,obstacle);
                if(!HasWidth(blocked))continue;
                // Cast an exact continuous shadow in the discovery direction.
                // In particular, land behind a house is not reachable.
                var points=new List<Vector2>(blocked);
                foreach(var p in blocked)points.Add(p+direction*(run.limit*3+1));
                SubtractLand(cells,Hull(points));
                if(cells.Count==0)break;
            }
            return cells;
        }
        static bool LandTouches(Vector2[] a,Vector2[] b){
            foreach(var edge in Edges(a))if(TouchesEdge(b,edge))return true;
            return false;
        }
        static List<Border> OutsideLand(List<Border> edges){
            // Use common endpoint identities, not independently projected
            // floating point stations. The authored core endpoints are
            // inserted first and are never dragged to a calculated vertex.
            var vertices=new List<Vector2>();
            int Index(Vector2 p){
                int i=vertices.FindIndex(v=>SamePoint(v,p));
                if(i>=0)return i;
                vertices.Add(p);return vertices.Count-1;
            }
            foreach(var edge in edges){Index(edge.a);Index(edge.b);}
            var boundary=new Dictionary<(int,int),Border>();
            foreach(var edge in edges){
                int first=Index(edge.a),last=Index(edge.b);
                if(first==last)continue;
                var axis=(edge.b-edge.a).normalized;
                float Along(int id)=>Vector2.Dot(vertices[id]-edge.a,axis);
                var stations=new List<int>{first,last};
                for(int k=0;k<vertices.Count;k++)
                    if(k!=first&&k!=last&&Covers(edge,vertices[k])&&
                        Along(k)>Eps&&Along(k)<Vector2.Distance(edge.a,edge.b)-Eps)stations.Add(k);
                stations.Sort((a,b)=>Along(a).CompareTo(Along(b)));
                for(int k=1;k<stations.Count;k++){
                    int a=stations[k-1],b=stations[k];
                    if(a==b||SamePoint(vertices[a],vertices[b]))continue;
                    if(boundary.Remove((b,a)))continue;
                    if(!boundary.ContainsKey((a,b)))boundary.Add((a,b),new Border(vertices[a],vertices[b],edge.run,edge.source));
                }
            }
            return new List<Border>(boundary.Values);
        }
        // A compact, real outside polygon is also used for quality
        // checks. Collinear subdivision points are not corners.
        static List<Vector2> LandCorners(List<Border> perimeter){
            var vertices=new List<Vector2>();
            for(int i=0;i<perimeter.Count;i++){
                var a=perimeter[(i+perimeter.Count-1)%perimeter.Count].a;
                var b=perimeter[i].a;var c=perimeter[(i+1)%perimeter.Count].a;
                if(Vector2.Dot(b-a,c-b)>0&&Mathf.Abs(Cross2((c-a).normalized,b-a))<.0005f)continue;
                vertices.Add(b);
            }
            return vertices;
        }
        // A narrow outward return is an ownership defect, not a fence
        // defect. Cut its area from eligibility and give the other owners
        // a fresh opportunity to claim it. Never cut an authored anchor.
        static Vector2[] NarrowLand(GardenLot lot){
            var loop=LandCorners(lot.perimeter);
            for(int i=0;i<loop.Count;i++){
                var a=loop[i];var b=loop[(i+1)%loop.Count];
                var c=loop[(i+2)%loop.Count];var d=loop[(i+3)%loop.Count];
                float width=Vector2.Distance(b,c);
                float depth=Mathf.Min(Vector2.Distance(a,b),Vector2.Distance(c,d));
                if(width>=1||width*3>=depth||Vector2.Dot((b-a).normalized,(d-c).normalized)>=-.98f)continue;
                // A concave recess may be a protected access route;
                // only a convex outward finger can be withdrawn.
                if(Cross2(b-a,c-b)<=Eps||Cross2(c-b,d-c)<=Eps)continue;
                var finger=Hull(new List<Vector2>{a,b,c,d});
                if(HasWidth(finger)&&!Overlaps(finger,lot.core))return finger;
            }
            return null;
        }
        static void Withdraw(List<LandCell> cells,Vector2[] area){
            for(int i=cells.Count-1;i>=0;i--){
                var cell=cells[i];
                if(!Overlaps(cell.polygon,area))continue;
                var remaining=new List<Vector2[]>{cell.polygon};
                SubtractLand(remaining,area);
                cells.RemoveAt(i);
                foreach(var p in remaining)cells.Add(new LandCell{run=cell.run,polygon=p,
                    anchor=cell.anchor,normal=cell.normal,order=cell.order,fill=cell.fill});
            }
        }
        // Find bounded voids inside the permitted search envelope. Only a
        // pocket touching a real candidate of this owner and at least one
        // other owner qualifies; its perimeter must be enclosed by claim
        // edges or static geometry apart from a short mouth. This is a
        // local geometric operation, not a township-wide flood fill.
        static void FillLand(List<GardenLot> lots,List<LandCell>[] candidates,
            Dictionary<Growth,float> depths,GardenRoads streets,int size,float margin,ref int order){
            var snapshot=new List<LandCell>[lots.Count];
            foreach(var lot in lots)snapshot[lot.id]=new List<LandCell>(candidates[lot.id]);
            foreach(var lot in lots)foreach(var run in lot.runs){
                if(!depths.ContainsKey(run))continue;
                var own=snapshot[lot.id];
                var near=new List<LandCell>();
                foreach(var other in lot.neighbours)foreach(var cell in snapshot[other.id])
                    if(Overlaps(cell.polygon,run.shape)||LandTouches(cell.polygon,run.shape))near.Add(cell);
                if(near.Count==0)continue;
                var supports=new List<Vector2[]>{lot.core};
                foreach(var cell in own)supports.Add(cell.polygon);
                foreach(var cell in near)supports.Add(cell.polygon);
                supports.AddRange(StaticLand(lot,streets,run.shape));
                var edges=new List<Border>();
                foreach(var p in supports)edges.AddRange(Edges(p));
                var available=DiscoverLand(run,run.shape,run.normal,streets,size,margin);
                foreach(var cell in own)SubtractLand(available,cell.polygon);
                foreach(var cell in near)SubtractLand(available,cell.polygon);
                // Group the convex decomposition of the remaining land.
                while(available.Count>0){
                    var group=new List<Vector2[]>{available[0]};available.RemoveAt(0);
                    for(int k=0;k<group.Count;k++)for(int j=available.Count-1;j>=0;j--)
                        if(LandTouches(group[k],available[j])){group.Add(available[j]);available.RemoveAt(j);}
                    if(!group.Exists(p=>own.Exists(c=>LandTouches(p,c.polygon)))||
                        !group.Exists(p=>near.Exists(c=>LandTouches(p,c.polygon))))continue;
                    var perimeter=new List<Border>();
                    foreach(var p in group)perimeter.AddRange(Edges(p));
                    float mouth=0,length=0;
                    foreach(var edge in OutsideLand(perimeter))foreach(var span in Split(edge,edges)){
                        float width=Vector2.Distance(span.a,span.b);length+=width;
                        if(!edges.Exists(e=>Covers(e,span.a)&&Covers(e,span.b)))mouth+=width;
                    }
                    if(mouth>2f||mouth>length*.15f)continue;
                    foreach(var p in group)candidates[lot.id].Add(new LandCell{run=run,polygon=p,
                        anchor=run.a,normal=run.normal,order=order++,fill=true});
                }
            }
        }
        static void ResolveClaims(List<GardenLot> lots,GardenRoads streets,int size,float margin,List<TownshipPayload.PlotDiagnostic> diagnostics){
            int order=0;
            var candidates=new List<LandCell>[lots.Count];
            var depths=new Dictionary<Growth,float>();
            foreach(var lot in lots){
                var cells=candidates[lot.id]=new List<LandCell>();
                foreach(var run in lot.runs){
                    // A return needs an authored continuation at both ends.
                    float depth=0;
                    var support=new List<Vector2>{run.a,run.b};
                    foreach(var other in lot.neighbours){
                        depth=Mathf.Max(depth,ContactDepth(run,other.core,support));
                        foreach(var rival in other.runs)
                            if(rival.first>=0&&rival.last>=0&&Vector2.Dot(run.normal,rival.normal)<-Eps&&
                                (Overlaps(run.shape,rival.shape)||LandTouches(run.shape,rival.shape))){
                                // Only extend into the part of the search
                                // envelope actually approached by another run.
                                var intersection=Intersection(run.shape,rival.shape);
                                foreach(var p in intersection){support.Add(p);depth=Mathf.Max(depth,run.Distance(p));}
                                if(intersection.Length==0&&LandTouches(run.shape,rival.shape)){
                                    foreach(var p in run.shape)foreach(var e in Edges(rival.shape))
                                        if(Covers(e,p)){support.Add(p);depth=Mathf.Max(depth,run.Distance(p));}
                                }
                            }
                    }
                    if(streets!=null)foreach(var road in streets.Obstacles(run.shape))
                        depth=Mathf.Max(depth,ContactDepth(run,road,support));
                    if(depth<.01f)continue;
                    depth=Mathf.Min(depth,run.limit);
                    var raw=Sweep(run,depth);
                    diagnostics?[lot.id].proposed.Add(new TownshipPayload.DebugLoop{points=raw});
                    if(run.first<0||run.last<0)continue;
                    depths.Add(run,depth);
                    // Bound the available land by the discovered contacts.
                    // This removes speculative land beside an isolated target,
                    // while retaining the full authored base and all constraints.
                    var bounded=Hull(support);
                    foreach(var cell in DiscoverLand(run,raw,run.normal,streets,size,margin)){
                        var polygon=Intersection(cell,bounded);
                        if(HasWidth(polygon))cells.Add(new LandCell{run=run,polygon=polygon,anchor=run.a,normal=run.normal,order=order++});
                    }
                }
            }
            // Fill only in the combined permitted side/rear envelopes, with
            // actual discovered sides as support. No global convex hull or
            // flood into open green space.
            foreach(var lot in lots){
                var cells=candidates[lot.id];
                foreach(var a in lot.runs)foreach(var b in lot.runs){
                    if(!SamePoint(a.b,b.a)||!depths.TryGetValue(a,out float da)||!depths.TryGetValue(b,out float db))continue;
                    var p=a.b;var u=a.normal*da;var v=b.normal*db;
                    var corner=new[]{p,p+u,p+u+v,p+v};
                    if(!HasWidth(corner))continue;
                    var normal=(a.normal+b.normal).normalized;
                    foreach(var part in DiscoverLand(a,corner,normal,streets,size,margin)){
                        if(!cells.Exists(c=>c.run==a&&LandTouches(c.polygon,part))||
                            !cells.Exists(c=>c.run==b&&LandTouches(c.polygon,part)))continue;
                        cells.Add(new LandCell{run=a,polygon=part,anchor=p,normal=normal,order=order++,fill=true});
                    }
                }
            }
            FillLand(lots,candidates,depths,streets,size,margin,ref order);
            // Snapshot the actual overlapping eligible cells before any
            // ownership cuts. Union only within each owner's display polygon.
            if(diagnostics!=null)foreach(var lot in lots){
                var record=diagnostics[lot.id];
                var union=new List<Vector2[]>();
                var edges=new List<Border>(Edges(lot.core));
                union.Add(lot.core);
                foreach(var cell in candidates[lot.id]){
                    var uncovered=new List<Vector2[]>{cell.polygon};
                    foreach(var previous in union)SubtractLand(uncovered,previous);
                    foreach(var part in uncovered){
                        union.Add(part);edges.AddRange(Edges(part));
                        if(cell.fill)record.fill.Add(new TownshipPayload.DebugLoop{points=part});
                    }
                }
                foreach(var p in union)record.expanded.Add(new TownshipPayload.DebugLoop{points=p});
                foreach(var e in OutsideLand(edges))record.expandedEdges.Add(new TownshipPayload.DebugLoop{points=new[]{e.a,e.b}});
            }
            // A lower envelope of physical distances (not prefab weights).
            // Every candidate is intersected against ALL eligible competitors;
            // affine equality gives a common straight seam and common junctions.
            // A failed owner is withdrawn and the whole affected competition
            // is calculated again, rather than publishing a clipped remnant.
            var rejected=new HashSet<GardenLot>();
            var attempts=new int[lots.Count];
            var dirty=new HashSet<GardenLot>(lots);
            while(dirty.Count>0){
                var next=new HashSet<GardenLot>();
                void Reallocate(GardenLot changed){
                    next.Add(changed);
                    foreach(var other in changed.neighbours)next.Add(other);
                }
                foreach(var lot in lots){
                    if(!dirty.Contains(lot))continue;
                    lot.pieces.Clear();lot.perimeter.Clear();
                    if(rejected.Contains(lot))continue;
                    foreach(var cell in candidates[lot.id]){
                        var pieces=new List<Vector2[]>{cell.polygon};
                        void Compete(LandCell rival){
                            if(cell==rival||pieces.Count==0||!Overlaps(cell.polygon,rival.polygon))return;
                            var n=cell.normal-rival.normal;
                            float diff=cell.Score(cell.anchor)-rival.Score(cell.anchor);
                            Vector2[] cut=rival.polygon;
                            if(n.sqrMagnitude<1e-8f){
                                if(diff< -Eps||Mathf.Abs(diff)<=Eps&&cell.order<rival.order)return;
                            }else{
                                var anchor=cell.anchor-n*(diff/n.sqrMagnitude);
                                cut=ClipLand(cut,anchor,n.normalized);
                            }
                            SubtractLand(pieces,cut);
                        }
                        foreach(var rival in candidates[lot.id])Compete(rival);
                        foreach(var other in lot.neighbours)if(!rejected.Contains(other))
                            foreach(var rival in candidates[other.id])Compete(rival);
                        foreach(var part in pieces)lot.pieces.Add(new Piece{run=cell.run,points=part});
                    }
                }
                foreach(var lot in lots){
                    if(!dirty.Contains(lot)||lot.pieces.Count==0)continue;
                    if(Trace(lot)){
                        var finger=NarrowLand(lot);
                        if(finger==null)continue;
                        if(attempts[lot.id]++<5){Withdraw(candidates[lot.id],finger);Reallocate(lot);continue;}
                    }
                    // Disconnected cells can arise when another owner cuts
                    // their access to the original plot. Withdraw just those
                    // areas and reallocate jointly instead of losing the
                    // connected garden. A true hole has no simple ownership
                    // representation: withdraw its smallest contributing run.
                    if(attempts[lot.id]++<6){
                        var detached=lot.pieces.FindAll(piece=>!piece.connected);
                        if(detached.Count>0){
                            foreach(var piece in detached)Withdraw(candidates[lot.id],piece.points);
                            Reallocate(lot);continue;
                        }
                        if(lot.runs.Count>1){
                            Growth smallest=null;float area=float.MaxValue;
                            foreach(var run in lot.runs){
                                float total=0;
                                foreach(var cell in candidates[lot.id])if(cell.run==run)total+=Area2(cell.polygon);
                                if(total>Eps&&total<area){area=total;smallest=run;}
                            }
                            if(smallest!=null){candidates[lot.id].RemoveAll(cell=>cell.run==smallest);Reallocate(lot);continue;}
                        }
                    }
                    rejected.Add(lot);Reallocate(lot);
                }
                dirty=next;
            }
            foreach(var lot in lots){
                for(int i=lot.runs.Count-1;i>=0;i--){
                    var run=lot.runs[i];
                    if(lot.pieces.Exists(p=>p.run==run))continue;
                    lot.fixedEdges.AddRange(run.authored);lot.runs.RemoveAt(i);
                }
            }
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
                if(LandTouches(part.points,lot.core)){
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
            foreach(var part in lot.pieces)edges.AddRange(Edges(part.points,part.run));
            var exposed=OutsideLand(edges);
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
            if(!Simple(lot.perimeter))return false;
            var loop=LandCorners(lot.perimeter).ConvertAll(p=>lot.World(lot.Local(p))).ToArray();
            return HasWidth(loop)&&Simple(new List<Border>(Edges(loop)));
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

        // Fence publication is separate from ownership geometry. Keep the
        // existing 1 mm validation threshold, and deduplicate cuts using the
        // same 2 mm physical tolerance as the perimeter and support splitters.
        internal static bool HasGardenLineLength(Vector2 a,Vector2 b){
            float square=(b-a).sqrMagnitude;
            return square>.000001f&&!float.IsInfinity(square);
        }
        internal static BuildingBoundary GardenFenceSource(BuildingTemplate template,int source){
            if(!template||template.boundaries==null||(uint)source>=template.boundaries.Count)
                throw new InvalidOperationException("Township: Invalid garden source fence index. Refresh the building mockup.");
            var fence=template.boundaries[source];
            if(fence==null||fence.kind!=BoundaryKind.Fence)
                throw new InvalidOperationException("Township: Garden source is not a fence. Refresh the building mockup.");
            return fence;
        }
        internal static List<float> FenceSplitStations(List<float> stations,float length){
            stations.Sort();
            var result=new List<float>{0};
            foreach(var station in stations){
                // Preserve both original endpoints, including when an
                // authored style station is just shy of an endpoint.
                if((station-result[result.Count-1])*length>=.002f&&
                    (1-station)*length>=.002f)result.Add(station);
            }
            result.Add(1);
            return result;
        }

        // Segments on the same line should not each restart a panel.
        // Only merge matching Workshop artwork and never join across a gap.
        internal static void AppendLine(List<TownshipPayload.GardenLine> lines,BuildingTemplate template,
            Vector2 a,Vector2 b,int source){
            var next=GardenFenceSource(template,source);
            float square=(b-a).sqrMagnitude;
            if(float.IsNaN(square)||float.IsInfinity(square))
                throw new InvalidOperationException("Township: Non-finite garden fence length.");
            // Projection and world-to-local conversion can collapse a tiny
            // span even after station deduplication. Never publish it.
            if(!HasGardenLineLength(a,b))return;
            if(lines.Count>0){
                var last=lines[lines.Count-1];
                var first=GardenFenceSource(template,last.source);
                var axis=(b-last.a).normalized;
                if(SamePoint(last.b,a)&&first.style==next.style&&first.flipDirection==next.flipDirection&&
                    Vector2.Dot(last.b-last.a,b-a)>0&&Mathf.Abs(Cross2(axis,last.b-last.a))<.002f&&
                    Mathf.Abs(Cross2(axis,a-last.a))<.002f){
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
                var published=Published(lot);
                if(published.HasValue&&lot.row.At(lot.member).boundaries[e.source].kind==BoundaryKind.Fence&&
                    published.Value.Removes(lot.Local((e.a+e.b)*.5f)))continue;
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
            if(length<.002f)return new[]{0f,1f};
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
        static void Publish(GardenLot lot,Vector2[] final){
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
                var start=run.authored[0].a;var end=run.authored[run.authored.Count-1].b;
                Vector2 a=Vector2Int.RoundToInt(lot.Local(start)),b=Vector2Int.RoundToInt(lot.Local(end));
                cuts.Add(new Vector4(a.x,a.y,b.x,b.y));
                splitters.Add(new Border(start,end,run));
                splitters.AddRange(run.authored);
            }
            foreach(var other in lot.neighbours){
                splitters.AddRange(other.perimeter);
                splitters.AddRange(other.fixedEdges);
                splitters.AddRange(other.wallEdges);
            }
            foreach(var edge in lot.perimeter)foreach(var span in Split(edge,splitters)){
                var mid=(span.a+span.b)*.5f;
                var run=span.run??lot.runs.Find(r=>r.authored.Exists(e=>Covers(e,mid)));
                if(run==null)continue;
                // The retained original always owns a fixed fence. Otherwise
                // choose one owner for just the common portion of two loops.
                bool skip=false;
                foreach(var other in lot.neighbours){
                    if(other.fixedEdges.Exists(e=>Covers(e,span.a)&&Covers(e,span.b))||
                        other.wallEdges.Exists(e=>Covers(e,span.a)&&Covers(e,span.b))){skip=true;break;}
                    if(other.id<lot.id&&other.perimeter.Exists(e=>Covers(e,span.a)&&Covers(e,span.b)&&
                        Vector2.Dot(e.b-e.a,span.b-span.a)<0&&(e.run!=null||
                        other.runs.Exists(r=>r.authored.Exists(authored=>Covers(authored,mid)))))){skip=true;break;}
                }
                if(skip)continue;
                // Rendering permissions and styles remain authored per
                // module. A texture/style change never creates another land
                // claim; split the final straight line only for its artwork.
                if(span.source>=0){
                    AppendLine(lines,lot.row.At(lot.member),lot.Local(span.a),lot.Local(span.b),span.source);
                    continue;
                }
                // Project style stations back onto the original run. A
                // perpendicular return inherits its authored extendable connector.
                var anchor=run.authored[0].a;
                var end=run.authored[run.authored.Count-1].b;
                var axis=(end-anchor).normalized;
                float Along(Vector2 p)=>Vector2.Dot(p-anchor,axis);
                float u=Along(span.a),v=Along(span.b);
                float length=Vector2.Distance(anchor,end);
                var stations=new List<float>{0,1};
                if(Mathf.Abs(v-u)>Eps)foreach(var authored in run.authored){
                    float t=(Along(authored.b)-u)/(v-u);
                    if(t>Eps&&t<1-Eps)stations.Add(t);
                }
                stations=FenceSplitStations(stations,Vector2.Distance(span.a,span.b));
                for(int k=1;k<stations.Count;k++){
                    float t=(stations[k-1]+stations[k])*.5f;
                    float station=u+(v-u)*t;
                    int source=station<=Eps?run.first:station>=length-Eps?run.last:run.source;
                    if(station>Eps&&station<length-Eps)foreach(var authored in run.authored){
                        source=authored.source;if(station<=Along(authored.b)+Eps)break;
                    }
                    if(source>=0)AppendLine(lines,lot.row.At(lot.member),
                        lot.Local(Vector2.Lerp(span.a,span.b,stations[k-1])),
                        lot.Local(Vector2.Lerp(span.a,span.b,stations[k])),source);
                }
            }
            // Split points are useful for fence ownership and post stations,
            // but collinear module boundaries are not polygon corners.
            var outline=Array.ConvertAll(final,lot.Local);
            var plans=new List<TownshipPayload.Garden>(lot.row.gardens??Array.Empty<TownshipPayload.Garden>());
            plans.Add(new TownshipPayload.Garden{member=lot.member,offset=lot.offset,outline=outline,
                removed=cuts.ToArray(),lines=lines.ToArray()});
            lot.row.gardens=plans.ToArray();
        }
        internal static void ResolveGardens(IList<Row> rows,GardenRoads streets,int size,float margin=0,float sideLimit=15,float rearLimit=12,List<string> issues=null,List<TownshipPayload.PlotDiagnostic> diagnostics=null,LabSettings config=null){
            ResetGardens(rows,null);
            var solution=SolveBoundaries(rows,streets,size,margin,config??new LabSettings{side=sideLimit,rear=rearLimit},out var lots,diagnostics);
            // Only classify fence metadata after the Lab has finished all three
            // passes. Preserve existing authored runs that still lie on the loop.
            foreach(var lot in lots){
                if(lot.perimeter.Count==0)lot.perimeter.AddRange(Edges(lot.core));
                for(int i=lot.runs.Count-1;i>=0;i--){
                    var run=lot.runs[i];
                    bool exposed=run.authored.TrueForAll(e=>lot.perimeter.Exists(p=>Covers(p,e.a)&&Covers(p,e.b)));
                    if(!exposed||lot.pieces.Exists(p=>p.run==run))continue;
                    lot.fixedEdges.AddRange(run.authored);lot.runs.RemoveAt(i);
                }
            }
            // ID order is the placement/member order; also drives shared ownership.
            lots.Sort((a,b)=>a.id.CompareTo(b.id));
            foreach(var lot in lots)Publish(lot,solution[lot.id].final);
            PlanPosts(lots);
            if(diagnostics!=null)CaptureOverlaps(lots,diagnostics);
            if(issues!=null)AuditGardens(lots,issues);
        }
        // Intersect final ownership triangles, only for spatially neighbouring lots.
        // Store the intersection under both owners so it survives either chunk unloading.
        static void CaptureOverlaps(List<GardenLot> lots,List<TownshipPayload.PlotDiagnostic> diagnostics){
            var loops=new Vector2[lots.Count][];
            var triangles=new int[lots.Count][];
            var lows=new Vector2[lots.Count];var highs=new Vector2[lots.Count];
            foreach(var lot in lots){
                var plan=Published(lot);
                var loop=loops[lot.id]=plan.HasValue?Array.ConvertAll(plan.Value.outline,lot.World):lot.core;
                triangles[lot.id]=TownshipPayload.DebugTriangles(loop);
                var lo=loop[0];var hi=lo;
                foreach(var point in loop){lo=Vector2.Min(lo,point);hi=Vector2.Max(hi,point);}
                lows[lot.id]=lo;highs[lot.id]=hi;
            }
            foreach(var lot in lots)foreach(var other in lot.neighbours){
                int i=lot.id,j=other.id;
                if(i>=j||highs[i].x<=lows[j].x||highs[j].x<=lows[i].x||
                    highs[i].y<=lows[j].y||highs[j].y<=lows[i].y)continue;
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
        // Single production switch. Boundary Lab previews always use SolveBoundaries.
        internal static readonly bool ExpandProductionGardens=false;
        static void ResetGardens(IList<Row> rows,List<TownshipPayload.PlotDiagnostic> diagnostics){
            for(int i=0;i<rows.Count;i++){
                var row=rows[i];
                row.gardens=null;row.garden=row.rearLink=0;
                row.rearFit=row.linkDirection=Vector2.zero;
                row.sideJoins=null;row.sharedRear=null;
                if(diagnostics==null)continue;
                int offset=row.gap;
                for(int m=0;m<row.count;m++){
                    var t=row.At(m);
                    var origin=row.origin+row.right*offset;
                    var across=row.right*Row.WidthOf(t);var back=row.Away*Row.DepthOf(t);
                    diagnostics.Add(new TownshipPayload.PlotDiagnostic{row=i,member=m,
                        original=new[]{origin,origin+across,origin+across+back,origin+back}});
                    offset+=Row.WidthOf(t);
                }
            }
        }

        Row partyPrevious;
        GardenRoads partyRoads;
        readonly Dictionary<Vector2Int,List<PartyLot>> partyBins=new Dictionary<Vector2Int,List<PartyLot>>();
        sealed class PartyLot {
            public GardenLot lot;
            public bool soft,trim;
            public UrbanSurfaceLibrary surfaces;
            public float left,right;
            public Vector2[] sideOutline,sideGap;
            public PartyLot(Row row,int member,int offset,int id){
                var t=row.At(member);
                lot=new GardenLot{row=row,member=member,offset=offset,id=id,w=Row.WidthOf(t),h=Row.DepthOf(t)};
                soft=t.rearGardenMask;
                left=right=lot.h+(soft?2:0);
                lot.core=Loop(lot.h,lot.h);
            }
            public Vector2[] Loop(float l,float r)=>new[]{lot.World(Vector2.zero),lot.World(new Vector2(lot.w,0)),
                lot.World(new Vector2(lot.w,r)),lot.World(new Vector2(0,l))};
            public Vector2[] Full=>Loop(lot.h+(soft?2:0),lot.h+(soft?2:0));
            public Vector2[] Final=>sideOutline??Loop(left,right);
            public IEnumerable<Vector2Int> Keys(){
                var poly=Full;var lo=poly[0];var hi=lo;
                foreach(var p in poly){lo=Vector2.Min(lo,p);hi=Vector2.Max(hi,p);}
                var a=Vector2Int.FloorToInt((lo-Vector2.one*1.01f)/Bin);
                var b=Vector2Int.FloorToInt((hi+Vector2.one*1.01f)/Bin);
                for(int y=a.y;y<=b.y;y++)for(int x=a.x;x<=b.x;x++)yield return new Vector2Int(x,y);
            }
            public float Rear(float x)=>Mathf.Lerp(left,right,x/lot.w);
            public Vector2Int NormalCell(Vector2Int p){
                var t=lot.row.At(lot.member);
                var q=UrbanSurfaceConnections.NormalCell(t,p.x,p.y);
                if(lot.row.pair&&((lot.member%2==1)^lot.row.firstMirrored))q.x=lot.w-1-q.x;
                return q;
            }
            public Border Edge(Vector2Int a,Vector2Int b,int source){
                var direction=a.x!=b.x?Vector2Int.up:Vector2Int.right;
                Vector2 tangent=(Vector2)(NormalCell(b+direction)-NormalCell(b))*.5f;
                a=NormalCell(a);b=NormalCell(b);
                var centre=((Vector2)a+b+Vector2.one)*.5f;
                return new Border(lot.World(centre-tangent),lot.World(centre+tangent),null,source);
            }
            // Fixed hardstanding, furniture, gates and internal fences are never
            // displaced to make a shared rear line possible.
            public bool Trimmable(){
                if(!soft)return false;
                var t=lot.row.At(lot.member);
                if(t.outdoorProps!=null&&t.outdoorProps.Exists(p=>p!=null&&p.placement==OutdoorProp.Placement.Fixed&&NormalCell(p.cell).y>=lot.h-1))return false;
                if(t.surfaceMask!=null&&t.surfaceMask.Exists(p=>p!=null&&p.surface&&NormalCell(new Vector2Int(p.x,p.y)).y>=lot.h&&
                    NormalCell(new Vector2Int(p.x,p.y)).x>=0&&NormalCell(new Vector2Int(p.x,p.y)).x<lot.w&&!(surfaces&&(p.surface==surfaces.grass||p.surface==surfaces.soil||surfaces.AllowsVegetation(p.surface)))&&!p.surface.allowVegetation))return false;
                int rear=0;
                if(t.boundaries!=null)foreach(var b in t.boundaries){
                    if(b==null)continue;
                    if(b.kind==BoundaryKind.Bollard){if(NormalCell(b.Start).y>=lot.h)return false;continue;}
                    for(int k=0;k<b.span;k++){
                        b.Cells(k,out var a,out var z);a=NormalCell(a);z=NormalCell(z);
                        if(Mathf.Max(a.y,z.y)<=lot.h)continue;
                        if(b.kind!=BoundaryKind.Fence)return false;
                        if(Mathf.Max(a.y,z.y)==lot.h+2&&a.x==z.x){rear++;continue;}
                        if(a.y==z.y&&(Mathf.Max(a.x,z.x)==0||Mathf.Max(a.x,z.x)==lot.w))continue;
                        return false;
                    }
                }
                return rear==lot.w;
            }
        }
        static bool PartyOverlap(Vector2[] a,Vector2[] b)=>!Separate(a,b)&&!Separate(b,a);
        static bool SharedRear(PartyLot a,PartyLot b,out float al,out float ar,out float bl,out float br){
            al=ar=bl=br=0;
            if(!a.Trimmable()||!b.Trimmable()||a.trim||b.trim||Vector2.Angle(a.lot.row.right,-b.lot.row.right)>.05f)return false;
            var aa=a.lot.World(new Vector2(0,a.lot.h+2));var ab=a.lot.World(new Vector2(a.lot.w,a.lot.h+2));
            var ba=b.lot.World(new Vector2(b.lot.w,b.lot.h+2));var bb=b.lot.World(new Vector2(0,b.lot.h+2));
            // Full-width aligned opposing strips admit a single continuous line.
            // Staggered and incompatible strips are left apart during packing.
            if(Mathf.Abs(Vector2.Dot(aa-ba,a.lot.row.right))>.002f||Mathf.Abs(Vector2.Dot(ab-bb,a.lot.row.right))>.002f)return false;
            var l=(aa+ba)*.5f;var r=(ab+bb)*.5f;
            al=a.lot.Local(l).y;ar=a.lot.Local(r).y;bl=b.lot.Local(r).y;br=b.lot.Local(l).y;
            return al>=a.lot.h&&ar>=a.lot.h&&bl>=b.lot.h&&br>=b.lot.h&&
                al<=a.lot.h+2&&ar<=a.lot.h+2&&bl<=b.lot.h+2&&br<=b.lot.h+2;
        }
        static List<PartyLot> PartyMembers(Row row,int id){
            var result=new List<PartyLot>();int x=row.gap;
            for(int j=0;j<row.count;j++){var p=new PartyLot(row,j,x,id+j);result.Add(p);x+=p.lot.w;}
            return result;
        }
        static IEnumerable<PartyLot> Nearby(PartyLot p,Dictionary<Vector2Int,List<PartyLot>> bins){
            var seen=new HashSet<PartyLot>();
            foreach(var key in p.Keys())if(bins.TryGetValue(key,out var bucket))
                foreach(var other in bucket)if(seen.Add(other))yield return other;
        }
        static void Index(PartyLot p,Dictionary<Vector2Int,List<PartyLot>> bins){
            foreach(var key in p.Keys()){
                if(!bins.TryGetValue(key,out var bucket))bins[key]=bucket=new List<PartyLot>();
                bucket.Add(p);
            }
        }
        bool AcceptPartyPlots(Row row){
            var members=PartyMembers(row,0);
            foreach(var p in members)p.surfaces=manifest.settings.surfaces;
            var pending=new List<(PartyLot a,PartyLot b,float al,float ar,float bl,float br)>();
            var claimed=new HashSet<PartyLot>();
            foreach(var p in members){
                if(p.soft){
                    var full=new Plot{centre=p.lot.World(new Vector2(p.lot.w*.5f,(p.lot.h+2)*.5f)),
                        frontage=p.lot.w,depth=p.lot.h+2,along=row.right,route=row.route,use=Use.Housing};
                    if(!Stamp(full,false))return false;
                    partyRoads??=BoundaryRoads(roads,r);
                    foreach(var road in partyRoads.Obstacles(p.Full))
                        if(PartyOverlap(p.Full,road))return false;
                }
                foreach(var other in Nearby(p,partyBins)){
                    if(!p.soft&&!other.soft)continue;
                    if(!PartyOverlap(p.Full,other.Full))continue;
                    if(PartyOverlap(p.Full,other.lot.core)||PartyOverlap(other.Full,p.lot.core))return false;
                    if(claimed.Contains(p)||claimed.Contains(other)||!SharedRear(p,other,out float al,out float ar,out float bl,out float br))return false;
                    claimed.Add(p);claimed.Add(other);pending.Add((p,other,al,ar,bl,br));
                }
            }
            foreach(var c in pending){c.a.trim=c.b.trim=true;c.a.left=c.al;c.a.right=c.ar;c.b.left=c.bl;c.b.right=c.br;}
            foreach(var p in members)Index(p,partyBins);
            return true;
        }

        // A side merge owns only the sliver between two authored fence runs.
        // In the street-facing frame the right plot is always the anchor.
        sealed class PartySideRun {
            public readonly List<Border> edges=new List<Border>();
            public Vector2 start,end;
            public int front=-1,rear=-1;
        }
        static IEnumerable<(Border edge,BoundaryKind kind)> PartyEdges(PartyLot p){
            var t=p.lot.row.At(p.lot.member);
            if(t.boundaries==null)yield break;
            for(int i=0;i<t.boundaries.Count;i++){
                var panel=t.boundaries[i];
                if(panel==null||!panel.Model||panel.kind==BoundaryKind.Bollard)continue;
                for(int k=0;k<panel.span;k++){
                    panel.Cells(k,out var a,out var b);
                    yield return (p.Edge(a,b,i),panel.kind);
                }
            }
        }
        static PartySideRun SideRun(PartyLot p,bool right){
            var lot=p.lot;float x=right?lot.w:0;
            var run=new PartySideRun();
            var edges=new List<(Border edge,BoundaryKind kind)>(PartyEdges(p));
            foreach(var item in edges){
                var a=lot.Local(item.edge.a);var b=lot.Local(item.edge.b);
                if(Mathf.Abs(a.x-x)>.002f||Mathf.Abs(b.x-x)>.002f)continue;
                // Gates and other fixed boundaries are never relocated.
                if(item.kind!=BoundaryKind.Fence)return null;
                if(a.y>b.y)run.edges.Add(new Border(item.edge.b,item.edge.a,null,item.edge.source));
                else run.edges.Add(item.edge);
            }
            if(run.edges.Count==0)return null;
            run.edges.Sort((a,b)=>lot.Local(a.a).y.CompareTo(lot.Local(b.a).y));
            run.start=run.edges[0].a;run.end=run.edges[run.edges.Count-1].b;
            for(int i=1;i<run.edges.Count;i++)
                if(!SamePoint(run.edges[i-1].b,run.edges[i].a))return null;
            if(lot.Local(run.start).y<-.002f||lot.Local(run.end).y>p.Rear(x)+.002f)return null;
            foreach(var item in edges){
                var e=item.edge;
                bool front=SamePoint(e.a,run.start)||SamePoint(e.b,run.start);
                bool rear=SamePoint(e.a,run.end)||SamePoint(e.b,run.end);
                if(!front&&!rear)continue;
                if(item.kind!=BoundaryKind.Fence)return null;
                var other=lot.Local(SamePoint(e.a,front?run.start:run.end)?e.b:e.a);
                if(right?other.x<x-.002f:other.x>x+.002f){
                    if(front)run.front=e.source;
                    if(rear)run.rear=e.source;
                }
            }
            return run;
        }
        static bool Housing(PartyLot p){
            var c=p.lot.row.At(p.lot.member).category;
            return c!=BuildingCategory.Shop&&c!=BuildingCategory.Industrial&&c!=BuildingCategory.Other;
        }
        static bool TrySideMerge(PartyLot left,PartyLot right,PartySideRun moving,PartySideRun anchor,
            List<PartyLot> neighbours,GardenRoads roads,Func<Vector2,bool> landSafe){
            if(left.trim||right.trim||moving==null||anchor==null)return false;
            var lot=left.lot;
            var a=lot.Local(moving.start);var b=lot.Local(moving.end);
            var c=lot.Local(anchor.start);var d=lot.Local(anchor.end);
            if(Vector2.Distance(a,c)>1.001f||Vector2.Distance(b,d)>1.001f||
                c.x<a.x-.002f||d.x<b.x-.002f||d.y<=c.y)return false;
            if(SamePoint(moving.start,anchor.start)&&SamePoint(moving.end,anchor.end))return true;
            // Never pull a wall or leave a disconnected return in the garden.
            if(lot.wallEdges.Exists(e=>moving.edges.Exists(f=>TouchesEdge(new[]{e.a,e.b},f))))return false;
            if((moving.front<0&&a.y>.002f)||moving.rear<0)return false;
            var gap=new[]{moving.start,anchor.start,anchor.end,moving.end};
            if(Area2(gap)<=.002f)return false;
            // The sliver is convex; it must not steal even soft garden land.
            foreach(var other in neighbours){
                if(other==left)continue;
                if(PartyOverlap(gap,other.Full)||other.sideGap!=null&&PartyOverlap(gap,other.sideGap))return false;
            }
            if(roads!=null)foreach(var road in roads.Obstacles(gap))
                if(PartyOverlap(gap,road))return false;
            if(landSafe!=null){
                int steps=Mathf.Max(1,Mathf.CeilToInt(Vector2.Distance(a,b)*4));
                for(int i=0;i<=steps;i++){
                    float t=(float)i/steps;
                    var inner=Vector2.Lerp(moving.start,moving.end,t);
                    var outer=Vector2.Lerp(anchor.start,anchor.end,t);
                    for(int j=0;j<=4;j++)if(!landSafe(Vector2.Lerp(inner,outer,j*.25f)))return false;
                }
            }
            // Keep the entire protected rectangle and attach the narrow strip
            // at the actual side-run endpoints. No rear-line displacement.
            var outline=new List<Vector2>();
            void Add(Vector2 point){if(outline.Count==0||!SamePoint(outline[outline.Count-1],point))outline.Add(point);}
            Add(lot.World(Vector2.zero));Add(lot.World(new Vector2(lot.w,0)));
            Add(moving.start);Add(anchor.start);Add(anchor.end);Add(moving.end);
            Add(lot.World(new Vector2(lot.w,left.right)));Add(lot.World(new Vector2(0,left.left)));
            if(!Simple(new List<Border>(Edges(outline.ToArray()))))return false;
            left.sideGap=gap;left.sideOutline=outline.ToArray();
            return true;
        }
        // Reuse the baked Garden payload and its existing mesh/nav/post consumers.
        // Every replacement edge is local to its member; matching world edges
        // are split at wall ends and attributed to one deterministic owner.
        internal static void ResolvePartyGardens(IList<Row> rows,List<TownshipPayload.PlotDiagnostic> diagnostics=null,UrbanSurfaceLibrary surfaces=null,
            GardenRoads roads=null,Func<Vector2,bool> landSafe=null){
            ResetGardens(rows,diagnostics);
            var bins=new Dictionary<Vector2Int,List<PartyLot>>();
            var lots=new List<PartyLot>();
            foreach(var row in rows)foreach(var p in PartyMembers(row,lots.Count)){p.surfaces=surfaces;lots.Add(p);Index(p,bins);}
            foreach(var p in lots)foreach(var other in Nearby(p,bins)){
                if(other.lot.id>=p.lot.id)continue;
                p.lot.neighbours.Add(other.lot);other.lot.neighbours.Add(p.lot);
                if(!PartyOverlap(p.Full,other.Full))continue;
                if(PartyOverlap(p.Full,other.lot.core)||PartyOverlap(other.Full,p.lot.core)||
                    !SharedRear(p,other,out float al,out float ar,out float bl,out float br)){
                    // An old layout may have been authored before opting in.
                    // Do not claim overlapping land. Require a fresh placement pass.
                    if(p.soft||other.soft)throw new InvalidOperationException("Rear garden masks conflict with an existing plot. Rebuild the building mockup.");
                    continue;
                }
                p.trim=other.trim=true;p.left=al;p.right=ar;other.left=bl;other.right=br;
            }
            foreach(var p in lots){
                var lot=p.lot;var t=lot.row.At(lot.member);
                var meta=t.visualPrefab?t.visualPrefab.GetComponent<WorkshopBuilding>():null;
                if(meta&&meta.storeys!=null&&meta.storeys.Length>0&&meta.storeys[0]?.walls!=null)
                    foreach(var wall in meta.storeys[0].walls)if(wall!=null){
                        var a=wall.Start;lot.wallEdges.Add(p.Edge(a,a-(wall.vertical?Vector2Int.right:Vector2Int.up),-1));
                    }
            }
            var movingRuns=new Dictionary<PartyLot,PartySideRun>();
            var anchorRuns=new Dictionary<PartyLot,PartySideRun>();
            var extensions=new Dictionary<PartyLot,List<Border>>();
            foreach(var p in lots){
                if(!Housing(p))continue;
                var moving=SideRun(p,true);
                if(moving==null)continue;
                var near=new List<PartyLot>(Nearby(p,bins));
                // Stable order, independent of dictionary/bin enumeration.
                near.Sort((a,b)=>a.lot.id.CompareTo(b.lot.id));
                foreach(var other in near){
                    if(other==p||anchorRuns.ContainsKey(other)||!Housing(other)||
                        p.lot.row.route!=other.lot.row.route||Vector2.Angle(p.lot.row.right,other.lot.row.right)>5f)continue;
                    if(Vector2.Dot(other.lot.World(new Vector2(other.lot.w*.5f,0))-
                        p.lot.World(new Vector2(p.lot.w*.5f,0)),p.lot.row.right)<=0)continue;
                    var anchor=SideRun(other,false);
                    if(!TrySideMerge(p,other,moving,anchor,near,roads,landSafe))continue;
                    movingRuns.Add(p,moving);anchorRuns.Add(other,anchor);
                    var joins=extensions[p]=new List<Border>();
                    if(moving.front>=0&&!SamePoint(moving.start,anchor.start))
                        joins.Add(new Border(moving.start,anchor.start,null,moving.front));
                    if(moving.rear>=0&&!SamePoint(moving.end,anchor.end))
                        joins.Add(new Border(moving.end,anchor.end,null,moving.rear));
                    break;
                }
            }
            foreach(var p in lots)p.lot.perimeter.AddRange(Edges(p.Final));
            var replacements=new Dictionary<GardenLot,List<Border>>();
            var removals=new Dictionary<GardenLot,List<Vector4>>();
            foreach(var p in lots){
                var lot=p.lot;var t=lot.row.At(lot.member);
                var replace=replacements[lot]=new List<Border>();
                var cuts=removals[lot]=new List<Vector4>();
                if(t.boundaries!=null)for(int i=0;i<t.boundaries.Count;i++){
                    var panel=t.boundaries[i];if(panel==null||panel.kind==BoundaryKind.Bollard||!panel.Model)continue;
                    for(int k=0;k<panel.span;k++){
                        panel.Cells(k,out var a,out var b);
                        var edge=p.Edge(a,b,i);
                        var u=lot.Local(edge.a);var v=lot.Local(edge.b);
                        bool side=Mathf.Abs(u.x-v.x)<.002f&&(Mathf.Abs(u.x)<.002f||Mathf.Abs(u.x-lot.w)<.002f);
                        bool rear=p.soft&&Mathf.Abs(u.y-lot.h-2)<.002f&&Mathf.Abs(v.y-lot.h-2)<.002f;
                        bool InRun(PartySideRun run)=>run.edges.Exists(e=>Covers(e,edge.a)&&Covers(e,edge.b));
                        if(movingRuns.TryGetValue(p,out var moving)&&InRun(moving)){
                            cuts.Add(new Vector4(u.x,u.y,v.x,v.y));
                            continue; // the right-hand anchor supplies the shared run
                        }
                        bool anchored=anchorRuns.TryGetValue(p,out var anchor)&&InRun(anchor);
                        bool shared=side&&lot.neighbours.Exists(other=>other.perimeter.Exists(b=>
                            Mathf.Abs(Cross2((edge.b-edge.a).normalized,(b.b-b.a).normalized))<Eps&&
                            (Covers(b,edge.a)||Covers(b,edge.b)||Covers(edge,b.a)||Covers(edge,b.b))));
                        if(panel.kind!=BoundaryKind.Fence||!(anchored||shared||p.trim&&(side||rear))){
                            lot.fixedEdges.Add(edge);continue;
                        }
                        cuts.Add(new Vector4(u.x,u.y,v.x,v.y));
                        if(p.trim){u.y=Mathf.Min(u.y,p.Rear(u.x));v.y=Mathf.Min(v.y,p.Rear(v.x));}
                        if(HasGardenLineLength(u,v))replace.Add(new Border(lot.World(u),lot.World(v),null,i));
                    }
                }
            }
            foreach(var p in lots){
                var lot=p.lot;var t=lot.row.At(lot.member);
                var candidates=replacements[lot];var cuts=removals[lot];
                var blockers=new List<Border>(lot.wallEdges);blockers.AddRange(lot.fixedEdges);
                foreach(var other in lot.neighbours){
                    blockers.AddRange(other.wallEdges);blockers.AddRange(other.fixedEdges);
                    if(other.id<lot.id)blockers.AddRange(replacements[other]);
                }
                if(extensions.TryGetValue(p,out var joins))candidates.AddRange(joins);
                var lines=new List<TownshipPayload.GardenLine>();
                foreach(var edge in candidates)foreach(var part in Split(edge,blockers)){
                    if(blockers.Exists(b=>Covers(b,part.a)&&Covers(b,part.b)))continue;
                    AppendLine(lines,t,lot.Local(part.a),lot.Local(part.b),part.source);
                }
                if(p.soft||cuts.Count>0){
                    var plans=new List<TownshipPayload.Garden>(lot.row.gardens??Array.Empty<TownshipPayload.Garden>());
                    plans.Add(new TownshipPayload.Garden{member=lot.member,offset=lot.offset,
                        outline=Array.ConvertAll(p.Final,lot.Local),removed=cuts.ToArray(),lines=lines.ToArray()});
                    lot.row.gardens=plans.ToArray();
                }
                if(diagnostics!=null){
                    var d=diagnostics[lot.id];
                    if(p.soft)d.proposed.Add(new TownshipPayload.DebugLoop{points=p.Full});
                    d.expanded.Add(new TownshipPayload.DebugLoop{points=p.Final});
                }
            }
            PlanPosts(lots.ConvertAll(p=>p.lot));
            if(diagnostics!=null)CaptureOverlaps(lots.ConvertAll(p=>p.lot),diagnostics);
        }

        internal static List<LabPlot> PreviewPartyGardens(IList<Row> rows){
            var result=new List<LabPlot>();
            for(int i=0;i<rows.Count;i++)foreach(var p in PartyMembers(rows[i],0)){
                var lot=p.lot;var plan=Published(lot);
                var preview=new LabPlot{row=i,member=lot.member,original=lot.core,depth=p.Full,
                    final=plan.HasValue?Array.ConvertAll(plan.Value.outline,lot.World):lot.core};
                if(plan.HasValue)foreach(var line in plan.Value.lines)
                    preview.fences.Add((lot.World(line.a),lot.World(line.b),FenceGroup.Rear));
                result.Add(preview);
            }
            return result;
        }
        void PlanGardens(bool captureDiagnostics){
            var diagnostics=captureDiagnostics?new List<TownshipPayload.PlotDiagnostic>():null;
            if(string.IsNullOrEmpty(manifest.boundarySettings))manifest.boundarySettings=JsonUtility.ToJson(manifest.BoundaryConfig());
            manifest.authoredGardens=!ExpandProductionGardens;
            manifest.partyFenceVersion=2;
            if(manifest.authoredGardens)ResolvePartyGardens(placed,diagnostics,manifest.settings.surfaces,BoundaryRoads(roads,r),
                point=>point.x>=0&&point.y>=0&&point.x<=Size&&point.y<=Size&&(!river.Active||river.Clearance(point)>.25f));
            else ResolveGardens(placed,BoundaryRoads(roads,r),Size,r.plotBuffer,diagnostics:diagnostics,
                config:manifest.BoundaryConfig());
            manifest.plotDiagnostics=diagnostics?.ToArray();
            for(int i=0;i<placed.Count;i++){
                var row=placed[i];
                row.outdoorProps=TownshipGardenDressing.Resolve(row,r.seed,i);
                ReserveGarden(row);
            }
        }

        // Bake tree choices from the same metre mask as the frontage pass.
        // Copy only the compact placements into the manifest.
        UrbanDecorationLibrary.TreeVariant[] variants;
        readonly HashSet<Vector2Int> treeCells=new HashSet<Vector2Int>();
        readonly HashSet<Vector2Int> woodlandCells=new HashSet<Vector2Int>();
        bool[] industrialBuffer;
        void SelectTrees()
        {
            woodlandCells.Clear();
            if(manifest.plan.localEstates&&manifest.plan.woodland!=null)
                foreach(var p in manifest.plan.woodland)
                    woodlandCells.Add(new Vector2Int(Mathf.FloorToInt(p.x),Mathf.FloorToInt(p.y)));
            treeCells.Clear();
            industrialBuffer=null;
            if(manifest.settings.trees)foreach(var row in manifest.rows){
                if(!TownshipConstruction.HasIndustry(row))continue;
                industrialBuffer??=new bool[Size*Size];
                TownshipConstruction.IndustrialVegetationBuffer(industrialBuffer,Size,Vector2.zero,row);
            }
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
                return (uint)x<Size && (uint)y<Size && !occupied[y*Size+x];
            }
            double total=0;
            foreach(var v in variants)if(v!=null&&v.prefab&&v.weight>0)total+=v.weight;
            if(total<=0)return;
            var random=new System.Random(unchecked(r.seed*16777619^(i%Across)*73856093^(i/Across)*19349663^19319));
            int n=ChunkSize,clear=Mathf.Clamp(cfg.treeClearance,0,20);
            // V3.1 woodland samples reserve ground contact rather than a
            // full canopy. Keep spacing adjustable, with overlapping crowns.
            bool denseWoodland=manifest.plan.localEstates&&manifest.plan.layoutInputs!=null&&
                manifest.plan.layoutInputs.StartsWith("TownshipV3|V3.1|",StringComparison.Ordinal);
            float spacing=Mathf.Clamp(cfg.treeSpacing*(denseWoodland ? .65f : 1f),1,ChunkSize);
            for(int y=0;y<n;y++)for(int x=0;x<n;x++){
                var cell=new Vector2Int(x,y);
                if(!Eligible(cell)||(industrialBuffer!=null&&industrialBuffer[(oy+y)*Size+ox+x]))continue;
                bool green=manifest.plan.At((ox+x)/TownshipPlan.Metres,(oy+y)/TownshipPlan.Metres)==TownshipPlan.Use.Green;
                float chance=manifest.settings.overallTreeDensity*(green?manifest.settings.greenZoneDensity:manifest.settings.greenbeltDensity);
                if(manifest.plan.localEstates){
                    // Each approved woodland sample reserves a viable trunk location. Avoid
                    // applying the sparse world probability a second time.
                    if(!woodlandCells.Contains(new Vector2Int(ox+x,oy+y)))continue;
                    chance=Mathf.Clamp01(chance/.0015f);
                }
                float cluster=manifest.settings.treeClustering;
                if(cluster>0){
                    float length=Mathf.Max(6,manifest.settings.groveSize);
                    float noise=Mathf.PerlinNoise((ox+x)/length+(r.seed&1023),(oy+y)/length+((r.seed>>10)&1023));
                    chance*=Mathf.Lerp(1,Mathf.SmoothStep(0,2.6f,Mathf.InverseLerp(.34f,.68f,noise)),cluster);
                }
                if(random.NextDouble()>=chance)continue;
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
                PlanLamps();
            }
        }

        // Explicit boundary rebuild: use precisely the saved placement list,
        // not another packing pass. Only dependent chunk indices are rebuilt.
        public void RebuildBoundaries(TownshipBake bake,bool captureDiagnostics){
            manifest=bake;
            roads.AddRange(bake.plan.routes);
            districts.AddRange(bake.plan.districts);
            placed.AddRange(bake.rows);
            bake.lampCount=0;
            ReserveRoads();
            PlanGardens(captureDiagnostics);
            BuildBoundarySlices(bake);
        }
        void BuildBoundarySlices(TownshipBake bake){
            bake.slices=new Slice[Total];
            for(int i=0;i<Total;i++)
            {
                var slice=bake.slices[i]=new Slice();
                var origin=bake.Origin(i);
                var area=new Rect(origin.x-40,origin.y-40,ChunkSize+80,ChunkSize+80);
                for(int j=0;j<roads.Count;j++)
                    if (Array.Exists(roads[j].points,p=>area.Contains(p))) slice.routes.Add(j);
            }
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
        }

        internal void ImportEstates(TownshipPlan plan,List<Route> paths,List<Plot> lots,List<District> zones)
        {
            roads.AddRange(paths);plots.AddRange(lots);districts.AddRange(zones);
            plan.river=river;
            ReserveRoads();
            foreach(var lot in plots){
                var normal=Normal(lot.along);
                int extent=Mathf.CeilToInt((lot.frontage+lot.depth)*.5f);
                for(int y=Math.Max(0,(int)lot.centre.y-extent);y<Size&&y<=lot.centre.y+extent;y++)
                for(int x=Math.Max(0,(int)lot.centre.x-extent);x<Size&&x<=lot.centre.x+extent;x++){
                    var delta=new Vector2(x+.5f,y+.5f)-lot.centre;
                    if(Mathf.Abs(Vector2.Dot(delta,lot.along))<lot.frontage*.5f&&
                       Mathf.Abs(Vector2.Dot(delta,normal))<lot.depth*.5f)Paint(x,y,lot.use);
                }
            }
            Export(plan);
        }

        // One atomic V3.2 unit becomes one production row, including mixed terraces.
        void ResolveEstateRows(TownshipBake bake,bool diagnostics)
        {
            var plan=bake.plan;
            bake.rejectedTemplates=plan.estateRejected;
            bake.unfilled=plan.estateUnfilled;
            var members=plan.placements;
            if(members==null||members.Length!=plan.plots.Length||members.Length==0)
                throw new InvalidOperationException("No resolved Local Estates placements. Check published groups and refresh Estates.");
            for(int i=0;i<members.Length;){
                var p=members[i];var lot=plan.plots[i];
                int end=i+1;
                while(end<members.Length&&members[end].unit==p.unit)end++;
                int span=p.gap*2,depth=0;
                var assets=new BuildingTemplate[end-i];
                for(int j=i;j<end;j++){
                    var asset=assets[j-i]=members[j].asset;
                    var d=Read(asset);
                    if(d==null||d.w!=plan.plots[j].frontage||d.h!=plan.plots[j].depth||
                        d.zone!=plan.plots[j].use||bake.settings.WeightOf(asset)<=0||d.h>bake.settings.depth)
                        throw new InvalidOperationException("Published template changed. Refresh the estate layout.");
                    span+=d.w;depth=Math.Max(depth,d.h);
                }
                var away=Normal(lot.along);
                var origin=lot.centre-lot.along*(lot.frontage*.5f+p.gap)-away*(lot.depth*.5f);
                var row=new Row{origin=origin,right=lot.along,span=span,depth=depth,width=(int)lot.frontage,
                    route=lot.route,template=p.asset,count=end-i,gap=p.gap,pair=p.pair,firstMirrored=p.mirror,
                    members=p.asset.TerracedPlacement?assets:null,apron=new float[span+1],
                    owner=bake.Owner(origin+(lot.along*span+away*depth)*.5f)};
                float verge=p.offset-Asphalt(r,roads[lot.route].use)*.5f-r.pavement;
                for(int x=0;x<=span;x++)row.apron[x]=Mathf.Max(.2f,verge+.4f);
                placed.Add(row);i=end;
            }
            bake.rows=placed.ToArray();
            ReserveRoads();
            PlanGardens(diagnostics);
            BuildBoundarySlices(bake);
        }

        public void Resolve(TownshipBake bake,bool buildDetails=true,bool captureDiagnostics=false)
        {
            manifest=bake;
            bake.slices=new Slice[Total];
            roads.AddRange(bake.plan.routes);
            districts.AddRange(bake.plan.districts);
            if(bake.plan.localEstates){
                ResolveEstateRows(bake,captureDiagnostics);
                if(buildDetails){Refresh(bake,3);Refresh(bake,4);}
                return;
            }
            foreach(var t in bake.settings.catalogue)
            {
                var d=Read(t);
                if (d==null || d.h>bake.settings.depth) bake.rejectedTemplates++;
                else if ((d.weight=bake.settings.WeightOf(t))>0) library.Add(d);
            }
            if (library.Count==0) throw new InvalidOperationException("No eligible Workshop templates. Import the profile or refresh published templates and check maximum depth.");
            var groups=WorkshopGroups.Load();
            ReserveRoads();
            for(int i=0;i<roads.Count;i++)
            {
                var street=new Street(roads[i].points);
                var style=groups?groups.Choose(unchecked(r.seed*486187739+i*7919),
                    g=>library.Exists(d=>d.zone==Use.Housing&&g.Includes(d.asset)&&
                        d.w*d.min+2*d.gap<=street.Length-4)):null;
                Pack(i,1,street,style); Pack(i,-1,street,style);
            }
            bake.rows=placed.ToArray();
            PlanGardens(captureDiagnostics);
            BuildBoundarySlices(bake);
            Export(bake.plan);
            if(buildDetails)
            {
                Refresh(bake,3);
                Refresh(bake,4);
            }
        }
    }
}
