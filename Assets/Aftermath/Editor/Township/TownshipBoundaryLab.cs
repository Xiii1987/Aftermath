using System;
using System.Collections.Generic;
using UnityEngine;
using Aftermath.Buildings;
using static Aftermath.Prototype.Editor.TownshipBake;

namespace Aftermath.Prototype.Editor
{
    internal sealed partial class TownshipPlanner
    {
        [Serializable] internal sealed class LabSettings
        {
            public float rear=12,side=15,alignment=10,strength=1,snap=.5f,gap=2,infill=1;
        }
        internal sealed class LabPlot
        {
            public int row,member,group,homes;
            public float weight;
            public Vector2[] original,depth,final;
            public readonly List<Vector2[]> sides=new List<Vector2[]>(),gaps=new List<Vector2[]>();
            public readonly List<(Vector2 a,Vector2 b,FenceGroup group)> fences=new List<(Vector2,Vector2,FenceGroup)>();
            public readonly List<Vector2[]> fills=new List<Vector2[]>();
            public readonly List<string> fillNotes=new List<string>();
            public string reason="";
        }
        // Keep ReadGarden's enclosure, wall and party-wall filters. Every assigned
        // metre must survive in one uninterrupted run with two legal connectors.
        static void LabFenceGroups(GardenLot lot,LabPlot plot,HashSet<Growth> whole){
            var row=lot.row;
            var t=row.At(lot.member);
            var panels=t.boundaries;
            if(panels==null||!panels.Exists(f=>f!=null&&f.kind==BoundaryKind.Fence&&f.fenceGroup!=FenceGroup.None))return;
            bool mirror=row.pair&&((lot.member%2==1)^row.firstMirrored);
            Vector2 Centre(Vector2Int cell){
                var q=UrbanSurfaceConnections.NormalCell(t,cell.x,cell.y);
                if(mirror)q.x=lot.w-1-q.x;
                return (Vector2)q+Vector2.one*.5f;
            }
            var lengths=new int[4];
            foreach(var f in panels){
                if(f==null||f.kind!=BoundaryKind.Fence||f.fenceGroup==FenceGroup.None)continue;
                lengths[(int)f.fenceGroup]+=f.span;
                f.Cells(0,out var a,out var b);
                var x=Centre(a);var y=Centre(b);var mid=(x+y)*.5f;
                var along=f.vertical?new Vector2(x.y-y.y,y.x-x.x):new Vector2(y.y-x.y,x.x-y.x);
                if(mirror)along=-along;
                plot.fences.Add((lot.World(mid-along*.5f),lot.World(mid+along*(f.span-.5f)),f.fenceGroup));
            }
            var original=lot.runs.ToArray();lot.runs.Clear();
            foreach(var run in original){
                var edges=run.authored;
                for(int i=0;i<edges.Count;){
                    int source=edges[i].source;
                    var f=panels[source];
                    int j=i+1;
                    while(j<edges.Count&&panels[edges[j].source].fenceGroup==f.fenceGroup)j++;
                    int continuation=f.extendable?source:-1;
                    var part=new Growth{lot=lot,a=edges[i].a,b=edges[j-1].b,normal=run.normal,limit=run.limit,
                        source=source,first=i==0?run.first:continuation,last=j==edges.Count?run.last:continuation};
                    part.authored.AddRange(edges.GetRange(i,j-i));
                    lot.runs.Add(part);
                    i=j;
                }
            }
            for(int k=1;k<lengths.Length;k++){
                if(lengths[k]==0)continue;
                var group=(FenceGroup)k;
                var matches=lot.runs.FindAll(r=>panels[r.source].fenceGroup==group);
                var direction=group==FenceGroup.Rear?row.Away:((group==FenceGroup.Left)^mirror?-row.right:row.right);
                if(matches.Count==1&&matches[0].authored.Count==lengths[k]&&matches[0].first>=0&&matches[0].last>=0&&
                    Vector2.Dot(matches[0].normal,direction)>.999f)whole.Add(matches[0]);
                else{
                    foreach(var r in matches){lot.fixedEdges.AddRange(r.authored);lot.runs.Remove(r);}
                    plot.reason+=$"{group} group constrained (fixed, split or incompatible). ";
                }
            }
        }
        // Preview and bake share this exact solve. Only the bake publishes the scratch lots.
        internal static List<LabPlot> PreviewBoundaries(IList<Row> rows,GardenRoads roads,int size,float margin,LabSettings cfg) =>
            SolveBoundaries(rows,roads,size,margin,cfg,out _);

