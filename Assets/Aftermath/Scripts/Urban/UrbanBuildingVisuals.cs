using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Aftermath.Buildings;
using Aftermath.BuildingWorkshop;
using Object=UnityEngine.Object;

namespace Aftermath.Prototype
{
    // Building visuals and shared boundary planning. The plot packer and Town remain authoritative for gameplay.
    public sealed class UrbanBuildingVisuals
    {
        readonly bool[] spawned;
        readonly System.Func<GameObject,Transform,GameObject> rent;
        System.Action<Renderer> boundaryRenderer;
        System.Action<TownshipPayload.BoundaryPart> captureBoundary;
        static readonly Unity.Profiling.ProfilerMarker GroupMarker=new Unity.Profiling.ProfilerMarker("Township.Activation.BoundaryGroup");
        static readonly Unity.Profiling.ProfilerMarker PartMarker=new Unity.Profiling.ProfilerMarker("Township.Activation.BoundaryPart");
        GameObject SpawnModel(GameObject prefab,Transform parent)=>
            rent==null?Object.Instantiate(prefab,parent,false):rent(prefab,parent);
        readonly List<GameObject> roofs=new List<GameObject>();
        readonly Dictionary<BuildingTemplate,Mesh> roofMeshes=new Dictionary<BuildingTemplate,Mesh>();
        readonly Dictionary<BuildingTemplate,Mesh> propMeshes=new Dictionary<BuildingTemplate,Mesh>();
        readonly List<Object> owned;
        readonly GameObject root;
        readonly HashSet<(Vector2Int,Vector2Int)> sharedWalls=new HashSet<(Vector2Int,Vector2Int)>();
        readonly Dictionary<int,WorkshopBuilding> boundaryBuildings=new Dictionary<int,WorkshopBuilding>();
        // One unit edge is the authoritative record for both navigation and visuals.
        public sealed class BoundaryEdge{
            public UrbanPlot plot;
            public BuildingBoundary source;
            public Vector2Int a,b;
            public TownshipPayload.GardenLine? resolved;
        }
        public static Dictionary<(Vector2Int,Vector2Int),BoundaryEdge> PlanBoundaries(UrbanChunk chunk)=>PlanBoundaries(chunk.plots);
        static Dictionary<(Vector2Int,Vector2Int),BoundaryEdge> PlanBoundaries(IReadOnlyList<UrbanPlot> plots){
            var result=new Dictionary<(Vector2Int,Vector2Int),BoundaryEdge>();
            foreach(var plot in plots){
                var t=plot.template;if(t==null||t.boundaries==null)continue;
                bool sideways=t.frontage==Frontage.East||t.frontage==Frontage.West;
                int w=sideways?t.height:t.width,h=sideways?t.width:t.height;
                int finalWidth=Mathf.Max(w,plot.width),finalDepth=Mathf.Max(h,plot.depth);
                Vector2Int Normal(Vector2Int p){
                    Vector2Int q;
                    switch(t.frontage){
                        case Frontage.East:q=new Vector2Int(p.y,t.width-p.x);break;
                        case Frontage.North:q=new Vector2Int(t.width-p.x,t.height-p.y);break;
                        case Frontage.West:q=new Vector2Int(t.height-p.y,p.x);break;
                        default:q=p;break;
                    }
                    if(plot.mirrored)q.x=w-q.x;
                    return q;
                }
                Vector2Int World(Vector2Int p){
                    var corner=(Vector2)plot.front+Vector2.one*.5f-((Vector2)plot.right+(Vector2)plot.away)*.5f;
                    return Vector2Int.RoundToInt(corner)+plot.right*p.x+plot.away*p.y;
                }
                foreach(var item in t.boundaries){
                    if(item==null||item.kind==BoundaryKind.Bollard||!item.Model)continue;
                    var a=Normal(item.Start);var b=Normal(item.End);
                    bool vertical=a.x==b.x;
                    bool perimeter=vertical?(a.x==0||a.x==w):(a.y==0||a.y==h);
                    // Move only authored perimeter runs. Internal fences and access
                    // points remain at their original positions relative to the house.
                    if(perimeter){
                        if(vertical&&a.x==w){a.x=b.x=finalWidth;}
                        if(!vertical&&a.y==h){a.y=b.y=finalDepth;}
                    }
                    void Claim(Vector2Int from,Vector2Int to){
                        var start=World(from);var end=World(to);var key=EdgeKey(start,end);
                        var edge=new BoundaryEdge{plot=plot,source=item,a=start,b=end};
                        if(!result.TryGetValue(key,out var existing)||
                            (item.kind==BoundaryKind.Gate&&existing.source.kind!=BoundaryKind.Gate)||
                            (item.kind==BoundaryKind.Gate&&existing.source.kind==BoundaryKind.Gate&&item.open&&!existing.source.open)||
                            (item.kind==existing.source.kind&&(item.kind!=BoundaryKind.Gate||item.open==existing.source.open)&&plot.id<existing.plot.id))
                            result[key]=edge;
                    }
                    var dir=new Vector2Int(System.Math.Sign(b.x-a.x),System.Math.Sign(b.y-a.y));
                    for(var q=a;q!=b;q+=dir)Claim(q,q+dir);
                    // Extend terminal fence panels, not gates, to the new plot
                    // corners. A deliberately open boundary stays open.
                    if(perimeter&&item.kind==BoundaryKind.Fence){
                        if(vertical&&Mathf.Max(a.y,b.y)==h)
                            for(int i=h;i<finalDepth;i++){
                                var low=new Vector2Int(a.x,i);var high=low+Vector2Int.up;
                                if(dir.y>0)Claim(low,high);else Claim(high,low);
                            }
                        if(!vertical&&Mathf.Max(a.x,b.x)==w)
                            for(int i=w;i<finalWidth;i++){
                                var low=new Vector2Int(i,a.y);var high=low+Vector2Int.right;
                                if(dir.x>0)Claim(low,high);else Claim(high,low);
                            }
                    }
                }
            }
            return result;
        }
        internal static void ResolveBoundaries(UrbanChunk chunk){
            System.Array.Clear(chunk.boundaryEdges,0,chunk.boundaryEdges.Length);
            foreach(var entry in PlanBoundaries(chunk)){
                var edge=entry.Value;if(!edge.source.Blocks)continue;
                var cell=entry.Key.Item1;
                var other=cell-(entry.Key.Item2.x==cell.x?Vector2Int.right:Vector2Int.up);
                BoundaryTraversal.Block(chunk.boundaryEdges,UrbanChunk.Size,UrbanChunk.Size,cell,other);
            }
        }
        static (Vector2Int,Vector2Int) EdgeKey(Vector2Int a,Vector2Int b)=>a.x<b.x||a.x==b.x&&a.y<b.y?(a,b):(b,a);
        static Vector2Int Vertex(Vector2Int p,Vector3 position,Quaternion rotation,Vector3 scale){
            var v=position+rotation*Vector3.Scale(new Vector3(p.x,p.y,0),scale);
            return new Vector2Int(Mathf.RoundToInt(v.x),Mathf.RoundToInt(v.y));
        }
        static void VisitWallEdges(UrbanChunk chunk,System.Action<Vector2Int,Vector2Int,WorkshopWall> visit){
            // No extra wall scan for legacy worlds without authored fences.
            if(!chunk.plots.Exists(p=>p.template!=null&&p.template.boundaries!=null&&p.template.boundaries.Count>0))return;
            foreach(var plot in chunk.plots){
                var t=plot.template;if(!ValidPrefab(t))continue;
                var meta=t.visualPrefab.GetComponent<WorkshopBuilding>();
                if(meta.storeys==null||meta.storeys.Length==0||meta.storeys[0]?.walls==null)continue;
                Pose(plot,t,out var pos,out var rot,out var scale);
                foreach(var wall in meta.storeys[0].walls){
                    if(wall==null)continue;
                    var a=new Vector2Int(wall.x,wall.y);var b=a+(wall.vertical?Vector2Int.up:Vector2Int.right);
                    visit(Vertex(a,pos,rot,scale),Vertex(b,pos,rot,scale),wall);
                }
            }
        }
        void CollectWallEdges(UrbanChunk chunk)=>VisitWallEdges(chunk,(a,b,wall)=>sharedWalls.Add(EdgeKey(a,b)));
        // The generated navigation must not retain a hidden fence across a door.
        // Solid walls keep their existing logical barrier even when the visual
        // fence is redundant.
        internal static void ReconcileDoorBoundaries(UrbanChunk chunk){
            VisitWallEdges(chunk,(a,b,wall)=>{
                if(wall.kind!=WallKind.Door&&!wall.hasShop)return;
                var key=EdgeKey(a,b);
                var cell=key.Item1;
                var other=cell-(key.Item2.x==cell.x?Vector2Int.right:Vector2Int.up);
                if((UrbanChunk.In(cell)&&chunk.navigation[UrbanChunk.I(cell)]==Tile.Door)||
                   (UrbanChunk.In(other)&&chunk.navigation[UrbanChunk.I(other)]==Tile.Door))
                    BoundaryTraversal.Clear(chunk.boundaryEdges,UrbanChunk.Size,UrbanChunk.Size,cell,other);
            });
        }
        void HideBakedBoundaries(WorkshopBuilding meta){
            if(meta.boundaryVisuals==null)return;
            foreach(var part in meta.boundaryVisuals)
                if(part.visual&&!part.bollard)part.visual.SetActive(false);
        }
        IEnumerable BuildSharedBoundaries(IReadOnlyList<UrbanPlot> plots,float garden,Vector2[] sharedRear,float rearLink,Vector2 rearFit,Vector2 linkDirection,TownshipPayload.SideJoin[] sideJoins,TownshipPayload.Garden[] gardens,
            bool incremental,System.Func<GameObject,Transform,GameObject> boundaryRent){
            var plan=PlanBoundaries(plots);
            var edges=new List<BoundaryEdge>();
            foreach(var pair in plan)
                if(!sharedWalls.Contains(pair.Key)&&boundaryBuildings.ContainsKey(pair.Value.plot.id))edges.Add(pair.Value);
            int linkStart=0;
            if(rearLink>0 && plots.Count>0){
                var last=plots[plots.Count-1];
                linkStart=last.front.x+last.width;
                var corner=new Vector2Int(linkStart,last.front.y+last.depth);
                if(plan.TryGetValue(EdgeKey(corner-Vector2Int.right,corner),out var terminal)){
                    for(int k=0;k<Mathf.CeilToInt(rearLink);k++)
                        edges.Add(new BoundaryEdge{plot=last,source=terminal.source,
                            a=corner+Vector2Int.right*k,b=corner+Vector2Int.right*(k+1)});
                }
            }
            // Order along the oriented source direction so adjacent units can
            // become a true two-metre panel when that artwork exists.
            edges.Sort((a,b)=>{
                int cmp=a.plot.id.CompareTo(b.plot.id);if(cmp!=0)return cmp;
                var ad=a.b-a.a;var bd=b.b-b.a;
                cmp=ad.x.CompareTo(bd.x);if(cmp!=0)return cmp;
                cmp=ad.y.CompareTo(bd.y);if(cmp!=0)return cmp;
                int lineA=ad.x!=0?a.a.y:a.a.x,lineB=bd.x!=0?b.a.y:b.a.x;
                cmp=lineA.CompareTo(lineB);if(cmp!=0)return cmp;
                return (a.a.x*ad.x+a.a.y*ad.y).CompareTo(b.a.x*bd.x+b.a.y*bd.y);
            });
            if(gardens!=null)foreach(var gardenPlan in gardens){
                var plot=plots[gardenPlan.member];
                edges.RemoveAll(e=>e.plot==plot&&e.source.kind==BoundaryKind.Fence&&
                    gardenPlan.Removes(((Vector2)e.a+(Vector2)e.b)*.5f-(Vector2)plot.front));
                if(!boundaryBuildings.ContainsKey(plot.id))continue;
                foreach(var line in gardenPlan.lines){
                    var items=plot.template.boundaries;
                    if((uint)line.source>=items.Count||items[line.source]?.kind!=BoundaryKind.Fence)continue;
                    edges.Add(new BoundaryEdge{plot=plot,source=items[line.source],resolved=line});
                }
            }
            var posts=new HashSet<Vector2Int>();
            // Compute ownership, merges and post deduplication in the original
            // order. Only the materialisation order changes in runtime streaming.
            var queues=new Dictionary<int,Queue<System.Action>>();
            var roundRobin=new Queue<Queue<System.Action>>();
            int batch=0;
            for(int i=0;i<edges.Count;i++){
                var edge=edges[i];var item=edge.source.Copy();int span=1;var finish=edge.b;
                TownshipPayload.SideJoin? joined=null;
                if(!edge.resolved.HasValue&&sideJoins!=null&&item.kind==BoundaryKind.Fence&&edge.a.x==edge.b.x)
                    foreach(var j in sideJoins)
                        if(edge.a.x==j.x&&Mathf.Min(edge.a.y,edge.b.y)>=edge.plot.front.y+j.fromY){joined=j;break;}
                if(joined.HasValue&&Mathf.Min(edge.a.y,edge.b.y)!=edge.plot.front.y+joined.Value.fromY)continue;
                bool clippedRear=sharedRear!=null && sharedRear.Length>0 && edge.a.y==edge.plot.front.y+edge.plot.depth && edge.a.y==edge.b.y;
                int authoredRear=edge.plot.front.y+edge.plot.depth-Mathf.CeilToInt(garden);
                bool extension=garden>0 && edge.a.x==edge.b.x && Mathf.Max(edge.a.y,edge.b.y)>authoredRear;
                if(!edge.resolved.HasValue&&!joined.HasValue&&!clippedRear&&item.kind==BoundaryKind.Fence&&item.style.twoMetrePanel&&i+1<edges.Count){
                    var next=edges[i+1];
                    bool nextExtension=garden>0 && next.a.x==next.b.x && Mathf.Max(next.a.y,next.b.y)>authoredRear;
                    bool linkBreak=rearLink>0 && edge.b.x==linkStart && edge.a.x!=edge.b.x;
                    bool nextJoined=sideJoins!=null&&next.a.x==next.b.x&&System.Array.Exists(sideJoins,
                        j=>j.x==next.a.x&&Mathf.Min(next.a.y,next.b.y)>=next.plot.front.y+j.fromY);
                    if(!next.resolved.HasValue&&!nextJoined&&!linkBreak&&nextExtension==extension&&next.plot==edge.plot&&next.source.kind==BoundaryKind.Fence&&next.source.style==item.style&&
                        next.source.flipDirection==item.flipDirection&&next.a==edge.b&&next.b-next.a==edge.b-edge.a){
                        span=2;finish=next.b;i++;
                    }
                }
                item.span=span;if(!item.Model)continue;
                var meta=boundaryBuildings[edge.plot.id];var parent=meta.transform;
                int rear=edge.plot.front.y+edge.plot.depth;
                int extra=Mathf.CeilToInt(garden);
                Vector2 from=edge.a,to=finish;
                float Fit(Vector2 point)=>Mathf.Min(point.y,authoredRear+
                    TownshipPayload.GardenAt(garden,rearFit,point.x));
                bool isRear=extra>0 && from.y==rear && to.y==rear && item.kind==BoundaryKind.Fence;
                bool isLink=isRear && rearLink>0 && Mathf.Min(from.x,to.x)>=linkStart;
                if(joined.HasValue||edge.resolved.HasValue){
                    var phase=Vector2.up*edge.plot.front.y;
                    IEnumerable Connector(Vector2 a,Vector2 b,bool postA=true,bool postB=true){
                        float length=Vector2.Distance(a,b);
                        if(length<.001f)yield break;
                        int max=item.style.twoMetrePanel?2:1;
                        int count=Mathf.CeilToInt(length/max);
                        for(int k=0;k<count;k++){
                            float lo=k*max,hi=Mathf.Min(length,lo+max);
                            span=item.span=hi-lo>1.001f&&max==2?2:1;
                            Render(Vector2.Lerp(a,b,lo/length)+phase,Vector2.Lerp(a,b,hi/length)+phase,
                                k>0||postA,k<count-1||postB);
                            if(incremental&&++batch>=16){batch=0;yield return null;}
                        }
                    }
                    if(edge.resolved.HasValue){
                        var line=edge.resolved.Value;
                        var offset=Vector2.right*edge.plot.front.x;
                        int width=item.style.twoMetrePanel?2:1;
                        int pieces=line.Panels(width);
                        for(int k=0;k<pieces;k++){
                            var start=line.Point(k,width)+offset+phase;
                            var end=line.Point(k+1,width)+offset+phase;
                            span=item.span=width==2&&Vector2.Distance(start,end)>1.001f?2:1;
                            Render(start,end,line.Post(k),line.Post(k+1));
                            if(incremental&&++batch>=16){batch=0;yield return null;}
                        }
                        continue;
                    }
                    var j=joined.Value;
                    // Both old sides are absent. End connectors keep their
                    // authored wall/rear anchors, and shared intervals are
                    // built once with the exact same scaled panel routine.
                    foreach(var step in Connector(j.anchor,j.join,true,!j.usesSharedLine))yield return step;
                    foreach(var step in Connector(j.rear,j.target,true,!j.usesSharedLine))yield return step;
                    if(j.usesSharedLine&&j.sharedSpans!=null)foreach(var piece in j.sharedSpans)
                        foreach(var step in Connector(j.OnLine(piece.from),j.OnLine(piece.to),piece.startPost,piece.endPost))yield return step;
                    continue;
                }
                if(isRear&&!isLink){
                    // Split even if both ends of a cut land within one panel.
                    // This retains both exposed pieces and removes the middle.
                    foreach(var piece in TownshipPayload.RearSpans(Mathf.Min(from.x,to.x),Mathf.Max(from.x,to.x),sharedRear)){
                        var start=new Vector2(from.x<to.x?piece.x:piece.y,rear);
                        var end=new Vector2(from.x<to.x?piece.y:piece.x,rear);
                        start.y=Fit(start);end.y=Fit(end);
                        Render(start,end);
                        if(incremental&&++batch>=16){batch=0;yield return null;}
                    }
                    continue;
                }
                if(extra>0){
                    if(isLink){
                        var axis=linkDirection==Vector2.zero?Vector2.right:linkDirection;
                        float height=authoredRear+TownshipPayload.GardenAt(garden,rearFit,linkStart);
                        Vector2 Link(Vector2 v)=>new Vector2(linkStart,height)+axis*Mathf.Clamp(v.x-linkStart,0,rearLink);
                        from=Link(from);to=Link(to);
                    }else{from.y=Fit(from);to.y=Fit(to);}
                }
                Render(from,to);
                if(incremental&&++batch>=16){batch=0;yield return null;}

                void Render(Vector2 a,Vector2 b,bool postA=true,bool postB=true){
                if((b-a).sqrMagnitude<.000001f)return;
                Vector2 Local(Vector2 v){
                    var p=parent.InverseTransformPoint(root.transform.TransformPoint(new Vector3(v.x,v.y,0)));
                    return extra==0&&!joined.HasValue&&!edge.resolved.HasValue?new Vector2(Mathf.Round(p.x),Mathf.Round(p.y)):new Vector2(p.x,p.y);
                }
                var start=Local(a);var end=Local(b);var dir=(end-start).normalized;
                float angle=Mathf.Atan2(dir.y,dir.x)*Mathf.Rad2Deg;
                if(Mathf.Abs(dir.x)<.0001f)angle=90;else if(dir.x<0)angle+=180;
                var basis=Quaternion.AngleAxis(angle,Vector3.forward)*Quaternion.Euler(-90,0,0);
                var rotation=basis;
                if(item.kind==BoundaryKind.Fence&&item.flipDirection)rotation*=Quaternion.AngleAxis(180,Vector3.up);
                if(item.kind==BoundaryKind.Gate&&item.open)rotation*=Quaternion.AngleAxis(item.reverseSwing?90:-90,Vector3.up);
                void Spawn(GameObject model,Vector2 at,Quaternion rot,Vector3 scale,string name){
                    if(captureBoundary!=null){
                        captureBoundary(new TownshipPayload.BoundaryPart{plot=edge.plot.id,prefab=model,a=a,b=b,
                            position=new Vector3(at.x,at.y,WorldPlane.TerrainLocalZ),rotation=rot*Quaternion.Euler(item.style.modelRotationX,0,0),
                            scale=scale,name=name,fence=item.kind==BoundaryKind.Fence,debugFence=item.kind==BoundaryKind.Fence||item.kind==BoundaryKind.Gate});
                        return;
                    }
                    void Materialise(){
                    var go=boundaryRent==null?SpawnModel(model,parent):boundaryRent(model,parent);go.name=name;
                    if(boundaryRenderer!=null&&(item.kind==BoundaryKind.Fence||item.kind==BoundaryKind.Gate))
                        foreach(var renderer in go.GetComponentsInChildren<Renderer>(true))boundaryRenderer(renderer);
                    go.transform.localPosition=new Vector3(at.x,at.y,WorldPlane.TerrainLocalZ);
                    go.transform.localRotation=rot*Quaternion.Euler(item.style.modelRotationX,0,0);
                    go.transform.localScale=scale;
                    foreach(var collider in go.GetComponentsInChildren<Collider>(true))collider.enabled=false;
                    foreach(var collider in go.GetComponentsInChildren<Collider2D>(true))collider.enabled=false;
                    foreach(var body in go.GetComponentsInChildren<Rigidbody>(true)){body.useGravity=false;body.isKinematic=true;}
                    foreach(var body in go.GetComponentsInChildren<Rigidbody2D>(true))body.simulated=false;
                    }
                    if(!incremental){Materialise();return;}
                    if(!queues.TryGetValue(edge.plot.id,out var queue)){
                        queues.Add(edge.plot.id,queue=new Queue<System.Action>());
                        roundRobin.Enqueue(queue);
                    }
                    queue.Enqueue(Materialise);
                }
                var modelScale=item.ModelScale;
                if(item.kind==BoundaryKind.Fence) modelScale.x*=Vector2.Distance(a,b)/span;
                Spawn(item.Model,item.kind==BoundaryKind.Gate?start+dir*item.style.hingeInset:(start+end)*.5f,rotation,modelScale,"Shared "+item.kind);
                if(!item.style.usePosts||!item.style.post)return;
                void Post(Vector2 point,Vector2 at){
                    if(isLink && (point-new Vector2(linkStart,authoredRear+TownshipPayload.GardenAt(garden,rearFit,linkStart))-
                        (linkDirection==Vector2.zero?Vector2.right:linkDirection)*rearLink).sqrMagnitude<.000001f)return;
                    if(!posts.Add(Vector2Int.RoundToInt(point*1000f)))return;
                    // Reuse the exact authored post pose at unchanged wall
                    // ends, otherwise insert a matching post on the new line.
                    if(meta.boundaryVisuals!=null)foreach(var old in meta.boundaryVisuals){
                        if(old.post&&old.visual&&((Vector2)old.a-at).sqrMagnitude<.0001f){
                            var oldPos=old.visual.transform.localPosition;
                            at=new Vector2(oldPos.x,oldPos.y);break;
                        }
                    }
                    Spawn(item.style.post,at,basis,item.style.post.transform.localScale,"Shared fence post");
                }
                if(postA)Post(a,start);if(postB)Post(b,end);
                }
            }
            // A quantum is one actual fence/gate/post instance, not a whole
            // panel. Rotate through every plot without altering deduplication.
            while(roundRobin.Count>0){
                var queue=roundRobin.Dequeue();
                queue.Dequeue()();
                if(queue.Count>0)roundRobin.Enqueue(queue);
                yield return null;
            }
        }
        IEnumerable BuildBakedBoundaries(TownshipPayload.BoundaryPlan plan,
            System.Func<GameObject,Transform,GameObject> boundaryRent,System.Action<GameObject,TownshipPayload.BoundaryGroup> groupPrepared,System.Action boundaryPartPrepared)
        {
            var covered=new HashSet<int>();
            foreach(var group in plan.groups){
                if(group==null||group.parts==null||!boundaryBuildings.TryGetValue(group.plot,out var meta))continue;
                bool multiple=group.sections!=null&&group.sections.Count>0;
                bool valid=multiple;
                if(multiple)foreach(var section in group.sections)
                    if(section==null||!section.mesh||!section.source||!section.material){valid=false;break;}
                if(!multiple)valid=group.mesh&&group.source;
                if(!valid)continue; // all-or-nothing: never hide a part with an incomplete group
                var go=new GameObject("Shared fence run");go.transform.SetParent(meta.transform,false);go.SetActive(false);
                if(multiple){
                    foreach(var section in group.sections){
                        using(GroupMarker.Auto()){
                            var node=go;
                            if(group.sections.Count>1){node=new GameObject("Fence material");node.transform.SetParent(go.transform,false);}
                            CreateBoundaryRenderer(node,section.mesh,section.source,section.material);
                        }
                        yield return null;
                    }
                }else{
                    using(GroupMarker.Auto())CreateBoundaryRenderer(go,group.mesh,group.source,group.source.sharedMaterial);
                }
                groupPrepared?.Invoke(go,group);go.SetActive(true);
                foreach(var id in group.parts)covered.Add(id);
                yield return null;
            }
            for(int i=0;i<plan.parts.Count;i++){
                if(covered.Contains(i))continue;
                var part=plan.parts[i];
                if(!part.prefab||!boundaryBuildings.TryGetValue(part.plot,out var meta))continue;
                using(PartMarker.Auto()){
                    var go=boundaryRent==null?SpawnModel(part.prefab,meta.transform):boundaryRent(part.prefab,meta.transform);
                    boundaryPartPrepared?.Invoke();
                    go.name=part.name;go.transform.localPosition=part.position;
                    go.transform.localRotation=part.rotation;go.transform.localScale=part.scale;
                    if(part.debugFence)foreach(var r in go.GetComponentsInChildren<Renderer>(true))boundaryRenderer?.Invoke(r);
                    foreach(var c in go.GetComponentsInChildren<Collider>(true))c.enabled=false;
                    foreach(var c in go.GetComponentsInChildren<Collider2D>(true))c.enabled=false;
                    foreach(var body in go.GetComponentsInChildren<Rigidbody>(true)){body.useGravity=false;body.isKinematic=true;}
                    foreach(var body in go.GetComponentsInChildren<Rigidbody2D>(true))body.simulated=false;
                }
                yield return null;
            }
        }

