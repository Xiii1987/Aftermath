using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Aftermath.Buildings;

namespace Aftermath.BuildingWorkshop.Editor
{
    public sealed partial class WorkshopWindow
    {
        WorkshopPlotItem selectedGround;
        void SelectGround(Vector2Int cell){
            ClearSelection();
            selectedGround=draft.plotItems.Find(p=>p?.piece&&p.piece.layer==BuildingLayer.Ground&&p.x==cell.x&&p.y==cell.y);
        }
        bool DrawGroundInspector(){
            var ground=selectedGround;
            if(ground==null||!draft.plotItems.Contains(ground))return false;
            EditorGUILayout.LabelField("SURFACE",ground.piece.Label);
            EditorGUI.BeginChangeCheck();
            var cell=EditorGUILayout.Vector2IntField("Grid cell",new Vector2Int(ground.x,ground.y));
            var material=(Material)EditorGUILayout.ObjectField("Material",ground.material,typeof(Material),false);
            if(EditorGUI.EndChangeCheck()){
                if(!InsidePlot(cell)||draft.plotItems.Exists(p=>p!=ground&&p?.piece&&p.piece.layer==BuildingLayer.Ground&&p.x==cell.x&&p.y==cell.y))
                    status="Choose a free surface cell.";
                else{Change("Edit surface");ground.x=cell.x;ground.y=cell.y;ground.material=material;}
            }
            if(GUILayout.Button("Delete surface")){Change("Delete surface");draft.plotItems.Remove(ground);ClearSelection();}
            return true;
        }
        void EraseStructure(int x,int y){
            draft.floors.RemoveAll(f=>f!=null&&f.x==x&&f.y==y);
            draft.roofExcluded?.RemoveAll(p=>p.x==x&&p.y==y);
            if(draft.activeStorey==0)
                draft.plotItems.RemoveAll(p=>p!=null&&p.x==x&&p.y==y&&p.piece&&
                    (p.piece.layer==BuildingLayer.Floor||p.piece.layer==BuildingLayer.Roof));
        }
        bool FloorTransform(WorkshopFloor floor){
            var from=new Vector2Int(floor.x,floor.y);
            var dest=EditorGUILayout.Vector2IntField("Grid cell",from);
            if(dest!=from){
                if(!InsidePlot(dest)||draft.FindFloor(dest.x,dest.y)!=null){status="Choose a free floor cell.";return true;}
                if(!CanEditFootprint(from,from,true)||!CanEditFootprint(dest,dest,false))return true;
                Change("Move floor");floor.x=dest.x;floor.y=dest.y;Select(floor);return true;
            }
            if(!GUILayout.Button("Delete floor"))return false;
            if(!CanEditFootprint(from,from,true))return true;
            Change("Delete floor");EraseStructure(from.x,from.y);ClearSelection();return true;
        }
        // Move a whole opening span with its supporting edges, attachments and entrance.
        static void Relocate(WorkshopDesign design,WorkshopWall leader,Vector2Int dest,bool vertical){
            var start=leader.Start;bool oldAxis=leader.vertical;
            var oldStep=oldAxis?Vector2Int.up:Vector2Int.right;
            var nextStep=vertical?Vector2Int.up:Vector2Int.right;
            int span=design.Span(leader);
            var walls=new WorkshopWall[span];
            for(int i=0;i<span;i++){
                var p=start+i*oldStep;walls[i]=design.FindWall(p.x,p.y,oldAxis);
            }
            if(design.activeStorey==0&&design.IsEntrance(leader)){
                design.entranceX=dest.x;design.entranceY=dest.y;design.entranceVertical=vertical;
            }
            foreach(var a in design.anchors){
                if(a.vertical!=oldAxis)continue;
                for(int i=0;i<span;i++)if(new Vector2Int(a.x,a.y)==start+i*oldStep){
                    var next=dest+i*nextStep;a.x=next.x;a.y=next.y;a.vertical=vertical;break;
                }
            }
            for(int i=0;i<span;i++){
                var next=dest+i*nextStep;walls[i].x=next.x;walls[i].y=next.y;walls[i].vertical=vertical;
            }
        }
        bool WallTransform(WorkshopWall wall){
            if(WorkshopShopfront.Leader(draft,wall)!=null)return false;
            var dest=EditorGUILayout.Vector2IntField("Wall origin",wall.Start);
            bool vertical=EditorGUILayout.Toggle("North–south",wall.vertical);
            if(dest==wall.Start&&vertical==wall.vertical)return false;
            if(dest.x<0||dest.y<0||dest.x>draft.width||dest.y>draft.depth){status="Choose an edge inside the plot.";return true;}
            var probe=Instantiate(draft);
            try{
                probe.activeStorey=draft.activeStorey;
                Relocate(probe,probe.FindWall(wall.x,wall.y,wall.vertical),dest,vertical);
                var reason=WorkshopAssets.Validate(probe);
                if(reason!=null){status=reason;return true;}
            }finally{DestroyImmediate(probe);}
            Change("Move or rotate wall");Relocate(draft,wall,dest,vertical);Select(wall);return true;
        }
        bool selectOnly;
        WorkshopPlotItem grabbedFurniture;
        OutdoorProp grabbedOutdoor;
        WorkshopAnchor grabbedAnchor;
        Vector2Int grabCell;
        int paintTarget;
        bool CanSelectHere=>ObjectLayer||tool==Tool.Ground||tool==Tool.Floor||tool==Tool.Exterior||tool==Tool.Interior||tool==Tool.Party||tool==Tool.Door||tool==Tool.Window;
        bool ObjectLayer=>tool==Tool.Outdoor||tool==Tool.Props||tool==Tool.Anchor;
        bool Selecting=>tool==Tool.Select||!layerErase&&(selectOnly||
            tool==Tool.Roof&&roofAction==RoofAction.Select||
            tool==Tool.Boundaries&&boundaryAction==BoundaryAction.Select);
        int targetIndex;
        Vector2 targetPoint;
        bool CyclePaint(Event ev){
            if(tool!=Tool.Paint&&tool!=Tool.Select||!ev.alt)return false;
            if((ev.mousePosition-targetPoint).sqrMagnitude>16)targetIndex=0;
            targetPoint=ev.mousePosition;
            targetIndex+=ev.delta.y>0?1:-1;
            ev.Use();Repaint();return true;
        }
        int CurrentHit(int count){
            if((Event.current.mousePosition-targetPoint).sqrMagnitude>16)targetIndex=0;
            return (targetIndex%count+count)%count;
        }
        bool PaintRay(Ray ray,out WorkshopGeometry.Pick pick,out float depth){
            var hits=new System.Collections.Generic.List<(WorkshopGeometry.Pick p,float t)>();
            foreach(var tri in geometry.picks){
                var p=tri.pick;
                if(p.cap||!VisiblePick(p)||p.wall==null&&p.floor==null&&p.ground==null||!tri.Hit(ray,out float d))continue;
                if(tool!=Tool.Paint){
                    if(p.wall==null)continue;
                    if(tool==Tool.Window||tool==Tool.Door){
                        if(p.wall.kind!=(tool==Tool.Door?WallKind.Door:WallKind.Window))continue;
                    }else if(WallLayer(p.wall)!=tool)continue;
                }
                if(p.wall!=null&&p.surface!=WorkshopGeometry.Surface.Shell&&p.surface!=WorkshopGeometry.Surface.Facade)
                    p.face=Vector3.Dot(ray.direction,WorkshopGeometry.Normal(p.wall))<0?WallFace.A:WallFace.B;
                int i=hits.FindIndex(h=>h.p.Equals(p));
                if(i<0)hits.Add((p,d));else if(hits[i].t>d)hits[i]=(p,d);
            }
            // Include the other paintable components of the opening under the ray.
            if(tool==Tool.Paint){
                int direct=hits.Count;
                for(int i=0;i<direct;i++){
                    var hitPart=hits[i].p;
                    if(hitPart.wall==null)continue;
                    var leader=draft.OpeningLeader(hitPart.wall);
                    if(leader==null)continue;
                    void Offer(WorkshopGeometry.Pick candidate){
                        if(VisiblePick(candidate)&&!hits.Exists(h=>SamePaint(h.p,candidate)))
                            hits.Add((candidate,hits[i].t+.001f));
                    }
                    if(leader.kind!=WallKind.Solid)OpeningTargets(leader,hitPart.face,0,Offer);
                    if(leader.facade?.enabled==true)Offer(new WorkshopGeometry.Pick{wall=leader,face=hitPart.face,surface=WorkshopGeometry.Surface.Facade});
                }
                hits.RemoveAll(h=>!StrokeAllows(h.p));
            }
            if(hits.Count==0){pick=default;depth=float.PositiveInfinity;return false;}
            hits.Sort((a,b)=>a.t.CompareTo(b.t));
            var hit=hits[tool==Tool.Paint&&!paintingStroke?CurrentHit(hits.Count):0];pick=hit.p;depth=hit.t;if(StrokeAllows(pick))return true;pick=default;return false;
        }
        void SwitchView(bool spatial){
            if(dragging||maskStroke){dragging=maskStroke=false;GUIUtility.hotControl=0;}
            EndStroke();
            threeD=spatial;
            if(tool==Tool.Roof)SetRoofPreview(spatial);
            Repaint();
        }
        readonly System.Collections.Generic.List<WorkshopGeometry.Pick> stroke=new System.Collections.Generic.List<WorkshopGeometry.Pick>();
        readonly HashSet<object> paintCells=new HashSet<object>();
        bool InStroke(WorkshopGeometry.Pick p)=>p.wall!=null?stroke.Exists(q=>SamePaint(p,q)):
            paintCells.Contains((object)p.floor??p.ground);
        internal static RectInt PaintExtent(int x,int y,int u,int v)=>
            new RectInt(Math.Min(x,u),Math.Min(y,v),Math.Abs(u-x)+1,Math.Abs(v-y)+1);
        WorkshopGeometry.Pick strokeTarget;
        int strokeControl;
        WorkshopGeometry.ExteriorTopology paintTopology;
        bool OutsideFace(WorkshopGeometry.Pick p)=>paintTopology.Outside(p.wall,out var n)&&
            (Vector3.Dot(n,WorkshopGeometry.Normal(p.wall))>0)==(p.face==WallFace.A);
        static bool SamePaint(WorkshopGeometry.Pick a,WorkshopGeometry.Pick b)=>
            a.wall==b.wall&&a.floor==b.floor&&a.ground==b.ground&&a.surface==b.surface&&a.piece==b.piece&&
            a.imported==b.imported&&a.renderer==b.renderer&&a.slot==b.slot&&
            (a.surface!=WorkshopGeometry.Surface.Shell||a.face==b.face);
        bool StrokeAllows(WorkshopGeometry.Pick p){
            if(!paintingStroke)return true;
            if(strokeTarget.wall==null)return strokeTarget.floor!=null?p.floor!=null:p.ground!=null;
            if(p.wall==null||p.surface!=strokeTarget.surface||p.imported!=strokeTarget.imported)return false;
            if(p.imported)return p.wall.insertPrefab==strokeTarget.wall.insertPrefab&&p.slot==strokeTarget.slot&&p.renderer==strokeTarget.renderer;
            if(p.surface==WorkshopGeometry.Surface.Shell)return WallLayer(p.wall)==WallLayer(strokeTarget.wall)&&
                (p.wall.exterior?OutsideFace(p)==OutsideFace(strokeTarget):p.face==strokeTarget.face);
            return (p.piece==null)==(strokeTarget.piece==null)&&
                (p.surface!=WorkshopGeometry.Surface.Frame&&p.surface!=WorkshopGeometry.Surface.Insert||p.wall.kind==strokeTarget.wall.kind);
        }
        void EndStroke(bool apply=false){
            if(!paintingStroke)return;
            paintingStroke=false;paintTopology=null;
            if(GUIUtility.hotControl==strokeControl)GUIUtility.hotControl=0;
            try{
                if(!apply||!brush||stroke.Count==0)return;
                Undo.IncrementCurrentGroup();
                int group=Undo.GetCurrentGroup();
                recordingPaint=true;paintRecorded=false;
                try{
                    foreach(var p in stroke){Paint(p);if(p.wall!=null)selectedFace=p.face;}
                    Undo.SetCurrentGroupName("Paint stroke");
                }finally{recordingPaint=false;Undo.CollapseUndoOperations(group);}
            }finally{stroke.Clear();paintCells.Clear();Repaint();}
        }
        void PaintLabel(Rect r,WorkshopGeometry.Pick p){
            if(p.wall==null&&p.floor==null&&p.ground==null&&!paintingStroke)return;
            if(paintingStroke)p=strokeTarget;
            string target=p.floor!=null?"Floor":p.ground!=null?"Ground":
                p.surface==WorkshopGeometry.Surface.Shell?$"Wall {p.face}":p.surface.ToString();
            if(p.imported&&p.wall?.insertPrefab){
                var prefab=p.wall.insertPrefab;
                target=prefab.name;
                var rr=prefab.GetComponentsInChildren<MeshRenderer>(true);
                if(p.renderer>=0&&p.renderer<rr.Length){
                    var renderer=rr[p.renderer];
                    var materials=renderer.sharedMaterials;
                    string slot=p.slot>=0&&p.slot<materials.Length&&materials[p.slot]?materials[p.slot].name:"Material "+(p.slot+1);
                    var parent=renderer.transform.parent;
                    string logical=parent&&parent!=prefab.transform?parent.name:prefab.name;
                    target=logical+" · "+slot;
                }
            }
            if(paintingStroke)target+=" ("+stroke.Count+")";
            if(Event.current.type!=EventType.Repaint)return;
            var style=new GUIStyle(EditorStyles.boldLabel){alignment=TextAnchor.MiddleCenter,fontSize=14,clipping=TextClipping.Clip};
            style.normal.textColor=Color.white;
            float width=Mathf.Min(r.width-16,Mathf.Max(180,style.CalcSize(new GUIContent(target)).x+24));
            var label=new Rect(r.center.x-width*.5f,r.yMax-31,width,27);
            EditorGUI.DrawRect(label,SuiteNavigation.Selected);GUI.Label(label,target,style);
        }
        static void PaintRect(Rect rect,bool hatch){
            if(rect.width<1||rect.height<1)return;
            var previous=Handles.color;
            Handles.color=new Color(0,1,1,.9f);
            Vector3[] corners={new Vector3(rect.xMin,rect.yMin),new Vector3(rect.xMax,rect.yMin),new Vector3(rect.xMax,rect.yMax),new Vector3(rect.xMin,rect.yMax)};
            Handles.DrawAAPolyLine(1.2f,corners[0],corners[1],corners[2],corners[3],corners[0]);
            for(int i=0;i<4;i++){
                var a=corners[i];var b=corners[(i+3)%4]-a;var c=corners[(i+1)%4]-a;
                Handles.DrawAAPolyLine(3,a+b.normalized*Mathf.Min(12,b.magnitude*.25f),a,a+c.normalized*Mathf.Min(12,c.magnitude*.25f));
            }
            if(hatch){
                Handles.color=new Color(0,1,1,.45f);
                for(float t=0;t<rect.width+rect.height;t+=9){
                    float x0=Mathf.Max(0,t-rect.height),x1=Mathf.Min(rect.width,t);
                    Handles.DrawAAPolyLine(1,new Vector3(rect.x+x0,rect.y+t-x0),new Vector3(rect.x+x1,rect.y+t-x1));
                }
            }
            Handles.color=previous;
        }
        void DrawPaintBoxes(Rect r,WorkshopGeometry.Pick hover,Func<Vector3,Vector3> project){
            if(Event.current.type!=EventType.Repaint||geometry==null)return;
            var picks=paintingStroke?stroke:new List<WorkshopGeometry.Pick>{hover};
            GUI.BeginGroup(r);Handles.BeginGUI();
            try{
                // Group the selected tile triangles once, even for a full plot drag.
                var byCell=new Dictionary<object,List<WorkshopGeometry.Triangle>>();
                if(picks.Count>0&&picks[0].wall==null)foreach(var t in geometry.picks){
                    var key=(object)t.pick.floor??t.pick.ground;
                    if(key==null||(paintingStroke?!paintCells.Contains(key):!SamePaint(t.pick,hover)))continue;
                    if(!byCell.TryGetValue(key,out var list))byCell[key]=list=new List<WorkshopGeometry.Triangle>();
                    list.Add(t);
                }
                foreach(var pick in picks){
                    if(pick.wall==null&&pick.floor==null&&pick.ground==null)continue;
                    // Count shared coplanar edges in model space. Keep creases and perimeter edges.
                    var edges=new Dictionary<(Vector3,Vector3),Vector3>();
                    void Edge(Vector3 a,Vector3 b,Vector3 normal){
                        if(edges.TryGetValue((b,a),out var other)&&Vector3.Dot(other,normal)>.9999f)
                            edges.Remove((b,a));
                        else edges[(a,b)]=normal;
                    }
                    var triangles=geometry.picks;
                    if(pick.wall==null&&!byCell.TryGetValue((object)pick.floor??pick.ground,out triangles))continue;
                    foreach(var t in triangles){
                        if(t.pick.cap||!SamePaint(t.pick,pick))continue;
                        var n=Vector3.Cross(t.b-t.a,t.c-t.a).normalized;
                        Edge(t.a,t.b,n);Edge(t.b,t.c,n);Edge(t.c,t.a,n);
                    }
                    var previous=Handles.color;Handles.color=Color.cyan;
                    foreach(var edge in edges.Keys){
                        Vector2 a=(Vector2)project(edge.Item1)-r.position,b=(Vector2)project(edge.Item2)-r.position;
                        Handles.DrawAAPolyLine(2.5f,(Vector3)a,(Vector3)b);
                    }
                    Handles.color=previous;
                }
            }finally{Handles.EndGUI();GUI.EndGroup();}
        }
        void PaintInput(WorkshopGeometry.Pick pick,int control){
            if(!StrokeAllows(pick)||pick.wall==null&&pick.floor==null&&pick.ground==null)return;
            var e=Event.current;
            if(e.button!=0||!(e.type==EventType.MouseDown||paintingStroke&&e.type==EventType.MouseDrag))return;
            if(e.alt&&!paintingStroke)SamplePaint(pick);
            else if(!brush)status="Choose a paint material first.";
            else{
                if(!paintingStroke){
                    if(GUIUtility.hotControl!=0)return;
                    GUIUtility.keyboardControl=0;
                    strokeControl=GUIUtility.hotControl=control;
                    strokeTarget=pick;paintingStroke=true;
                    paintTopology=new WorkshopGeometry.ExteriorTopology(draft,draft.activeStorey);
                }
                if(strokeTarget.wall==null){
                    int x=strokeTarget.floor?.x??strokeTarget.ground.x,y=strokeTarget.floor?.y??strokeTarget.ground.y;
                    int u=pick.floor?.x??pick.ground.x,v=pick.floor?.y??pick.ground.y;
                    var extent=PaintExtent(x,y,u,v);
                    bool Inside(int i,int j)=>extent.Contains(new Vector2Int(i,j));
                    stroke.Clear();
                    if(strokeTarget.floor!=null){
                        foreach(var f in draft.floors)if(f!=null&&Inside(f.x,f.y)&&draft.HasFloorPanel(f))
                            stroke.Add(new WorkshopGeometry.Pick{floor=f});
                    }else foreach(var g in draft.plotItems)
                        if(g?.piece&&g.piece.layer==BuildingLayer.Ground&&Inside(g.x,g.y))
                            stroke.Add(new WorkshopGeometry.Pick{ground=g});
                    paintCells.Clear();
                    foreach(var cell in stroke)paintCells.Add((object)cell.floor??cell.ground);
                }else if(!stroke.Exists(p=>SamePaint(p,pick)))stroke.Add(pick);
            }
            e.Use();Repaint();
        }
        void OpeningTargets(WorkshopWall wall,WallFace face,int filter,Action<WorkshopGeometry.Pick> add){
            if(!wall.insertPrefab){
                if(filter==0||filter==2)add(new WorkshopGeometry.Pick{wall=wall,face=face,surface=WorkshopGeometry.Surface.Frame});
                if(filter==0||filter==3)add(new WorkshopGeometry.Pick{wall=wall,face=face,surface=WorkshopGeometry.Surface.Insert});
                return;
            }
            if(filter!=0&&filter!=2&&filter!=3)return;
            var parts=wall.insertPrefab.GetComponentsInChildren<MeshRenderer>(true);
            for(int i=0;i<parts.Length;i++){
                var mesh=parts[i].GetComponent<MeshFilter>()?.sharedMesh;
                if(!mesh||!parts[i].enabled)continue;
                int count=Mathf.Min(mesh.subMeshCount,parts[i].sharedMaterials.Length);
                for(int j=0;j<count;j++)add(new WorkshopGeometry.Pick{wall=wall,face=face,surface=WorkshopGeometry.Surface.Insert,imported=true,renderer=i,slot=j});
            }
        }
        WorkshopGeometry.Pick PlanPick(Vector2 point){
            var edge=NearestEdge(point);
            var wall=draft.FindWall(edge.x,edge.y,edge.vertical);
            var cell=Cell(point);
            var hits=new System.Collections.Generic.List<WorkshopGeometry.Pick>();
            void Add(WorkshopGeometry.Pick p){if(VisiblePick(p)&&StrokeAllows(p)&&!hits.Contains(p))hits.Add(p);}
            float distance=Mathf.Abs(edge.vertical?point.x-edge.x:point.y-edge.y);
            if(wall!=null&&distance<=.26f&&paintTarget!=1){
                var w=WorkshopOpenings.OpeningAt(draft,wall,wall.vertical?point.y:point.x)??wall;
                void Face(WorkshopGeometry.Surface surface){
                    Add(new WorkshopGeometry.Pick{wall=w,surface=surface,face=edge.face});
                }
                if(paintTarget==0)Face(WorkshopGeometry.Surface.Shell);
                if(w.kind!=WallKind.Solid)OpeningTargets(draft.OpeningLeader(w),edge.face,paintTarget,Add);
                if(w.facade?.enabled==true&&(paintTarget==0||paintTarget==4))Face(WorkshopGeometry.Surface.Facade);
                if(paintTarget>=5){
                    w=WorkshopShopfront.Leader(draft,wall);
                    if(w?.shop!=null)Face((WorkshopGeometry.Surface)((int)WorkshopGeometry.Surface.ShopFascia+paintTarget-5));
                }
            }
            if(paintTarget<=1){
                var floor=draft.FindFloor(cell.x,cell.y);
                if(floor!=null&&draft.HasFloorPanel(floor))Add(new WorkshopGeometry.Pick{floor=floor});
                var ground=draft.plotItems.Find(x=>x?.piece&&x.piece.layer==BuildingLayer.Ground&&x.x==cell.x&&x.y==cell.y);
                if(ground!=null)Add(new WorkshopGeometry.Pick{ground=ground});
            }
            var result=hits.Count==0?default:hits[paintingStroke?0:CurrentHit(hits.Count)];
            return StrokeAllows(result)?result:default;
        }
        static Matrix4x4 GardenPose(OutdoorProp item)=>Matrix4x4.TRS(
            new Vector3(item.cell.x+.5f+item.offset.x,item.cell.y+.5f+item.offset.y,0),
            item.Orientation(0),item.prefab.transform.localScale);