        static List<LabPlot> SolveBoundaries(IList<Row> rows,GardenRoads roads,int size,float margin,LabSettings cfg,
            out List<GardenLot> resolvedLots,List<TownshipPayload.PlotDiagnostic> diagnostics=null)
        {
            diagnostics?.Clear();
            var whole=new HashSet<Growth>();
            var lots=new List<GardenLot>();
            var output=new List<LabPlot>();
            var bins=new Dictionary<Vector2Int,List<GardenLot>>();
            var parent=new List<int>();
            int Root(int k){while(parent[k]!=k)k=parent[k];return k;}
            bool Rear(Growth r)=>Vector2.Dot(r.normal,r.lot.row.Away)>.99f;
            bool Eligible(Growth r)=>r.first>=0&&r.last>=0;
            int ComparePoint(Vector2 a,Vector2 b)=>a.x==b.x?a.y.CompareTo(b.y):a.x.CompareTo(b.x);
            float cosine=Mathf.Cos(cfg.alignment*Mathf.PI/180);
            for(int i=0;i<rows.Count;i++){
                var row=rows[i];int offset=row.gap;
                for(int m=0;m<row.count;m++){
                    var t=row.At(m);
                    var lot=new GardenLot{row=row,member=m,offset=offset,w=Row.WidthOf(t),h=Row.DepthOf(t),id=lots.Count};
                    offset+=lot.w;
                    lot.core=new[]{lot.World(Vector2.zero),lot.World(new Vector2(lot.w,0)),
                        lot.World(new Vector2(lot.w,lot.h)),lot.World(new Vector2(0,lot.h))};
                    lot.approach=Approach(lot);
                    ReadGarden(lot,cfg.side,cfg.rear);
                    parent.Add(lot.id);lots.Add(lot);
                    output.Add(new LabPlot{row=i,member=m,original=lot.core});
                    diagnostics?.Add(new TownshipPayload.PlotDiagnostic{row=i,member=m,original=lot.core});
                    LabFenceGroups(lot,output[lot.id],whole);
                    var lo=lot.core[0];var hi=lo;
                    void Include(Vector2[] points){
                        if(points!=null)foreach(var p in points){lo=Vector2.Min(lo,p);hi=Vector2.Max(hi,p);}
                    }
                    Include(lot.core);Include(lot.approach);
                    foreach(var p in lot.access)Include(p);
                    var pad=Vector2.one*(cfg.side+cfg.rear+8);
                    var first=Vector2Int.FloorToInt((lo-pad)/Bin);var last=Vector2Int.FloorToInt((hi+pad)/Bin);
                    var seen=new HashSet<GardenLot>();
                    for(int x=first.x;x<=last.x;x++)for(int y=first.y;y<=last.y;y++){
                        var key=new Vector2Int(x,y);
                        if(!bins.TryGetValue(key,out var bucket))bins.Add(key,bucket=new List<GardenLot>());
                        foreach(var other in bucket)if(seen.Add(other)){
                            lot.neighbours.Add(other);other.neighbours.Add(lot);
                        }
                        bucket.Add(lot);
                    }
                }
            }
            int CompareLot(GardenLot a,GardenLot b)=>ComparePoint(a.core[0],b.core[0]);
            lots.Sort(CompareLot);
            foreach(var lot in lots){
                lot.neighbours.Sort(CompareLot);
                foreach(var other in lot.neighbours){
                    if(CompareLot(lot,other)>=0||lot.row.route!=other.row.route||
                        Vector2.Dot(lot.row.right,other.row.right)<cosine-Eps*Eps||
                        !lot.runs.Exists(r=>Rear(r)&&Eligible(r))||!other.runs.Exists(r=>Rear(r)&&Eligible(r)))continue;
                    var l=lot;var rgt=other;
                    if(Vector2.Dot(other.core[0]-lot.core[0],lot.row.right)<0){l=other;rgt=lot;}
                    var delta=rgt.core[0]-l.core[1];
                    if(delta.magnitude>7||Mathf.Abs(Vector2.Dot(delta,l.row.Away))>2||
                        Vector2.Distance(l.core[2],rgt.core[3])>8)continue;
                    var bridge=Hull(new List<Vector2>{l.core[1],rgt.core[0],l.core[2],rgt.core[3]});
                    if(HasWidth(bridge)){
                        bool blocked=false;
                        foreach(var n in l.neighbours)if(n.access.Exists(p=>Overlaps(bridge,p))||
                            n!=rgt&&(Overlaps(bridge,n.core)||Overlaps(bridge,n.approach))){blocked=true;break;}
                        if(l.access.Exists(p=>Overlaps(bridge,p)))blocked=true;
                        if(roads!=null)foreach(var p in roads.Obstacles(bridge))if(Overlaps(bridge,p))blocked=true;
                        if(blocked)continue;
                    }
                    parent[Root(other.id)]=Root(lot.id);
                }
            }
            var groups=new Dictionary<int,List<GardenLot>>();
            foreach(var l in lots){
                int key=Root(l.id);
                if(!groups.TryGetValue(key,out var list))groups.Add(key,list=new List<GardenLot>());
                list.Add(l);
            }
            var normals=new Dictionary<int,Vector2>();
            int gid=0;
            foreach(var l in lots){
                int key=Root(l.id);if(normals.ContainsKey(key))continue;
                var group=groups[key];var n=Vector2.zero;
                foreach(var member in group)n+=member.row.Away;
                normals.Add(key,n.normalized);
                foreach(var member in group){
                    var plot=output[member.id];plot.group=gid;plot.homes=group.Count;
                    plot.weight=1+cfg.strength*(group.Count-1);
                }
                gid++;
            }
            Vector2[] Outline(GardenLot l)=>l.pieces.Count==0?l.core:LandCorners(l.perimeter).ToArray();
            var ends=new Dictionary<Growth,Border>();
            for(int phase=0;phase<2;phase++){
                bool rear=phase==0;
                var active=new List<Growth>();
                foreach(var l in lots)foreach(var r in l.runs){
                    if(Rear(r)!=rear)continue;
                    if(!Eligible(r)){output[l.id].reason+="Fixed connector. ";continue;}
                    var anchor=r.a;
                    if(!rear)foreach(var prior in l.runs){
                        if(!Rear(prior)||!ends.TryGetValue(prior,out var seam))continue;
                        if(SamePoint(r.b,prior.a))r.b=seam.a;
                        if(SamePoint(r.a,prior.b))r.a=seam.b;
                    }
                    if(whole.Contains(r)&&(Mathf.Abs(Vector2.Dot(r.a-anchor,r.normal))>Eps||
                        Mathf.Abs(Vector2.Dot(r.b-anchor,r.normal))>Eps)){
                        output[l.id].reason+="Side group constrained by rear join. ";
                        continue;
                    }
                    r.shape=Sweep(r,r.limit);active.Add(r);
                }
                // Record the actual frozen sweeps. The orange overlay
                // records the Lab's existing constrained domains and median
                // proposals at the points where they are evaluated.
                if(diagnostics!=null)foreach(var run in active)
                    if(HasWidth(run.shape))diagnostics[run.lot.id].proposed.Add(new TownshipPayload.DebugLoop{points=run.shape});
                void CaptureDomain(Growth r,Vector2[] cell){
                    if(diagnostics==null||!HasWidth(cell))return;
                    var record=diagnostics[r.lot.id];
                    record.expanded.Add(new TownshipPayload.DebugLoop{points=cell});
                    foreach(var edge in Edges(cell))
                        record.expandedEdges.Add(new TownshipPayload.DebugLoop{points=new[]{edge.a,edge.b}});
                }
                // Freeze every full-width sweep before accepting any land.
                // All final changes are trapezoids attached to the entire authored run.
                var domains=new Dictionary<Growth,List<Vector2[]>>();
                var activeSet=new HashSet<Growth>(active);
                active.Sort((a,b)=>{
                    int c=rear?output[b.lot.id].weight.CompareTo(output[a.lot.id].weight):0;
                    if(c==0)c=CompareLot(a.lot,b.lot);
                    return c!=0?c:ComparePoint(a.a,b.a);
                });
                var stations=new Dictionary<Growth,int>();
                for(int i=0;i<active.Count;i++)stations.Add(active[i],i);
                // Side endpoints at a resolved rear corner must continue along
                // the actual rear bearing, even when it is angled to the grid.
                Vector2 SideDirection(Growth r,Vector2 anchor){
                    foreach(var prior in r.lot.runs){
                        if(!Rear(prior)||!ends.TryGetValue(prior,out var end)||
                            !SamePoint(anchor,end.a)&&!SamePoint(anchor,end.b))continue;
                        foreach(var edge in Edges(output[r.lot.id].depth)){
                            if(!SamePoint(anchor,edge.a)&&!SamePoint(anchor,edge.b))continue;
                            var d=(edge.b-edge.a).normalized;
                            if(Vector2.Dot(d,r.normal)<0)d=-d;
                            if(Vector2.Dot(d,r.normal)>.5f)return d;
                        }
                    }
                    return r.normal;
                }
                bool Cut(Growth r,Vector2 origin,Vector2 normal,out Border seam,out Vector2[] poly){
                    seam=default;poly=null;
                    float divisor=Vector2.Dot(normal,r.normal);
                    if(Mathf.Abs(divisor)<Eps)return false;
                    Vector2 Project(Vector2 p){
                        if(rear)return p+r.normal*(Vector2.Dot(origin-p,normal)/divisor);
                        var d=SideDirection(r,p);float dot=Vector2.Dot(normal,d);
                        return Mathf.Abs(dot)<Eps?p:p+d*(Vector2.Dot(origin-p,normal)/dot);
                    }
                    var a=Project(r.a);var b=Project(r.b);
                    float da=r.Distance(a),db=r.Distance(b);
                    if(Mathf.Min(da,db)<=Eps||Mathf.Max(da,db)>r.limit+Eps)return false;
                    if(!rear&&Vector2.Dot(b-a,r.Axis)<=Eps)return false;
                    poly=Sweep(r,0);
                    poly[1]=a;poly[2]=b;
                    if(!rear)for(int i=0;i<4;i++)
                        if(Cross2(poly[(i+1)%4]-poly[i],poly[(i+2)%4]-poly[(i+1)%4])<-Eps*Eps)return false;
                    seam=new Border(a,b,r);
                    return HasWidth(poly);
                }
                bool ClearLand(Growth r,Vector2[] poly){
                    var l=r.lot;
                    if(Overlaps(poly,l.core)||l.pieces.Exists(p=>Overlaps(poly,p.points)))return false;
                    foreach(var v in poly)if(v.x<margin||v.y<margin||v.x>size-margin||v.y>size-margin)return false;
                    foreach(var mask in StaticLand(l,roads,poly))if(Overlaps(poly,mask))return false;
                    foreach(var n in l.neighbours)if(n.pieces.Exists(p=>Overlaps(poly,p.points)))return false;
                    return true;
                }
                bool ClearRun(Growth r,List<Vector2[]> parts){
                    var l=r.lot;
                    foreach(var poly in parts)if(!ClearLand(r,poly))return false;
                    int start=l.pieces.Count;
                    foreach(var poly in parts)l.pieces.Add(new Piece{run=r,points=poly});
                    l.perimeter.Clear();
                    bool valid=Trace(l)&&NarrowLand(l)==null;
                    l.pieces.RemoveRange(start,l.pieces.Count-start);l.perimeter.Clear();
                    if(l.pieces.Count>0)Trace(l);
                    return valid;
                }
                bool Clear(Growth r,Vector2[] poly)=>ClearRun(r,new List<Vector2[]>{poly});
                void AcceptRun(Growth r,Border seam,List<Vector2[]> parts){
                    foreach(var poly in parts)r.lot.pieces.Add(new Piece{run=r,points=poly});
                    ends[r]=seam;
                    r.lot.perimeter.Clear();Trace(r.lot);
                }
                // A shared side line must be supported over its entire length.
                // Covers uses the existing 2 mm world-space seam tolerance.
                bool FullSideContact(Border seam,Border target)=>Covers(target,seam.a)&&Covers(target,seam.b);
                IEnumerable<Border> SideTargets(Growth r){
                    foreach(var other in r.lot.neighbours){
                        if(other==r.lot)continue;
                        // Only exposed ownership edges qualify, including the
                        // completed rear outline. Internal piece edges do not.
                        foreach(var edge in Edges(Outline(other)))
                            if(Vector2.Dot((edge.b-edge.a).normalized,r.Axis)<-.5f)yield return edge;
                    }
                    if(roads!=null)foreach(var mask in roads.Obstacles(r.shape))
                        foreach(var edge in Edges(mask))
                            if(Vector2.Dot((edge.b-edge.a).normalized,r.Axis)<-.5f)yield return edge;
                }
                var fullSideTargets=new HashSet<Growth>();
                bool ResolveSide(Growth r,float areaLimit){
                    if(ends.ContainsKey(r))return false;
                    float best=float.PositiveInfinity;Border winner=default;Vector2[] chosen=null;
                    foreach(var edge in SideTargets(r)){
                        var normal=Normal((edge.b-edge.a).normalized);
                        if(!Cut(r,edge.a,normal,out var seam,out var poly)||!FullSideContact(seam,edge))continue;
                        fullSideTargets.Add(r);
                        float area=Area2(poly)*.5f;
                        if(area>areaLimit+Eps||area>=best||!Clear(r,poly))continue;
                        best=area;winner=seam;chosen=poly;
                    }
                    if(chosen==null)return false;
                    AcceptRun(r,winner,new List<Vector2[]>{chosen});
                    return true;
                }
                var sharedLines=new List<Border>();
                // One plane per competing street-group pair (or side-run pair).
                // Its position is the mean of local midpoints in the actual overlap,
                // while group strength only determines its bearing.
                var pairs=new Dictionary<(int,int),List<(Growth a,Growth b,Vector2 point)>>();
                foreach(var r in active)foreach(var other in r.lot.neighbours)foreach(var q in other.runs){
                    if(!activeSet.Contains(q)||stations[q]<=stations[r]||Vector2.Dot(r.normal,q.normal)>-.5f||
                        !Overlaps(r.shape,q.shape))continue;
                    var overlap=Intersection(r.shape,q.shape);
                    if(!HasWidth(overlap))continue;
                    var centre=Vector2.zero;
                    foreach(var v in overlap)centre+=v;
                    centre/=overlap.Length;
                    int i=rear?Root(r.lot.id):stations[r],j=rear?Root(q.lot.id):stations[q];
                    if(i==j)continue;
                    var key=i<j?(i,j):(j,i);
                    if(!pairs.TryGetValue(key,out var contacts))pairs.Add(key,contacts=new List<(Growth,Growth,Vector2)>());
                    contacts.Add(i<j?(r,q,centre):(q,r,centre));
                }
                var competitions=new List<List<(Growth a,Growth b,Vector2 point)>>(pairs.Values);
                competitions.Sort((a,b)=>{
                    int weight=rear?Mathf.Max(output[b[0].a.lot.id].homes,output[b[0].b.lot.id].homes)
                        .CompareTo(Mathf.Max(output[a[0].a.lot.id].homes,output[a[0].b.lot.id].homes)):0;
                    if(weight!=0)return weight;
                    int firstOrder=Mathf.Min(stations[a[0].a],stations[a[0].b])
                        .CompareTo(Mathf.Min(stations[b[0].a],stations[b[0].b]));
                    return firstOrder!=0?firstOrder:Mathf.Max(stations[a[0].a],stations[a[0].b])
                        .CompareTo(Mathf.Max(stations[b[0].a],stations[b[0].b]));
                });
                foreach(var contacts in competitions){
                    var first=contacts[0];
                    var na=rear?normals[Root(first.a.lot.id)]:first.a.normal;
                    var nb=rear?normals[Root(first.b.lot.id)]:first.b.normal;
                    float wa=rear?output[first.a.lot.id].weight:1,wb=rear?output[first.b.lot.id].weight:1;
                    var normal=(na*wa-nb*wb).normalized;
                    var origin=Vector2.zero;int count=0;
                    foreach(var contact in contacts){
                        var a=contact.a;var b=contact.b;
                        float da=Vector2.Dot(normal,a.normal),db=Vector2.Dot(normal,b.normal);
                        if(Mathf.Abs(da)<Eps||Mathf.Abs(db)<Eps)continue;
                        var x=contact.point-normal*(a.Distance(contact.point)/da);
                        var y=contact.point-normal*(b.Distance(contact.point)/db);
                        origin+=(x+y)*.5f;count++;
                    }
                    if(count==0)continue;
                    origin/=count;
                    var cuts=new Dictionary<Growth,(Border seam,Vector2[] poly)>();
                    void Prepare(Growth r){
                        if(ends.ContainsKey(r)||cuts.ContainsKey(r))return;
                        if(Cut(r,origin,normal,out var seam,out var poly)&&Clear(r,poly)){
                            CaptureDomain(r,poly);
                            cuts.Add(r,(seam,poly));
                        }
                    }
                    foreach(var contact in contacts){Prepare(contact.a);Prepare(contact.b);}
                    // Only accept cuts that actually share a segment. Test the
                    // entire batch before committing either side of the median.
                    var joined=new HashSet<Growth>();
                    foreach(var contact in contacts)
                        if(cuts.TryGetValue(contact.a,out var a)&&cuts.TryGetValue(contact.b,out var b)&&
                            (rear?TouchesEdge(a.poly,b.seam):FullSideContact(a.seam,b.seam)&&FullSideContact(b.seam,a.seam))){
                            joined.Add(contact.a);joined.Add(contact.b);
                        }
                    var batch=active.FindAll(r=>joined.Contains(r));
                    bool valid=batch.Count>1;
                    for(int i=0;i<batch.Count&&valid;i++)for(int j=0;j<i;j++)
                        if(Overlaps(cuts[batch[i]].poly,cuts[batch[j]].poly))valid=false;
                    if(!valid)continue;
                    var affected=new HashSet<GardenLot>();
                    foreach(var r in batch){
                        r.lot.pieces.Add(new Piece{run=r,points=cuts[r].poly});
                        affected.Add(r.lot);
                    }
                    foreach(var l in affected){
                        l.perimeter.Clear();
                        if(!Trace(l)||NarrowLand(l)!=null)valid=false;
                    }
                    foreach(var r in batch){
                        if(valid){ends[r]=cuts[r].seam;}
                        else r.lot.pieces.RemoveAll(p=>p.run==r);
                    }
                    if(!valid){
                        foreach(var l in affected){l.perimeter.Clear();if(l.pieces.Count>0)Trace(l);}
                        continue;
                    }
                    sharedLines.Add(cuts[batch[0]].seam);
                }
                // The fixed-line pass sees completed median edges as obstacles.
                // Use the real support line, extended across the full run. If it
                // cannot be reached safely, keep the first-contact parallel stop.
                foreach(var r in active){
                    var l=r.lot;
                    var targets=new List<Border>();
                    float stop=float.PositiveInfinity;
                    void Target(Vector2[] polygon,bool qualifies){
                        if(polygon==null||!HasWidth(polygon))return;
                        if(rear&&Overlaps(r.shape,polygon))
                            foreach(var v in Intersection(r.shape,polygon))stop=Mathf.Min(stop,r.Distance(v));
                        if(!qualifies)return;
                        var support=new List<Vector2>();
                        if(ContactDepth(r,polygon,support)<=Eps)return;
                        for(int i=0;i+1<support.Count;i+=2)
                            if(Vector2.Distance(support[i],support[i+1])>.01f)
                                targets.Add(new Border(support[i+1],support[i]));
                    }
                    foreach(var n in l.neighbours){
                        Target(n.core,true);
                        foreach(var p in n.pieces)Target(p.points,true);
                    }
                    if(roads!=null)foreach(var mask in roads.Obstacles(r.shape))Target(mask,true);
                    foreach(var mask in StaticLand(l,roads,r.shape))Target(mask,false);
                    if(rear&&targets.Count==0&&!ends.ContainsKey(r)){
                        output[l.id].reason+="No rear target. ";continue;
                    }
                    float reach=0;
                    foreach(var edge in targets)reach=Mathf.Max(reach,Mathf.Max(r.Distance(edge.a),r.Distance(edge.b)));
                    if(ends.TryGetValue(r,out var resolved))
                        reach=Mathf.Max(reach,Mathf.Max(r.Distance(resolved.a),r.Distance(resolved.b)));
                    var cells=DiscoverLand(r,Sweep(r,Mathf.Min(reach,r.limit)),r.normal,roads,size,margin);
                    foreach(var n in l.neighbours)foreach(var p in n.pieces)SubtractLand(cells,p.points);
                    domains[r]=cells;
                    if(diagnostics!=null)foreach(var cell in cells)CaptureDomain(r,cell);
                    if(!rear)output[l.id].sides.AddRange(cells);
                    if(ends.ContainsKey(r))continue;
                    if(!rear){
                        ResolveSide(r,float.PositiveInfinity);
                        continue;
                    }
                    float best=float.NegativeInfinity;
                    Border winner=default;List<Vector2[]> chosen=null;
                    foreach(var edge in targets){
                        // ContactDepth clips the contact to the discovery envelope,
                        // but retains the bearing of the original world-space edge.
                        var normal=Normal((edge.b-edge.a).normalized);
                        if(!Cut(r,edge.a,normal,out var seam,out var poly)||!Clear(r,poly))continue;
                        float score=Area2(poly);
                        if(score<=best)continue;
                        best=score;winner=seam;chosen=new List<Vector2[]>{poly};
                    }
                    // Two real opposing edges can end at different stations on
                    // a completed median. Bridge their genuine junction along
                    // that same line, with no independently accepted sub-run.
                    if(rear&&targets.Count>1)foreach(var join in sharedLines){
                        if(!l.neighbours.Contains(join.run.lot))continue;
                        var axis=r.Axis;
                        float width=Vector2.Distance(r.a,r.b);
                        float Station(Vector2 v)=>Vector2.Dot(v-r.a,axis);
                        bool Junction(Border edge,out Vector2 point){
                            var d=edge.b-edge.a;var e=join.b-join.a;
                            float cross=Cross2(d,e);
                            point=default;
                            if(Mathf.Abs(cross)<Eps)return false;
                            point=edge.a+d*(Cross2(join.a-edge.a,e)/cross);
                            return Mathf.Min(Vector2.Distance(point,edge.a),Vector2.Distance(point,edge.b))<=cfg.snap+.01f&&
                                Station(point)>Eps&&Station(point)<width-Eps&&
                                r.Distance(point)>Eps&&r.Distance(point)<=r.limit+Eps;
                        }
                        foreach(var firstEdge in targets)foreach(var lastEdge in targets){
                            if(!Junction(firstEdge,out var u)||!Junction(lastEdge,out var v)||
                                Station(v)-Station(u)<=.01f)continue;
                            Vector2 End(Vector2 p,Border edge){
                                var n=Normal((edge.b-edge.a).normalized);
                                return p+r.normal*(Vector2.Dot(edge.a-p,n)/Vector2.Dot(n,r.normal));
                            }
                            var a=End(r.a,firstEdge);var b=End(r.b,lastEdge);
                            if(!(r.Distance(a)>Eps&&r.Distance(b)>Eps&&
                                r.Distance(a)<=r.limit+Eps&&r.Distance(b)<=r.limit+Eps))continue;
                            var outer=new[]{a,u,v,b};
                            var parts=new List<Vector2[]>();
                            float score=0;
                            for(int k=0;k<3;k++){
                                var x=outer[k];var y=outer[k+1];
                                var cell=new[]{r.a+axis*Station(x),x,y,r.a+axis*Station(y)};
                                if(!HasWidth(cell))break;
                                parts.Add(cell);score+=Area2(cell);
                            }
                            if(parts.Count!=3||score<=best||!ClearRun(r,parts))continue;
                            best=score;winner=new Border(a,b,r);chosen=parts;
                        }
                    }
                    if(chosen==null&&stop>Eps&&stop<=r.limit+Eps&&
                        Cut(r,r.a+r.normal*stop,r.normal,out var fallback,out var parallel)&&Clear(r,parallel)){
                        winner=fallback;chosen=new List<Vector2[]>{parallel};
                    }
                    if(chosen!=null)AcceptRun(r,winner,chosen);
                    else output[l.id].reason+=rear?"Rear constrained. ":"Side constrained. ";
                }

                if(!rear){
                    // A later side cut may create a legitimate new target. Retry
                    // only a complete previously rejected run within the gap
                    // area budget. Never append a pocket to accepted ownership.
                    if(cfg.gap>0)foreach(var r in active)
                        if(!ends.ContainsKey(r))ResolveSide(r,cfg.gap);
                    foreach(var r in active){
                        if(!ends.ContainsKey(r))
                            output[r.lot.id].reason+=fullSideTargets.Contains(r)?
                                "Side constrained: full-run target blocked or invalid. ":
                                "Side constrained: no continuous facing target for the full run. ";
                        if(!domains.TryGetValue(r,out var cells))continue;
                        var rest=new List<Vector2[]>(cells);
                        foreach(var piece in r.lot.pieces)SubtractLand(rest,piece.points);
                        foreach(var n in r.lot.neighbours)foreach(var piece in n.pieces)SubtractLand(rest,piece.points);
                        foreach(var p in rest)if(HasWidth(p))output[r.lot.id].gaps.Add(p);
                    }
                }
                foreach(var l in lots){
                    var plot=output[l.id];
                    if(rear)plot.depth=Outline(l);else plot.final=Outline(l);
                }
            }
            if(cfg.infill>0)ReconcileLab(lots,output,roads,size,margin,Mathf.Min(2,Mathf.Max(0,cfg.infill)));
            if(diagnostics!=null)foreach(var lot in lots)foreach(var fill in output[lot.id].fills)
                diagnostics[lot.id].fill.Add(new TownshipPayload.DebugLoop{points=fill});
            resolvedLots=lots;
            return output;
        }