        void CreateBoundaryRenderer(GameObject go,Mesh mesh,MeshRenderer source,Material material)
        {
            go.layer=source.gameObject.layer;go.AddComponent<MeshFilter>().sharedMesh=mesh;
            var r=go.AddComponent<MeshRenderer>();
            r.sharedMaterial=material;r.shadowCastingMode=source.shadowCastingMode;
            r.receiveShadows=source.receiveShadows;r.sortingLayerID=source.sortingLayerID;r.sortingOrder=source.sortingOrder;
            r.renderingLayerMask=source.renderingLayerMask;r.motionVectorGenerationMode=source.motionVectorGenerationMode;
            r.lightProbeUsage=source.lightProbeUsage;r.reflectionProbeUsage=source.reflectionProbeUsage;
            r.allowOcclusionWhenDynamic=source.allowOcclusionWhenDynamic;
            boundaryRenderer?.Invoke(r);
        }

#if UNITY_EDITOR
        // Use the same boundary solver and the same published-model poses as
        // activation. Temporary metadata models are never included in the layer.
        public static TownshipPayload.BoundaryPlan BakeBoundaryPlan(TownshipPayload.Row row,Transform world,List<Object> owned,Dictionary<string,int> diagnostics)
        {
            var plan=new TownshipPayload.BoundaryPlan{version=2};
            var basis=new GameObject("Boundary bake").transform;basis.SetParent(world,false);
            basis.localPosition=row.origin;
            basis.localRotation=Quaternion.AngleAxis(Mathf.Atan2(row.right.y,row.right.x)*Mathf.Rad2Deg,Vector3.forward);
            var grid=new GameObject("Workshop").transform;grid.SetParent(basis,false);grid.localPosition=Vector3.down*row.phase;
            try{
                var chunk=new UrbanChunk(0,Vector2Int.zero);int x=row.gap;
                for(int j=0;j<row.members.Length;j++){
                    var t=row.members[j];bool sideways=t.frontage==Frontage.East||t.frontage==Frontage.West;
                    int w=sideways?t.height:t.width;
                    chunk.plots.Add(new UrbanPlot{id=j,width=w,depth=(sideways?t.width:t.height)+Mathf.CeilToInt(row.garden),
                        template=t,front=new Vector2Int(x,row.phase),right=Vector2Int.right,away=Vector2Int.up,
                        mirrored=row.pair&&((j%2==1)^row.firstMirrored)});
                    x+=w;
                }
                var visuals=new UrbanBuildingVisuals(chunk,grid,owned,garden:row.garden,sharedRear:row.sharedRear,
                    rearLink:row.rearLink,rearFit:row.rearFit,linkDirection:row.linkDirection,sideJoins:row.sideJoins,
                    gardens:row.gardens,incremental:true);
                foreach(var plot in chunk.plots){
                    if(!ValidPrefab(plot.template))continue;
                    var go=Object.Instantiate(plot.template.visualPrefab,visuals.root.transform,false);
                    Pose(plot,plot.template,out var pos,out var rot,out var scale);
                    go.transform.localPosition=pos;go.transform.localRotation=rot;go.transform.localScale=scale;
                    visuals.boundaryBuildings.Add(plot.id,go.GetComponent<WorkshopBuilding>());
                }
                visuals.captureBoundary=part=>plan.parts.Add(part);
                foreach(var step in visuals.BuildBoundariesIncrementally()){}
                GroupFenceParts(plan,owned,diagnostics);
                return plan;
            }finally{Object.DestroyImmediate(basis.gameObject);}
        }

