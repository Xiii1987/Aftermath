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
            public float rear=10,side=15,alignment=10,strength=1,snap=.5f,gap=2;
        }
        internal sealed class LabPlot
        {
            public int row,member,group,homes;
            public float weight;
            public Vector2[] original,depth,final;
            public readonly List<Vector2[]> sides=new List<Vector2[]>(),gaps=new List<Vector2[]>();
            public readonly List<(Vector2 a,Vector2 b,FenceGroup group)> fences=new List<(Vector2,Vector2,FenceGroup)>();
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
                    foreach(var r in matches)lot.runs.Remove(r);
                    plot.reason+=$"{group} group constrained (fixed, split or incompatible). ";
                }
            }
        }
        // All mutations are confined to scratch lots. No Row output, posts or rendering.
        internal static List<LabPlot> PreviewBoundaries(IList<Row> rows,GardenRoads roads,int size,float margin,LabSettings cfg)
        {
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
                var proposals=new Dictionary<Growth,List<Border>>();
                var domains=new Dictionary<Growth,List<Vector2[]>>();
                foreach(var r in active){
                    var list=proposals[r]=new List<Border>();
                    var lot=r.lot;
                    var supports=new List<Vector2>();
                    float reach=0;
                    void Target(Vector2[] p){
                        supports.Clear();
                        float d=ContactDepth(r,p,supports);
                        if(d<=Eps)return;
                        reach=Mathf.Max(reach,d);
                        for(int k=0;k+1<supports.Count;k+=2)
                            if(Vector2.Distance(supports[k],supports[k+1])>.01f)
                                list.Add(new Border(supports[k+1],supports[k]));
                    }
                    foreach(var other in lot.neighbours){
                        Target(other.core);
                        foreach(var piece in other.pieces)Target(piece.points);
                    }
                    if(roads!=null)foreach(var mask in roads.Obstacles(r.shape))Target(mask);
                    // Offer one common bearing for each opposing group. Both
                    // parties compute the same plane from frozen group data.
                    foreach(var other in lot.neighbours)foreach(var q in other.runs){
                        if(q.shape==null||Rear(q)!=rear||!Eligible(q)||Vector2.Dot(r.normal,q.normal)>-.5f||
                            !(Overlaps(r.shape,q.shape)||LandTouches(r.shape,q.shape)))continue;
                        var a=rear?groups[Root(lot.id)]:null;var b=rear?groups[Root(other.id)]:null;
                        Vector2 Centre(List<GardenLot> g,Growth run){
                            if(g==null)return (run.a+run.b)*.5f;
                            var sum=Vector2.zero;foreach(var home in g)sum+=(home.core[2]+home.core[3])*.5f;
                            return sum/g.Count;
                        }
                        var na=rear?normals[Root(lot.id)]:r.normal;var nb=rear?normals[Root(other.id)]:q.normal;
                        float wa=rear?output[lot.id].weight:1,wb=rear?output[other.id].weight:1;
                        var normal=(na*wa-nb*wb).normalized;
                        var origin=(Centre(a,r)+Centre(b,q))*.5f;
                        float divisor=Vector2.Dot(normal,r.normal);
                        if(divisor<Eps)continue;
                        Vector2 Project(Vector2 p)=>p+r.normal*(Vector2.Dot(origin-p,normal)/divisor);
                        var seam=new Border(Project(r.a),Project(r.b),q);
                        if(Mathf.Max(r.Distance(seam.a),r.Distance(seam.b))<=Eps)continue;
                        list.Add(seam);reach=r.limit;
                    }
                    if(reach<=Eps){output[lot.id].reason+=rear?"No rear target. ":"No side target. ";continue;}
                    var cells=DiscoverLand(r,Sweep(r,Mathf.Min(reach,r.limit)),r.normal,roads,size,margin);
                    foreach(var n in lot.neighbours)foreach(var p in n.pieces)SubtractLand(cells,p.points);
                    domains[r]=cells;
                    if(!rear)output[lot.id].sides.AddRange(cells);
                }
                // Stable spatial tie-breaks. Group weight is only a preference
                // between feasible contacts, never an override of a mask.
                active.Sort((a,b)=>{
                    int c=rear?output[b.lot.id].weight.CompareTo(output[a.lot.id].weight):0;
                    if(c==0)c=CompareLot(a.lot,b.lot);
                    return c!=0?c:ComparePoint(a.a,b.a);
                });
                foreach(var r in active){
                    if(!domains.TryGetValue(r,out var cells))continue;
                    var l=r.lot;var list=proposals[r];
                    foreach(var other in l.neighbours)foreach(var p in other.pieces)
                        foreach(var e in Edges(p.points))if(Vector2.Dot(e.b-e.a,r.Axis)<-Eps)
                            list.Add(new Border(e.b,e.a));
                    float best=float.NegativeInfinity;
                    Border winner=default;Vector2[] chosen=null;
                    void Offer(Vector2 a,Vector2 b,bool shared){
                        float da=r.Distance(a),db=r.Distance(b);
                        if(Mathf.Min(da,db)<-Eps||Mathf.Max(da,db)>r.limit+Eps||
                            Vector2.Dot(b-a,r.Axis)<.01f)return;
                        var poly=Hull(new List<Vector2>{r.a,a,b,r.b});
                        if(!HasWidth(poly)||Overlaps(poly,l.core)||l.pieces.Exists(p=>Overlaps(poly,p.points)))return;
                        foreach(var v in poly)if(v.x<margin||v.y<margin||v.x>size-margin||v.y>size-margin)return;
                        foreach(var mask in StaticLand(l,roads,poly))if(Overlaps(poly,mask))return;
                        foreach(var n in l.neighbours)if(n.pieces.Exists(p=>Overlaps(poly,p.points)))return;
                        float score=(shared?10000:0)+Area2(poly)*.5f;
                        if(score<=best)return;
                        l.pieces.Add(new Piece{run=r,points=poly});l.perimeter.Clear();
                        bool valid=Trace(l)&&NarrowLand(l)==null;
                        l.pieces.RemoveAt(l.pieces.Count-1);l.perimeter.Clear();
                        if(!valid)return;
                        best=score;chosen=poly;winner=new Border(a,b);
                    }
                    bool grouped=whole.Contains(r);
                    float stop=float.PositiveInfinity;
                    void Limit(Vector2[] mask){
                        if(!Overlaps(r.shape,mask))return;
                        foreach(var p in Intersection(r.shape,mask))stop=Mathf.Min(stop,r.Distance(p));
                    }
                    if(grouped){
                        foreach(var mask in StaticLand(l,roads,r.shape))Limit(mask);
                        foreach(var n in l.neighbours)foreach(var piece in n.pieces)Limit(piece.points);
                    }
                    foreach(var edge in list){
                        var d=edge.b-edge.a;float width=Vector2.Dot(d,r.Axis);
                        if(width<Eps)continue;
                        float u=Vector2.Dot(r.a-edge.a,r.Axis)/width,v=Vector2.Dot(r.b-edge.a,r.Axis)/width;
                        if(v<=0||u>=1)continue;
                        var x=edge.a+d*Mathf.Clamp01(u);var y=edge.a+d*Mathf.Clamp01(v);
                        if(r.Distance(x)<-Eps||r.Distance(y)<-Eps)continue;
                        if(grouped){
                            // A short contact limits the entire parallel translation.
                            float depth=Mathf.Min(r.Distance(x),r.Distance(y));
                            if(depth<=r.limit+Eps)stop=Mathf.Min(stop,depth);
                            continue;
                        }
                        if(u*d.magnitude>=-cfg.snap&&(v-1)*d.magnitude<=cfg.snap)
                            Offer(edge.a+d*u,edge.a+d*v,edge.run!=null);
                        if(width>=(r.b-r.a).magnitude*.4f)Offer(x,y,edge.run!=null);
                    }
                    if(grouped&&stop>Eps&&stop<=r.limit+Eps)
                        Offer(r.a+r.normal*stop,r.b+r.normal*stop,false);
                    // A pavement may already cover the end of the base.
                    // Keep that protected interval authored and use one
                    // connected convex contact for the remaining frontage.
                    if(!grouped&&chosen==null){
                        var points=new List<Vector2>();
                        foreach(var cell in cells)points.AddRange(cell);
                        if(points.Count>=3){
                            var clipped=Hull(points);
                            // Intersect supporting half-planes at real junctions.
                            // Keep the convex side containing the longest base.
                            void Trim(Vector2[] obstacle){
                                if(!HasWidth(clipped)||!Overlaps(clipped,obstacle))return;
                                Vector2[] keep=Array.Empty<Vector2>();float area=0;
                                foreach(var edge in Edges(obstacle)){
                                    var candidate=ClipLand(clipped,edge.a,-Normal((edge.b-edge.a).normalized));
                                    if(!HasWidth(candidate)||!TouchesEdge(candidate,new Border(r.a,r.b)))continue;
                                    if(Area2(candidate)>area){area=Area2(candidate);keep=candidate;}
                                }
                                clipped=keep;
                            }
                            foreach(var mask in StaticLand(l,roads,r.shape))Trim(mask);
                            foreach(var n in l.neighbours)foreach(var piece in n.pieces)Trim(piece.points);
                            if(HasWidth(clipped))clipped=LandCorners(new List<Border>(Edges(clipped))).ToArray();
                            float baseWidth=0;
                            foreach(var edge in Edges(clipped))
                                if(Mathf.Abs(r.Distance(edge.a))<.002f&&Mathf.Abs(r.Distance(edge.b))<.002f)
                                    baseWidth=Mathf.Max(baseWidth,Vector2.Distance(edge.a,edge.b));
                            bool contact=false;
                            foreach(var mask in StaticLand(l,roads,r.shape))
                                if(LandTouches(clipped,mask))contact=true;
                            foreach(var n in l.neighbours)foreach(var piece in n.pieces)
                                if(LandTouches(clipped,piece.points))contact=true;
                            if(baseWidth>(r.b-r.a).magnitude*.5f&&contact&&clipped.Length<=6&&HasWidth(clipped)){
                                bool clear=!Overlaps(clipped,l.core)&&!l.pieces.Exists(p=>Overlaps(clipped,p.points));
                                foreach(var mask in StaticLand(l,roads,clipped))if(Overlaps(clipped,mask))clear=false;
                                foreach(var n in l.neighbours)if(n.pieces.Exists(p=>Overlaps(clipped,p.points)))clear=false;
                                if(clear){
                                    l.pieces.Add(new Piece{run=r,points=clipped});l.perimeter.Clear();
                                    if(Trace(l)&&NarrowLand(l)==null){
                                        chosen=clipped;winner=new Border(r.a,r.b);
                                        foreach(var p in clipped){
                                            if(Mathf.Abs(Vector2.Dot(p-r.a,r.Axis))<.002f&&r.Distance(p)>r.Distance(winner.a))winner.a=p;
                                            if(Mathf.Abs(Vector2.Dot(p-r.b,r.Axis))<.002f&&r.Distance(p)>r.Distance(winner.b))winner.b=p;
                                        }
                                    }
                                    l.pieces.RemoveAt(l.pieces.Count-1);
                                }
                            }
                        }
                    }
                    l.perimeter.Clear();
                    if(chosen!=null){
                        l.pieces.Add(new Piece{run=r,points=chosen});ends[r]=winner;
                    }else output[l.id].reason+=rear?"Rear constrained. ":"Side constrained. ";
                    if(l.pieces.Count>0)Trace(l);
                }

                if(!rear)foreach(var r in active){
                    if(!domains.TryGetValue(r,out var cells))continue;
                    var rest=new List<Vector2[]>(cells);
                    foreach(var piece in r.lot.pieces)SubtractLand(rest,piece.points);
                    foreach(var n in r.lot.neighbours)foreach(var piece in n.pieces)SubtractLand(rest,piece.points);
                    var l=r.lot;
                    var owned=l.pieces.Find(piece=>piece.run==r);
                    foreach(var p in rest){
                        if(!HasWidth(p))continue;
                        bool joined=false;
                        if(!whole.Contains(r)&&owned!=null&&Area2(p)<=2*cfg.gap&&LandTouches(owned.points,p)){
                            var points=new List<Vector2>(owned.points);points.AddRange(p);
                            var hull=Hull(points);
                            // Only merge a convex pocket with a common edge.
                            // The hull may not bridge any unexamined space.
                            if(hull.Length<=4&&Mathf.Abs(Area2(hull)-Area2(owned.points)-Area2(p))<.001f){
                                bool clear=!Overlaps(hull,l.core)&&!l.pieces.Exists(q=>q!=owned&&Overlaps(hull,q.points));
                                foreach(var mask in StaticLand(l,roads,hull))if(Overlaps(hull,mask))clear=false;
                                foreach(var n in l.neighbours)if(n.pieces.Exists(q=>Overlaps(hull,q.points)))clear=false;
                                if(clear){
                                    var old=owned.points;owned.points=hull;l.perimeter.Clear();
                                    joined=Trace(l)&&NarrowLand(l)==null;
                                    if(!joined){owned.points=old;l.perimeter.Clear();Trace(l);}
                                }
                            }
                        }
                        if(!joined)output[l.id].gaps.Add(p);
                    }
                }
                foreach(var l in lots){
                    var plot=output[l.id];
                    if(rear)plot.depth=Outline(l);else plot.final=Outline(l);
                }
            }
            return output;
        }
    }
}
