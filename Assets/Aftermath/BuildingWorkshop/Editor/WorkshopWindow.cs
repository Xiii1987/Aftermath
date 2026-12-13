using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Aftermath.Buildings;
using Object=UnityEngine.Object;
namespace Aftermath.BuildingWorkshop.Editor
{
    public sealed class WorkshopWindow : EditorWindow
    {
        enum Tool { Select, Exterior, Interior, Door, Window, Floor, Paint, Anchor, Entrance, Erase, Access, Ground, Props, Roof, Party }
        [SerializeField] WorkshopDesign draft,source;
        [SerializeField] Tool tool=Tool.Exterior;
        [SerializeField] bool threeD,eraseFloor,collider;
        [SerializeField] int newWidth=8,newDepth=10,selectedX=-1,selectedY=-1,selectedAnchor=-1;
        [SerializeField] bool selectedVertical,selectedFloor;
        [SerializeField] Material brush;
        [SerializeField] BuildingPiece plotBrush;
        [SerializeField] GameObject propPrefab;
        [SerializeField] int propRotation;
        [SerializeField] bool allocationOpen=true;
        [SerializeField] float pitch=-60,yaw=-30,zoom=1;
        [SerializeField] Vector2 scrollLeft,scrollRight;
        [SerializeField] bool dirty;
        string status="Create a design or load a saved one.";
        PreviewRenderUtility preview;WorkshopGeometry.Result geometry;bool rebuild=true;
        bool dragging;int dragControl;Vector2Int dragCell;Edge dragEdge;WallFace dragFace;
        struct Edge {internal int x,y;internal bool vertical;internal WallFace face;}
        [MenuItem("Aftermath/Building Workshop",false,5)] public static void Open(){var w=GetWindow<WorkshopWindow>("Building Workshop");w.minSize=new Vector2(850,520);w.Show();}
        void OnEnable(){minSize=new Vector2(850,520);Undo.undoRedoPerformed+=OnUndo;saveChangesMessage="Save the editable Building Workshop design before closing?";hasUnsavedChanges=dirty;rebuild=true;}
        void OnDisable(){Undo.undoRedoPerformed-=OnUndo;geometry?.Dispose();geometry=null;preview?.Cleanup();preview=null;}
        void OnDestroy(){if(draft!=null&&!EditorUtility.IsPersistent(draft))DestroyImmediate(draft);}
        public override void SaveChanges(){if(!SaveDraft())throw new OperationCanceledException("Workshop design was not saved.");base.SaveChanges();}
        public override void DiscardChanges(){dirty=false;hasUnsavedChanges=false;base.DiscardChanges();}
        void OnUndo(){if(draft!=null){dirty=true;hasUnsavedChanges=true;}rebuild=true;Repaint();}
        void Change(string name){Undo.RegisterCompleteObjectUndo(draft,name);dirty=true;hasUnsavedChanges=true;rebuild=true;Repaint();}
        bool Confirm()=>!dirty||EditorUtility.DisplayDialog("Unsaved workshop design","Discard unsaved design changes?","Discard","Keep editing");
        void ClearSelection(){selectedX=selectedY=selectedAnchor=-1;selectedFloor=false;}
        void SetDraft(WorkshopDesign d,WorkshopDesign saved){if(draft!=null&&!EditorUtility.IsPersistent(draft))DestroyImmediate(draft);draft=d;draft.hideFlags=HideFlags.HideAndDontSave;source=saved;ClearSelection();if(draft.paintPalette==null)draft.paintPalette=new List<Material>();if(draft.plotItems==null)draft.plotItems=new List<WorkshopPlotItem>();if(draft.roofExcluded==null)draft.roofExcluded=new List<Vector2Int>();brush=draft.plaster;dirty=false;hasUnsavedChanges=false;rebuild=true;zoom=1;yaw=-30;pitch=-60;}
        void New(bool example){if(!Confirm())return;var d=CreateInstance<WorkshopDesign>();try{WorkshopAssets.Defaults(d);d.width=Mathf.Clamp(newWidth,1,40);d.depth=Mathf.Clamp(newDepth,1,40);if(example)Example(d);SetDraft(d,null);dirty=true;hasUnsavedChanges=true;status=example?"Example terrace created. Edit, paint and bake it.":"New empty design.";}catch(Exception ex){DestroyImmediate(d);Report(ex);}}
        static void Example(WorkshopDesign d){d.buildingName="Example British Terrace";d.width=5;d.depth=10;for(int y=0;y<10;y++)for(int x=0;x<5;x++)d.floors.Add(new WorkshopFloor{x=x,y=y,material=d.floor});
            void W(int x,int y,bool v,bool ext,WallKind kind=WallKind.Solid,bool brickA=true){d.walls.Add(new WorkshopWall{x=x,y=y,vertical=v,exterior=ext,kind=kind,faceA=ext&&brickA?d.brick:d.plaster,faceB=ext&&!brickA?d.brick:d.plaster,cap=d.cap});}
            for(int x=0;x<5;x++){W(x,0,false,true,x==1?WallKind.Door:x==3?WallKind.Window:WallKind.Solid,false);W(x,10,false,true,x==1?WallKind.Door:x==3?WallKind.Window:WallKind.Solid);}
            for(int y=0;y<10;y++){W(0,y,true,true);W(5,y,true,true,WallKind.Solid,false);}
            for(int y=0;y<5;y++)W(2,y,true,false,y==2?WallKind.Door:WallKind.Solid);
            for(int x=0;x<5;x++)W(x,5,false,false,x==1||x==3?WallKind.Door:WallKind.Solid);
            d.hasEntrance=true;d.entranceX=1;d.entranceY=0;d.entranceOutside=WallFace.B;d.anchors.Add(new WorkshopAnchor{x=3,y=0,face=WallFace.A,label="Front radiator",type="Radiator",height=.4f});}
        void Load(WorkshopDesign saved){if(saved==null||saved==source||!Confirm())return;SetDraft(Instantiate(saved),saved);if(draft.plaster==null){WorkshopAssets.Defaults(draft);dirty=true;hasUnsavedChanges=true;}status="Loaded "+saved.buildingName;}
        void Report(Exception ex){status=ex.Message;Debug.LogException(ex);}
        bool SaveDraft(){if(draft==null)return false;try{var saved=WorkshopAssets.Save(draft,source);if(saved==null)return false;source=saved;draft.worldTemplate=saved.worldTemplate;draft.lastBakedPrefab=saved.lastBakedPrefab;draft.preserveImportedLayout=saved.preserveImportedLayout;draft.importedLayoutHash=saved.importedLayoutHash;dirty=false;hasUnsavedChanges=false;status="Saved editable design: "+AssetDatabase.GetAssetPath(source);return true;}catch(Exception ex){Report(ex);return false;}}
        void Bake(){if(!SaveDraft())return;try{var prefab=WorkshopAssets.Bake(draft,collider);draft.lastBakedPrefab=prefab;source.lastBakedPrefab=prefab;EditorUtility.SetDirty(source);AssetDatabase.SaveAssets();Selection.activeObject=prefab;EditorGUIUtility.PingObject(prefab);
            try{var published=WorkshopWorldLibrary.Publish(source);draft.worldTemplate=published;draft.preserveImportedLayout=source.preserveImportedLayout;draft.importedLayoutHash=source.importedLayoutHash;status="Baked and published: "+published.displayName;}catch(Exception ex){status="Prefab baked, NOT published: "+ex.Message;Debug.LogWarning(status);}}catch(Exception ex){Report(ex);}}
        void OnGUI(){if(EditorApplication.isPlayingOrWillChangePlaymode){EditorGUILayout.HelpBox("Exit Play Mode to use the Building Workshop.",MessageType.Info);return;}
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);GUILayout.Label("AFTERMATH / BUILDING WORKSHOP",EditorStyles.boldLabel);GUILayout.FlexibleSpace();GUILayout.Label(dirty?"Unsaved design":"Saved / no changes",EditorStyles.miniLabel);using(new EditorGUI.DisabledScope(draft==null)){if(GUILayout.Button("Save design",EditorStyles.toolbarButton))SaveDraft();if(GUILayout.Button("Bake / publish",EditorStyles.toolbarButton))Bake();}EditorGUILayout.EndHorizontal();
            EditorGUILayout.BeginHorizontal();DrawLeft();EditorGUILayout.BeginVertical(GUILayout.ExpandWidth(true));if(draft==null)EditorGUILayout.HelpBox("Create a new plot or the example terrace. Bake and publish a reachable design to make it available in the World Builder.",MessageType.Info);else DrawCentre();EditorGUILayout.EndVertical();DrawRight();EditorGUILayout.EndHorizontal();EditorGUILayout.HelpBox(status,MessageType.None);
        }
        void DrawLeft(){EditorGUILayout.BeginVertical(GUILayout.Width(215));scrollLeft=EditorGUILayout.BeginScrollView(scrollLeft);EditorGUILayout.LabelField("DESIGNS",EditorStyles.boldLabel);newWidth=EditorGUILayout.IntSlider("New width",newWidth,1,40);newDepth=EditorGUILayout.IntSlider("New depth",newDepth,1,40);if(GUILayout.Button("New empty building"))New(false);if(GUILayout.Button("Create example terrace"))New(true);var next=(WorkshopDesign)EditorGUILayout.ObjectField("Load design",source,typeof(WorkshopDesign),false);if(next!=null&&next!=source)Load(next);
            if(draft!=null){if(GUILayout.Button("Save as new design")){var previous=source;source=null;if(!SaveDraft())source=previous;}EditorGUILayout.Space();EditorGUILayout.LabelField("CONSTRUCTION",EditorStyles.boldLabel);
                foreach(Tool t in Enum.GetValues(typeof(Tool))){var old=GUI.backgroundColor;if(tool==t)GUI.backgroundColor=new Color(.45f,.8f,.75f);if(GUILayout.Button(t==Tool.Exterior?"Exterior wall":t==Tool.Interior?"Interior wall":t==Tool.Party?"Party wall":t==Tool.Anchor?"Wall attachment":t==Tool.Entrance?"Road entrance":t.ToString()))tool=t;GUI.backgroundColor=old;}
                if(tool==Tool.Erase)eraseFloor=EditorGUILayout.Toggle("Erase floors",eraseFloor);
                if(tool==Tool.Ground||tool==Tool.Props){
                    plotBrush=(BuildingPiece)EditorGUILayout.ObjectField("Logical piece",plotBrush,typeof(BuildingPiece),false);
                    if(tool==Tool.Props){propPrefab=(GameObject)EditorGUILayout.ObjectField("3D prop prefab",propPrefab,typeof(GameObject),false);propRotation=EditorGUILayout.IntSlider("Quarter turns",propRotation,0,3);}
                    EditorGUILayout.HelpBox("Click or drag on cells. Shift-click/drag removes items on this layer.",MessageType.None);
                }
                if(tool==Tool.Roof)EditorGUILayout.HelpBox("Click a floor cell to include/exclude its roof.",MessageType.None);
                if(tool==Tool.Access)EditorGUILayout.HelpBox("Select a cell on the road-facing plot edge.",MessageType.None);
                EditorGUILayout.Space();EditorGUILayout.LabelField("MATERIAL PALETTE",EditorStyles.boldLabel);brush=(Material)EditorGUILayout.ObjectField("Brush",brush,typeof(Material),false);if(draft.paintPalette!=null)foreach(var m in draft.paintPalette){if(m==null)continue;EditorGUILayout.BeginHorizontal();var r=GUILayoutUtility.GetRect(18,18,GUILayout.Width(18));if(Event.current.type==EventType.Repaint)EditorGUI.DrawRect(r,ColorOf(m,Color.gray));if(GUILayout.Button(m.name,EditorStyles.miniButton)){brush=m;tool=Tool.Paint;}EditorGUILayout.EndHorizontal();}
                using(new EditorGUI.DisabledScope(brush==null||draft.paintPalette.Contains(brush)))if(GUILayout.Button("Add brush to palette")){Change("Add material");draft.paintPalette.Add(brush);}if(GUILayout.Button("Create material asset")){try{WorkshopAssets.Folder(WorkshopAssets.Root+"/Materials");string p=EditorUtility.SaveFilePanelInProject("New material","New Surface","mat","Choose a material name",WorkshopAssets.Root+"/Materials");if(!string.IsNullOrEmpty(p)){if(AssetDatabase.LoadMainAssetAtPath(p)!=null||System.IO.File.Exists(p))throw new InvalidOperationException("Choose an unused material filename.");var shader=Shader.Find("Universal Render Pipeline/Unlit")??Shader.Find("Unlit/Color");if(shader==null)throw new InvalidOperationException("Unlit shader unavailable.");var m=new Material(shader);AssetDatabase.CreateAsset(m,p);Change("Add material");draft.paintPalette.Add(m);brush=m;Selection.activeObject=m;AssetDatabase.SaveAssets();}}catch(Exception ex){Report(ex);}}
            }EditorGUILayout.EndScrollView();EditorGUILayout.EndVertical();}
        void DrawCentre(){EditorGUILayout.BeginHorizontal();threeD=GUILayout.Toolbar(threeD?1:0,new[]{"Floor plan","3D preview"})==1;if(GUILayout.Button("Undo",GUILayout.Width(48)))Undo.PerformUndo();if(GUILayout.Button("Redo",GUILayout.Width(48)))Undo.PerformRedo();EditorGUILayout.EndHorizontal();if(threeD){EditorGUILayout.BeginHorizontal();if(GUILayout.Button("Game angle 30° / 30°")){pitch=-60;yaw=-30;zoom=1;}if(GUILayout.Button("Top")){pitch=0;yaw=0;zoom=1;}GUILayout.EndHorizontal();}GUILayout.Label(threeD?"Left: select / paint visible surface • Right drag: orbit • Wheel: zoom":"Click just outside edge for brick side • Drag along edge for walls • Drag rectangle for floors • Click either side to paint",EditorStyles.wordWrappedMiniLabel);Rect r=GUILayoutUtility.GetRect(200,10000,220,10000,GUILayout.ExpandWidth(true),GUILayout.ExpandHeight(true));if(threeD)DrawPreview(r);else DrawPlan(r);}
        static Color ColorOf(Material m,Color fallback){if(m==null)return fallback;if(m.HasProperty("_BaseColor"))return m.GetColor("_BaseColor");if(m.HasProperty("_Color"))return m.GetColor("_Color");return fallback;}
        Vector2 PlanPos(Rect b,float size,float x,float y)=>new Vector2(b.x+x*size,b.yMax-y*size);
        Vector2 GridPos(Rect b,float size,Vector2 p)=>new Vector2((p.x-b.x)/size,(b.yMax-p.y)/size);
        Edge NearestEdge(Vector2 p){float dx=Mathf.Abs(p.x-Mathf.Round(p.x)),dy=Mathf.Abs(p.y-Mathf.Round(p.y));bool vertical=dx<dy;int x=vertical?Mathf.Clamp(Mathf.RoundToInt(p.x),0,draft.width):Mathf.Clamp(Mathf.FloorToInt(p.x),0,draft.width-1);int y=vertical?Mathf.Clamp(Mathf.FloorToInt(p.y),0,draft.depth-1):Mathf.Clamp(Mathf.RoundToInt(p.y),0,draft.depth);return new Edge{x=x,y=y,vertical=vertical,face=(vertical?p.x<=x:p.y>=y)?WallFace.A:WallFace.B};}
        Vector2Int Cell(Vector2 p)=>new Vector2Int(Mathf.Clamp(Mathf.FloorToInt(p.x),0,draft.width-1),Mathf.Clamp(Mathf.FloorToInt(p.y),0,draft.depth-1));
        WorkshopWall SelectedWall=>draft==null||selectedFloor?null:draft.FindWall(selectedX,selectedY,selectedVertical);
        WorkshopFloor SelectedFloor=>draft==null||!selectedFloor?null:draft.FindFloor(selectedX,selectedY);
        void Select(WorkshopWall w){selectedFloor=false;selectedAnchor=-1;if(w==null){ClearSelection();return;}selectedX=w.x;selectedY=w.y;selectedVertical=w.vertical;}
        void Select(WorkshopFloor f){selectedFloor=true;selectedAnchor=-1;selectedX=f==null?-1:f.x;selectedY=f==null?-1:f.y;}
        void Paint(WorkshopGeometry.Pick p){if(brush==null){status="Choose a paint material first.";return;}if(p.wall!=null){Change("Paint wall surface");if(p.cap)p.wall.cap=brush;else if(p.face==WallFace.A)p.wall.faceA=brush;else p.wall.faceB=brush;Select(p.wall);}else if(p.floor!=null){Change("Paint floor");p.floor.material=brush;Select(p.floor);}}
        void DrawPlan(Rect outer){if(outer.width<20||outer.height<20)return;EditorGUI.DrawRect(outer,new Color(.18f,.20f,.21f));float size=Mathf.Min((outer.width-30)/draft.width,(outer.height-30)/draft.depth);if(size<1)return;Rect b=new Rect(outer.center.x-draft.width*size*.5f,outer.center.y-draft.depth*size*.5f,draft.width*size,draft.depth*size);
            Rect FloorRect(int x,int y)=>new Rect(b.x+x*size,b.yMax-(y+1)*size,size,size);
            void EdgeLine(Edge e,Color c,float width,float offset=0,float from=0,float to=1){var start=PlanPos(b,size,e.x,e.y);var dir=e.vertical?Vector2.up*-1:Vector2.right;var normal=e.vertical?Vector2.left:Vector2.up*-1;Handles.color=c;Handles.DrawAAPolyLine(width,start+dir*size*from+normal*offset,start+dir*size*to+normal*offset);}
            var ev=Event.current;int control=GUIUtility.GetControlID(FocusType.Passive,outer);if(ev.type==EventType.Repaint){EditorGUI.DrawRect(b,new Color(.28f,.31f,.31f));foreach(var item in draft.plotItems)if(item!=null&&item.piece!=null&&item.piece.layer==BuildingLayer.Ground)EditorGUI.DrawRect(FloorRect(item.x,item.y),item.piece.placeholderColor);foreach(var f in draft.floors)if(f!=null)EditorGUI.DrawRect(FloorRect(f.x,f.y),ColorOf(f.material!=null?f.material:draft.floor,new Color(.6f,.5f,.4f)));
                foreach(var item in draft.plotItems)if(item!=null&&item.piece!=null&&item.piece.layer==BuildingLayer.Props){var rr=FloorRect(item.x,item.y);rr.x+=size*.15f;rr.y+=size*.15f;rr.width*=.7f;rr.height*=.7f;EditorGUI.DrawRect(rr,item.piece.placeholderColor);}
                if(tool==Tool.Roof&&draft.roofEnabled)foreach(var floor in draft.floors)if(!draft.roofExcluded.Contains(new Vector2Int(floor.x,floor.y)))EditorGUI.DrawRect(FloorRect(floor.x,floor.y),new Color(.3f,.6f,.9f,.3f));
                if(BuildingTemplate.OnFrontage(draft.roadAccessCell,draft.width,draft.depth,draft.roadFrontage)){var rr=FloorRect(draft.roadAccessCell.x,draft.roadAccessCell.y);EditorGUI.DrawRect(new Rect(rr.x,rr.y,rr.width,3),Color.cyan);}
                Handles.BeginGUI();Handles.color=new Color(.1f,.12f,.12f,.45f);for(int x=0;x<=draft.width;x++)Handles.DrawLine(PlanPos(b,size,x,0),PlanPos(b,size,x,draft.depth));for(int y=0;y<=draft.depth;y++)Handles.DrawLine(PlanPos(b,size,0,y),PlanPos(b,size,draft.width,y));
                foreach(var w in draft.walls){if(w==null)continue;var e=new Edge{x=w.x,y=w.y,vertical=w.vertical};float thick=Mathf.Max(3,draft.Thickness(w)*size);if(w==SelectedWall)EdgeLine(e,Color.cyan,thick+5);EdgeLine(e,ColorOf(w.cap!=null?w.cap:draft.cap,Color.gray),thick);EdgeLine(e,ColorOf(w.faceA!=null?w.faceA:draft.plaster,Color.white),2,thick*.5f);EdgeLine(e,ColorOf(w.faceB!=null?w.faceB:draft.plaster,Color.white),2,-thick*.5f);if(w.kind!=WallKind.Solid){float half=(w.kind==WallKind.Door?draft.doorWidth:draft.windowWidth)*.5f;EdgeLine(e,w.kind==WallKind.Door?new Color(.92f,.68f,.3f):new Color(.25f,.8f,.95f),thick+1,0,.5f-half,.5f+half);}if(draft.IsEntrance(w)){var p=PlanPos(b,size,w.x+(w.vertical?0:.5f),w.y+(w.vertical?.5f:0));var n=(w.vertical?Vector2.left:Vector2.down)*(draft.entranceOutside==WallFace.A?1:-1);Handles.color=Color.green;Handles.DrawAAPolyLine(3,p,p+n*Mathf.Min(size*.5f,18));Handles.DrawSolidDisc(p+n*Mathf.Min(size*.5f,18),Vector3.forward,3);}}
                foreach(var a in draft.anchors){var w=draft.FindWall(a.x,a.y,a.vertical);if(w==null)continue;var p=WorkshopGeometry.AnchorPosition(draft,w,a.face,a.along,a.height);Handles.color=Color.cyan;Handles.DrawSolidDisc(PlanPos(b,size,p.x,p.y),Vector3.forward,3);}
                if(dragging){var p=GridPos(b,size,ev.mousePosition);if(tool==Tool.Floor||(tool==Tool.Erase&&eraseFloor)){var c=Cell(p);var a=FloorRect(Mathf.Min(c.x,dragCell.x),Mathf.Max(c.y,dragCell.y));a.width=(Mathf.Abs(c.x-dragCell.x)+1)*size;a.height=(Mathf.Abs(c.y-dragCell.y)+1)*size;EditorGUI.DrawRect(a,new Color(.3f,.9f,.85f,.3f));}else if(tool==Tool.Exterior||tool==Tool.Interior||tool==Tool.Party){foreach(var edge in Run(dragEdge,p))EdgeLine(edge,Color.cyan,4);}}
                Handles.EndGUI();if(SelectedFloor!=null){var rr=FloorRect(selectedX,selectedY);EditorGUI.DrawRect(new Rect(rr.x,rr.y,rr.width,2),Color.cyan);}}
            if(ev.type==EventType.MouseDown&&ev.button==0&&outer.Contains(ev.mousePosition)){var p=GridPos(b,size,ev.mousePosition);if(p.x<-.15f||p.y<-.15f||p.x>draft.width+.15f||p.y>draft.depth+.15f)return;GUI.FocusControl(null);dragEdge=NearestEdge(p);dragFace=dragEdge.face;dragCell=Cell(p);dragging=true;dragControl=control;GUIUtility.hotControl=control;ev.Use();Repaint();}
            else if(dragging&&GUIUtility.hotControl==dragControl&&ev.type==EventType.MouseDrag){ev.Use();Repaint();}
            else if(dragging&&GUIUtility.hotControl==dragControl&&ev.type==EventType.MouseUp&&ev.button==0){dragging=false;GUIUtility.hotControl=0;ApplyPlan(GridPos(b,size,ev.mousePosition));ev.Use();Repaint();}}
        IEnumerable<Edge> Run(Edge e,Vector2 p){int end=e.vertical?Mathf.Clamp(Mathf.FloorToInt(p.y),0,draft.depth-1):Mathf.Clamp(Mathf.FloorToInt(p.x),0,draft.width-1);int start=e.vertical?e.y:e.x;for(int i=Mathf.Min(start,end);i<=Mathf.Max(start,end);i++)yield return new Edge{x=e.vertical?e.x:i,y=e.vertical?i:e.y,vertical=e.vertical,face=e.face};}
        void ApplyPlan(Vector2 p){var e=dragEdge;var w=draft.FindWall(e.x,e.y,e.vertical);var f=draft.FindFloor(dragCell.x,dragCell.y);float dist=e.vertical?Mathf.Abs(p.x-e.x):Mathf.Abs(p.y-e.y);bool onWall=w!=null&&dist<=.32f;
            if(tool==Tool.Access){
                if(!BuildingTemplate.OnFrontage(dragCell,draft.width,draft.depth,draft.roadFrontage)){status="Access must be on the selected frontage.";return;}
                Change("Set road access");draft.roadAccessCell=dragCell;return;
            }
            if(tool==Tool.Roof){
                if(f==null){status="Draw a floor before adding roof coverage.";return;}
                Change("Edit roof coverage");draft.roofEnabled=true;if(!draft.roofExcluded.Remove(dragCell))draft.roofExcluded.Add(dragCell);return;
            }
            if(tool==Tool.Ground||tool==Tool.Props){
                var layer=tool==Tool.Ground?BuildingLayer.Ground:BuildingLayer.Props;bool erase=Event.current.shift;
                if(!erase&&(plotBrush==null||plotBrush.layer!=layer)){status="Choose a "+layer+" Building Piece.";return;}
                var end=Cell(p);Change("Edit logical plot items");
                for(int y=Mathf.Min(dragCell.y,end.y);y<=Mathf.Max(dragCell.y,end.y);y++)for(int x=Mathf.Min(dragCell.x,end.x);x<=Mathf.Max(dragCell.x,end.x);x++){
                    draft.plotItems.RemoveAll(item=>item!=null&&item.piece!=null&&item.x==x&&item.y==y&&item.piece.layer==layer);
                    if(!erase)draft.plotItems.Add(new WorkshopPlotItem{x=x,y=y,piece=plotBrush,rotation=layer==BuildingLayer.Props?propRotation:0,prefab=layer==BuildingLayer.Props?propPrefab:null});
                }return;
            }
            if(tool==Tool.Exterior||tool==Tool.Interior||tool==Tool.Party){Change("Draw wall run");foreach(var a in Run(e,p)){var found=draft.FindWall(a.x,a.y,a.vertical);if(found!=null)continue;bool ext=tool!=Tool.Interior;var v=new WorkshopWall{x=a.x,y=a.y,vertical=a.vertical,exterior=ext,partyWall=tool==Tool.Party,faceA=ext&&dragFace==WallFace.A?draft.brick:draft.plaster,faceB=ext&&dragFace==WallFace.B?draft.brick:draft.plaster,cap=draft.cap};draft.walls.Add(v);Select(v);}return;}
            if(tool==Tool.Floor||tool==Tool.Erase&&eraseFloor){var end=Cell(p);Change(tool==Tool.Floor?"Draw floor rectangle":"Erase floor rectangle");for(int y=Mathf.Min(dragCell.y,end.y);y<=Mathf.Max(dragCell.y,end.y);y++)for(int x=Mathf.Min(dragCell.x,end.x);x<=Mathf.Max(dragCell.x,end.x);x++){var old=draft.FindFloor(x,y);if(tool==Tool.Erase){if(old!=null)draft.floors.Remove(old);}else if(old==null)draft.floors.Add(new WorkshopFloor{x=x,y=y,material=draft.floor});}return;}
            if(tool==Tool.Select){if(onWall)Select(w);else Select(f);return;}
            if(tool==Tool.Paint){Paint(onWall?new WorkshopGeometry.Pick{wall=w,face=dragFace}:new WorkshopGeometry.Pick{floor=f});return;}
            if(w==null){status="Draw a wall on that grid edge first.";return;}
            if(tool==Tool.Door||tool==Tool.Window){if(w.partyWall){status="Party walls cannot have doors or windows.";return;}Change("Change wall opening");w.kind=tool==Tool.Door?WallKind.Door:WallKind.Window;w.insertPrefab=null;if(draft.IsEntrance(w)&&w.kind!=WallKind.Door)draft.hasEntrance=false;Select(w);}
            else if(tool==Tool.Erase){Change("Erase wall");draft.walls.Remove(w);draft.anchors.RemoveAll(a=>a.x==w.x&&a.y==w.y&&a.vertical==w.vertical);if(draft.IsEntrance(w))draft.hasEntrance=false;ClearSelection();}
            else if(tool==Tool.Anchor){Change("Add wall attachment");Select(w);draft.anchors.Add(new WorkshopAnchor{x=w.x,y=w.y,vertical=w.vertical,face=dragFace,along=Mathf.Clamp01(w.vertical?p.y-w.y:p.x-w.x)});selectedAnchor=draft.anchors.Count-1;}
            else if(tool==Tool.Entrance){if(w.kind!=WallKind.Door){status="Choose a door edge for the road entrance.";return;}Change("Set road entrance");draft.hasEntrance=true;draft.entranceX=w.x;draft.entranceY=w.y;draft.entranceVertical=w.vertical;draft.entranceOutside=dragFace;Select(w);}}
        void EnsureGeometry(){if(!rebuild&&geometry!=null)return;geometry?.Dispose();geometry=null;var error=WorkshopAssets.Validate(draft);if(error!=null){status=error;return;}geometry=WorkshopGeometry.Build(draft,draft.plaster);rebuild=false;}
        void DrawPreview(Rect r){if(r.width<8||r.height<8)return;try{EnsureGeometry();if(geometry==null)return;if(preview==null){preview=new PreviewRenderUtility();preview.camera.clearFlags=CameraClearFlags.Color;preview.camera.backgroundColor=new Color(.16f,.18f,.19f);preview.camera.nearClipPlane=.05f;preview.camera.farClipPlane=500;preview.camera.fieldOfView=60;preview.lights[0].intensity=1.25f;preview.lights[0].transform.rotation=Quaternion.Euler(35,25,0);preview.lights[1].intensity=.8f;preview.ambientColor=new Color(.65f,.65f,.65f);}
                var ev=Event.current;if(r.Contains(ev.mousePosition)){if(ev.type==EventType.ScrollWheel){zoom=Mathf.Clamp(zoom*Mathf.Exp(ev.delta.y*.09f),.2f,4);ev.Use();Repaint();}else if(ev.type==EventType.MouseDrag&&ev.button==1){yaw+=ev.delta.x*.6f;pitch=Mathf.Clamp(pitch+ev.delta.y*.5f,-75,75);ev.Use();Repaint();}}
                var rot=Quaternion.AngleAxis(yaw,Vector3.forward)*Quaternion.Euler(pitch,0,0);var center=new Vector3(draft.width*.5f,draft.depth*.5f,-draft.wallHeight*.3f);float aspect=r.width/r.height;float extent=Mathf.Sqrt(draft.width*draft.width+draft.depth*draft.depth+draft.wallHeight*draft.wallHeight)*.5f;float distance=(extent/Mathf.Tan(30*Mathf.Deg2Rad))*Mathf.Max(1,1/aspect)*zoom*1.2f;var pos=center-rot*Vector3.forward*distance;
                if(ev.type==EventType.MouseDown&&ev.button==0&&r.Contains(ev.mousePosition)){float x=((ev.mousePosition.x-r.x)/r.width*2-1)*aspect*Mathf.Tan(30*Mathf.Deg2Rad),y=(1-(ev.mousePosition.y-r.y)/r.height*2)*Mathf.Tan(30*Mathf.Deg2Rad);if(geometry.Raycast(new Ray(pos,rot*new Vector3(x,y,1).normalized),out var pick)){if(tool==Tool.Paint)Paint(pick);else if(pick.wall!=null)Select(pick.wall);else if(pick.floor!=null)Select(pick.floor);}ev.Use();Repaint();}
                if(ev.type!=EventType.Repaint)return;preview.BeginPreview(r,GUIStyle.none);Texture texture=null;try{preview.camera.transform.SetPositionAndRotation(pos,rot);preview.camera.aspect=aspect;
                void Draw(WorkshopGeometry.Part p){if(p==null||p.mesh==null)return;for(int i=0;i<p.mesh.subMeshCount;i++)if(p.materials[i]!=null)preview.DrawMesh(p.mesh,p.matrix,p.materials[i],i);}
                Draw(geometry.shell);foreach(var part in geometry.inserts)Draw(part);foreach(var custom in geometry.customs){var root=custom.prefab.transform;var scale=root.localScale;scale.z*=custom.depthScale;var matrix=Matrix4x4.TRS(custom.position,custom.rotation,scale);foreach(var mf in custom.prefab.GetComponentsInChildren<MeshFilter>(true)){var mr=mf.GetComponent<MeshRenderer>();if(mf.sharedMesh==null||mr==null)continue;var local=root.worldToLocalMatrix*mf.transform.localToWorldMatrix;var mats=mr.sharedMaterials;for(int i=0;i<Mathf.Min(mf.sharedMesh.subMeshCount,mats.Length);i++)if(mats[i]!=null)preview.DrawMesh(mf.sharedMesh,matrix*local,mats[i],i);}}
                preview.Render(true,false);}finally{texture=preview.EndPreview();}if(texture!=null)GUI.DrawTexture(r,texture,ScaleMode.StretchToFill,false);
            }catch(Exception ex){status="Preview: "+ex.Message;Debug.LogException(ex);preview?.Cleanup();preview=null;}}
        void DrawAllocation(){
            EditorGUILayout.Space();allocationOpen=EditorGUILayout.Foldout(allocationOpen,"WORLD GENERATION",true);if(!allocationOpen)return;
            int width=Mathf.Clamp(EditorGUILayout.DelayedIntField("Plot width",draft.width),1,40);
            int depth=Mathf.Clamp(EditorGUILayout.DelayedIntField("Plot depth",draft.depth),1,40);
            if(width!=draft.width||depth!=draft.depth){
                bool CellFits(int x,int y)=>x>=0&&y>=0&&x<width&&y<depth;
                bool clips=draft.floors.Exists(f=>f==null||!CellFits(f.x,f.y))||
                    draft.plotItems.Exists(item=>item==null||!CellFits(item.x,item.y))||
                    draft.walls.Exists(w=>w==null||w.x<0||w.y<0||(w.vertical?w.x>width||w.y>=depth:w.x>=width||w.y>depth));
                if(clips)status="Resize would remove authored walls, floors or props. Erase them first.";
                else{
                    Change("Resize plot");draft.width=width;draft.depth=depth;
                    draft.roofExcluded.RemoveAll(p=>!CellFits(p.x,p.y));
                    if(!BuildingTemplate.OnFrontage(draft.roadAccessCell,width,depth,draft.roadFrontage))draft.roadAccessCell=new Vector2Int(-1,-1);
                }
            }
            EditorGUI.BeginChangeCheck();
            var category=(BuildingCategory)EditorGUILayout.EnumPopup("Category",draft.category);
            var frontage=(Frontage)EditorGUILayout.EnumPopup("Road frontage",draft.roadFrontage);
            var access=EditorGUILayout.Vector2IntField("Road access (-1 auto)",draft.roadAccessCell);
            int weight=Mathf.Max(0,EditorGUILayout.IntField("Placement weight",draft.placementWeight));
            bool rear=EditorGUILayout.Toggle("Rear expansion",draft.allowRearExpansion),side=EditorGUILayout.Toggle("Side expansion",draft.allowSideExpansion);
            int re=Mathf.Clamp(EditorGUILayout.IntField("Extra rear tiles",draft.extraRearTiles),0,40),se=Mathf.Clamp(EditorGUILayout.IntField("Extra side tiles",draft.extraSideTiles),0,40);
            var ground=(BuildingPiece)EditorGUILayout.ObjectField("Expansion ground",draft.expansionGround,typeof(BuildingPiece),false);
            bool roof=EditorGUILayout.Toggle("Roof enabled",draft.roofEnabled);
            var roofMat=(Material)EditorGUILayout.ObjectField("Roof material",draft.roofMaterial,typeof(Material),false);
            if(EditorGUI.EndChangeCheck()){
                Change("Edit world generation metadata");draft.category=category;
                if(frontage!=draft.roadFrontage&&!BuildingTemplate.OnFrontage(access,draft.width,draft.depth,frontage))access=new Vector2Int(-1,-1);
                draft.roadFrontage=frontage;draft.roadAccessCell=access;draft.placementWeight=weight;
                draft.allowRearExpansion=rear;draft.allowSideExpansion=side;draft.extraRearTiles=re;draft.extraSideTiles=se;
                draft.expansionGround=ground;draft.roofEnabled=roof;draft.roofMaterial=roofMat;
            }
            EditorGUILayout.LabelField("Logical plot items: "+draft.plotItems.Count);
            using(new EditorGUI.DisabledScope(true))EditorGUILayout.ObjectField("Published template",draft.worldTemplate,typeof(BuildingTemplate),false);
            if(draft.preserveImportedLayout)EditorGUILayout.HelpBox("Imported starter: original navigation is retained for visual-only edits. Layout edits must pass a new grid validation.",MessageType.Info);
            if(GUILayout.Button("Validate logical layout")){
                BuildingTemplate temp=null;try{temp=WorkshopWorldLibrary.CreateDraft(draft);status="Logical layout is spawnable.";}catch(Exception ex){status=ex.Message;}finally{if(temp!=null)DestroyImmediate(temp);}
            }
        }
        void DrawRight(){EditorGUILayout.BeginVertical(GUILayout.Width(240));scrollRight=EditorGUILayout.BeginScrollView(scrollRight);if(draft!=null){EditorGUILayout.LabelField("BUILDING PROPERTIES",EditorStyles.boldLabel);EditorGUI.BeginChangeCheck();string name=EditorGUILayout.TextField("Name",draft.buildingName);float H=EditorGUILayout.Slider("Height",draft.wallHeight,.5f,6);float ext=EditorGUILayout.Slider("Exterior thickness",draft.exteriorThickness,.04f,.4f);float intr=EditorGUILayout.Slider("Interior thickness",draft.interiorThickness,.04f,.4f);float dw=EditorGUILayout.Slider("Door width",draft.doorWidth,.2f,.9f);float dh=EditorGUILayout.FloatField("Door height",draft.doorHeight);float ww=EditorGUILayout.Slider("Window width",draft.windowWidth,.2f,.9f);float wh=EditorGUILayout.FloatField("Window height",draft.windowHeight);float sill=EditorGUILayout.FloatField("Window sill",draft.windowSill);if(EditorGUI.EndChangeCheck()){Change("Change module dimensions");draft.buildingName=name;draft.wallHeight=H;draft.exteriorThickness=ext;draft.interiorThickness=intr;draft.doorWidth=dw;draft.doorHeight=Mathf.Clamp(dh,.2f,H-.05f);draft.windowWidth=ww;draft.windowHeight=Mathf.Max(.2f,wh);draft.windowSill=Mathf.Clamp(sill,.05f,H-.2f);}
                DrawAllocation();EditorGUILayout.LabelField($"Plot: {draft.width} × {draft.depth} m");EditorGUILayout.LabelField($"{draft.walls.Count} wall edges • {draft.floors.Count} floors");EditorGUILayout.HelpBox("Openings are one tile wide and narrow automatically at thick junctions. Default UVs repeat once per metre.",MessageType.None);
                EditorGUILayout.Space();var w=SelectedWall;var f=SelectedFloor;if(w!=null){EditorGUILayout.LabelField("SELECTED WALL",EditorStyles.boldLabel);EditorGUILayout.LabelField($"{w.x}, {w.y} / {(w.vertical?"North–south":"East–west")}");EditorGUI.BeginChangeCheck();bool party=EditorGUILayout.Toggle("Party wall (solid)",w.partyWall);bool outside;WallKind kind;using(new EditorGUI.DisabledScope(party)){outside=EditorGUILayout.Toggle("Exterior thickness",party||w.exterior);kind=(WallKind)EditorGUILayout.EnumPopup("Type",party?WallKind.Solid:w.kind);}if(party){outside=true;kind=WallKind.Solid;}var ma=(Material)EditorGUILayout.ObjectField("Face A (left)",w.faceA,typeof(Material),false);var mb=(Material)EditorGUILayout.ObjectField("Face B (right)",w.faceB,typeof(Material),false);var mc=(Material)EditorGUILayout.ObjectField("Cap / reveals",w.cap,typeof(Material),false);var insert=kind==WallKind.Solid?null:(GameObject)EditorGUILayout.ObjectField("Insert prefab",w.insertPrefab,typeof(GameObject),false);if(EditorGUI.EndChangeCheck()){Change("Edit selected wall");w.exterior=outside;w.partyWall=party;w.kind=kind;w.faceA=ma;w.faceB=mb;w.cap=mc;w.insertPrefab=insert;if(draft.IsEntrance(w)&&kind!=WallKind.Door)draft.hasEntrance=false;}if(GUILayout.Button("Swap Face A / B")){Change("Swap wall faces");var tmp=w.faceA;w.faceA=w.faceB;w.faceB=tmp;}
                    if(w.kind!=WallKind.Solid)EditorGUILayout.HelpBox("Custom insert: local X width, Y up, +Z faces A; pivot at opening bottom centre. Model must fit opening; no automatic scaling.",MessageType.None);
                    if(GUILayout.Button("Add attachment to selected wall")){Change("Add wall attachment");draft.anchors.Add(new WorkshopAnchor{x=w.x,y=w.y,vertical=w.vertical});selectedAnchor=draft.anchors.Count-1;}}
                if(f!=null){EditorGUILayout.LabelField("SELECTED FLOOR",EditorStyles.boldLabel);var m=(Material)EditorGUILayout.ObjectField("Material",f.material,typeof(Material),false);if(m!=f.material){Change("Edit floor material");f.material=m;}}
                EditorGUILayout.Space();EditorGUILayout.LabelField("ATTACHMENTS",EditorStyles.boldLabel);for(int i=0;i<draft.anchors.Count;i++){var a=draft.anchors[i];if(GUILayout.Toggle(selectedAnchor==i,a.label+" ("+a.x+","+a.y+")",EditorStyles.miniButton))selectedAnchor=i;}
                if(selectedAnchor>=0&&selectedAnchor<draft.anchors.Count){var a=draft.anchors[selectedAnchor];EditorGUI.BeginChangeCheck();string label=EditorGUILayout.TextField("Label",a.label),type=EditorGUILayout.TextField("Type",a.type);var face=(WallFace)EditorGUILayout.EnumPopup("Side",a.face);float along=EditorGUILayout.Slider("Along wall",a.along,0,1),height=EditorGUILayout.Slider("Height",a.height,0,draft.wallHeight),roll=EditorGUILayout.Slider("Roll",a.roll,-180,180);if(EditorGUI.EndChangeCheck()){Change("Edit attachment");a.label=label;a.type=type;a.face=face;a.along=along;a.height=height;a.roll=roll;}if(GUILayout.Button("Remove attachment")){Change("Remove attachment");draft.anchors.RemoveAt(selectedAnchor);selectedAnchor=-1;}}
                EditorGUILayout.Space();EditorGUILayout.LabelField("BAKE",EditorStyles.boldLabel);collider=EditorGUILayout.Toggle("Static mesh collider",collider);EditorGUILayout.LabelField(draft.hasEntrance?"Road entrance assigned":"Road entrance not assigned",EditorStyles.miniLabel);using(new EditorGUI.DisabledScope(true))EditorGUILayout.ObjectField("Last prefab",draft.lastBakedPrefab,typeof(GameObject),false);if(GUILayout.Button("Bake / publish new version",GUILayout.Height(28)))Bake();}
            EditorGUILayout.EndScrollView();EditorGUILayout.EndVertical();}
    }
}