        // Work from a frozen snapshot of the resolved perimeters. Every candidate
        // is a convex strip/wedge bounded by two real, facing owner edges.
        // No rerun of the rear or side searches, no flood into an open-ended sweep.
        static void ReconcileLab(List<GardenLot> lots,List<LabPlot> output,GardenRoads roads,int size,float margin,float width){
            var outlines=new List<Border>[lots.Count];
            var eligible=new List<(Border edge,Border line,Growth run)>[lots.Count];
            var shared=new HashSet<(int,int)>();
            var bounds=new (Vector2 lo,Vector2 hi)[lots.Count];
            bool Near(GardenLot a,GardenLot b){
                var x=bounds[a.id];var y=bounds[b.id];
                return x.lo.x<=y.hi.x+width&&y.lo.x<=x.hi.x+width&&
                    x.lo.y<=y.hi.y+width&&y.lo.y<=x.hi.y+width;
            }
            foreach(var lot in lots){
                var loop=output[lot.id].final;
                var min=loop[0];var max=min;
                foreach(var v in loop){min=Vector2.Min(min,v);max=Vector2.Max(max,v);}
                bounds[lot.id]=(min,max);
                var edges=outlines[lot.id]=new List<Border>(Edges(loop));
                var parts=eligible[lot.id]=new List<(Border,Border,Growth)>();
                foreach(var run in lot.runs){
                    if(run.first<0||run.last<0||run.limit<=Eps||Mathf.Abs(Vector2.Dot(run.Axis,run.normal))>2*Eps)continue;
                    void Include(Border support){
                        var dir=(support.b-support.a).normalized;
                        if(Vector2.Dot(dir,run.Axis)<.5f)return; // never move a fixed connecting return
                        foreach(var edge in edges){
                            var axis=(edge.b-edge.a).normalized;
                            if(Vector2.Dot(axis,dir)<.999f||
                                Mathf.Abs(Cross2(axis,support.a-edge.a))>2*Eps||
                                Mathf.Abs(Cross2(axis,support.b-edge.a))>2*Eps)continue;
                            float lo=Mathf.Max(0,Vector2.Dot(support.a-edge.a,axis));
                            float hi=Mathf.Min(Vector2.Distance(edge.a,edge.b),Vector2.Dot(support.b-edge.a,axis));
                            if(hi-lo>.01f)parts.Add((new Border(edge.a+axis*lo,edge.a+axis*hi),edge,run));
                        }
                    }
                    Include(new Border(run.a,run.b));
                    foreach(var piece in lot.pieces)if(piece.run==run)
                        foreach(var e in Edges(piece.points))Include(e);
                }
            }
            // A shared straight line has priority over a merely long line.
            foreach(var lot in lots)for(int i=0;i<outlines[lot.id].Count;i++){
                var edge=outlines[lot.id][i];
                foreach(var n in lot.neighbours)if(Near(lot,n)&&TouchesEdge(output[n.id].final,edge)){
                    shared.Add((lot.id,i));break;
                }
            }
            bool Immutable(GardenLot lot,Vector2 a,Vector2 b){
                foreach(var part in eligible[lot.id])if(Covers(part.edge,a)&&Covers(part.edge,b))return false;
                return true;
            }
            bool Established(GardenLot lot,Border edge){
                int index=outlines[lot.id].FindIndex(e=>SamePoint(e.a,edge.a)&&SamePoint(e.b,edge.b));
                return shared.Contains((lot.id,index));
            }
            string Id(GardenLot lot)=>$"R{output[lot.id].row}/P{lot.member}";
            var candidates=new List<(GardenLot owner,GardenLot target,Growth run,Border source,Border contact,Vector2[] points,int priority,float bearing)>();
            foreach(var lot in lots)foreach(var part in eligible[lot.id]){
                var source=part.edge;
                var axis=(source.b-source.a).normalized;var outward=-Normal(axis);
                float length=Vector2.Distance(source.a,source.b);
                foreach(var other in lot.neighbours){
                    if(other==lot||!Near(lot,other))continue;
                    foreach(var target in outlines[other.id]){
                        var tangent=(target.b-target.a).normalized;
                        if(Vector2.Dot(axis,tangent)>-.9f)continue;
                        float ta=Vector2.Dot(target.a-source.a,axis),tb=Vector2.Dot(target.b-source.a,axis);
                        float lo=Mathf.Max(0,Mathf.Min(ta,tb)),hi=Mathf.Min(length,Mathf.Max(ta,tb));
                        if(hi-lo<=.01f)continue;
                        Vector2 OnSource(float station)=>source.a+axis*station;
                        Vector2 OnTarget(float station)=>target.a+(target.b-target.a)*((station-ta)/(tb-ta));
                        float Distance(float station)=>Vector2.Dot(OnTarget(station)-OnSource(station),outward);
                        float da=Distance(lo),db=Distance(hi);
                        // Clip at the exact line crossing, never at an arbitrary
                        // width threshold (which would annex a slice of open land).
                        if(Mathf.Max(da,db)<=.005f)continue;
                        if(da<0){lo+=(hi-lo)*(-da/(db-da));da=0;}
                        if(db<0){hi=lo+(hi-lo)*(da/(da-db));db=0;}
                        float gap=Mathf.Max(da,db);
                        if(gap>width+Eps||hi-lo<Mathf.Max(.05f,gap))continue;
                        var a=OnSource(lo);var b=OnSource(hi);
                        var x=OnTarget(lo);var y=OnTarget(hi);
                        // Preserve real junctions when an opposing endpoint lies
                        // on the continuation of an existing adjoining edge.
                        void Anchor(ref Vector2 from,ref Vector2 to,Vector2 corner){
                            if(Vector2.Distance(from,corner)>.01f)return;
                            foreach(var e in outlines[lot.id]){
                                if(!SamePoint(e.a,corner)&&!SamePoint(e.b,corner))continue;
                                var d=(e.b-e.a).normalized;
                                if(Mathf.Abs(Vector2.Dot(axis,d))>.5f)continue;
                                float cross=Cross2(d,tangent);
                                if(Mathf.Abs(cross)<Eps)continue;
                                var join=corner+d*(Cross2(target.a-corner,tangent)/cross);
                                float depth=Vector2.Dot(join-corner,outward);
                                if(depth<-Eps||depth>width+Eps||!Covers(target,join))continue;
                                from=corner;to=join;return;
                            }
                        }
                        Anchor(ref a,ref x,source.a);Anchor(ref b,ref y,source.b);
                        if(SamePoint(a,x))x=a;if(SamePoint(b,y))y=b;
                        if(Mathf.Max(Vector2.Dot(x-a,outward),Vector2.Dot(y-b,outward))>width+Eps)continue;
                        if(!Covers(source,a)||!Covers(source,b))continue;
                        if(!Covers(target,x)||!Covers(target,y))continue;
                        if(Mathf.Max(part.run.Distance(x),part.run.Distance(y))>part.run.limit+Eps)continue;
                        var poly=Hull(new List<Vector2>{a,b,x,y});
                        if(!HasWidth(poly))continue;
                        bool fixedTarget=Immutable(other,x,y);
                        bool sharedTarget=Established(other,target),sharedSource=Established(lot,part.line);
                        float tl=Vector2.Distance(target.a,target.b),sl=Vector2.Distance(part.line.a,part.line.b);
                        // When both can move, protect the fixed/shared/longest
                        // bearing; stable spatial order breaks otherwise equal ties.
                        if(!fixedTarget&&(sharedSource&&!sharedTarget||
                            sharedSource==sharedTarget&&(tl<sl-Eps||Mathf.Abs(tl-sl)<=Eps&&other.id>lot.id)))continue;
                        // Only full exposed contact segments qualify. The portion
                        // outside the other owner's actual edge never enters poly.
                        if(!TouchesEdge(poly,new Border(x,y))||!TouchesEdge(poly,new Border(a,b)))continue;
                        candidates.Add((lot,other,part.run,new Border(a,b),new Border(x,y),poly,
                            fixedTarget?2:sharedTarget?1:0,tl));
                    }
                }
            }
            candidates.Sort((a,b)=>{
                int c=b.priority.CompareTo(a.priority);
                if(c==0)c=b.bearing.CompareTo(a.bearing);
                if(c==0)c=a.owner.id.CompareTo(b.owner.id);
                if(c==0)c=a.target.id.CompareTo(b.target.id);
                return c;
            });
            foreach(var c in candidates){
                var l=c.owner;var plot=output[l.id];var poly=c.points;
                // The overlay contains only the two-sided candidate, even if a
                // protected mask or a previously accepted pocket later rejects it.
                plot.fills.Add(poly);
                bool clear=!Overlaps(poly,l.core)&&!l.pieces.Exists(p=>Overlaps(poly,p.points));
                foreach(var v in poly)if(v.x<margin||v.y<margin||v.x>size-margin||v.y>size-margin)clear=false;
                foreach(var mask in StaticLand(l,roads,poly))if(Overlaps(poly,mask))clear=false;
                foreach(var n in l.neighbours)if(n.pieces.Exists(p=>Overlaps(poly,p.points)))clear=false;
                // Verify both contact lines still exist after earlier local fills.
                if(!TouchesEdge(plot.final,c.source)||!TouchesEdge(output[c.target.id].final,c.contact))clear=false;
                if(!clear){
                    plot.fillNotes.Add($"{Id(l)} infill against {Id(c.target)} rejected: protected or claimed land.");
                    plot.reason+=$"Infill to {Id(c.target)} constrained by protected/claimed land. ";continue;
                }
                l.pieces.Add(new Piece{run=c.run,points=poly});l.perimeter.Clear();
                if(!Trace(l)||NarrowLand(l)!=null){
                    l.pieces.RemoveAt(l.pieces.Count-1);l.perimeter.Clear();
                    if(l.pieces.Count>0)Trace(l);
                    plot.fillNotes.Add($"{Id(l)} infill against {Id(c.target)} rejected: invalid or narrow shape.");
                    plot.reason+=$"Infill to {Id(c.target)} constrained by shape. ";continue;
                }
                plot.final=LandCorners(l.perimeter).ToArray();
                plot.fillNotes.Add($"{Id(l)} owns infill against {Id(c.target)}.");
                plot.reason+=$"Infill owned by {Id(l)} meets {Id(c.target)}. ";
                // Magenta remains the unclaimed portion of the original side
                // diagnostic; red retains the complete pre-decision candidate.
                SubtractLand(plot.gaps,poly);
                foreach(var n in l.neighbours)SubtractLand(output[n.id].gaps,poly);
            }
        }
    }
}
