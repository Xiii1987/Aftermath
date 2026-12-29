using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Aftermath.Buildings;
using Aftermath.Prototype;
using Object=UnityEngine.Object;

namespace Aftermath.BuildingWorkshop.Editor
{
    public sealed partial class WorkshopWindow
    {
        const string MaterialFolder=WorkshopAssets.Root+"/Materials";
        const string FurnitureFolder=WorkshopAssets.Root+"/Furniture";
        const string OpeningsFolder=WorkshopAssets.Root+"/Openings";
        [SerializeField] float inspectorWidth=310,paletteHeight=180;
        [SerializeField] bool layersOpen=true,showBoundary=true,creating;
        [SerializeField] Material groundBrush,floorBrush;
        [SerializeField] BuildingPiece floorPieceBrush;
        [SerializeField] int openingChoice=-1;
        [SerializeField] float openingWidth,openingHeight,openingSill;
        [SerializeField] Vector2 libraryScroll,paletteScroll,materialScroll;
        WorkshopDesign librarySelection;
        WorkshopDesign[] designs;
        BuildingPiece[] pieces;
        Material[] materials;
        GameObject[] furniture,openingModels;
        [SerializeField] GameObject openingPrefab;
        UrbanSurfaceLibrary surfaceLibrary;
        readonly Dictionary<BuildingPiece,Material> groundPreviewMaterials=new Dictionary<BuildingPiece,Material>();
        Material hoverMaterial,propPreviewMaterial;
        Mesh hoverMesh,cubeMesh;
        static readonly string[] LayerGroups={"Plot & surfaces","Structure","Openings","Interior","Detailing","Simulation"};
        static readonly Tool[][] GroupTools={
            new[]{Tool.Ground,Tool.SurfaceMask,Tool.Boundaries},new[]{Tool.Floor,Tool.Exterior,Tool.Interior,Tool.Party,Tool.Roof},
            new[]{Tool.Door,Tool.Window},new[]{Tool.Props},new[]{Tool.Anchor,Tool.Corner,Tool.Outdoor},new[]{Tool.Access,Tool.Entrance}};
        [SerializeField] int expandedGroups=1;
        Vector2 layerScroll;
        static string ToolName(Tool t){
            switch(t){case Tool.Ground:return "Surfaces";case Tool.Corner:return "Corner detailing";case Tool.SurfaceMask:return "Surface mask";case Tool.Floor:return "Floors";case Tool.Exterior:return "Exterior walls";case Tool.Interior:return "Interior walls";case Tool.Party:return "Party walls";case Tool.Outdoor:return "Props";case Tool.Props:return "Furniture";case Tool.Access:return "Road access";case Tool.Entrance:return "Entrance";case Tool.Anchor:return "Attachments";case Tool.Roof:return "Roofs";case Tool.Paint:return "Painting";default:return t.ToString();}
        }
        [SerializeField] float planZoom=1;
        [SerializeField] Vector2 planPan;
        void ResetV2(){publishCheckDirty=true;hiddenLayers=0;furnitureAction=PropAction.Place;selectOnly=false;ResetOutdoor();layerErase=false;maskBrush=null;showSurfaceMask=true;maskStroke=false;planZoom=1;planPan=Vector2.zero;replaceAttachment=replaceFurniture=false;ReleaseMaterialInspector();roofPalette=0;attachmentBrush=null;groundBrush=floorBrush=null;plotBrush=floorPieceBrush=null;openingChoice=-1;openingWidth=openingHeight=0;openingSill=-1;openingTileSpan=1;openingRotation=Vector3.zero;openingAlignment=0;openingPrefab=null;ReleaseV2Preview();}
        void ReleaseV2Preview(){ReleaseMaterialInspector();ReleaseCataloguePreviews();
            foreach(var m in groundPreviewMaterials.Values)if(m!=null)DestroyImmediate(m);groundPreviewMaterials.Clear();
            if(hoverMaterial!=null)DestroyImmediate(hoverMaterial);if(propPreviewMaterial!=null)DestroyImmediate(propPreviewMaterial);
            if(hoverMesh!=null)DestroyImmediate(hoverMesh);if(cubeMesh!=null)DestroyImmediate(cubeMesh);
            hoverMaterial=propPreviewMaterial=null;hoverMesh=cubeMesh=null;
        }
        static T[] FindAssets<T>(string filter,string folder=null) where T:Object{
            var guids=folder==null?AssetDatabase.FindAssets(filter):AssetDatabase.IsValidFolder(folder)?AssetDatabase.FindAssets(filter,new[]{folder}):Array.Empty<string>();
            var list=new List<T>();foreach(var guid in guids){var asset=AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(guid));if(asset!=null)list.Add(asset);}
            list.Sort((a,b)=>string.Compare(a.name,b.name,StringComparison.OrdinalIgnoreCase));return list.ToArray();
        }
        void RefreshAssets(){ClearCategoryCache();ReleaseCataloguePreviews();
            designs=FindAssets<WorkshopDesign>("t:WorkshopDesign");
            boundaryStyles=FindAssets<BoundaryStyle>("t:BoundaryStyle");
            pieces=FindAssets<BuildingPiece>("t:BuildingPiece");
            if(draft!=null)WorkshopAssets.WallUVChecker();
            materials=FindAssets<Material>("t:Material",MaterialFolder);
            gardenLibrary=FindAssets<GameObject>("t:Prefab",GardenFolder);
            furniture=FindAssets<GameObject>("t:Prefab",FurnitureFolder);openingModels=FindAssets<GameObject>("t:Prefab",OpeningsFolder);
            var libs=FindAssets<UrbanSurfaceLibrary>("t:UrbanSurfaceLibrary");surfaceLibrary=libs.Length>0?libs[0]:null;
            foreach(var m in groundPreviewMaterials.Values)if(m!=null)DestroyImmediate(m);groundPreviewMaterials.Clear();rebuild=true;
        }
        void BackToLibrary(){
            ReleaseSignPreview();
            if(dirty){
                int answer=EditorUtility.DisplayDialogComplex("Unsaved design","Save your changes before returning to the library?","Save","Cancel","Discard");
                if(answer==1||answer==0&&!SaveDraft())return;
            }
            if(draft!=null&&!EditorUtility.IsPersistent(draft))DestroyImmediate(draft);
            draft=source=null;dirty=hasUnsavedChanges=false;ClearSelection();geometry?.Dispose();geometry=null;rebuild=true;ResetV2();RefreshAssets();
        }
        void DrawLibrary(){
            GUILayout.FlexibleSpace();EditorGUILayout.BeginHorizontal();GUILayout.FlexibleSpace();
            EditorGUILayout.BeginVertical(GUILayout.Width(Mathf.Min(500,position.width-40)));
            GUILayout.Label("Building Workshop",EditorStyles.largeLabel);GUILayout.Space(12);
            if(groupsPage)DrawGroups();
            else if(creating){
                GUILayout.Label("New Building",EditorStyles.boldLabel);
                newWidth=Mathf.Clamp(EditorGUILayout.IntField("Plot width (tiles)",newWidth),1,40);
                newDepth=Mathf.Clamp(EditorGUILayout.IntField("Plot depth (tiles)",newDepth),1,40);
                EditorGUILayout.BeginHorizontal();if(GUILayout.Button("Cancel"))creating=false;
                if(GUILayout.Button("Confirm",GUILayout.Height(30))){creating=false;New(false);GUIUtility.ExitGUI();}
                EditorGUILayout.EndHorizontal();
            }else{
                EditorGUILayout.BeginHorizontal();
                if(GUILayout.Button("Building Groups",GUILayout.Height(36))){RefreshAssets();groupsPage=WorkshopGroups.Open();}
                if(GUILayout.Button("New Building",GUILayout.Height(36)))creating=true;
                using(new EditorGUI.DisabledScope(librarySelection==null))if(GUILayout.Button("Load Building",GUILayout.Height(36))){Load(librarySelection);GUIUtility.ExitGUI();}
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.BeginHorizontal();GUILayout.Label("Saved designs",EditorStyles.boldLabel);GUILayout.FlexibleSpace();if(GUILayout.Button("Refresh"))RefreshAssets();EditorGUILayout.EndHorizontal();
                libraryScroll=EditorGUILayout.BeginScrollView(libraryScroll,GUILayout.Height(Mathf.Min(280,(position.height-SuiteNavigation.HeaderHeight)*.5f)));
                foreach(var d in designs){
                    if(d==null)continue;
                    // Old stock remains available on disk but not in the normal library.
                    var path=AssetDatabase.GetAssetPath(d);
                    if(path.StartsWith(WorkshopAssets.Root+"/StarterDesigns/",StringComparison.Ordinal)&&!path.StartsWith(WorkshopStarterLibrary.PlanningFolder+"/",StringComparison.Ordinal))continue;
                    var rect=GUILayoutUtility.GetRect(1,24,GUILayout.ExpandWidth(true));
                    if(Event.current.type==EventType.Repaint&&d==librarySelection)EditorGUI.DrawRect(rect,new Color(.20f,.40f,.62f));
                    GUI.Label(rect,d.buildingName+"    "+d.width+" × "+d.depth,EditorStyles.label);
                    if(Event.current.type==EventType.MouseDown&&Event.current.button==0&&rect.Contains(Event.current.mousePosition)){
                        librarySelection=d;bool twice=Event.current.clickCount==2;Event.current.Use();if(twice){Load(d);GUIUtility.ExitGUI();}Repaint();
                    }
                }EditorGUILayout.EndScrollView();
                using(new EditorGUI.DisabledScope(librarySelection==null)){
                    if(GUILayout.Button("Delete selected building")){
                        try{WorkshopBakeFiles.DeleteDesign(librarySelection);}
                        catch(Exception ex){EditorUtility.DisplayDialog("Building deletion",ex.Message,"OK");}
                        librarySelection=null;RefreshAssets();GUIUtility.ExitGUI();
                    }
                }
            }
            EditorGUILayout.EndVertical();GUILayout.FlexibleSpace();EditorGUILayout.EndHorizontal();GUILayout.FlexibleSpace();
        }
        float PaletteControlsWidth=>Mathf.Clamp(position.width*.32f,190,420);
        float PaletteGridWidth=>Mathf.Max(94,position.width-PaletteControlsWidth-38);
        void Split(Rect rect,bool vertical){
            EditorGUIUtility.AddCursorRect(rect,vertical?MouseCursor.ResizeHorizontal:MouseCursor.ResizeVertical);
            int id=GUIUtility.GetControlID(FocusType.Passive,rect);var e=Event.current;
            if(e.type==EventType.Repaint){
                bool active=GUIUtility.hotControl==id||rect.Contains(e.mousePosition);
                EditorGUI.DrawRect(rect,active?new Color(.35f,.65f,.80f):new Color(.32f,.33f,.34f));
                // Small grip marks identify the divider without consuming layout space.
                var grip=vertical?new Rect(rect.center.x-1,rect.center.y-14,2,28):new Rect(rect.center.x-14,rect.center.y-1,28,2);
                EditorGUI.DrawRect(grip,new Color(.68f,.72f,.74f));
            }
            if(e.type==EventType.MouseDown&&e.button==0&&rect.Contains(e.mousePosition)){GUIUtility.hotControl=id;e.Use();}
            else if(e.type==EventType.MouseDrag&&GUIUtility.hotControl==id){
                if(vertical)inspectorWidth=Mathf.Clamp(inspectorWidth-e.delta.x,260,Mathf.Max(260,position.width-420));
                else paletteHeight=Mathf.Clamp(paletteHeight-e.delta.y,125,Mathf.Max(125,(position.height-SuiteNavigation.HeaderHeight)-330));
                e.Use();Repaint();
            }else if(e.type==EventType.MouseUp&&GUIUtility.hotControl==id){GUIUtility.hotControl=0;e.Use();}
        }
        [MenuItem("Tools/Aftermath/Toggle Workshop input trace")]
        static void ToggleInputTrace()=>traceInput=!traceInput;
        static bool traceInput;
        static void TraceInput(string stage){
            if(!traceInput)return;
            var ev=Event.current;
            Debug.Log($"Workshop {stage} {ev.rawType}/{ev.type} key={GUIUtility.keyboardControl} hot={GUIUtility.hotControl} editing={EditorGUIUtility.editingTextField}");
        }
        void DrawV2(){
            if(EditorApplication.isPlayingOrWillChangePlaymode){EditorGUILayout.HelpBox("Exit Play Mode to use the Building Workshop.",MessageType.Info);return;}
            if(designs==null)RefreshAssets();
            if(draft==null){DrawLibrary();return;}
            if(roofPalette!=0&&tool==Tool.Paint)tool=Tool.Select;if(draft.activeStorey>0&&!UpperTool(tool))tool=Tool.Select;
            var e=Event.current;
            if((paintingStroke||maskStroke||!EditorGUIUtility.editingTextField)&&e.type==EventType.KeyDown&&e.keyCode==KeyCode.Escape){
                if(dragging||maskStroke||turningProp||resizeRoofEdge>=0)GUIUtility.hotControl=0;
                turningProp=turnRecorded=false;
                resizeRoofEdge=-1;
                dragging=maskStroke=false;maskPreview.Clear();EndStroke();GUI.FocusControl(null);
                ReleaseMaterialInspector();ClearSelection();e.Use();Repaint();
            }
            if(paintingStroke&&e.rawType==EventType.MouseUp&&e.button==0){EndStroke(true);e.Use();}
            if(!EditorGUIUtility.editingTextField&&e.type==EventType.KeyDown&&(e.control||e.command)&&e.keyCode==KeyCode.S){e.Use();SaveDraft();GUIUtility.ExitGUI();}
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            if(GUILayout.Button("Back to Library",EditorStyles.toolbarButton)){BackToLibrary();GUIUtility.ExitGUI();}
            GUILayout.Label(draft.buildingName,EditorStyles.boldLabel);GUILayout.FlexibleSpace();
            if(GUILayout.Button("Save as new",EditorStyles.toolbarButton)){var old=source;source=null;if(!SaveDraft())source=old;}
            EditorGUILayout.EndHorizontal();
            inspectorWidth=Mathf.Clamp(inspectorWidth,260,Mathf.Max(260,position.width-420));
            paletteHeight=Mathf.Clamp(paletteHeight,125,Mathf.Max(125,(position.height-SuiteNavigation.HeaderHeight)-330));
            // The viewport and inspector share the upper row. The asset palette
            // gets its own bounded row below, so it cannot overlap the inspector.
            // Bound the upper row explicitly. IMGUI's nested stretchable scroll
            // views can otherwise shrink to their calculated minimum height.
            float statusHeight=Mathf.Max(38,EditorStyles.helpBox.CalcHeight(new GUIContent(status),Mathf.Max(100,position.width-56))+10);
            float workspaceHeight=Mathf.Max(180,(position.height-SuiteNavigation.HeaderHeight)-paletteHeight-statusHeight-40);
            EditorGUILayout.BeginHorizontal(GUILayout.Height(workspaceHeight),GUILayout.ExpandHeight(false));
            EditorGUILayout.BeginVertical(GUILayout.ExpandWidth(true),GUILayout.Height(workspaceHeight),GUILayout.ExpandHeight(false));
            EditorGUILayout.BeginHorizontal();
            int mode=threeD?1:0;
            int next=SuiteNavigation.Row(mode,new[]{"Floor plan","3D preview"},24);
            if(next!=mode)SwitchView(next==1);
            if(GUILayout.Toggle(tool==Tool.Paint,"Paint",EditorStyles.toolbarButton,GUILayout.Width(62))!=(tool==Tool.Paint))
                SwitchTool(tool==Tool.Paint?Tool.Select:Tool.Paint);
            if(GUILayout.Button("Undo",GUILayout.Width(48)))Undo.PerformUndo();if(GUILayout.Button("Redo",GUILayout.Width(48)))Undo.PerformRedo();
            EditorGUILayout.EndHorizontal();
            var r=GUILayoutUtility.GetRect(240,10000,180,10000,GUILayout.ExpandWidth(true),GUILayout.ExpandHeight(true));
            EditorGUILayout.EndVertical();
            var side=GUILayoutUtility.GetRect(7,1,GUILayout.Width(7),GUILayout.ExpandHeight(true));Split(side,true);
            frameHoverAsset=null;TraceInput("inspector in");DrawRight(workspaceHeight);TraceInput("inspector out");EditorGUILayout.EndHorizontal();
            var split=GUILayoutUtility.GetRect(1,7,GUILayout.ExpandWidth(true));Split(split,false);
            DrawPalette();
            using(new EditorGUILayout.HorizontalScope()){
                EditorGUILayout.HelpBox(status,MessageType.None);
                DrawReadiness();
            }
            // Keep layout and keyboard IDs independent of repaint-only viewport controls.
            if(r.width>20&&r.height>20){
                if(threeD)DrawPreview(r);else{GUI.BeginGroup(r);try{DrawPlan(new Rect(0,0,r.width,r.height));}finally{GUI.EndGroup();}}
                DrawOverlays(r);TraceInput("after viewport");
            }
            DrawAssetHover();
        }
        Rect ControlRect(Rect r)=>new Rect(r.x+6,r.yMax-12-29*((draft?draft.StoreyCount:1)+2),110,6+29*((draft?draft.StoreyCount:1)+2));
        Rect CameraRect(Rect r)=>new Rect(r.xMax-136,r.yMax-(threeD?167:38),130,threeD?161:32);
        int hiddenLayers;
        bool Visible(Tool t)=>(hiddenLayers&(1<<(int)t))==0;
        void VisibilityChange(){
            ClearSelection();EndStroke();rebuild=true;Repaint();
            if(!Visible(tool))SwitchTool(Tool.Select);
        }
        static Tool WallLayer(WorkshopWall w)=>w.partyWall?Tool.Party:w.exterior?Tool.Exterior:Tool.Interior;
        bool VisiblePick(WorkshopGeometry.Pick p){
            if(p.floor!=null)return Visible(Tool.Floor);
            if(p.ground!=null)return Visible(Tool.Ground);
            if(p.wall==null)return true;
            if(p.surface!=WorkshopGeometry.Surface.Shell&&p.surface!=WorkshopGeometry.Surface.Facade)
                return Visible(p.wall.kind==WallKind.Door?Tool.Door:Tool.Window);
            return Visible(WallLayer(p.wall));
        }
        PropAction furnitureAction;
        void ContextTools(){
            if(!LayerCanErase(tool))return;
            bool objects=tool==Tool.Props||tool==Tool.Outdoor;
            var mode=tool==Tool.Outdoor?propAction:tool==Tool.Props?furnitureAction:
                layerErase?PropAction.Erase:Selecting?PropAction.Select:PropAction.Place;
            bool special=tool==Tool.Boundaries&&!layerErase&&(boundaryAction==BoundaryAction.Gate||boundaryAction==BoundaryAction.Bollard);
            bool Button(string text,bool active,bool danger=false){
                var old=GUI.backgroundColor;
                if(danger)GUI.backgroundColor=active?new Color(1,.15f,.13f):new Color(1,.6f,.55f);
                else if(active)GUI.backgroundColor=SuiteNavigation.Selected;
                bool clicked=GUILayout.Button(text,GUILayout.Width(76),GUILayout.Height(25));
                GUI.backgroundColor=old;return clicked;
            }
            using(new EditorGUILayout.HorizontalScope()){
                void Action(PropAction action,string label){
                    if(!Button(label,!special&&mode==action,action==PropAction.Erase))return;
                    if(tool==Tool.Outdoor){PropMode(action);return;}
                    if(tool==Tool.Props)furnitureAction=action;
                    layerErase=action==PropAction.Erase;
                    selectOnly=action==PropAction.Select&&CanSelectHere;
                    if(tool==Tool.Boundaries)boundaryAction=action==PropAction.Select?BoundaryAction.Select:BoundaryAction.Draw;
                    if(tool==Tool.Roof)roofAction=action==PropAction.Select?RoofAction.Select:RoofAction.Draw;
                    ReleaseMaterialInspector();Repaint();
                }
                Action(PropAction.Place,tool==Tool.Corner?"Select":objects||tool==Tool.Anchor||tool==Tool.Window||tool==Tool.Door?"Place":"Draw");
                if(CanSelectHere||tool==Tool.Boundaries||tool==Tool.Roof)Action(PropAction.Select,"Select");
                if(objects){Action(PropAction.Move,"Move");Action(PropAction.Rotate,"Rotate");}
                Action(PropAction.Erase,"Erase");
                if(tool==Tool.Boundaries){
                    foreach(var op in new[]{BoundaryAction.Gate,BoundaryAction.Bollard})
                        if(Button(op.ToString(),special&&boundaryAction==op)){boundaryAction=op;layerErase=false;ClearBoundarySelection();}
                }
            }
        }
        int LayerContentRows(){int count=LayerGroups.Length;for(int i=0;i<GroupTools.Length;i++)if((expandedGroups&(1<<i))!=0)count+=GroupTools[i].Length;return count;}
        Rect LayerRect(Rect r){float max=Mathf.Max(48,ControlRect(r).y-r.y-14);return new Rect(r.x+6,r.y+6,150,layersOpen?Mathf.Min(max,52+LayerContentRows()*21):49);}
        [SerializeField] float openingAlignment;
        bool AlignmentBrush=>!selectOnly&&(tool==Tool.Door||tool==Tool.Window)&&HasOpeningSelection;
        bool AlignmentSelection=>Selecting&&SelectedWall!=null&&SelectedWall.kind!=WallKind.Solid;
        bool ShowAlignment=>AlignmentBrush||AlignmentSelection;
        // From the viewed face, the canonical direction reverses on face A.
        static float FaceAlignment(float offset,WallFace face)=>face==WallFace.A?-offset:offset;
        Rect SaveRect(Rect r)=>new Rect(r.xMax-230,r.y+6,224,28+(ShowAlignment?42:0));
        bool OverlayContains(Vector2 p,Rect r)=>LayerRect(r).Contains(p)||SaveRect(r).Contains(p)||ControlRect(r).Contains(p)||CameraRect(r).Contains(p);
        void SwitchTool(Tool t){
            if(tool!=t)EndStroke();
            hiddenLayers&=~(1<<(int)t);rebuild=true;
            furnitureAction=PropAction.Place;boundaryAction=BoundaryAction.Draw;roofAction=RoofAction.Draw;
            selectOnly=false;layerErase=false;
            targetIndex=0;
            if(tool==t&&t==Tool.Outdoor)PropMode(propAction);
            if(tool!=t){ResetOutdoor();layerErase=false;if(resizeRoofEdge>=0){resizeRoofEdge=-1;GUIUtility.hotControl=0;}
                openingChoice=-1;openingWidth=openingHeight=0;openingSill=-1;openingTileSpan=1;openingRotation=Vector3.zero;openingAlignment=0;openingPrefab=null;
                attachmentBrush=null;propPrefab=null;replaceAttachment=replaceFurniture=false;ClearSelection();
                if(t==Tool.Ground||t==Tool.Props)plotBrush=null;
            }
            ReleaseMaterialInspector();ClearDetailMaterialPicker();roofPalette=0;tool=t;
            if(t==Tool.Roof){
                ClearSelection();roofPalette=1;SetRoofPreview(threeD);
            }else{
                if(showExterior)SetRoofPreview(false);
            }
            Repaint();
        }
        void DrawOverlays(Rect r){
            var layers=LayerRect(r);GUI.Box(layers,GUIContent.none);
            if(GUI.Button(new Rect(layers.x+3,layers.y+2,76,20),layersOpen?"Layers  ▾":"Layers  ▸"))layersOpen=!layersOpen;
            if(GUI.Button(new Rect(layers.x+80,layers.y+2,layers.width-83,20),"Show All")){hiddenLayers=0;VisibilityChange();}
            if(layersOpen){
                var list=new Rect(layers.x+3,layers.y+24,layers.width-6,Mathf.Max(1,layers.height-50));
                float contentHeight=LayerContentRows()*21;
                layerScroll=GUI.BeginScrollView(list,layerScroll,new Rect(0,0,list.width-(contentHeight>list.height?16:0),contentHeight));
                float width=list.width-(contentHeight>list.height?16:0),y=0;
                for(int i=0;i<LayerGroups.Length;i++){
                    bool open=(expandedGroups&(1<<i))!=0;
                    if(GUI.Button(new Rect(0,y,width,20),(open?"▾ ":"▸ ")+LayerGroups[i],EditorStyles.toolbarButton)){expandedGroups^=1<<i;Repaint();}
                    y+=21;
                    if(open)foreach(var t in GroupTools[i]){
                        var old=GUI.backgroundColor;if(t==tool)GUI.backgroundColor=SuiteNavigation.Selected;
                        using(new EditorGUI.DisabledScope(draft.activeStorey>0&&!UpperTool(t)))if(GUI.Button(new Rect(0,y,width-24,20),ToolName(t)))SwitchTool(t);
                        GUI.backgroundColor=old;
                        if(GUI.Button(new Rect(width-23,y,23,20),EditorGUIUtility.IconContent(Visible(t)?"animationvisibilitytoggleon":"animationvisibilitytoggleoff"),EditorStyles.miniButton)){
                            hiddenLayers^=1<<(int)t;VisibilityChange();
                        }
                        y+=21;
                    }
                }
                GUI.EndScrollView();
            }
                var previous=GUI.backgroundColor;if(tool == Tool.Select)GUI.backgroundColor=SuiteNavigation.Selected;
                if(GUI.Button(new Rect(layers.x+3,layers.yMax-24,layers.width-6,21),"Building properties")){bool exterior=showExterior;SwitchTool(Tool.Select);ClearSelection();if(exterior)SetRoofPreview(true);}
                GUI.backgroundColor=previous;
            DrawStoreyToolbar(ControlRect(r));
            var controls=CameraRect(r);GUI.Box(controls,GUIContent.none);
            { float x=controls.x+4,y=controls.y+4;
            if(threeD){
                bool Key(string key,string tip,int col,int row,bool active){
                    var old=GUI.backgroundColor;if(active)GUI.backgroundColor=SuiteNavigation.Selected;
                    bool click=GUI.Button(new Rect(x+27+col*36,y+row*36,34,34),new GUIContent(key,tip));
                    GUI.backgroundColor=old;return click;
                }
                if(Key("G","Game angle",0,0,pitch==-60&&yaw==-30)){pitch=-60;yaw=-30;zoom=1;previewCut=0;previewPan=Vector3.zero;}
                if(Key("T","Top view",1,0,pitch==0&&yaw==0)){pitch=yaw=0;zoom=1;previewCut=0;previewPan=Vector3.zero;}
                if(Key("B","Plot boundary",0,1,showBoundary))showBoundary=!showBoundary;
                if(Key("E","Exterior / roofs",1,1,showExterior))SetRoofPreview(!showExterior);
                GUI.Label(new Rect(x,y+71,120,16),previewCut<=0?"Clipping Auto":$"Clip {previewCut:0.0} m",EditorStyles.miniLabel);
                previewCut=Mathf.Round(GUI.HorizontalSlider(new Rect(x,y+88,120,14),previewCut,0,6)*10)/10;
                if(GUI.Button(new Rect(x,y+104,122,22),"Reset View")){previewCut=0;zoom=1;previewPan=Vector3.zero;}
                if(GUI.Button(new Rect(x,y+129,122,22),"Focus Selection"))FocusSelection();
            }else if(GUI.Button(new Rect(x,y,122,23),"Reset plan")){planZoom=1;planPan=Vector2.zero;}
            }
            var save=SaveRect(r);GUI.Box(save,GUIContent.none);
            GUI.Label(new Rect(save.x+5,save.y+4,60,20),dirty?"Unsaved":"Saved",EditorStyles.miniLabel);
            if(GUI.Button(new Rect(save.x+65,save.y+3,58,22),"Save")){SaveDraft();GUIUtility.ExitGUI();}
            if(GUI.Button(new Rect(save.x+126,save.y+3,95,22),"Bake / Publish")){QueuePublish();}
            if(ShowAlignment){
                float y=save.y+29;
                var wall=AlignmentSelection?SelectedWall:null;
                float value=wall==null?openingAlignment:FaceAlignment(wall.openingAlignment,selectedFace);
                GUI.Label(new Rect(save.x+5,y,214,16),$"Opening alignment: {value:+0.0;-0.0;0.0} m",EditorStyles.miniLabel);
                float next=Mathf.Round(GUI.HorizontalSlider(new Rect(save.x+8,y+18,208,16),value,-1,1)*10f)/10f;
                if(!Mathf.Approximately(next,value)){
                    if(wall==null){openingAlignment=next;Repaint();}
                    else{
                        float canonical=FaceAlignment(next,selectedFace);
                        var error=WorkshopOpenings.CanPosition(draft,wall,draft.Span(wall),wall.openingWidth>0?wall.openingWidth:wall.kind==WallKind.Door?draft.doorWidth:draft.windowWidth,canonical);
                        if(error!=null){status=error;Repaint();}
                        else{Change("Align opening");WorkshopOpenings.SetAlignment(draft,wall,canonical);status="Opening alignment updated.";Repaint();}
                    }
                }
            }
        }
        void HandlePlanNavigation(Rect view){
            var ev=Event.current;
            if(!view.Contains(ev.mousePosition)||OverlayContains(ev.mousePosition,view)||dragging)return;
            if(ev.type==EventType.ScrollWheel&&!CyclePaint(ev)){
                float old=planZoom;planZoom=Mathf.Clamp(planZoom*Mathf.Exp(-ev.delta.y*.10f),.35f,24);
                var center=view.center+planPan;planPan+=(ev.mousePosition-center)*(1-planZoom/Mathf.Max(.001f,old));
                ev.Use();Repaint();
            }else if(ev.type==EventType.MouseDrag&&ev.button==2){planPan+=ev.delta;ev.Use();Repaint();}
        }
        WorkshopOpenings.Preset CurrentOpening(WallFace face=WallFace.B){
            var options=tool==Tool.Door?WorkshopOpenings.Doors:WorkshopOpenings.Windows;
            var p=options[Mathf.Clamp(openingChoice,0,options.Length-1)];
            if(openingPrefab!=null)p.style=WorkshopOpeningStyle.Plain;
            p.span=Mathf.Clamp(openingTileSpan,1,Mathf.Max(draft.width,draft.depth));
            p.width=Mathf.Clamp(openingWidth>0?openingWidth:p.width,.1f,p.span);
            p.sill=tool==Tool.Door?0:Mathf.Clamp(openingSill>=0?openingSill:p.sill,0,draft.wallHeight-.15f);
            p.height=Mathf.Clamp(openingHeight>0?openingHeight:p.height,.1f,draft.OpeningCeiling-p.sill);
            p.rotation=openingPrefab!=null?openingRotation:Vector3.zero;
            p.alignment=FaceAlignment(openingAlignment,face);
            return p;
        }
        bool publishCheckDirty=true;
        WorkshopDesign checkedDesign;
        string publishIssue;
        void DrawReadiness(){
            if((checkedDesign!=draft||publishCheckDirty)&&GUIUtility.hotControl==0){
                checkedDesign=draft;publishCheckDirty=false;
                int storey=draft.activeStorey;
                try{
                    draft.activeStorey=0;
                    publishIssue=WorkshopAssets.Validate(draft);
                    if(publishIssue==null)DestroyImmediate(WorkshopWorldLibrary.CreateDraft(draft,false));
                }catch(System.Exception ex){publishIssue=ex.Message;}
                finally{draft.activeStorey=storey;}
            }
            var style=new GUIStyle(EditorStyles.boldLabel);
            style.normal.textColor=publishIssue==null?Color.green:new Color(1,.3f,.25f);
            GUILayout.Label(new GUIContent(publishIssue==null?"Ready to Publish":"Sim not set",publishIssue),style,GUILayout.Width(146));
        }
        bool editFootprint;
        void DrawPalette(){
            EditorGUILayout.BeginVertical("box",GUILayout.Height(paletteHeight),GUILayout.ExpandHeight(false),GUILayout.ExpandWidth(true));
            EditorGUILayout.BeginHorizontal();GUILayout.Label(roofPalette!=0?"Roof — material library":ToolName(tool)+" — tools & assets",EditorStyles.boldLabel);GUILayout.FlexibleSpace();if(GUILayout.Button("Refresh assets"))RefreshAssets();EditorGUILayout.EndHorizontal();
            ContextTools();
            EditorGUILayout.BeginHorizontal(GUILayout.ExpandHeight(true));
            paletteScroll=EditorGUILayout.BeginScrollView(paletteScroll,GUILayout.Width(PaletteControlsWidth),GUILayout.ExpandHeight(true));
            if(tool==Tool.Roof){if(GUILayout.Button("Materials Lab"))MaterialLabWindow.Open(RegisterMaterial,RoofPaletteMaterial());GUILayout.Label("Roof material catalogue",EditorStyles.boldLabel);roofPalette=EditorGUILayout.Popup(Mathf.Clamp(roofPalette-1,0,6),new[]{"Roof surface","Roof wall","Edge trim","Ridge / hip","Gutter","Soffit","Wall flashing"})+1;GUILayout.Label("Draw roof rectangles in either view; cut with Shift-drag or Erase. Select a section to edit its materials.",EditorStyles.wordWrappedMiniLabel);}
            else if(tool==Tool.Boundaries){DrawBoundaryControls();}
            else if(tool==Tool.Ground){
                showSurfaceMask=EditorGUILayout.Toggle("Show external mask",showSurfaceMask);
                GUILayout.Label("Logical surfaces",EditorStyles.miniBoldLabel);
                foreach(var p in pieces)if(p!=null&&p.layer==BuildingLayer.Ground){
                    var old=GUI.backgroundColor;if(p==plotBrush)GUI.backgroundColor=SuiteNavigation.Selected;
                    if(GUILayout.Button(p.Label)){selectOnly=layerErase=false;plotBrush=p;groundBrush=null;}GUI.backgroundColor=old;
                }
                GUILayout.Label("Shift-drag to erase.",EditorStyles.miniLabel);
            }else if(tool==Tool.SurfaceMask){
                DrawMaskControls();
            }else if(tool==Tool.Outdoor){DrawImportControls(GardenFolder,"Outdoor prop",ChooseOutdoor);
            }else if(tool==Tool.Props){
                DrawFurnitureSettings();DrawImportControls(FurnitureFolder,"Furniture",ChooseFurnitureModel);
            }else if(tool==Tool.Door||tool==Tool.Window){
                DrawOpeningSettings();DrawImportControls(OpeningCategoryFolder,tool==Tool.Door?"Door":"Window",ChooseOpeningModel);
            }else if(tool==Tool.Anchor){
                anchorSlot=SuiteNavigation.Row(anchorSlot,new[]{"1/3","1/2","2/3"},24);
                if(attachmentBrush!=null){GUILayout.Label(attachmentBrush.name,EditorStyles.boldLabel);GUILayout.Label("Click a wall to place the selected attachment.",EditorStyles.wordWrappedMiniLabel);if(GUILayout.Button("Clear selection")){attachmentBrush=null;replaceAttachment=false;}}
                else GUILayout.Label("Select an attachment on the right before placing it.",EditorStyles.wordWrappedMiniLabel);
                DrawImportControls(AttachmentFolder,"Attachment",AssignAttachment);
            }
            else if(tool==Tool.Erase)eraseFloor=EditorGUILayout.Toggle("Erase floors",eraseFloor);
            else if(tool==Tool.Paint){
                if(!threeD)paintTarget=EditorGUILayout.Popup("Plan target",paintTarget,new[]{"Auto","Floor / ground","Frame","Insert","Facade","Sign","Cornice","Pilaster","Stallriser","Shop frame","Shutter","Housing","Panel","Border"});
                GUILayout.Label("Release to paint. Esc cancels. Alt-scroll cycles targets. Alt-click samples.",EditorStyles.wordWrappedMiniLabel);
            }
            else if(tool==Tool.Access)GUILayout.Label("Click the outer plot boundary to set road frontage and access together.",EditorStyles.wordWrappedMiniLabel);
            else if(tool==Tool.Entrance)GUILayout.Label("Select the exterior face of a door.",EditorStyles.wordWrappedMiniLabel);
            else if(tool==Tool.Floor){
                if(draft.activeStorey>0){
                    editFootprint=SuiteNavigation.Row(editFootprint?1:0,new[]{"Floor panels","Footprint"},24)==1;
                    if(!editFootprint){
                        using(new EditorGUILayout.HorizontalScope()){
                            if(GUILayout.Button("Open all below")){Change("Remove upper flooring");draft.SetUpperPanels(false);}
                            if(GUILayout.Button("Fill all")){Change("Restore upper flooring");draft.SetUpperPanels(true);}
                        }
                        GUILayout.Label("Drag to fill. Shift-drag to open to below (dark blue). Walls and roofs stay in place.",EditorStyles.wordWrappedMiniLabel);
                    }
                }
                if(draft.activeStorey==0||editFootprint)
                    GUILayout.Label("Drag to extend the storey footprint. Shift-drag to shrink it. This changes wall and roof support.",EditorStyles.wordWrappedMiniLabel);
            }
            else GUILayout.Label("Draw or select grid edges. Materials are applied in Painting mode.",EditorStyles.wordWrappedMiniLabel);
            DrawCatalogueAssetViewer(SelectedCatalogueAsset());
            EditorGUILayout.EndScrollView();
            var separator=GUILayoutUtility.GetRect(1,1,GUILayout.Width(1),GUILayout.ExpandHeight(true));
            if(Event.current.type==EventType.Repaint)EditorGUI.DrawRect(separator,new Color(.45f,.45f,.45f,.6f));
            materialScroll=EditorGUILayout.BeginScrollView(materialScroll,GUILayout.ExpandWidth(true),GUILayout.ExpandHeight(true));
            if(detailMaterialAssign!=null){
                GUILayout.Label(detailMaterialLabel+" — material library",EditorStyles.boldLabel);
                if(GUILayout.Button("Back to tool assets"))ClearDetailMaterialPicker();
                else{
                    if(GUILayout.Button("Materials Lab"))MaterialLabWindow.Open(detailMaterialAssign,detailMaterialRead());
                    DrawAssetGrid(materials,detailMaterialRead(),m=>detailMaterialAssign?.Invoke(m),"Default");
                }
            }else if(tool==Tool.Roof){
                DrawAssetGrid(materials,RoofPaletteMaterial(),AssignRoofPaletteMaterial,"Default");
                using(new EditorGUI.DisabledScope(RoofPaletteMaterial()==null))if(GUILayout.Button("Edit selected roof material"))InspectMaterial(RoofPaletteMaterial());
            }else if(tool==Tool.Boundaries){DrawBoundaryCatalogue();
            }else if(tool==Tool.Door||tool==Tool.Window){
                DrawOpeningCatalogue();
            }else if(tool==Tool.SurfaceMask){
                DrawMaskCatalogue();
            }else if(tool==Tool.Outdoor){DrawOutdoorCatalogue();
            }else if(tool==Tool.Props){
                DrawFurnitureCatalogue();
            }else if(tool==Tool.Anchor){
                var assets=FindCategoryAssets(AttachmentFolder);
                if(assets.Length==0)EditorGUILayout.HelpBox("No attachment models yet. Import a prefab using the controls on the left.",MessageType.Info);
                DrawAssetGrid(assets,attachmentBrush,AssignAttachment,null);
            }else if(tool==Tool.Paint){
                GUILayout.Label("Workshop materials",EditorStyles.miniBoldLabel);
                if(tool==Tool.Ground)GUILayout.Label("Surface classification is independent of material paint.",EditorStyles.wordWrappedMiniLabel);
                if(tool==Tool.Ground&&GUILayout.Button("Use logical surface default"))groundBrush=null;
                if(tool==Tool.Floor&&GUILayout.Button("Use floor default"))floorBrush=null;
                Material selected=tool==Tool.Ground?groundBrush:tool==Tool.Floor?floorBrush:brush;
                DrawAssetGrid(materials,selected,m=>{
                    if(m==null)return;
                    if(tool==Tool.Ground)groundBrush=m;else if(tool==Tool.Floor)floorBrush=m;else brush=m;
                    InspectMaterial(m);
                    if(!draft.paintPalette.Contains(m)){Change("Add material to design palette");draft.paintPalette.Add(m);}
                },null);
                EditorGUILayout.BeginHorizontal();
                if(GUILayout.Button("New material"))CreatePaintMaterial();
                if(GUILayout.Button("Materials Lab"))MaterialLabWindow.Open(RegisterMaterial,selected);
                if(GUILayout.Button("Brick lab"))WorkshopBrickLab.Open(RegisterMaterial);
                if(GUILayout.Button("Import selected material"))ImportPaintMaterial(Selection.activeObject as Material);
                EditorGUILayout.EndHorizontal();
            }else GUILayout.Label(tool==Tool.Ground?"Select the logical surface on the left. Use Painting to colour it.":"Switch to Painting for surface materials.",EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.EndScrollView();EditorGUILayout.EndHorizontal();EditorGUILayout.EndVertical();
        }
        void CreatePaintMaterial(){
            WorkshopAssets.Folder(MaterialFolder);
            var path=EditorUtility.SaveFilePanelInProject("New Workshop material","New Surface","mat","Choose a material name",MaterialFolder);
            if(string.IsNullOrEmpty(path))return;
            if(!path.StartsWith(MaterialFolder+"/",StringComparison.Ordinal)||AssetDatabase.LoadMainAssetAtPath(path)!=null){status="Choose a new filename inside the Workshop materials folder.";return;}
            var shader=Shader.Find("Universal Render Pipeline/Lit")??Shader.Find("Standard")??Shader.Find("Unlit/Color");
            if(shader==null){status="No supported material shader.";return;}
            var m=new Material(shader);AssetDatabase.CreateAsset(m,path);AssetDatabase.SaveAssets();RegisterMaterial(m);
        }
        void ImportPaintMaterial(Material m){
            if(m==null){status="Select a material in Unity's Project window first.";return;}
            WorkshopAssets.Folder(MaterialFolder);
            var src=AssetDatabase.GetAssetPath(m);
            if(src.StartsWith(MaterialFolder+"/",StringComparison.Ordinal)){RegisterMaterial(m);return;}
            var path=AssetDatabase.GenerateUniqueAssetPath(MaterialFolder+"/"+m.name+".mat");
            var copy=new Material(m);AssetDatabase.CreateAsset(copy,path);AssetDatabase.SaveAssets();RegisterMaterial(copy);
        }
        void RegisterMaterial(Material m){
            if(!draft||!m)return;
            if(!draft.paintPalette.Contains(m)){Change("Add Workshop material");draft.paintPalette.Add(m);}
            if(tool==Tool.Ground)groundBrush=m;else if(tool==Tool.Floor)floorBrush=m;else brush=m;
            InspectMaterial(m);RefreshAssets();status="Material ready: "+m.name;
        }
        Material PreviewGroundMaterial(WorkshopPlotItem item){
            if(groundPreviewMaterials.TryGetValue(item.piece,out var m)&&m!=null)return m;
            var shader=Shader.Find("Universal Render Pipeline/Unlit")??Shader.Find("Unlit/Texture")??Shader.Find("Sprites/Default");
            if(shader==null)return draft.plaster;
            m=new Material(shader){hideFlags=HideFlags.HideAndDontSave};
            var def=surfaceLibrary==null?null:surfaceLibrary.ForPiece(item.piece);
            var tint=def!=null&&def.texture!=null?def.tint:item.piece.placeholderColor;
            if(m.HasProperty("_BaseColor"))m.SetColor("_BaseColor",tint);if(m.HasProperty("_Color"))m.SetColor("_Color",tint);
            if(def!=null&&def.texture!=null){if(m.HasProperty("_BaseMap"))m.SetTexture("_BaseMap",def.texture);if(m.HasProperty("_MainTex"))m.SetTexture("_MainTex",def.texture);}
            groundPreviewMaterials[item.piece]=m;return m;
        }
        void SamplePaint(WorkshopGeometry.Pick p){
            Material m=null;
            var shop=WorkshopShopfront.Leader(draft,p.wall);
            if(p.piece!=null&&p.piece.material)m=p.piece.material;
            else if(p.imported&&p.wall!=null&&p.wall.insertPrefab!=null){
                var rr=p.wall.insertPrefab.GetComponentsInChildren<MeshRenderer>(true);
                if(p.renderer>=0&&p.renderer<rr.Length){var mats=rr[p.renderer].sharedMaterials;if(p.slot>=0&&p.slot<mats.Length)m=WorkshopGeometry.OpeningPaintMaterial(p.wall,p.renderer,p.slot,mats[p.slot]);}
            }
            else if(shop!=null&&(int)p.surface>=(int)WorkshopGeometry.Surface.ShopFascia)m=WorkshopShopfront.SectionMaterial(draft,shop.shop,p.surface);
            else if(p.wall!=null&&p.surface==WorkshopGeometry.Surface.Facade){var w=draft.OpeningLeader(p.wall);m=w.facade?.material??(p.face==WallFace.A?w.faceA:w.faceB)??draft.plaster;}
            else if(p.wall!=null){var w=draft.OpeningLeader(p.wall);m=p.surface==WorkshopGeometry.Surface.Frame?(w.openingFrameMaterial!=null?w.openingFrameMaterial:draft.frame):p.surface==WorkshopGeometry.Surface.Insert?(w.openingInsertMaterial!=null?w.openingInsertMaterial:w.kind==WallKind.Window||w.openingStyle==WorkshopOpeningStyle.GlassDouble?draft.glass:draft.door):p.cap?w.cap:p.face==WallFace.A?w.faceA:w.faceB;}
            else if(p.floor!=null)m=p.floor.material??draft.floor;
            else if(p.ground!=null)m=p.ground.material;
            if(m!=null){brush=m;if(Array.IndexOf(materials,m)>=0)InspectMaterial(m);status="Sampled "+m.name;}else status="This surface uses its default material.";
        }
        WorkshopWall previewDiagramWall;
        WorkshopGeometry.Surface previewDiagramSurface;
        void DrawHoverMesh(WorkshopGeometry.Pick p){
            bool diagram=previewDiagramWall!=null;
            if(diagram)p=new WorkshopGeometry.Pick{wall=previewDiagramWall,surface=previewDiagramSurface};
            if(!paintingStroke&&p.wall==null&&p.floor==null&&p.ground==null||tool==Tool.Paint&&p.cap||tool==Tool.Erase&&(p.wall==null||p.wall.kind==WallKind.Solid))return;
            if(hoverMaterial==null){
                var shader=Shader.Find("Universal Render Pipeline/Unlit")??Shader.Find("Sprites/Default");if(shader==null)return;
                hoverMaterial=new Material(shader){hideFlags=HideFlags.HideAndDontSave};var green=new Color(1f,1f,1f,.10f);
                if(hoverMaterial.HasProperty("_Surface"))hoverMaterial.SetFloat("_Surface",1);if(hoverMaterial.HasProperty("_Blend"))hoverMaterial.SetFloat("_Blend",0);if(hoverMaterial.HasProperty("_AlphaClip"))hoverMaterial.SetFloat("_AlphaClip",0);hoverMaterial.DisableKeyword("_ALPHATEST_ON");if(hoverMaterial.HasProperty("_SrcBlend"))hoverMaterial.SetFloat("_SrcBlend",(float)UnityEngine.Rendering.BlendMode.SrcAlpha);if(hoverMaterial.HasProperty("_DstBlend"))hoverMaterial.SetFloat("_DstBlend",(float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);if(hoverMaterial.HasProperty("_ZWrite"))hoverMaterial.SetFloat("_ZWrite",0);hoverMaterial.SetOverrideTag("RenderType","Transparent");hoverMaterial.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");hoverMaterial.DisableKeyword("_ALPHAPREMULTIPLY_ON");hoverMaterial.renderQueue=(int)UnityEngine.Rendering.RenderQueue.Transparent;
                if(hoverMaterial.HasProperty("_BaseColor"))hoverMaterial.SetColor("_BaseColor",green);if(hoverMaterial.HasProperty("_Color"))hoverMaterial.SetColor("_Color",green);
            }
            var tint=tool==Tool.Paint?new Color(0,1,1,.55f):diagram?new Color(.18f,.95f,.85f,.45f):tool==Tool.Erase?new Color(1,.25f,.2f,.18f):new Color(1,1,1,.12f);
            if(hoverMaterial.HasProperty("_BaseColor"))hoverMaterial.SetColor("_BaseColor",tint);if(hoverMaterial.HasProperty("_Color"))hoverMaterial.SetColor("_Color",tint);
            if(hoverMesh==null)hoverMesh=new Mesh{hideFlags=HideFlags.HideAndDontSave,name="Workshop paint hover"};
            var verts=new List<Vector3>();var indices=new List<int>();
            foreach(var t in geometry.picks){
                bool same=diagram?t.pick.wall==p.wall&&t.pick.surface==p.surface:
                    tool==Tool.Paint?!t.pick.cap&&(SamePaint(t.pick,p)||stroke.Exists(q=>SamePaint(t.pick,q))):
                    p.wall!=null?t.pick.wall==p.wall:p.floor!=null?t.pick.floor==p.floor:t.pick.ground==p.ground;
                if(!same)continue;
                var n=Vector3.Cross(t.b-t.a,t.c-t.a).normalized*.003f;int k=verts.Count;
                if(tool!=Tool.Paint){verts.Add(t.a+n);verts.Add(t.b+n);verts.Add(t.c+n);indices.Add(k);indices.Add(k+1);indices.Add(k+2);continue;}
                float Station(Vector3 v)=>v.x+v.y+v.z;
                float lo=Mathf.Min(Station(t.a),Mathf.Min(Station(t.b),Station(t.c)));
                float hi=Mathf.Max(Station(t.a),Mathf.Max(Station(t.b),Station(t.c)));
                List<Vector3> Clip(List<Vector3> poly,float edge,bool above){
                    var output=new List<Vector3>();
                    if(poly.Count==0)return output;
                    var a=poly[poly.Count-1];
                    foreach(var b in poly){
                        float da=Station(a)-edge,db=Station(b)-edge;
                        bool ia=above?da>=0:da<=0,ib=above?db>=0:db<=0;
                        if(ia!=ib)output.Add(Vector3.Lerp(a,b,da/(da-db)));
                        if(ib)output.Add(b);a=b;
                    }
                    return output;
                }
                for(float at=Mathf.Floor(lo/.18f)*.18f;at<=hi;at+=.18f){
                    var poly=Clip(Clip(new List<Vector3>{t.a,t.b,t.c},at,true),at+.012f,false);
                    if(poly.Count<3)continue;
                    k=verts.Count;foreach(var v in poly)verts.Add(v+n);
                    for(int j=2;j<poly.Count;j++){indices.Add(k);indices.Add(k+j-1);indices.Add(k+j);}
                }
            }
            if(verts.Count==0)return;hoverMesh.Clear();hoverMesh.SetVertices(verts);hoverMesh.SetTriangles(indices,0);hoverMesh.RecalculateNormals();hoverMesh.RecalculateBounds();
            preview.DrawMesh(hoverMesh,Matrix4x4.identity,hoverMaterial,0);
        }
        void DrawPlotBoundary(Rect r,Vector3 pos,Quaternion rot,float aspect,float ortho){
            var inverse=Quaternion.Inverse(rot);
            Vector3 P(float x,float y){var q=inverse*(new Vector3(x,y,-.025f)-pos);return new Vector3(r.center.x+q.x/(ortho*aspect)*r.width*.5f,r.center.y-q.y/ortho*r.height*.5f,0);}
            Handles.BeginGUI();var old=Handles.color;Handles.color=new Color(.96f,.82f,.28f,.9f);
            var corners=new[]{P(0,0),P(draft.width,0),P(draft.width,draft.depth),P(0,draft.depth)};
            for(int i=0;i<4;i++){var a=corners[i];var b=corners[(i+1)%4];var delta=b-a;float lo=0,hi=1;
                bool Clip(float p,float q){if(Mathf.Abs(p)<.00001f)return q>=0;float t=q/p;if(p<0)lo=Mathf.Max(lo,t);else hi=Mathf.Min(hi,t);return lo<=hi;}
                if(Clip(-delta.x,a.x-r.x)&&Clip(delta.x,r.xMax-a.x)&&Clip(-delta.y,a.y-r.y)&&Clip(delta.y,r.yMax-a.y))Handles.DrawAAPolyLine(2,a+delta*lo,a+delta*hi);
            }Handles.color=old;Handles.EndGUI();
        }
        static Mesh MakePreviewCube(){
            var m=new Mesh{name="Workshop preview cube",hideFlags=HideFlags.HideAndDontSave};
            var vertices=new List<Vector3>();var triangles=new List<int>();var uv=new List<Vector2>();
            foreach(var n in new[]{Vector3.right,Vector3.left,Vector3.up,Vector3.down,Vector3.forward,Vector3.back}){
                var a=Vector3.Cross(n,Mathf.Abs(n.y)>.5f?Vector3.forward:Vector3.up).normalized*.5f;var b=Vector3.Cross(n,a).normalized*.5f;
                var c=n*.5f;int k=vertices.Count;vertices.Add(c-a-b);vertices.Add(c+a-b);vertices.Add(c+a+b);vertices.Add(c-a+b);
                uv.Add(Vector2.zero);uv.Add(Vector2.right);uv.Add(Vector2.one);uv.Add(Vector2.up);
                triangles.Add(k);triangles.Add(k+1);triangles.Add(k+2);triangles.Add(k);triangles.Add(k+2);triangles.Add(k+3);
            }
            m.SetVertices(vertices);m.SetUVs(0,uv);m.SetTriangles(triangles,0);m.RecalculateNormals();m.RecalculateBounds();return m;
        }
        void DrawPreviewFurniture(){
            foreach(var item in draft.plotItems){
                if(item==null||item.piece==null||item.piece.layer!=BuildingLayer.Props)continue;
                var pos=WorkshopGeometry.PropPosition(item);
                var rot=WorkshopGeometry.PropRotation(item);
                if(item.prefab!=null){
                    var root=item.prefab.transform;var matrix=WorkshopGeometry.PropMatrix(item);
                    foreach(var mf in item.prefab.GetComponentsInChildren<MeshFilter>(true)){
                        var mr=mf.GetComponent<MeshRenderer>();if(mf.sharedMesh==null||mr==null)continue;
                        var local=root.worldToLocalMatrix*mf.transform.localToWorldMatrix;var mats=mr.sharedMaterials;
                        for(int i=0;i<Mathf.Min(mf.sharedMesh.subMeshCount,mats.Length);i++)if(mats[i]!=null)PreviewMesh(mf.sharedMesh,matrix*local,mats[i],i);
                    }
                }else{
                    if(cubeMesh==null){
                        cubeMesh=MakePreviewCube();
                    }
                    if(propPreviewMaterial==null){var shader=Shader.Find("Universal Render Pipeline/Unlit")??Shader.Find("Unlit/Color");if(shader==null)return;propPreviewMaterial=new Material(shader){hideFlags=HideFlags.HideAndDontSave};}
                    var size=item.piece.SafeVisualSize;float height=item.piece.Label=="Cupboard"?1.15f:item.piece.Label=="Counter"?.85f:.42f;
                    var tint=draft.category==BuildingCategory.Shop||draft.category==BuildingCategory.Industrial||draft.category==BuildingCategory.Other?new Color(.43f,.44f,.45f):new Color(.45f,.39f,.32f);if(propPreviewMaterial.HasProperty("_BaseColor"))propPreviewMaterial.SetColor("_BaseColor",tint);if(propPreviewMaterial.HasProperty("_Color"))propPreviewMaterial.SetColor("_Color",tint);
                    PreviewMesh(cubeMesh,WorkshopGeometry.PlaceholderMatrix(item),propPreviewMaterial,0);
                }
            }
        }
    }
}
