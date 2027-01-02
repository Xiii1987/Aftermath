using UnityEditor;
using UnityEngine;
using Aftermath.Prototype.Editor;
using Aftermath.Prototype;
using Aftermath.Stylise;

namespace Aftermath.BuildingWorkshop.Editor
{
    // Keep the existing Workshop window identity so Unity restores saved layouts and drafts.
    public sealed partial class WorkshopWindow
    {
        internal enum Page { Sandbox, World, Workshop, Materials, Lighting, Props, Characters, Township, Home, Interface }
        static readonly string[] Pages={"Sandbox Manager","World Builder","Building Workshop","Materials Lab","Stylise / Lighting","Prop Workshop","Character Lab","Township","Home","Interface Workshop"};
        [SerializeField] TownshipPanel township;
        [SerializeField] Page page=Page.Home;
        [SerializeField] PrototypeTools sandbox;
        [SerializeField] UrbanWorldBuilder world;
        [SerializeField] MaterialLabWindow lab;
        [SerializeField] CharacterAnimationPreviewWindow characterLab;

        [MenuItem("Aftermath/Aftermath Suite",false,1)]
        static void OpenSuite()=>Navigate(Page.Home).Focus();

        // Focus existing windows only. Do not close, recreate or select a Suite page.
        [UnityEditor.ShortcutManagement.Shortcut("Aftermath/Toggle Suite focus",KeyCode.F8,
            UnityEditor.ShortcutManagement.ShortcutModifiers.Shift)]
        static void ToggleSuiteFocus(){
            if(EditorGUIUtility.editingTextField||GUIUtility.hotControl!=0)return;
            if(focusedWindow is WorkshopWindow){
                var scene=SceneView.lastActiveSceneView;
                if(scene)scene.Focus();
                return;
            }
            foreach(var suite in Resources.FindObjectsOfTypeAll<WorkshopWindow>())
                if(suite){suite.Focus();return;}
        }

        internal static WorkshopWindow Navigate(Page destination){
            var host=GetWindow<WorkshopWindow>("Aftermath Suite");
            host.page=destination;
            host.Repaint();
            return host;
        }

