using System;
using System.Collections.Generic;
using UnityEditor;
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
        // Isolated preview planner. CrossRiver operates in Township's positive map coordinates.
        internal TownshipRiver PreviewBanks=>river;
        internal bool PreviewSpan(List<Vector2> line,Use kind,out Route bridge)
        {
            bridge=new Route{use=kind};
            return CrossRiver(line,kind,bridge);
        }

        // Read-only catalogue projection for Local Estates. The production reader owns
        // frontage normalization and the party/terrace compatibility rules.
        internal sealed class EstatePattern
        {
            internal BuildingTemplate asset;
            internal WorkshopGroups.Group group;
            internal Use use;
            internal int width,core,depth,min,gap,weight,maximum;
            internal bool pair,mirror;
            internal string edge;
            internal RectInt[] footprint;
        }

        internal static List<EstatePattern> EstatePatterns(Options options, bool includeAssigned, List<string> audit,string[] slots=null)
        {
            var db=WorkshopGroups.Load();
            var result=new List<EstatePattern>();
            var active=options?.catalogue??Array.Empty<BuildingTemplate>();
            var ids=AssetDatabase.FindAssets("t:BuildingTemplate",new[]{"Assets"});
            Array.Sort(ids,StringComparer.Ordinal);
            var discovered=Array.ConvertAll(ids,id=>AssetDatabase.LoadAssetAtPath<BuildingTemplate>(AssetDatabase.GUIDToAssetPath(id)));
            var assets=new List<BuildingTemplate>(active);
            foreach(var asset in discovered)if(asset&&!assets.Contains(asset))assets.Add(asset);
            slots??=new[]{"Interwar","1980s Semi","Detached","Terraced"};
            bool ResidentialGroup(WorkshopGroups.Group g)=>g!=null&&Array.Exists(slots,
                n=>string.Equals(n,g.title.Trim(),StringComparison.OrdinalIgnoreCase));
            string Eligibility(BuildingTemplate asset){
                if(!asset)return "missing template";
                if(!asset.visualPrefab)return "no published prefab";
                if(!UrbanBuildingVisuals.ValidPrefab(asset))return "published prefab failed metadata, plot or entrance validation";
                if(!DesignerPlotPacker.TownshipGeometryValid(asset))return "template failed spawnability validation";
                var d=Read(asset);
                if(d==null)return "incompatible party/terrace or unique-per-chunk settings";
                int weight=options==null?asset.placementWeight:options.WeightOf(asset);
                if(weight<=0)return $"effective weight {weight} (authored {asset.placementWeight})";
                if(d.w<=0||d.h<=0)return "invalid plot dimensions";
                if(options!=null&&d.h>options.depth)return $"plot depth {d.h} m exceeds Township limit {options.depth} m";
                if(active.Length>0&&Array.IndexOf(active,asset)<0&&!includeAssigned)return "outside active catalogue";
                return null;
            }
            foreach(var slot in slots)
                if(db&&!db.groups.Exists(g=>g!=null&&string.Equals(g.title.Trim(),slot,StringComparison.OrdinalIgnoreCase)))
                    audit.Add($"No Workshop group named {slot}. Check the selected group against the published prefab assignment.");
            if(!db)audit.Add("Workshop group asset not found.");
            else foreach(var g in db.groups){
                if(!ResidentialGroup(g))continue;
                audit.Add($"{g.title}: group weight {g.weight}, {g.members.Count} assigned prefabs");
                foreach(var member in g.members){
                    if(!member){audit.Add("  Missing prefab reference");continue;}
                    var matches=assets.FindAll(t=>t&&t.visualPrefab==member);
                    if(matches.Count==0)audit.Add($"  {member.name}: no matching published BuildingTemplate");
                    foreach(var t in matches){
                        var reason=Eligibility(t);var d=Read(t);
                        if(g.weight<=0)reason="group weight is zero";
                        else if(d!=null&&d.zone!=Use.Housing)reason="not residential";
                        string detail=d==null?"":$"; {d.w}×{d.h} m, unit {d.min}, weight {(options==null?t.placementWeight:options.WeightOf(t))}";
                        audit.Add($"  {t.name}: {reason??"eligible"}{detail}"+(active.Length>0&&Array.IndexOf(active,t)<0?" (outside active catalogue)":""));
                    }
                }
            }
            var seen=new HashSet<BuildingTemplate>();
            foreach(var asset in assets){
                if(!asset||!seen.Add(asset))continue;
                var reason=Eligibility(asset);
                var d=Read(asset);
                if(asset.category==BuildingCategory.Shop||asset.category==BuildingCategory.Industrial)
                    audit.Add($"{asset.name} ({asset.category}): {reason??"eligible"}"+(d==null?"":$"; {d.w}×{d.h} m, unit {d.min}"));
                if(reason!=null){
                    if(asset.category!=BuildingCategory.Shop&&asset.category!=BuildingCategory.Industrial)
                        audit.Add($"{asset.name} · {AssetDatabase.GetAssetPath(asset)} · {reason}");
                    continue;
                }
                int weight=options==null?asset.placementWeight:options.WeightOf(asset);
                // Merge consecutive authored structural floor cells into a compact
                // footprint for the schematic preview. Never instantiate or edit a prefab.
                var cells=new HashSet<Vector2Int>();
                var meta=asset.visualPrefab.GetComponent<WorkshopBuilding>();
                if(meta&&meta.storeys!=null)foreach(var storey in meta.storeys){
                    if(storey?.floors==null)continue;
                    foreach(var floor in storey.floors)if(floor!=null){
                        var q=d.Norm(new Vector2Int(floor.x,floor.y));
                        if(q.x>=0&&q.x<d.w&&q.y>=0&&q.y<d.h)cells.Add(q);
                    }
                }
                var footprint=new List<RectInt>();
                for(int y=0;y<d.h;y++)for(int x=0;x<d.w;){
                    if(!cells.Contains(new Vector2Int(x,y))){x++;continue;}
                    int end=x+1;while(end<d.w&&cells.Contains(new Vector2Int(end,y)))end++;
                    int index=footprint.FindIndex(r=>r.x==x&&r.width==end-x&&r.yMax==y);
                    if(index<0)footprint.Add(new RectInt(x,y,end-x,1));
                    else{var r=footprint[index];r.height++;footprint[index]=r;}
                    x=end;
                }
                var pattern=new EstatePattern{asset=asset,use=d.zone,width=d.w,core=d.h,footprint=footprint.ToArray(),
                    depth=d.h+(asset.rearGardenMask?2:0),min=d.min,gap=d.gap,weight=weight,
                    maximum=options?.weights?.Find(w=>w.template==asset)?.maximum??0,
                    pair=d.pair,mirror=d.mirror,edge=d.edge};
                if(d.zone!=Use.Housing){result.Add(pattern);continue;}
                var assigned=new List<string>();
                if(db)foreach(var g in db.groups)if(g!=null&&g.Includes(asset))
                    assigned.Add(g.title+" (weight "+g.weight+(ResidentialGroup(g)?"":", unselected")+")");
                audit.Add($"{asset.name} · {AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(asset))} · prefab {asset.visualPrefab.name} ({AssetDatabase.GetAssetPath(asset.visualPrefab)}) · {d.w}×{d.h} m · authored {asset.placementWeight}, effective {weight}, limit {pattern.maximum} · "+
                    (assigned.Count==0?"no group contains this published prefab":string.Join(", ",assigned)));
                if(!db)continue;
                foreach(var group in db.groups){
                    if(group==null||group.weight<=0||!group.Includes(asset))continue;
                    string name=group.title.Trim();
                    if(!ResidentialGroup(group))continue;
                    result.Add(new EstatePattern{asset=asset,group=group,use=d.zone,width=d.w,core=d.h,depth=pattern.depth,
                        min=d.min,gap=d.gap,weight=weight,maximum=pattern.maximum,pair=d.pair,mirror=d.mirror,edge=d.edge,footprint=pattern.footprint});
                }
            }
            return result;
        }

    }

    internal sealed partial class TownshipPanel
    {
        // World-space clearance for independently rotated grids and the freeform roads.
        readonly struct EstateBox
        {
            internal readonly Vector2 p,u,v;
            internal readonly float x,y;
            internal EstateBox(Vector2 centre,Vector2 along,float halfWidth,float halfDepth){
                p=centre;u=along;v=new Vector2(-u.y,u.x);x=halfWidth;y=halfDepth;
            }
            internal float Span(Vector2 dir)=>Mathf.Abs(Vector2.Dot(dir,u))*x+Mathf.Abs(Vector2.Dot(dir,v))*y;
            bool Clear(EstateBox b,Vector2 dir,float size,float epsilon)=>Mathf.Abs(Vector2.Dot(p-b.p,dir))>=size+b.Span(dir)-epsilon;
            internal bool Contains(Vector2 point)=>Mathf.Abs(Vector2.Dot(point-p,u))<=x&&Mathf.Abs(Vector2.Dot(point-p,v))<=y;
            internal bool Hits(EstateBox b,float epsilon=.0001f)=>!Clear(b,u,x,epsilon)&&!Clear(b,v,y,epsilon)&&!b.Clear(this,b.u,b.x,epsilon)&&!b.Clear(this,b.v,b.y,epsilon);
        }

        sealed class EstateSpace
        {
            readonly Dictionary<Vector2Int,List<EstateBox>> cells=new();
            readonly float epsilon;
            internal EstateSpace(float epsilon=.0001f){this.epsilon=epsilon;}
            internal readonly List<EstateBox> all=new();
            internal bool Check(EstateBox b,bool insert=false,Predicate<EstateBox> filter=null){
                float dx=b.Span(Vector2.right),dy=b.Span(Vector2.up);
                if(insert)all.Add(b);
                for(int i=Mathf.FloorToInt((b.p.x-dx)/40);i<=Mathf.FloorToInt((b.p.x+dx)/40);i++)
                for(int j=Mathf.FloorToInt((b.p.y-dy)/40);j<=Mathf.FloorToInt((b.p.y+dy)/40);j++){
                    var key=new Vector2Int(i,j);
                    if(!cells.TryGetValue(key,out var list)){
                        if(!insert)continue;
                        cells[key]=list=new List<EstateBox>();
                    }
                    if(insert)list.Add(b);
                    else foreach(var other in list)if((filter==null||filter(other))&&other.Hits(b,epsilon))return true;
                }
                return false;
            }
            internal void Add(EstateBox b)=>Check(b,true);
            internal void Remove(EstateBox b){
                if(!all.Remove(b))return;
                float dx=b.Span(Vector2.right),dy=b.Span(Vector2.up);
                for(int i=Mathf.FloorToInt((b.p.x-dx)/40);i<=Mathf.FloorToInt((b.p.x+dx)/40);i++)
                for(int j=Mathf.FloorToInt((b.p.y-dy)/40);j<=Mathf.FloorToInt((b.p.y+dy)/40);j++)
                    if(cells.TryGetValue(new Vector2Int(i,j),out var list))list.Remove(b);
            }
            internal void Restore(int count){
                var keep=all.GetRange(0,count);
                cells.Clear();all.Clear();foreach(var box in keep)Add(box);
            }
        }

        // Synthetic, editor-only study. Positive Y points down the preview.
        sealed class LocalEstate
        {
            internal const int Half = 5;
            internal int radius;
            internal readonly bool organic;
            internal float organicHalf=Half,organicAsphaltHalf=3;
            readonly List<EstateBox> organicPlots=new();
            internal readonly Vector2 centre, axis, down;
            internal readonly List<(Vector2 a, Vector2 b, bool turn)> roads = new();
            internal readonly List<(Vector2 a, Vector2 b)> seams = new();
            internal readonly List<(Vector2 a,Vector2 b)> outline=new();
            internal int plotCount;
            internal bool Contains(Vector2 world){
                if(organic)return organicPlots.Exists(b=>b.Contains(world));
                var p=Local(world);int x=Mathf.FloorToInt(p.x)+radius,y=Mathf.FloorToInt(p.y)+radius;
                return Occupied(x,y);
            }
            bool Occupied(int x,int y)=>x>=0&&y>=0&&x<2*radius&&y<2*radius&&(tiles[x,y]>0||tiles[x,y]==-1);
            internal void BuildOutline(){
                outline.Clear();
                if(organic){
                    foreach(var b in organicPlots){
                        var a=Local(b.p-b.u*b.x-b.v*b.y);
                        var c=Local(b.p+b.u*b.x-b.v*b.y);
                        var d=Local(b.p+b.u*b.x+b.v*b.y);
                        var e=Local(b.p-b.u*b.x+b.v*b.y);
                        outline.Add((a,c));outline.Add((c,d));outline.Add((d,e));outline.Add((e,a));
                    }
                    return;
                }
                for(int pass=0;pass<2;pass++)for(int i=0;i<=2*radius;i++){
                    int begin=-1;
                    Vector2 Point(int j)=>pass==0?new Vector2(i-radius,j-radius):new Vector2(j-radius,i-radius);
                    for(int j=0;j<=2*radius;j++){
                        bool edge=j<2*radius&&(pass==0?Occupied(i-1,j)!=Occupied(i,j):Occupied(j,i-1)!=Occupied(j,i));
                        if(edge&&begin<0)begin=j;
                        if(!edge&&begin>=0){outline.Add((Point(begin),Point(j)));begin=-1;}
                    }
                }
            }
            readonly int[,] tiles;
            readonly System.Random rng;
            internal int pairs;
            internal int v6Roots,v6Offshoots;
            internal readonly HashSet<int> squareEnds=new();
            readonly Dictionary<int,int> replayRoadIds=new();
            internal Vector2 World(Vector2 p) => centre + axis*p.x + down*p.y;
            internal Vector2 Local(Vector2 p) => new Vector2(Vector2.Dot(p-centre,axis),Vector2.Dot(p-centre,down));

            internal readonly int style;
            readonly List<TownshipPlanner.EstatePattern> patterns;
            int spineHalf;
            internal LocalEstate(TownshipPanel cfg,Vector2 a,Vector2 b,int size,int seed,List<TownshipPlanner.EstatePattern> pool)
            {
                patterns=pool;centre=(a+b)*.5f;axis=(b-a).normalized;down=V3Normal(axis);
                radius=Math.Max(size/2,Mathf.CeilToInt((b-a).magnitude*.5f)+8);
                organic=cfg.organicGrowth;
                tiles=organic?null:new int[2*radius,2*radius];rng=new System.Random(seed);
                style=cfg.GroupIndex(pool[0].group.title);
                spineHalf=Mathf.RoundToInt((b-a).magnitude*.5f);
                Reserve(-spineHalf,-6,spineHalf,6);
            }
            internal void GrowStreets(TownshipPanel cfg){
                var pool=patterns;
                int spacing=2*(cfg.V3MaxDepth(pool)+Half+cfg.tileSetback);
                int rowDepth=int.MaxValue,rowWidth=int.MaxValue;
                foreach(var pattern in pool){rowDepth=Math.Min(rowDepth,pattern.depth);rowWidth=Math.Min(rowWidth,pattern.width*pattern.min+2*pattern.gap);}
                bool Crowded(Vector2 a,Vector2 b){
                    var dir=(b-a).normalized;float length=(b-a).magnitude;
                    var expanded=V3Strip(a,b,Half+rowDepth+cfg.tileSetback);
                    return cfg.v3LocalRoads.Check(expanded,filter:other=>{
                        if(Mathf.Abs(Vector2.Dot(dir,other.u))<.94f)return false;
                        float at=Vector2.Dot(other.p-a,dir),span=other.Span(dir);
                        float overlap=Mathf.Min(length,at+span)-Mathf.Max(0,at-span);
                        return overlap>=Mathf.Min(rowWidth,length*.8f);
                    });
                }
                // Use the actual group depth to space back-to-back gardens.
                // Start near opposite ends on each side, then grow into remaining land.
                for(int side=-1;side<=1;side+=2){
                    int phase=rng.Next(12,Math.Max(13,Math.Min(24,spacing/2)));
                    var positions=new List<int>();
                    for(int x=-spineHalf+phase;x<=spineHalf-12;x+=Math.Max(30,spacing))positions.Add(x);
                    if(side>0)positions.Reverse();
                    foreach(int x in positions){
                        if(roads.Count>=cfg.tileArms)break;
                        int reach=Grow(x,0,0,side,Math.Min(radius-10,cfg.tileLength+rng.Next(-8,24)),8);
                        if(reach<32)continue;
                        bool head=rng.Next(100)<cfg.tileHeads&&Clear(x,side*reach,8);
                        Add(x,0,x,side*reach,head);
                        if(cfg.tileDepth<2||roads.Count>=cfg.tileArms||reach<52)continue;
                        // A second-level offshoot can turn either way, if the target
                        // is free. Start offset from the end to allow a real junction.
                        int at=side*(reach-12);
                        int dir=rng.Next(2)*2-1;
                        int run=Grow(x,at,dir,0,Math.Min(cfg.tileLength,spacing+18),9);
                        if(run<32){dir=-dir;run=Grow(x,at,dir,0,Math.Min(cfg.tileLength,spacing+18),9);}
                        if(run>=32)Add(x,at,x+dir*run,at,rng.Next(100)<cfg.tileHeads&&Clear(x+dir*run,at,8));
                    }
                }
                bool Clear(int x,int y,int half){
                    var box=new EstateBox(World(new Vector2(x,y)),axis,half,half);
                    return cfg.V3Inside(box)&&!cfg.tileSpace.Check(box)&&!cfg.v3Arterials.Check(box);
                }
                int Grow(int x,int y,int dx,int dy,int max,int join){
                    var from=World(new Vector2(x+dx*join,y+dy*join));
                    int reach=0;
                    for(int n=join+1;n<=max;n++){
                        int u=x+dx*n,v=y+dy*n;
                        if(Math.Abs(u)+9>=radius||Math.Abs(v)+9>=radius)break;
                        var to=World(new Vector2(u,v));
                        var strip=V3Strip(from,to,Half,1);
                        var full=V3Strip(World(new Vector2(x,y)),to,Half,Half);
                        if(!cfg.V3Inside(full)||cfg.v3Water.Check(full)||cfg.v3Plots.Check(full)||cfg.v3Roads.Check(strip)||cfg.v3Arterials.Check(full)||Crowded(World(new Vector2(x,y)),to))break;
                        // Retain the configured estate separation from earlier grids
                        // where there is already an occupied neighbourhood.
                        if(cfg.tileSeparation>0&&cfg.districts.Exists(e=>e.roads.Exists(r=>
                            V3Strip(e.World(r.a),e.World(r.b),Half+cfg.tileSeparation).Hits(strip))))break;
                        reach=n;
                    }
                    if(reach<32)return 0;
                    // Probe both verges at metre stations with actual complete
                    // units. A side branch must add more frontage than it consumes.
                    var origin=World(new Vector2(x,y));
                    var along=axis*dx+down*dy;
                    int last=0,units=0,served=0;
                    for(int side=-1;side<=1;side+=2){
                        var rear=V3Normal(along)*side;
                        for(int at=join;at<reach;){
                            int width=0;
                            foreach(var pattern in pool){
                                int span=pattern.width*pattern.min+2*pattern.gap;
                                if(at+span>reach||width>0&&span>=width)continue;
                                float depth=pattern.depth+cfg.tileSetback;
                                var box=new EstateBox(origin+along*(at+span*.5f)+rear*(Half+depth*.5f),along,span*.5f,depth*.5f);
                                var centre=Local(box.p);
                                if(Mathf.Abs(centre.x)+box.Span(axis)>radius+.001f||Mathf.Abs(centre.y)+box.Span(down)>radius+.001f)continue;
                                if(cfg.V3Inside(box)&&!cfg.tileSpace.Check(box))width=span;
                            }
                            if(width==0){at++;continue;}
                            units++;served+=width;at+=width;last=Math.Max(last,at);
                        }
                    }
                    if(units<2||served<Math.Max(16,reach/3))return 0;
                    return Math.Min(reach,Math.Max(32,last+2));
                }
                void Add(int x,int y,int u,int v,bool head){
                    Street(x,y,u,v,head);
                    var a=World(new Vector2(x,y));var b=World(new Vector2(u,v));
                    var box=V3Strip(a,b,Half,Half);
                    cfg.v3Roads.Add(box);cfg.tileSpace.Add(box);cfg.v3LocalRoads.Add(V3Strip(a,b,Half));
                    if(head){var turn=new EstateBox(b,axis,8,8);cfg.v3Roads.Add(turn);cfg.tileSpace.Add(turn);}
                }
            }

            // V5 has no estate-cell clipping. The global oriented-box reserves
            // still own all road, mask, setback and inter-estate clearance.
            internal void GrowOrganic(TownshipPanel cfg)
            {
                // Match the production width whenever it exceeds V4's reserve.
                if(cfg.productionRules!=null){
                    organicAsphaltHalf=Asphalt(cfg.productionRules,Use.Local)*.5f;
                    organicHalf=Mathf.Ceil(Mathf.Max(Half,organicAsphaltHalf+cfg.productionRules.pavement));
                }
                int reserve=(int)organicHalf;
                float offset=reserve+cfg.tileSetback;
                int minimum=int.MaxValue,maxGap=0;
                foreach(var p in patterns){
                    minimum=Math.Min(minimum,p.width*p.min+2*p.gap);maxGap=Math.Max(maxGap,p.gap);
                }
                var pending=new Queue<(int road,int first,int end,int depth)>();
                // Do not recursively repeat a full feeder-connected rear row.
                // Each subsequent row can instead turn into a pocket.
                var rearStreets=new HashSet<int>();
                // Optional one-sided junction gaps for interior T branches.
                // They are just unallocated frontage and are packed again if
                // the branch cannot be accepted.
                var junctionGaps=new Dictionary<int,(int station,int side,int before,int after)>();
                var turnIntent=new HashSet<int>();
                var branchIntent=new HashSet<int>();
                var continuations=new HashSet<int>();

                var sample=patterns[0];
                foreach(var p in patterns)
                    if((p.width*p.min+2*p.gap)*p.depth<(sample.width*sample.min+2*sample.gap)*sample.depth)sample=p;
                int sampleWidth=sample.width*sample.min+2*sample.gap;
                int growthMinimum=minimum;
                if(cfg.branchGrowth)foreach(var pattern in cfg.tilePatterns)
                    if(pattern.use==Use.Housing)growthMinimum=Math.Min(growthMinimum,pattern.width*pattern.min+2*pattern.gap);
                int MinimumRun()=> (cfg.branchGrowth?growthMinimum:minimum)+2*reserve+8;

                bool RootRoom()=>cfg.branchGrowth?v6Roots<cfg.v6StreetTarget:roads.Count<cfg.tileArms;
                var offshootParents=new HashSet<int>();
                bool ChildRoom(int depth,int segments=1,int parent=-1)=>depth<cfg.tileDepth&&
                    (cfg.branchGrowth?v6Offshoots<v6Roots&&!offshootParents.Contains(parent):roads.Count+segments<=cfg.tileArms);
                bool Clear(Vector2 a,Vector2 b,bool junction){
                    if((b-a).magnitude<1)return false;
                    var d=(b-a).normalized;
                    var box=V3Strip(World(a),World(b),reserve,reserve);
                    if(!cfg.V3Inside(box)||cfg.v3Water.Check(box)||cfg.v3Plots.Check(box)||
                        cfg.v3Arterials.Check(box)||cfg.v4YellowRoads.Check(box))return false;
                    // Permit only the start junction. Never cross other roads.
                    var start=junction?a+d*(reserve+7):a;
                    if(Vector2.Dot(b-start,d)<=0)return false;
                    return !cfg.v3Roads.Check(V3Strip(World(start),World(b),reserve,reserve));
                }
                int ReserveRoad(Vector2 a,Vector2 b){
                    var body=V3Strip(World(a),World(b),reserve,reserve);
                    int before=cfg.v3Roads.all.Count;
                    cfg.tileSpace.Add(body);cfg.v3Roads.Add(body);cfg.v3LocalRoads.Add(body);
                    return cfg.recordingReplay!=null?cfg.ReplayRoad(Use.Local,new[]{World(a),World(b)},before):-1;
                }
                void Accept(Vector2 a,Vector2 b,bool head,int replayId){
                    roads.Add((a,b,head));
                    if(replayId>=0)replayRoadIds[roads.Count-1]=replayId;
                    cfg.v4GreyCount++;
                    cfg.V5Road(this,roads.Count-1);
                }
                int Pack(Vector2 a,Vector2 b,int side,List<TownshipPlanner.EstatePattern> pool,int rearDepth=0,int firstLimit=-1){
                    int before=cfg.v3Lots.Count;
                    cfg.V3Pack(World(a),World(b),side,reserve+cfg.tileSetback,pool,rng,style,this,null,
                        cfg.tileResidentialDensity,roadHalf:reserve,roadKind:4,rearDepth:rearDepth,firstLimit:firstLimit);
                    return cfg.v3Lots.Count-before;
                }
                bool ClearBranch(Vector2 a,Vector2 b,int parent){
                    if(!cfg.branchGrowth||parent<0){
                        if(!Clear(a,b,true))return false;
                        if(parent<0)return true;
                    }
                    var source=roads[parent];
                    var own=V3Strip(World(source.a),World(source.b),reserve,reserve);
                    var body=V3Strip(World(a),World(b),reserve,reserve);
                    if(cfg.branchGrowth&&(!cfg.V3Inside(body)||cfg.v3Water.Check(body)||cfg.v3Plots.Check(body)||
                        cfg.v3Arterials.Check(body)||cfg.v4YellowRoads.Check(body)))return false;
                    // Exempt the real parent only; its square reserve overlaps
                    // the new junction by design, especially on wide pavements.
                    return !cfg.v3Roads.Check(body,filter:other=>!other.Equals(own));
                }
                bool HookAllowed(Vector2 direction,int parent){
                    if(parent<0)return true;
                    var stem=roads[parent];
                    // Opposing feeder stems must not turn in the same handed sense.
                    if(Mathf.Abs(stem.a.y)>.01f||Mathf.Abs(stem.b.x-stem.a.x)>.01f||
                        Mathf.Abs(direction.y)>.01f)return true;
                    return !roads.Exists(r=>Mathf.Abs(r.a.x-stem.a.x)<=2*reserve&&
                        r.a.y*stem.b.y<0&&Mathf.Abs(r.a.y-r.b.y)<.01f&&(r.b.x-r.a.x)*direction.x<0);
                }
                float PocketScore(Vector2 a,Vector2 direction,int length,int parent){
                    var b=a+direction*length;
                    if(!ClearBranch(a,b,parent)||!HookAllowed(direction,parent))return -1;
                    // Count clear complete-unit frontage on both sides, using the
                    // same authored mask, setback and estate separation as packing.
                    int count=0;
                    for(int at=reserve+7;at+sampleWidth<=length-reserve;at+=sampleWidth)
                        for(int side=-1;side<=1;side+=2){
                            var rear=V3Normal(direction)*side;
                            var box=new EstateBox(World(a+direction*(at+sampleWidth*.5f)+
                                rear*(reserve+(cfg.tileSetback+sample.depth)*.5f)),
                                (axis*direction.x+down*direction.y).normalized,sampleWidth*.5f,
                                (sample.depth+cfg.tileSetback)*.5f);
                            if(!cfg.V3Inside(box)||cfg.v3Water.Check(box)||cfg.v3Roads.Check(box)||
                                cfg.v3Plots.Check(box))continue;
                            if(cfg.tileSeparation>0&&cfg.v3EarlierEstatePlots.Check(
                                new EstateBox(box.p,box.u,box.x+cfg.tileSeparation,box.y+cfg.tileSeparation)))continue;
                            count++;
                        }
                    return count==0?-1:count*sampleWidth/(float)length;
                }
                // Before accepting a side-gap reservation, verify an actual
                // complete authored unit can face a perpendicular road there.
                // The temporary reserve is removed before return; no playback
                // events or changes to the planner RNG are produced.
                bool GapFrontage(Vector2 a,Vector2 b,Vector2 at,Vector2 direction,out int before,out int after){
                    before=after=reserve+1;
                    var own=V3Strip(World(a),World(b),reserve,reserve);
                    var axisAlong=(World(b)-World(a)).normalized;
                    int maximum=Math.Min(cfg.tileLength,Math.Max(MinimumRun(),cfg.tileLength/2));
                    for(int length=maximum;length>=MinimumRun();length-=Math.Max(6,maximum/3)){
                        var end=at+direction*length;
                        var body=V3Strip(World(at),World(end),reserve,reserve);
                        if(!cfg.V3Inside(body)||cfg.v3Water.Check(body)||cfg.v3Plots.Check(body)||
                            cfg.v3Arterials.Check(body)||cfg.v4YellowRoads.Check(body)||
                            cfg.v3Roads.Check(body,filter:other=>!other.Equals(own)))continue;
                        cfg.v3Roads.Add(body);
                        bool fits=false;
                        for(int side=-1;side<=1&&!fits;side+=2){
                            EstateBox corner=default;
                            if(!cfg.V3Pack(World(at),World(end-direction*reserve),side,offset,patterns,
                                new System.Random(0),style,this,null,100,roadHalf:reserve,roadKind:4,
                                probeOnly:true,firstLimit:reserve+7,probeFound:box=>corner=box))continue;
                            float centre=Vector2.Dot(corner.p-World(at),axisAlong),half=corner.Span(axisAlong);
                            // Protect one actual corner plot as well as the road.
                            // A road-width gap alone is blocked by the parent
                            // gardens as soon as they have been packed.
                            int left=Math.Max(reserve+1,Mathf.CeilToInt(half-centre));
                            int right=Math.Max(reserve+1,Mathf.CeilToInt(half+centre));
                            if((at-a).magnitude-left<reserve+7+growthMinimum||
                               (b-at).magnitude-right<reserve)continue;
                            before=left;after=right;fits=true;
                        }
                        cfg.v3Roads.Remove(body);
                        if(fits)return true;
                    }
                    return false;
                }
                bool TryStreetAt(Vector2 a,Vector2 direction,int target,int depth,int parent=-1,bool continuation=false){
                    if((!continuation&&(parent<0 ? !RootRoom() : !ChildRoom(depth-1,parent:parent)))||depth>cfg.tileDepth||
                        !HookAllowed(direction,parent))return false;
                    if(cfg.branchGrowth)target=Math.Min(target,cfg.tileLength);
                    cfg.v4GreyTrials++;
                    for(int length=target;length>=MinimumRun();length-=Math.Max(5,(cfg.branchGrowth?growthMinimum:minimum)/3)){
                        var b=a+direction*length;
                        if(!ClearBranch(a,b,parent))continue;
                        int space=cfg.tileSpace.all.Count,road=cfg.v3Roads.all.Count,local=cfg.v3LocalRoads.all.Count;
                        var replayMark=cfg.ReplayMark();
                        int replayId=ReserveRoad(a,b);
                        int first=cfg.v3Lots.Count;
                        var end=b-direction*reserve;
                        var packStart=continuation?a-direction*reserve:a;
                        int entranceLimit=cfg.branchGrowth?reserve+7:-1;
                        if(cfg.branchGrowth){
                            bool firstFits=false;
                            for(int side=-1;side<=1&&!firstFits;side+=2)
                                firstFits=cfg.V3Pack(World(packStart),World(end),side,offset,patterns,new System.Random(0),
                                    style,this,null,100,roadHalf:reserve,roadKind:4,probeOnly:true,firstLimit:entranceLimit);
                            if(!firstFits){
                                cfg.tileSpace.Restore(space);cfg.v3Roads.Restore(road);cfg.v3LocalRoads.Restore(local);
                                cfg.ReplayRollback(replayMark);
                                cfg.V3Reject("Grey entrance: no complete corner unit");
                                continue;
                            }
                        }
                        int gapHalf=Math.Max(reserve+1,(minimum+1)/2),gapStation=0,gapSide=0;
                        int gapBefore=gapHalf,gapAfter=gapHalf;
                        bool wantsBranch=false,wantsTurn=false;
                        if(cfg.branchGrowth){
                            // Use the actual controls once per accepted candidate.
                            // A gap needs enough frontage before it, not two long
                            // symmetrical runs; try several real stations/sides.
                            bool room=depth<cfg.tileDepth&&(parent<0?v6Offshoots<v6Roots+1:v6Offshoots+1<v6Roots);
                            wantsBranch=room&&!continuation&&rng.Next(100)<cfg.v51BranchChance;
                            wantsTurn=room&&!continuation&&rng.Next(100)<cfg.v51TurnChance;
                            if(wantsBranch){
                                gapHalf=reserve+1;
                                int low=reserve+7+growthMinimum+gapHalf;
                                int high=length-reserve-gapHalf;
                                if(high>=low){
                                    int sideFirst=rng.Next(2)*2-1;
                                    int middle=rng.Next(low,high+1);
                                    var gapStations=new[]{middle,low,high,(low+high)/2};
                                    var tested=new HashSet<int>();
                                    foreach(int station in gapStations){
                                        if(!tested.Add(station))continue;
                                        foreach(int side in new[]{sideFirst,-sideFirst}){
                                            if(!GapFrontage(a,b,a+direction*station,V3Normal(direction)*side,
                                                out int before,out int after))continue;
                                            gapStation=station;gapSide=side;gapBefore=before;gapAfter=after;break;
                                        }
                                        if(gapSide!=0)break;
                                    }
                                }
                            }
                        }else{
                            int safe=minimum+reserve+gapHalf+7;
                            if(depth<cfg.tileDepth&&roads.Count+1<cfg.tileArms&&length>2*safe&&rng.Next(100)<cfg.v51BranchChance/2){
                                gapStation=rng.Next(safe,length-safe+1);gapSide=rng.Next(2)*2-1;
                            }
                        }
                        for(int side=-1;side<=1;side+=2){
                            int startLimit=cfg.v3Lots.Count>first?-1:entranceLimit;
                            if(side==gapSide){
                                int count=Pack(packStart,a+direction*(gapStation-gapBefore),side,patterns,firstLimit:startLimit);
                                if(!cfg.branchGrowth||count>0||cfg.v3Lots.Count>first)Pack(a+direction*(gapStation+gapAfter),end,side,patterns);
                            }else Pack(packStart,end,side,patterns,firstLimit:startLimit);
                        }
                        if(cfg.v3Lots.Count>first){
                            if(cfg.branchGrowth&&!continuation){if(parent<0)v6Roots++;else{v6Offshoots++;offshootParents.Add(parent);}}
                            Accept(a,b,false,replayId);cfg.V5Lots(first,cfg.v3Lots.Count);
                            int index=roads.Count-1;
                            if(gapSide!=0)junctionGaps[index]=(gapStation,gapSide,gapBefore,gapAfter);
                            if(wantsBranch)branchIntent.Add(index);
                            if(wantsTurn)turnIntent.Add(index);
                            if(continuation)continuations.Add(index);
                            pending.Enqueue((index,first,cfg.v3Lots.Count,depth));
                            return true;
                        }
                        cfg.tileSpace.Restore(space);cfg.v3Roads.Restore(road);cfg.v3LocalRoads.Restore(local);
                        cfg.ReplayRollback(replayMark);
                    }
                    cfg.V3Reject("V5.1 branch: no legal frontage");return false;
                }
                bool TryStreet(Vector2 a,Vector2 direction,int target,int depth,int parent=-1,bool interiorOnly=false){
                    if(!cfg.branchGrowth)return TryStreetAt(a,direction,target,depth,parent);
                    // Sample integer-grid positions near the proposed corner;
                    // rank actual opposing frontage capacity before trying them.
                    var candidates=new List<(Vector2 at,float score)>();
                    var tangent=V3Normal(direction);
                    var shifts=new HashSet<int>();
                    for(int shift=-6;shift<=6;shift++)shifts.Add(shift);
                    if(parent>=0){
                        var source=roads[parent];var heading=(source.b-source.a).normalized;
                        foreach(var lot in cfg.v3Lots){
                            if(lot.estate!=this||lot.roadKind!=4)continue;
                            var front=Local(lot.p-lot.rear*lot.offset);
                            var end=Local(lot.p+lot.along*lot.width-lot.rear*lot.offset);
                            if(Mathf.Abs(Vector2.Dot(front-source.a,V3Normal(heading)))>.01f||
                                Mathf.Abs(Vector2.Dot(end-front,V3Normal(heading)))>.01f)continue;
                            foreach(var edge in new[]{front,end})for(int sign=-1;sign<=1;sign+=2){
                                int shift=Mathf.RoundToInt(Vector2.Dot(edge-a,tangent))+sign*(reserve+lot.gap);
                                if(Mathf.Abs(shift)<=24)shifts.Add(shift);
                            }
                        }
                    }
                    var ordered=new List<int>(shifts);ordered.Sort();
                    foreach(int shift in ordered){
                        var at=a+tangent*shift;
                        if(parent<0&&Mathf.Abs(at.x)>spineHalf-reserve)continue;
                        if(parent>=0){
                            var source=roads[parent];var d=source.b-source.a;
                            float t=Vector2.Dot(at-source.a,d)/d.sqrMagnitude;
                            if(t<0||t>1||(interiorOnly&&(t<=.001f||t>=.999f))||
                                (source.a+d*t-at).sqrMagnitude>.01f)continue;
                        }
                        float score=PocketScore(at,direction,target,parent);
                        if(score>=0)candidates.Add((at,score-Mathf.Abs(shift)*.001f));
                    }
                    candidates.Sort((x,y)=>y.score.CompareTo(x.score));
                    foreach(var candidate in candidates)if(TryStreetAt(candidate.at,direction,target,depth,parent))return true;
                    // The full-length capacity probe can fail where a shorter
                    // branch still fits; retain the original shortening trial.
                    return TryStreetAt(a,direction,target,depth,parent);
                }
                bool FirstStreet(int station,int sign){
                    // Full-length spurs are occasional. Short and medium streets
                    // use random integer lengths on the same rotated metre grid.
                    int target=cfg.branchGrowth?
                        Math.Min(cfg.tileLength,Math.Max(MinimumRun(),
                            Mathf.RoundToInt(cfg.tileLength*(.38f+.62f*(float)rng.NextDouble())))):
                        Math.Max(minimum+2*reserve+12,Mathf.RoundToInt(cfg.tileLength*(.43f+.65f*(float)rng.NextDouble())));
                    // Two nearby long stems already provide the backbone.
                    // Give the next spur a shorter target instead of building
                    // a third full-length tooth of a comb.
                    float nearby=2*(cfg.V3MaxDepth(patterns)+offset);
                    int longStems=roads.FindAll(r=>Mathf.Abs(r.a.y)<.01f&&
                        Mathf.Abs(r.b.x-r.a.x)<.01f&&(r.b.y-r.a.y)*sign>=cfg.tileLength*.65f&&
                        Mathf.Abs(r.a.x-station)<=nearby).Count;
                    if(longStems>=2)target=Math.Min(target,
                        Math.Max(cfg.branchGrowth?MinimumRun():minimum+2*reserve+12,Mathf.RoundToInt(cfg.tileLength*.52f)));
                    return TryStreet(new Vector2(station,0),Vector2.up*sign,target,1);
                }
                bool Pocket((int road,int first,int end,int depth) source,bool preferTurn){
                    if(!ChildRoom(source.depth,parent:source.road))return false;
                    var stem=roads[source.road];
                    var along=(stem.b-stem.a).normalized;var normal=V3Normal(along);
                    int span=Mathf.RoundToInt((stem.b-stem.a).magnitude);
                    var junctionStations=new List<int>();
                    if(!cfg.branchGrowth||preferTurn)junctionStations.Add(span);
                    bool reserved=junctionGaps.TryGetValue(source.road,out var gap);
                    if(reserved&&(!cfg.branchGrowth||!preferTurn))junctionStations.Add(gap.station);
                    // Real interior junctions, offset from each other and from
                    // the existing feeder junction. The clearance check decides.
                    for(int k=0;k<3&&span>4*reserve+8&&(!cfg.branchGrowth||!preferTurn);k++)
                        junctionStations.Add(rng.Next(2*reserve+5,span-2*reserve-1));
                    var choices=new List<(Vector2 at,Vector2 dir,int length,float score)>();
                    foreach(int station in junctionStations)for(int side=-1;side<=1;side+=2){
                        var at=stem.a+along*station;var dir=normal*side;
                        // Probe a few bounded lengths; prefer the best ratio of
                        // available frontage to road, with a corner preference.
                        int target=Math.Max(cfg.branchGrowth?MinimumRun():minimum+2*reserve+10,
                            Mathf.RoundToInt(cfg.tileLength*(.34f+.45f*(float)rng.NextDouble())));
                        if(cfg.branchGrowth)target=Math.Min(target,cfg.tileLength);
                        for(int length=target;length>=MinimumRun();length-=Math.Max(6,target/4)){
                            float score=PocketScore(at,dir,length,source.road);
                            bool atGap=reserved&&station==gap.station&&side==gap.side;
                            if(score<0&&!(cfg.branchGrowth&&(atGap||preferTurn)&&ClearBranch(at,at+dir*length,source.road)))continue;
                            if(atGap)score+=cfg.branchGrowth?10:2;
                            score+=station==span?(preferTurn ? .25f : 0):(!preferTurn ? .20f : 0);
                            score+=.08f*(float)rng.NextDouble();
                            choices.Add((at,dir,length,score));
                        }
                    }
                    choices.Sort((x,y)=>y.score.CompareTo(x.score));
                    foreach(var choice in choices){
                        if(cfg.branchGrowth&&(preferTurn||reserved&&
                            (choice.at-(stem.a+along*gap.station)).sqrMagnitude<.01f)){
                            if(TryStreetAt(choice.at,choice.dir,choice.length,source.depth+1,source.road))return true;
                        }else if(TryStreet(choice.at,choice.dir,choice.length,source.depth+1,source.road,
                            interiorOnly:cfg.branchGrowth&&!preferTurn))return true;
                    }
                    return false;
                }
                bool ContinueStraight((int road,int first,int end,int depth) source){
                    if(continuations.Contains(source.road)||source.end<=source.first)return false;
                    var stem=roads[source.road];var direction=(stem.b-stem.a).normalized;
                    int remaining=cfg.tileLength-Mathf.RoundToInt((stem.b-stem.a).magnitude);
                    if(remaining<MinimumRun())return false;
                    // One productive continuation, not a new root or offshoot.
                    // Its frontage starts at the earlier cap, not a fresh gap.
                    return TryStreetAt(stem.b,direction,remaining,source.depth,source.road,true);
                }
                void FillUnusedJunction(int index){
                    if(!junctionGaps.TryGetValue(index,out var gap))return;
                    var stem=roads[index];var dir=(stem.b-stem.a).normalized;
                    // An accepted perpendicular branch protects this span in
                    // the shared road reserve. Otherwise recover its frontage.
                    int first=cfg.v3Lots.Count;
                    Pack(stem.a+dir*(gap.station-gap.before),
                        stem.a+dir*(gap.station+gap.after),gap.side,patterns);
                    cfg.V5Lots(first,cfg.v3Lots.Count);
                    junctionGaps.Remove(index);
                }

                // Rows are derived from the actual full-depth rear edges, including
                // the authored mask. Different rear depths create separate runs.
                bool Extend((int road,int first,int end,int depth) source,bool preferTurn){
                    if(cfg.tileDepth<2||(!RootRoom()&&!ChildRoom(source.depth,parent:source.road)))return false;
                    var stem=roads[source.road];
                    var heading=(stem.b-stem.a).normalized;
                    var normal=V3Normal(heading);
                    int firstSide=rng.Next(2)*2-1;
                    foreach(int sign in new[]{firstSide,-firstSide}){
                        var outward=normal*sign;
                        var runs=new List<(int rear,int lo,int hi)>();
                        for(int i=source.first;i<source.end;i++){
                            var lot=cfg.v3Lots[i];
                            if(Vector2.Dot(lot.rear,axis*outward.x+down*outward.y)<.999f)continue;
                            var rear=Local(lot.p+lot.rear*lot.depth);
                            float x=Vector2.Dot(rear,heading),y=Vector2.Dot(rear,outward);
                            float end=Vector2.Dot(Local(lot.p+lot.along*lot.width+lot.rear*lot.depth),heading);
                            runs.Add((Mathf.RoundToInt(y),Mathf.RoundToInt(Mathf.Min(x,end)),Mathf.RoundToInt(Mathf.Max(x,end))));
                        }
                        runs.Sort((a,b)=>a.rear!=b.rear?a.rear.CompareTo(b.rear):a.lo.CompareTo(b.lo));
                        for(int i=0;i<runs.Count&&(RootRoom()||ChildRoom(source.depth,parent:source.road));){
                            var run=runs[i++];
                            while(i<runs.Count&&runs[i].rear==run.rear&&runs[i].lo<=run.hi+2*maxGap){
                                run.hi=Mathf.Max(run.hi,runs[i].hi);i++;
                            }
                            int infillMinimum=minimum;
                            if(cfg.branchGrowth)foreach(var pattern in cfg.tilePatterns)
                                if(pattern.use==Use.Housing)infillMinimum=Math.Min(infillMinimum,pattern.width*pattern.min+2*pattern.gap);
                            if(run.hi-run.lo<infillMinimum)continue;
                            // Select an actual authored depth, retaining compatible
                            // mixed templates of that same depth for a tight rear match.
                            var depths=new List<int>();
                            foreach(var p in patterns)if(!depths.Contains(p.depth))depths.Add(p.depth);
                            if(depths.Count==0)continue;
                            int shift=rng.Next(depths.Count);
                            for(int d=0;d<depths.Count;d++){
                                int depth=depths[(d+shift)%depths.Count];
                                var pool=patterns.FindAll(p=>p.depth==depth);
                                if(pool.TrueForAll(p=>p.width*p.min+2*p.gap>run.hi-run.lo)&&
                                    (!cfg.branchGrowth||!cfg.tilePatterns.Exists(p=>p.use==Use.Housing&&p.depth==depth&&p.width*p.min+2*p.gap<=run.hi-run.lo)))continue;
                                float line=run.rear+depth+offset;
                                // All coordinates are in the rotated metre grid.
                                var lo=heading*run.lo+outward*line;
                                var hi=heading*run.hi+outward*line;
                                // Test both a feeder connection and a legal corner
                                // extension when the existing streets permit them.
                                var feeder=new Vector2(lo.x,0);
                                // Prefer the selected corner style, retaining the
                                // legal direct connection as an alternative.
                                bool preferWrap=preferTurn;
                                foreach(bool wrap in cfg.branchGrowth&&!preferWrap?new[]{false}:new[]{preferWrap,!preferWrap}){
                                    if(!wrap&&(!RootRoom()||(cfg.branchGrowth&&source.depth!=1)||rearStreets.Contains(source.road)||Mathf.Abs(heading.y)<.99f||
                                        Mathf.Abs(feeder.x)>spineHalf-reserve))continue;
                                    if(wrap&&!ChildRoom(source.depth,2,source.road))continue;
                                    var start=wrap?heading*Vector2.Dot(stem.b,heading)+outward*line:feeder;
                                    var end=wrap?lo:(Mathf.Abs(lo.y)>Mathf.Abs(hi.y)?lo:hi);
                                    end+=(end-start).normalized*reserve;
                                    var rowLo=lo;var rowHi=hi;
                                    if(cfg.branchGrowth){
                                        if(wrap&&(start-stem.b).magnitude>cfg.tileLength)continue;
                                        if((end-start).magnitude>cfg.tileLength)
                                            end=start+(end-start).normalized*cfg.tileLength;
                                        float u=Vector2.Dot(start,heading),v=Vector2.Dot(end,heading);
                                        float rowStart=Mathf.Max(run.lo,Mathf.Min(u,v));
                                        float rowEnd=Mathf.Min(run.hi,Mathf.Max(u,v));
                                        if(rowEnd-rowStart<growthMinimum)continue;
                                        rowLo=heading*rowStart+outward*line;
                                        rowHi=heading*rowEnd+outward*line;
                                    }
                                    // Avoid a pair of opposing same-handed hooks
                                    // arising at substantially the same feeder station.
                                    if(wrap&&!HookAllowed(outward,source.road))continue;
                                    cfg.v4GreyTrials++;
                                    if(wrap&&!ClearBranch(stem.b,start,source.road)){
                                        cfg.V3Reject("V5 corner: clearance");continue;
                                    }
                                    if(!Clear(start,end,!wrap)){
                                        cfg.V3Reject("V5 rear street: clearance");continue;
                                    }
                                    // Reserve the two cap-overlapping road segments as
                                    // one atomic L, so the pavement wraps the corner.
                                    int space=cfg.tileSpace.all.Count,road=cfg.v3Roads.all.Count,local=cfg.v3LocalRoads.all.Count;
                                    var replayMark=cfg.ReplayMark();
                                    int cornerId=wrap?ReserveRoad(stem.b,start):-1;
                                    int roadId=ReserveRoad(start,end);
                                    int first=cfg.v3Lots.Count;
                                    // The inward row is bounded by exactly this rear
                                    // run. It must fit before any road is accepted.
                                    int side=Vector2.Dot(V3Normal(rowHi-rowLo),-outward)>0?1:-1;
                                    Pack(rowLo,rowHi,side,pool,depth,firstLimit:cfg.branchGrowth?1:-1);
                                    if(cfg.v3Lots.Count==first){
                                        cfg.tileSpace.Restore(space);cfg.v3Roads.Restore(road);cfg.v3LocalRoads.Restore(local);
                                        cfg.ReplayRollback(replayMark);
                                        cfg.V3Reject("V5 rear row: no matching unit");continue;
                                    }
                                    if(cfg.branchGrowth){if(wrap){v6Offshoots++;offshootParents.Add(source.road);}else v6Roots++;}
                                    if(wrap){
                                        Accept(stem.b,start,false,cornerId);
                                        // The connector is already useful, and any
                                        // remaining corner frontage can now be packed.
                                        for(int cornerSide=-1;cornerSide<=1;cornerSide+=2)
                                            Pack(stem.b,start,cornerSide,patterns);
                                    }
                                    Accept(start,end,false,roadId);
                                    int roadIndex=roads.Count-1;
                                    // Facing outward, along the new street's other side.
                                    Pack(start,end,Vector2.Dot(V3Normal(end-start),outward)>0?1:-1,patterns);
                                    cfg.V5Lots(first,cfg.v3Lots.Count);
                                    rearStreets.Add(roadIndex);
                                    int nextDepth=wrap?source.depth+1:1;
                                    if(cfg.branchGrowth&&ChildRoom(nextDepth,parent:roadIndex)){
                                        if(rng.Next(100)<cfg.v51BranchChance)branchIntent.Add(roadIndex);
                                        if(rng.Next(100)<cfg.v51TurnChance)turnIntent.Add(roadIndex);
                                    }
                                    pending.Enqueue((roadIndex,first,cfg.v3Lots.Count,nextDepth));
                                    return true;
                                }
                            }
                            cfg.V3Reject("V5 rear run: no supported street");
                        }
                    }
                    return false;
                }

                // Stagger the initial stations, then consume the rear-frontage
                // queue before trying the next independent branch. Spacing is
                // only a sampling pitch; collision and actual rear rows decide.
                int pitch=Math.Max(14,minimum+Half*2);
                var stations=new List<(int x,int sign)>();
                for(int sign=-1;sign<=1;sign+=2)
                    for(int x=-spineHalf+10+rng.Next(0,Math.Max(1,pitch/2));x<=spineHalf-10;
                        x+=rng.Next(Math.Max(8,pitch*2/3),pitch*3/2+1))
                        stations.Add((x,sign));
                for(int i=stations.Count-1;i>0;i--){
                    int j=rng.Next(i+1);var swap=stations[i];stations[i]=stations[j];stations[j]=swap;
                }
                foreach(var spot in stations){
                    if(!RootRoom())break;
                    if(FirstStreet(spot.x,spot.sign))
                        while(pending.Count>0){
                            var source=pending.Dequeue();
                            if(RootRoom()||ChildRoom(source.depth,parent:source.road)||
                                cfg.branchGrowth&&!continuations.Contains(source.road)){
                                bool reserved=junctionGaps.ContainsKey(source.road);
                                if(cfg.branchGrowth){
                                    bool branch=branchIntent.Contains(source.road),turn=turnIntent.Contains(source.road);
                                    // Try real corners or T gaps before a rear
                                    // wrap consumes the offshoot allowance. When
                                    // both probabilities select growth, vary the
                                    // order; recover the unused T gap afterwards.
                                    bool turnFirst=turn&&(!branch||rng.Next(100)<35);
                                    bool grown=turnFirst?Pocket(source,true):branch&&Pocket(source,false);
                                    if(!grown&&turnFirst&&branch)grown=Pocket(source,false);
                                    if(!grown&&!turnFirst&&turn)grown=Pocket(source,true);
                                    // No selected corner/branch: sometimes extend
                                    // the already productive street straight.
                                    bool straightTried=!grown&&!branch&&!turn&&rng.Next(100)<45;
                                    if(straightTried)grown=ContinueStraight(source);
                                    // Retain the actual back-to-back row solver and
                                    // recover it even after an independent offshoot.
                                    if(!grown)grown=Extend(source,turn);
                                    else if(RootRoom())Extend(source,false);
                                    if(!grown&&!reserved&&!straightTried&&rng.Next(100)<35)ContinueStraight(source);
                                }else{
                                    bool branch=reserved||rng.Next(100)<cfg.v51BranchChance;
                                    bool turn=rng.Next(100)<cfg.v51TurnChance;
                                    bool pocketFirst=branch&&(reserved||!turn);
                                    bool grown=pocketFirst&&Pocket(source,false);
                                    if(!grown)grown=Extend(source,turn);
                                    if(!grown&&branch&&!pocketFirst)Pocket(source,turn);
                                }
                            }
                            FillUnusedJunction(source.road);
                        }
                }
                if(!cfg.branchGrowth)FinishOrganicHeads(cfg);
            }
            internal void FinishOrganicHeads(TownshipPanel cfg){
                int reserve=(int)organicHalf;
                // Fit heads only at genuine dead ends after completion and trim.
                for(int i=0;i<roads.Count;i++){
                    if(squareEnds.Contains(i))continue;
                    var r=roads[i];
                    if(roads.Exists(other=>!other.Equals(r)&&
                        ((other.a-r.b).sqrMagnitude<.01f||(other.b-r.b).sqrMagnitude<.01f)))continue;
                    if(rng.Next(100)>=cfg.tileHeads)continue;
                    var turn=new EstateBox(World(r.b),axis,reserve+3,reserve+3);
                    var own=V3Strip(World(r.a),World(r.b),reserve,reserve);
                    if(!cfg.V3Inside(turn)||cfg.v3Plots.Check(turn)||cfg.v3Water.Check(turn)||
                        cfg.v4YellowRoads.Check(turn)||cfg.v3Arterials.Check(turn)||
                        cfg.v3Roads.Check(turn,filter:b=>!b.Equals(own)))continue;
                    cfg.tileSpace.Add(turn);cfg.v3Roads.Add(turn);roads[i]=(r.a,r.b,true);
                    if(replayRoadIds.TryGetValue(i,out int replayId))
                        cfg.ReplayRoadEdit(replayId,Use.Local,new[]{World(r.a),World(r.b)},head:true,extra:turn);
                }
            }

            internal void GrowCoupled(TownshipPanel cfg)
            {
                int depth=int.MaxValue,width=int.MaxValue;
                foreach(var p in patterns){depth=Math.Min(depth,p.depth);width=Math.Min(width,p.width*p.min+2*p.gap);}
                int spacing=Math.Max(24,2*(depth+Half+cfg.tileSetback));
                int minLength=Math.Max(18,width+10);
                bool TryStreet(int x,int y,int dx,int dy,int max,int junction){
                    if(roads.Count>=cfg.tileArms)return false;
                    // Opposing stems at one feeder junction must not both turn
                    // with the same handedness. The caller already tries the reverse.
                    if(dy==0 && y!=0 && roads.Exists(r=>
                        Mathf.Abs(r.a.x-x)<=2*Half && r.a.y*y<0 &&
                        r.a.y==r.b.y && (r.b.x-r.a.x)*dx<0)){
                        cfg.V3Reject("Opposing hooked branches");
                        return false;
                    }
                    cfg.v4GreyTrials++;
                    var a=World(new Vector2(x,y));var heading=axis*dx+down*dy;
                    int reach=0;
                    for(int n=junction+2;n<=max;n++){
                        int u=x+dx*n,v=y+dy*n;
                        if(Math.Abs(u)+8>=radius||Math.Abs(v)+8>=radius)break;
                        var end=World(new Vector2(u,v));
                        var body=V3Strip(a,end,Half,Half);
                        var strip=V3Strip(a+heading*junction,end,Half,1);
                        if(!cfg.V3Inside(body)||cfg.v3Water.Check(body)||cfg.v3Plots.Check(body)||
                           cfg.v3Arterials.Check(body)||cfg.v3Roads.Check(strip))break;
                        // Grey may not touch a yellow road even at a verge or a cap.
                        if(cfg.v4YellowRoads.Check(body))break;
                        var verge=V3Strip(a,end,Half+depth+cfg.tileSetback);
                        if(cfg.v3Roads.Check(verge,filter:other=>{
                            if(Mathf.Abs(Vector2.Dot(heading,other.u))<.94f)return false;
                            float at=Vector2.Dot(other.p-a,heading),span=other.Span(heading);
                            return Mathf.Min(n,at+span)-Mathf.Max(0,at-span)>=Mathf.Min(width,n*.8f);
                        }))break;
                        reach=n;
                    }
                    // Retry a shorter branch if the real packer can't fit a full
                    // paired semi/terrace or detached unit on the longest candidate.
                    for(int length=reach;length>=minLength;length-=Math.Max(8,width/2)){
                        var b=World(new Vector2(x+dx*length,y+dy*length));
                        int space=cfg.tileSpace.all.Count,road=cfg.v3Roads.all.Count,local=cfg.v3LocalRoads.all.Count;
                        var body=V3Strip(a,b,Half,Half);
                        cfg.tileSpace.Add(body);cfg.v3Roads.Add(body);cfg.v3LocalRoads.Add(body);
                        bool head=rng.Next(100)<cfg.tileHeads;
                        var turn=new EstateBox(b,axis,8,8);
                        if(head&&(!cfg.V3Inside(turn)||cfg.v3Water.Check(turn)||cfg.v3Plots.Check(turn)||
                            cfg.v3Arterials.Check(turn)||cfg.v4YellowRoads.Check(turn)) )head=false;
                        // Check the turning head against other road geometry, ignoring
                        // the trial itself. A head is optional; a viable street is not.
                        if(head&&cfg.v3Roads.Check(turn,filter:other=>!other.Equals(body)))head=false;
                        if(head){cfg.tileSpace.Add(turn);cfg.v3Roads.Add(turn);}
                        int before=cfg.v3Lots.Count;
                        bool reserveTurn=cfg.tileDepth==2&&y==0&&dx==0&&length>=width+28&&roads.Count+1<cfg.tileArms;
                        var packEnd=reserveTurn?b-heading*10:b;
                        for(int side=-1;side<=1;side+=2)
                            cfg.V3Pack(a,packEnd,side,Half+cfg.tileSetback,patterns,rng,style,this,null,
                                cfg.tileResidentialDensity,roadHalf:Half,roadKind:4);
                        if(reserveTurn&&cfg.v3Lots.Count==before)
                            for(int side=-1;side<=1;side+=2)
                                cfg.V3Pack(a,b,side,Half+cfg.tileSetback,patterns,rng,style,this,null,
                                    cfg.tileResidentialDensity,roadHalf:Half,roadKind:4);
                        if(cfg.v3Lots.Count>before){
                            Street(x,y,x+dx*length,y+dy*length,head);cfg.v4GreyCount++;return true;
                        }
                        cfg.tileSpace.Restore(space);cfg.v3Roads.Restore(road);cfg.v3LocalRoads.Restore(local);
                    }
                    return false;
                }
                // Interleave sides, with staggered stations and a bounded branch
                // budget. A failed station does not consume that budget.
                var positions=new List<(int x,int side)>();
                for(int side=-1;side<=1;side+=2){
                    int phase=rng.Next(10,Math.Max(11,Math.Min(20,spacing/2)));
                    for(int x=-spineHalf+phase;x<=spineHalf-9;x+=Math.Max(20,spacing/2))positions.Add((x,side));
                }
                for(int i=positions.Count-1;i>0;i--){int j=rng.Next(i+1);var t=positions[i];positions[i]=positions[j];positions[j]=t;}
                foreach(var position in positions){
                    if(roads.Count>=cfg.tileArms)break;
                    int x=position.x,side=position.side;
                    if(!TryStreet(x,0,0,side,Math.Min(radius-10,cfg.tileLength+rng.Next(-8,24)),9))continue;
                    if(cfg.tileDepth<2||roads.Count>=cfg.tileArms)continue;
                    var branch=roads[roads.Count-1];
                    int reach=Mathf.RoundToInt(Mathf.Abs(branch.b.y));
                    if(reach<30)continue;
                    int at=side*(reach-2),dir=rng.Next(2)*2-1;
                    int run=Math.Min(cfg.tileLength,spacing+18);
                    if(!TryStreet(x,at,dir,0,run,7))TryStreet(x,at,-dir,0,run,7);
                }
            }

            internal void CompleteOrganic(TownshipPanel cfg){
                int reserve=(int)organicHalf;
                int original=roads.Count;
                if(original==0)return;
                // Revisit every accepted frontage once, before adding any links.
                // Removed roadside units are committed only as part of a legal
                // denser replacement, never as speculative road clearance.
                for(int i=0;i<original;i++){
                    var r=roads[i];
                    var a=World(r.a);var b=World(r.b);var direction=(b-a).normalized;
                    for(int side=-1;side<=1;side+=2){
                        int occupied=0;
                        foreach(var lot in cfg.v3Lots){
                            if(lot.estate!=this||lot.roadKind!=4||Vector2.Dot(lot.along,direction)*side<.999f)continue;
                            var front=lot.p-lot.rear*lot.offset;
                            if(Mathf.Abs(Vector2.Dot(front-a,V3Normal(direction)))>.01f)continue;
                            float u=Vector2.Dot(front-a,direction),v=Vector2.Dot(front+lot.along*lot.width-a,direction);
                            if(Mathf.Min(u,v)>=-.01f&&Mathf.Max(u,v)<=(b-a).magnitude+.01f)occupied+=lot.width;
                        }
                        cfg.V3Pack(a,b,side,reserve+cfg.tileSetback,patterns,rng,style,this,null,
                            cfg.tileResidentialDensity,roadHalf:reserve,roadKind:4,replaceRoadside:true,occupiedFrontage:occupied);
                    }
                }
                cfg.V5Lots(0,cfg.v3Lots.Count);
                int budget=Math.Min(4,original),added=0;
                int maximum=Math.Min(45,Math.Max(24,cfg.tileLength/3));
                for(int i=0;i<original&&added<budget;i++){
                    var source=roads[i];var heading=(source.b-source.a).normalized;
                    var a=World(source.b);
                    // A dead end with an existing junction must not be extended.
                    bool AtEnd(Vector2 p,Vector2 u,Vector2 v){
                        var d=v-u;
                        return d.sqrMagnitude>.001f&&(u+d*Mathf.Clamp01(Vector2.Dot(p-u,d)/d.sqrMagnitude)-p).sqrMagnitude<1;
                    }
                    bool joined=false;
                    for(int j=0;j<roads.Count&&!joined;j++)if(i!=j)joined=AtEnd(source.b,roads[j].a,roads[j].b);
                    if(joined||cfg.localLinks.Exists(l=>AtEnd(a,l.a,l.b)))continue;
                    var own=V3Strip(World(source.a),a,reserve,reserve);
                    int receiver=-1;float distance=maximum+1;
                    // Exact heading (zero deviation), same rotated grid, no
                    // diagonal endpoint stitching. Include collinear ends.
                    for(int j=0;j<roads.Count;j++){
                        if(j==i)continue;
                        var r=roads[j];var d=r.b-r.a;var q=r.a-source.b;
                        float cross=heading.x*d.y-heading.y*d.x;
                        float t;
                        if(Mathf.Abs(cross)<.0001f){
                            if(Mathf.Abs(Vector2.Dot(q,V3Normal(heading)))>.01f)continue;
                            t=Mathf.Min(Vector2.Dot(q,heading),Vector2.Dot(r.b-source.b,heading));
                        }else{
                            t=(q.x*d.y-q.y*d.x)/cross;
                            float u=(q.x*heading.y-q.y*heading.x)/cross;
                            if(u<0||u>1)continue;
                        }
                        if(t>2*reserve&&t<=maximum&&t<distance){receiver=j;distance=t;}
                    }
                    bool Try(float length,int target){
                        var end=source.b+heading*length;var b=World(end);
                        var body=V3Strip(a,b,reserve,reserve);
                        EstateBox other=default;
                        if(target>=0){var r=roads[target];other=V3Strip(World(r.a),World(r.b),reserve,reserve);}
                        if(!cfg.V3Inside(body)||cfg.v3Water.Check(body)||cfg.v3Plots.Check(body)||
                            cfg.v3Arterials.Check(body)||cfg.v4YellowRoads.Check(body)||
                            cfg.v3Roads.Check(body,filter:box=>!box.Equals(own)&&(target<0||!box.Equals(other))))return false;
                        int space=cfg.tileSpace.all.Count,road=cfg.v3Roads.all.Count,local=cfg.v3LocalRoads.all.Count;
                        var mark=cfg.ReplayMark();
                        cfg.tileSpace.Add(body);cfg.v3Roads.Add(body);cfg.v3LocalRoads.Add(body);
                        int id=cfg.recordingReplay!=null?cfg.ReplayRoad(Use.Local,new[]{a,b},road):-1;
                        int first=cfg.v3Lots.Count;
                        for(int side=-1;side<=1;side+=2)
                            cfg.V3Pack(a,b,side,reserve+cfg.tileSetback,patterns,rng,style,this,null,
                                cfg.tileResidentialDensity,roadHalf:reserve,roadKind:4);
                        if(target<0&&cfg.v3Lots.Count==first){
                            cfg.tileSpace.Restore(space);cfg.v3Roads.Restore(road);cfg.v3LocalRoads.Restore(local);
                            cfg.ReplayRollback(mark);return false;
                        }
                        roads.Add((source.b,end,false));cfg.v4GreyCount++;
                        if(id>=0)replayRoadIds[roads.Count-1]=id;
                        cfg.V5Road(this,roads.Count-1);cfg.V5Lots(first,cfg.v3Lots.Count);
                        return true;
                    }
                    if(receiver>=0&&Try(distance,receiver)){added++;continue;}
                    for(int length=maximum;length>=2*reserve+8;length-=8)
                        if(Try(length,-1)){added++;break;}
                }
                BuildOutline();
            }

            internal void TrimRedundantEnds(TownshipPanel cfg){
                if(!cfg.branchGrowth)return;
                for(int i=0;i<roads.Count;i++){
                    var r=roads[i];var a=World(r.a);var b=World(r.b);
                    var dir=(b-a).normalized;float length=(b-a).magnitude;
                    bool Near(Vector2 p,Vector2 u,Vector2 v){
                        var d=v-u;return d.sqrMagnitude>.001f&&
                            (u+d*Mathf.Clamp01(Vector2.Dot(p-u,d)/d.sqrMagnitude)-p).sqrMagnitude<=(organicHalf+1)*(organicHalf+1);
                    }
                    // No shortening at a real T/L junction, feeder or connector.
                    bool connected=false;
                    for(int j=0;j<roads.Count&&!connected;j++)if(i!=j)connected=Near(b,World(roads[j].a),World(roads[j].b));
                    if(connected||cfg.localLinks.Exists(l=>Near(b,l.a,l.b)))continue;
                    float far=0;
                    foreach(var lot in cfg.v3Lots){
                        if(lot.estate!=this||lot.roadKind!=4||Mathf.Abs(Vector2.Dot(lot.along,dir))<.9999f)continue;
                        var front=lot.p-lot.rear*lot.offset;
                        if(Mathf.Abs(Vector2.Dot(front-a,V3Normal(dir)))>.01f)continue;
                        float u=Vector2.Dot(front-a,dir),v=Vector2.Dot(front+lot.along*lot.width-a,dir);
                        if(Mathf.Min(u,v)<-.01f||Mathf.Max(u,v)>length+.01f)continue;
                        far=Mathf.Max(far,Mathf.Max(u,v)+lot.gap);
                    }
                    if(far<=organicHalf+1||far>=length-.01f)continue;
                    // Ensure even an interior junction beyond the last plot
                    // survives: trim only a truly unconnected terminal tail.
                    var end=a+dir*far;
                    bool TailContact(Vector2 u,Vector2 v)=>Near(end,u,v)||Near(b,u,v)||
                        V3Strip(end,b,organicHalf).Hits(V3Strip(u,v,organicHalf));
                    for(int j=0;j<roads.Count&&!connected;j++)if(i!=j)connected=TailContact(World(roads[j].a),World(roads[j].b));
                    if(connected||cfg.localLinks.Exists(l=>TailContact(l.a,l.b)))continue;
                    var old=V3Strip(a,b,organicHalf,organicHalf);
                    var shortened=V3Strip(a,end,organicHalf,organicHalf);
                    cfg.v3Roads.Remove(old);cfg.v3LocalRoads.Remove(old);cfg.tileSpace.Remove(old);
                    cfg.v3Roads.Add(shortened);cfg.v3LocalRoads.Add(shortened);cfg.tileSpace.Add(shortened);
                    roads[i]=(r.a,Local(end),false);squareEnds.Add(i);
                    if(replayRoadIds.TryGetValue(i,out int replayId))
                        cfg.ReplayRoadEdit(replayId,Use.Local,new[]{a,end},square:true,extra:shortened,replaceReserve:true);
                }
            }

            internal void PackCoupledSpine(TownshipPanel cfg){
                for(int side=-1;side<=1;side+=2)
                    cfg.V3Pack(World(new Vector2(-spineHalf,0)),World(new Vector2(spineHalf,0)),side,
                        cfg.V3BlueHalf+cfg.tileSetback,patterns,rng,style,this,null,cfg.tileResidentialDensity,roadHalf:cfg.V3BlueHalf,roadKind:1);
                if(!organic)for(int i=1;i<2*radius;i++){Trace(i,false);Trace(i,true);}
                BuildOutline();
            }

            internal bool V3Free(V3Lot lot){
                if(organic)return true;
                var p=Local(lot.p);var u=Local(lot.p+lot.along)-p;var v=Local(lot.p+lot.rear)-p;
                for(int i=0;i<lot.width;i++)
                for(int j=0;j<lot.depth;j++){
                    var q=p+u*(i+.5f)+v*(j+.5f);
                    int x=Mathf.FloorToInt(q.x),y=Mathf.FloorToInt(q.y);
                    if(x< -radius||x>=radius||y< -radius||y>=radius||tiles[x+radius,y+radius]!=0)return false;
                }
                return true;
            }
            internal void V3Mark(V3Lot lot,int id,int setback){
                if(organic){
                    organicPlots.Add(lot.Box);
                    var pLocal=Local(lot.Box.p);
                    radius=Math.Max(radius,Mathf.CeilToInt(Mathf.Max(Mathf.Abs(pLocal.x),Mathf.Abs(pLocal.y))+lot.width+lot.depth));
                    return;
                }
                var p=Local(lot.p);var u=Local(lot.p+lot.along)-p;var v=Local(lot.p+lot.rear)-p;
                for(int i=0;i<lot.width;i++)
                for(int j=0;j<lot.depth;j++){
                    var q=p+u*(i+.5f)+v*(j+.5f);
                    tiles[Mathf.FloorToInt(q.x)+radius,Mathf.FloorToInt(q.y)+radius]=id;
                }
                // Include accepted road-to-plot access in the estate perimeter.
                for(int i=0;i<lot.width;i++)for(int j=-setback;j<0;j++){
                    var q=p+u*(i+.5f)+v*(j+.5f);
                    int x=Mathf.FloorToInt(q.x)+radius,y=Mathf.FloorToInt(q.y)+radius;
                    if(x>=0&&y>=0&&x<2*radius&&y<2*radius&&tiles[x,y]==0)tiles[x,y]=-1;
                }
            }
            internal void V3PackEstate(TownshipPanel cfg){
                foreach(var road in roads)
                    for(int side=-1;side<=1;side+=2)
                        cfg.V3Pack(World(road.a),World(road.b),side,Half+cfg.tileSetback,patterns,rng,style,this,null,cfg.tileResidentialDensity,roadHalf:Half);
                for(int side=-1;side<=1;side+=2)
                    cfg.V3Pack(World(new Vector2(-spineHalf,0)),World(new Vector2(spineHalf,0)),side,6+cfg.tileSetback,
                        patterns,rng,style,this,null,cfg.tileResidentialDensity,roadHalf:6);
                if(!organic)for(int i=1;i<2*radius;i++){Trace(i,false);Trace(i,true);}
                BuildOutline();
            }

            void Reserve(int a,int b,int c,int d,int value=-1){
                if(organic)return;
                for(int i=Math.Max(-radius,a);i<Math.Min(radius,c);i++)
                for(int j=Math.Max(-radius,b);j<Math.Min(radius,d);j++)
                    if(tiles[i+radius,j+radius]==0)tiles[i+radius,j+radius]=value;
            }

            void Street(int x,int y,int u,int v,bool turn)
            {
                roads.Add((new Vector2(x,y),new Vector2(u,v),turn));
                Reserve(Math.Min(x,u)-Half,Math.Min(y,v)-Half,Math.Max(x,u)+Half,Math.Max(y,v)+Half);
                if(turn)Reserve(u-8,v-8,u+8,v+8);
            }

            void Trace(int i,bool swap)
            {
                Vector2 Point(int j)=>swap?new Vector2(j-radius,i-radius):new Vector2(i-radius,j-radius);
                int first=0,lastA=0,lastB=0;
                for(int j=0;j<=2*radius;j++){
                    int a=j==2*radius?0:swap?tiles[j,i-1]:tiles[i-1,j];
                    int b=j==2*radius?0:swap?tiles[j,i]:tiles[i,j];
                    if(a==lastA&&b==lastB)continue;
                    if(lastA>0&&lastB>0&&lastA!=lastB)seams.Add((Point(first),Point(j)));
                    first=j;lastA=a;lastB=b;
                }
            }
        }

        int tileMains=1;
        float tileMainCurve=1,tileYellowCurve=1,tileBlueCurve=1;
        bool tileWater;
        float tileWidth=18,tileMeander=.75f;
        TownshipRiver tileRiver;
        Vector2 tileOrigin;
        readonly List<EstateBox> tileBridges=new();
        readonly List<(Vector2 left,Vector2 right)> tileBanks=new();
        readonly List<(Vector2 first,Vector2 last)> tileNormals=new();

        void BuildStripJoins()
        {
            tileNormals.Clear();
            var ends=new Dictionary<(Vector2,int),List<int>>();
            void End(Vector2 p,int kind,int index){
                if(!ends.TryGetValue((p,kind),out var list))ends[(p,kind)]=list=new List<int>();
                list.Add(index);
            }
            for(int i=0;i<localLinks.Count;i++){
                var l=localLinks[i];
                End(l.a,l.kind,i);End(l.b,l.kind,i);
            }
            for(int i=0;i<localLinks.Count;i++){
                var l=localLinks[i];
                var d=(l.b-l.a).normalized;
                var n=new Vector2(-d.y,d.x);
                Vector2 Join(Vector2 p){
                    var list=ends[(p,l.kind)];
                    if(list.Count!=2)return n;
                    var other=localLinks[list[0]==i?list[1]:list[0]];
                    var next=(other.b-other.a).normalized;
                    if((l.a.Equals(p))==(other.a.Equals(p)))next=-next;
                    float denom=1+Vector2.Dot(d,next);
                    return denom<.35f?n:(n+new Vector2(-next.y,next.x))/denom;
                }
                tileNormals.Add((Join(l.a),Join(l.b)));
            }
        }

        int tileSeed=11388,tileCount=9,tileSpacing=345,tileReach=420,tileAngleMin=58,tileAngleMax=116;
        int tileDensity=86,tileConnect=75,tileMin=200,tileMax=320,tileTilt=16,tileSetback=1,tileSeparation=5;
        int tileLength=111,tileArms=7,tileDepth=2,tileHeads=12,tileMix=58,tileFrontage=83,tileBelt=26,tileTrees=82;
        float tileZoom=1,mapHalf,mapHeight;
        bool tileGrid,tileHierarchy=true,tileOwners,tileEdges;
        Vector2 tilePan;
        readonly List<LocalEstate> districts=new();
        readonly List<(Vector2 a,Vector2 b,int kind)> localLinks=new();
        readonly List<(Vector2 p,float size)> woods=new();
        EstateSpace tileSpace;

        // Shared layout controls for the production and diagnostic views.
        bool tileZones=true,tileGroupOverlay,tileEstateOutlines=true,tileAssigned=true;
        int tileMapSize=1000;
        int tileResidentialDensity=100,tileShopDensity=100,tileIndustryDensity=100;
        int tileShopFrontage=240,tileIndustryFrontage=160,tileIndustrySites=2;
        int tileShopRadius=115,tileIndustryRadius=145;
        bool foldWorld=true,foldRiver,foldRoads=true,foldResidential,foldCommercial,foldIndustrial,foldVegetation,foldDiagnostics=true,foldCatalogue;
        readonly List<string> tileCatalogueAudit=new();
        readonly List<V3Zone> v3Zones=new();
        sealed class V3Zone{
            internal string name,reason;
            internal Use use;
            internal Vector2 anchor;
            internal readonly List<V3Lot> lots=new();
            internal readonly List<(Vector2 a,Vector2 b)> outline=new();
            internal void BuildOutline(){
                outline.Clear();
                foreach(var lot in lots){
                    var a=lot.p;var b=a+lot.along*lot.width;var c=b+lot.rear*lot.depth;var d=a+lot.rear*lot.depth;
                        void Perimeter(Vector2 start,Vector2 end){
                            var dir=(end-start).normalized;float length=(end-start).magnitude;
                            var spans=new List<(float a,float b)>{(0,length)};
                            foreach(var other in lots){
                                if(other==lot)continue;
                                var corners=new[]{other.p,other.p+other.along*other.width,
                                    other.p+other.along*other.width+other.rear*other.depth,other.p+other.rear*other.depth};
                                for(int k=0;k<4;k++){
                                    var u=corners[k];var v=corners[(k+1)%4];
                                    if(Mathf.Abs(Vector2.Dot(u-start,V3Normal(dir)))>.002f||Mathf.Abs(Vector2.Dot(v-start,V3Normal(dir)))>.002f)continue;
                                    float lo=Mathf.Min(Vector2.Dot(u-start,dir),Vector2.Dot(v-start,dir));
                                    float hi=Mathf.Max(Vector2.Dot(u-start,dir),Vector2.Dot(v-start,dir));
                                    for(int n=spans.Count-1;n>=0;n--){
                                        var span=spans[n];if(lo>=span.b||hi<=span.a)continue;
                                        spans.RemoveAt(n);
                                        if(lo>span.a)spans.Add((span.a,lo));
                                        if(hi<span.b)spans.Add((hi,span.b));
                                    }
                                }
                            }
                            foreach(var span in spans)if(span.b-span.a>.002f)outline.Add((start+dir*span.a,start+dir*span.b));
                        }
                        Perimeter(a,b);Perimeter(b,c);Perimeter(c,d);Perimeter(d,a);
                }
            }
        }
        float tileBankClearance=2;
        string tileV3Notice;
        readonly List<TownshipPlanner.EstatePattern> tilePatterns=new();
        readonly List<V3Lot> v3Lots=new();
        readonly List<(Vector2 a,Vector2 b)> v3Seams=new();
        readonly Dictionary<string,int> v3Rejects=new();
        readonly Dictionary<string,float> v3Eligible=new(),v3Filled=new(),v3Usable=new();
        readonly Dictionary<int,List<EstateBox>> provisionalRoadside=new();
        readonly Dictionary<EstateBox,int> provisionalReserves=new();
        int v3NextUnit;
        // Only residential frontage is provisional. Commercial allocations and
        // other estates are never entered in this index.
        void RemoveProvisional(HashSet<int> units){
            if(units.Count==0)return;
            var removed=v3Lots.FindAll(l=>units.Contains(l.unit));
            if(recordingReplay!=null)ReplayRemovePlots(units,removed.Count);
            if(productionRoutes==null){
                int step=++v5Total;
                foreach(var lot in removed)v5Removed[lot]=step;
            }
            foreach(int id in units){
                foreach(var box in provisionalRoadside[id]){
                    v3Plots.Remove(box);tileSpace.Remove(box);provisionalReserves.Remove(box);
                }
                provisionalRoadside.Remove(id);
            }
            foreach(var lot in removed){
                var box=lot.Box;
                var key=(lot.asset,Mathf.FloorToInt((box.p.x+mapHalf)/125),Mathf.FloorToInt((box.p.y+mapHeight)/125));
                if(v3Counts.TryGetValue(key,out int used)){if(used<=1)v3Counts.Remove(key);else v3Counts[key]=used-1;}
                v3Used-=lot.width*lot.depth;
                if(lot.metric!=null)V3AddMetric(v3Filled,lot.metric,-lot.width);
            }
            v3Lots.RemoveAll(l=>units.Contains(l.unit));
            tileCatalogueAudit.Add($"Estate completion replaced {removed.Count} provisional roadside homes.");
        }
        readonly Dictionary<(BuildingTemplate,int,int),int> v3Counts=new();
        EstateSpace v3Roads,v3Water,v3Plots,v3EarlierEstatePlots,v3Arterials,v3LocalRoads;
        float v3Used,v3Developable;
        int v3AcceptedOverlaps,v3MainCount,v3SecondaryCount;
        sealed class V3Lot
        {
            internal Vector2 p,along,rear;
            internal int width,depth,core,party,group,unit,roadKind,gap;
            internal string metric;
            internal float offset,sourceHalf;
            internal bool mirror;
            internal Use use;
            internal BuildingTemplate asset;
            internal RectInt[] footprint;
            internal LocalEstate estate;
            internal EstateBox Box=>new EstateBox(p+along*(width*.5f)+rear*(depth*.5f),along,width*.5f,depth*.5f);
        }

        static string GroupName(int g)=>g==0?"Interwar":g==1?"1980s Semi":g==2?"Detached":g==3?"Terraced":"Roadside";
        string[] productionGroups;
        int GroupIndex(string title){
            if(productionGroups!=null)return Array.FindIndex(productionGroups,n=>string.Equals(n,title.Trim(),StringComparison.OrdinalIgnoreCase));
            for(int i=0;i<4;i++)if(string.Equals(GroupName(i),title.Trim(),StringComparison.OrdinalIgnoreCase))return i;
            return -1;
        }
        string GroupLabel(int g)=>productionGroups!=null&&g>=0&&g<productionGroups.Length?productionGroups[g]:GroupName(g);
        static Color GroupColour(int g)=>g==0?new Color(.83f,.51f,.30f):g==1?new Color(.45f,.67f,.87f):
            g==2?new Color(.57f,.77f,.40f):g==3?new Color(.75f,.50f,.78f):new Color(.69f,.74f,.52f);
        static Color ZoneColour(Use use)=>use==Use.Shops?new Color(.20f,.52f,.95f):use==Use.Industry?new Color(.95f,.48f,.12f):new Color(.24f,.73f,.30f);
        float V3BlueHalf=>branchGrowth&&productionRules!=null?Mathf.Ceil(Mathf.Max(6,Asphalt(productionRules,Use.Link)*.5f+productionRules.pavement)):6;
        bool V3Inside(EstateBox box)=>Mathf.Abs(box.p.x)+box.Span(Vector2.right)<=mapHalf+.001f&&
            Mathf.Abs(box.p.y)+box.Span(Vector2.up)<=mapHeight+.001f;
        void V3Reject(string reason){v3Rejects.TryGetValue(reason,out int n);v3Rejects[reason]=n+1;}
        static void V3AddMetric(Dictionary<string,float> data,string key,float amount){data.TryGetValue(key,out float n);data[key]=n+amount;}
        static Vector2 V3Normal(Vector2 d)=>new Vector2(-d.y,d.x);
        // Squared distance over the full segments, including crossings and
        // collinear overlap. Sampled stations alone can miss a narrow wedge.
        static float V51SegmentDistanceSquared(Vector2 a,Vector2 b,Vector2 c,Vector2 d){
            float Cross2(Vector2 u,Vector2 v)=>u.x*v.y-u.y*v.x;
            float PointDistance(Vector2 p,Vector2 x,Vector2 y){
                var delta=y-x;
                float along=delta.sqrMagnitude>0?Mathf.Clamp01(Vector2.Dot(p-x,delta)/delta.sqrMagnitude):0;
                return (p-x-delta*along).sqrMagnitude;
            }
            var u=b-a;var v=d-c;
            float cross=Cross2(u,v);
            if(Mathf.Abs(cross)>.000001f){
                float t=Cross2(c-a,v)/cross,k=Cross2(c-a,u)/cross;
                if(t>=0&&t<=1&&k>=0&&k<=1)return 0;
            }
            return Mathf.Min(Mathf.Min(PointDistance(a,c,d),PointDistance(b,c,d)),
                Mathf.Min(PointDistance(c,a,b),PointDistance(d,a,b)));
        }
        // Compare actual oriented road reserves, not entrance spacing. Only
        // overlapping, roughly parallel runs compete for estate depth; opposing
        // spines that grow away from a common yellow route do not share a run.
        static bool ParallelSpinesTooClose(EstateBox a,EstateBox b,float separation){
            float alignment=Mathf.Abs(Vector2.Dot(a.u,b.u));
            if(alignment<.8660254f)return false; // within 30 degrees, either direction
            var delta=b.p-a.p;
            if(Mathf.Abs(Vector2.Dot(delta,a.u))>=a.x+b.x*alignment||
               Mathf.Abs(Vector2.Dot(delta,b.u))>=b.x+a.x*alignment)return false;
            // First eliminate distant strips on either lateral axis.
            if(Mathf.Abs(Vector2.Dot(delta,a.v))>=a.y+b.Span(a.v)+separation||
               Mathf.Abs(Vector2.Dot(delta,b.v))>=b.y+a.Span(b.v)+separation)return false;
            if(a.Hits(b,0))return true;
            // True edge-to-edge clearance of the two oriented rectangles,
            // including their ends. Reuse the full-segment distance calculation.
            Vector2 Corner(EstateBox box,int i)=>box.p+box.u*(i==0||i==3?-box.x:box.x)+
                box.v*(i<2?-box.y:box.y);
            float minimum=separation*separation;
            for(int i=0;i<4;i++)for(int j=0;j<4;j++)
                if(V51SegmentDistanceSquared(Corner(a,i),Corner(a,(i+1)%4),
                    Corner(b,j),Corner(b,(j+1)%4))<minimum)return true;
            return false;
        }
        static EstateBox V3Strip(Vector2 a,Vector2 b,float half,float end=0){
            return new EstateBox((a+b)*.5f,(b-a).normalized,(b-a).magnitude*.5f+end,half);
        }
        // Bound the actual mitre drawn by BuildStripJoins, including the
        // triangle beyond either segment's butt end.
        static bool V3JoinBox(Vector2 a,Vector2 p,Vector2 b,float half,out EstateBox box){
            var u=(p-a).normalized;var v=(b-p).normalized;
            float dot=Vector2.Dot(u,v),denom=1+dot;
            float reach=denom<.35f?0:half*Mathf.Abs(Vector2.Dot(V3Normal(v),u))/denom;
            box=new EstateBox(p,u,reach+.001f,half);
            return reach>.001f;
        }
        List<TownshipPlanner.EstatePattern> V3Group(System.Random rng){
            var groups=new List<WorkshopGroups.Group>();
            foreach(var p in tilePatterns)
                if(p.group!=null&&!groups.Contains(p.group))groups.Add(p.group);
            double total=0;foreach(var g in groups)total+=g.weight;
            if(total<=0)return new List<TownshipPlanner.EstatePattern>();
            double roll=rng.NextDouble()*total;
            var group=groups[groups.Count-1];
            foreach(var g in groups)if((roll-=g.weight)<0){group=g;break;}
            return tilePatterns.FindAll(p=>p.group==group);
        }
        int V3MaxDepth(List<TownshipPlanner.EstatePattern> pool){
            int depth=0;foreach(var p in pool)depth=Math.Max(depth,p.depth);return depth;
        }

        // Length and weight belong to actual authored units. A semi or terrace is
        // accepted atomically, including its full optional rear mask and side gap.
        bool V3Pack(Vector2 a,Vector2 b,int side,float offset,List<TownshipPlanner.EstatePattern> pool,
            System.Random rng,int group,LocalEstate estate,string metric,int chance,bool placeholder=false,Use zone=Use.Housing,float roadHalf=7,int roadKind=2,int rearDepth=0,bool probeOnly=false,EstateSpace probeAvoid=null,Action<EstateBox> probeFound=null,
            int firstLimit=-1,bool replaceRoadside=false,int occupiedFrontage=0)
        {
            float length=(b-a).magnitude;
            if(length<4)return false;
            void Reject(string reason){if(!probeOnly)V3Reject(branchGrowth&&metric!=null?metric+" · "+reason:reason);}
            void Rejected(EstateBox candidate,string reason){
                if(recordingReplay!=null&&!probeOnly)ReplayReject(candidate,metric==null?reason:metric+" · "+reason);
            }
            if(productionRules!=null){
                var roadUse=estate==null?(roadKind==4?Use.Local:roadKind==1?Use.Link:roadKind==3?Use.Arterial:Use.Secondary):estate.organic?(roadKind==1?Use.Link:Use.Local):roadHalf==6?Use.Link:Use.Local;
                float outside=Asphalt(productionRules,roadUse)*.5f+productionRules.pavement;
                if(outside>roadHalf)offset+=Mathf.Ceil(outside-roadHalf);
            }
            // Reverse the negative side so Normal(along) is always the rear, as in production.
            var along=(b-a)/length*side;var rear=V3Normal(along);
            var start=(side>0?a:b)+rear*offset;
            if(metric!=null){
                V3AddMetric(v3Eligible,metric,length);
                int depth=int.MaxValue;foreach(var p in pool)depth=Math.Min(depth,p.depth);
                if(depth<int.MaxValue)for(int i=0;i+1<=length;i++){
                    var test=new EstateBox(start+along*(i+.5f)+rear*(depth*.5f),along,.5f,depth*.5f);
                    if(V3Inside(test)&&!v3Water.Check(test)&&!v3Roads.Check(test)&&!v3Plots.Check(test))V3AddMetric(v3Usable,metric,1);
                }
            }
            int cursor=0,limit=Mathf.FloorToInt(length+.001f);
            bool continuous=branchGrowth&&zone==Use.Housing&&!placeholder;
            // The density slider becomes a contiguous occupied-frontage target,
            // rather than random holes between otherwise legal housing units.
            int packed=occupiedFrontage,target=continuous?Mathf.CeilToInt(limit*chance/100f):limit;
            var preferred=pool;
            if(continuous&&estate!=null&&pool.Count>0){
                int widest=0;foreach(var p in pool)widest=Math.Max(widest,p.width*p.min+2*p.gap);
                pool=new List<TownshipPlanner.EstatePattern>(preferred);
                foreach(var p in tilePatterns)
                    if(p.use==Use.Housing&&p.width*p.min+2*p.gap<widest&&
                        (rearDepth==0||p.depth==rearDepth)&&!pool.Contains(p))pool.Add(p);
            }
            // Reachable widths for complete units, including both side gaps.
            var fill=new int[limit+1];
            for(int n=1;n<=limit;n++){
                fill[n]=fill[n-1];
                foreach(var p in pool){
                    int width=p.width*p.min+2*p.gap;
                    if(width<=n)fill[n]=Math.Max(fill[n],width+fill[n-width]);
                }
            }
            while(cursor<limit&&(!continuous||packed<target)){
                if(firstLimit>=0&&packed==0&&cursor>firstLimit)break;
                var choices=new List<TownshipPlanner.EstatePattern>(pool.FindAll(p=>p.width*p.min+2*p.gap<=limit-cursor));
                if(placeholder&&choices.Count==0&&pool.Count==0){
                    int width=zone==Use.Shops?14:32,depth=zone==Use.Shops?20:38;
                    if(width>limit-cursor)break;
                    choices.Add(new TownshipPlanner.EstatePattern{width=width,depth=depth,core=depth,min=1,weight=1,use=zone});
                }
                if(choices.Count==0){Reject("No fitting catalogue unit");break;}
                bool placed=false,skipped=false;
                int attempts=0;
                string reason="Road or junction";
                while(choices.Count>0){
                    // Exhaust preferred types at this exact station before
                    // selecting narrower eligible units from other groups.
                    var candidates=continuous?choices.FindAll(p=>preferred.Contains(p)):choices;
                    if(candidates.Count==0)candidates=choices;
                    // First retain weighted variety; at the same edge, retry
                    // the narrowest complete eligible units before advancing.
                    if(continuous&&attempts++>0){
                        int narrow=int.MaxValue;
                        foreach(var p in candidates)narrow=Math.Min(narrow,p.width*p.min+2*p.gap);
                        candidates=candidates.FindAll(p=>p.width*p.min+2*p.gap==narrow);
                    }
                    double total=0;
                    double Weight(TownshipPlanner.EstatePattern p)=>(double)Math.Max(1,p.weight)*(estate==null?(p.group==null?100:p.group.weight*100):p.pair?tileMix:100-tileMix);
                    int remaining=limit-cursor;
                    int Yield(TownshipPlanner.EstatePattern p){
                        int width=p.width*p.min+2*p.gap;
                        return width+fill[remaining-width];
                    }
                    int best=0;foreach(var p in candidates)best=Math.Max(best,Yield(p));
                    double FitWeight(TownshipPlanner.EstatePattern p)=>Weight(p)/(1+best-Yield(p));
                    foreach(var p in candidates)total+=FitWeight(p);
                    if(total<=0){choices.RemoveAll(p=>candidates.Contains(p));reason="No weighted catalogue unit";continue;}
                    double pick=rng.NextDouble()*total;var choice=candidates.Find(p=>(pick-=FitWeight(p))<0);choices.Remove(choice);
                    var unit=new List<TownshipPlanner.EstatePattern>();
                    // Existing terrace compatibility signature and no three identical consecutive members.
                    for(int j=0;j<choice.min;){
                        var member=choice;
                        if(choice.edge!=null&&j>0){
                            var compatible=pool.FindAll(p=>p.group==choice.group&&p.edge==choice.edge&&p.pair==choice.pair&&p.min<=choice.min&&
                                (!choice.pair||p.asset!=unit[j-1].asset)&&
                                (choice.pair||j<2||p.asset!=unit[j-1].asset||p.asset!=unit[j-2].asset));
                            if(compatible.Count==0)break;
                            int weight=0;foreach(var p in compatible)weight+=p.weight;
                            int roll=rng.Next(weight);member=compatible.Find(p=>(roll-=p.weight)<0);
                        }
                        for(int k=0;k<(choice.pair?2:1);k++)unit.Add(member);
                        j+=choice.pair?2:1;
                    }
                    if(unit.Count!=choice.min){reason="Terrace compatibility";continue;}
                    int span=2*choice.gap;foreach(var p in unit)span+=p.width;
                    if(cursor+span>limit){reason="Unit width";continue;}
                    var batch=new List<V3Lot>();
                    var displaced=replaceRoadside&&!probeOnly?new HashSet<int>():null;
                    bool PlotBlocked(EstateBox box){
                        if(displaced==null)return v3Plots.Check(box);
                        return v3Plots.Check(box,filter:other=>{
                            if(provisionalReserves.TryGetValue(other,out int id)&&other.Hits(box,.001f)){
                                displaced.Add(id);return false;
                            }
                            return true;
                        });
                    }
                    // Maintain the authored facing frame but traverse both sides
                    // from the original junction outwards.
                    int station=continuous&&side<0?limit-cursor-span:cursor;
                    int at=station+choice.gap;
                    int maxDepth=0;foreach(var p in unit)maxDepth=Math.Max(maxDepth,p.depth);
                    // Include the setback/access strip and side gaps in the collision check.
                    float half=offset-roadHalf;
                    half=Mathf.Max(0,half);
                    var access=new EstateBox(start+along*(station+span*.5f)+rear*((maxDepth-half)*.5f),
                        along,span*.5f,(maxDepth+half)*.5f);
                    // The full unit may have differing depths. Check each plot separately;
                    // the rectangular apron alone must be clear across the entire frontage.
                    var apron=new EstateBox(start+along*(station+span*.5f)-rear*(half*.5f),along,span*.5f,half*.5f);
                    if(!V3Inside(access)){reason="Map edge";Rejected(access,reason);continue;}
                    if(probeAvoid!=null&&probeAvoid.Check(access))continue;
                    if(half>.001f&&(v3Roads.Check(apron)||v3Water.Check(apron)||PlotBlocked(apron))){reason="Access or junction";Rejected(access,reason);continue;}
                    foreach(var p in unit){
                        bool mirror=p.pair&&((batch.Count%2==1)^p.mirror);
                        var lot=new V3Lot{gap=choice.gap,offset=offset,sourceHalf=roadHalf,p=start+along*at,along=along,rear=rear,width=p.width,depth=p.depth,core=p.core,
                            mirror=mirror,party=p.pair?(batch.Count%2==0?1:-1):0,group=p.group==null?group:GroupIndex(p.group.title),unit=Math.Max(v3NextUnit,v3Lots.Count)+1,metric=metric,use=p.use,asset=p.asset,estate=estate,footprint=p.footprint,roadKind=roadKind};
                        var box=lot.Box;
                        var chunk=(p.asset,Mathf.FloorToInt((box.p.x+mapHalf)/125),Mathf.FloorToInt((box.p.y+mapHeight)/125));
                        v3Counts.TryGetValue(chunk,out int used);
                        if(p.asset&&(p.asset.uniquePerChunk&&used+batch.FindAll(l=>l.asset==p.asset&&
                            Mathf.FloorToInt((l.Box.p.x+mapHalf)/125)==chunk.Item2&&Mathf.FloorToInt((l.Box.p.y+mapHeight)/125)==chunk.Item3).Count>0||
                            p.maximum>0&&v3Lots.FindAll(l=>l.asset==p.asset).Count+batch.FindAll(l=>l.asset==p.asset).Count>=p.maximum)){
                            reason="Template limit";break;
                        }
                        if(!V3Inside(box)){reason="Map edge";break;}
                        if(v3Water.Check(box)){reason="Water clearance";break;}
                        if(v3Roads.Check(box)){reason="Road or junction";break;}
                        if(PlotBlocked(box)){reason="Protected plot";break;}
                        if(estate!=null&&tileSeparation>0&&v3EarlierEstatePlots.Check(new EstateBox(box.p,box.u,box.x+tileSeparation,box.y+tileSeparation))){
                            reason="Estate separation";break;
                        }
                        if(estate!=null&&!estate.V3Free(lot)){reason="Local grid";break;}
                        batch.Add(lot);at+=p.width;
                    }
                    if(batch.Count!=unit.Count){Rejected(access,reason);continue;}
                    if(choice.gap>0){
                        var leftGap=new EstateBox(start+along*(station+choice.gap*.5f)+rear*(maxDepth*.5f),along,choice.gap*.5f,maxDepth*.5f);
                        var rightGap=new EstateBox(start+along*(station+span-choice.gap*.5f)+rear*(maxDepth*.5f),along,choice.gap*.5f,maxDepth*.5f);
                        if(v3Water.Check(leftGap)||v3Roads.Check(leftGap)||PlotBlocked(leftGap)||
                            v3Water.Check(rightGap)||v3Roads.Check(rightGap)||PlotBlocked(rightGap)){reason="Authored side gap";Rejected(access,reason);continue;}
                    }
                    if(probeOnly){probeFound?.Invoke(access);return true;}
                    if(!continuous&&chance<100&&rng.Next(100)>=chance){cursor+=span;skipped=true;break;}
                    if(displaced!=null&&displaced.Count>0){
                        // Validate every member and side/access reserve first.
                        // Replace only if the new complete unit increases homes;
                        // otherwise the original units remain entirely untouched.
                        int oldHomes=v3Lots.FindAll(l=>displaced.Contains(l.unit)).Count;
                        if(batch.Count<=oldHomes){Rejected(access,"Replacement would not increase housing");continue;}
                        RemoveProvisional(displaced);
                    }
                    int reserveFirst=v3Plots.all.Count;
                    if(choice.gap>0){
                        foreach(float x in new[]{station+choice.gap*.5f,station+span-choice.gap*.5f}){
                            var gap=new EstateBox(start+along*x+rear*(maxDepth*.5f),along,choice.gap*.5f,maxDepth*.5f);
                            v3Plots.Add(gap);tileSpace.Add(gap);
                        }
                    }
                    if(half>.001f){v3Plots.Add(apron);tileSpace.Add(apron);}
                    foreach(var lot in batch){
                        var box=lot.Box;
                        v3Plots.Add(box);tileSpace.Add(box);v3Lots.Add(lot);v3Used+=lot.width*lot.depth;
                        var chunk=(lot.asset,Mathf.FloorToInt((box.p.x+mapHalf)/125),Mathf.FloorToInt((box.p.y+mapHeight)/125));
                        v3Counts.TryGetValue(chunk,out int n);v3Counts[chunk]=n+1;
                        if(estate!=null){estate.V3Mark(lot,v3Lots.Count,tileSetback);estate.plotCount++;}
                    }
                    if(estate!=null&&choice.pair)estate.pairs+=batch.Count/2;
                    v3NextUnit=Math.Max(batch[0].unit,v3Lots.Count);
                    if(branchGrowth&&estate==null&&zone==Use.Housing&&(roadKind==2||roadKind==3)){
                        var boxes=v3Plots.all.GetRange(reserveFirst,v3Plots.all.Count-reserveFirst);
                        provisionalRoadside[batch[0].unit]=boxes;
                        foreach(var box in boxes)provisionalReserves[box]=batch[0].unit;
                    }
                    ReplayPlots(batch,reserveFirst);
                    if(replaceRoadside)V5Lots(0,v3Lots.Count);
                    if(metric!=null)V3AddMetric(v3Filled,metric,span-2*choice.gap);
                    packed+=span;cursor+=span;placed=true;break;
                }
                if(!placed&&!skipped){Reject(reason);cursor++;}
            }
            return packed>occupiedFrontage;
        }

        // Capture continuous routes before the preview splits them into drawing strips.
        List<Route> productionRoutes;
        Route pendingSpan;
        Rules productionRules;
        Route CaptureRoute(List<Vector2> path,Use use,bool turn=false,bool squareEnd=false,Route existing=null){
            if(productionRoutes==null)return null;
            var shift=Vector2.one*mapHalf;
            var route=existing??pendingSpan??new Route{use=use};
            pendingSpan=null;
            route.plainLocalEnd=use==Use.Local&&!turn;
            route.squareEnd=squareEnd;
            var points=new List<Vector2>{path[0]+shift};
            for(int i=1;i<path.Count;i++){
                var a=path[i-1];var b=path[i];
                if((b-a).sqrMagnitude<.000001f)continue;
                // Keep long spines visible to the metre mask and chunk slicer.
                int steps=Mathf.Max(1,Mathf.CeilToInt((b-a).magnitude/4));
                for(int j=1;j<=steps;j++)points.Add(Vector2.Lerp(a,b,j/(float)steps)+shift);
            }
            route.points=points.ToArray();
            if(existing==null&&points.Count>1)productionRoutes.Add(route);
            return route;
        }

        void GenerateLocalEstatesV3(bool experimentalV4)
        {
            localLinks.Clear();woods.Clear();districts.Clear();tileBanks.Clear();tileBridges.Clear();
            v3Lots.Clear();v3Zones.Clear();provisionalRoadside.Clear();provisionalReserves.Clear();v3NextUnit=0;tileCatalogueAudit.Clear();v3Seams.Clear();v3Rejects.Clear();v3Eligible.Clear();v3Filled.Clear();v3Usable.Clear();v3Counts.Clear();
            // Single-precision rotated coordinates need a millimetre seam
            // tolerance at kilometre offsets. V2.1 keeps its original epsilon.
            tileSpace=new EstateSpace(.001f);v3Roads=new EstateSpace(.001f);v3Water=new EstateSpace(.001f);v3Plots=new EstateSpace(.001f);v3EarlierEstatePlots=new EstateSpace(.001f);v3Arterials=new EstateSpace(-.01f);v3LocalRoads=new EstateSpace(.001f);
            if(branchGrowth){
                v6PreviewMain=v6MainTarget;v6PreviewYellow=v6YellowTarget;
                v6PreviewBlue=v6BlueTarget;v6PreviewStreet=v6StreetTarget;
            }
            v3Used=0;v3Developable=0;v3AcceptedOverlaps=0;v3MainCount=0;v3SecondaryCount=0;tileV3Notice=null;
            var opt=setup?.catalogue!=null&&setup.catalogue.Length>0?setup:baked?baked.settings:setup;
            if(branchGrowth&&productionRoutes==null)opt=V6ExperimentalOptions(opt);
            tilePatterns.Clear();tilePatterns.AddRange(TownshipPlanner.EstatePatterns(opt,tileAssigned,tileCatalogueAudit,productionGroups));
            var missing=new List<string>();
            for(int i=0;i<4;i++){
                int g=i;
                if(!tilePatterns.Exists(p=>p.group!=null&&GroupIndex(p.group.title)==g))missing.Add(productionGroups==null?GroupName(g):productionGroups[g]);
            }
            if(missing.Count>0)tileV3Notice="No eligible published templates for "+string.Join(", ",missing)+". Check Workshop groups, catalogue and weights.";
            var rng=new System.Random(tileSeed);
            float Range(float a,float b)=>a+(b-a)*(float)rng.NextDouble();
            mapHalf=mapHeight=tileMapSize*.5f;
            TownshipPlanner crossing=null;tileRiver=null;
            ReplayStage("River");

            if(tileWater){
                var rules=new Rules{chunksAcross=tileMapSize/125,enableRiver=true,seed=tileSeed,riverWidth=tileWidth,meanderStrength=tileMeander,
                    arterialWidth=20,secondaryWidth=14,pavement=0,rounding=0};
                crossing=new TownshipPlanner(rules);tileOrigin=Vector2.one*(rules.Size*.5f);tileRiver=crossing.PreviewBanks;
                for(float y=-mapHeight;y<=mapHeight;y+=TownshipRiver.Step){
                    var banks=tileRiver.Banks(y+tileOrigin.y);
                    var l=new Vector2(banks.x-tileOrigin.x,y);var r=new Vector2(banks.y-tileOrigin.x,y);
                    if(tileBanks.Count>0){
                        var prev=tileBanks[tileBanks.Count-1];
                        float lo=Mathf.Min(l.x,prev.left.x),hi=Mathf.Max(r.x,prev.right.x);
                        var wet=new EstateBox(new Vector2((lo+hi)*.5f,y-2.5f),Vector2.right,(hi-lo)*.5f,2.5f);
                        var buffer=new EstateBox(wet.p,Vector2.right,wet.x+tileBankClearance,wet.y+tileBankClearance);
                        v3Water.Add(buffer);tileSpace.Add(buffer);
                    }
                    tileBanks.Add((l,r));
                }
            }
            if(tileWater)ReplayRiver();
            // Map coordinates are centred on zero. Test the actual polyline,
            // including the interior of each segment, against 15% of full width.
            bool PassesCentre(List<Vector2> path){
                float radius=tileMapSize*.15f;
                for(int i=1;i<path.Count;i++){
                    var a=path[i-1];var d=path[i]-a;
                    float t=d.sqrMagnitude>0?Mathf.Clamp01(-Vector2.Dot(a,d)/d.sqrMagnitude):0;
                    if((a+d*t).sqrMagnitude<=radius*radius)return true;
                }
                return false;
            }
            bool Cross(List<Vector2> path,Use use,bool requireCentre=false){
                if(!tileWater)return true;
                var dense=new List<Vector2>{path[0]+tileOrigin};
                for(int i=1;i<path.Count;i++){
                    int steps=Mathf.Max(1,Mathf.CeilToInt((path[i]-path[i-1]).magnitude/6));
                    for(int j=1;j<=steps;j++)dense.Add(Vector2.Lerp(path[i-1],path[i],j/(float)steps)+tileOrigin);
                }
                if(!crossing.PreviewSpan(dense,use,out var route))return false;
                if(!route.HasBridge){
                    for(int k=1;k<path.Count;k++)if(v3Water.Check(V3Strip(path[k-1],path[k],use==Use.Arterial?10:7)))return false;
                    return true;
                }
                var from=route.bridgeStart-tileOrigin;var to=route.bridgeEnd-tileOrigin;
                var deck=V3Strip(from,to,use==Use.Arterial?15:12,4);
                if(tileBridges.Exists(b=>b.Hits(deck)))return false;
                // Station order, not world X, defines the replacement span.
                int Nearest(Vector2 p){
                    int best=0;float distance=float.PositiveInfinity;
                    for(int k=0;k<path.Count;k++){float d=(path[k]-p).sqrMagnitude;if(d<distance){distance=d;best=k;}}
                    return best;
                }
                int first=Nearest(from),last=Nearest(to);
                if(first>last)return false;
                while(first>0&&Vector2.Dot(path[first]-from,(to-from).normalized)>=0)first--;
                while(last<path.Count-1&&Vector2.Dot(path[last]-to,(to-from).normalized)<=0)last++;
                if(first>=last)return false;
                path.RemoveRange(first+1,last-first-1);path.Insert(first+1,from);path.Insert(first+2,to);
                // Bridge straightening can move the route. Reject before reserving
                // any geometry if the finished first trunk misses the centre.
                if(requireCentre&&!PassesCentre(path))return false;
                if(productionRoutes!=null)pendingSpan=route;
                tileBridges.Add(deck);tileSpace.Add(deck);v3Roads.Add(deck);if(use==Use.Arterial)v3Arterials.Add(deck);return true;
            }
            bool Inside(Vector2 p)=>Mathf.Abs(p.x)<=mapHalf&&Mathf.Abs(p.y)<=mapHeight;
            float Exit(Vector2 p,Vector2 d){
                float x=Mathf.Abs(d.x)<.0001f?float.PositiveInfinity:((d.x>0?mapHalf:-mapHalf)-p.x)/d.x;
                float y=Mathf.Abs(d.y)<.0001f?float.PositiveInfinity:((d.y>0?mapHeight:-mapHeight)-p.y)/d.y;
                return Mathf.Min(x,y);
            }
            void Link(Vector2 a,Vector2 b,int kind){
                if((b-a).sqrMagnitude<.001f)return;
                float half=kind==3?10:kind==2?7:kind==4?5:6;
                var box=V3Strip(a,b,half);
                tileSpace.Add(box);v3Roads.Add(box);localLinks.Add((a,b,kind));
                if(kind==3)v3Arterials.Add(V3Strip(a,b,half+.05f,.05f));
                if(kind==1||kind==4)v3LocalRoads.Add(box);
            }
            void Path(List<Vector2> path,int kind){
                var use=kind==3?Use.Arterial:kind==2?Use.Secondary:kind==4?Use.Local:Use.Link;
                var captured=CaptureRoute(path,use);
                int reserveFirst=v3Roads.all.Count;
                for(int i=1;i<path.Count;i++)Link(path[i-1],path[i],kind);
                float half=kind==3?10:kind==2?7:kind==4?5:6;
                for(int i=1;i+1<path.Count;i++)if(V3JoinBox(path[i-1],path[i],path[i+1],half,out var join)){
                    tileSpace.Add(join);v3Roads.Add(join);
                    if(kind==3)v3Arterials.Add(new EstateBox(join.p,join.u,join.x+.05f,join.y+.05f));
                }
                if(recordingReplay!=null)ReplayRoad(use,path.ToArray(),reserveFirst,
                    captured!=null&&captured.HasBridge?tileBridges[tileBridges.Count-1]:(EstateBox?)null);
            }
            ReplayStage("Orange A-roads");
            var trunks=new List<List<Vector2>>();
            int mainTarget=branchGrowth?v6MainTarget:tileMains;
            for(int m=0;m<mainTarget;m++){
                // Choose opposite edges independently of the bearing. Prefer the
                // other axis for the second route; retry if river/bridge geometry rejects it.
                bool vertical=m==1&&trunks.Count>0?Mathf.Abs(trunks[0][0].x)>=mapHalf-.01f:rng.Next(2)==0;
                bool requireCentre=trunks.Count==0;
                for(int attempt=0;attempt<48;attempt++){
                    bool ns=attempt<24?vertical:!vertical;
                    float edge=mapHalf*.86f;
                    float start=Range(-edge,edge);
                    // Bias only the first trunk's endpoint sampling toward the
                    // centre; bearing, edge pair and curve remain seeded.
                    float corridor=tileMapSize*.15f;
                    float end=requireCentre?Range(Mathf.Max(-edge,-start-2*corridor),Mathf.Min(edge,-start+2*corridor)):Range(-edge,edge);
                    var a=ns?new Vector2(start,-mapHalf):new Vector2(-mapHalf,start);
                    var b=ns?new Vector2(end,mapHalf):new Vector2(mapHalf,end);
                    var dir=(b-a).normalized;
                    if(trunks.Exists(t=>Mathf.Abs(Vector2.Dot(dir,(t[t.Count-1]-t[0]).normalized))>.975f))continue;
                    int steps=Mathf.Max(2,Mathf.CeilToInt((b-a).magnitude/34));
                    float phase=Range(0,6.28f),bend=Range(25,75)*tileMainCurve*Mathf.Min(1,mapHalf/500);
                    var path=new List<Vector2>();
                    for(int j=0;j<=steps;j++){
                        float t=j/(float)steps;var p=Vector2.Lerp(a,b,t);
                        if(j!=0&&j!=steps){
                            p+=V3Normal(dir)*(bend*Mathf.Sin(t*Mathf.PI)*Mathf.Sin(t*7+phase));
                            p.x=Mathf.Clamp(p.x,-mapHalf+1,mapHalf-1);p.y=Mathf.Clamp(p.y,-mapHeight+1,mapHeight-1);
                        }
                        path.Add(p);
                    }
                    bool crossesBridge=false;
                    for(int j=1;j<path.Count;j++)if(tileBridges.Exists(deck=>deck.Hits(V3Strip(path[j-1],path[j],10)))){crossesBridge=true;break;}
                    if(crossesBridge||(requireCentre&&!PassesCentre(path))||!Cross(path,Use.Arterial,requireCentre))continue;
                    trunks.Add(path);Path(path,3);v3MainCount++;break;
                }
            }
            if(v3MainCount<mainTarget)tileV3Notice=(tileV3Notice??"")+" Some A-roads could not find a valid boundary/bridge alignment.";
            bool Intersection(Vector2 a,Vector2 b,Vector2 c,Vector2 d,out float t){
                var u=b-a;var v=d-c;
                float cross=u.x*v.y-u.y*v.x;
                t=0;if(Mathf.Abs(cross)<.00001f)return false;
                var diff=c-a;t=(diff.x*v.y-diff.y*v.x)/cross;
                float s=(diff.x*u.y-diff.y*u.x)/cross;
                return t>.005f&&t<=1&&s>=0&&s<=1;
            }
            // Explicit shared centreline nodes at every A-road crossing. Reservations
            // remain the original continuous road strips, not shortened fragments.
            var mainLines=localLinks.FindAll(l=>l.kind==3);
            var cuts=new List<(float t,Vector2 p)>[mainLines.Count];
            for(int i=0;i<cuts.Length;i++)cuts[i]=new List<(float,Vector2)>{(0,mainLines[i].a),(1,mainLines[i].b)};
            for(int i=0;i<mainLines.Count;i++)for(int j=i+1;j<mainLines.Count;j++){
                var a=mainLines[i];var b=mainLines[j];
                var v=a.b-a.a;var w=b.b-b.a;float cross=v.x*w.y-v.y*w.x;
                if(Mathf.Abs(cross)<.00001f)continue;
                var diff=b.a-a.a;float t=(diff.x*w.y-diff.y*w.x)/cross,u=(diff.x*v.y-diff.y*v.x)/cross;
                if(t<0||t>1||u<0||u>1)continue;
                var p=Vector2.Lerp(a.a,a.b,t);
                cuts[i].Add((t,p));cuts[j].Add((u,p));
            }
            localLinks.RemoveAll(l=>l.kind==3);
            foreach(var list in cuts){
                list.Sort((a,b)=>a.t.CompareTo(b.t));var prev=list[0].p;
                for(int i=1;i<list.Count;i++)if((list[i].p-prev).sqrMagnitude>.000001f){
                    localLinks.Add((prev,list[i].p,3));prev=list[i].p;
                }
            }
            // Secondary roads start on real A-road stations, with independent
            // bearings and connections at the first genuine geometric intersection.
            ReplayStage("Yellow secondary roads");
            var secondaries=new List<List<Vector2>>();
            if(experimentalV4)v4YellowRoads=new EstateSpace(-.001f);
            // Walk each main route in its own forward direction. The preferred
            // side changes only after a route is actually accepted, never after
            // a rejected bearing or station. Keep round-robin fairness across mains.
            IEnumerable<(int main,int station,int side)> BranchStations(){
                if(!branchGrowth){
                    if(trunks.Count>0)for(int j=0;j<tileCount*2;j++){
                        int target=j/2,owner=target%trunks.Count;var trunk=trunks[owner];
                        int station=Mathf.Clamp(Mathf.RoundToInt((trunk.Count-1)*(.08f+.84f*((target/trunks.Count+.5f+(j%2==0?-.16f:.16f))/(Mathf.Ceil(tileCount/(float)trunks.Count))))),1,trunk.Count-2);
                        yield return (owner,station,j%2==0?1:-1);
                    }
                    yield break;
                }
                v6YellowAccepted=new int[trunks.Count];
                var preferred=new int[trunks.Count];var last=new int[trunks.Count];
                var exhausted=new bool[trunks.Count];
                for(int m=0;m<trunks.Count;m++)preferred[m]=rng.Next(2)*2-1;
                for(int slot=0;slot<v6YellowTarget;slot++)for(int m=0;m<trunks.Count;m++){
                    if(exhausted[m]||v6YellowAccepted[m]>=v6YellowTarget)continue;
                    int before=v6YellowAccepted[m],count=trunks[m].Count;
                    // Seeded jitter within the target interval avoids identical,
                    // evenly-spaced or opposing junction stations.
                    float pitch=(count-1)/(float)Math.Max(1,v6YellowTarget);
                    float centre=Mathf.Max(last[m]+1,(before+.5f+Range(-.28f,.28f))*pitch);
                    var nodes=new List<int>();
                    for(int n=last[m]+1;n<count-1;n++)nodes.Add(n);
                    nodes.Sort((x,y)=>{
                        int c=Mathf.Abs(x-centre).CompareTo(Mathf.Abs(y-centre));
                        return c!=0?c:x.CompareTo(y);
                    });
                    // Exhaust nearby legal alternatives on the preferred side
                    // before falling back. Widen the search if neither side fits.
                    int window=Math.Max(3,Mathf.CeilToInt(pitch));
                    for(int from=0;from<nodes.Count&&v6YellowAccepted[m]==before;from+=window){
                        int to=Math.Min(nodes.Count,from+window);
                        foreach(int side in new[]{preferred[m],-preferred[m]}){
                            for(int pass=0;pass<2&&v6YellowAccepted[m]==before;pass++)
                                for(int i=from;i<to&&v6YellowAccepted[m]==before;i++){
                                    yield return (m,nodes[i],side);
                                    if(v6YellowAccepted[m]>before){
                                        last[m]=nodes[i];preferred[m]=-side;
                                    }
                                }
                            if(v6YellowAccepted[m]>before)break;
                        }
                    }
                    if(v6YellowAccepted[m]==before)exhausted[m]=true;
                }
            }
            foreach(var candidate in BranchStations()){
                var trunk=trunks[candidate.main];int station=candidate.station;
                var start=trunk[station];var tangent=(trunk[station+1]-trunk[station-1]).normalized;
                int side=candidate.side;
                float angle=Range(tileAngleMin,tileAngleMax)*Mathf.Deg2Rad;
                var dir=tangent*Mathf.Cos(angle)+V3Normal(tangent)*(side*Mathf.Sin(angle));
                // Prefer an outward approach if the first developable station
                // would otherwise hug another main road. Keep the same junction.
                float Clearance(Vector2 heading){
                    float score=100;
                    foreach(var l in localLinks)if(l.kind==3){
                        var v=l.b-l.a;
                        foreach(float step in new[]{36f,72f}){
                            var delta=start+heading*step-l.a;
                            score=Mathf.Min(score,(delta-v*Mathf.Clamp01(Vector2.Dot(delta,v)/v.sqrMagnitude)).magnitude);
                        }
                    }
                    return score;
                }
                float bestExit=Clearance(dir);
                if(bestExit<30)foreach(int bearing in new[]{Mathf.Clamp(90,tileAngleMin,tileAngleMax),tileAngleMin,tileAngleMax}){
                    float theta=bearing*Mathf.Deg2Rad;
                    var alternative=tangent*Mathf.Cos(theta)+V3Normal(tangent)*(side*Mathf.Sin(theta));
                    float score=Clearance(alternative);
                    if(score>bestExit&&Exit(start,alternative)>70){dir=alternative;bestExit=score;}
                }
                float wanted=tileReach*Range(.75f,1.15f),boundary=Exit(start,dir);
                float reach=branchGrowth?(boundary<=wanted*1.35f?boundary:Mathf.Min(wanted,boundary)):
                    Mathf.Min(wanted,boundary-8);
                if(reach<58){if(branchGrowth)V3Reject("V6 secondary: insufficient forward length");continue;}
                var path=new List<Vector2>{start};
                int steps=Mathf.Max(2,Mathf.CeilToInt(reach/42));
                float bend=Range(-45,45)*tileYellowCurve;
                if(Clearance((dir+V3Normal(dir)*(bend*Mathf.PI/reach)).normalized)<26)
                    bend*=.25f;
                for(int k=1;k<=steps;k++){
                    float t=k/(float)steps;
                    var p=start+dir*(reach*t)+V3Normal(dir)*(bend*Mathf.Sin(t*Mathf.PI));
                    if(branchGrowth&&k==steps&&Mathf.Abs(reach-boundary)<.001f)
                        p=new Vector2(Mathf.Clamp(p.x,-mapHalf,mapHalf),Mathf.Clamp(p.y,-mapHeight,mapHeight));
                    if(!Inside(p))break;
                    var last=path[path.Count-1];float nearest=2;
                    foreach(var line in localLinks){
                        if(line.kind<2)continue;
                        if(experimentalV4&&line.kind==2)continue;
                        if(Intersection(last,p,line.a,line.b,out float hit)&&hit<nearest)nearest=hit;
                    }
                    if(nearest<=1){path.Add(Vector2.Lerp(last,p,nearest));break;}
                    path.Add(p);
                }
                if(path.Count<2||(path[path.Count-1]-start).magnitude<55){if(branchGrowth)V3Reject("V6 secondary: blocked or too short");continue;}
                // If a through crossing fails bridge validation, retain the valid dry approach.
                if(!branchGrowth&&secondaries.Exists(p=>(p[0]-start).magnitude<Mathf.Max(22,tileSpacing*.13f)&&Vector2.Dot((p[1]-p[0]).normalized,(path[1]-start).normalized)>.75f))continue;
                bool YellowClear(){
                    if(!experimentalV4)return true;
                    int separation=branchGrowth?v6YellowSeparation:v51YellowSeparation;
                    if(organicGrowth&&separation>0){
                        float minimum=(float)separation*separation;
                        foreach(var existing in secondaries)
                            for(int k=1;k<path.Count;k++)
                                for(int n=1;n<existing.Count;n++)
                                    if(V51SegmentDistanceSquared(path[k-1],path[k],existing[n-1],existing[n])<minimum){
                                        V3Reject(branchGrowth?"V6 secondary: minimum separation":"V5.1 secondary: minimum separation");return false;
                                    }
                    }
                    for(int k=1;k<path.Count;k++){
                        var strip=V3Strip(path[k-1],path[k],7.05f,.05f);
                        if(v4YellowRoads.Check(strip)){if(branchGrowth)V3Reject("V6 secondary: yellow junction or overlap");return false;}
                    }
                    for(int k=1;k+1<path.Count;k++)
                        if(V3JoinBox(path[k-1],path[k],path[k+1],7.05f,out var join)&&v4YellowRoads.Check(join))return false;
                    return true;
                }
                if(!YellowClear())continue;
                int bridgeCount=tileBridges.Count,spaceCount=tileSpace.all.Count,roadCount=v3Roads.all.Count;
                if(!Cross(path,Use.Secondary)){
                    int k=1;while(k<path.Count&&!v3Water.Check(V3Strip(path[k-1],path[k],7,1)))k++;
                    path.RemoveRange(k,path.Count-k);
                    if(path.Count<2||(path[path.Count-1]-start).magnitude<55){if(branchGrowth)V3Reject("V6 secondary: river crossing unavailable");continue;}
                }
                if(!YellowClear()){
                    tileBridges.RemoveRange(bridgeCount,tileBridges.Count-bridgeCount);
                    tileSpace.Restore(spaceCount);v3Roads.Restore(roadCount);pendingSpan=null;
                    continue;
                }
                if(experimentalV4){
                    for(int k=1;k<path.Count;k++)v4YellowRoads.Add(V3Strip(path[k-1],path[k],7.05f,.05f));
                    for(int k=1;k+1<path.Count;k++)
                        if(V3JoinBox(path[k-1],path[k],path[k+1],7.05f,out var join))v4YellowRoads.Add(join);
                    for(int k=bridgeCount;k<tileBridges.Count;k++)v4YellowRoads.Add(tileBridges[k]);
                }
                int firstLink=localLinks.Count;
                secondaries.Add(path);Path(path,2);v3SecondaryCount++;
                if(branchGrowth){v6YellowAccepted[candidate.main]++;V5Feeder(firstLink);}
            }
            if(branchGrowth)foreach(int count in v6YellowAccepted)if(count<v6YellowTarget)
                V3Reject("V6 main: available legal secondary routes exhausted");
            // Reserve commercial and industrial frontage first, using existing templates
            // or clearly marked diagnostic placeholders when a category is absent.
            var housing=tilePatterns.FindAll(p=>p.use==Use.Housing);
            var yellow=localLinks.FindAll(l=>l.kind==2);
            var zoneLines=new HashSet<(Vector2,Vector2,int)>();
            bool TradingGrid(V3Zone zone,List<TownshipPlanner.EstatePattern> pool,
                Vector2 centre,Vector2 dir,int radius,int frontage,int density){
                if(pool.Count==0)return false;
                int depth=V3MaxDepth(pool),width=int.MaxValue;
                foreach(var p in pool)width=Math.Min(width,p.width*p.min+2*p.gap);
                int target=Math.Min(radius*2,Math.Max(frontage,2*width+35));
                var cross=V3Normal(dir);
                // A 12 m feeder reserve includes pavements and yard entrances.
                bool Free(Vector2 a,Vector2 b,float half){
                    var box=V3Strip(a,b,half,1);
                    return V3Inside(box)&&!tileSpace.Check(box);
                }
                if(v3Arterials.Check(V3Strip(centre,centre+dir*10,6))||!V3Inside(V3Strip(centre,centre+dir*10,6))||v3Water.Check(V3Strip(centre,centre+dir*10,6))||
                    v3Plots.Check(V3Strip(centre,centre+dir*10,6)))return false;
                int reach=10;
                while(reach+2<=target&&Free(centre+dir*10,centre+dir*(reach+2),6))reach+=2;
                if(reach<width+24)return false;
                if(experimentalV4){
                    var access=V3Strip(centre,centre+dir*reach,6);
                    foreach(var l in localLinks){
                        if(l.kind==2){
                            var delta=l.b-l.a;
                            float t=Mathf.Clamp01(Vector2.Dot(centre-l.a,delta)/delta.sqrMagnitude);
                            if((centre-l.a-delta*t).sqrMagnitude<.0001f)continue;
                        }
                        if(access.Hits(V3Strip(l.a,l.b,l.kind==3?10:l.kind==2?7:l.kind==4?5:6),-.001f))return false;
                    }
                }
                var streets=new List<(Vector2 a,Vector2 b)>();
                for(int at=depth+18;at<=reach-8;at+=2*(depth+7)){
                    var junction=centre+dir*at;
                    for(int side=-1;side<=1;side+=2){
                        var heading=cross*side;
                        int run=8;
                        while(run+2<=radius&&Free(junction+heading*8,junction+heading*(run+2),6))run+=2;
                        if(run<width+10)continue;
                        if(experimentalV4&&(v3Arterials.Check(V3Strip(junction,junction+heading*run,5,5))||
                            v4YellowRoads.Check(V3Strip(junction,junction+heading*run,5.05f,5.05f))))continue;
                        bool room=false;
                        foreach(var p in pool){
                            int span=p.width*p.min+2*p.gap;
                            if(span+9>run)continue;
                            foreach(int sign in new[]{-1,1}){
                                var box=new EstateBox(junction+heading*(9+span*.5f)+dir*sign*(7+p.depth*.5f),heading,span*.5f,p.depth*.5f);
                                if(V3Inside(box)&&!tileSpace.Check(box)){room=true;break;}
                            }
                            if(room)break;
                        }
                        if(room)streets.Add((junction,junction+heading*run));
                    }
                }
                if(streets.Count==0)return false;
                streets.Add((centre,centre+dir*reach));
                int world=tileSpace.all.Count,main=v3Roads.all.Count,local=v3LocalRoads.all.Count;
                int links=localLinks.Count,paths=productionRoutes?.Count??0;
                var replayMark=ReplayMark();
                for(int i=0;i<streets.Count;i++){
                    var road=streets[i];
                    Path(new List<Vector2>{road.a,road.b},experimentalV4&&i<streets.Count-1?4:1);
                }
                int first=v3Lots.Count;
                for(int i=0;i<streets.Count;i++)for(int side=-1;side<=1;side+=2){
                    var road=streets[i];bool internalStreet=experimentalV4&&i<streets.Count-1;
                    V3Pack(road.a,road.b,side,7,pool,rng,-1,null,null,density,false,Use.Industry,internalStreet?5:6,internalStreet?4:1);
                }
                if(v3Lots.Count==first){
                    tileSpace.Restore(world);v3Roads.Restore(main);v3LocalRoads.Restore(local);
                    localLinks.RemoveRange(links,localLinks.Count-links);
                    if(productionRoutes!=null)productionRoutes.RemoveRange(paths,productionRoutes.Count-paths);
                    ReplayRollback(replayMark);
                    return false;
                }
                if(branchGrowth){V5Feeder(links);V5Lots(first,v3Lots.Count);}
                zone.anchor=centre+dir*(reach*.5f);
                for(int i=first;i<v3Lots.Count;i++)zone.lots.Add(v3Lots[i]);
                return zone.lots.Count>0;
            }
            void Zone(Use use,int sites,int density,int frontage,int radius){
                if(density==0)return;
                var sorted=new List<(Vector2 a,Vector2 b,int kind)>(yellow);
                float Score((Vector2 a,Vector2 b,int kind) l){
                    var p=(l.a+l.b)*.5f;
                    return use==Use.Shops?p.sqrMagnitude:Mathf.Abs(p.magnitude-mapHalf*.69f)*100+Mathf.Abs(p.y)*3;
                }
                sorted.Sort((a,b)=>Score(a).CompareTo(Score(b)));
                var authored=tilePatterns.FindAll(p=>p.use==use);
                for(int site=0;site<sites;site++){
                    var zone=new V3Zone{use=use,name=use==Use.Shops?"High street":$"Industrial estate {site+1}"};
                    float occupied=0;
                    if(use==Use.Industry&&authored.Count>0){
                        foreach(var l in sorted){
                            var centre=(l.a+l.b)*.5f;
                            if(v3Zones.Exists(z=>(centre-z.anchor).magnitude<radius))continue;
                            var dir=V3Normal((l.b-l.a).normalized);
                            if(TradingGrid(zone,authored,centre,dir,radius,frontage,density)||
                               TradingGrid(zone,authored,centre,-dir,radius,frontage,density))break;
                        }
                    }
                    for(int fallback=0;fallback<2&&zone.lots.Count==0;fallback++){
                        var pool=fallback==0?authored:new List<TownshipPlanner.EstatePattern>();
                        if(fallback==1&&authored.Count==0)break;
                        zone.reason=pool.Count==0?(authored.Count==0?"No eligible published templates; see catalogue diagnostics.":"No eligible authored unit fitted accessible frontage.") : null;
                        foreach(var l in sorted){
                            var centre=(l.a+l.b)*.5f;
                            if(zone.lots.Count>0&&(centre-zone.anchor).magnitude>radius)continue;
                            if(v3Zones.Exists(z=>z.use==use&&(centre-z.anchor).magnitude<radius*1.2f))continue;
                            int side=rng.Next(2)*2-1;
                            for(int attempt=0;attempt<2;attempt++,side=-side){
                                if(zoneLines.Contains((l.a,l.b,side)))continue;
                                int before=v3Lots.Count;
                                V3Pack(l.a,l.b,side,7.7f,pool,rng,-1,null,null,100,true,use);
                                if(v3Lots.Count==before)continue;
                                if(branchGrowth)V5Lots(before,v3Lots.Count);
                                zoneLines.Add((l.a,l.b,side));
                                if(zone.lots.Count==0)zone.anchor=centre;
                                float added=0;
                                for(int i=before;i<v3Lots.Count;i++){zone.lots.Add(v3Lots[i]);added+=v3Lots[i].width;}
                                occupied+=added;V3AddMetric(v3Filled,side>0?"Yellow left":"Yellow right",added);
                                if(occupied>=frontage*density/100f)break;
                            }
                            if(occupied>=frontage*density/100f)break;
                        }
                    }
                    if(zone.lots.Count>0){
                        if(use==Use.Industry&&zone.reason==null&&zone.lots[0].roadKind==2)
                            tileV3Notice+=" "+zone.name+": internal streets did not fit. Using accessible industrial frontage.";
                        zone.BuildOutline();v3Zones.Add(zone);
                    }
                    else tileV3Notice=(tileV3Notice??"")+" No accessible frontage for "+zone.name+".";
                }
            }
            ReplayStage("Commercial and industrial zoning");
            Zone(Use.Shops,1,tileShopDensity,tileShopFrontage,tileShopRadius);
            Zone(Use.Industry,tileIndustrySites,tileIndustryDensity,tileIndustryFrontage,tileIndustryRadius);

            void Roadside(int kind){
                int first=v3Lots.Count;
                int target=kind==3?Mathf.RoundToInt(tileFrontage*.5f*tileResidentialDensity/100):
                    tileFrontage*tileResidentialDensity/100;
                string label=kind==3?"Orange":"Yellow";
                ReplayStage(label+" roadside plots");
                foreach(var l in kind==3?localLinks.FindAll(l=>l.kind==3):yellow)
                    for(int side=-1;side<=1;side+=2){
                        string metric=label+(side>0?" left":" right");
                        if(housing.Count==0){
                            V3AddMetric(v3Eligible,metric,(l.b-l.a).magnitude);
                            continue;
                        }
                        if(kind==3)V3Pack(l.a,l.b,side,10.7f,housing,rng,-1,null,metric,target,roadHalf:10,roadKind:3);
                        else V3Pack(l.a,l.b,side,7.7f,housing,rng,-1,null,metric,target);
                    }
                V5Lots(first,v3Lots.Count);
                float eligible=0,usable=0;
                foreach(string key in new[]{label+" left",label+" right"}){
                    if(v3Eligible.TryGetValue(key,out float length))eligible+=length;
                    if(v3Usable.TryGetValue(key,out float available))usable+=available;
                }
                float occupied=0;for(int i=first;i<v3Lots.Count;i++)occupied+=v3Lots[i].width;
                tileCatalogueAudit.Add($"{label} residential frontage · {v3Lots.Count-first} plots · {occupied:F0}/{eligible:F0} m · {usable:F0} m clear before packing · {target}% target");
            }

            if(branchGrowth){
                // Commercial/industrial allocations above reserve only their accepted
                // plots and access. Finish each residential pass before the next.
                Roadside(3);
                ReplayStage("Blue estate spines");
                GrowCoupledEstates(yellow,housing,rng,secondaries,()=>Roadside(2));
            }else if(experimentalV4){
                GrowCoupledEstates(yellow,housing,rng);
            }else{
            // Grow independent local grids from the accessible side of distributors.
            // Roads are reserved before frontage packing so every junction stays clear.
            var candidates=new List<(Vector2 a,Vector2 b,int kind)>(yellow);
            // Also allow direct access off major roads where land is available.
            candidates.AddRange(localLinks.FindAll(l=>l.kind==3));
            for(int i=candidates.Count-1;i>0;i--){int j=rng.Next(i+1);var swap=candidates[i];candidates[i]=candidates[j];candidates[j]=swap;}
            // Prefer large contiguous parcels before using smaller infill sites.
            // A sampled score avoids a second polygon solver.
            float Capacity((Vector2 a,Vector2 b,int kind) line,int side){
                var start=(line.a+line.b)*.5f;
                var tangent=(line.b-line.a).normalized;var dir=V3Normal(tangent)*side;
                float score=0;
                for(int distance=35;distance<=Math.Min(tileMax-25,230);distance+=30){
                    var p=start+dir*distance;
                    var spine=new EstateBox(p,tangent,8,15);
                    if(!V3Inside(spine)||v3Water.Check(spine)||v3Roads.Check(spine)||v3Plots.Check(spine))break;
                    score+=2;
                    foreach(int shift in new[]{-1,1}){
                        var test=new EstateBox(p+tangent*shift*38,tangent,26,15);
                        if(V3Inside(test)&&!tileSpace.Check(test))score+=2;
                    }
                }
                return score;
            }
            var ranked=new List<((Vector2 a,Vector2 b,int kind) line,float score)>();
            foreach(var l in candidates)ranked.Add((l,Mathf.Max(Capacity(l,-1),Capacity(l,1))+Range(0,1)));
            ranked.Sort((a,b)=>b.score.CompareTo(a.score));
            var entrances=new List<Vector2>();
            foreach(var candidate in ranked){
                var line=candidate.line;
                if(tileResidentialDensity==0||tileDensity==0||rng.Next(100)>=tileDensity||housing.Count==0)continue;
                int preferred=Capacity(line,-1)>Capacity(line,1)?-1:1;
                for(int attempt=0;attempt<2;attempt++){
                    int side=attempt==0?preferred:-preferred;
                    var start=(line.a+line.b)*.5f;
                    if(entrances.Exists(p=>(p-start).magnitude<110))continue;
                    var pool=V3Group(rng);if(pool.Count==0)continue;
                    var dir=V3Normal((line.b-line.a).normalized)*side;
                    float tilt=Range(-tileTilt,tileTilt)*Mathf.Deg2Rad;
                    dir=dir*Mathf.Cos(tilt)+V3Normal(dir)*Mathf.Sin(tilt);
                    var first=start+dir*18;
                    if(!V3Inside(V3Strip(start,first,6))||v3Water.Check(V3Strip(start,first,6))||v3Plots.Check(V3Strip(start,first,6)))continue;
                    int size=rng.Next(tileMin,tileMax+1);
                    int maximum=Math.Min(size-20,Math.Max(tileLength+75,size-40)),reach=0;
                    bool through=false;
                    for(int distance=0;distance<=maximum;distance+=5){
                        var end=first+dir*distance;
                        var test=V3Strip(first,end+dir*.01f,6,1);
                        if(!V3Inside(test)||v3Water.Check(test)||v3Plots.Check(test))break;
                        if(v3Roads.Check(test)){
                            // Existing network contact is allowed only at an actual centreline intersection.
                            float nearest=2;var hit=first;
                            foreach(var l in localLinks)if(Intersection(first,end+dir*20,l.a,l.b,out float t)&&t<nearest){
                                nearest=t;hit=Vector2.Lerp(first,end+dir*20,t);
                            }
                            if(reach>60&&nearest<=1&&rng.Next(100)<tileConnect&&
                                !v3Water.Check(V3Strip(first,hit,6))&&!v3Plots.Check(V3Strip(first,hit,6))){
                                // Allow only the last short approach to intersect that receiving road.
                                var before=hit-dir*20;
                                if(!v3Roads.Check(V3Strip(first,before,6))){reach=Mathf.FloorToInt((before-first).magnitude);through=true;}
                            }
                            break;
                        }
                        reach=distance;
                    }
                    if(reach<105)continue;
                    reach-=reach%2;
                    var finish=first+dir*reach;
                    // Require open land on at least one side, for a genuine residential spine.
                    int depth=V3MaxDepth(pool);
                    bool Room(int s)=>!tileSpace.Check(new EstateBox((first+finish)*.5f+V3Normal(dir)*s*(6+depth*.5f+tileSetback),
                        dir,Mathf.Min(23,reach*.25f),depth*.5f));
                    if(!Room(-1)&&!Room(1))continue;
                    if(v3Roads.Check(V3Strip(start+dir*14,first,6)))continue;
                    // Existing curvature control influences the entrance, while the internal grid stays straight.
                    var control=start+V3Normal((line.b-line.a).normalized)*side*9;
                    var approach=new List<Vector2>{start};
                    for(int k=1;k<=3;k++){
                        float t=k/3f;
                        var next=Vector2.Lerp(Vector2.Lerp(start,control,t),Vector2.Lerp(control,first,t),t);
                        next=Vector2.Lerp(Vector2.Lerp(start,first,t),next,tileBlueCurve);
                        approach.Add(next);
                    }
                    bool blocked=false;
                    for(int k=1;k<approach.Count;k++){
                        var strip=V3Strip(approach[k-1],approach[k],6);
                        if(v3Water.Check(strip)||v3Plots.Check(strip)){blocked=true;break;}
                    }
                    approach.Add(finish);
                    for(int k=1;k+1<approach.Count;k++)if(V3JoinBox(approach[k-1],approach[k],approach[k+1],6,out var join)&&
                        (v3Plots.Check(join)||v3Water.Check(join))){blocked=true;break;}
                    if(blocked)continue;
                    Path(approach,1);
                    if(through){
                        // Find the receiving centreline again and connect exactly, without extending the grid.
                        float nearest=2;Vector2 end=finish;
                        foreach(var l in localLinks)if(l.kind>=2&&Intersection(finish,finish+dir*25,l.a,l.b,out var t)&&t<nearest){
                            nearest=t;end=Vector2.Lerp(finish,finish+dir*25,t);
                        }
                        if(nearest<=1&&!v3Water.Check(V3Strip(finish,end,6))&&!v3Plots.Check(V3Strip(finish,end,6))){
                            Link(finish,end,1);
                            if(productionRoutes!=null){
                                productionRoutes.RemoveAt(productionRoutes.Count-1);
                                approach.Add(end);CaptureRoute(approach,Use.Link);
                            }
                        }
                    }
                    var estate=new LocalEstate(this,first,finish,size,rng.Next(),pool);
                    districts.Add(estate);entrances.Add(start);break;
                }
            }
            }
            if(!branchGrowth){
            int roadsideFirst=v3Lots.Count;
            // Both sides of every secondary, including connection segments. The existing
            // Roadside percentage remains a frontage target; V3.1 fills it contiguously.
            foreach(var l in yellow){
                for(int side=-1;side<=1;side+=2){
                    if(housing.Count==0){
                        V3AddMetric(v3Eligible,side>0?"Yellow left":"Yellow right",(l.b-l.a).magnitude);
                        continue;
                    }
                    V3Pack(l.a,l.b,side,7.7f,housing,rng,-1,null,side>0?"Yellow left":"Yellow right",tileFrontage*tileResidentialDensity/100);
                }
            }
            if(!experimentalV4)foreach(var e in districts){
                e.GrowStreets(this);
                if(productionRoutes!=null)foreach(var street in e.roads)
                    CaptureRoute(new List<Vector2>{e.World(street.a),e.World(street.b)},Use.Local,street.turn);
                int before=v3Lots.Count;e.V3PackEstate(this);
                for(int i=before;i<v3Lots.Count;i++)v3EarlierEstatePlots.Add(v3Lots[i].Box);
            }
            // Legacy experiments retain their original late major-road pass.
            if(tileFrontage>0)foreach(var l in localLinks.FindAll(l=>l.kind==3)){
                for(int side=-1;side<=1;side+=2)
                    V3Pack(l.a,l.b,side,10.7f,housing,rng,-1,null,null,Mathf.RoundToInt(tileFrontage*.5f*tileResidentialDensity/100),roadHalf:10,roadKind:3);
            }
            if(organicGrowth)V5Lots(roadsideFirst,v3Lots.Count);
            }
            BuildStripJoins();
            // Keep access-only grids visible and reserved, but count populated estates separately in the UI.
            var audit=new EstateSpace(.001f);
            // Same estate edges are already traced in integer grid coordinates.
            // Record external shared edges once per unordered pair.
            var seamBins=new Dictionary<Vector2Int,List<int>>();
            for(int i=0;i<v3Lots.Count;i++){
                var a=v3Lots[i];var centreA=a.Box.p;var bounds=a.Box;
                var near=new HashSet<int>();
                float sx=bounds.Span(Vector2.right)+.01f,sy=bounds.Span(Vector2.up)+.01f;
                for(int x=Mathf.FloorToInt((centreA.x-sx)/40);x<=Mathf.FloorToInt((centreA.x+sx)/40);x++)
                for(int y=Mathf.FloorToInt((centreA.y-sy)/40);y<=Mathf.FloorToInt((centreA.y+sy)/40);y++){
                    var key=new Vector2Int(x,y);
                    if(!seamBins.TryGetValue(key,out var list))seamBins[key]=list=new List<int>();
                    foreach(int j in list)near.Add(j);list.Add(i);
                }
                foreach(int j in near){
                    var b=v3Lots[j];
                    if(a.estate!=null&&a.estate==b.estate&&!a.estate.organic)continue;
                    float reach=a.width+a.depth+b.width+b.depth;
                    if((centreA-b.Box.p).sqrMagnitude>reach*reach*.26f)continue;
                    Vector2[] Edges(V3Lot l)=>new[]{l.p,l.p+l.along*l.width,l.p+l.along*l.width+l.rear*l.depth,l.p+l.rear*l.depth};
                    var aa=Edges(a);var bb=Edges(b);
                    for(int x=0;x<4;x++)for(int y=0;y<4;y++){
                        var u=aa[x];var v=aa[(x+1)%4];var dir=(v-u).normalized;
                        var c=bb[y];var d=bb[(y+1)%4];var n=V3Normal(dir);
                        if(Mathf.Abs(Vector2.Dot(c-u,n))>.002f||Mathf.Abs(Vector2.Dot(d-u,n))>.002f)continue;
                        float start=Mathf.Max(0,Mathf.Min(Vector2.Dot(c-u,dir),Vector2.Dot(d-u,dir)));
                        float end=Mathf.Min((v-u).magnitude,Mathf.Max(Vector2.Dot(c-u,dir),Vector2.Dot(d-u,dir)));
                        if(end-start>.01f)v3Seams.Add((u+dir*start,u+dir*end));
                    }
                }
            }
            foreach(var lot in v3Lots){
                var box=lot.Box;
                if(audit.Check(box)||v3Water.Check(box)||v3Roads.Check(box)||!V3Inside(box))v3AcceptedOverlaps++;
                audit.Add(box);
            }
            // Estimate usable dry, non-road land with a fixed 10 m sampling lattice.
            // This denominator is independent of the number of accepted homes.
            for(float y=-mapHeight+5;y<mapHeight;y+=10)
            for(float x=-mapHalf+5;x<mapHalf;x+=10){
                var cell=new EstateBox(new Vector2(x,y),Vector2.right,.01f,.01f);
                if(!v3Water.Check(cell)&&!v3Roads.Check(cell))v3Developable+=100;
            }
            // Seeded, irregular woodland pockets in safe unbuilt land. Belt width
            // still controls the near-development pass, but no longer gates open woodland.
            ReplayStage("Residual vegetation");
            var trees=new System.Random(unchecked(tileSeed+4529));
            float treePhase=Range(0,1000);
            int pitch=branchGrowth?4:7,jitter=branchGrowth?1:3;
            for(float y=-mapHeight+5;y<mapHeight;y+=pitch)
            for(float x=-mapHalf+5;x<mapHalf;x+=pitch){
                var p=new Vector2(x+trees.Next(-jitter,jitter+1),y+trees.Next(-jitter,jitter+1));
                float size=trees.Next(3,8);
                bool pocket=Mathf.PerlinNoise((p.x+treePhase)/82,(p.y+treePhase)/82)>.48f;
                bool belt=tileBelt>0&&tileSpace.Check(new EstateBox(p,Vector2.right,tileBelt,tileBelt));
                float clearance=branchGrowth?1.25f:size;
                var contact=new EstateBox(p,Vector2.right,clearance,clearance);
                if((!pocket&&!belt)||trees.Next(100)>=tileTrees||!V3Inside(contact))continue;
                if(!tileSpace.Check(contact))woods.Add((p,size));
            }
            ReplayWoodland();
        }

        int v4FeederCount,v4GreyCount,v4FeederTrials,v4GreyTrials;
        EstateSpace v4YellowRoads;
        bool v4SettingsLoaded;
        bool organicGrowth;
        bool branchGrowth;
        [SerializeField] bool v6Experiment=true,v6Advanced;
        [SerializeField] int v6MainTarget=1,v6YellowTarget=6,v6BlueTarget=4,v6StreetTarget=3;
        [SerializeField] int v6YellowSeparation=120,v6BlueSeparation=120;
        // Accepted continuous routes, not polyline segments. Through roads
        // belong to their originating parent once, even if they link another.
        int[] v6YellowAccepted=Array.Empty<int>(),v6BlueAccepted=Array.Empty<int>();
        int v6PreviewMain,v6PreviewYellow,v6PreviewBlue,v6PreviewStreet;
        [SerializeField] List<Options.Weight> v6Weights=new();
        [SerializeField] string[] v6Groups;
        bool v6FoldWeights,v6FoldParents;
        BuildingTemplate[] v6WeightCatalogue;
        Options V6ExperimentalOptions(Options basis){
            var copy=new Options();
            if(basis!=null){
                copy.catalogue=basis.catalogue;copy.depth=basis.depth;copy.fill=basis.fill;
                if(basis.weights!=null)foreach(var w in basis.weights)
                    if(w!=null&&w.template)copy.weights.Add(new Options.Weight{template=w.template,amount=w.amount,maximum=w.maximum});
            }
            if(v6Weights!=null)foreach(var w in v6Weights)if(w!=null&&w.template){
                copy.weights.RemoveAll(x=>x.template==w.template);
                copy.weights.Add(new Options.Weight{template=w.template,amount=w.amount,maximum=w.maximum});
            }
            return copy;
        }


        // Playback owns only reveal indices. The completed geometry and seed
        // remain untouched, so stepping cannot consume random numbers.
        bool organicExperiment=true;
        [SerializeField] int v51YellowSeparation=200;
        [SerializeField] int v51BranchChance=75,v51TurnChance=65;
        bool v5Generated,v5Playing;
        EditorWindow v5Window;
        int v5Step,v5Total;
        float v5Speed=24;
        double v5Clock,v5Credit;
        readonly Dictionary<int,int> v5Links=new();
        readonly Dictionary<(LocalEstate,int),int> v5Roads=new();
        readonly Dictionary<V3Lot,int> v5Plots=new();
        readonly Dictionary<V3Lot,int> v5Removed=new();

        bool V5Active=>v5Generated && organicExperiment;
        bool V5Complete=>!V5Active||v5Step>=v5Total;
        void V5Road(LocalEstate estate,int index){
            if(productionRoutes==null)v5Roads[(estate,index)]=++v5Total;
        }
        void V5Lots(int first,int end){
            if(productionRoutes!=null)return;
            for(int i=first;i<end;i++)if(!v5Plots.ContainsKey(v3Lots[i]))v5Plots.Add(v3Lots[i],++v5Total);
        }
        void V5Feeder(int first){
            if(productionRoutes!=null)return;
            int step=++v5Total;
            for(int i=first;i<localLinks.Count;i++)v5Links[i]=step;
        }
        bool V5Visible(int link)=>!V5Active||!v5Links.TryGetValue(link,out int step)||step<=v5Step;
        bool V5Visible(LocalEstate estate,int road)=>!V5Active||!v5Roads.TryGetValue((estate,road),out int step)||step<=v5Step;
        bool V5Visible(V3Lot lot)=>!V5Active||!v5Plots.TryGetValue(lot,out int step)||step<=v5Step;
        void V5Reset(){
            v5Playing=false;v5Step=v5Total=0;v5Credit=0;
            v5Links.Clear();v5Roads.Clear();v5Plots.Clear();v5Removed.Clear();v5Generated=false;
        }
        void V5PlaybackControls(){
            using(new EditorGUILayout.HorizontalScope()){
                using(new EditorGUI.DisabledScope(!v5Generated||v5Total==0)){
                    if(GUILayout.Button("Play Growth")){
                        if(v5Step>=v5Total)v5Step=0;
                        v5Clock=EditorApplication.timeSinceStartup;v5Credit=0;v5Playing=true;v5Window=EditorWindow.focusedWindow;v5Window?.Repaint();
                    }
                    if(GUILayout.Button("Pause"))v5Playing=false;
                    if(GUILayout.Button("Step")){
                        v5Playing=false;v5Step=Math.Min(v5Step+1,v5Total);
                    }
                    if(GUILayout.Button("Reset")){
                        v5Playing=false;v5Step=0;v5Credit=0;
                    }
                }
            }
            v5Speed=EditorGUILayout.Slider("Steps / second",v5Speed,1,100);
            if(v5Generated){
                EditorGUI.ProgressBar(EditorGUILayout.GetControlRect(false,19),
                    v5Total==0?1:v5Step/(float)v5Total,$"Growth {v5Step} / {v5Total}");
                if(GUILayout.Button("Show complete layout")){v5Playing=false;v5Step=v5Total;}
            }
        }
        void V5Tick(){
            if(!v5Playing||!V5Active)return;
            int advance=GrowthAdvance(ref v5Clock,ref v5Credit,v5Speed);
            v5Step=Math.Min(v5Total,v5Step+advance);
            if(v5Step>=v5Total)v5Playing=false;
            v5Window?.Repaint();
        }



        // Shared branch planner: accepted plot units are the authority for street growth.
        // A feeder owns a rotated metre grid; every trial street reserves its true
        // corridor, packs against it, and is removed if no complete unit fits.
        void GrowCoupledEstates(List<(Vector2 a,Vector2 b,int kind)> yellow,
            List<TownshipPlanner.EstatePattern> housing,System.Random rng,List<List<Vector2>> routes=null,Action finishRoadside=null)
        {
            v4FeederCount=v4GreyCount=v4FeederTrials=v4GreyTrials=0;
            if(branchGrowth)v6BlueAccepted=new int[routes?.Count??0];
            if((!branchGrowth&&tileDensity<=0)||tileResidentialDensity<=0||housing.Count==0){
                if(branchGrowth)V3Reject("V6 estate: no eligible housing or residential density is zero");
                finishRoadside?.Invoke();
                ReplayStage("Organic estate growth");
                return;
            }
            if(branchGrowth&&v6BlueTarget==0){finishRoadside?.Invoke();ReplayStage("Organic estate growth");return;}
            var growAccepted=new List<Action>();
            var finaliseAccepted=new List<Action>();
            var verifyAccepted=new List<Func<bool>>();
            float blueHalf=V3BlueHalf;
            int blueSeparation=branchGrowth?Mathf.Clamp(v6BlueSeparation,0,250):0;
            // This index contains residential spines only, not trading-estate
            // access roads or grey streets. It is populated after acceptance.
            var residentialSpineReserves=new List<EstateBox>();
            float Range(float a,float b)=>a+(b-a)*(float)rng.NextDouble();
            var stations=new List<(Vector2 p,Vector2 tangent,int side,float score,int owner,Vector2 a,Vector2 b)>();
            var retryStations=new List<(Vector2 p,Vector2 tangent,int side,float score,int owner,Vector2 a,Vector2 b)>();
            var entries=new List<(Vector2 point,Vector2 heading)>();
            int pitch=Mathf.RoundToInt(Mathf.Lerp(100,30,tileDensity/100f));
            if(branchGrowth){
                int unit=int.MaxValue;foreach(var p in housing)unit=Math.Min(unit,p.width*p.min+2*p.gap);
                pitch=Mathf.Clamp(unit+12,24,45);
            }
            var owners=new Dictionary<(Vector2,Vector2),int>();
            if(routes!=null)for(int i=0;i<routes.Count;i++)
                for(int k=1;k<routes[i].Count;k++)owners[(routes[i][k-1],routes[i][k])]=i;
            bool YellowHit(EstateBox box)=>v4YellowRoads.Check(box);
            bool Dry(EstateBox box)=>V3Inside(box)&&!v3Water.Check(box)&&!v3Arterials.Check(box)&&!v3Plots.Check(box);
            bool GreyHit(EstateBox box)=>districts.Exists(e=>e.roads.Exists(r=>
                box.Hits(V3Strip(e.World(r.a),e.World(r.b),e.organic?e.organicHalf:5,e.organic?e.organicHalf:5),-.001f)||
                r.turn&&box.Hits(new EstateBox(e.World(r.b),e.axis,8,8),-.001f)));
            float Capacity(Vector2 p,Vector2 d){
                float score=0;
                for(int n=22;n<=Math.Min(tileMax,220);n+=24){
                    var box=V3Strip(p+d*(n-5),p+d*(n+5),blueHalf,1);
                    if(!Dry(box)||v3Roads.Check(box))break;
                    score+=2;
                    foreach(int sign in new[]{-1,1}){
                        var side=new EstateBox(p+d*n+V3Normal(d)*sign*25,d,10,15);
                        if(V3Inside(side)&&!tileSpace.Check(side))score++;
                    }
                }
                return score;
            }
            foreach(var line in yellow){
                float len=(line.b-line.a).magnitude;
                if(len<12)continue;
                var tan=(line.b-line.a)/len;
                int owner=owners.TryGetValue((line.a,line.b),out int routeOwner)?routeOwner:-1;
                if(branchGrowth&&owner<0)continue;
                int count=Math.Max(1,Mathf.FloorToInt(len/pitch));
                for(int i=0;i<count;i++){
                    var at=line.a+tan*(len*(i+.5f)/count);
                    for(int side=-1;side<=1;side+=2){
                        var normal=V3Normal(tan)*side;
                        stations.Add((at,tan,side,Capacity(at,normal)+Range(0,.5f),owner,line.a,line.b));
                        // If the normal stations prove too constrained, also
                        // try two bounded offsets inside each yellow segment.
                        // No extra randomness is consumed when scoring retries.
                        if(blueSeparation>0)foreach(int sign in new[]{-1,1}){
                            var alternative=at+tan*(sign*len/(4*count));
                            retryStations.Add((alternative,tan,side,Capacity(alternative,normal),owner,line.a,line.b));
                        }
                    }
                }
            }
            stations.Sort((a,b)=>b.score.CompareTo(a.score));
            retryStations.Sort((a,b)=>b.score.CompareTo(a.score));
            stations.AddRange(retryStations);
            // Only a feasibility check, never an occupancy reservation: a dead-end
            // spine should have viable frontage beyond the potential yellow frontage.
            // All actual yellow parcels are still chosen by the normal weighted packer.
            EstateSpace yellowFrontage=null;
            if(branchGrowth&&tileFrontage>0){
                yellowFrontage=new EstateSpace(.001f);
                float depth=7.7f+V3MaxDepth(housing);
                if(productionRules!=null)depth+=Mathf.Ceil(Mathf.Max(0,Asphalt(productionRules,Use.Secondary)*.5f+productionRules.pavement-7));
                foreach(var l in yellow)yellowFrontage.Add(V3Strip(l.a,l.b,depth));
            }
            foreach(var station in stations){
                if(branchGrowth&&v6BlueAccepted[station.owner]>=v6BlueTarget)continue;
                if(entries.Exists(p=>(p.point-station.p).magnitude<pitch&&Vector2.Dot(p.heading,V3Normal(station.tangent)*station.side)>.2f))continue;
                if(!branchGrowth&&rng.Next(100)>=tileDensity)continue;
                // Try a weighted group, then alternatives if its authored dimensions
                // cannot fit. Do not substitute non-residential or ineligible assets.
                var preferred=V3Group(rng);
                var pools=new List<List<TownshipPlanner.EstatePattern>>();
                if(preferred.Count>0)pools.Add(preferred);
                foreach(var pattern in housing){
                    if(pools.Exists(g=>g[0].group==pattern.group))continue;
                    pools.Add(housing.FindAll(p=>p.group==pattern.group));
                }
                bool accepted=false;
                float tilt=Range(-tileTilt,tileTilt)*Mathf.Deg2Rad;
                foreach(float angle in new[]{tilt,0f,-tilt}){
                    if(accepted)break;
                    var normal=V3Normal(station.tangent)*station.side;
                    var dir=normal*Mathf.Cos(angle)+V3Normal(normal)*Mathf.Sin(angle);
                    var start=station.p;
                    var first=start+dir*18;
                    var approach=new List<Vector2>{start};
                    var control=start+normal*9;
                    for(int k=1;k<=3;k++){
                        float t=k/3f;
                        var q=Vector2.Lerp(Vector2.Lerp(start,control,t),Vector2.Lerp(control,first,t),t);
                        approach.Add(Vector2.Lerp(Vector2.Lerp(start,first,t),q,tileBlueCurve));
                    }
                    bool clear=true;
                    for(int i=1;i<approach.Count;i++)if(!Dry(V3Strip(approach[i-1],approach[i],blueHalf))||GreyHit(V3Strip(approach[i-1],approach[i],blueHalf))){clear=false;break;}
                    // The source yellow is the only permitted contact in the entry.
                    // Other blue/grey roads and yellow approaches are checked against
                    // the actual strips, not just centreline distance.
                    if(!clear||v3Roads.Check(V3Strip(start+dir*15,first,blueHalf)))continue;
                    foreach(var l in localLinks){
                        if(l.kind==2){
                            var d=l.b-l.a;
                            float t=Mathf.Clamp01(Vector2.Dot(start-l.a,d)/d.sqrMagnitude);
                            if((l.a+d*t-start).sqrMagnitude<.0001f)continue;
                        }
                        for(int i=1;i<approach.Count;i++)
                            if(V3Strip(approach[i-1],approach[i],blueHalf).Hits(V3Strip(l.a,l.b,l.kind==3?10:l.kind==2?7:l.kind==4?5:blueHalf),-.001f)){clear=false;break;}
                        if(!clear)break;
                    }
                    if(!clear)continue;
                    int size=rng.Next(tileMin,tileMax+1);
                    int max=branchGrowth?Math.Max(24,size-24):Math.Min(size-24,Math.Max(60,tileLength+60)),reach=0;
                    // Find a real receiving yellow centreline, if any, in this heading.
                    float hit=float.PositiveInfinity;
                    foreach(var line in yellow){
                        var d=line.b-line.a;
                        float cross=dir.x*d.y-dir.y*d.x;
                        if(Mathf.Abs(cross)<.0001f)continue;
                        var q=line.a-first;
                        float t=(q.x*d.y-q.y*d.x)/cross,u=(q.x*dir.y-q.y*dir.x)/cross;
                        if(t>30&&t<=max+18&&u>=0&&u<=1)hit=Mathf.Min(hit,t);
                    }
                    for(int n=2;n<=max;n+=2){
                        var test=V3Strip(first,first+dir*n,blueHalf,1);
                        if(!Dry(test)||v3Roads.Check(test))break;
                        reach=n;
                    }
                    bool through=hit<max+18&&hit-reach<=22&&reach>=24&&rng.Next(100)<tileConnect;
                    Vector2 finish=first+dir*reach;
                    if(through){
                        var destination=first+dir*hit;
                        var tail=V3Strip(finish,destination,blueHalf);
                        if(Dry(tail)&&!GreyHit(tail)){
                            // Only the receiving yellow may intersect the final approach.
                            foreach(var l in localLinks){
                                if(l.kind==2){
                                    var d=l.b-l.a;float t=Mathf.Clamp01(Vector2.Dot(destination-l.a,d)/d.sqrMagnitude);
                                    if((l.a+d*t-destination).sqrMagnitude<.0001f)continue;
                                }
                                if(tail.Hits(V3Strip(l.a,l.b,l.kind==3?10:l.kind==2?7:l.kind==4?5:blueHalf),-.001f)){through=false;break;}
                            }
                        }else through=false;
                    }
                    if(reach<24&&!through)continue;
                    // Keep the grid length integral and even. The optional final
                    // connector is beyond it rather than stretching its metre cells.
                    approach.Add(finish);
                    if(through)approach.Add(first+dir*hit);
                    bool bent=false;
                    // Occasional orthogonal terminal arms, on the same local
                    // metre grid. Straight through routes retain their original
                    // valid yellow-to-yellow connection.
                    if(branchGrowth&&!through&&reach>=48&&rng.Next(100)<25){
                        int firstSide=rng.Next(2)*2-1;
                        int bendLength=Math.Min(64,Math.Max(28,size/4));
                        foreach(int sign in new[]{firstSide,-firstSide}){
                            var bendEnd=finish+V3Normal(dir)*(sign*bendLength);
                            var strip=V3Strip(finish,bendEnd,blueHalf);
                            if(!Dry(strip)||GreyHit(strip)||YellowHit(strip)||v3Roads.Check(strip))continue;
                            bool selfHit=false;
                            for(int k=1;k<approach.Count-1;k++)
                                if(strip.Hits(V3Strip(approach[k-1],approach[k],blueHalf),-.001f)){selfHit=true;break;}
                            if(selfHit)continue;
                            bool hasJoin=V3JoinBox(first,finish,bendEnd,blueHalf,out var bendJoin);
                            if(hasJoin&&(!Dry(bendJoin)||GreyHit(bendJoin)||YellowHit(bendJoin)||v3Roads.Check(bendJoin)))continue;
                            if(blueSeparation>0&&residentialSpineReserves.Exists(old=>
                                ParallelSpinesTooClose(strip,old,blueSeparation)||
                                hasJoin&&ParallelSpinesTooClose(bendJoin,old,blueSeparation)))continue;
                            // Test complete authored frontage on the corner arm
                            // against its prospective road geometry (not a new
                            // committed plot or random template dimension).
                            var avoid=new EstateSpace(.001f);
                            if(yellowFrontage!=null)foreach(var box in yellowFrontage.all)avoid.Add(box);
                            for(int k=1;k<approach.Count;k++)avoid.Add(V3Strip(approach[k-1],approach[k],blueHalf));
                            avoid.Add(strip);if(hasJoin)avoid.Add(bendJoin);
                            bool viable=false;
                            for(int side=-1;side<=1&&!viable;side+=2)
                                viable=V3Pack(finish,bendEnd,side,blueHalf+tileSetback,preferred.Count>0?preferred:housing,
                                    new System.Random(0),-1,null,null,100,roadHalf:blueHalf,roadKind:1,probeOnly:true,probeAvoid:avoid);
                            if(!viable)continue;
                            approach.Add(bendEnd);bent=true;break;
                        }
                    }
                    for(int k=1;k+1<approach.Count;k++)
                        if(V3JoinBox(approach[k-1],approach[k],approach[k+1],blueHalf,out var join)&&(!Dry(join)||GreyHit(join)||YellowHit(join))){clear=false;break;}
                    if(!clear)continue;
                    List<EstateBox> spineReserves=null;
                    if(blueSeparation>0){
                        spineReserves=new List<EstateBox>();
                        // Include the entire curved approach, the straight spine,
                        // the optional yellow connection, and pavement mitres.
                        for(int i=1;i<approach.Count;i++)
                            spineReserves.Add(V3Strip(approach[i-1],approach[i],blueHalf));
                        for(int i=1;i+1<approach.Count;i++)
                            if(V3JoinBox(approach[i-1],approach[i],approach[i+1],blueHalf,out var reserve))
                                spineReserves.Add(reserve);
                        if(spineReserves.Exists(candidate=>residentialSpineReserves.Exists(existing=>
                            ParallelSpinesTooClose(candidate,existing,blueSeparation)))){
                            V3Reject("V6 spine: insufficient blue-spine separation");
                            // Do not commit anything. Try the next heading, then
                            // the other yellow stations/sides, including retries.
                            continue;
                        }
                    }
                    foreach(var pool in pools){
                        v4FeederTrials++;
                        int space=tileSpace.all.Count,road=v3Roads.all.Count,local=v3LocalRoads.all.Count,links=localLinks.Count;
                        for(int i=1;i<approach.Count;i++){
                            var a=approach[i-1];var b=approach[i];var strip=V3Strip(a,b,blueHalf);
                            tileSpace.Add(strip);v3Roads.Add(strip);v3LocalRoads.Add(strip);localLinks.Add((a,b,1));
                        }
                        for(int i=1;i+1<approach.Count;i++)if(V3JoinBox(approach[i-1],approach[i],approach[i+1],blueHalf,out var join)){
                            tileSpace.Add(join);v3Roads.Add(join);
                        }
                        var estate=new LocalEstate(this,first,finish,size,rng.Next(),pool);
                        if(branchGrowth){
                            // A spine is accepted on actual corridor and unit feasibility,
                            // not an estate rectangle or speculative grey streets/plots.
                            EstateBox witness=default;
                            bool FindFrontage(){
                                var probeRng=new System.Random(0);
                                for(int side=-1;side<=1;side+=2)
                                    if(V3Pack(first,finish,side,blueHalf+tileSetback,pool,probeRng,estate.style,estate,null,
                                        100,roadHalf:blueHalf,roadKind:1,probeOnly:true,probeAvoid:yellowFrontage,
                                        probeFound:b=>witness=b))return true;
                                return false;
                            }
                            EstateBox bendWitness=default;
                            bool FindBendFrontage(){
                                if(!bent)return true;
                                for(int side=-1;side<=1;side+=2)
                                    if(V3Pack(finish,approach[approach.Count-1],side,blueHalf+tileSetback,pool,
                                        new System.Random(0),estate.style,estate,null,100,roadHalf:blueHalf,roadKind:1,
                                        probeOnly:true,probeAvoid:yellowFrontage,probeFound:b=>bendWitness=b))return true;
                                return false;
                            }
                            bool viable=(through||FindFrontage())&&FindBendFrontage();
                            // A later blue road may replace a feasibility witness only
                            // if another full unit still fits. These boxes are never
                            // inserted into the shared occupancy or reserved from yellow.
                            if(!viable||verifyAccepted.Exists(check=>!check())){
                                tileSpace.Restore(space);v3Roads.Restore(road);v3LocalRoads.Restore(local);
                                localLinks.RemoveRange(links,localLinks.Count-links);
                                continue;
                            }
                            int spineLink=localLinks.Count-1;
                            // Record all accepted spines before yellow plots or grey growth.
                            V5Feeder(links);
                            var captured=CaptureRoute(approach,Use.Link);
                            int replayId=recordingReplay!=null?ReplayRoad(Use.Link,approach.ToArray(),road):-1;
                            districts.Add(estate);entries.Add((start,dir));v4FeederCount++;
                            v6BlueAccepted[station.owner]++;
                            if(spineReserves!=null)residentialSpineReserves.AddRange(spineReserves);
                            if(!through)verifyAccepted.Add(()=>!v3Roads.Check(witness)||FindFrontage());
                            if(bent)verifyAccepted.Add(()=>!v3Roads.Check(bendWitness)||FindBendFrontage());
                            growAccepted.Add(()=>{
                                int initial=v3Lots.Count;
                                estate.GrowOrganic(this);
                                int spineFirst=v3Lots.Count;
                                estate.PackCoupledSpine(this);
                                for(int k=1;k<approach.Count;k++){
                                    var a=approach[k-1];var b=approach[k];
                                    if(a==first&&b==finish)continue;
                                    for(int side=-1;side<=1;side+=2)
                                        V3Pack(a,b,side,blueHalf+tileSetback,pool,rng,estate.style,estate,null,
                                            tileResidentialDensity,roadHalf:blueHalf,roadKind:1);
                                }
                                estate.BuildOutline();
                                V5Lots(spineFirst,v3Lots.Count);
                                if(v3Lots.Count==initial&&!through)V3Reject("V6 spine: frontage unavailable after roadside pass");
                                int earlierFirst=v3EarlierEstatePlots.all.Count;
                                for(int i=initial;i<v3Lots.Count;i++)v3EarlierEstatePlots.Add(v3Lots[i].Box);
                                ReplayEstate(earlierFirst);
                            });
                            finaliseAccepted.Add(()=>{
                                estate.TrimRedundantEnds(this);
                                estate.FinishOrganicHeads(this);
                                bool squareSpine=false;
                                if(branchGrowth&&!through){
                                    var trimFrom=bent?finish:first;
                                    var trimTo=bent?approach[approach.Count-1]:finish;
                                    var heading=(trimTo-trimFrom).normalized;
                                    float length=(trimTo-trimFrom).magnitude,far=0;
                                    foreach(var lot in v3Lots){
                                        if(lot.estate!=estate||lot.roadKind!=1||Mathf.Abs(Vector2.Dot(lot.along,heading))<.9999f)continue;
                                        var front=lot.p-lot.rear*lot.offset;
                                        if(Mathf.Abs(Vector2.Dot(front-trimFrom,V3Normal(heading)))>.01f)continue;
                                        float a=Vector2.Dot(front-trimFrom,heading),b=Vector2.Dot(front+lot.along*lot.width-trimFrom,heading);
                                        if(Mathf.Min(a,b)<-.01f||Mathf.Max(a,b)>length+.01f)continue;
                                        far=Mathf.Max(far,Mathf.Max(a,b)+lot.gap);
                                    }
                                    // Never remove a grey junction or an access-only spine.
                                    if(far>12&&far<length-.01f){
                                        var end=trimFrom+heading*far;
                                        var tail=V3Strip(end,trimTo,blueHalf);
                                        bool connected=districts.Exists(e=>e.roads.Exists(street=>tail.Hits(
                                            V3Strip(e.World(street.a),e.World(street.b),e.organicHalf,e.organicHalf))));
                                        for(int i=0;i<localLinks.Count&&!connected;i++)
                                            if(i!=spineLink&&localLinks[i].kind==1)
                                                connected=tail.Hits(V3Strip(localLinks[i].a,localLinks[i].b,blueHalf));
                                        if(!connected){
                                            var old=V3Strip(trimFrom,trimTo,blueHalf);
                                            var shortened=V3Strip(trimFrom,end,blueHalf);
                                            v3Roads.Remove(old);v3LocalRoads.Remove(old);tileSpace.Remove(old);
                                            v3Roads.Add(shortened);v3LocalRoads.Add(shortened);tileSpace.Add(shortened);
                                            approach[approach.Count-1]=end;
                                            var last=localLinks[spineLink];
                                            localLinks[spineLink]=(last.a,end,last.kind);
                                            squareSpine=true;
                                        }
                                    }
                                }
                                if(squareSpine&&captured!=null)CaptureRoute(approach,Use.Link,squareEnd:true,existing:captured);
                                if(squareSpine&&replayId>=0){
                                    var reserves=new List<EstateBox>();
                                    for(int k=1;k<approach.Count;k++)reserves.Add(V3Strip(approach[k-1],approach[k],blueHalf));
                                    for(int k=1;k+1<approach.Count;k++)
                                        if(V3JoinBox(approach[k-1],approach[k],approach[k+1],blueHalf,out var join))reserves.Add(join);
                                    ReplayRoadEdit(replayId,Use.Link,approach.ToArray(),square:true,replaceReserve:true,updatedReserves:reserves.ToArray());
                                }
                                if(productionRoutes!=null)for(int i=0;i<estate.roads.Count;i++){
                                    var street=estate.roads[i];
                                    CaptureRoute(new List<Vector2>{estate.World(street.a),estate.World(street.b)},Use.Local,street.turn,estate.squareEnds.Contains(i));
                                }
                            });
                            accepted=true;break;
                        }
                        // Legacy V4/V5.1 retain their immediate coupled trial.
                        int originalLots=v3Lots.Count,checkpoint=v5Total;
                        if(organicGrowth){
                            V5Feeder(links);
                            estate.GrowOrganic(this);
                        }else estate.GrowCoupled(this);
                        int spineBefore=v3Lots.Count;
                        estate.PackCoupledSpine(this);
                        if(organicGrowth)V5Lots(spineBefore,v3Lots.Count);
                        if(v3Lots.Count==originalLots&&!through){
                            tileSpace.Restore(space);v3Roads.Restore(road);v3LocalRoads.Restore(local);
                            if(organicGrowth){
                                for(int i=links;i<localLinks.Count;i++)v5Links.Remove(i);
                                v5Total=checkpoint;
                            }
                            localLinks.RemoveRange(links,localLinks.Count-links);
                            continue;
                        }
                        if(productionRoutes!=null){
                            CaptureRoute(approach,Use.Link);
                            foreach(var street in estate.roads)
                                CaptureRoute(new List<Vector2>{estate.World(street.a),estate.World(street.b)},Use.Local,street.turn);
                        }
                        districts.Add(estate);entries.Add((start,dir));v4FeederCount++;
                        for(int i=originalLots;i<v3Lots.Count;i++)v3EarlierEstatePlots.Add(v3Lots[i].Box);
                        accepted=true;break;
                    }
                }
                if(branchGrowth&&!accepted)V3Reject("V6 spine: no legal access or viable frontage");
            }
            // Stage 5 completes over the locked road network; stage 6 can only
            // consume space left by the two roadside passes.
            finishRoadside?.Invoke();
            ReplayStage("Organic estate growth");
            foreach(var grow in growAccepted)grow();
            if(branchGrowth){
                ReplayStage("Estate completion");
                foreach(var estate in districts){
                    // The spacing buffer applies across estates, not against
                    // the estate's own already accepted frontage.
                    v3EarlierEstatePlots=new EstateSpace(.001f);
                    foreach(var lot in v3Lots)if(lot.estate!=null&&lot.estate!=estate)v3EarlierEstatePlots.Add(lot.Box);
                    estate.CompleteOrganic(this);
                }
                ReplayStage("Final road trimming");
                foreach(var finalise in finaliseAccepted)finalise();

                foreach(int count in v6BlueAccepted)if(count<v6BlueTarget)V3Reject("V6 secondary: available legal estate entrances exhausted");
                foreach(var estate in districts)if(estate.v6Roots<v6StreetTarget)V3Reject("V6 spine: available legal street frontage exhausted");
            }
            if(v4GreyCount==0)tileV3Notice+=" No residential grey branch accepted; see coupled trial and frontage rejection diagnostics.";
        }

        const string BranchLayoutVersion="TownshipV3|";
        static string EstateInputs(Options options){
            var key=new System.Text.StringBuilder(BranchLayoutVersion);
            key.Append("V3.3-EstateCompletion|").Append(options.depth).Append('|').Append(options.fill);
            string Id(UnityEngine.Object asset)=>asset?AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(asset)):"-";
            if(options.catalogue!=null)foreach(var asset in options.catalogue)
                key.Append('|').Append(Id(asset));
            if(options.weights!=null)foreach(var item in options.weights)if(item!=null)
                key.Append('|').Append(Id(item.template)).Append('/').Append(item.amount).Append('/').Append(item.maximum);
            var groups=WorkshopGroups.Load();
            if(groups)foreach(var group in groups.groups)if(group!=null){
                key.Append('|').Append(group.title).Append('/').Append(group.weight);
                foreach(var member in group.members)key.Append('/').Append(Id(member));
            }
            return key.ToString();
        }

        static GenerationReplay BuildEstatePlan(TownshipPlan output,Options options){
            var worker=CreateInstance<TownshipPanel>();
            var replay=new GenerationReplay(output.rules.Size);
            worker.recordingReplay=replay;
            try{
                worker.setup=options;
                worker.productionRoutes=new List<Route>();worker.productionRules=output.rules;
                var rules=output.rules;
                var cfg=rules.local??=new EstateOptions();
                worker.productionGroups=cfg.groups!=null&&cfg.groups.Length==4?cfg.groups:new EstateOptions().groups;
                if(new HashSet<string>(worker.productionGroups,StringComparer.OrdinalIgnoreCase).Count!=4)
                    throw new InvalidOperationException("Select four distinct estate groups.");
                worker.tileMapSize=rules.Size;worker.tileSeed=rules.seed;
                worker.tileWater=rules.enableRiver;worker.tileWidth=rules.riverWidth;worker.tileMeander=rules.meanderStrength;
                worker.ReadEstateControls(cfg);
                worker.ReadBranchGrowthControls(cfg);
                worker.tileResidentialDensity=worker.tileResidentialDensity*options.fill/100;
                // The exact accepted V6 planner, including organic street/plot growth.
                // CaptureRoute exports its committed geometry; no second road planner.
                worker.GenerateBranchGrowth();
                output.layoutInputs=EstateInputs(options);
                worker.WriteEstatePlan(output);
                worker.ReplayStage("Complete");
                return replay;
            }finally{DestroyImmediate(worker);}
        }

        void WriteEstatePlan(TownshipPlan output){
            if(v3MainCount==0)throw new InvalidOperationException("No valid A-road crossing. Adjust road or river controls.");
            var shift=Vector2.one*mapHalf;
            var areas=new List<EstateArea>();
            var zones=new List<District>();
            var membership=new Dictionary<V3Lot,int>();
            var placements=new List<EstatePlacement>();
            var plots=new List<Plot>();
            foreach(var e in districts){
                var edges=new List<Vector2>();
                foreach(var edge in e.outline){edges.Add(e.World(edge.a)+shift);edges.Add(e.World(edge.b)+shift);}
                areas.Add(new EstateArea{title=$"Estate {areas.Count+1} · {productionGroups[e.style]}",group=e.style,
                    use=Use.Housing,count=e.plotCount,edges=edges.ToArray()});
            }
            foreach(var zone in v3Zones){
                var edges=new List<Vector2>();
                foreach(var edge in zone.outline){edges.Add(edge.a+shift);edges.Add(edge.b+shift);}
                int count=0;
                foreach(var lot in zone.lots)if(lot.asset){membership[lot]=areas.Count;count++;}
                areas.Add(new EstateArea{title=zone.name+(count==0?" (reserved)":""),group=-1,
                    use=zone.use,count=count,edges=edges.ToArray()});
                zones.Add(new District{centre=zone.anchor+shift,use=zone.use,radius=zone.use==Use.Shops?tileShopRadius:tileIndustryRadius});
                if(zone.reason!=null)tileV3Notice+=" "+zone.name+" reserved only. "+zone.reason;
            }
            foreach(var lot in v3Lots){
                if(!lot.asset)continue; // Diagnostic reservations have no spawnable member.
                // Organic grey roads can reserve more than 5.5m when pavement is wide.
                // The accepted lot's recorded hierarchy, not its reserve width, identifies
                // its source route. This is the same hierarchy used during packing.
                var use=lot.roadKind==4?Use.Local:lot.roadKind==1?Use.Link:
                    lot.roadKind==3?Use.Arterial:Use.Secondary;
                var station=lot.p+lot.along*(lot.width*.5f)-lot.rear*lot.offset+shift;
                int id=-1;
                for(int i=0;i<productionRoutes.Count&&id<0;i++){
                    var route=productionRoutes[i];if(route.use!=use)continue;
                    var pts=route.points;
                    for(int j=1;j<pts.Length;j++){
                        var a=pts[j-1];var d=pts[j]-a;
                        if(Mathf.Abs(Vector2.Dot(d.normalized,lot.along))<.9999f)continue;
                        if((a+d*Mathf.Clamp01(Vector2.Dot(station-a,d)/d.sqrMagnitude)-station).sqrMagnitude<.0001f){id=i;break;}
                    }
                }
                if(id<0)throw new InvalidOperationException("A packed frontage lost its source road.");
                int area=membership.TryGetValue(lot,out int zoneId)?zoneId:lot.estate==null?-1:districts.IndexOf(lot.estate);
                placements.Add(new EstatePlacement{asset=lot.asset,unit=lot.unit,gap=lot.gap,pair=lot.party!=0,mirror=lot.mirror,
                    group=lot.group,area=area,offset=lot.offset});
                plots.Add(new Plot{use=lot.use,route=id,along=lot.along,frontage=lot.width,depth=lot.core,
                    centre=lot.p+shift+lot.along*(lot.width*.5f)+lot.rear*(lot.core*.5f)});
            }
            foreach(var entry in v3Rejects)tileCatalogueAudit.Add($"Frontage · {entry.Key}: {entry.Value}");
            if(!v3Lots.Exists(l=>l.use==Use.Housing)&&tileResidentialDensity>0){
                tileV3Notice+=tilePatterns.Exists(p=>p.use==Use.Housing)?" Eligible homes found but no unit placed.":
                    " No eligible housing entered packing. See Estates > Catalogue groups and weights > Eligibility at last update.";
            }
            output.estateAudit=tileCatalogueAudit.ToArray();
            output.estateRejected=0;output.estateUnfilled=0;
            foreach(var t in setup.catalogue)if(t&&setup.WeightOf(t)>0&&!tilePatterns.Exists(p=>p.asset==t))output.estateRejected++;
            foreach(var entry in v3Rejects)output.estateUnfilled+=entry.Value;
            output.estatePlotArea=0;output.estateDryArea=v3Developable;output.estateOverlaps=v3AcceptedOverlaps;
            output.yellowLength=0;output.yellowFilled=0;
            foreach(var entry in v3Eligible)if(entry.Key.StartsWith("Yellow",StringComparison.Ordinal))output.yellowLength+=entry.Value;
            foreach(var lot in v3Lots)if(lot.asset){
                output.estatePlotArea+=lot.width*lot.depth;
                if(lot.estate==null&&lot.roadKind==2)output.yellowFilled+=lot.width;
            }
            output.localEstates=true;output.placements=placements.ToArray();output.areas=areas.ToArray();
            output.woodland=woods.ConvertAll(w=>w.p+shift).ToArray();output.layoutNotice=tileV3Notice;
            output.growth=AcceptedGrowthReport();
            new TownshipPlanner(output.rules).ImportEstates(output,productionRoutes,plots,zones);
        }

        GrowthReport AcceptedGrowthReport(){
            var report=new GrowthReport{
                mainTarget=v6PreviewMain,secondaryTarget=v6PreviewYellow,
                spineTarget=v6PreviewBlue,streetTarget=v6PreviewStreet,
                mains=v3MainCount,secondaries=v3SecondaryCount,spines=v4FeederCount,
                secondaryByMain=(int[])v6YellowAccepted.Clone(),spineBySecondary=(int[])v6BlueAccepted.Clone(),
                streetBySpine=new int[districts.Count],offshootBySpine=new int[districts.Count]
            };
            for(int i=0;i<districts.Count;i++){
                report.streetBySpine[i]=districts[i].v6Roots;
                report.offshootBySpine[i]=districts[i].v6Offshoots;
                report.streets+=report.streetBySpine[i];report.offshoots+=report.offshootBySpine[i];
            }
            var reasons=new List<GrowthRejection>();
            foreach(var entry in v3Rejects)reasons.Add(new GrowthRejection{reason=entry.Key,count=entry.Value});
            reasons.Sort((a,b)=>{int c=b.count.CompareTo(a.count);return c!=0?c:StringComparer.Ordinal.Compare(a.reason,b.reason);});
            report.rejections=reasons.ToArray();
            return report;
        }

        // Both the production exporter and the Experimental V6 mockup enter the
        // accepted planner here. Recording/replaying does not affect its RNG.
        void GenerateBranchGrowth(){
            bool previousOrganic=organicGrowth,previousBranch=branchGrowth;
            organicGrowth=branchGrowth=true;
            try{GenerateLocalEstatesV3(true);}
            finally{organicGrowth=previousOrganic;branchGrowth=previousBranch;}
        }

        void ReadBranchGrowthControls(EstateOptions cfg){
            cfg.EnsureBranchGrowthSettings();
            v6MainTarget=cfg.tileMains;
            v6YellowTarget=cfg.secondaryBranches;
            v6BlueTarget=cfg.estateSpineBranches;
            v6StreetTarget=cfg.streetBranches;
            v6YellowSeparation=cfg.secondarySeparation;
            v6BlueSeparation=Mathf.Clamp(cfg.blueSpineSeparation,0,250);
            v51BranchChance=cfg.extraBranchChance;
            v51TurnChance=cfg.cornerTurnChance;
        }

        // One mapping from the current production settings, without mutating them.
        void ReadEstateControls(EstateOptions cfg){
            tileMains=cfg.tileMains;
            tileCount=cfg.tileCount;
            tileSpacing=cfg.tileSpacing;
            tileReach=cfg.tileReach;
            tileAngleMin=cfg.tileAngleMin;
            tileAngleMax=cfg.tileAngleMax;
            tileDensity=cfg.tileDensity;
            tileConnect=cfg.tileConnect;
            tileMin=cfg.tileMin;
            tileMax=cfg.tileMax;
            tileTilt=cfg.tileTilt;
            tileSetback=cfg.tileSetback;
            tileSeparation=Mathf.Clamp(cfg.tileSeparation,0,24);
            tileLength=cfg.tileLength;
            tileArms=cfg.tileArms;
            tileDepth=cfg.tileDepth;
            tileHeads=cfg.tileHeads;
            tileMix=cfg.tileMix;
            tileFrontage=cfg.tileFrontage;
            tileBelt=cfg.tileBelt;
            tileTrees=cfg.tileTrees;
            tileMainCurve=cfg.tileMainCurve;
            tileYellowCurve=cfg.tileYellowCurve;
            tileBlueCurve=cfg.tileBlueCurve;
            tileBankClearance=cfg.tileBankClearance;
            tileResidentialDensity=cfg.tileResidentialDensity;
            tileShopDensity=cfg.tileShopDensity;
            tileIndustryDensity=cfg.tileIndustryDensity;
            tileShopFrontage=cfg.tileShopFrontage;
            tileIndustryFrontage=cfg.tileIndustryFrontage;
            tileIndustrySites=cfg.tileIndustrySites;
            tileShopRadius=cfg.tileShopRadius;
            tileIndustryRadius=cfg.tileIndustryRadius;
            tileAssigned=cfg.tileAssigned;
        }

        void ReadExperimentalDefaults(){
            var cfg=draft.local??new EstateOptions();
            ReadEstateControls(cfg);
            tileMapSize=draft.Size<=500?500:draft.Size<=1000?1000:2000;
            tileSeed=draft.seed;tileWater=draft.enableRiver;tileWidth=draft.riverWidth;tileMeander=draft.meanderStrength;
        }

        string[] V6Groups(){
            if(v6Groups==null||v6Groups.Length!=4){
                var groups=draft.local?.groups;
                v6Groups=groups!=null&&groups.Length==4?(string[])groups.Clone():new EstateOptions().groups;
            }
            return v6Groups;
        }
        void V6BuildingControls(){
            if(! (v6FoldWeights=EditorGUILayout.Foldout(v6FoldWeights,"Estate Types & Building Weights",true)))return;
            EditorGUILayout.HelpBox("Experiment only. Inherited Workshop group weights and Township catalogue limits are read without changing the production town.",MessageType.None);
            var db=WorkshopGroups.Load();
            var groups=V6Groups();
            if(db){
                var choices=db.groups.FindAll(g=>g!=null).ConvertAll(g=>g.title.Trim());
                for(int i=0;i<groups.Length;i++){
                    if(!choices.Contains(groups[i]))choices.Add(groups[i]);
                    using(var check=new EditorGUI.ChangeCheckScope()){
                        int index=EditorGUILayout.Popup("Estate group "+(i+1),choices.IndexOf(groups[i]),choices.ToArray());
                        if(check.changed&&!Array.Exists(groups,n=>n==choices[index]))groups[i]=choices[index];
                    }
                    var g=db.groups.Find(x=>x!=null&&x.title.Trim()==groups[i]);
                    if(g!=null)GUILayout.Label($"Workshop weight {g.weight} · {g.members.Count} assigned",EditorStyles.miniLabel);
                }
            }
            bool refresh=GUILayout.Button("Refresh published templates");
            if(v6WeightCatalogue==null||refresh){
                var ids=AssetDatabase.FindAssets("t:BuildingTemplate",new[]{"Assets"});
                Array.Sort(ids,StringComparer.Ordinal);
                var assets=new List<BuildingTemplate>();
                foreach(var id in ids){
                    var asset=AssetDatabase.LoadAssetAtPath<BuildingTemplate>(AssetDatabase.GUIDToAssetPath(id));
                    if(asset&&asset.visualPrefab)assets.Add(asset);
                }
                v6WeightCatalogue=assets.ToArray();
            }
            if(v6Weights==null)v6Weights=new List<Options.Weight>();
            if(GUILayout.Button("Reset experimental groups and weights")){
                v6Groups=null;v6Weights.Clear();GUIUtility.ExitGUI();
            }
            var basis=setup?.catalogue!=null&&setup.catalogue.Length>0?setup:baked?baked.settings:setup;
            foreach(var template in v6WeightCatalogue){
                if(!template)continue;
                var local=v6Weights.Find(w=>w!=null&&w.template==template);
                int amount=local!=null?local.amount:basis?.WeightOf(template)??template.placementWeight;
                int maximum=local!=null?local.maximum:basis?.weights?.Find(w=>w!=null&&w.template==template)?.maximum??0;
                using(var check=new EditorGUI.ChangeCheckScope()){
                    amount=IntCard(template.name,amount,0,Math.Max(100,amount));
                    maximum=Math.Max(0,EditorGUILayout.IntField("Town limit (0 = unlimited)",maximum));
                    if(check.changed){
                        if(local==null){local=new Options.Weight{template=template};v6Weights.Add(local);}
                        local.amount=amount;local.maximum=maximum;
                    }
                }
            }
        }

        // Draw inside the existing Township Diagram group: same 72 x 72 aid,
        // background, outline, padding and native slider, only the glyph differs.
        bool V6CountDiagram(string title,int count){
            bool mains=title=="Main Roads",yellow=title=="Secondary Road Branches",
                blue=title=="Estate Spine Branches",grey=title=="Street Branches";
            if(!mains&&!yellow&&!blue&&!grey)return false;
            var orange=new Color(1,.52f,.09f);
            var secondary=new Color(1,.8f,.33f);
            var spine=new Color(.47f,.67f,.88f);
            var street=new Color(.79f,.79f,.73f);
            void Line(float x,float y,float x2,float y2,float width,Color colour){
                Handles.color=colour;
                Handles.DrawAAPolyLine(width,new Vector3[]{new Vector3(x,y,0),new Vector3(x2,y2,0)});
            }
            if(mains){
                for(int i=0;i<count;i++){
                    float y=72f*(i+1)/(count+1);
                    Line(3,y,69,y,4,orange);
                }
            }else{
                Line(4,36,68,36,5,yellow?orange:blue?secondary:spine);
                for(int i=0;i<count;i++){
                    float x=5+62f*(i+.5f)/Math.Max(1,count);
                    float end=i%2==0?8:64;
                    Line(x,36,x,end,Mathf.Min(4,50f/Math.Max(1,count)),yellow?secondary:blue?spine:street);
                }
            }
            return true;
        }

        static void DrawGrowthCounts(GrowthReport report,ref bool showParents){
            GUILayout.Label("Accepted / target",EditorStyles.boldLabel);
            GUILayout.Label($"Main roads: {report.mains} / {report.mainTarget}");
            GUILayout.Label($"Secondary branches: {report.secondaries} / {report.mains*report.secondaryTarget}");
            GUILayout.Label($"Estate spines: {report.spines} / {report.secondaries*report.spineTarget}");
            GUILayout.Label($"Street branches: {report.streets} / {report.spines*report.streetTarget} (+{report.offshoots} grey offshoots)");
            if(showParents=EditorGUILayout.Foldout(showParents,"Counts by parent",true)){
                for(int i=0;i<report.secondaryByMain.Length;i++)GUILayout.Label($"Main {i+1}: {report.secondaryByMain[i]} / {report.secondaryTarget} secondary branches");
                for(int i=0;i<report.spineBySecondary.Length;i++)GUILayout.Label($"Secondary {i+1}: {report.spineBySecondary[i]} / {report.spineTarget} spines");
                for(int i=0;i<report.streetBySpine.Length;i++)GUILayout.Label($"Spine {i+1}: {report.streetBySpine[i]} / {report.streetTarget} streets (+{report.offshootBySpine[i]})");
            }
            if(report.mains<report.mainTarget||report.secondaries<report.mains*report.secondaryTarget||
                report.spines<report.secondaries*report.spineTarget||report.streets<report.spines*report.streetTarget)
                EditorGUILayout.HelpBox("Growth limited by available stations, road separation, river or plot clearance, or eligible frontage. See rejection diagnostics.",MessageType.Info);
        }
        void V6Counts()=>DrawGrowthCounts(v6Report,ref v6FoldParents);
        GrowthReport v6Report;


        void ExperimentControls()
        {
            if(!v4SettingsLoaded){ReadExperimentalDefaults();v4SettingsLoaded=true;}
            {
                GUILayout.Label("Road & Estate Layout",EditorStyles.boldLabel);
                int selectedExperiment=v6Experiment?2:organicExperiment?1:0;
                int experiment=GUILayout.Toolbar(selectedExperiment,new[]{"V4","V5.1","V6 Growth"});
                if(experiment!=selectedExperiment){
                    v6Experiment=experiment==2;organicExperiment=experiment!=0;
                    V5Reset();tileSpace=null;GUIUtility.ExitGUI();
                }
                int Slide(string name,int value,int lo,int hi)=>v6Experiment?IntCard(name,value,lo,hi):EditorGUILayout.IntSlider(name,value,lo,hi);
                float FloatSlide(string name,float value,float lo,float hi)=>v6Experiment?Card(name,value,lo,hi):EditorGUILayout.Slider(name,value,lo,hi);
                if(v6Experiment){
                    v6MainTarget=IntCard("Main Roads",v6MainTarget,1,3);
                    v6YellowTarget=IntCard("Secondary Road Branches",v6YellowTarget,0,12);
                    v6BlueTarget=IntCard("Estate Spine Branches",v6BlueTarget,0,10);
                    v6StreetTarget=IntCard("Street Branches",v6StreetTarget,0,10);
                    GUILayout.Label("Secondary per main · spines per secondary · streets per spine",EditorStyles.miniLabel);
                }
                if(foldWorld=EditorGUILayout.Foldout(foldWorld,"World",true)){
                    tileSeed=EditorGUILayout.IntField("Seed",tileSeed);
                    int size=EditorGUILayout.Popup("Map size",tileMapSize==500?0:tileMapSize==1000?1:2,
                        new[]{"500 m · 4×4","1 km · 8×8","2 km · 16×16"});
                    tileMapSize=size==0?500:size==1?1000:2000;
                    GUILayout.Label($"{tileMapSize/125} × {tileMapSize/125} chunks · 125 m");
                }
                bool regenerate=GUILayout.Button("Regenerate estates",GUILayout.Height(27));
                if(regenerate||tileSpace==null){

                    productionGroups=v6Experiment?V6Groups():draft.local?.groups;
                    if(productionGroups==null||productionGroups.Length!=4)productionGroups=null;
                    V5Reset();
                    productionRules=draft;
                    organicGrowth=organicExperiment||v6Experiment;
                    int density=tileResidentialDensity;
                    try{
                        tileResidentialDensity=density*setup.fill/100;
                        if(v6Experiment){
                            GenerateBranchGrowth();
                            v6Report=AcceptedGrowthReport();
                        }else GenerateLocalEstatesV3(true);
                        v5Generated=organicGrowth;
                        v5Step=v5Total;
                    }finally{tileResidentialDensity=density;organicGrowth=false;branchGrowth=false;}
                    if(regenerate)GUIUtility.ExitGUI();
                }
                if(organicExperiment)V5PlaybackControls();
                if(v6Experiment&&v5Generated&&v6Report!=null)V6Counts();
                if(v6Experiment)v6Advanced=EditorGUILayout.Foldout(v6Advanced,"Advanced",true);
                if(!v6Experiment||v6Advanced){
                if(v6Experiment)GUILayout.Label("Branch targets replace legacy count, feeder-density and street-budget gates. V5.1 retains those settings.",EditorStyles.wordWrappedMiniLabel);
                if(foldRiver=EditorGUILayout.Foldout(foldRiver,"River",true)){
                    tileWater=EditorGUILayout.Toggle("Enable River",tileWater);
                    tileWidth=FloatSlide("River width (m)",tileWidth,8,36);
                    tileMeander=FloatSlide("Meander strength",tileMeander,0,1);
                    tileBankClearance=FloatSlide("Bank clearance (m)",tileBankClearance,0,12);
                    if(tileRiver!=null)GUILayout.Label($"{tileBridges.Count} bridges");
                }
                if(foldRoads=EditorGUILayout.Foldout(foldRoads,"Roads",true)){
                    GUILayout.Label("Main A-roads",EditorStyles.boldLabel);
                    if(!v6Experiment)tileMains=Slide("Count",tileMains,1,3);
                    tileMainCurve=FloatSlide("A-road curvature",tileMainCurve,0,1);
                    GUILayout.Label("Secondary routes",EditorStyles.boldLabel);
                    tileYellowCurve=FloatSlide("Yellow curvature",tileYellowCurve,0,1);
                    if(!v6Experiment)tileCount=Slide("Count (branch stations)",tileCount,5,16);
                    tileAngleMin=Slide("Min bearing (°)",tileAngleMin,40,125);
                    tileAngleMax=Slide("Max bearing (°)",Math.Max(tileAngleMin,tileAngleMax),tileAngleMin,140);
                    if(!v6Experiment)tileSpacing=Slide("Spacing (m)",tileSpacing,240,490);
                    if(v6Experiment)v6YellowSeparation=Slide("Secondary Separation (m)",v6YellowSeparation,0,400);
                    else if(organicExperiment)
                        v51YellowSeparation=Slide("Minimum Secondary Road Separation (m)",v51YellowSeparation,0,400);
                    tileReach=Slide("Length (m)",tileReach,300,640);
                    GUILayout.Label("Blue spines and estates",EditorStyles.boldLabel);
                    tileBlueCurve=FloatSlide("Blue curvature",tileBlueCurve,0,1);
                    if(!v6Experiment)tileDensity=Slide("Feeder density",tileDensity,0,100);
                    tileConnect=Slide("Connect (%)",tileConnect,0,100);
                    tileMin=Slide(v6Experiment?"Min spine reach (m)":"Min size (m)",tileMin,140,340);
                    tileMax=Slide(v6Experiment?"Max spine reach (m)":"Max size (m)",Math.Max(tileMin,tileMax),tileMin,440);
                    tileTilt=Slide("Rotation ± (°)",tileTilt,0,28);
                    tileSetback=Slide("Setback (m)",tileSetback,0,10);
                    tileSeparation=Slide("Estate Plot Clearance (m)",tileSeparation,0,24);
                    if(v6Experiment)v6BlueSeparation=Slide("Blue Spine Separation (m)",v6BlueSeparation,0,250);
                }
                if(foldResidential=EditorGUILayout.Foldout(foldResidential,"Residential",true)){
                    tileResidentialDensity=Slide("Residential density (%)",tileResidentialDensity,0,100);
                    tileLength=Slide("Length (m)",tileLength,45,190);
                    if(!v6Experiment)tileArms=Slide("Branch budget",tileArms,2,12);
                    tileDepth=Slide("Depth",tileDepth,1,2);
                    if(organicExperiment){
                        v51BranchChance=Slide("Extra grey-to-grey branches (%)",v51BranchChance,0,100);
                        v51TurnChance=Slide("Corner turns (%)",v51TurnChance,0,100);
                    }
                    tileHeads=Slide("Turning heads (%)",tileHeads,0,100);
                    tileMix=Slide("Semi weight (%)",tileMix,1,99);
                    tileFrontage=Slide("Roadside (%)",tileFrontage,0,100);
                    tileAssigned=GUILayout.Toggle(tileAssigned,"Include published group / zone assets");
                }
                if(foldCommercial=EditorGUILayout.Foldout(foldCommercial,"Commercial",true)){
                    tileShopDensity=Slide("Shop density (%)",tileShopDensity,0,100);
                    tileShopFrontage=Slide("High-street frontage (m)",tileShopFrontage,60,800);
                    tileShopRadius=Slide("High-street radius (m)",tileShopRadius,60,350);
                }
                if(foldIndustrial=EditorGUILayout.Foldout(foldIndustrial,"Industrial",true)){
                    tileIndustryDensity=Slide("Industry density (%)",tileIndustryDensity,0,100);
                    tileIndustrySites=Slide("Industrial sites",tileIndustrySites,1,6);
                    tileIndustryFrontage=Slide("Frontage per site (m)",tileIndustryFrontage,40,800);
                    tileIndustryRadius=Slide("Site radius (m)",tileIndustryRadius,60,350);
                }
                if(v6Experiment)V6BuildingControls();
                if(foldVegetation=EditorGUILayout.Foldout(foldVegetation,"Vegetation",true)){
                    tileBelt=Slide("Belt width (m)",tileBelt,0,55);
                    tileTrees=Slide("Tree density (%)",tileTrees,0,100);
                }
                }
                if(foldDiagnostics=EditorGUILayout.Foldout(foldDiagnostics,"Diagnostics",true)){
                tileGrid=GUILayout.Toggle(tileGrid,"Local grid · 1 m when zoomed");
                tileHierarchy=GUILayout.Toggle(tileHierarchy,"Road hierarchy");
                tileOwners=GUILayout.Toggle(tileOwners,"Plot ownership");
                tileEdges=GUILayout.Toggle(tileEdges,"Shared edges");
                tileZones=GUILayout.Toggle(tileZones,"Building land-use colours");
                tileGroupOverlay=GUILayout.Toggle(tileGroupOverlay,"Estate group colours");
                tileEstateOutlines=GUILayout.Toggle(tileEstateOutlines,"Estate boundaries / hover");
                int pairs=0,heads=0;
                foreach(var e in districts){
                    pairs+=e.pairs;
                    foreach(var road in e.roads)if(road.turn)heads++;
                }
                {
                    int estateHomes=v3Lots.FindAll(l=>l.use==Use.Housing&&l.estate!=null).Count;
                    int roadHomes=v3Lots.FindAll(l=>l.use==Use.Housing&&l.estate==null).Count;
                    int occupied=districts.FindAll(e=>v3Lots.Exists(l=>l.estate==e)).Count;
                    GUILayout.Label($"{occupied} estates · {estateHomes} homes · {pairs} pairs");
                    if(occupied<districts.Count)GUILayout.Label($"{districts.Count-occupied} connected access-only grids");
                    GUILayout.Label($"{roadHomes} roadside · {estateHomes+roadHomes} total · {heads} heads");
                    GUILayout.Label($"  Yellow {v3Lots.FindAll(l=>l.estate==null&&l.use==Use.Housing&&l.roadKind==2).Count} · A-road {v3Lots.FindAll(l=>l.estate==null&&l.use==Use.Housing&&l.roadKind==3).Count}");

                    GUILayout.Label($"{v3MainCount} A-roads · {v3SecondaryCount} secondary routes");
                    GUILayout.Label($"{v4FeederCount} residential feeders · {v4GreyCount} residential streets");
                    GUILayout.Label($"{v4FeederTrials} feeder trials · {v4GreyTrials} grey trials");
                    if(organicExperiment){
                        int detached=0,terraced=0,semi=0,other=0,rejected=0;
                        foreach(var lot in v3Lots)if(lot.asset&&lot.use==Use.Housing){
                            if(lot.party!=0)semi++;
                            else if(lot.asset.TerracedPlacement)terraced++;
                            else if(lot.asset.category==BuildingCategory.Detached)detached++;
                            else other++;
                        }
                        foreach(var item in v3Rejects)rejected+=item.Value;
                        GUILayout.Label($"{v3Lots.FindAll(l=>l.asset).Count} accepted plots · {rejected} candidate rejections");
                        GUILayout.Label($"{detached} detached · {terraced} terraced · {semi} semi homes · {other} other");
                        GUILayout.Label($"{localLinks.Count+v4GreyCount} road segments");
                    }
                    GUILayout.Label($"{v3Used/10000:F1} ha plots / {v3Developable/10000:F1} ha developable");
                    GUILayout.Label($"{Mathf.Max(0,4*mapHalf*mapHeight-v3Developable)/10000:F1} ha water / road reserve (estimate)");
                    GUILayout.Label($"Plot coverage {(v3Developable>0?100*v3Used/v3Developable:0):F1}% · overlaps {v3AcceptedOverlaps}");
                    foreach(var key in v3Eligible.ContainsKey("Orange left")?new[]{"Orange left","Orange right","Yellow left","Yellow right"}:new[]{"Yellow left","Yellow right"}){
                        v3Eligible.TryGetValue(key,out float length);v3Filled.TryGetValue(key,out float filled);
                        v3Usable.TryGetValue(key,out float usable);
                        GUILayout.Label($"{key}: {filled:F0}/{length:F0} m ({(length>0?100*filled/length:0):F0}%)");
                        GUILayout.Label($"  {usable:F0} m unblocked before packing");
                    }
                    for(int i=0;i<4;i++){
                        int group=i;
                        var colour=GUI.color;GUI.color=GroupColour(i);
                        GUILayout.Label($"{GroupLabel(i)} · {v3Lots.FindAll(l=>l.group==group&&l.use==Use.Housing&&l.estate!=null).Count} estate homes");
                        GUILayout.Label($"  {v3Lots.FindAll(l=>l.group==group&&l.use==Use.Housing&&l.estate==null).Count} roadside");
                        GUI.color=colour;
                    }
                    foreach(var zone in new[]{Use.Shops,Use.Industry}){
                        var colour=GUI.color;GUI.color=ZoneColour(zone);
                        GUILayout.Label($"{zone} · {v3Lots.FindAll(l=>l.use==zone).Count} plots ({v3Lots.FindAll(l=>l.use==zone&&!l.asset).Count} placeholders)");
                        GUI.color=colour;
                    }
                    foreach(var entry in v3Rejects)GUILayout.Label($"{entry.Key}: {entry.Value}");
                    foreach(var zone in v3Zones){
                        int frontage=0;foreach(var lot in zone.lots)frontage+=lot.width;
                        GUILayout.Label($"{zone.name}: {zone.lots.Count} plots · {frontage} m");
                        if(zone.reason!=null)EditorGUILayout.HelpBox(zone.reason,MessageType.Warning);
                    }
                    if(tileV3Notice!=null)EditorGUILayout.HelpBox(tileV3Notice,MessageType.Warning);
                    if(foldCatalogue=EditorGUILayout.Foldout(foldCatalogue,"Published template eligibility",true)){
                        GUILayout.Label($"{tilePatterns.FindAll(p=>p.use==Use.Shops).Count} eligible shop templates");
                        GUILayout.Label($"{tilePatterns.FindAll(p=>p.use==Use.Industry).Count} eligible industrial templates");
                        foreach(var item in tileCatalogueAudit)EditorGUILayout.HelpBox(item,MessageType.Info);
                    }
                }
                GUILayout.Label("Wheel to zoom · drag to pan");
                if(GUILayout.Button("Fit map")){tileZoom=1;tilePan=Vector2.zero;}
                }
            }
        }

        void ExperimentMap(Rect area){
            if(tileSpace==null)return;
            V5Tick();
            GUI.BeginGroup(area);
            try{
                var centre=area.size*.5f;
                var ev=Event.current;
                if(GUIUtility.hotControl==0&&new Rect(Vector2.zero,area.size).Contains(ev.mousePosition)){
                    if(tileEstateOutlines&&EditorWindow.mouseOverWindow)EditorWindow.mouseOverWindow.wantsMouseMove=true;
                    if(ev.type==EventType.ScrollWheel){
                        float old=tileZoom;
                        tileZoom=Mathf.Clamp(old*Mathf.Pow(1.15f,-ev.delta.y),1,20);
                        tilePan=(tilePan+centre-ev.mousePosition)*(tileZoom/old)+ev.mousePosition-centre;
                        ev.Use();GUI.changed=true;
                    }else if(ev.type==EventType.MouseDrag){
                        tilePan+=ev.delta;ev.Use();GUI.changed=true;
                    }else if(ev.type==EventType.MouseMove&&tileEstateOutlines&&EditorWindow.mouseOverWindow)
                        EditorWindow.mouseOverWindow.Repaint();
                }
                if(ev.type!=EventType.Repaint)return;
                float scale=tileZoom*Mathf.Min(centre.x/mapHalf,centre.y/mapHeight);
                var mapRect=new Rect(centre.x+tilePan.x-mapHalf*scale,centre.y+tilePan.y-mapHeight*scale,mapHalf*2*scale,mapHeight*2*scale);
                var hover=(ev.mousePosition-centre-tilePan)/scale;
                var mouse=ev.mousePosition;
                string hoverText=null;
                EditorGUI.DrawRect(new Rect(Vector2.zero,area.size),new Color(.12f,.14f,.12f));
                GUI.BeginGroup(mapRect);
                try{
                Vector3 Screen(Vector2 v)=>new Vector2(mapHalf,mapHeight)*scale+v*scale;
                var ink=new Color(.14f,.2f,.12f);
                var asphalt=new Color(.65f,.66f,.64f);
                var lawn=new Color(.59f,.72f,.37f);
                var roof=new Color(.62f,.35f,.23f);
                void Line(Vector2 a,Vector2 b,float width,Color color){
                    Handles.color=color;
                    Handles.DrawAAPolyLine(Mathf.Max(1,width*scale),Screen(a),Screen(b));
                }
                void Disc(Vector2 p,float size,Color color){
                    var v=Screen(p);
                    float s=size*scale;
                    if(v.x+mapRect.x< -s||v.y+mapRect.y< -s||v.x+mapRect.x>area.width+s||v.y+mapRect.y>area.height+s)return;
                    Handles.color=color;Handles.DrawSolidDisc(v,Vector3.forward,s);
                }
                var points=new Vector3[4];
                void Strip(Vector2 a,Vector2 b,Vector2 c,Vector2 d,Color color){
                    points[0]=Screen(a);points[1]=Screen(b);points[2]=Screen(c);points[3]=Screen(d);
                    Handles.color=color;
                    Handles.DrawAAConvexPolygon(points);
                }
                void Box(Vector2 p,Vector2 u,Vector2 v,Color c){
                    points[0]=Screen(p);points[1]=Screen(p+u);points[2]=Screen(p+u+v);points[3]=Screen(p+v);
                    Handles.DrawSolidRectangleWithOutline(points,c,ink);
                }
                EditorGUI.DrawRect(new Rect(0,0,mapRect.width,mapRect.height),new Color(.28f,.46f,.22f));
                var saved=Handles.color;
                Handles.BeginGUI();
                try{
                    for(int i=1;i<tileBanks.Count;i++){
                        var a=tileBanks[i-1];var b=tileBanks[i];
                        Strip(a.left,a.right,b.right,b.left,new Color(.09f,.48f,.55f));
                    }
                    if(V5Complete)foreach(var tree in woods)
                        Disc(tree.p,tree.size,new Color(.09f,.19f+.024f*tree.size,.1f));
                    for(int i=0;i<localLinks.Count;i++){
                        if(!V5Visible(i))continue;
                        var l=localLinks[i];
                        var join=tileNormals[i];
                        float w=l.kind==3?20:l.kind==2?14:l.kind==4?10:12;
                        Color c=!tileHierarchy?asphalt:l.kind==3?new Color(1,.52f,.09f):l.kind==1?new Color(.47f,.67f,.88f):l.kind==4?asphalt:new Color(1,.8f,.33f);
                        var a=join.first*(w*.5f);var b=join.last*(w*.5f);
                        Strip(l.a-a,l.a+a,l.b+b,l.b-b,c);
                    }
                    int id=0;
                    var displayedLots=new List<V3Lot>(v3Lots);
                    if(V5Active)foreach(var removed in v5Removed)if(v5Step<removed.Value)displayedLots.Add(removed.Key);
                    foreach(var lot in displayedLots){
                        if(!V5Visible(lot))continue;
                        var point=Screen(lot.p);float margin=(lot.width+lot.depth)*scale;
                        if(point.x+mapRect.x< -margin||point.y+mapRect.y< -margin||point.x+mapRect.x>area.width+margin||point.y+mapRect.y>area.height+margin)continue;
                        var grass=tileOwners?Color.HSVToRGB(Mathf.Repeat(++id*.618f,1),.43f,.82f):
                            tileGroupOverlay&&lot.use==Use.Housing?GroupColour(lot.group):lawn;
                        Box(lot.p,lot.along*lot.width,lot.rear*lot.depth,grass);
                        if(lot.depth>lot.core)Box(lot.p+lot.rear*lot.core,lot.along*lot.width,lot.rear*(lot.depth-lot.core),new Color(.39f,.56f,.28f));
                        float inset=lot.party==0?Mathf.Min(2,lot.width*.18f):0;
                        float setback=Mathf.Min(5,lot.core*.23f);
                        float footprint=Mathf.Min(lot.core-setback,lot.use==Use.Housing?8:lot.core*.7f);
                        var buildingColour=tileZones?ZoneColour(lot.use):lot.use==Use.Housing?roof:lot.use==Use.Shops?new Color(.68f,.40f,.16f):new Color(.32f,.37f,.43f);
                        if(lot.footprint!=null&&lot.footprint.Length>0)foreach(var rect in lot.footprint){
                            int x=lot.mirror?lot.width-rect.xMax:rect.x;
                            Box(lot.p+lot.along*x+lot.rear*rect.y,lot.along*rect.width,lot.rear*rect.height,buildingColour);
                        }else Box(lot.p+lot.along*inset+lot.rear*setback,lot.along*(lot.width-2*inset),lot.rear*footprint,buildingColour);
                        if(lot.use!=Use.Housing&&!lot.asset){
                            Line(lot.p,lot.p+lot.along*lot.width+lot.rear*lot.depth,.35f,Color.white);
                            Line(lot.p+lot.along*lot.width,lot.p+lot.rear*lot.depth,.35f,Color.white);
                        }
                    }
                    int estateIndex=0;
                    foreach(var e in districts){
                        estateIndex++;
                        Vector2 W(Vector2 p)=>e.World(p);
                        if(V5Complete&&tileEstateOutlines&&e.Contains(hover))
                            hoverText=$"Estate {estateIndex} · {GroupLabel(e.style)} · Residential · {e.plotCount} plots";

                        for(int pass=0;pass<2;pass++){
                            float half=e.organic?(pass==0?e.organicHalf:e.organicAsphaltHalf):pass==0?5:3;
                            Color c=pass==0?new Color(.79f,.79f,.73f):asphalt;
                            for(int roadIndex=0;roadIndex<e.roads.Count;roadIndex++){
                                if(!V5Visible(e,roadIndex))continue;
                                var road=e.roads[roadIndex];
                                var along=(road.b-road.a).normalized*half;
                                var side=new Vector2(-along.y,along.x);
                                var a=road.a-along;
                                var b=e.squareEnds.Contains(roadIndex)?road.b+(pass==0?(road.b-road.a).normalized*(e.organicHalf-e.organicAsphaltHalf):Vector2.zero):road.b+along;
                                Strip(W(a-side),W(a+side),W(b+side),W(b-side),c);
                                if(road.turn)Disc(W(road.b),half+3,c);
                            }
                        }
                        if(V5Complete&&tileGrid){
                            int step=scale<3?5:1;
                            var tint=new Color(1,1,1,.24f);
                            for(int n=-e.radius;n<=e.radius;n+=step){
                                Line(W(new Vector2(n,-e.radius)),W(new Vector2(n,e.radius)),0,tint);
                                Line(W(new Vector2(-e.radius,n)),W(new Vector2(e.radius,n)),0,tint);
                            }
                        }
                        if(V5Complete&&tileEdges)foreach(var edge in e.seams)Line(W(edge.a),W(edge.b),.35f,Color.yellow);
                        if(V5Complete&&tileEstateOutlines)foreach(var edge in e.outline)
                            Line(W(edge.a),W(edge.b),.65f,tileGroupOverlay?GroupColour(e.style):Color.white);
                    }
                    if(V5Complete&&tileEdges)foreach(var edge in v3Seams)Line(edge.a,edge.b,.35f,Color.yellow);
                    if(tileEstateOutlines)foreach(var zone in v3Zones){
                        if(v6Experiment&&!V5Complete)continue;
                        foreach(var edge in zone.outline)Line(edge.a,edge.b,.65f,ZoneColour(zone.use));
                        foreach(var lot in zone.lots)if(lot.Box.Contains(hover))
                            hoverText=$"{zone.name} · {(zone.use==Use.Shops?"Commercial":"Industrial")} · {zone.lots.Count} plots";
                    }
                }finally{Handles.color=saved;Handles.EndGUI();}
                foreach(var zone in v3Zones){
                    if(v6Experiment&&!V5Complete&&!zone.lots.Exists(l=>V5Visible(l)))continue;
                    var point=Screen(zone.anchor);
                    var label=new Rect(point.x-70,point.y-12,140,23);
                    EditorGUI.DrawRect(label,new Color(.08f,.12f,.10f,.91f));
                    var colour=GUI.color;GUI.color=ZoneColour(zone.use);
                    GUI.Label(label,zone.name+(zone.reason!=null?" *":""),EditorStyles.boldLabel);
                    GUI.color=colour;
                }
                }finally{GUI.EndGroup();}
                if(hoverText!=null&&new Rect(Vector2.zero,area.size).Contains(mouse)){
                    var label=new Rect(Mathf.Clamp(mouse.x+12,0,Mathf.Max(0,area.width-390)),Mathf.Clamp(mouse.y+16,0,Mathf.Max(0,area.height-25)),390,25);
                    EditorGUI.DrawRect(label,new Color(.08f,.12f,.10f,.95f));GUI.Label(label,hoverText,EditorStyles.boldLabel);
                }
            }finally{GUI.EndGroup();}
        }

    }
}