        sealed class FenceSource
        {
            public List<MeshRenderer> renderers=new List<MeshRenderer>();
            public string rejection;
        }
        sealed class SectionWork
        {
            public MeshRenderer source;
            public Material material;
            public readonly List<CombineInstance> meshes=new List<CombineInstance>();
            public long vertices;
        }
        static void CountBoundary(Dictionary<string,int> counts,GameObject prefab,string reason)
        {
            if(counts==null)return;
            string key=(prefab?prefab.name:"Missing prefab")+" ["+reason+"]";
            counts.TryGetValue(key,out int count);counts[key]=count+1;
        }
        static void GroupFenceParts(TownshipPayload.BoundaryPlan plan,List<Object> owned,Dictionary<string,int> diagnostics)
        {
            var sources=new Dictionary<GameObject,FenceSource>();
            var readable=new Dictionary<Mesh,Mesh>();
            var layouts=new Dictionary<Mesh,string>();
            var runs=new Dictionary<(int,Vector2Int,int,int),List<int>>();
            try{
                for(int i=0;i<plan.parts.Count;i++){
                    var part=plan.parts[i];
                    if(!part.fence){CountBoundary(diagnostics,part.prefab,"gate/non-fence");continue;}
                    if(!part.prefab){CountBoundary(diagnostics,part.prefab,"missing");continue;}
                    if(!sources.TryGetValue(part.prefab,out var source)){
                        source=StaticFenceSource(part.prefab);sources.Add(part.prefab,source);
                    }
                    if(source.rejection!=null){CountBoundary(diagnostics,part.prefab,source.rejection);continue;}
                    bool positive=true;
                    foreach(var r in source.renderers){
                        var matrix=Matrix4x4.TRS(part.position,part.rotation,part.scale)*part.prefab.transform.worldToLocalMatrix*r.localToWorldMatrix;
                        if(matrix.determinant<=0){positive=false;break;}
                    }
                    if(!positive){CountBoundary(diagnostics,part.prefab,"mirrored/degenerate local mesh");continue;}
                    var dir=(part.b-part.a).normalized;
                    if(dir.x<-.001f||(Mathf.Abs(dir.x)<.001f&&dir.y<0))dir=-dir;
                    var axis=Vector2Int.RoundToInt(dir*100);
                    int line=Mathf.RoundToInt(Vector2.Dot(part.a,new Vector2(-dir.y,dir.x))*100);
                    int block=Mathf.FloorToInt(Vector2.Dot((part.a+part.b)*.5f,dir)/16f);
                    var key=(part.plot,axis,line,block);
                    if(!runs.TryGetValue(key,out var ids))runs.Add(key,ids=new List<int>());
                    ids.Add(i);
                }
                foreach(var ids in runs.Values){
                    if(ids.Count<2){CountBoundary(diagnostics,plan.parts[ids[0]].prefab,"single part in run");continue;}
                    var sections=new Dictionary<(Material,UnityEngine.Rendering.ShadowCastingMode,bool,int,int,int,uint,
                        MotionVectorGenerationMode,UnityEngine.Rendering.LightProbeUsage,UnityEngine.Rendering.ReflectionProbeUsage,bool,string),SectionWork>();
                    var built=new List<TownshipPayload.BoundarySection>();
                    string failure=null;int originalRenderers=0;
                    try{
                        foreach(int id in ids){
                            var part=plan.parts[id];
                            foreach(var r in sources[part.prefab].renderers){
                                originalRenderers++;
                                var original=r.GetComponent<MeshFilter>().sharedMesh;
                                if(!readable.TryGetValue(original,out var mesh)){
                                    mesh=original.isReadable?original:ReadableFenceMesh(original);
                                    readable.Add(original,mesh);
                                }
                                if(!layouts.TryGetValue(mesh,out string layout)){
                                    var description=new System.Text.StringBuilder();
                                    foreach(var a in mesh.GetVertexAttributes())
                                        description.Append((int)a.attribute).Append(':').Append((int)a.format).Append(':').Append(a.dimension).Append(':').Append(a.stream).Append(';');
                                    layouts.Add(mesh,layout=description.ToString());
                                }
                                var matrix=Matrix4x4.TRS(part.position,part.rotation,part.scale)*part.prefab.transform.worldToLocalMatrix*r.localToWorldMatrix;
                                var materials=r.sharedMaterials;
                                for(int slot=0;slot<materials.Length;slot++){
                                    var material=materials[slot];
                                    var key=(material,r.shadowCastingMode,r.receiveShadows,r.sortingLayerID,r.sortingOrder,r.gameObject.layer,
                                        r.renderingLayerMask,r.motionVectorGenerationMode,r.lightProbeUsage,r.reflectionProbeUsage,r.allowOcclusionWhenDynamic,layout);
                                    if(!sections.TryGetValue(key,out var section))sections.Add(key,section=new SectionWork{source=r,material=material});
                                    section.meshes.Add(new CombineInstance{mesh=mesh,subMeshIndex=slot,transform=matrix});
                                    section.vertices+=mesh.vertexCount;
                                }
                            }
                        }
                        // Only combine when the run reduces renderer count. Distinct
                        // materials/layouts remain separate, with no appearance loss.
                        if(sections.Count>=originalRenderers)failure="no renderer reduction";
                        if(failure==null)foreach(var section in sections.Values){
                            if(section.vertices>200000){failure="section vertex ceiling";break;}
                            var combined=new Mesh{name="Township fence run",indexFormat=section.vertices>65535?UnityEngine.Rendering.IndexFormat.UInt32:UnityEngine.Rendering.IndexFormat.UInt16};
                            built.Add(new TownshipPayload.BoundarySection{mesh=combined,source=section.source,material=section.material});
                            combined.CombineMeshes(section.meshes.ToArray(),true,true,false);
                            combined.RecalculateBounds();
                            if(combined.vertexCount==0){failure="empty combined mesh";break;}
                        }
                    }catch(System.Exception error){failure="mesh copy/combine: "+error.GetType().Name;}
                    if(failure!=null){
                        foreach(var section in built)if(section.mesh)Object.DestroyImmediate(section.mesh);
                        foreach(int id in ids)CountBoundary(diagnostics,plan.parts[id].prefab,failure);
                        continue;
                    }
                    foreach(var section in built)owned.Add(section.mesh);
                    plan.groups.Add(new TownshipPayload.BoundaryGroup{plot=plan.parts[ids[0]].plot,parts=ids.ToArray(),sections=built});
                    foreach(int id in ids){
                        var part=plan.parts[id];part.group=plan.groups.Count;plan.parts[id]=part;
                        CountBoundary(diagnostics,part.prefab,"grouped");
                    }
                }
            }finally{
                foreach(var pair in readable)if(pair.Value!=pair.Key&&pair.Value)Object.DestroyImmediate(pair.Value);
            }
        }
        // Imported FBX meshes commonly disable Read/Write. Editor-only MeshData
        // acquisition bypasses that restriction without modifying the importer,
        // reimporting art, or dropping normals/tangents/UV/colour channels.
        static Mesh ReadableFenceMesh(Mesh original)
        {
            using var source=UnityEditor.MeshUtility.AcquireReadOnlyMeshData(original);
            var input=source[0];var writable=Mesh.AllocateWritableMeshData(1);
            var mesh=new Mesh{name=original.name+" (boundary bake temporary)"};
            bool applied=false;
            try{
                var output=writable[0];
                output.SetVertexBufferParams(input.vertexCount,original.GetVertexAttributes());
                for(int stream=0;stream<input.vertexBufferCount;stream++)
                    output.GetVertexData<byte>(stream).CopyFrom(input.GetVertexData<byte>(stream));
                if(input.indexFormat==UnityEngine.Rendering.IndexFormat.UInt16){
                    var indices=input.GetIndexData<ushort>();
                    output.SetIndexBufferParams(indices.Length,input.indexFormat);output.GetIndexData<ushort>().CopyFrom(indices);
                }else{
                    var indices=input.GetIndexData<uint>();
                    output.SetIndexBufferParams(indices.Length,input.indexFormat);output.GetIndexData<uint>().CopyFrom(indices);
                }
                output.subMeshCount=input.subMeshCount;
                for(int i=0;i<input.subMeshCount;i++)output.SetSubMesh(i,input.GetSubMesh(i),
                    UnityEngine.Rendering.MeshUpdateFlags.DontRecalculateBounds|UnityEngine.Rendering.MeshUpdateFlags.DontValidateIndices);
                Mesh.ApplyAndDisposeWritableMeshData(writable,mesh);applied=true;mesh.bounds=original.bounds;
                return mesh;
            }catch{
                Object.DestroyImmediate(mesh);throw;
            }finally{if(!applied)writable.Dispose();}
        }
        static FenceSource StaticFenceSource(GameObject prefab)
        {
            var result=new FenceSource();
            FenceSource Reject(string reason){result.rejection=reason;return result;}
            if(!prefab.activeSelf)return Reject("inactive prefab");
            foreach(var c in prefab.GetComponentsInChildren<Component>(true)){
                if(c is Transform||c is MeshFilter||c is Collider||c is Collider2D||c is Rigidbody||c is Rigidbody2D)continue;
                if(!(c is MeshRenderer r))return Reject(c?"component "+c.GetType().Name:"missing script");
                if(!r.enabled||r.forceRenderingOff||r.isPartOfStaticBatch)return Reject("disabled/static-batched renderer");
                if(r.HasPropertyBlock()||r.probeAnchor||r.additionalVertexStreams)return Reject("renderer-specific appearance");
                if(r.lightProbeUsage==UnityEngine.Rendering.LightProbeUsage.UseProxyVolume||r.lightProbeUsage==UnityEngine.Rendering.LightProbeUsage.CustomProvided)
                    return Reject("custom probe usage");
                for(var t=r.transform;t;t=t.parent){if(!t.gameObject.activeSelf)return Reject("inactive child");if(t==prefab.transform)break;}
                var filter=r.GetComponent<MeshFilter>();var mesh=filter?filter.sharedMesh:null;
                var slots=r.sharedMaterials;
                if(!mesh||mesh.subMeshCount==0||slots.Length!=mesh.subMeshCount)return Reject("mesh/material slot mismatch");
                for(int i=0;i<slots.Length;i++){
                    var m=slots[i];if(!m||!m.shader)return Reject("missing material/shader");
                    string shader=m.shader.name;
                    if(shader!="Aftermath/Stylise/World"&&shader!="Universal Render Pipeline/Lit"&&
                       shader!="Universal Render Pipeline/Simple Lit"&&shader!="Universal Render Pipeline/Unlit")return Reject("shader "+shader);
                    if(m.renderQueue>2500||(m.HasProperty("_Surface")&&m.GetFloat("_Surface")>0))return Reject("transparent material");
                    if((m.HasProperty("_AMPlotSize")&&m.GetVector("_AMPlotSize").x>0)||
                        (m.HasProperty("_AMCutawayKind")&&m.GetFloat("_AMCutawayKind")!=0))return Reject("plot/cutaway material");
                    if(mesh.GetTopology(i)!=MeshTopology.Triangles)return Reject("non-triangle mesh");
                }
                result.renderers.Add(r);
            }
            return result.renderers.Count==0?Reject("no mesh renderer"):result;
        }
#endif