        T Panel<T>(ref T panel) where T:ScriptableObject {
            if(!panel){
                panel=CreateInstance<T>();
                panel.hideFlags=HideFlags.HideAndDontSave;
            }
            return panel;
        }
        internal UrbanWorldBuilder WorldPanel {
            get { var p=Panel(ref world);p.host=this;return p; }
        }
        internal MaterialLabWindow LabPanel {
            get { var p=Panel(ref lab);p.host=this;return p; }
        }
        internal void SyncWeight(WorkshopDesign design,int value){
            if(source!=design||!draft)return;
            Undo.RecordObject(draft,"Change spawn weight");
            draft.placementWeight=value;
        }
        void OnProjectChange(){publishCheckDirty=true;propLibrary=null;if(world)world.InvalidateWeights();}
        void Update(){if(lab)LabPanel.Tick();}
        [SerializeField] int lightingTab;
        Vector2 lightingScroll;
        UnityEditor.Editor styleEditor,clockEditor;
        void ReleaseLightingEditors(){
            if(styleEditor)DestroyImmediate(styleEditor);
            if(clockEditor)DestroyImmediate(clockEditor);
            styleEditor=clockEditor=null;
        }
        void DrawLighting(){
            var game=Object.FindFirstObjectByType<AftermathGame>(FindObjectsInactive.Include);
            var style=Object.FindFirstObjectByType<StyliseController>(FindObjectsInactive.Include);
            var clock=Object.FindFirstObjectByType<DayNightController>(FindObjectsInactive.Include);
            if(!game){
                ReleaseLightingEditors();
                EditorGUILayout.HelpBox("Open a town scene to edit its lighting and clock.",MessageType.Info);
                return;
            }
            if(!style||!clock||style.game!=game||clock.game!=game||clock.stylise!=style){
                EditorGUILayout.HelpBox("Connect the town's lighting and simulation clock.",MessageType.Info);
                if(GUILayout.Button("Connect lighting to town")){
                    IlluminationPreview.Connect(game);
                    GUIUtility.ExitGUI();
                }
            }
            using(new EditorGUILayout.HorizontalScope()){
                using(new EditorGUILayout.VerticalScope(GUILayout.Width(174))){
                    foreach(var item in StyliseInspector.Sections){
                        int i=System.Array.IndexOf(StyliseInspector.Sections,item);
                        if(SuiteNavigation.Button(item,lightingTab==i,GUILayout.Height(29),GUILayout.ExpandWidth(true))){
                            lightingTab=i;lightingScroll=Vector2.zero;GUI.FocusControl(null);
                        }
                    }
                    GUILayout.FlexibleSpace();
                }
                lightingScroll=EditorGUILayout.BeginScrollView(lightingScroll);
                float previous=EditorGUIUtility.labelWidth;
                EditorGUIUtility.labelWidth=Mathf.Clamp(position.width*.28f,135,220);
                try{
                    using(new EditorGUILayout.VerticalScope(GUILayout.MaxWidth(760))){
                        GUILayout.Label(StyliseInspector.Sections[Mathf.Clamp(lightingTab,0,StyliseInspector.Sections.Length-1)],EditorStyles.boldLabel);
                        if(style){
                            UnityEditor.Editor.CreateCachedEditor(style,typeof(StyliseInspector),ref styleEditor);
                            ((StyliseInspector)styleEditor).DrawSection(lightingTab);
                        }
                        if(lightingTab==2&&clock){
                            UnityEditor.Editor.CreateCachedEditor(clock,null,ref clockEditor);
                            clockEditor.OnInspectorGUI();
                        }
                    }
                }finally{EditorGUIUtility.labelWidth=previous;EditorGUILayout.EndScrollView();}
            }
        }
        static readonly Page[] destinations={Page.Home,Page.Sandbox,Page.Workshop,Page.Materials,Page.Lighting,Page.Props,Page.Characters,Page.Township,Page.Interface};
        static readonly string[] icons={"SettingsIcon","","Prefab Icon","Material Icon","Light Icon","Mesh Icon","Avatar Icon","Terrain Icon","SettingsIcon","Canvas Icon"};
        void DrawSuite(){
            if(page==Page.World)page=Page.Home;
            void Go(Page next){
                GUI.FocusControl(null);
                if(page==Page.Interface){if(interfaceDesigner!=null&&!interfaceDesigner.Leave())return;interfaceDesigner?.Dispose();interfaceDesigner=null;}
                if(page==Page.Props)ReleasePropPreview();
                if(page==Page.Characters&&characterLab)characterLab.PausePreview();
                page=next;Repaint();
            }
            using(new EditorGUILayout.HorizontalScope(EditorStyles.toolbar,GUILayout.Height(25))){
                if(GUILayout.Button(new GUIContent(EditorGUIUtility.IconContent("_Menu").image,"Switch editor"),EditorStyles.toolbarDropDown,GUILayout.Width(44),GUILayout.Height(23))){
                    var menu=new GenericMenu();
                    foreach(var target in destinations)
                        menu.AddItem(new GUIContent(Pages[(int)target]),target==page,()=>Go(target));
                    menu.ShowAsContext();
                }
                GUILayout.Label(Pages[(int)page],EditorStyles.boldLabel);
            }
            if(page==Page.Home){
                using(new EditorGUILayout.HorizontalScope()){
                    GUILayout.FlexibleSpace();
                    using(new EditorGUILayout.VerticalScope(GUILayout.Width(360))){
                        GUILayout.Space(32);
                        GUILayout.Label("AFTERMATH   /   SUITE",EditorStyles.boldLabel);
                        GUILayout.Space(12);
                        var style=new GUIStyle(GUI.skin.button){alignment=TextAnchor.MiddleLeft,fontSize=14,padding=new RectOffset(16,10,6,6)};
                        foreach(var target in destinations){
                            if(target==Page.Home)continue;
                            var icon=EditorGUIUtility.IconContent(icons[(int)target]).image;
                            if(GUILayout.Button(new GUIContent("   "+Pages[(int)target],icon),style,GUILayout.Height(42))){
                                Go(target);GUIUtility.ExitGUI();
                            }
                        }
                    }
                    GUILayout.FlexibleSpace();
                }
            }
            switch(page){
                case Page.Interface: DrawInterfaceWorkshop();break;
                case Page.Township: Panel(ref township).Draw();break;
                case Page.Sandbox: Panel(ref sandbox).Draw(this);break;
                case Page.World: WorldPanel.Draw();break;
                case Page.Workshop: DrawV2();break;
                case Page.Materials: LabPanel.Draw();break;
                case Page.Lighting: DrawLighting();break;
                case Page.Props: DrawPropWorkshop();break;
                case Page.Characters: var c=Panel(ref characterLab);c.host=this;c.DrawInSuite();break;
            }
            hasUnsavedChanges=dirty||(lab&&lab.Modified)||(interfaceDesigner?.Modified??false);
        }
    }
}
