using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Aftermath.Buildings;
using static Aftermath.Prototype.TownshipPlan;
using static Aftermath.Prototype.Editor.TownshipBake;

namespace Aftermath.Prototype.Editor
{
    internal sealed partial class TownshipPlanner
    {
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
        void DrawExperiment(){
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