        Material defaultRoof,defaultProp,commercialProp;
        bool roofVisible;
        public int Count {get;private set;}
        public bool HasModel(int plotId)=>plotId>=0&&plotId<spawned.Length&&spawned[plotId];

        public static bool ValidPrefab(BuildingTemplate t)
        {
            if(t==null||t.visualPrefab==null)return false;
            var m=t.visualPrefab.GetComponent<WorkshopBuilding>();
            return m!=null&&m.entrance!=null&&m.plotSize==new Vector2Int(t.width,t.height)&&BuildingBoundary.SameList(t.boundaries,m.bakedBoundaries);
        }

        // The Workshop authors in local XY, with negative Z representing height.
        // The rotated Urban Grid maps that basis to XZ ground / positive world Y.
        // Apply the SAME continuous-cell transform as DesignerPlotPacker.Norm and At.
        public static void Pose(UrbanPlot p,BuildingTemplate t,out Vector3 localPosition,out Quaternion localRotation)
            =>Pose(p,t,out localPosition,out localRotation,out _);
        public static void Pose(UrbanPlot p,BuildingTemplate t,out Vector3 localPosition,out Quaternion localRotation,out Vector3 scale)
        {
            int normalTurn=0;Vector2 offset=Vector2.zero;
            switch(t.frontage){
                case Frontage.East:normalTurn=1;offset=new Vector2(0,t.width);break;
                case Frontage.North:normalTurn=2;offset=new Vector2(t.width,t.height);break;
                case Frontage.West:normalTurn=3;offset=new Vector2(t.height,0);break;
            }
            scale=Vector3.one;
            if(p.mirrored){
                bool sideways=normalTurn%2!=0;
                offset.x=(sideways?t.height:t.width)-offset.x;
                if(sideways)scale.y=-1;else scale.x=-1;
            }
            int plotTurn=p.away==Vector2Int.up?0:p.away==Vector2Int.right?1:p.away==Vector2Int.down?2:3;
            Vector2 corner=(Vector2)p.front+Vector2.one*.5f-((Vector2)p.right+(Vector2)p.away)*.5f;
            Vector2 origin=corner+(Vector2)p.right*offset.x+(Vector2)p.away*offset.y;
            localPosition=new Vector3(origin.x,origin.y,0);
            localRotation=Quaternion.Euler(0,0,-90*(normalTurn+plotTurn));
        }