        // Bound in model space first, then transform all corners. Rotations and offsets
        // must affect both the visible footprint and the picking volume.
        internal static Bounds ModelBox(GameObject model){
            if(!model)return new Bounds(Vector3.zero,Vector3.one);
            bool any=false;Bounds bounds=default;
            var inverse=model.transform.worldToLocalMatrix;
            foreach(var mf in model.GetComponentsInChildren<MeshFilter>(true)){
                if(!mf.sharedMesh||!mf.TryGetComponent<MeshRenderer>(out var mr)||!mr.enabled)continue;
                var matrix=inverse*mf.transform.localToWorldMatrix;
                var b=mf.sharedMesh.bounds;
                for(int k=0;k<8;k++){
                    var point=matrix.MultiplyPoint3x4(BoxCorner(b,k));
                    if(!any){bounds=new Bounds(point,Vector3.zero);any=true;}
                    bounds.Encapsulate(point);
                }
            }
            return any?bounds:new Bounds(Vector3.zero,Vector3.one);
        }
        static Vector3 BoxCorner(Bounds b,int k)=>new Vector3((k&1)==0?b.min.x:b.max.x,
            (k&2)==0?b.min.y:b.max.y,(k&4)==0?b.min.z:b.max.z);
        internal static float BoxDistance(Ray ray,Matrix4x4 pose,Bounds box){
            var inv=pose.inverse;
            var local=new Ray(inv.MultiplyPoint3x4(ray.origin),inv.MultiplyVector(ray.direction));
            if(!box.IntersectRay(local,out float distance))return float.PositiveInfinity;
            return Vector3.Distance(ray.origin,pose.MultiplyPoint3x4(local.GetPoint(distance)));
        }
        OutdoorProp gardenHover;
        WorkshopPlotItem furnitureHover;
        void HitObjects(Ray ray){
            gardenHover=null;furnitureHover=null;
            float best=float.PositiveInfinity;
            if(tool!=Tool.Select&&tool!=Tool.Erase&&tool!=Tool.Props&&tool!=Tool.Outdoor)return;
            if(Event.current.type!=EventType.MouseDown&&Event.current.type!=EventType.Repaint)return;
            if(threeD && geometry!=null&&geometry.Raycast(ray,out var obstruction,out float depth)
                &&obstruction.wall!=null)best=depth+.01f;
            if(Visible(Tool.Outdoor)&&draft.activeStorey==0&&draft.outdoorProps!=null&&(tool==Tool.Outdoor||tool==Tool.Select||tool==Tool.Erase))
                foreach(var prop in draft.outdoorProps){
                    if(prop==null||!prop.prefab)continue;
                    float t=BoxDistance(ray,GardenPose(prop),ModelBox(prop.prefab));
                    if(!threeD){
                        var centre=(Vector2)prop.cell+Vector2.one*.5f+prop.offset;
                        float distance=Vector2.Distance(centre,ray.origin);
                        if(distance<.24f)t=distance;
                        else if(!float.IsInfinity(t)&&t<float.MaxValue)t=1+distance;
                    }
                    if(t<best){gardenHover=prop;best=t;}
                }
            if(tool==Tool.Outdoor&&propAction==PropAction.Place&&!Selecting&&!layerErase&&!Event.current.shift&&gardenBrush.prefab&&gardenHover!=null){
                var ground=threeD?PreviewPoint(ray):(Vector2)ray.origin;
                if(Slot(gardenHover)!=HalfCell(ground))gardenHover=null;
            }
            if(!Visible(Tool.Props)||tool!=Tool.Props&&tool!=Tool.Select&&tool!=Tool.Erase)return;
            foreach(var item in draft.plotItems){
                if(item==null||!item.piece||item.piece.layer!=BuildingLayer.Props)continue;
                float t=BoxDistance(ray,item.prefab?WorkshopGeometry.PropMatrix(item):WorkshopGeometry.PlaceholderMatrix(item),ModelBox(item.prefab));
                if(t<best){gardenHover=null;furnitureHover=item;best=t;}
            }
        }
        void DrawEditFeedback(Rect view,Func<Vector3,Vector3> project,Vector2 point,bool inside){
            if(Event.current.type!=EventType.Repaint)return;
            GUI.BeginGroup(view);Handles.BeginGUI();var old=Handles.color;
            try{
                Vector3 Screen(Vector3 p){var s=project(p);return new Vector3(s.x-view.x,s.y-view.y,0);}
                void Line(Vector3 a,Vector3 b,float width)=>Handles.DrawAAPolyLine(width,Screen(a),Screen(b));
                void Outline(Bounds box,Matrix4x4 matrix,bool selected,bool hover){
                    if(threeD&&!selected&&!hover)return;
                    Handles.color=hover&&(layerErase||tool==Tool.Erase||Event.current.shift)?Color.red:
                        selected?Color.cyan:hover?Color.yellow:new Color(.7f,.92f,.8f,.65f);
                    for(int k=0;k<8;k++){
                        var a=matrix.MultiplyPoint3x4(BoxCorner(box,k));
                        for(int bit=1;bit<=4;bit*=2)if((k&bit)==0)
                            Line(a,matrix.MultiplyPoint3x4(BoxCorner(box,k|bit)),selected?5:2.5f);
                        if(selected||hover)Handles.DrawSolidDisc(Screen(a),Vector3.forward,selected?7:4);
                    }
                }
                if(inside&&tool==Tool.Select&&globalHits.Count>0){
                    var h=globalHits[CurrentHit(globalHits.Count)];
                    if(h.layer==Tool.Roof&&h.index>=0&&h.index<draft.RoofSections.Count){
                        var region=draft.RoofSections[h.index].rect;
                        Outline(new Bounds(new Vector3(region.center.x,region.center.y,-draft.wallHeight),
                            new Vector3(region.width,region.height,.04f)),Matrix4x4.identity,false,true);
                    }else if(h.layer==Tool.Boundaries&&h.index>=0&&h.index<Boundaries.Count){
                        var b=Boundaries[h.index];
                        var mid=((Vector2)b.Start+b.End)*.5f;
                        var dims=b.vertical?new Vector3(.15f,b.span,1):new Vector3(b.span,.15f,1);
                        if(b.kind==BoundaryKind.Bollard){mid=(Vector2)b.Start+Vector2.one*.5f;dims=new Vector3(.3f,.3f,1);}
                        Outline(new Bounds(new Vector3(mid.x,mid.y,-.5f),dims),Matrix4x4.identity,false,true);
                    }
                }
                if(Visible(Tool.Outdoor)&&draft.activeStorey==0&&draft.outdoorProps!=null)foreach(var item in draft.outdoorProps){
                    if(item==null||!item.prefab||threeD&&item!=gardenSelection&&item!=gardenHover)continue;
                    Outline(ModelBox(item.prefab),GardenPose(item),item==gardenSelection,inside&&item==gardenHover);
                }
                if(Visible(Tool.Props)&&(SelectedProp!=null||furnitureHover!=null||!threeD))foreach(var item in draft.plotItems){
                    if(item==null||!item.piece||item.piece.layer!=BuildingLayer.Props)continue;
                    Outline(ModelBox(item.prefab),item.prefab?WorkshopGeometry.PropMatrix(item):WorkshopGeometry.PlaceholderMatrix(item),
                        item==SelectedProp,inside&&item==furnitureHover);
                }
                float z=tool==Tool.Roof?-draft.wallHeight:tool==Tool.Ground?(draft.activeStorey==0?.013f:-.001f):0;
                if(Visible(Tool.SurfaceMask)&&threeD&&(tool==Tool.SurfaceMask||draft.rearGardenMask&&(tool==Tool.Outdoor||tool==Tool.Boundaries))){
                    int m=BuildingSurfaceMaskCell.Margin;
                    for(int x=-m;x<draft.width+m;x++)for(int y=-m;y<draft.depth+m;y++){
                        if(!MaskCell(new Vector2Int(x,y))||tool!=Tool.SurfaceMask&&!BuildingSurfaceMaskCell.RearCell(x,y,draft.width,draft.depth,draft.roadFrontage))continue;
                        var tile=draft.surfaceMask?.Find(t=>t!=null&&t.x==x&&t.y==y);
                        var tint=tile?.surface?tile.surface.placeholder:Color.gray;tint.a=.65f;
                        Handles.DrawSolidRectangleWithOutline(new[]{Screen(new Vector3(x,y)),Screen(new Vector3(x+1,y)),Screen(new Vector3(x+1,y+1)),Screen(new Vector3(x,y+1))},tint,Color.white);
                    }
                }
                if(tool!=Tool.Paint&&!threeD&&selectedGround!=null)Outline(new Bounds(new Vector3(selectedGround.x+.5f,selectedGround.y+.5f),new Vector3(1,1,0)),Matrix4x4.identity,true,false);
                if(tool!=Tool.Paint&&!threeD&&SelectedFloor!=null)Outline(new Bounds(new Vector3(selectedX+.5f,selectedY+.5f),new Vector3(1,1,0)),Matrix4x4.identity,true,false);
                if(RotatingProp&&gardenSelection!=null)TurnRing(Screen(PropPivot));
                if(Selecting||RotatingProp||tool==Tool.Paint)return;
                if(tool==Tool.Props&&furnitureAction==PropAction.Move&&dragging&&grabbedFurniture!=null&&inside){
                    var item=grabbedFurniture;
                    var pose=item.prefab?WorkshopGeometry.PropMatrix(item):WorkshopGeometry.PlaceholderMatrix(item);
                    var move=(Vector2)(Cell(point)-grabCell);
                    Outline(ModelBox(item.prefab),Matrix4x4.Translate(move)*pose,false,true);
                    return;
                }
                if(inside&&dragging&&propAction==PropAction.Move&&grabbedOutdoor!=null&&!dragErase){
                    var moved=grabbedOutdoor.Copy();
                    SnapOutdoor(moved,MoveSlot(moved,point));
                    Outline(ModelBox(moved.prefab),GardenPose(moved),false,true);
                    return;
                }
                if(inside&&tool==Tool.Outdoor&&propAction==PropAction.Place&&!selectOnly&&!layerErase&&gardenBrush.prefab&&gardenHover==null&&
                    FreeOutdoor(HalfCell(point))){
                    var ghost=gardenBrush.Copy();SnapOutdoor(ghost,HalfCell(point));
                    Outline(ModelBox(ghost.prefab),GardenPose(ghost),false,true);
                }
                if(tool==Tool.Outdoor||threeD&&tool!=Tool.Boundaries&&tool!=Tool.Exterior&&tool!=Tool.Interior&&tool!=Tool.Party&&tool!=Tool.Floor&&tool!=Tool.Ground)return;
                if(!inside||point.x<EditRect.xMin-.15f||point.y<EditRect.yMin-.15f||point.x>EditRect.xMax+.15f||point.y>EditRect.yMax+.15f)return;
                Handles.color=layerErase||tool==Tool.Erase||Event.current.shift||dragging&&dragErase?Color.red:Color.yellow;
                if(tool==Tool.Interior||tool==Tool.Party||tool==Tool.Exterior||tool==Tool.Boundaries||
                    tool==Tool.Door||tool==Tool.Window||tool==Tool.Anchor||tool==Tool.Entrance||tool==Tool.Access){
                    var start=dragging?dragEdge:tool==Tool.Boundaries?BoundaryTarget(point):NearestEdge(point);
                    foreach(var a in Run(start,point)){
                        var from=new Vector3(a.x,a.y);
                        var to=from+(a.vertical?Vector3.up:Vector3.right);
                        if(threeD&&tool!=Tool.Access){
                            var rise=Vector3.back*(tool==Tool.Boundaries?1:draft.wallHeight);
                            var tint=Handles.color;tint.a=.18f;
                            Handles.DrawSolidRectangleWithOutline(new[]{Screen(from),Screen(to),Screen(to+rise),Screen(from+rise)},tint,Handles.color);
                        }else Line(from,to,4);
                    }
                }else if(tool==Tool.Corner){
                    Handles.DrawSolidDisc(Screen(new Vector3(Mathf.Round(point.x),Mathf.Round(point.y))),Vector3.forward,6);
                }else if(tool!=Tool.SurfaceMask){
                    var c=Cell(point);var rect=dragging?DragRect(point):new RectInt(c,Vector2Int.one);
                    if(threeD){
                        var tint=Handles.color;tint.a=.2f;
                        Handles.DrawSolidRectangleWithOutline(new[]{Screen(new Vector3(rect.xMin,rect.yMin,z)),Screen(new Vector3(rect.xMax,rect.yMin,z)),
                            Screen(new Vector3(rect.xMax,rect.yMax,z)),Screen(new Vector3(rect.xMin,rect.yMax,z))},tint,Handles.color);
                    }else Outline(new Bounds(new Vector3(rect.center.x,rect.center.y,z),new Vector3(rect.width,rect.height,0)),Matrix4x4.identity,false,true);
                }
            }finally{Handles.color=old;Handles.EndGUI();GUI.EndGroup();}
        }

