using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Aftermath.Buildings;

namespace Aftermath.BuildingWorkshop.Editor
{
    public sealed partial class WorkshopWindow
    {
        static readonly Color Forest=new Color32(57,122,83,255),HeaderGreen=new Color32(37,75,57,255),
            Charcoal=new Color32(39,47,45,251),Hairline=new Color32(68,102,85,255);
        [SerializeField] float inspectorHeight=480;
        bool importOpen,buildingOpen,fromGlobal,autoRoofOpen,toolsCollapsed;
        string trayQuery="";
        Vector2 toolScroll;
        Rect lastView;
        bool GlobalActive=>tool==Tool.Select&&!buildingOpen;
        bool RoofInspector=>SelectedRoof!=null||autoRoofOpen&&!draft.ManualRoofs;
        bool HasInspector=>buildingOpen||inspectedMaterial||tool!=Tool.Paint&&(
            SelectedWall!=null||SelectedFloor!=null||selectedGround!=null||SelectedProp!=null||
            SelectedAttachment!=null||gardenSelection!=null||tool==Tool.Boundaries&&SelectedBoundary!=null||
            tool==Tool.Corner&&selectedCorner.x>=0||tool==Tool.Roof&&RoofInspector);
        void ResetWorkspace(){
            importOpen=buildingOpen=fromGlobal=autoRoofOpen=toolsCollapsed=false;
            styleBrush=null;trayQuery="";toolScroll=Vector2.zero;
        }
        void EnterGlobal(){
            bool exterior=showExterior;
            SwitchTool(Tool.Select);ClearSelection();
            if(exterior)SetRoofPreview(true);
        }
        void OpenBuilding(){EnterGlobal();buildingOpen=true;scrollRight=Vector2.zero;}
        static bool WorkspaceButton(string label,bool active){
            var old=GUI.backgroundColor;
            if(active)GUI.backgroundColor=Forest;
            bool clicked=GUILayout.Button(new GUIContent(label,label),GUILayout.Height(28));
            GUI.backgroundColor=old;return clicked;
        }
        bool Matches(string name)=>string.IsNullOrWhiteSpace(trayQuery)||
            (name??"").IndexOf(trayQuery.Trim(),StringComparison.OrdinalIgnoreCase)>=0;
        bool MaterialTray=>detailMaterialAssign!=null||tool==Tool.Roof||tool==Tool.Paint;
        float TraySize=>Mathf.Clamp(MaterialTray?materialIconSize:tool==Tool.Door?doorIconSize:
            tool==Tool.Window?windowIconSize:furnitureIconSize,36,144);
        [SerializeField] Vector2 settingsOffset=new Vector2(-1,-1),propertiesOffset=new Vector2(-1,-1);
        float settingsContentHeight=190;
        string PanelKey(bool settings)=>"Aftermath.Workshop."+ (settings?"Settings":"Properties");
        Rect PlacePanel(Rect initial,Rect view,bool settings){
            var offset=settings?settingsOffset:propertiesOffset;
            if(offset.x<0){
                string key=PanelKey(settings);
                offset=new Vector2(EditorPrefs.GetFloat(key+".x",-1),EditorPrefs.GetFloat(key+".y",-1));
            }
            if(offset.x>=0)initial.position=view.position+offset;
            return FitPanel(initial,view);
        }
        static Rect FitPanel(Rect r,Rect view){
            r.width=Mathf.Min(r.width,view.width);r.height=Mathf.Min(r.height,view.height);
            r.x=Mathf.Clamp(r.x,view.x,view.xMax-r.width);
            r.y=Mathf.Clamp(r.y,view.y,view.yMax-r.height);
            return r;
        }
        void RememberPanel(Rect r,Rect view,bool settings){
            var offset=r.position-view.position;
            if(settings)settingsOffset=offset;else propertiesOffset=offset;
            string key=PanelKey(settings);
            EditorPrefs.SetFloat(key+".x",offset.x);EditorPrefs.SetFloat(key+".y",offset.y);
        }
        void TrayHeader(){
            var header=GUILayoutUtility.GetRect(1,28,GUILayout.ExpandWidth(true));
            Shade(header,HeaderGreen);
            float y=header.y+(header.height-20)*.5f;
            float right=header.xMax-8;
            Rect Take(float width){
                right-=width;
                var rect=new Rect(right,y,width,20);
                right-=6;
                return rect;
            }
            var slider=Take(108);
            var iconLabel=Take(60);
            var refresh=Take(110);
            bool newStyle=!MaterialTray&&(tool==Tool.Window||tool==Tool.Door||tool==Tool.Boundaries);
            float searchWidth=Mathf.Clamp(Mathf.Min(position.width*.19f,right-header.x-125-(newStyle?106:0)),60,320);
            var search=Take(searchWidth);
            var create=newStyle?Take(100):default;
            GUI.Label(new Rect(header.x+8,y,105,20),MaterialTray?"Materials":ToolName(tool),EditorStyles.boldLabel);
            if(newStyle&&GUI.Button(create,"+ New Style"))BeginStyle();
            var query=GUI.TextField(search,trayQuery,EditorStyles.toolbarSearchField);
            if(query!=trayQuery){trayQuery=query;materialScroll=Vector2.zero;}
            if(GUI.Button(refresh,"Refresh Assets"))RefreshAssets();
            GUI.Label(iconLabel,"Icon Size");
            EditorGUI.BeginChangeCheck();
            float size=GUI.HorizontalSlider(slider,TraySize,36,144);
            if(EditorGUI.EndChangeCheck()){
                if(MaterialTray)materialIconSize=size;
                else if(tool==Tool.Door)doorIconSize=size;
                else if(tool==Tool.Window)windowIconSize=size;
                else furnitureIconSize=size;
            }
        }
        static void Shade(Rect rect,Color color){if(Event.current.type==EventType.Repaint)EditorGUI.DrawRect(rect,color);}
        static void PanelFrame(Rect rect){
            Shade(rect,Hairline);Shade(new Rect(rect.x+1,rect.y+1,rect.width-2,rect.height-2),Charcoal);
            Shade(new Rect(rect.x+1,rect.y+1,rect.width-2,26),HeaderGreen);
        }
        Rect InspectorArea(Rect view){
            if(!HasInspector)return default;
            float top=SaveRect(view).yMax+5;
            float width=Mathf.Min(inspectorWidth,view.width-420);
            return PlacePanel(new Rect(view.xMax-width-6,top,width,Mathf.Max(1,Mathf.Min(inspectorHeight,view.height-10))),view,false);
        }
        Rect SettingsArea(Rect view){
            if(tool==Tool.Select)return default;
            float left=LayerRect(view).xMax+6;
            float end=Mathf.Min(HasInspector?view.xMax-Mathf.Min(inspectorWidth,view.width-420)-13:view.xMax,CameraRect(view).x-7);
            float width=Mathf.Min(420,end-left);
            float height=toolsCollapsed?28:Mathf.Min(view.height-14,30+settingsContentHeight);
            return PlacePanel(new Rect(left,view.yMax-height-6,width,height),view,true);
        }
        bool WorkspaceContains(Vector2 point,Rect view)=>InspectorArea(view).Contains(point)||SettingsArea(view).Contains(point);
        void DrawWorkspacePanels(Rect view){
            // BeginArea also needs a layout pass, when GetRect still returns a dummy.
            if(view.width>20&&view.height>20)lastView=view;
            else view=lastView;
            if(view.width<20)view=new Rect(0,0,position.width,260);
            var settings=SettingsArea(view);var inspector=InspectorArea(view);
            // Separate IMGUI windows have their own keyboard and pointer ID sequences.
            // A repaint-only preview handle must never change a delayed field's ID.
            BeginWindows();
            try{
                if(settings.width>0){
                    var moved=GUI.Window(47001,settings,_=>SettingsWindow(new Rect(Vector2.zero,settings.size)),GUIContent.none,GUIStyle.none);
                    if(moved.position!=settings.position){RememberPanel(FitPanel(moved,view),view,true);Repaint();}
                }
                if(inspector.width>0){
                    var moved=GUI.Window(47002,inspector,_=>InspectorWindow(new Rect(Vector2.zero,inspector.size)),GUIContent.none,GUIStyle.none);
                    if(moved.position!=inspector.position){RememberPanel(FitPanel(moved,view),view,false);Repaint();}
                }
            }finally{EndWindows();}
        }
        void SettingsWindow(Rect settings){
                PanelFrame(settings);
                GUILayout.BeginArea(settings);
                try{
                    using(new EditorGUILayout.HorizontalScope(GUILayout.Height(24))){
                        if(GUILayout.Button(toolsCollapsed?"▸":"▾",GUILayout.Width(24),GUILayout.Height(22))){
                            toolsCollapsed=!toolsCollapsed;GUIUtility.ExitGUI();
                        }
                        GUILayout.Label(ToolName(tool)+"  /  Tool Settings",EditorStyles.whiteBoldLabel,GUILayout.Height(22));
                    }
                    if(!toolsCollapsed){
                        toolScroll=EditorGUILayout.BeginScrollView(toolScroll);
                        try{
                            EditorGUILayout.BeginVertical();
                            try{DrawFloatingTools();}finally{EditorGUILayout.EndVertical();}
                            if(Event.current.type==EventType.Repaint){
                                float height=GUILayoutUtility.GetLastRect().height+8;
                                if(Mathf.Abs(height-settingsContentHeight)>1){settingsContentHeight=height;Repaint();}
                            }
                        }finally{EditorGUILayout.EndScrollView();}
                    }
                }finally{GUILayout.EndArea();}
                GUI.DragWindow(new Rect(26,0,Mathf.Max(0,settings.width-26),24));
        }
        void InspectorWindow(Rect inspector){
                PanelFrame(inspector);
                Split(new Rect(inspector.x,inspector.y,6,inspector.height-6),true);
                ResizeHeight(new Rect(inspector.x,inspector.yMax-6,inspector.width,6),inspector.height);
                GUILayout.BeginArea(new Rect(inspector.x+7,inspector.y,inspector.width-9,inspector.height-6));
                try{
                    using(new EditorGUILayout.HorizontalScope(GUILayout.Height(24))){
                        GUILayout.Label(inspectedMaterial?"Material":buildingOpen?"Building properties":ToolName(tool)+"  /  "+(draft.activeStorey==0?"Ground":"Level "+draft.activeStorey),EditorStyles.whiteBoldLabel);
                        if(GUILayout.Button(new GUIContent("×","Clear selection"),GUILayout.Width(26),GUILayout.Height(20))){
                            ClearSelection();ReleaseMaterialInspector();GUIUtility.ExitGUI();
                        }
                    }
                    scrollRight=EditorGUILayout.BeginScrollView(scrollRight);
                    try{DrawInspectorGroups();}finally{EditorGUILayout.EndScrollView();}
                }finally{GUILayout.EndArea();}
                GUI.DragWindow(new Rect(7,0,inspector.width-40,24));
        }
        void ResizeHeight(Rect grip,float current){
            EditorGUIUtility.AddCursorRect(grip,MouseCursor.ResizeVertical);
            var e=Event.current;int id=GUIUtility.GetControlID(FocusType.Passive,grip);
            Shade(grip,Hairline);
            if(e.type==EventType.MouseDown&&grip.Contains(e.mousePosition)&&e.button==0&&GUIUtility.hotControl==0){
                GUIUtility.hotControl=id;e.Use();
            }else if(GUIUtility.hotControl==id){
                if(e.type==EventType.MouseDrag){inspectorHeight=Mathf.Max(110,current+e.delta.y);e.Use();Repaint();}
                else if(e.type==EventType.MouseUp){GUIUtility.hotControl=0;e.Use();}
            }
        }
        enum Section { Dimensions,Frame,Glazing,Bay,Trim,Materials,Facade,Canopy,Roof,Gutters,Boundary,Building,Details,General,World,WallDetail,Bands,Attachments,Validation }
        static readonly string[] IconNames={"RectTool","Grid.BoxTool","GridLayoutGroup Icon","Prefab Icon","EditCollider",
            "Material Icon","MeshRenderer Icon","Cloth Icon","SceneViewOrtho","LineRenderer Icon","Grid Icon","Settings","d_UnityEditor.InspectorWindow","Settings","World","MeshRenderer Icon","Grid Icon","Prefab Icon","d_UnityEditor.InspectorWindow"};
        readonly Dictionary<string,Section> lastSections=new Dictionary<string,Section>();
        Section Tabs(string key,List<Section> sections){
            if(!lastSections.TryGetValue(key,out var active)||!sections.Contains(active))active=sections[0];
            if(sections.Count>1){
                using(new EditorGUILayout.HorizontalScope()){
                    foreach(var tab in sections){
                        var icon=EditorGUIUtility.FindTexture(IconNames[(int)tab])??EditorGUIUtility.FindTexture("Settings");
                        var old=GUI.backgroundColor;if(active==tab)GUI.backgroundColor=Forest;
                        bool click=GUILayout.Button(new GUIContent(icon?"":tab.ToString().Substring(0,1),icon,tab.ToString()),GUILayout.Width(32),GUILayout.Height(32));
                        GUI.backgroundColor=old;
                        if(click&&active!=tab){
                            lastSections[key]=tab;GUI.FocusControl(null);scrollRight=Vector2.zero;ClearDetailMaterialPicker();GUIUtility.ExitGUI();
                        }
                    }
                }
                GUILayout.Label(active.ToString(),EditorStyles.boldLabel);
            }
            return active;
        }
        void DrawInspectorGroups(){
            if(inspectedMaterial&&DrawMaterialInspector())return;
            if(buildingOpen){
                var tab=Tabs("building",new List<Section>{Section.General,Section.World,Section.WallDetail,Section.Bands,Section.Attachments,Section.Validation});
                DrawBuildingSection(tab);return;
            }
            var wall=SelectedWall;
            if(wall==null||wall.hasShop||shopLayoutFor==wall){DrawRightContent();return;}
            bool window=wall.kind==WallKind.Window,opening=wall.kind!=WallKind.Solid;
            bool outside=wall.exterior&&!wall.partyWall,bay=wall.architecturalDetail?.extension?.bay==true;
            var groups=new List<Section>{Section.Dimensions};
            if(window&&!wall.insertPrefab){groups.Add(Section.Frame);groups.Add(Section.Glazing);}
            if(window&&!wall.insertPrefab&&draft.activeStorey==0&&(outside||bay))groups.Add(Section.Bay);
            if(wall.kind==WallKind.Door&&outside)groups.Add(Section.Canopy);
            if(opening&&outside&&!bay)groups.Add(Section.Trim);
            groups.Add(Section.Materials);
            if(!wall.partyWall)groups.Add(Section.Facade);
            var section=Tabs("wall."+wall.kind+(wall.insertPrefab?".imported":""),groups);
            switch(section){
                case Section.Dimensions:
                    if(opening){
                        DrawSelectedOpening(wall);
                        if(wall.insertPrefab){
                            EditorGUILayout.HelpBox("Model pivot at opening bottom centre. Local X spans width, Y up, +Z faces A.",MessageType.Info);
                            if(window&&outside&&draft.activeStorey==0)DrawOpeningDetail(wall,Section.Bay);
                        }
                    }
                    DrawSurfaceInspector();break;
                case Section.Facade:DrawWallFacade(wall);DrawWallPlinth(wall);break;
                case Section.Materials:
                    DrawSurfaceInspector(true);
                    if(opening){
                        BrowseDetailMaterial("Frame",wall.openingFrameMaterial,()=>wall.openingFrameMaterial,m=>{Change("Paint frame");wall.openingFrameMaterial=m;},draft.frame);
                        BrowseDetailMaterial("Insert",wall.openingInsertMaterial,()=>wall.openingInsertMaterial,m=>{Change("Paint insert");wall.openingInsertMaterial=m;},window||wall.openingStyle==WorkshopOpeningStyle.GlassDouble?draft.glass:draft.door);
                    }
                    break;
                default:DrawOpeningDetail(wall,section);break;
            }
        }
    }
}