        IEnumerable modelSteps,boundarySteps;
        internal IEnumerable BuildModelsIncrementally(){
            var steps=modelSteps;modelSteps=null;
            return steps;
        }
        internal IEnumerable BuildBoundariesIncrementally(){
            var steps=boundarySteps;boundarySteps=null;
            return steps;
        }
        public UrbanBuildingVisuals(UrbanChunk chunk,Transform grid,List<Object> owned,
            System.Func<GameObject,Transform,GameObject> rent=null,float garden=0,Vector2[] sharedRear=null,float rearLink=0,Vector2 rearFit=default,Vector2 linkDirection=default,TownshipPayload.SideJoin[] sideJoins=null,UrbanSurfaceLibrary plotSurfaces=null,Dictionary<BuildingTemplate,Texture2D> sharedWetMasks=null,List<Object> sharedWetAssets=null,TownshipPayload.Garden[] gardens=null,System.Action<Renderer> boundaryRenderer=null,
            bool incremental=false,System.Action<GameObject> prepared=null,
            System.Func<GameObject,int,bool> modelReady=null,System.Func<GameObject,Transform,GameObject> boundaryRent=null,
            System.Action<UrbanPlot,GameObject,GameObject> registered=null,
            TownshipPayload.BoundaryPlan bakedBoundaries=null,System.Action<GameObject,TownshipPayload.BoundaryGroup> groupPrepared=null,System.Action boundaryPartPrepared=null)
        {
            this.boundaryRenderer=boundaryRenderer;
            this.rent=rent;
            this.owned=owned;
            spawned=new bool[chunk.plots.Count];
            root=new GameObject("3D buildings");root.transform.SetParent(grid,false);
            CollectWallEdges(chunk);
            modelSteps=BuildModels(chunk,plotSurfaces,sharedWetMasks,sharedWetAssets,incremental,prepared,modelReady,registered);
            boundarySteps=bakedBoundaries!=null&&(bakedBoundaries.version==1||bakedBoundaries.version==2)?
                BuildBakedBoundaries(bakedBoundaries,boundaryRent,groupPrepared,boundaryPartPrepared):
                BuildSharedBoundaries(incremental?chunk.plots.ToArray(): (IReadOnlyList<UrbanPlot>)chunk.plots,garden,sharedRear,rearLink,rearFit,linkDirection,sideJoins,gardens,incremental,boundaryRent);
            if(!incremental){
                foreach(var _ in BuildModelsIncrementally()){}
                foreach(var _ in BuildBoundariesIncrementally()){}
            }
        }