        void GridInput(Vector2 point,bool inside,int control){
            var ev=Event.current;
            if(tool==Tool.SurfaceMask){MaskInput(point,inside,control);return;}
            if(tool==Tool.Paint){
                if(inside&&point.x>=0&&point.y>=0&&point.x<=draft.width&&point.y<=draft.depth)PaintInput(PlanPick(point),control);
                return;
            }
            if(ev.type==EventType.MouseDown&&ev.button==0&&inside&&GUIUtility.hotControl==0){
                bool box=tool==Tool.Boundaries&&boundaryAction==BoundaryAction.Select&&!layerErase;
                if(!box&&gardenHover==null&&furnitureHover==null&&
                    (point.x<EditRect.xMin-.15f||point.y<EditRect.yMin-.15f||point.x>EditRect.xMax+.15f||point.y>EditRect.yMax+.15f))return;
                GUI.FocusControl(null);
                dragEdge=tool==Tool.Boundaries?BoundaryTarget(point):NearestEdge(point);
                dragFace=dragEdge.face;dragCell=grabCell=Cell(point);boundaryStart=point;boundaryShift=ev.shift;
                dragErase=!Selecting&&(layerErase||(ev.shift&&!box&&tool!=Tool.Outdoor)||tool==Tool.Erase);
                grabbedOutdoor=priorBrush!=null&&tool==Tool.Outdoor?null:gardenHover;
                if(tool==Tool.Outdoor&&propAction==PropAction.Move&&grabbedOutdoor!=null){
                    ClearSelection();gardenSelection=grabbedOutdoor;
                }
                grabbedFurniture=furnitureHover;grabbedAnchor=null;
                if(Visible(Tool.Anchor)&&!threeD&&(tool==Tool.Anchor||tool==Tool.Select||tool==Tool.Erase)){
                    float best=.19f;
                    foreach(var a in draft.anchors){
                        if(a==null||draft.FindWall(a.x,a.y,a.vertical)==null)continue;
                        var delta=Vector2.Distance(point,WorkshopGeometry.AttachmentPosition(draft,a));
                        if(delta<best){grabbedAnchor=a;best=delta;}
                    }
                }
                dragging=true;dragControl=control;GUIUtility.hotControl=control;ev.Use();Repaint();
            }else if(dragging&&GUIUtility.hotControl==dragControl&&ev.type==EventType.MouseDrag){ev.Use();Repaint();}
            else if(dragging&&GUIUtility.hotControl==dragControl&&ev.type==EventType.MouseUp&&ev.button==0){
                dragging=false;GUIUtility.hotControl=0;
                if(inside)FinishGrid(point);
                ev.Use();Repaint();
            }
        }
        void FinishGrid(Vector2 point){
            var delta=Selecting||tool==Tool.Props&&furnitureAction!=PropAction.Move?Vector2Int.zero:Cell(point)-grabCell;
            if(grabbedAnchor!=null){
                if(dragErase)RemoveAnchor(grabbedAnchor);else SelectAnchor(grabbedAnchor);
                return;
            }
            if(grabbedOutdoor!=null&&!(tool==Tool.Erase&&eraseFloor)){
                if(tool==Tool.Select){SwitchTool(Tool.Outdoor);PropMode(PropAction.Select); }
                ApplyOutdoor(point,grabbedOutdoor);
                return;
            }
            if(grabbedFurniture!=null&&!(tool==Tool.Erase&&eraseFloor)){
                var item=grabbedFurniture;
                if(dragErase){RemoveProp(item);return;}
                ReleaseMaterialInspector();
                if(tool==Tool.Props&&furnitureAction==PropAction.Rotate){
                    int next=(item.rotation+1)&3;
                    if(FurnitureFits(item,new Vector2Int(item.x,item.y),next,item.prefab)){
                        Change("Rotate furniture");item.rotation=next;SelectProp(item);
                    }
                    return;
                }
                var dest=new Vector2Int(item.x,item.y)+delta;
                if(delta!=Vector2Int.zero){
                    if(!InsidePlot(dest)||FindProp(dest.x,dest.y)!=null){status="Choose a free cell inside the plot.";return;}
                    if(!FurnitureFits(item,dest,item.rotation,item.prefab))return;
                    Change("Move furniture");item.x=dest.x;item.y=dest.y;
                }
                SelectProp(item);return;
            }
            if(selectOnly&&!dragErase&&!ObjectLayer){
                ReleaseMaterialInspector();
                if(tool==Tool.Ground&&draft.activeStorey==0)SelectGround(dragCell);
                else if(tool==Tool.Floor||tool==Tool.Ground)Select(draft.FindFloor(dragCell.x,dragCell.y));
                else{
                    var wall=draft.FindWall(dragEdge.x,dragEdge.y,dragEdge.vertical);
                    if(wall!=null){
                        var opening=WorkshopOpenings.OpeningAt(draft,wall,wall.vertical?point.y:point.x);
                        if(tool==Tool.Door||tool==Tool.Window){
                            if(opening==null||opening.kind!=(tool==Tool.Door?WallKind.Door:WallKind.Window))wall=null;
                            else wall=opening;
                        }else if(!Visible(WallLayer(wall))||WallLayer(wall)!=tool)wall=null;
                    }
                    Select(wall);
                    selectedFace=dragFace;
                }
                return;
            }
            if(selectOnly&&ObjectLayer&&!dragErase){
                gardenSelection=null;ClearSelection();return;
            }
            if(tool==Tool.Props&&!dragErase&&furnitureAction!=PropAction.Place)return;
            ApplyPlan(point);
        }
        bool FurnitureFits(WorkshopPlotItem item,Vector2Int dest,int rotation,GameObject model){
            var probe=Instantiate(draft);
            try{
                probe.activeStorey=draft.activeStorey;
                var p=probe.plotItems[draft.plotItems.IndexOf(item)];
                p.x=dest.x;p.y=dest.y;p.rotation=rotation;p.prefab=model;
                var reason=WorkshopAssets.Validate(probe);
                if(reason==null)return true;
                status=reason;return false;
            }finally{DestroyImmediate(probe);}
        }
        bool InsidePlot(Vector2Int cell)=>cell.x>=0&&cell.y>=0&&cell.x<draft.width&&cell.y<draft.depth;
        bool GridTool=>!(selectOnly&&!ObjectLayer&&tool!=Tool.Floor&&tool!=Tool.Ground)&&tool!=Tool.Paint&&tool!=Tool.Select&&tool!=Tool.Door&&tool!=Tool.Window&&
            tool!=Tool.Anchor&&(tool!=Tool.Erase||eraseFloor);
        Vector2 PreviewPoint(Ray ray){
            float z=tool==Tool.Roof?-draft.wallHeight:tool==Tool.Ground?(draft.activeStorey==0?.013f:-.001f):0;
            var plane=new Plane(Vector3.forward,new Vector3(0,0,z));
            return plane.Raycast(ray,out float depth)?(Vector2)ray.GetPoint(depth):new Vector2(-100,-100);
        }
    }
}
