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

        // Preview-only dimensions. No template or bake is resized.
        internal sealed class EstateStudy
        {
            internal const float Core=23,Mask=2,Buffer=12;
            internal sealed class Lot {
                public Rect body,soft;
                public readonly List<Rect> garden=new List<Rect>();
                public void Trim(Rect overlap){
                    // Only split at endpoints of a real overlap. Unopposed
                    // portions keep the full two metres.
                    for(int i=garden.Count-1;i>=0;i--){
                        var r=garden[i];
                        if(!r.Overlaps(overlap))continue;
                        garden.RemoveAt(i);
                        float a=Mathf.Max(r.yMin,overlap.yMin),b=Mathf.Min(r.yMax,overlap.yMax);
                        if(a>r.yMin)garden.Add(Rect.MinMaxRect(r.xMin,r.yMin,r.xMax,a));
                        if(b<r.yMax)garden.Add(Rect.MinMaxRect(r.xMin,b,r.xMax,r.yMax));
                        float mid=overlap.center.x;
                        garden.Add(Rect.MinMaxRect(side>0?r.xMin:mid,a,side>0?mid:r.xMax,b));
                    }
                }
                public float face;
                public int side;
                public bool mirror;
                public BuildingTemplate template;
            }
            internal readonly List<Lot> lots=new List<Lot>();
            internal readonly List<Rect> overlaps=new List<Rect>();
            internal readonly List<(Vector2 a,Vector2 b)> seams=new List<(Vector2,Vector2)>();
            internal readonly List<(Vector2 a,Vector2 b)> measures=new List<(Vector2,Vector2)>();
            internal readonly List<(Vector2 p,string reason)> rejects=new List<(Vector2,string)>();
            internal readonly List<Route> streets=new List<Route>();
            internal readonly float size,road,paving,setback,distributor;
            internal float Min=float.PositiveInfinity,Max;
            internal int pairs;
            internal string style;
            readonly List<Design> designs=new List<Design>();
            readonly Dictionary<BuildingTemplate,int> counts=new Dictionary<BuildingTemplate,int>();
            readonly System.Random rng;
            readonly Options options;
            readonly Rules rules;
            readonly WorkshopGroups.Group group;
            GardenRoads obstacles;
            readonly float gap;
            sealed class Arm { public int side,dir; public float junction,begin,end; }
            float Edge=>road*.5f+paving+setback;
            internal EstateStudy(Rules r,Options opt,int seed,float metres,float spacing,int count,float length,float curve,float plotGap){
                size=metres;rules=r;options=opt;gap=plotGap;rng=new System.Random(seed);
                road=Asphalt(r,Use.Local);distributor=Asphalt(r,Use.Secondary);
                paving=r.pavement;setback=Mathf.Max(.5f,opt.setback);
                foreach(var t in opt.catalogue){
                    var d=Read(t);
                    if(d!=null&&d.zone==Use.Housing&&d.w>0&&(d.weight=opt.WeightOf(t))>0)designs.Add(d);
                }
                if(designs.Count==0)throw new InvalidOperationException("No eligible residential templates in the active catalogue.");
                var groups=WorkshopGroups.Load();
                group=groups?groups.Choose(seed,g=>designs.Exists(d=>g.Includes(d.asset))):null;
                style=group?.title??"Open catalogue";
                float centre=size*.5f;
                float baseY=Buffer+distributor*.5f+paving;
                float top=size-Buffer-Edge-3;
                if(centre<Buffer+3*Edge+spacing+Core+Mask+2||top-baseY<130)
                    throw new InvalidOperationException("Increase estate size for these road widths and setbacks.");
                streets.Add(new Route{use=Use.Secondary,points=new[]{new Vector2(0,baseY),new Vector2(centre,baseY),new Vector2(size,baseY)}});
                var spine=new List<Vector2>{new Vector2(centre,baseY)};
                var arms=new List<Arm>();
                float turn=curve*14;
                for(int i=0;i<count;i++){
                    int sign=i%2==0?-1:1;
                    int dir=i<2?1:-1;
                    float j=dir>0?baseY+18+(i%2)*10:top-10-(i%2)*10;
                    float begin=j+dir*(turn+Edge+2);
                    bool split=sign<0?count>=3:count>=4;
                    float limit=split?(baseY+top)*.5f-dir*(Edge+5):top-2;
                    float end=begin+dir*Mathf.Min(length,dir*(limit-begin));
                    if(dir*(end-begin)<12){rejects.Add((new Vector2(centre,j),"Short arm"));continue;}
                    spine.Add(new Vector2(centre,j));
                    arms.Add(new Arm{side=sign,dir=dir,junction=j,begin=begin,end=end});
                }
                spine.Add(new Vector2(centre,top));spine.Sort((a,b)=>a.y.CompareTo(b.y));
                streets.Add(new Route{use=Use.Local,points=spine.ToArray()});
                obstacles=BoundaryRoads(streets,r);
                foreach(int sign in new[]{-1,1}){
                    float start=baseY+distributor*.5f+paving+2;
                    var exits=arms.FindAll(a=>a.side==sign);
                    exits.Sort((a,b)=>a.junction.CompareTo(b.junction));
                    foreach(var arm in exits){
                        Pack(start,arm.junction-Edge-1,sign,(a,b)=>centre+sign*Edge);
                        start=arm.junction+Edge+1;
                    }
                    Pack(start,top-2,sign,(a,b)=>centre+sign*Edge);
                }
                int spineLots=lots.Count;
                foreach(var arm in arms){
                    int sign=arm.side,dir=arm.dir;
                    float lo=Mathf.Min(arm.begin,arm.end),hi=Mathf.Max(arm.begin,arm.end);
                    var anchor=lots.Find(h=>h.side==sign&&h.body.yMax>lo&&h.body.yMin<hi&&Mathf.Abs(h.face-centre)<Edge+.01f);
                    if(anchor==null){rejects.Add((new Vector2(centre,arm.junction),"No spine frontage"));continue;}
                    float rear=sign>0?anchor.soft.xMax:anchor.soft.xMin;
                    float axis=rear+sign*(spacing-Core-Mask+Edge);
                    float Bow(float y)=>curve*Mathf.Min(.85f,Mathf.Max(0,50-spacing))*Mathf.Sin(Mathf.PI*Mathf.Clamp01((y-lo)/(hi-lo)));
                    var path=new List<Vector2>{new Vector2(centre,arm.junction),new Vector2(axis-sign*turn,arm.junction)};
                    if(turn>0)for(int k=1;k<=8;k++){
                        float angle=k*Mathf.PI/16;
                        path.Add(new Vector2(axis+sign*turn*(Mathf.Sin(angle)-1),arm.junction+dir*turn*(1-Mathf.Cos(angle))));
                    }
                    for(int k=0;k<=24;k++){
                        float y=Mathf.Lerp(arm.begin,arm.end,k/24f);
                        path.Add(new Vector2(axis+sign*Bow(y),y));
                    }
                    var route=new Route{use=Use.Local,points=path.ToArray()};
                    var test=BoundaryRoads(new[]{route},r);
                    if(lots.Exists(h=>Blocked(test,h.body)||Blocked(test,h.soft))){
                        rejects.Add((path[0],"Junction clearance"));continue;
                    }
                    streets.Add(route);obstacles=BoundaryRoads(streets,r);
                    // One straight frontage per unit, tangent to the nearest pavement.
                    Pack(lo,hi,-sign,(a,b)=>axis+sign*(Mathf.Min(Bow(a),Bow(b))-Edge));
                    Pack(lo,hi,sign,(a,b)=>axis+sign*(Bow(Mathf.Clamp((lo+hi)*.5f,a,b))+Edge));
                }
                for(int i=0;i<spineLots;i++)for(int k=spineLots;k<lots.Count;k++){
                    var a=lots[i];var b=lots[k];
                    if(a.side==b.side||(b.face-a.face)*a.side<=0)continue;
                    float l=Mathf.Max(a.body.yMin,b.body.yMin),u=Mathf.Min(a.body.yMax,b.body.yMax);
                    if(u-l<.001f)continue;
                    float distance=Mathf.Abs(a.face-b.face);
                    Min=Mathf.Min(Min,distance);Max=Mathf.Max(Max,distance);
                    if(u-l>4)measures.Add((new Vector2(a.face,(u+l)*.5f),new Vector2(b.face,(u+l)*.5f)));
                }
            }
            static bool Blocked(GardenRoads map,Rect box){
                var loop=new[]{box.min,new Vector2(box.xMax,box.yMin),box.max,new Vector2(box.xMin,box.yMax)};
                foreach(var mask in map.Obstacles(loop))if(PartyOverlap(loop,mask))return true;
                return false;
            }
            static bool Cross(Rect a,Rect b)=>Mathf.Min(a.xMax,b.xMax)-Mathf.Max(a.xMin,b.xMin)>.0001f&&
                Mathf.Min(a.yMax,b.yMax)-Mathf.Max(a.yMin,b.yMin)>.0001f;

            void Pack(float start,float end,int sign,Func<float,float,float> face){
                for(float y=start;y<end-.01f;){
                    var pool=designs.FindAll(d=>d.w*d.min<=end-y+.001f);
                    bool placed=false;string reason="Frontage too short";
                    while(pool.Count>0){
                        bool themed=group!=null&&pool.Exists(d=>group.Includes(d.asset));
                        int total=0;
                        foreach(var d in pool)if(!themed||group.Includes(d.asset))total+=d.weight;
                        int pick=rng.Next(total);
                        var choice=pool.Find(d=>(!themed||group.Includes(d.asset))&&(pick-=d.weight)<0);
                        pool.Remove(choice);
                        var unit=new List<Design>();float span=0;
                        for(int j=0;j<choice.min;){
                            var item=choice;
                            if(choice.edge!=null&&j>0){
                                var compatible=designs.FindAll(d=>d.edge==choice.edge&&d.pair==choice.pair&&d.min<=choice.min&&
                                    (!themed||group.Includes(d.asset))&&(!SamePrefab(d.asset,unit[j-1].asset)||
                                    !choice.pair&&(j<2||!SamePrefab(d.asset,unit[j-2].asset))));
                                if(compatible.Count==0)break;
                                item=compatible[rng.Next(compatible.Count)];
                            }
                            int step=choice.pair?2:1;
                            for(int k=0;k<step;k++){unit.Add(item);span+=item.w;}
                            j+=step;
                        }
                        if(unit.Count!=choice.min||y+span>end+.001f){reason="Terrace fit";continue;}
                        float x=face(y,y+span),at=y;
                        var batch=new List<Lot>();
                        foreach(var item in unit){
                            var t=item.asset;
                            int limit=t.uniquePerChunk?1:options.weights?.Find(w=>w.template==t)?.maximum??0;
                            counts.TryGetValue(t,out int n);
                            if(limit>0&&n+batch.FindAll(h=>h.template==t).Count>=limit){reason="Template limit";break;}
                            var lot=new Lot{face=x,side=sign,template=t,mirror=choice.pair&&((batch.Count%2==1)^choice.mirror^(sign>0)),
                                body=new Rect(sign>0?x:x-Core,at,Core,item.w),
                                soft=new Rect(sign>0?x+Core:x-Core-Mask,at,Mask,item.w)};
                            if(lot.soft.xMin<Buffer||lot.soft.xMax>size-Buffer||at<Buffer||at+item.w>size-Buffer){reason="Green buffer";break;}
                            if(Blocked(obstacles,lot.body)||Blocked(obstacles,lot.soft)){reason="Road reserve";break;}
                            if(lots.Exists(h=>Cross(h.body,lot.body)||Cross(h.body,lot.soft)||Cross(h.soft,lot.body)||
                                h.side==sign&&Cross(h.soft,lot.soft))){reason="Protected plot";break;}
                            lot.garden.Add(lot.soft);batch.Add(lot);at+=item.w;
                        }
                        if(batch.Count!=unit.Count)continue;
                        foreach(var lot in batch){
                            foreach(var h in lots)if(Cross(h.soft,lot.soft)){
                                var overlap=Rect.MinMaxRect(Mathf.Max(h.soft.xMin,lot.soft.xMin),Mathf.Max(h.soft.yMin,lot.soft.yMin),
                                    Mathf.Min(h.soft.xMax,lot.soft.xMax),Mathf.Min(h.soft.yMax,lot.soft.yMax));
                                overlaps.Add(overlap);h.Trim(overlap);lot.Trim(overlap);
                                seams.Add((new Vector2(overlap.center.x,overlap.yMin),new Vector2(overlap.center.x,overlap.yMax)));
                            }
                            lots.Add(lot);counts.TryGetValue(lot.template,out int n);counts[lot.template]=n+1;
                        }
                        if(choice.pair)pairs+=batch.Count/2;
                        y=at+gap;placed=true;break;
                    }
                    if(placed)continue;
                    rejects.Add((new Vector2(face(y,y),y),reason));
                    if(reason=="Frontage too short"||end-y<12)break;
                    y+=2;
                }
            }
        }

        internal sealed class ParcelStudy
        {
            internal sealed class Home
            {
                public Vector2 front,right,door,gate;
                public float width,back,depth;
                public bool housing;
                public int id,route;
                public Pocket block;
                public readonly List<Vector2[]> fill=new List<Vector2[]>();
                public Vector2[] pocket;
                public string rejection;
                public readonly List<Home> matches=new List<Home>();
                public float Proposed=>pocket==null?0:Area2(pocket)*.5f;
                public float Final=>land==null?0:Area2(land)*.5f;
                public Vector2 Away=>Normal(right);
                public Vector2 Rear=>front+Away*back;
                public Vector2 L=>Rear-right*(width*.5f);
                public Vector2 R=>Rear+right*(width*.5f);
                public Vector2[] body,protectedLand,proposal,land,approach;
                public Vector2[] Strip(float start,float finish,float flare=0){
                    var a=front+Away*start;var b=front+Away*finish;
                    var w=right*(width*.5f);
                    return new[]{a-w,a+w,b+w+right*flare,b-w-right*flare};
                }
            }
            internal readonly List<Home> homes=new List<Home>();
            internal readonly List<(Vector2 a,Vector2 b)> shared=new List<(Vector2,Vector2)>();
            internal int added,opposed,empty,resolved;
            internal sealed class Tuning {
                public float rear=55,side=8,angle=63.26f,depth=40;
            }
            internal Tuning limits=new Tuning();
            readonly Dictionary<Vector2Int,List<Home>> bins=new Dictionary<Vector2Int,List<Home>>();
            readonly GardenRoads roads;
            readonly TownshipPlan plan;
            readonly Dictionary<BuildingTemplate,Rect> bounds=new Dictionary<BuildingTemplate,Rect>();
            internal ParcelStudy(TownshipPlan source){
                plan=source;roads=BoundaryRoads(plan.routes,plan.rules);
            }
            static Vector2Int BinAt(Vector2 p)=>Vector2Int.FloorToInt(p/40);
            IEnumerable<Home> Near(Vector2 p,float radius){
                var lo=BinAt(p-Vector2.one*radius);var hi=BinAt(p+Vector2.one*radius);
                var seen=new HashSet<Home>();
                for(int y=lo.y;y<=hi.y;y++)for(int x=lo.x;x<=hi.x;x++)
                    if(bins.TryGetValue(new Vector2Int(x,y),out var bucket))
                        foreach(var h in bucket)if(seen.Add(h))yield return h;
            }
            internal void Add(Home h){
                h.id=homes.Count+1;homes.Add(h);IndexHome(h);
            }
            void IndexHome(Home h){
                var pad=Vector2.one*(h.width*.5f+1);
                var lo=BinAt(Vector2.Min(h.front,h.Rear)-pad);var hi=BinAt(Vector2.Max(h.front,h.Rear)+pad);
                for(int y=lo.y;y<=hi.y;y++)for(int x=lo.x;x<=hi.x;x++){
                    var k=new Vector2Int(x,y);
                    if(!bins.TryGetValue(k,out var bucket))bins[k]=bucket=new List<Home>();
                    bucket.Add(h);
                }
            }

            // The convex building envelope conservatively protects recesses.
            Rect Envelope(BuildingTemplate t){
                if(bounds.TryGetValue(t,out var box))return box;
                int w=Row.WidthOf(t),d=Row.DepthOf(t),l=w,r=0,f=d,b=0;
                if(t.placements!=null)foreach(var piece in t.placements){
                    if(piece==null||!piece.piece||piece.piece.layer!=BuildingLayer.Floor&&piece.piece.layer!=BuildingLayer.Structure)continue;
                    var q=UrbanSurfaceConnections.NormalCell(t,piece.x,piece.y);
                    l=Mathf.Min(l,q.x);r=Mathf.Max(r,q.x+1);f=Mathf.Min(f,q.y);b=Mathf.Max(b,q.y+1);
                }
                return bounds[t]=r>l&&b>f?Rect.MinMaxRect(l,f,r,b):new Rect(0,0,w,d);
            }
            Home Make(PartyLot m,float apron){
                var lot=m.lot;var t=lot.row.At(lot.member);
                var box=Envelope(t);
                if(lot.row.pair&&((lot.member%2==1)^lot.row.firstMirrored))box.x=lot.w-box.xMax;
                var gate=m.NormalCell(t.accessCell);var door=m.NormalCell(t.entranceCell);
                var h=new Home{route=lot.row.route,right=lot.row.right,front=lot.World(new Vector2(lot.w*.5f,0)),width=lot.w,
                    depth=lot.h+(m.soft?2:0),housing=Housing(m),door=lot.World((Vector2)door+Vector2.one*.5f),
                    gate=lot.World(new Vector2(gate.x+.5f,0))};
                h.back=h.housing?Mathf.Max(box.yMax,door.y+1):h.depth;
                h.body=new[]{lot.World(box.min),lot.World(new Vector2(box.xMax,box.yMin)),lot.World(box.max),lot.World(new Vector2(box.xMin,box.yMax))};
                h.protectedLand=h.Strip(-apron,h.back);
                float entry=apron;
                var profile=lot.row.apron;
                int column=lot.offset+gate.x;
                if(profile!=null&&column>=0&&column+1<profile.Length)
                    entry=Mathf.Max(entry,Mathf.Max(profile[column],profile[column+1]));
                h.approach=h.Strip(-entry,h.back);
                h.proposal=h.Strip(h.back,h.depth);
                return h;
            }
            // River banks are piecewise linear. Build exact convex water strips.
            IEnumerable<Vector2[]> Obstacles(Vector2[] loop){
                foreach(var mask in roads.Obstacles(loop))yield return mask;
                var river=plan.river;if(river==null||!river.Active)yield break;
                float lo=loop[0].y,hi=lo;
                foreach(var p in loop){lo=Mathf.Min(lo,p.y);hi=Mathf.Max(hi,p.y);}
                for(int i=Mathf.Max(0,(int)(lo/TownshipRiver.Step));i<river.banks.Length-1&&i*TownshipRiver.Step<=hi;i++){
                    float y=i*TownshipRiver.Step,z=y+TownshipRiver.Step;
                    var a=river.banks[i];var b=river.banks[i+1];
                    yield return new[]{new Vector2(a.x,y),new Vector2(a.y,y),new Vector2(b.y,z),new Vector2(b.x,z)};
                }
            }

            bool Fits(Home h){
                if(h.back+1>h.depth)return false;
                foreach(var p in h.proposal)if(p.x<0||p.y<0||p.x>plan.rules.Size||p.y>plan.rules.Size)return false;
                var core=h.Strip(0,h.back+1);
                foreach(var obstacle in Obstacles(core))if(PartyOverlap(core,obstacle))return false;
                foreach(var other in Near(h.front,h.width+h.depth+2)){
                    if(PartyOverlap(h.approach,other.approach)||PartyOverlap(core,other.protectedLand))return false;
                    if(other.housing&&PartyOverlap(h.protectedLand,other.Strip(other.back,other.back+1)))return false;
                }
                return true;
            }

            // A baked row or a complete infill pattern is a rigid unit. Its
            // internal party walls and mirrored member offsets never change.
            sealed class Unit {
                public readonly List<Home> members=new List<Home>();
                public Home First=>members[0];
                public Home Last=>members[members.Count-1];
                public float station;
                public int sign;
                public string reason;
            }
            readonly List<Unit> units=new List<Unit>();
            internal readonly List<(Home left,Home right,Vector2 a,Vector2 b,string reason)> spacing=
                new List<(Home,Home,Vector2,Vector2,string)>();
            internal int missed;
            static Vector2 EdgePoint(Home h,int side)=>h.front+h.right*(side*h.width*.5f);
            static float Gap(Home left,Home right,Vector2 offset,out Vector2 a,out Vector2 b){
                var x=EdgePoint(left,1);var y=EdgePoint(right,-1)+offset;
                var u=x+left.Away*left.back;var v=y+right.Away*right.back;
                Vector2 bestA=x,bestB=y;
                float best=(x-y).sqrMagnitude;
                void Try(Vector2 p,Vector2 q){
                    float d=(p-q).sqrMagnitude;
                    if(d<best){best=d;bestA=p;bestB=q;}
                }
                Vector2 On(Vector2 p,Vector2 origin,Home h)=>origin+h.Away*Mathf.Clamp(Vector2.Dot(p-origin,h.Away),0,h.back);
                Try(x,On(x,y,right));Try(u,On(u,y,right));Try(On(y,x,left),y);Try(On(v,x,left),v);
                a=bestA;b=bestB;return Mathf.Sqrt(best);
            }
            static float Station(Vector2[] path,Vector2 p,out Vector2 closest,out Vector2 tangent){
                float best=float.PositiveInfinity,at=0,length=0;
                closest=path[0];tangent=Vector2.zero;
                for(int i=1;i<path.Length;i++){
                    var d=path[i]-path[i-1];float span=d.magnitude;
                    if(span<.001f)continue;
                    d/=span;float t=Mathf.Clamp(Vector2.Dot(p-path[i-1],d),0,span);
                    var q=path[i-1]+d*t;float dist=(p-q).sqrMagnitude;
                    if(dist<best){best=dist;at=length+t;closest=q;tangent=d;}
                    length+=span;
                }
                return at;
            }
            static Vector2[] Shift(Vector2[] shape,Vector2 d)=>Array.ConvertAll(shape,v=>v+d);
            string CheckMove(Unit unit,Vector2 delta,float tolerance){
                var path=plan.routes[unit.First.route].points;
                foreach(var h in unit.members){
                    var core=h.Strip(0,h.back);
                    var moved=Shift(core,delta);
                    foreach(var p in moved)if(p.x<0||p.y<0||p.x>plan.rules.Size||p.y>plan.rules.Size)return "Map edge";
                    foreach(var p in new[]{EdgePoint(h,-1),h.gate,EdgePoint(h,1)}){
                        Station(path,p,out var before,out _);
                        Station(path,p+delta,out var after,out var along);
                        var toward=p+delta-after;
                        if(Vector2.Dot(along*unit.sign,h.right)<.98f||Vector2.Dot(toward,h.Away)<=0||
                            Mathf.Abs(toward.magnitude-(p-before).magnitude)>tolerance)return "Road alignment";
                    }
                    foreach(var mask in Obstacles(moved))if(PartyOverlap(moved,mask))return "Road or river";
                    // Reserve the approach from the gate to the pavement as well.
                    Station(path,h.gate+delta,out var roadPoint,out _);
                    var route=plan.routes[h.route];
                    float approach=Vector2.Dot(h.gate+delta-roadPoint,h.Away)-Asphalt(plan.rules,route.use)*.5f-plan.rules.pavement;
                    if(approach<0)return "Entrance setback";
                    var reserve=Shift(h.protectedLand,delta);
                    var access=Shift(h.Strip(-approach,h.back),delta);
                    foreach(var other in Near(h.front+delta,h.width+h.depth+5)){
                        if(unit.members.Contains(other))continue;
                        if(PartyOverlap(reserve,other.protectedLand))return $"Protected plot #{other.id}";
                        if(PartyOverlap(access,other.approach))return $"Entrance blocked by #{other.id}";
                    }
                }
                return null;
            }
            void Move(Unit unit,Vector2 d){
                foreach(var h in unit.members){
                    h.front+=d;h.door+=d;h.gate+=d;
                    var route=plan.routes[h.route];
                    Station(route.points,h.gate,out var roadPoint,out _);
                    h.approach=h.Strip(-Mathf.Max(0,Vector2.Dot(h.gate-roadPoint,h.Away)-
                        Asphalt(plan.rules,route.use)*.5f-plan.rules.pavement),h.back);
                    h.protectedLand=Shift(h.protectedLand,d);h.body=Shift(h.body,d);h.proposal=Shift(h.proposal,d);
                    IndexHome(h);
                }
            }
            void Tighten(Unit previous,Unit current,float target,float tolerance,bool expand,float carry=0){
                var left=previous.Last;var right=current.First;
                var axis=right.right;
                float gap=Gap(left,right,Vector2.zero,out _,out _);
                if(expand?gap>=target+carry-.001f:gap<=target+.001f)return;
                var from=EdgePoint(left,1);var to=EdgePoint(right,-1);
                // Preserve junctions and genuine breaks in development.
                if(Vector2.Dot(left.right,axis)<.98f||Vector2.Distance(from,to)>24||
                    Mathf.Abs(Vector2.Dot(from-to,right.Away))>tolerance+1){
                    current.reason="Street bend or break";return;
                }
                float shift=Vector2.Dot(from-to,axis)+target+carry;
                string why=null;
                // Try the exact station first. On bends back off in decimetres.
                for(int i=0;i<=250;i++){
                    float move=shift+i*.1f;
                    if(!expand&&move>=0||expand&&move>24)break;
                    if(expand&&move<=0)continue;
                    var delta=axis*move;
                    float actual=Gap(left,right,delta,out _,out _);
                    if(actual<target+carry-.001f)continue;
                    if(!expand&&actual>=gap)break;
                    why=CheckMove(current,delta,tolerance);
                    if(why!=null){
                        current.reason=why;
                        if(expand)break;
                        continue;
                    }
                    Move(current,delta);
                    if(Mathf.Abs(actual-target)<.002f)current.reason=null;
                    return;
                }
                current.reason??="No safe position";
            }
            void Arrange(bool repack,float target,float tolerance){
                var groups=new SortedDictionary<int,List<Unit>>();
                foreach(var unit in units){
                    var h=unit.First;
                    var path=plan.routes[h.route].points;
                    float at=Station(path,h.front,out _,out var dir);
                    unit.sign=Vector2.Dot(dir,h.right)>0?1:-1;
                    unit.station=at*unit.sign;
                    int key=h.route*2+(unit.sign>0?1:0);
                    if(!groups.TryGetValue(key,out var group))groups[key]=group=new List<Unit>();
                    group.Add(unit);
                }
                foreach(var group in groups.Values){
                    group.Sort((x,y)=>x.station!=y.station?x.station.CompareTo(y.station):x.First.id.CompareTo(y.First.id));
                    if(repack){
                        // Make room from the far end before closing gaps in street order.
                        var shifts=new float[group.Count];
                        for(int i=1;i<group.Count;i++){
                            var a=group[i-1].Last;var b=group[i].First;
                            float gap=Gap(a,b,Vector2.zero,out _,out _);
                            shifts[i]=Mathf.Max(0,shifts[i-1]+target-gap);
                        }
                        for(int i=group.Count-1;i>0;i--)Tighten(group[i-1],group[i],target,tolerance,true,shifts[i-1]);
                        for(int i=1;i<group.Count;i++)Tighten(group[i-1],group[i],target,tolerance,false);
                    }
                    for(int i=1;i<group.Count;i++){
                        var l=group[i-1].Last;var r=group[i].First;
                        float distance=Gap(l,r,Vector2.zero,out var a,out var b);
                        var reason=repack&&Mathf.Abs(distance-target)>.002f?group[i].reason??"Angled sides":null;
                        if(reason!=null)missed++;
                        spacing.Add((l,r,a,b,reason));
                    }
                }
                // Drop old spatial entries before handing the layout to Stage 1.
                bins.Clear();foreach(var h in homes)IndexHome(h);
            }

            // Retain complete published rows. Only fill available residential
            // frontage, using whole mirrored pairs and known legal terrace mixes.
            internal void Pack(TownshipBake source,bool infill,float target){
                var patterns=new List<Row>();var seen=new HashSet<BuildingTemplate>();
                var sides=new HashSet<(int,int)>();
                var counts=new Dictionary<BuildingTemplate,int>();
                foreach(var row in source.rows){
                    bool residential=true;var unit=new Unit();
                    foreach(var m in PartyMembers(row,0)){
                        var h=Make(m,0);Add(h);unit.members.Add(h);residential&=h.housing;
                        var t=row.At(m.lot.member);counts.TryGetValue(t,out int n);counts[t]=n+1;
                    }
                    if(!residential||unit.members.Count==0)continue;
                    units.Add(unit);
                    if(!infill)continue;
                    var path=plan.routes[row.route].points;
                    float closest=float.PositiveInfinity;int sign=1;
                    for(int j=1;j<path.Length;j++){
                        float d=(path[j]-row.origin).sqrMagnitude;
                        if(d<closest){closest=d;sign=Vector2.Dot(row.right,path[j]-path[j-1])>0?1:-1;}
                    }
                    sides.Add((row.route,sign));
                    if(row.count>=3&&row.At(0).TerracedPlacement&&seen.Add(row.At(0)))patterns.Add(row);
                }
                if(!infill){Arrange(false,0,0);return;}
                var opt=source.settings;
                foreach(var t in opt.catalogue){
                    var d=Read(t);
                    if(d==null||d.zone!=Use.Housing||d.edge!=null||t.uniquePerChunk||opt.WeightOf(t)<=0||!seen.Add(t))continue;
                    patterns.Add(new Row{template=t,count=d.min,pair=d.pair,firstMirrored=d.mirror,span=d.w*d.min});
                }
                patterns.Sort((a,b)=>b.span.CompareTo(a.span));
                for(int id=0;id<plan.routes.Length;id++)foreach(int sign in new[]{1,-1}){
                    if(!sides.Contains((id,sign)))continue;
                    var route=plan.routes[id];var street=new Street(route.points);
                    float road=Asphalt(plan.rules,route.use)*.5f+plan.rules.pavement;
                    float apron=Mathf.Max(.65f,opt.setback)+plan.rules.rounding*.25f;
                    for(float at=4;at<street.Length-4;){
                        float step=1;
                        foreach(var pattern in patterns){
                            float span=pattern.span;
                            if(span<=0||at+span>street.Length-2)continue;
                            var a=street.At(at);var b=street.At(at+span);
                            if(Vector2.Distance(a,b)<span-.5f)continue;
                            var dir=(b-a).normalized*sign;var away=Normal(dir);
                            float rise=0;
                            for(float s=1;s<span;s++)rise=Mathf.Max(rise,Vector2.Dot(street.At(at+s)-a,away));
                            if(rise>opt.tolerance)continue;
                            var row=new Row{route=id,span=span,count=pattern.count,pair=pattern.pair,firstMirrored=pattern.firstMirrored,
                                template=pattern.template,members=pattern.members,right=dir,origin=(a+b-dir*span)*.5f+away*(road+apron+rise)};
                            var members=new List<Home>();var used=new Dictionary<BuildingTemplate,int>();bool valid=true;
                            foreach(var m in PartyMembers(row,0)){
                                var t=row.At(m.lot.member);var gate=m.NormalCell(t.accessCell);var door=m.NormalCell(t.entranceCell);
                                int max=opt.weights?.Find(w=>w.template==t)?.maximum??0;
                                counts.TryGetValue(t,out int n);used.TryGetValue(t,out int k);used[t]=k+1;
                                if(t.uniquePerChunk||max>0&&n+k>=max||gate.y!=0||gate.x<0||gate.x>=m.lot.w||
                                   door.y<0||door.y>=m.lot.h||door.x<0||door.x>=m.lot.w){valid=false;break;}
                                var h=Make(m,apron+rise);
                                if(!Fits(h)){valid=false;break;}
                                members.Add(h);
                            }
                            if(!valid)continue;
                            var filled=new Unit();filled.members.AddRange(members);units.Add(filled);
                            foreach(var h in members){Add(h);added++;}
                            foreach(var pair in used){counts.TryGetValue(pair.Key,out int n);counts[pair.Key]=n+pair.Value;}
                            step=span+target;break;
                        }
                        at+=step;
                    }
                }
                Arrange(true,target,opt.tolerance);
            }

            // Use the same decision path for inspection and generation.
            string Reject(Home h,Home other,List<Home> near,out float gap){
                var d=other.Rear-h.Rear;gap=Vector2.Dot(d,h.Away);
                if(d.sqrMagnitude>limits.rear*limits.rear)return "Beyond rear search";
                if(Vector2.Dot(h.Away,-other.Away)<Mathf.Cos(limits.angle*Mathf.Deg2Rad))return "Outside facing tolerance";
                if(gap<1||Vector2.Dot(-d,other.Away)<1)return "Behind a rear wall";
                if(Mathf.Abs(Vector2.Dot(d,h.right))>(h.width+other.width)*.5f+.35f*gap)return "Too far sideways";
                var side=Normal(d.normalized)*.15f;
                var link=new[]{h.Rear-side,other.Rear-side,other.Rear+side,h.Rear+side};
                foreach(var b in near)if(b!=h&&b!=other&&PartyOverlap(link,b.protectedLand))return $"Blocked by #{b.id}";
                foreach(var mask in Obstacles(link))if(PartyOverlap(link,mask))return "Road or river";
                return null;
            }
            internal string Inspect(Home h){
                var near=new List<Home>(Near(h.Rear,100));
                near.Sort((a,b)=>(a.Rear-h.Rear).sqrMagnitude.CompareTo((b.Rear-h.Rear).sqrMagnitude));
                var text=new System.Text.StringBuilder();
                foreach(var b in near){
                    if(b==h||!b.housing)continue;
                    var d=b.Rear-h.Rear;
                    if(d.sqrMagnitude>10000||Vector2.Dot(d,h.Away)<0)continue;
                    var reason=Reject(h,b,near,out _);
                    text.AppendLine($"#{b.id}   {d.magnitude:F1} m   {Vector2.Angle(h.Away,-b.Away):F1}°");
                    text.AppendLine(reason??"Detected");
                }
                return text.Length==0?"No rear candidates within 100 m":text.ToString();
            }
            internal sealed class Pocket {
                internal List<Home> a,b;
                internal Vector2[] outline;
                internal readonly List<Vector2[]> triangles=new List<Vector2[]>();
                internal readonly List<(Vector2 a,Vector2 b,int first,int second)> links=new List<(Vector2,Vector2,int,int)>();
                internal Vector2[] spine;
                internal string error;
            }
            internal readonly List<Pocket> blocks=new List<Pocket>();
            internal readonly Dictionary<string,int> failures=new Dictionary<string,int>();
            internal int stage,fallback;
            static void Push(List<Vector2> points,Vector2 p){
                if(points.Count==0||!SamePoint(points[points.Count-1],p))points.Add(p);
            }
            static Vector2[] Loop(List<Vector2> points){
                if(points.Count>1&&SamePoint(points[0],points[points.Count-1]))points.RemoveAt(points.Count-1);
                var loop=points.ToArray();
                if(Area2(loop)<0)Array.Reverse(loop);
                return loop;
            }
            static List<Vector2[]> Triangles(Vector2[] loop){
                var output=new List<Vector2[]>();
                var ids=TownshipPayload.DebugTriangles(loop);
                for(int i=0;i<ids.Length;i+=3)output.Add(new[]{loop[ids[i]],loop[ids[i+1]],loop[ids[i+2]]});
                return output;
            }
            static bool Hits(List<Vector2[]> pieces,Vector2[] other){
                foreach(var t in pieces)if(PartyOverlap(t,other))return true;
                return false;
            }
            void Fail(Pocket p,string why){
                p.error=why;failures.TryGetValue(why,out int n);failures[why]=n+1;
                foreach(var side in new[]{p.a,p.b})foreach(var h in side)h.rejection=why;
            }
            // Follow adjacent rear edges along a single street. Opposite rows
            // run in reverse order in their own frontage frames.
            bool Adjacent(Home a,Home b){
                if(a.route!=b.route||Vector2.Dot(a.right,b.right)<.75f)return false;
                var d=b.Rear-a.Rear;
                return Vector2.Dot(d,a.right)>0&&Vector2.Distance(a.R,b.L)<=limits.side+.002f;
            }
            List<Home> Chain(Home seed,HashSet<Home> available){
                var row=new List<Home>{seed};available.Remove(seed);
                foreach(bool forward in new[]{true,false}){
                    var at=seed;
                    while(true){
                        Home best=null;float min=float.PositiveInfinity;
                        foreach(var h in Near(forward?at.R:at.L,limits.side+2)){
                            if(!available.Contains(h)||!(forward?Adjacent(at,h):Adjacent(h,at)))continue;
                            float gap=forward?Vector2.Distance(at.R,h.L):Vector2.Distance(h.R,at.L);
                            if(gap<min){min=gap;best=h;}
                        }
                        if(best==null)break;
                        if(forward)row.Add(best);else row.Insert(0,best);
                        available.Remove(best);at=best;
                    }
                }
                return row;
            }
            string Validate(Pocket p){
                var points=new List<Vector2>();
                foreach(var h in p.a){Push(points,h.L);Push(points,h.R);}
                foreach(var h in p.b){Push(points,h.L);Push(points,h.R);}
                p.outline=Loop(points);
                if(!HasWidth(p.outline)||!Simple(new List<Border>(Edges(p.outline))))return "Folded or pinched pocket";
                if(!p.a[0].matches.Contains(p.b[p.b.Count-1])||!p.a[p.a.Count-1].matches.Contains(p.b[0]))return "Open or unmatched row end";
                p.triangles.AddRange(Triangles(p.outline));
                if(p.triangles.Count==0)return "Invalid pocket triangulation";
                foreach(var v in p.outline)if(v.x<0||v.y<0||v.x>plan.rules.Size||v.y>plan.rules.Size)return "Outside map";
                foreach(var t in p.triangles){
                    var mid=(t[0]+t[1]+t[2])/3;
                    float radius=Mathf.Max((t[0]-mid).magnitude,Mathf.Max((t[1]-mid).magnitude,(t[2]-mid).magnitude));
                    foreach(var h in Near(mid,radius+1)){
                        if(PartyOverlap(t,h.protectedLand))return "Intersects protected frontage";
                        if(h.block!=null&&Hits(h.block.triangles,t))return "Overlaps another pocket";
                    }
                }
                foreach(var mask in Obstacles(p.outline))if(Hits(p.triangles,mask))return "Road or river crossing";
                return null;
            }
            internal void FindPockets(){
                stage=1;blocks.Clear();failures.Clear();shared.Clear();opposed=resolved=empty=fallback=0;
                var available=new HashSet<Home>();
                foreach(var h in homes){
                    h.block=null;h.rejection=null;h.land=h.pocket=null;h.matches.Clear();h.fill.Clear();
                    if(!h.housing)continue;
                    var near=new List<Home>(Near(h.Rear,limits.rear));
                    foreach(var b in near)if(b!=h&&b.housing&&Reject(h,b,near,out _)==null)h.matches.Add(b);
                    if(h.matches.Count>0){available.Add(h);opposed++;}
                }
                var rows=new List<List<Home>>();
                var owner=new Dictionary<Home,List<Home>>();
                foreach(var h in homes)if(available.Contains(h)){
                    var chain=Chain(h,available);rows.Add(chain);foreach(var item in chain)owner[item]=chain;
                }
                // Split a long row only where the opposite street changes.
                var used=new HashSet<Home>();
                foreach(var row in rows)foreach(var h in row){
                    if(used.Contains(h))continue;
                    List<Home> opposite=null;float best=float.PositiveInfinity;
                    foreach(var b in h.matches){
                        if(used.Contains(b)||!owner.TryGetValue(b,out var other)||row==other)continue;
                        float distance=(b.Rear-h.Rear).sqrMagnitude;
                        if(distance<best){best=distance;opposite=other;}
                    }
                    if(opposite==null){h.rejection="No free opposing row";continue;}
                    var p=new Pocket{a=new List<Home>(),b=new List<Home>()};
                    for(int i=row.IndexOf(h);i<row.Count;i++){
                        var item=row[i];
                        if(used.Contains(item)||!item.matches.Exists(x=>!used.Contains(x)&&owner.TryGetValue(x,out var r)&&r==opposite))break;
                        p.a.Add(item);
                    }
                    foreach(var b in opposite){
                        if(used.Contains(b)||!b.matches.Exists(p.a.Contains)){if(p.b.Count>0)break;continue;}
                        p.b.Add(b);
                    }
                    if(p.b.Count==0){h.rejection="No reciprocal rear match";continue;}
                    string error=Validate(p);
                    if(error!=null){Fail(p,error);foreach(var item in p.a)used.Add(item);foreach(var item in p.b)used.Add(item);continue;}
                    p.b.Reverse();blocks.Add(p);
                    foreach(var side in new[]{p.a,p.b})foreach(var item in side){
                        used.Add(item);item.block=p;item.pocket=p.outline;item.rejection=null;
                    }
                }
                foreach(var h in homes)if(h.housing&&h.block==null){
                    if(h.matches.Count>0){empty++;continue;}
                    if(h.depth<=h.back){h.rejection="No authored rear space";empty++;continue;}
                    bool safe=true;
                    foreach(var b in Near(h.Rear,h.depth+h.width+limits.rear)){
                        if(b==h)continue;
                        if(PartyOverlap(h.proposal,b.protectedLand)||b.block!=null&&Hits(b.block.triangles,h.proposal)||
                           b.land!=null&&PartyOverlap(h.proposal,b.land)){safe=false;break;}
                    }
                    foreach(var mask in Obstacles(h.proposal))if(PartyOverlap(h.proposal,mask))safe=false;
                    if(!safe){h.rejection="Authored fallback obstructed";empty++;continue;}
                    fallback++;h.land=h.proposal;h.fill.AddRange(Triangles(h.land));
                }
                initialEmpty=empty;initialFailures=new Dictionary<string,int>(failures);
            }
            int initialEmpty;
            Dictionary<string,int> initialFailures;
            // Parameterise each side by cumulative frontage. A station may
            // belong to either or both sides. The other end is interpolated.
            sealed class Rail {
                public readonly List<Home> row;
                public readonly List<float> stations=new List<float>{0};
                readonly bool reverse;
                public Rail(List<Home> homes,bool flip){
                    row=homes;reverse=flip;float total=0;
                    foreach(var h in row){total+=h.width;stations.Add(total);}
                    for(int i=1;i<stations.Count;i++)stations[i]/=total;
                }
                public Vector2 Start(int i)=>reverse?row[i].R:row[i].L;
                public Vector2 End(int i)=>reverse?row[i].L:row[i].R;
                public Vector2 At(float t,out int anchor){
                    anchor=stations.FindIndex(s=>Mathf.Abs(s-t)<.00001f);
                    if(anchor==0)return Start(0);
                    if(anchor==row.Count)return End(anchor-1);
                    if(anchor>0){
                        var left=End(anchor-1);var right=Start(anchor);
                        // A stepped rear wall already forms part of the side.
                        // Start at its garden-facing tip to avoid doubling back.
                        if(Mathf.Abs(Vector2.Dot(left-right,row[anchor].right))<.002f)
                            return Vector2.Dot(left-right,row[anchor].Away)>0?left:right;
                        return (left+right)*.5f;
                    }
                    int j=stations.FindIndex(s=>s>t)-1;
                    return Vector2.Lerp(Start(j),End(j),Mathf.InverseLerp(stations[j],stations[j+1],t));
                }
            }
            internal void Connect(){
                if(stage<1)return;
                stage=2;shared.Clear();resolved=0;empty=initialEmpty;failures.Clear();
                foreach(var item in initialFailures)failures.Add(item.Key,item.Value);
                foreach(var p in blocks){
                    p.error=null;p.links.Clear();p.spine=null;
                    foreach(var side in new[]{p.a,p.b})foreach(var h in side){h.land=null;h.fill.Clear();h.rejection=null;}
                    var a=new Rail(p.a,false);var b=new Rail(p.b,true);
                    var stations=new List<float>(a.stations);stations.AddRange(b.stations);stations.Sort();
                    float last=-1;
                    foreach(float t in stations){
                        if(t-last<.00001f)continue;
                        last=t;
                        var x=a.At(t,out int i);var y=b.At(t,out int j);
                        var link=new Border(x,y);
                        if(t>0&&t<1&&(p.links.Exists(l=>ProperCross(link,new Border(l.a,l.b)))||
                            !TownshipPayload.InPolygon(p.outline,(x+y)*.5f)||CrossesOutline(link,p.outline))){
                            Fail(p,"Crossing or exterior anchor link");empty+=p.a.Count+p.b.Count;break;
                        }
                        p.links.Add((x,y,i,j));
                    }
                }
            }
            static bool CrossesOutline(Border line,Vector2[] loop){
                foreach(var edge in Edges(loop))if(!Covers(edge,line.a)&&!Covers(edge,line.b)&&ProperCross(line,edge))return true;
                return false;
            }
            string SplitBlock(Pocket p){
                var spine=new Vector2[p.links.Count];
                for(int i=0;i<spine.Length;i++){
                    var l=p.links[i];
                    if(Vector2.Distance(l.a,l.b)>2*limits.depth+.001f)return "Maximum depth leaves a central gap";
                    spine[i]=(l.a+l.b)*.5f;
                }
                var pieces=new List<Vector2[]>();
                float area=0;
                foreach(bool flip in new[]{false,true}){
                    var rail=new Rail(flip?p.b:p.a,flip);
                    int start=0;
                    for(int i=0;i<rail.row.Count;i++){
                        int end=p.links.FindIndex(start+1,l=>(flip?l.second:l.first)==i+1);
                        if(end<0)return "Missing side anchor";
                        var points=new List<Vector2>();
                        Push(points,flip?p.links[start].b:p.links[start].a);
                        Push(points,rail.Start(i));Push(points,rail.End(i));
                        Push(points,flip?p.links[end].b:p.links[end].a);
                        for(int j=end;j>=start;j--)Push(points,spine[j]);
                        var loop=Loop(points);var h=rail.row[i];
                        if(!HasWidth(loop)||Area2(loop)<2*h.width||Vector2.Distance(spine[start],spine[end])<1||
                            !Simple(new List<Border>(Edges(loop))))return "Pinched or undersized garden";
                        for(int j=start;j<=end;j++){
                            float depth=Vector2.Dot(spine[j]-h.Rear,h.Away);
                            if(depth<1||depth>limits.depth+.01f)return "Depth outside permitted range";
                        }
                        var fill=Triangles(loop);
                        if(fill.Count==0)return "Invalid garden polygon";
                        foreach(var tri in fill){
                            if(!TownshipPayload.InPolygon(p.outline,(tri[0]+tri[1]+tri[2])/3)||Hits(pieces,tri))return "Overlapping or exterior parcel";
                            area+=Area2(tri)*.5f;
                        }
                        pieces.AddRange(fill);h.fill.AddRange(fill);h.land=loop;start=end;
                    }
                }
                if(Mathf.Abs(area-Area2(p.outline)*.5f)>Mathf.Max(.01f,area*.00001f))return "Incomplete pocket coverage";
                p.spine=spine;
                for(int i=1;i<spine.Length-1;i++){
                    var l=p.links[i];
                    if(l.first>=0)shared.Add((l.a,spine[i]));
                    if(l.second>=0)shared.Add((l.b,spine[i]));
                }
                return null;
            }
            internal void Divide(){
                if(stage!=2)return;
                stage=3;
                foreach(var p in blocks){
                    if(p.error!=null)continue;
                    string error=SplitBlock(p);
                    if(error==null){resolved+=p.a.Count+p.b.Count;continue;}
                    Fail(p,error);empty+=p.a.Count+p.b.Count;
                    foreach(var side in new[]{p.a,p.b})foreach(var h in side){h.land=null;h.fill.Clear();}
                }
            }
        }
    }

    internal sealed partial class TownshipPanel
    {
        [NonSerialized] bool experimentOpen;
        float parcelZoom=1;
        Vector2 parcelFocus=Vector2.one*.5f;
        bool showRoads=true,showBodies=true,showProposals,showParcels=true,showShared=true;
        TownshipBake parcelSource;
        TownshipPlanner.ParcelStudy parcels;
        int packing=1;
        float requestedGap,appliedGap;
        bool showPlotGaps=true;
        bool showAnchors=true,showLinks,showPockets,showRejected=true,parcelDrag;
        Vector2 parcelScroll,parcelDown;
        TownshipPlanner.ParcelStudy.Tuning tuning=new TownshipPlanner.ParcelStudy.Tuning();
        TownshipPlanner.ParcelStudy.Home selectedHome;
        string parcelDetails;
        void PickParcel(Vector2 point){
            selectedHome=parcels.homes.Find(h=>TownshipPayload.InPolygon(h.body,point))
                ??parcels.homes.Find(h=>h.land!=null&&TownshipPayload.InPolygon(h.land,point))
                ??parcels.homes.Find(h=>h.pocket!=null&&TownshipPayload.InPolygon(h.pocket,point))
                ??parcels.homes.Find(h=>h.housing&&TownshipPayload.InPolygon(h.proposal,point));
            parcelDetails=null;
        }
        int labMode=2,estateSeed=11388,armCount=3;
        float estateSize=260,rowSpacing=49,armLength=130,estateBend=.5f,estateGap;
        bool hierarchy=true,protectedPlots=true,softMasks=true,overlapAreas=true,dimensions=true,refused=true;
        Vector2 estateScroll;
        TownshipPlanner.EstateStudy estate;
        string estateError;
        void DrawExperiment(){
            using var lab=new EditorGUILayout.VerticalScope();
            labMode=GUILayout.Toolbar(labMode,new[]{"Garden Parcel","Estate Spine","Local Estates"});
            using var content=new EditorGUILayout.HorizontalScope();
            if(labMode==0)DrawParcelLab();else if(labMode==1)DrawEstate();else DrawLocalEstates();
        }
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
            internal void Restore(int count){
                var keep=all.GetRange(0,count);
                cells.Clear();all.Clear();foreach(var box in keep)Add(box);
            }
        }

        // Synthetic, editor-only study. Positive Y points down the preview.
        sealed class LocalEstate
        {
            internal const int Depth = 25, Half = 5, Pitch = 2*(Depth+Half);
            internal readonly int radius;
            internal readonly Vector2 centre, axis, down;
            internal readonly List<(Vector2 a, Vector2 b, bool turn)> roads = new();
            internal readonly List<(Vector2 p, Vector2 along, Vector2 rear, int width, int party)> homes = new();
            internal readonly List<(Vector2 a, Vector2 b)> seams = new();
            internal readonly List<(Vector2 a,Vector2 b)> outline=new();
            internal int plotCount;
            internal bool Contains(Vector2 world){
                var p=Local(world);int x=Mathf.FloorToInt(p.x)+radius,y=Mathf.FloorToInt(p.y)+radius;
                return Occupied(x,y);
            }
            bool Occupied(int x,int y)=>x>=0&&y>=0&&x<2*radius&&y<2*radius&&(tiles[x,y]>0||tiles[x,y]==-1);
            internal void BuildOutline(){
                outline.Clear();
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
            readonly int mix;
            internal int pairs;
            internal Vector2 World(Vector2 p) => centre + axis*p.x + down*p.y;
            internal Vector2 Local(Vector2 p) => new Vector2(Vector2.Dot(p-centre,axis),Vector2.Dot(p-centre,down));

            internal readonly int style;
            internal LocalEstate(TownshipPanel cfg,Vector2 a,Vector2 b,int host,int size,int seed,int firstEstate)
            {
                centre=(a+b)*.5f;
                axis=(b-a).normalized;
                down=new Vector2(-axis.y,axis.x);
                rng=new System.Random(seed);
                style=rng.Next(3);
                mix=Mathf.Clamp(cfg.tileMix+(style-1)*24,1,99);
                radius=size/2;
                tiles=new int[2*radius,2*radius];
                int r=radius;
                // Reserve conservative projections of other roads and earlier neighbourhoods.
                var obstacles=cfg.tileSpace.all;
                for(int k=0;k<obstacles.Count;k++){
                    if(k==host)continue;
                    var box=obstacles[k];
                    var p=Local(box.p);
                    float pad=k>=firstEstate?cfg.tileSeparation:0;
                    float x=box.Span(axis)+pad,y=box.Span(down)+pad;
                    if(Mathf.Abs(p.x)>r+x||Mathf.Abs(p.y)>r+y)continue;
                    Reserve(Mathf.FloorToInt(p.x-x),Mathf.FloorToInt(p.y-y),
                        Mathf.CeilToInt(p.x+x),Mathf.CeilToInt(p.y+y),-2);
                }
                for(int i=-r;i<r;i++)for(int j=-r;j<r;j++)
                    if(!cfg.V3Inside(new EstateBox(World(new Vector2(i+.5f,j+.5f)),axis,.5f,.5f)))tiles[i+r,j+r]=-2;
                int half=Math.Min(r,Mathf.FloorToInt((b-a).magnitude*.5f)-6);
                int verge=6+cfg.tileSetback;
                Reserve(-half,-verge,half,verge,-1);
                int phase=rng.Next(-22,23);
                int stagger=rng.Next(9,22);
                int first=rng.Next(2)*2-1;
                for(int i=0;i<cfg.tileArms && roads.Count<cfg.tileArms;i++){
                    int side=i%2==0?first:-first;
                    int rank=i/2;
                    if(rank>0 && rng.Next(100)<27)continue;
                    int x=phase+(side==first?-stagger:stagger)+(rank%2==0?1:-1)*((rank+1)/2)*Pitch;
                    if(Math.Abs(x)+10>half)continue;
                    bool blocked=false;
                    for(int dx=x-5;dx<x+5;dx++)
                    for(int dy=-5;dy<=verge;dy++)
                        if(tiles[dx+r,side*dy+r]==-2)blocked=true;
                    if(blocked)continue;
                    int length=Math.Min(r-9,cfg.tileLength-rng.Next(0,cfg.tileLength/2));
                    int reach=0;
                    for(int j=verge+1;j<=length+5;j++){
                        if(!Open(x,side*j,5,1))break;
                        reach=j-5;
                    }
                    if(reach<verge+26||!Open(x,side*(verge+6),5,5))continue;
                    int end=side*reach;
                    int at=end,run=0;
                    int dir=rank==0?rng.Next(2)*2-1:Math.Sign(x);
                    if(dir==0)dir=1;
                    if(cfg.tileDepth==2&&reach>=verge+35&&roads.Count+1<cfg.tileArms&&rng.Next(100)<68){
                        if(reach>74&&rng.Next(2)==0)at-=side*rng.Next(22,35);
                        int target=Math.Min(reach-10,rng.Next(32,65));
                        for(int j=6;j<=target+5;j++){
                            if(!Open(x+dir*j,at,1,5))break;
                            run=j-5;
                        }
                    }
                    bool spur=run>=24;
                    bool head=(!spur||at!=end)&&rng.Next(100)<cfg.tileHeads&&Open(x,end,8,8);
                    Street(x,0,x,end,head);
                    if(spur)Street(x,at,x+dir*run,at,rng.Next(100)<cfg.tileHeads&&Open(x+dir*run,at,8,8));
                }
                foreach(var road in roads){
                    Pack(road.a,road.b,1);
                    Pack(road.a,road.b,-1);
                }
                for(int side=-1;side<=1;side+=2)
                    Pack(new Vector2(-half,0),new Vector2(half,0),side,verge);
                for(int i=1;i<2*r;i++){
                    Trace(i,false);
                    Trace(i,true);
                }
                plotCount=homes.Count;BuildOutline();
            }

            readonly List<TownshipPlanner.EstatePattern> patterns;
            int spineHalf;
            internal LocalEstate(TownshipPanel cfg,Vector2 a,Vector2 b,int size,int seed,List<TownshipPlanner.EstatePattern> pool)
            {
                patterns=pool;centre=(a+b)*.5f;axis=(b-a).normalized;down=V3Normal(axis);
                radius=Math.Max(size/2,Mathf.CeilToInt((b-a).magnitude*.5f)+8);
                tiles=new int[2*radius,2*radius];rng=new System.Random(seed);
                style=cfg.GroupIndex(pool[0].group.title);mix=cfg.tileMix;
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

            internal bool V3Free(V3Lot lot){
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
                for(int i=1;i<2*radius;i++){Trace(i,false);Trace(i,true);}
                BuildOutline();
            }

            bool Open(int x,int y,int w,int h){
                for(int i=x-w;i<x+w;i++)
                for(int j=y-h;j<y+h;j++)
                    if(i< -radius||i>=radius||j< -radius||j>=radius||tiles[i+radius,j+radius]!=0)return false;
                return true;
            }

            void Reserve(int a,int b,int c,int d,int value=-1){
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

            void Pack(Vector2 a,Vector2 b,int side,int offset=Half)
            {
                int count=Mathf.RoundToInt((b-a).magnitude);
                var along=(b-a)/count;
                var rear=new Vector2(-along.y,along.x)*side;
                var start=a+rear*offset;
                // Sample tile centres so reverse-facing rows own the correct half-open interval.
                var first=start+(along+rear)*.5f;
                int X(int i,int j)=>radius+Mathf.FloorToInt(first.x+i*along.x+j*rear.x);
                int Y(int i,int j)=>radius+Mathf.FloorToInt(first.y+i*along.y+j*rear.y);
                bool Free(int i){
                    for(int j=0;j<Depth;j++){
                        int x=X(i,j),y=Y(i,j);
                        if(x<0||y<0||x>=2*radius||y>=2*radius||tiles[x,y]!=0)return false;
                    }
                    return true;
                }
                int cursor=0;
                while(cursor<count){
                    if(!Free(cursor)){cursor++;continue;}
                    int stop=cursor+1;
                    while(stop<count&&Free(stop))stop++;
                    // Choose a fillable frontage before randomising the mix. Leave residue only at row ends.
                    int[] widths={9,11,12,16};
                    var fits=new bool[stop-cursor+1];
                    fits[0]=true;
                    for(int n=1;n<fits.Length;n++)
                        foreach(int w in widths)if(n>=w&&fits[n-w])fits[n]=true;
                    int left=fits.Length-1;
                    while(!fits[left])left--;
                    while(left>0){
                        int chosen=0,total=0;
                        foreach(int w in widths){
                            if(w>left||!fits[left-w])continue;
                            int weight=w==16?3*mix:100-mix;
                            total+=weight;
                            if(rng.Next(total)<weight)chosen=w;
                        }
                        void Home(int width,int party){
                            homes.Add((start+along*cursor,along,rear,width,party));
                            for(int i=cursor;i<cursor+width;i++)
                            for(int j=0;j<Depth;j++)tiles[X(i,j),Y(i,j)]=homes.Count;
                            cursor+=width;
                        }
                        if(chosen==16){Home(8,1);Home(8,-1);pairs++;}
                        else Home(chosen,0);
                        left-=chosen;
                    }
                    cursor=stop;
                }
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
        Vector2 tilePan,tileScroll;
        readonly List<LocalEstate> districts=new();
        readonly List<(Vector2 a,Vector2 b,int kind)> localLinks=new();
        readonly List<(Vector2 p,Vector2 along,Vector2 rear,int width,int style)> roadside=new();
        readonly List<(Vector2 p,float size)> woods=new();
        EstateSpace tileSpace;

        void GenerateLocalEstates()
        {
            localLinks.Clear();roadside.Clear();woods.Clear();districts.Clear();
            tileSpace=new EstateSpace();
            var rng=new System.Random(tileSeed);
            float Range(float a,float b)=>a+(b-a)*(float)rng.NextDouble();
            var spines=new List<(Vector2 a,Vector2 b,int index)>();
            void Link(Vector2 a,Vector2 b,int kind,bool host=false){
                float len=(b-a).magnitude;
                if(len<.01f)return;
                float half=kind==3?10:kind==2?7:6;
                if(host)spines.Add((a,b,tileSpace.all.Count));
                tileSpace.Add(new EstateBox((a+b)*.5f,(b-a)/len,len*.5f+half,half));
                localLinks.Add((a,b,kind));
            }
            // Pin the secondary junctions to actual A-road vertices.
            float phase=Range(0,6),wave=Range(110,175);
            Vector2 Main(float x)=>new Vector2(x,tileMainCurve*(43*Mathf.Sin(x/wave+phase)+18*Mathf.Sin(x/83))-x*.08f);
            var junctions=new List<float>();
            float cursor=0;
            for(int i=0;i<tileCount;i++){
                junctions.Add(cursor);
                cursor+=tileSpacing*Range(.39f,.61f);
            }
            float mid=junctions[junctions.Count-1]*.5f;
            mapHalf=mapHeight=tileMapSize*.5f;
            float factor=Mathf.Min(1,(mapHalf-35)/Mathf.Max(1,mid));
            for(int i=0;i<junctions.Count;i++)junctions[i]=(junctions[i]-mid)*factor;
            mid=0;
            tileBanks.Clear();tileBridges.Clear();tileRiver=null;
            TownshipPlanner crossing=null;
            var waterSpace=new EstateSpace();
            if(tileWater){
                // Match bridge reserve widths to the wider synthetic road strips.
                var settings=new Rules{chunksAcross=tileMapSize/125,enableRiver=true,seed=tileSeed,riverWidth=tileWidth,
                    meanderStrength=tileMeander,arterialWidth=20,secondaryWidth=14,pavement=0,rounding=0};
                crossing=new TownshipPlanner(settings);
                tileOrigin=Vector2.one*(settings.Size*.5f);
                tileRiver=crossing.PreviewBanks;
                for(float y=-mapHeight;y<=mapHeight;y+=TownshipRiver.Step){
                    var banks=tileRiver.Banks(y+tileOrigin.y);
                    var l=new Vector2(banks.x-tileOrigin.x,y);
                    var r=new Vector2(banks.y-tileOrigin.x,y);
                    if(tileBanks.Count>0){
                        var prev=tileBanks[tileBanks.Count-1];
                        float lo=Mathf.Min(l.x,prev.left.x),hi=Mathf.Max(r.x,prev.right.x);
                        var strip=new EstateBox(new Vector2((lo+hi)*.5f,y-2.5f),Vector2.right,(hi-lo)*.5f+4,6.5f);
                        tileSpace.Add(strip);waterSpace.Add(strip);
                    }
                    tileBanks.Add((l,r));
                }
            }
            bool Blocked(Vector2 a,Vector2 b,float half){
                var box=new EstateBox((a+b)*.5f,(b-a).normalized,(b-a).magnitude*.5f+half,half);
                if(waterSpace.Check(box))return true;
                foreach(var bridge in tileBridges)if(bridge.Hits(box))return true;
                return false;
            }
            bool Cross(List<Vector2> path,Use use){
                if(!tileWater)return true;
                var dense=new List<Vector2>{path[0]+tileOrigin};
                for(int k=1;k<path.Count;k++){
                    var a=path[k-1];var b=path[k];
                    int steps=Mathf.CeilToInt((b-a).magnitude/6);
                    for(int j=1;j<=steps;j++)
                        dense.Add((j==steps?b:Vector2.Lerp(a,b,j/(float)steps))+tileOrigin);
                }
                if(!crossing.PreviewSpan(dense,use,out var route))return false;
                if(!route.HasBridge)return true;
                var from=route.bridgeStart-tileOrigin;var to=route.bridgeEnd-tileOrigin;
                float half=use==Use.Arterial?10:7;
                var deck=new EstateBox((from+to)*.5f,(to-from).normalized,(to-from).magnitude*.5f+4,half+5);
                foreach(var other in tileBridges)if(other.Hits(deck))return false;
                tileBridges.Add(deck);
                tileSpace.Add(deck);
                // Keep the original junction coordinates outside the deck.
                var axis=(path[path.Count-1]-path[0]).normalized;
                path.RemoveAll(p=>Vector2.Dot(p-from,axis)>=0&&Vector2.Dot(p-to,axis)<=0);
                int index=path.FindIndex(p=>Vector2.Dot(p-to,axis)>0);
                if(index<0)index=path.Count;
                path.Insert(index,from);path.Insert(index+1,to);
                return true;
            }

            var trunks=new List<List<Vector2>>();
            for(int m=0;m<tileMains;m++){
                float offset=m==0?0:(m==1?-1:1)*Mathf.Min(tileReach*.87f,mapHeight-100);
                var path=new List<Vector2>{Main(-mapHalf)+Vector2.up*offset};
                for(int j=0;j<=junctions.Count;j++){
                    float target=j==junctions.Count?mapHalf:junctions[j]-mid;
                    float x=path[path.Count-1].x;
                    while(target-x>.001f){
                        x=Mathf.Min(x+17,target);
                        path.Add(Main(x)+Vector2.up*offset);
                    }
                }
                if(!Cross(path,Use.Arterial)){
                    // A shallow bank approach can fail the normal crossing test.
                    // Flatten only the central approach and revalidate before accepting.
                    for(int i=0;i<path.Count;i++){
                        var p=path[i];p.y=Mathf.Lerp(offset,p.y,Mathf.InverseLerp(190,390,Mathf.Abs(p.x)));
                        path[i]=p;
                    }
                    if(!Cross(path,Use.Arterial))continue;
                }
                trunks.Add(path);
                for(int i=1;i<path.Count;i++)Link(path[i-1],path[i],3);
            }
            foreach(var trunk in trunks){
                if(trunk==trunks[0])continue;
                // A distributor links each outlying trunk even if the first branch falls short.
                Link(trunks[0][4],trunk[4],2);
            }
            // Interpolate against the accepted geometry, including any straightened approaches.
            float Height(List<Vector2> trunk,float x){
                int k=trunk.FindIndex(p=>p.x>=x);
                if(k<=0)return trunk[k==0?0:trunk.Count-1].y;
                var a=trunk[k-1];var b=trunk[k];
                return Mathf.Lerp(a.y,b.y,Mathf.InverseLerp(a.x,b.x,x));
            }

            // Sample each secondary by outward distance. Bend the initial bearing back
            // gradually to leave space for the next route without imposing parallel rays.
            var routes=new List<Vector2[]>[2]{new(),new()};
            int parity=rng.Next(2);
            for(int j=0;j<junctions.Count;j++){
                int bank=(j+parity)%2;
                float sign=bank*2-1;
                var start=Main(junctions[j]-mid);
                float angle=Range(tileAngleMin,tileAngleMax)*Mathf.Deg2Rad;
                float slope=Mathf.Cos(angle)/Mathf.Sin(angle);
                // Bearings are measured from the local A-road tangent.
                float tangent=(Main(start.x+1).y-Main(start.x-1).y)*.5f;
                slope=Mathf.Clamp((slope-sign*tangent)/Mathf.Max(.55f,1+sign*tangent*slope),-1.35f,1.35f);
                float bend=Range(-42,42),freq=Range(65,115);
                int n=Mathf.RoundToInt(tileReach*Range(.82f,1.12f)/20);
                if(trunks.Count==0)continue;
                if(tileWater){
                    start.y=Height(trunks[0],start.x);
                    if(Blocked(start,start+Vector2.up,12))continue;
                }
                float Offset(float d){
                    float offset=slope*d/(1+(d-20)/105)+bend*(1-Mathf.Cos((d-20)/freq));
                    return offset/(1+Mathf.Max(0,Mathf.Abs(offset)-30)/(tileSpacing*.52f));
                }
                float chord=Offset(n*20);
                var points=new List<Vector2>{start};
                for(int i=1;i<=n;i++){
                    float d=i*20;
                    float x=tileYellowCurve==1?Offset(d):Mathf.Lerp(chord*i/n,Offset(d),tileYellowCurve);
                    var p=start+new Vector2(x,sign*d);
                    if(Mathf.Abs(p.x)>mapHalf-7||Mathf.Abs(p.y)>mapHeight-7)break;
                    var last=points[i-1];
                    if(tileWater&&Blocked(last,p,7))break;
                    // Finish exactly on a second A-road when the branch reaches it.
                    int outer=bank+1;
                    if(outer<trunks.Count){
                        var trunk=trunks[outer];
                        float remaining=sign*(Height(trunk,p.x)-p.y);
                        if(remaining<26){
                            var q=p;
                            for(int k=0;k<5;k++){
                                float y=Height(trunk,q.x);
                                q=last+(p-last)*((y-last.y)/(p.y-last.y));
                            }
                            q.y=Height(trunk,q.x);
                            if(!tileWater||!Blocked(last,q,7)){Link(last,q,2);points.Add(q);}
                            break;
                        }
                    }
                    if(i>2&&tileSpace.Check(new EstateBox(p,Vector2.right,8,8)))break;
                    Link(points[i-1],p,2);
                    points.Add(p);
                }
                if(points.Count>1)routes[bank].Add(points.ToArray());
            }

            // Finish yellow connections before any feeder choices consume random numbers.
            var spans=new List<(Vector2[] left,Vector2[] right,int limit)>();
            foreach(var bank in routes)
            for(int i=1;i<bank.Count;i++){
                var left=bank[i-1];var right=bank[i];
                int limit=Math.Min(left.Length,right.Length)-1;
                if(limit<6)continue;
                if(rng.Next(100)<28&&limit>=15&&trunks.Count<2){
                    var a=left[left.Length-1];var b=right[right.Length-1];
                    var tie=new List<Vector2>{a};
                    float bow=Range(-32,32)*tileYellowCurve;
                    for(int k=1;k<=12;k++){
                        float t=k/12f;
                        var q=Vector2.Lerp(a,b,t)+Vector2.up*(bow*Mathf.Sin(t*Mathf.PI));
                        tie.Add(k==12?b:q);
                    }
                    if(!tie.Exists(p=>Mathf.Abs(p.x)>mapHalf-7||Mathf.Abs(p.y)>mapHeight-7)&&Cross(tie,Use.Secondary)){
                        for(int k=1;k<tie.Count;k++)Link(tie[k-1],tie[k],2);
                        limit-=4;
                    }
                }
                spans.Add((left,right,limit));
            }

            // Keep the middle of each blue route straight to establish a local grid basis.
            foreach(var span in spans){
                var (left,right,limit)=span;
                int gap=Mathf.RoundToInt(Mathf.Lerp(16,8,tileDensity/100f));
                for(int station=rng.Next(6,9);station<=limit;station+=gap+rng.Next(-1,2)){
                    if(tileDensity==0||rng.Next(100)>tileDensity+18)continue;
                    int end=Mathf.Clamp(station+rng.Next(-3,4),5,Math.Min(limit,right.Length-1));
                    var a=left[station];var b=right[end];
                    var delta=b-a;
                    if(delta.x<118)continue;
                    bool through=rng.Next(100)<tileConnect;
                    if(!through&&rng.Next(2)==0){var swap=a;a=b;b=swap;delta=b-a;}
                    var normal=new Vector2(-delta.y,delta.x).normalized;
                    float tilt=Mathf.Min(42,delta.magnitude*.33f*Mathf.Tan(tileTilt*Mathf.Deg2Rad));
                    float skew=Range(-tilt,tilt);
                    var start=a+delta*.16f-normal*skew;
                    var finish=a+delta*(through ? .84f : .78f)+normal*skew;
                    if(tileSpace.Check(new EstateBox((start+finish)*.5f,(finish-start).normalized,
                        (finish-start).magnitude*.5f,10)))continue;
                    // Round the approaches before reserving the straight grid frontage.
                    Vector2 dir=(finish-start).normalized;
                    var approaches=new List<(Vector2 a,Vector2 b)>();
                    void Approach(Vector2 p,Vector2 q,Vector2 heading){
                        Vector2 control=q-heading*Mathf.Min(21,(q-p).magnitude*.38f);
                        var last=p;
                        for(int k=1;k<=4;k++){
                            float t=k*.25f;
                            var next=Vector2.Lerp(Vector2.Lerp(p,control,t),Vector2.Lerp(control,q,t),t);
                            if(tileBlueCurve!=1)next=Vector2.Lerp(Vector2.Lerp(p,q,t),next,tileBlueCurve);
                            approaches.Add((last,next));last=next;
                        }
                    }
                    Approach(a,start,dir);
                    if(through)Approach(b,finish,-dir);
                    if(!V3Inside(V3Strip(start,finish,6))||approaches.Exists(l=>!V3Inside(V3Strip(l.a,l.b,6)))||tileWater&&(Blocked(start,finish,6)||approaches.Exists(l=>Blocked(l.a,l.b,6))))continue;
                    for(int k=0;k<4;k++)Link(approaches[k].a,approaches[k].b,1);
                    Link(start,finish,1,true);
                    for(int k=4;k<approaches.Count;k++)Link(approaches[k].a,approaches[k].b,1);
                }
            }

            BuildStripJoins();
            int firstEstate=tileSpace.all.Count;
            var plots=new System.Random(unchecked(tileSeed+137));
            foreach(var spine in spines){
                int size=plots.Next(tileMin,tileMax+1);
                var e=new LocalEstate(this,spine.a,spine.b,spine.index,size,plots.Next(),firstEstate);
                if(e.roads.Count==0||e.homes.Count<6)continue;
                if(e.roads.Exists(r=>localLinks.Exists(l=>l.kind==3&&
                    (V3Strip(e.World(r.a),e.World(r.b),5.02f,5.02f).Hits(V3Strip(l.a,l.b,10.1f,.1f),-.01f)||
                    r.turn&&new EstateBox(e.World(r.b),e.axis,8.02f,8.02f).Hits(V3Strip(l.a,l.b,10.1f,.1f),-.01f)))))continue;
                districts.Add(e);
                foreach(var road in e.roads){
                    var a=e.World(road.a);var b=e.World(road.b);
                    tileSpace.Add(new EstateBox((a+b)*.5f,(b-a).normalized,(b-a).magnitude*.5f+5,5));
                    if(road.turn)tileSpace.Add(new EstateBox(b,e.axis,8,8));
                }
                foreach(var h in e.homes){
                    var p=e.World(h.p+h.along*(h.width*.5f)+h.rear*12.5f);
                    tileSpace.Add(new EstateBox(p,e.axis*h.along.x+e.down*h.along.y,h.width*.5f,12.5f));
                }
            }
            // One row only. Check the complete oriented lot against all roads, joins and homes.
            foreach(var line in localLinks){
                if(line.kind==3)continue;
                var axis=(line.b-line.a).normalized;
                float length=(line.b-line.a).magnitude;
                for(int side=-1;side<=1;side+=2){
                    var rear=new Vector2(-axis.y,axis.x)*side;
                    for(float x=0;x+9<=length+.001f;){
                        int width=Math.Min(length<23?plots.Next(9,11):plots.Next(9,15),Mathf.FloorToInt(length-x+.001f));
                        var p=line.a+axis*x+rear*(line.kind==2?7.7f:6+tileSetback);
                        var box=new EstateBox(p+axis*(width*.5f)+rear*12.5f,axis,width*.5f,12.5f);
                        if(!V3Inside(box)||tileSpace.Check(box)){x+=1;continue;}
                        if(plots.Next(100)>=tileFrontage){x+=width;continue;}
                        // Keep the approach strip between this lot and its road unobstructed.
                        float gap=line.kind==2 ? .7f : tileSetback;
                        if(gap>0&&tileSpace.Check(new EstateBox(p+axis*(width*.5f)-rear*(gap*.5f),axis,width*.5f,gap*.5f))){x++;continue;}
                        roadside.Add((p,axis,rear,width,plots.Next(3)));
                        tileSpace.Add(new EstateBox(box.p-rear*(gap*.5f),axis,width*.5f,12.5f+gap*.5f));
                        x+=width;
                    }
                }
            }
            // Restrict woodland to land near development. Leave distant open ground clear.
            var trees=new System.Random(tileSeed);
            for(float y=-mapHeight;y<mapHeight;y+=7)
            for(float x=-mapHalf;x<mapHalf;x+=7){
                if(tileBelt==0||trees.Next(100)>=tileTrees)continue;
                var p=new Vector2(x+trees.Next(-3,4),y+trees.Next(-3,4));
                float size=trees.Next(3,8);
                if(V3Inside(new EstateBox(p,Vector2.right,size,size))&&!tileSpace.Check(new EstateBox(p,Vector2.right,size,size))&&
                    tileSpace.Check(new EstateBox(p,Vector2.right,tileBelt,tileBelt)))woods.Add((p,size));
            }
        }

        // V3 retains the V2.1 grid and shared-edge tracing; only the road growth and
        // catalogue-aware packing passes differ. All state belongs to this lab.
        bool tileV3=true,tileGeneratedV3,tileZones=true,tileGroupOverlay,tileEstateOutlines=true,tileAssigned=true;
        int tileMapSize=1000,tileGeneratedSize;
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
        readonly Dictionary<(BuildingTemplate,int,int),int> v3Counts=new();
        EstateSpace v3Roads,v3Water,v3Plots,v3EarlierEstatePlots,v3Arterials,v3LocalRoads;
        float v3Used,v3Developable;
        int v3AcceptedOverlaps,v3MainCount,v3SecondaryCount;
        sealed class V3Lot
        {
            internal Vector2 p,along,rear;
            internal int width,depth,core,party,group,unit,roadKind,gap;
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
        static Color GroupColour(int g)=>g==0?new Color(.83f,.51f,.30f):g==1?new Color(.45f,.67f,.87f):
            g==2?new Color(.57f,.77f,.40f):g==3?new Color(.75f,.50f,.78f):new Color(.69f,.74f,.52f);
        static Color ZoneColour(Use use)=>use==Use.Shops?new Color(.20f,.52f,.95f):use==Use.Industry?new Color(.95f,.48f,.12f):new Color(.24f,.73f,.30f);
        bool V3Inside(EstateBox box)=>Mathf.Abs(box.p.x)+box.Span(Vector2.right)<=mapHalf+.001f&&
            Mathf.Abs(box.p.y)+box.Span(Vector2.up)<=mapHeight+.001f;
        void V3Reject(string reason){v3Rejects.TryGetValue(reason,out int n);v3Rejects[reason]=n+1;}
        static void V3AddMetric(Dictionary<string,float> data,string key,float amount){data.TryGetValue(key,out float n);data[key]=n+amount;}
        static Vector2 V3Normal(Vector2 d)=>new Vector2(-d.y,d.x);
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
        void V3Pack(Vector2 a,Vector2 b,int side,float offset,List<TownshipPlanner.EstatePattern> pool,
            System.Random rng,int group,LocalEstate estate,string metric,int chance,bool placeholder=false,Use zone=Use.Housing,float roadHalf=7,int roadKind=2)
        {
            float length=(b-a).magnitude;
            if(length<4)return;
            if(productionRules!=null){
                var roadUse=estate==null?(roadKind==1?Use.Link:roadKind==3?Use.Arterial:Use.Secondary):roadHalf==6?Use.Link:Use.Local;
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
            // Reachable widths for complete units, including both side gaps.
            var fill=new int[limit+1];
            for(int n=1;n<=limit;n++){
                fill[n]=fill[n-1];
                foreach(var p in pool){
                    int width=p.width*p.min+2*p.gap;
                    if(width<=n)fill[n]=Math.Max(fill[n],width+fill[n-width]);
                }
            }
            while(cursor<limit){
                var choices=new List<TownshipPlanner.EstatePattern>(pool.FindAll(p=>p.width*p.min+2*p.gap<=limit-cursor));
                if(placeholder&&choices.Count==0&&pool.Count==0){
                    int width=zone==Use.Shops?14:32,depth=zone==Use.Shops?20:38;
                    if(width>limit-cursor)break;
                    choices.Add(new TownshipPlanner.EstatePattern{width=width,depth=depth,core=depth,min=1,weight=1,use=zone});
                }
                if(choices.Count==0){V3Reject("No fitting catalogue unit");break;}
                bool placed=false,skipped=false;
                string reason="Road or junction";
                while(choices.Count>0){
                    double total=0;
                    double Weight(TownshipPlanner.EstatePattern p)=>(double)Math.Max(1,p.weight)*(estate==null?(p.group==null?100:p.group.weight*100):p.pair?tileMix:100-tileMix);
                    int remaining=limit-cursor;
                    int Yield(TownshipPlanner.EstatePattern p){
                        int width=p.width*p.min+2*p.gap;
                        return width+fill[remaining-width];
                    }
                    int best=0;foreach(var p in choices)best=Math.Max(best,Yield(p));
                    double FitWeight(TownshipPlanner.EstatePattern p)=>Weight(p)/(1+best-Yield(p));
                    foreach(var p in choices)total+=FitWeight(p);
                    double pick=rng.NextDouble()*total;var choice=choices.Find(p=>(pick-=FitWeight(p))<0);choices.Remove(choice);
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
                    int at=cursor+choice.gap;
                    int maxDepth=0;foreach(var p in unit)maxDepth=Math.Max(maxDepth,p.depth);
                    // Include the setback/access strip and side gaps in the collision check.
                    float half=offset-roadHalf;
                    half=Mathf.Max(0,half);
                    var access=new EstateBox(start+along*(cursor+span*.5f)+rear*((maxDepth-half)*.5f),
                        along,span*.5f,(maxDepth+half)*.5f);
                    // The full unit may have differing depths. Check each plot separately;
                    // the rectangular apron alone must be clear across the entire frontage.
                    var apron=new EstateBox(start+along*(cursor+span*.5f)-rear*(half*.5f),along,span*.5f,half*.5f);
                    if(!V3Inside(access)){reason="Map edge";continue;}
                    if(half>.001f&&(v3Roads.Check(apron)||v3Water.Check(apron)||v3Plots.Check(apron))){reason="Access or junction";continue;}
                    foreach(var p in unit){
                        bool mirror=p.pair&&((batch.Count%2==1)^p.mirror);
                        var lot=new V3Lot{gap=choice.gap,offset=offset,sourceHalf=roadHalf,p=start+along*at,along=along,rear=rear,width=p.width,depth=p.depth,core=p.core,
                            mirror=mirror,party=p.pair?(batch.Count%2==0?1:-1):0,group=p.group==null?group:GroupIndex(p.group.title),unit=v3Lots.Count+1,use=p.use,asset=p.asset,estate=estate,footprint=p.footprint,roadKind=roadKind};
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
                        if(v3Plots.Check(box)){reason="Protected plot";break;}
                        if(estate!=null&&tileSeparation>0&&v3EarlierEstatePlots.Check(new EstateBox(box.p,box.u,box.x+tileSeparation,box.y+tileSeparation))){
                            reason="Estate separation";break;
                        }
                        if(estate!=null&&!estate.V3Free(lot)){reason="Local grid";break;}
                        batch.Add(lot);at+=p.width;
                    }
                    if(batch.Count!=unit.Count)continue;
                    if(choice.gap>0){
                        var leftGap=new EstateBox(start+along*(cursor+choice.gap*.5f)+rear*(maxDepth*.5f),along,choice.gap*.5f,maxDepth*.5f);
                        var rightGap=new EstateBox(start+along*(cursor+span-choice.gap*.5f)+rear*(maxDepth*.5f),along,choice.gap*.5f,maxDepth*.5f);
                        if(v3Water.Check(leftGap)||v3Roads.Check(leftGap)||v3Plots.Check(leftGap)||
                            v3Water.Check(rightGap)||v3Roads.Check(rightGap)||v3Plots.Check(rightGap)){reason="Authored side gap";continue;}
                    }
                    if(chance<100&&rng.Next(100)>=chance){cursor+=span;skipped=true;break;}
                    if(choice.gap>0){
                        foreach(float x in new[]{cursor+choice.gap*.5f,cursor+span-choice.gap*.5f}){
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
                    if(metric!=null)V3AddMetric(v3Filled,metric,span-2*choice.gap);
                    cursor+=span;placed=true;break;
                }
                if(!placed&&!skipped){V3Reject(reason);cursor++;}
            }
        }

        // Capture continuous routes before the preview splits them into drawing strips.
        List<Route> productionRoutes;
        Route pendingSpan;
        Rules productionRules;
        void CaptureRoute(List<Vector2> path,Use use,bool turn=false){
            if(productionRoutes==null)return;
            var shift=Vector2.one*mapHalf;
            var route=pendingSpan??new Route{use=use};
            pendingSpan=null;
            route.plainLocalEnd=use==Use.Local&&!turn;
            var points=new List<Vector2>{path[0]+shift};
            for(int i=1;i<path.Count;i++){
                var a=path[i-1];var b=path[i];
                if((b-a).sqrMagnitude<.000001f)continue;
                // Keep long spines visible to the metre mask and chunk slicer.
                int steps=Mathf.Max(1,Mathf.CeilToInt((b-a).magnitude/4));
                for(int j=1;j<=steps;j++)points.Add(Vector2.Lerp(a,b,j/(float)steps)+shift);
            }
            route.points=points.ToArray();
            if(points.Count>1)productionRoutes.Add(route);
        }

        void GenerateLocalEstatesV3()
        {
            localLinks.Clear();roadside.Clear();woods.Clear();districts.Clear();tileBanks.Clear();tileBridges.Clear();
            v3Lots.Clear();v3Zones.Clear();tileCatalogueAudit.Clear();v3Seams.Clear();v3Rejects.Clear();v3Eligible.Clear();v3Filled.Clear();v3Usable.Clear();v3Counts.Clear();
            // Single-precision rotated coordinates need a millimetre seam
            // tolerance at kilometre offsets. V2.1 keeps its original epsilon.
            tileSpace=new EstateSpace(.001f);v3Roads=new EstateSpace(.001f);v3Water=new EstateSpace(.001f);v3Plots=new EstateSpace(.001f);v3EarlierEstatePlots=new EstateSpace(.001f);v3Arterials=new EstateSpace(-.01f);v3LocalRoads=new EstateSpace(.001f);
            v3Used=0;v3Developable=0;v3AcceptedOverlaps=0;v3MainCount=0;v3SecondaryCount=0;tileV3Notice=null;
            var opt=setup?.catalogue!=null&&setup.catalogue.Length>0?setup:baked?baked.settings:setup;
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
                float half=kind==3?10:kind==2?7:6;
                var box=V3Strip(a,b,half);
                tileSpace.Add(box);v3Roads.Add(box);localLinks.Add((a,b,kind));
                if(kind==3)v3Arterials.Add(V3Strip(a,b,half+.05f,.05f));
                if(kind==1)v3LocalRoads.Add(box);
            }
            void Path(List<Vector2> path,int kind){
                CaptureRoute(path,kind==3?Use.Arterial:kind==2?Use.Secondary:Use.Link);
                for(int i=1;i<path.Count;i++)Link(path[i-1],path[i],kind);
                float half=kind==3?10:kind==2?7:6;
                for(int i=1;i+1<path.Count;i++)if(V3JoinBox(path[i-1],path[i],path[i+1],half,out var join)){
                    tileSpace.Add(join);v3Roads.Add(join);
                    if(kind==3)v3Arterials.Add(new EstateBox(join.p,join.u,join.x+.05f,join.y+.05f));
                }
            }
            var trunks=new List<List<Vector2>>();
            for(int m=0;m<tileMains;m++){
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
            if(v3MainCount<tileMains)tileV3Notice=(tileV3Notice??"")+" Some A-roads could not find a valid boundary/bridge alignment.";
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
            var secondaries=new List<List<Vector2>>();
            if(trunks.Count>0)for(int j=0;j<tileCount*2;j++){
                int target=j/2;var trunk=trunks[target%trunks.Count];
                int station=Mathf.Clamp(Mathf.RoundToInt((trunk.Count-1)*(.08f+.84f*((target/trunks.Count+.5f+(j%2==0?-.16f:.16f))/(Mathf.Ceil(tileCount/(float)trunks.Count))))),1,trunk.Count-2);
                var start=trunk[station];var tangent=(trunk[station+1]-trunk[station-1]).normalized;
                int side=j%2==0?1:-1;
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
                float reach=Mathf.Min(tileReach*Range(.75f,1.15f),Exit(start,dir)-8);
                if(reach<58)continue;
                var path=new List<Vector2>{start};
                int steps=Mathf.Max(2,Mathf.CeilToInt(reach/42));
                float bend=Range(-45,45)*tileYellowCurve;
                if(Clearance((dir+V3Normal(dir)*(bend*Mathf.PI/reach)).normalized)<26)
                    bend*=.25f;
                for(int k=1;k<=steps;k++){
                    float t=k/(float)steps;
                    var p=start+dir*(reach*t)+V3Normal(dir)*(bend*Mathf.Sin(t*Mathf.PI));
                    if(!Inside(p))break;
                    var last=path[path.Count-1];float nearest=2;
                    foreach(var line in localLinks){
                        if(line.kind<2)continue;
                        if(Intersection(last,p,line.a,line.b,out float hit)&&hit<nearest)nearest=hit;
                    }
                    if(nearest<=1){path.Add(Vector2.Lerp(last,p,nearest));break;}
                    path.Add(p);
                }
                if(path.Count<2||(path[path.Count-1]-start).magnitude<55)continue;
                // If a through crossing fails bridge validation, retain the valid dry approach.
                if(secondaries.Exists(p=>(p[0]-start).magnitude<Mathf.Max(22,tileSpacing*.13f)&&Vector2.Dot((p[1]-p[0]).normalized,(path[1]-start).normalized)>.75f))continue;
                if(!Cross(path,Use.Secondary)){
                    int k=1;while(k<path.Count&&!v3Water.Check(V3Strip(path[k-1],path[k],7,1)))k++;
                    path.RemoveRange(k,path.Count-k);
                    if(path.Count<2||(path[path.Count-1]-start).magnitude<55)continue;
                }
                secondaries.Add(path);Path(path,2);v3SecondaryCount++;
            }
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
                var streets=new List<(Vector2 a,Vector2 b)>();
                for(int at=depth+18;at<=reach-8;at+=2*(depth+7)){
                    var junction=centre+dir*at;
                    for(int side=-1;side<=1;side+=2){
                        var heading=cross*side;
                        int run=8;
                        while(run+2<=radius&&Free(junction+heading*8,junction+heading*(run+2),6))run+=2;
                        if(run<width+10)continue;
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
                foreach(var road in streets)Path(new List<Vector2>{road.a,road.b},1);
                int first=v3Lots.Count;
                foreach(var road in streets)for(int side=-1;side<=1;side+=2)
                    V3Pack(road.a,road.b,side,7,pool,rng,-1,null,null,density,false,Use.Industry,6,1);
                if(v3Lots.Count==first){
                    tileSpace.Restore(world);v3Roads.Restore(main);v3LocalRoads.Restore(local);
                    localLinks.RemoveRange(links,localLinks.Count-links);
                    if(productionRoutes!=null)productionRoutes.RemoveRange(paths,productionRoutes.Count-paths);
                    return false;
                }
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
            Zone(Use.Shops,1,tileShopDensity,tileShopFrontage,tileShopRadius);
            Zone(Use.Industry,tileIndustrySites,tileIndustryDensity,tileIndustryFrontage,tileIndustryRadius);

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
            BuildStripJoins();
            // Both sides of every secondary, including connection segments. The existing
            // Roadside percentage remains a frontage target, with no density-ratio cap.
            foreach(var l in yellow){
                for(int side=-1;side<=1;side+=2){
                    if(housing.Count==0){
                        V3AddMetric(v3Eligible,side>0?"Yellow left":"Yellow right",(l.b-l.a).magnitude);
                        continue;
                    }
                    V3Pack(l.a,l.b,side,7.7f,housing,rng,-1,null,side>0?"Yellow left":"Yellow right",tileFrontage*tileResidentialDensity/100);
                }
            }
            foreach(var e in districts){
                e.GrowStreets(this);
                if(productionRoutes!=null)foreach(var street in e.roads)
                    CaptureRoute(new List<Vector2>{e.World(street.a),e.World(street.b)},Use.Local,street.turn);
                int before=v3Lots.Count;e.V3PackEstate(this);
                for(int i=before;i<v3Lots.Count;i++)v3EarlierEstatePlots.Add(v3Lots[i].Box);
            }
            // Major-road frontage fills only surviving unclaimed dry plots,
            // leaving the yellow and estate packing results unchanged.
            if(tileFrontage>0)foreach(var l in localLinks.FindAll(l=>l.kind==3)){
                for(int side=-1;side<=1;side+=2)
                    V3Pack(l.a,l.b,side,10.7f,housing,rng,-1,null,null,Mathf.RoundToInt(tileFrontage*.5f*tileResidentialDensity/100),roadHalf:10,roadKind:3);
            }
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
                    if(a.estate!=null&&a.estate==b.estate)continue;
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
            var trees=new System.Random(unchecked(tileSeed+4529));
            float treePhase=Range(0,1000);
            for(float y=-mapHeight+5;y<mapHeight;y+=7)
            for(float x=-mapHalf+5;x<mapHalf;x+=7){
                var p=new Vector2(x+trees.Next(-3,4),y+trees.Next(-3,4));
                float size=trees.Next(3,8);
                bool pocket=Mathf.PerlinNoise((p.x+treePhase)/82,(p.y+treePhase)/82)>.48f;
                bool belt=tileBelt>0&&tileSpace.Check(new EstateBox(p,Vector2.right,tileBelt,tileBelt));
                if((!pocket&&!belt)||trees.Next(100)>=tileTrees||!V3Inside(new EstateBox(p,Vector2.right,size,size)))continue;
                if(!tileSpace.Check(new EstateBox(p,Vector2.right,size,size)))woods.Add((p,size));
            }
        }

        static string EstateInputs(Options options){
            var key=new System.Text.StringBuilder("V1.1|");
            key.Append(options.depth).Append('|').Append(options.fill);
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

        static void BuildEstatePlan(TownshipPlan output,Options options){
            var worker=CreateInstance<TownshipPanel>();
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
                worker.tileMains=cfg.tileMains;
                worker.tileCount=cfg.tileCount;
                worker.tileSpacing=cfg.tileSpacing;
                worker.tileReach=cfg.tileReach;
                worker.tileAngleMin=cfg.tileAngleMin;
                worker.tileAngleMax=cfg.tileAngleMax;
                worker.tileDensity=cfg.tileDensity;
                worker.tileConnect=cfg.tileConnect;
                worker.tileMin=cfg.tileMin;
                worker.tileMax=cfg.tileMax;
                worker.tileTilt=cfg.tileTilt;
                worker.tileSetback=cfg.tileSetback;
                worker.tileSeparation=cfg.tileSeparation;
                worker.tileLength=cfg.tileLength;
                worker.tileArms=cfg.tileArms;
                worker.tileDepth=cfg.tileDepth;
                worker.tileHeads=cfg.tileHeads;
                worker.tileMix=cfg.tileMix;
                worker.tileFrontage=cfg.tileFrontage;
                worker.tileBelt=cfg.tileBelt;
                worker.tileTrees=cfg.tileTrees;
                worker.tileMainCurve=cfg.tileMainCurve;
                worker.tileYellowCurve=cfg.tileYellowCurve;
                worker.tileBlueCurve=cfg.tileBlueCurve;
                worker.tileBankClearance=cfg.tileBankClearance;
                worker.tileResidentialDensity=cfg.tileResidentialDensity;
                worker.tileShopDensity=cfg.tileShopDensity;
                worker.tileIndustryDensity=cfg.tileIndustryDensity;
                worker.tileShopFrontage=cfg.tileShopFrontage;
                worker.tileIndustryFrontage=cfg.tileIndustryFrontage;
                worker.tileIndustrySites=cfg.tileIndustrySites;
                worker.tileShopRadius=cfg.tileShopRadius;
                worker.tileIndustryRadius=cfg.tileIndustryRadius;
                worker.tileAssigned=cfg.tileAssigned;
                worker.tileResidentialDensity=worker.tileResidentialDensity*options.fill/100;
                worker.GenerateLocalEstatesV3();
                output.layoutInputs=EstateInputs(options);
                worker.WriteEstatePlan(output);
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
                var use=lot.estate==null?(lot.roadKind==1?Use.Link:lot.roadKind==3?Use.Arterial:Use.Secondary):
                    (lot.sourceHalf>5.5f?Use.Link:Use.Local);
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
            foreach(var entry in v3Eligible)output.yellowLength+=entry.Value;
            foreach(var lot in v3Lots)if(lot.asset){
                output.estatePlotArea+=lot.width*lot.depth;
                if(lot.estate==null&&lot.roadKind==2)output.yellowFilled+=lot.width;
            }
            output.localEstates=true;output.placements=placements.ToArray();output.areas=areas.ToArray();
            output.woodland=woods.ConvertAll(w=>w.p+shift).ToArray();output.layoutNotice=tileV3Notice;
            new TownshipPlanner(output.rules).ImportEstates(output,productionRoutes,plots,zones);
        }

        void DrawLocalEstates()
        {
            using(var panel=new EditorGUILayout.ScrollViewScope(tileScroll,GUILayout.Width(270))){
                tileScroll=panel.scrollPosition;
                GUILayout.Label("Local Estates",EditorStyles.boldLabel);
                int Slide(string name,int value,int lo,int hi)=>EditorGUILayout.IntSlider(name,value,lo,hi);
                if(foldWorld=EditorGUILayout.Foldout(foldWorld,"World",true)){
                    tileV3=GUILayout.Toolbar(tileV3?1:0,new[]{"V2.1 baseline","V3.1"})==1;
                    tileSeed=EditorGUILayout.IntField("Seed",tileSeed);
                    int size=EditorGUILayout.Popup("Map size",tileMapSize==500?0:tileMapSize==1000?1:2,
                        new[]{"500 m · 4×4","1 km · 8×8","2 km · 16×16"});
                    tileMapSize=size==0?500:size==1?1000:2000;
                    GUILayout.Label($"{tileMapSize/125} × {tileMapSize/125} chunks · 125 m");
                }
                if(GUILayout.Button("Regenerate estates",GUILayout.Height(27))||tileSpace==null||tileGeneratedV3!=tileV3||tileGeneratedSize!=tileMapSize){
                    tileGeneratedV3=tileV3;tileGeneratedSize=tileMapSize;
                    if(tileV3)GenerateLocalEstatesV3();else GenerateLocalEstates();
                }
                if(foldRiver=EditorGUILayout.Foldout(foldRiver,"River",true)){
                    tileWater=EditorGUILayout.Toggle("Enable River",tileWater);
                    tileWidth=EditorGUILayout.Slider("River width (m)",tileWidth,8,36);
                    tileMeander=EditorGUILayout.Slider("Meander strength",tileMeander,0,1);
                    if(tileV3)tileBankClearance=EditorGUILayout.Slider("Bank clearance (m)",tileBankClearance,0,12);
                    if(tileRiver!=null)GUILayout.Label($"{tileBridges.Count} bridges");
                }
                if(foldRoads=EditorGUILayout.Foldout(foldRoads,"Roads",true)){
                    GUILayout.Label("Main A-roads",EditorStyles.boldLabel);
                    tileMains=Slide("Count",tileMains,1,3);
                    tileMainCurve=EditorGUILayout.Slider("A-road curvature",tileMainCurve,0,1);
                    GUILayout.Label("Secondary routes",EditorStyles.boldLabel);
                    tileYellowCurve=EditorGUILayout.Slider("Yellow curvature",tileYellowCurve,0,1);
                    tileCount=Slide(tileV3?"Count (branch stations)":"Count",tileCount,5,16);
                    tileAngleMin=Slide("Min bearing (°)",tileAngleMin,40,125);
                    tileAngleMax=Slide("Max bearing (°)",Math.Max(tileAngleMin,tileAngleMax),tileAngleMin,140);
                    tileSpacing=Slide("Spacing (m)",tileSpacing,240,490);
                    tileReach=Slide("Length (m)",tileReach,300,640);
                    GUILayout.Label("Blue spines and estates",EditorStyles.boldLabel);
                    tileBlueCurve=EditorGUILayout.Slider("Blue curvature",tileBlueCurve,0,1);
                    tileDensity=Slide("Feeder density",tileDensity,0,100);
                    tileConnect=Slide("Connect (%)",tileConnect,0,100);
                    tileMin=Slide("Min size (m)",tileMin,140,340);
                    tileMax=Slide("Max size (m)",Math.Max(tileMin,tileMax),tileMin,440);
                    tileTilt=Slide("Rotation ± (°)",tileTilt,0,28);
                    tileSetback=Slide("Setback (m)",tileSetback,0,10);
                    tileSeparation=Slide("Separation (m)",tileSeparation,0,24);
                }
                if(foldResidential=EditorGUILayout.Foldout(foldResidential,"Residential",true)){
                    if(tileV3)tileResidentialDensity=Slide("Residential density (%)",tileResidentialDensity,0,100);
                    tileLength=Slide("Length (m)",tileLength,45,190);
                    tileArms=Slide("Branch budget",tileArms,2,12);
                    tileDepth=Slide("Depth",tileDepth,1,2);
                    tileHeads=Slide("Turning heads (%)",tileHeads,0,100);
                    tileMix=Slide("Semi weight (%)",tileMix,1,99);
                    tileFrontage=Slide("Roadside (%)",tileFrontage,0,100);
                    if(tileV3)tileAssigned=GUILayout.Toggle(tileAssigned,"Include published group / zone assets");
                }
                if(foldCommercial=EditorGUILayout.Foldout(foldCommercial,"Commercial",true)&&tileV3){
                    tileShopDensity=Slide("Shop density (%)",tileShopDensity,0,100);
                    tileShopFrontage=Slide("High-street frontage (m)",tileShopFrontage,60,800);
                    tileShopRadius=Slide("High-street radius (m)",tileShopRadius,60,350);
                }
                if(foldIndustrial=EditorGUILayout.Foldout(foldIndustrial,"Industrial",true)&&tileV3){
                    tileIndustryDensity=Slide("Industry density (%)",tileIndustryDensity,0,100);
                    tileIndustrySites=Slide("Industrial sites",tileIndustrySites,1,6);
                    tileIndustryFrontage=Slide("Frontage per site (m)",tileIndustryFrontage,40,800);
                    tileIndustryRadius=Slide("Site radius (m)",tileIndustryRadius,60,350);
                }
                if(foldVegetation=EditorGUILayout.Foldout(foldVegetation,"Vegetation",true)){
                    tileBelt=Slide("Belt width (m)",tileBelt,0,55);
                    tileTrees=Slide("Tree density (%)",tileTrees,0,100);
                }
                if(foldDiagnostics=EditorGUILayout.Foldout(foldDiagnostics,"Diagnostics",true)){
                tileGrid=GUILayout.Toggle(tileGrid,"Local grid · 1 m when zoomed");
                tileHierarchy=GUILayout.Toggle(tileHierarchy,"Road hierarchy");
                tileOwners=GUILayout.Toggle(tileOwners,"Plot ownership");
                tileEdges=GUILayout.Toggle(tileEdges,"Shared edges");
                tileZones=GUILayout.Toggle(tileZones,"Building land-use colours");
                tileGroupOverlay=GUILayout.Toggle(tileGroupOverlay,"Estate group colours");
                tileEstateOutlines=GUILayout.Toggle(tileEstateOutlines,"Estate boundaries / hover");
                int homes=0,pairs=0,heads=0;
                foreach(var e in districts){
                    homes+=e.homes.Count;pairs+=e.pairs;
                    foreach(var road in e.roads)if(road.turn)heads++;
                }
                if(tileGeneratedV3){
                    int estateHomes=v3Lots.FindAll(l=>l.use==Use.Housing&&l.estate!=null).Count;
                    int roadHomes=v3Lots.FindAll(l=>l.use==Use.Housing&&l.estate==null).Count;
                    int occupied=districts.FindAll(e=>v3Lots.Exists(l=>l.estate==e)).Count;
                    GUILayout.Label($"{occupied} estates · {estateHomes} homes · {pairs} pairs");
                    if(occupied<districts.Count)GUILayout.Label($"{districts.Count-occupied} connected access-only grids");
                    GUILayout.Label($"{roadHomes} roadside · {estateHomes+roadHomes} total · {heads} heads");
                    GUILayout.Label($"  Yellow {v3Lots.FindAll(l=>l.estate==null&&l.use==Use.Housing&&l.roadKind==2).Count} · A-road {v3Lots.FindAll(l=>l.estate==null&&l.use==Use.Housing&&l.roadKind==3).Count}");

                    GUILayout.Label($"{v3MainCount} A-roads · {v3SecondaryCount} secondary routes");
                    GUILayout.Label($"{v3Used/10000:F1} ha plots / {v3Developable/10000:F1} ha developable");
                    GUILayout.Label($"{Mathf.Max(0,4*mapHalf*mapHeight-v3Developable)/10000:F1} ha water / road reserve (estimate)");
                    GUILayout.Label($"Plot coverage {(v3Developable>0?100*v3Used/v3Developable:0):F1}% · overlaps {v3AcceptedOverlaps}");
                    foreach(var key in new[]{"Yellow left","Yellow right"}){
                        v3Eligible.TryGetValue(key,out float length);v3Filled.TryGetValue(key,out float filled);
                        v3Usable.TryGetValue(key,out float usable);
                        GUILayout.Label($"{key}: {filled:F0}/{length:F0} m ({(length>0?100*filled/length:0):F0}%)");
                        GUILayout.Label($"  {usable:F0} m unblocked before packing");
                    }
                    for(int i=0;i<4;i++){
                        int group=i;
                        var colour=GUI.color;GUI.color=GroupColour(i);
                        GUILayout.Label($"{GroupName(i)} · {v3Lots.FindAll(l=>l.group==group&&l.use==Use.Housing&&l.estate!=null).Count} estate homes");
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
                }else{
                    GUILayout.Label($"{districts.Count} estates · {homes} homes · {pairs} pairs");
                    GUILayout.Label($"{roadside.Count} roadside homes · {heads} heads");
                }
                GUILayout.Label("Wheel to zoom · drag to pan");
                if(GUILayout.Button("Fit map")){tileZoom=1;tilePan=Vector2.zero;}
                }
            }
            var area=GUILayoutUtility.GetRect(1,10000,1,10000,GUILayout.ExpandWidth(true),GUILayout.ExpandHeight(true));
            GUI.BeginGroup(area);
            try{
                var centre=area.size*.5f;
                var ev=Event.current;
                if(new Rect(Vector2.zero,area.size).Contains(ev.mousePosition)){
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
                void House(Vector2 p,Vector2 u,Vector2 v,int width,int party,int id,int style){
                    var corner=Screen(p);
                    float margin=30*scale;
                    if(corner.x+mapRect.x< -margin||corner.y+mapRect.y< -margin||corner.x+mapRect.x>area.width+margin||corner.y+mapRect.y>area.height+margin)return;
                    var grass=tileOwners?Color.HSVToRGB(Mathf.Repeat(id*.618f,1),.43f,.82f):lawn;
                    Box(p,u*width,v*25,grass);
                    float offset=party<0?0:2;
                    Box(p+u*(party<0?width-2:0),u*2,v*9,new Color(.78f,.73f,.58f));
                    Box(p+u*offset+v*5,u*(width-(party==0?4:2)),v*8,tileZones?ZoneColour(Use.Housing):style==0?new Color(.47f,.31f,.25f):style==1?roof:new Color(.68f,.43f,.32f));
                }

                EditorGUI.DrawRect(new Rect(0,0,mapRect.width,mapRect.height),new Color(.28f,.46f,.22f));
                var saved=Handles.color;
                Handles.BeginGUI();
                try{
                    for(int i=1;i<tileBanks.Count;i++){
                        var a=tileBanks[i-1];var b=tileBanks[i];
                        Strip(a.left,a.right,b.right,b.left,new Color(.09f,.48f,.55f));
                    }
                    foreach(var tree in woods)
                        Disc(tree.p,tree.size,new Color(.09f,.19f+.024f*tree.size,.1f));
                    for(int i=0;i<localLinks.Count;i++){
                        var l=localLinks[i];
                        var join=tileNormals[i];
                        float w=l.kind==3?20:l.kind==2?14:12;
                        Color c=!tileHierarchy?asphalt:l.kind==3?new Color(1,.52f,.09f):l.kind==1?new Color(.47f,.67f,.88f):new Color(1,.8f,.33f);
                        var a=join.first*(w*.5f);var b=join.last*(w*.5f);
                        Strip(l.a-a,l.a+a,l.b+b,l.b-b,c);
                    }
                    int id=0;
                    foreach(var lot in roadside)if(!tileGeneratedV3)House(lot.p,lot.along,lot.rear,lot.width,0,++id,lot.style);
                    if(tileGeneratedV3)foreach(var lot in v3Lots){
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
                        if(tileEstateOutlines&&e.Contains(hover))
                            hoverText=$"Estate {estateIndex} · {(tileGeneratedV3?GroupName(e.style):"V2.1")} · Residential · {e.plotCount} plots";

                        for(int pass=0;pass<2;pass++){
                            float half=pass==0?5:3;
                            Color c=pass==0?new Color(.79f,.79f,.73f):asphalt;
                            foreach(var road in e.roads){
                                var along=(road.b-road.a).normalized*half;
                                var side=new Vector2(-along.y,along.x);
                                var a=road.a-along;var b=road.b+along;
                                Strip(W(a-side),W(a+side),W(b+side),W(b-side),c);
                                if(road.turn)Disc(W(road.b),half+3,c);
                            }
                        }
                        foreach(var h in e.homes)
                            House(W(h.p),W(h.along)-e.centre,W(h.rear)-e.centre,h.width,h.party,++id,e.style);
                        if(tileGrid){
                            int step=scale<3?5:1;
                            var tint=new Color(1,1,1,.24f);
                            for(int n=-e.radius;n<=e.radius;n+=step){
                                Line(W(new Vector2(n,-e.radius)),W(new Vector2(n,e.radius)),0,tint);
                                Line(W(new Vector2(-e.radius,n)),W(new Vector2(e.radius,n)),0,tint);
                            }
                        }
                        if(tileEdges)foreach(var edge in e.seams)Line(W(edge.a),W(edge.b),.35f,Color.yellow);
                        if(tileEstateOutlines)foreach(var edge in e.outline)
                            Line(W(edge.a),W(edge.b),.65f,tileGroupOverlay?GroupColour(e.style):Color.white);
                    }
                    if(tileGeneratedV3&&tileEdges)foreach(var edge in v3Seams)Line(edge.a,edge.b,.35f,Color.yellow);
                    if(tileGeneratedV3&&tileEstateOutlines)foreach(var zone in v3Zones){
                        foreach(var edge in zone.outline)Line(edge.a,edge.b,.65f,ZoneColour(zone.use));
                        foreach(var lot in zone.lots)if(lot.Box.Contains(hover))
                            hoverText=$"{zone.name} · {(zone.use==Use.Shops?"Commercial":"Industrial")} · {zone.lots.Count} plots";
                    }
                }finally{Handles.color=saved;Handles.EndGUI();}
                if(tileGeneratedV3)foreach(var zone in v3Zones){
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

        void DrawEstate(){
            using(var controls=new EditorGUILayout.ScrollViewScope(estateScroll,GUILayout.Width(284))){
                estateScroll=controls.scrollPosition;
                GUILayout.Label("Estate Spine V1",EditorStyles.boldLabel);
                estateSeed=EditorGUILayout.IntField("Seed",estateSeed);
                float Slider(string title,float value,float lo,float hi){
                    GUILayout.Label(title,EditorStyles.miniLabel);
                    return Mathf.Round(EditorGUILayout.Slider(value,lo,hi)*10)/10;
                }
                estateSize=Slider("Estate size (m)",estateSize,230,420);
                rowSpacing=Slider("Opposing buildable edges (m)",rowSpacing,48,50);
                armCount=EditorGUILayout.IntSlider("Offshoots",armCount,2,4);
                armLength=Slider("Offshoot parallel length (m)",armLength,40,300);
                estateBend=Slider("Curvature",estateBend,0,1);
                estateGap=Slider("Plot gap (m)",estateGap,0,5);
                if(GUILayout.Button("Regenerate experiment",GUILayout.Height(28))){
                    estate=null;estateError=null;
                    try{
                        var opt=setup?.catalogue!=null&&setup.catalogue.Length>0?setup:baked?baked.settings:null;
                        if(opt?.catalogue==null)throw new InvalidOperationException("Load a Workshop catalogue in Township.");
                        estate=new TownshipPlanner.EstateStudy(draft,opt,estateSeed,estateSize,rowSpacing,armCount,armLength,estateBend,estateGap);
                    }catch(Exception ex){estateError=ex.Message;}
                }
                if(estateError!=null)EditorGUILayout.HelpBox(estateError,MessageType.Warning);
                if(estate==null)return;
                hierarchy=GUILayout.Toggle(hierarchy,"Road hierarchy");
                protectedPlots=GUILayout.Toggle(protectedPlots,"Protected plots · 23 m");
                softMasks=GUILayout.Toggle(softMasks,"Soft rear masks · 2 m");
                overlapAreas=GUILayout.Toggle(overlapAreas,"Mask overlap and midpoint");
                dimensions=GUILayout.Toggle(dimensions,"Frontage measurements");
                refused=GUILayout.Toggle(refused,"Rejected positions");
                GUILayout.Label($"{estate.lots.Count} homes · {estate.pairs} pairs · {estate.streets.Count-2} arms");
                GUILayout.Label(estate.style);
                GUILayout.Label(float.IsInfinity(estate.Min)?"No opposing rows":$"Measured {estate.Min:F2} – {estate.Max:F2} m");
                GUILayout.Label($"Road {estate.road:F2} m · pavement {estate.paving:F2} m");
                GUILayout.Label($"Setback {estate.setback:F2} m · buffer 12 m");
                GUILayout.Label($"{estate.overlaps.Count} overlaps · {estate.rejects.Count} rejected");
                var reasons=new Dictionary<string,int>();
                foreach(var item in estate.rejects){reasons.TryGetValue(item.reason,out int n);reasons[item.reason]=n+1;}
                foreach(var pair in reasons)GUILayout.Label($"{pair.Key}   {pair.Value}",EditorStyles.miniLabel);
            }
            var area=GUILayoutUtility.GetRect(1,10000,1,10000,GUILayout.ExpandWidth(true),GUILayout.ExpandHeight(true));
            if(Event.current.type!=EventType.Repaint)return;
            float size=Mathf.Min(area.width,area.height);
            var box=new Rect(area.center-Vector2.one*size*.5f,Vector2.one*size);
            float scale=size/estate.size;
            Vector2 XY(Vector2 v)=>new Vector2(box.x+v.x*scale,box.yMax-v.y*scale);
            Rect Screen(Rect r)=>new Rect(XY(new Vector2(r.xMin,r.yMax)),r.size*scale);
            EditorGUI.DrawRect(box,new Color(.16f,.34f,.21f));
            EditorGUI.DrawRect(Screen(new Rect(12,12,estate.size-24,estate.size-24)),new Color(.12f,.21f,.17f));
            var old=Handles.color;
            Handles.BeginGUI();
            try{
                if(hierarchy)for(int i=0;i<estate.streets.Count;i++){
                    var route=estate.streets[i];var points=Array.ConvertAll(route.points,v=>(Vector3)XY(v));
                    float width=i==0?estate.distributor:estate.road;
                    Handles.color=Color.gray;Handles.DrawAAPolyLine((width+2*estate.paving)*scale,points);
                    Handles.color=i==0?new Color(1,.72f,.26f):i==1?new Color(.35f,.72f,.95f):new Color(.68f,.72f,.77f);
                    Handles.DrawAAPolyLine(width*scale,points);
                }
                foreach(var h in estate.lots){
                    if(protectedPlots){
                        var rect=Screen(h.body);
                        Handles.DrawSolidRectangleWithOutline(rect,h.mirror?new Color(.65f,.54f,.41f):new Color(.72f,.65f,.5f),Color.black);
                    }
                    if(softMasks)foreach(var strip in h.garden)EditorGUI.DrawRect(Screen(strip),h.side>0?new Color(.44f,.84f,.43f):new Color(.25f,.66f,.45f));
                }
                if(overlapAreas){
                    foreach(var r in estate.overlaps)EditorGUI.DrawRect(Screen(r),new Color(1,.32f,.12f));
                    Handles.color=Color.yellow;
                    foreach(var edge in estate.seams)Handles.DrawAAPolyLine(1.8f,XY(edge.a),XY(edge.b));
                }
                if(dimensions){
                    var labels=new List<Vector2>();
                    foreach(var m in estate.measures){
                        Vector2 a=XY(m.a),b=XY(m.b),mid=(a+b)*.5f;
                        if(labels.Exists(p=>Vector2.Distance(p,mid)<52))continue;
                        labels.Add(mid);Handles.color=Color.white;Handles.DrawAAPolyLine(1.5f,a,b);
                        var rect=new Rect(mid.x-27,mid.y-9,54,18);
                        EditorGUI.DrawRect(rect,new Color(.08f,.12f,.15f));
                        GUI.Label(rect,$" {Vector2.Distance(m.a,m.b):F2} m",EditorStyles.whiteMiniLabel);
                    }
                }
                if(refused)foreach(var item in estate.rejects){
                    var p=XY(item.p);var rect=new Rect(p-Vector2.one*3,Vector2.one*6);
                    EditorGUI.DrawRect(rect,Color.red);
                    if(rect.Contains(Event.current.mousePosition))GUI.Label(new Rect(p.x+5,p.y-12,150,24),item.reason,EditorStyles.helpBox);
                }
            }finally{Handles.color=old;Handles.EndGUI();}
        }

        void DrawParcelLab(){
            if(!plan||!baked||baked.plan!=plan||baked.rows==null||baked.settings==null||baked.settings.catalogue==null){
                EditorGUILayout.HelpBox("Open a building mockup with published Workshop rows.",MessageType.Info);return;
            }
            using(var controls=new EditorGUILayout.ScrollViewScope(parcelScroll,GUILayout.Width(274))){
                parcelScroll=controls.scrollPosition;
                GUILayout.Label("Garden Parcel V1.3",EditorStyles.boldLabel);
                int mode=GUILayout.Toolbar(packing,new[]{"Original","Experimental"});
                if(mode!=packing||parcelSource!=baked){packing=mode;parcels=null;parcelSource=baked;}
                using(new EditorGUI.DisabledScope(packing==0)){
                    GUILayout.Label($"Plot Gap   {requestedGap:F1} m",EditorStyles.miniBoldLabel);
                    requestedGap=Mathf.Round(EditorGUILayout.Slider(requestedGap,0f,5f)*10f)/10f;
                    if(GUILayout.Button("Repack Buildings")){appliedGap=requestedGap;parcels=null;}
                    if(requestedGap!=appliedGap)GUILayout.Label($"Pending · current target {appliedGap:F1} m",EditorStyles.miniLabel);
                }
                float Adjust(string label,float value,float min,float max){
                    GUILayout.Label(label,EditorStyles.miniLabel);
                    return EditorGUILayout.Slider(value,min,max);
                }
                EditorGUI.BeginChangeCheck();
                tuning.rear=Adjust("Rear search (m)",tuning.rear,1,100);
                tuning.side=Adjust("Side search (m)",tuning.side,0,30);
                tuning.angle=Adjust("Opposing wall tolerance (°)",tuning.angle,0,90);
                tuning.depth=Adjust("Maximum garden depth (m)",tuning.depth,1,60);
                bool update=EditorGUI.EndChangeCheck();
                if(GUILayout.Button("Reset to defaults")){tuning=new TownshipPlanner.ParcelStudy.Tuning();update=true;}
                if(parcels==null){
                    parcels=new TownshipPlanner.ParcelStudy(plan);
                    parcels.Pack(baked,packing==1,appliedGap);selectedHome=null;parcelDetails=null;update=true;
                }
                void Restart(){
                    parcels.limits=tuning;parcels.FindPockets();parcelDetails=null;
                }
                if(update&&parcels.stage>0)Restart();
                if(GUILayout.Button("1   Find garden pockets")){Restart();showPockets=true;}
                using(new EditorGUI.DisabledScope(parcels.stage<1))
                    if(GUILayout.Button("2   Connect side anchors")){parcels.Connect();showLinks=true;}
                using(new EditorGUI.DisabledScope(parcels.stage!=2))
                    if(GUILayout.Button("3   Divide gardens")){parcels.Divide();showShared=showParcels=true;}
                GUILayout.Label($"Stage {parcels.stage}   ·   {parcels.blocks.Count} pockets   ·   {parcels.added} infill");
                GUILayout.Label($"{parcels.resolved} divided   /   {parcels.fallback} authored");
                GUILayout.Label($"{parcels.empty} unresolved homes");
                foreach(var f in parcels.failures)GUILayout.Label($"{f.Value} × {f.Key}",EditorStyles.wordWrappedMiniLabel);
                showPlotGaps=GUILayout.Toggle(showPlotGaps,"Measured plot gaps");
                if(showPlotGaps&&packing==1)GUILayout.Label($"{parcels.missed} spacing targets missed · orange");
                showRoads=GUILayout.Toggle(showRoads,"Roads");
                showBodies=GUILayout.Toggle(showBodies,"Protected buildings and entrances");
                showAnchors=GUILayout.Toggle(showAnchors,"Rear anchors");
                showLinks=GUILayout.Toggle(showLinks,"Yellow · side links");
                showPockets=GUILayout.Toggle(showPockets,"Red · pocket outlines");
                showProposals=GUILayout.Toggle(showProposals,"Workshop gardens");
                showParcels=GUILayout.Toggle(showParcels,"Final ownership");
                showShared=GUILayout.Toggle(showShared,"Green · shared rear");
                showRejected=GUILayout.Toggle(showRejected,"Rejected gardens");
                if(GUILayout.Button("Fit map")){parcelZoom=1;parcelFocus=Vector2.one*.5f;}
                GUILayout.Label("Click to inspect · Wheel to zoom · Drag to pan",EditorStyles.miniLabel);
                var home=selectedHome;
                if(home!=null){
                    GUILayout.Label($"Building #{home.id}",EditorStyles.boldLabel);
                    foreach(var g in parcels.spacing)if(g.left==home||g.right==home)
                        GUILayout.Label($"#{g.left.id} to #{g.right.id} · {Vector2.Distance(g.a,g.b):F2} m  {g.reason}",EditorStyles.wordWrappedMiniLabel);
                    if(home.housing&&parcels.stage>0){
                        GUILayout.Label($"Pocket {home.Proposed:F1} m²   /   Final {home.Final:F1} m²");
                        GUILayout.Label($"{home.matches.Count} neighbours · {tuning.rear:F1} m search");
                        if(home.rejection!=null)EditorGUILayout.HelpBox(home.rejection,MessageType.Warning);
                        else if(home.matches.Count==0)GUILayout.Label("No opposition · authored fallback");
                        GUILayout.Label("Rear distance · deviation from opposite",EditorStyles.miniBoldLabel);
                        parcelDetails??=parcels.Inspect(home);
                        GUILayout.Label(parcelDetails,EditorStyles.wordWrappedMiniLabel);
                    }else if(!home.housing)GUILayout.Label("Non-residential obstacle");
                }
            }
            var area=GUILayoutUtility.GetRect(1,10000,1,10000,GUILayout.ExpandWidth(true),GUILayout.ExpandHeight(true));
            float size=Mathf.Min(area.width,area.height);
            if(size<2)return;
            var box=new Rect(area.center-Vector2.one*size*.5f,Vector2.one*size);
            var e=Event.current;
            if(box.Contains(e.mousePosition)){
                if(e.type==EventType.MouseDown&&e.button==0){parcelDown=e.mousePosition;parcelDrag=true;e.Use();}
                else if(e.type==EventType.MouseUp&&e.button==0&&parcelDrag){
                    parcelDrag=false;
                    if(Vector2.Distance(parcelDown,e.mousePosition)<3){
                        var delta=(e.mousePosition-box.center)/(size*parcelZoom);
                        PickParcel((parcelFocus+new Vector2(delta.x,-delta.y))*plan.rules.Size);
                    }
                    e.Use();
                }else if(e.type==EventType.ScrollWheel){
                    float old=parcelZoom;
                    parcelZoom=Mathf.Clamp(old*Mathf.Pow(1.15f,-e.delta.y),1,32);
                    var mouse=(e.mousePosition-box.center)/size;
                    parcelFocus+=new Vector2(mouse.x,-mouse.y)*(1/old-1/parcelZoom);e.Use();
                }else if(e.type==EventType.MouseDrag&&e.button==0){
                    parcelFocus+=new Vector2(-e.delta.x,e.delta.y)/(size*parcelZoom);e.Use();
                }
                if(e.type==EventType.Used&&EditorWindow.focusedWindow)EditorWindow.focusedWindow.Repaint();
            }
            if(e.type!=EventType.Repaint)return;
            float half=.5f/parcelZoom;
            parcelFocus=new Vector2(Mathf.Clamp(parcelFocus.x,half,1-half),Mathf.Clamp(parcelFocus.y,half,1-half));
            float scale=size*parcelZoom/plan.rules.Size;
            Vector3 XY(Vector2 p){
                var d=p-parcelFocus*plan.rules.Size;
                return new Vector3(size*.5f+d.x*scale,size*.5f-d.y*scale,0);
            }
            EditorGUI.DrawRect(box,new Color(.14f,.21f,.17f));
            var oldColor=Handles.color;
            GUI.BeginGroup(box);Handles.BeginGUI();
            try{
                if(plan.river!=null&&plan.river.Active){
                    Handles.color=new Color(.21f,.47f,.65f);
                    Vector3 Bank(int i,int side)=>XY(new Vector2(plan.river.banks[i][side],i*TownshipRiver.Step));
                    for(int i=1;i<plan.river.banks.Length;i++)
                        Handles.DrawAAConvexPolygon(Bank(i-1,0),Bank(i-1,1),Bank(i,1),Bank(i,0));
                }
                if(showRoads)foreach(var route in plan.routes){
                    Handles.color=Color.Lerp(Palette[(int)route.use],Color.gray,.55f);
                    Handles.DrawAAPolyLine(Mathf.Max(2,scale*Asphalt(plan.rules,route.use)),Array.ConvertAll(route.points,XY));
                }
                void Outline(Vector2[] shape,Color color){
                    Handles.color=color;
                    for(int i=0;i<shape.Length;i++)Handles.DrawAAPolyLine(1.8f,XY(shape[i]),XY(shape[(i+1)%shape.Length]));
                }
                int index=0;
                foreach(var h in parcels.homes){
                    index++;
                    if(showParcels&&h.land!=null){
                        Handles.color=Color.HSVToRGB((index*.618034f)%1,.5f,.74f);
                        foreach(var triangle in h.fill)Handles.DrawAAConvexPolygon(Array.ConvertAll(triangle,XY));
                    }
                    if(showBodies){
                        Handles.DrawSolidRectangleWithOutline(Array.ConvertAll(h.body,XY),new Color(.74f,.64f,.55f),Color.black);
                        Handles.color=Color.white;
                        var halfSpan=h.right*h.width*.5f;
                        Handles.DrawAAPolyLine(2,XY(h.front-halfSpan),XY(h.front+halfSpan));
                        Handles.color=Color.cyan;Handles.DrawAAPolyLine(2,XY(h.gate),XY(h.door));
                        var pt=XY(h.door);EditorGUI.DrawRect(new Rect(pt.x-2,pt.y-2,4,4),Color.cyan);
                    }
                }
                if(showProposals)foreach(var h in parcels.homes)if(h.housing)Outline(h.proposal,new Color(1,.55f,.2f));
                foreach(var h in parcels.homes){
                    if(!h.housing)continue;
                    if(showRejected&&h.rejection!=null)Outline(h.proposal,new Color(1,.45f,.65f));
                    if(showAnchors){Handles.color=Color.cyan;Handles.DrawAAPolyLine(2,XY(h.L),XY(h.R));}
                }
                foreach(var p in parcels.blocks){
                    if(showPockets)Outline(p.outline,Color.red);
                    if(showLinks&&p.spine==null){
                        Handles.color=Color.yellow;
                        for(int i=1;i<p.links.Count;i++){
                            var l=p.links[i];
                            if(l.first==p.a.Count)continue;
                            Handles.DrawAAPolyLine(2.5f,XY(l.a),XY(l.b));
                        }
                    }
                    if(showShared&&p.spine!=null){
                        Handles.color=Color.green;
                        Handles.DrawAAPolyLine(4,Array.ConvertAll(p.spine,XY));
                    }
                }
                var gapStyle=new GUIStyle(EditorStyles.miniLabel){alignment=TextAnchor.MiddleCenter};
                if(showPlotGaps)foreach(var g in parcels.spacing){
                    var a=XY(g.a);var b=XY(g.b);var mid=(a+b)*.5f;
                    if(mid.x<0||mid.y<0||mid.x>size||mid.y>size)continue;
                    bool inspect=g.left==selectedHome||g.right==selectedHome;
                    var colour=g.reason!=null?new Color(1,.42f,.12f):Color.white;
                    Handles.color=colour;
                    Handles.DrawAAPolyLine(2,a,b);
                    EditorGUI.DrawRect(new Rect(mid.x-2,mid.y-2,4,4),colour);
                    if(scale*Mathf.Min(g.left.width,g.right.width)<52&&!inspect)continue;
                    var label=new Rect(mid.x-23,mid.y-18,46,16);
                    EditorGUI.DrawRect(label,new Color(.06f,.07f,.08f,.95f));
                    gapStyle.normal.textColor=colour;
                    GUI.Label(label,$"{Vector2.Distance(g.a,g.b):F2}m",gapStyle);
                }
                if(selectedHome!=null){
                    Outline(selectedHome.body,Color.white);
                    if(selectedHome.land!=null)Outline(selectedHome.land,Color.white);
                }
                if(showLinks){
                    Handles.color=Color.yellow;
                    foreach(var edge in parcels.shared)Handles.DrawAAPolyLine(3,XY(edge.a),XY(edge.b));
                }
            }finally{Handles.color=oldColor;Handles.EndGUI();GUI.EndGroup();}
        }
    }
}