        IEnumerable BuildModels(UrbanChunk chunk,UrbanSurfaceLibrary plotSurfaces,
            Dictionary<BuildingTemplate,Texture2D> sharedWetMasks,List<Object> sharedWetAssets,
            bool incremental,System.Action<GameObject> prepared,System.Func<GameObject,int,bool> modelReady,System.Action<UrbanPlot,GameObject,GameObject> registered)
        {
            var usedNames=new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
            var fonts=new Dictionary<Font,Material>();
            var wetMasks=sharedWetMasks??new Dictionary<BuildingTemplate,Texture2D>();
            for(int modelIndex=0;modelIndex<chunk.plots.Count;modelIndex++){
                var p=chunk.plots[modelIndex];var t=p.template;if(!ValidPrefab(t))continue;
                if(modelReady!=null){
                    int count=1;
                    while(count<4&&modelIndex+count<chunk.plots.Count&&chunk.plots[modelIndex+count].template==t)count++;
                    while(!modelReady(t.visualPrefab,count))yield return false;
                }
                // Generated previews are independent scene snapshots; mesh and material assets stay shared.
                var go=SpawnModel(t.visualPrefab,root.transform);
                Pose(p,t,out var position,out var rotation,out var scale);
                go.name=p.id+" "+t.displayName;
                go.transform.localPosition=position;go.transform.localRotation=rotation;go.transform.localScale=scale;
                // Independent per-plot visual streams leave town layout and simulation RNG untouched.
                int seed=unchecked(chunk.seed*486187739+p.id*16777619+p.front.x*397+p.front.y);
                var rng=new System.Random(seed);
                int paletteRoll=WorkshopBuilding.PaletteRoll(seed);
                var meta=go.GetComponent<WorkshopBuilding>();meta.Dress(paletteRoll);
                p.businessName=null;
                foreach(var sign in go.GetComponentsInChildren<ShopSign>(true)){
                    if(sign.settings==null||!sign.settings.lettering)continue;
                    if(sign.settings.UsesName&&string.IsNullOrEmpty(p.businessName))p.businessName=ShopSign.Choose(sign.settings,rng,usedNames);
                    sign.paletteRoll=paletteRoll;
                    sign.Letter(p.businessName,p.mirrored,rng,fonts,owned);
                }
                int index=0;
                foreach(var prop in go.GetComponentsInChildren<PropInstance>(true))
                    prop.Populate(unchecked(seed+7919*(++index)));
                // V2 authored ground is a separate flat mesh; align only that
                // child to terrain, leaving the building and interior floor intact.
                var authoredGround=go.transform.Find("Authored ground");
                if(authoredGround!=null){
                    var filter=authoredGround.GetComponent<MeshFilter>();
                    if(filter!=null&&filter.sharedMesh!=null){
                        var offset=authoredGround.localPosition;
                        offset.z=WorldPlane.TerrainLocalZ-filter.sharedMesh.bounds.center.z;
                        authoredGround.localPosition=offset;
                    }
                    // The baked authored ground may mix grass and painted
                    // paving in one mesh/material. Sample the same base-surface
                    // classification used to exclude vegetation, per tile.
                    var renderer=authoredGround.GetComponent<MeshRenderer>();
                    if(renderer&&plotSurfaces){
                        if(!wetMasks.TryGetValue(t,out var mask)){
                            var data=new Color32[t.width*t.height];
                            var blocked=new bool[data.Length];
                            foreach(var item in t.placements){
                                if(item==null||!item.piece||!t.Contains(item.x,item.y))continue;
                                int at=item.y*t.width+item.x;
                                if(item.piece.layer==BuildingLayer.Ground)
                                    data[at]=new Color32((byte)(plotSurfaces.PlotGrass(plotSurfaces.PlotSurface(item.piece))?0:255),0,0,255);
                                else if(item.piece.layer==BuildingLayer.Floor||item.piece.layer==BuildingLayer.Structure)blocked[at]=true;
                            }
                            for(int at=0;at<data.Length;at++)if(blocked[at])data[at]=new Color32(0,0,0,255);
                            mask=new Texture2D(t.width,t.height,TextureFormat.RGBA32,false,true){name="Plot hard mask",filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp};
                            mask.SetPixels32(data);mask.Apply(false,true);(sharedWetAssets??owned).Add(mask);wetMasks.Add(t,mask);
                        }
                        var block=new MaterialPropertyBlock();
                        renderer.GetPropertyBlock(block);
                        block.SetTexture("_AMPlotMask",mask);
                        block.SetVector("_AMPlotSize",new Vector4(t.width,t.height,1f/t.width,1f/t.height));
                        renderer.SetPropertyBlock(block);
                    }
                }
                // No physics authority: prefab colliders must not affect the simulation.
                foreach(var c in go.GetComponentsInChildren<Collider>(true))if(c.enabled)c.enabled=false;
                foreach(var c in go.GetComponentsInChildren<Collider2D>(true))if(c.enabled)c.enabled=false;
                foreach(var body in go.GetComponentsInChildren<Rigidbody>(true)){body.useGravity=false;body.isKinematic=true;}
                foreach(var body in go.GetComponentsInChildren<Rigidbody2D>(true))body.simulated=false;
                HideBakedBoundaries(meta);boundaryBuildings[p.id]=meta;
                var roof=meta.roof!=null&&meta.roof!=go?meta.roof:MakeRoof(t,go.transform);
                MakeProps(t,meta,go.transform);
                if(roof!=null){roof.SetActive(false);roofs.Add(roof);}
                spawned[p.id]=true;Count++;
                if(incremental){
                    // Configure the complete individual model before activating it.
                    // Avoid a second chunk-wide OnEnable spike at publication.
                    if(roof)roof.SetActive(true);
                    roofVisible=true;
                    prepared?.Invoke(go);
                    go.SetActive(t.visualPrefab.activeSelf);
                    registered?.Invoke(p,go,roof);
                    yield return null;
                }
            }
        }

        // Bind existing baked objects, including Workshop upper storeys and roofs.
        public UrbanBuildingVisuals(UrbanChunk chunk,Transform grid){
            owned=new List<Object>();spawned=new bool[chunk.plots.Count];
            var container=grid.Find("3D buildings");if(container==null)throw new System.InvalidOperationException("Baked building hierarchy missing.");
            root=container.gameObject;
            foreach(Transform child in container){
                int space=child.name.IndexOf(' ');
                if(space<=0||!int.TryParse(child.name.Substring(0,space),out int id)||id<0||id>=spawned.Length)continue;
                if(spawned[id])throw new System.InvalidOperationException("Duplicate baked building "+id);
                spawned[id]=true;Count++;
                var meta=child.GetComponent<WorkshopBuilding>();var roof=meta!=null&&meta.roof!=null&&meta.roof!=child.gameObject?meta.roof:child.Find("Roof (shared visual)")?.gameObject;
                if(roof!=null)roofs.Add(roof);
            }
            roofVisible=false;
        }
        GameObject MakeRoof(BuildingTemplate t,Transform parent)
        {
            if(!roofMeshes.TryGetValue(t,out var mesh)){
                var verts=new List<Vector3>();var uv=new List<Vector2>();var indices=new List<int>();
                float z=-(Mathf.Max(.5f,t.visualWallHeight)+.02f);
                foreach(var p in t.placements){
                    if(p==null||p.piece==null||p.piece.layer!=BuildingLayer.Roof)continue;
                    int i=verts.Count;float x=p.x,y=p.y;
                    verts.Add(new Vector3(x,y,z));verts.Add(new Vector3(x+1,y,z));
                    verts.Add(new Vector3(x+1,y+1,z));verts.Add(new Vector3(x,y+1,z));
                    uv.Add(new Vector2(x,y));uv.Add(new Vector2(x+1,y));uv.Add(new Vector2(x+1,y+1));uv.Add(new Vector2(x,y+1));
                    indices.Add(i);indices.Add(i+2);indices.Add(i+1);indices.Add(i);indices.Add(i+3);indices.Add(i+2);
                }
                mesh=null;
                if(verts.Count>0){
                    mesh=new Mesh{name=t.displayName+" shared roof",indexFormat=verts.Count>65535?UnityEngine.Rendering.IndexFormat.UInt32:UnityEngine.Rendering.IndexFormat.UInt16};
                    mesh.SetVertices(verts);mesh.SetUVs(0,uv);mesh.SetTriangles(indices,0);mesh.RecalculateNormals();mesh.RecalculateBounds();owned.Add(mesh);
                }
                roofMeshes.Add(t,mesh);
            }
            if(mesh==null)return null;
            var material=t.visualRoofMaterial;
            if(material==null){
                if(defaultRoof==null){
                    var shader=Shader.Find("Aftermath/Stylise/World")??Shader.Find("Universal Render Pipeline/Unlit")??Shader.Find("Unlit/Color")??Shader.Find("Sprites/Default");
                    if(shader==null)return null;
                    defaultRoof=new Material(shader){name="Shared workshop roof placeholder"};
                    var tint=new Color(.31f,.33f,.36f);
                    if(defaultRoof.HasProperty("_BaseColor"))defaultRoof.SetColor("_BaseColor",tint);
                    if(defaultRoof.HasProperty("_Color"))defaultRoof.SetColor("_Color",tint);
                    owned.Add(defaultRoof);
                }
                material=defaultRoof;
            }
            var go=new GameObject("Roof (shared visual)");go.transform.SetParent(parent,false);
            go.AddComponent<MeshFilter>().sharedMesh=mesh;go.AddComponent<MeshRenderer>().sharedMaterial=material;
            return go;
        }
        // Keep inherited furniture blockers visible even when their 3D artwork is
        // not yet authored. One shared mesh per template, not one primitive per item.
        void MakeProps(BuildingTemplate t,WorkshopBuilding meta,Transform parent)
        {
            if(!propMeshes.TryGetValue(t,out var mesh)){
                var verts=new List<Vector3>();var uv=new List<Vector2>();var triangles=new List<int>();
                var authored=new HashSet<Vector2Int>(meta.visualPropCells??new Vector2Int[0]);
                void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d){
                    int i=verts.Count;verts.Add(a);verts.Add(b);verts.Add(c);verts.Add(d);
                    uv.Add(Vector2.zero);uv.Add(Vector2.right);uv.Add(Vector2.one);uv.Add(Vector2.up);
                    triangles.Add(i);triangles.Add(i+1);triangles.Add(i+2);triangles.Add(i);triangles.Add(i+2);triangles.Add(i+3);
                }
                foreach(var p in t.placements){
                    if(p==null||p.piece==null||p.piece.layer!=BuildingLayer.Props||authored.Contains(new Vector2Int(p.x,p.y)))continue;
                    var size=p.piece.SafeVisualSize*.5f;var center=new Vector3(p.x+.5f,p.y+.5f,0);
                    var rot=Quaternion.Euler(0,0,-90*p.rotation);
                    float height=p.piece.Label=="Cupboard"?1.15f:p.piece.Label=="Counter"?.85f:.42f;
                    Vector3 V(float x,float y,float z)=>center+rot*new Vector3(x*size.x,y*size.y,z);
                    var a=V(-1,-1,-.005f);var b=V(1,-1,-.005f);var c=V(1,1,-.005f);var d=V(-1,1,-.005f);
                    var e=V(-1,-1,-height);var f=V(1,-1,-height);var g=V(1,1,-height);var h=V(-1,1,-height);
                    Quad(e,h,g,f);Quad(a,e,f,b);Quad(b,f,g,c);Quad(c,g,h,d);Quad(d,h,e,a);Quad(a,b,c,d);
                }
                mesh=null;
                if(verts.Count>0){
                    mesh=new Mesh{name=t.displayName+" shared logical props",indexFormat=verts.Count>65535?UnityEngine.Rendering.IndexFormat.UInt32:UnityEngine.Rendering.IndexFormat.UInt16};
                    mesh.SetVertices(verts);mesh.SetUVs(0,uv);mesh.SetTriangles(triangles,0);mesh.RecalculateNormals();mesh.RecalculateBounds();owned.Add(mesh);
                }
                propMeshes.Add(t,mesh);
            }
            if(mesh==null)return;
            bool commercial=t.category==BuildingCategory.Shop||t.category==BuildingCategory.Industrial||t.category==BuildingCategory.Other;
            var propMaterial=commercial?commercialProp:defaultProp;
            if(propMaterial==null){
                var shader=Shader.Find("Aftermath/Stylise/World")??Shader.Find("Universal Render Pipeline/Unlit")??Shader.Find("Unlit/Color")??Shader.Find("Sprites/Default");
                if(shader==null)return;
                propMaterial=new Material(shader){name=commercial?"Shared commercial furniture placeholder":"Shared logical furniture placeholder"};
                var tint=commercial?new Color(.43f,.44f,.45f):new Color(.45f,.39f,.32f);
                if(propMaterial.HasProperty("_BaseColor"))propMaterial.SetColor("_BaseColor",tint);
                if(propMaterial.HasProperty("_Color"))propMaterial.SetColor("_Color",tint);owned.Add(propMaterial);
                if(commercial)commercialProp=propMaterial;else defaultProp=propMaterial;
            }
            var go=new GameObject("Logical props (shared visual)");go.transform.SetParent(parent,false);
            go.AddComponent<MeshFilter>().sharedMesh=mesh;go.AddComponent<MeshRenderer>().sharedMaterial=propMaterial;
        }
        public void SetRoofs(bool show){if(roofVisible==show)return;roofVisible=show;foreach(var r in roofs)if(r!=null)r.SetActive(show);}
        public void SetVisible(bool show){if(root.activeSelf!=show)root.SetActive(show);}
    }
}
