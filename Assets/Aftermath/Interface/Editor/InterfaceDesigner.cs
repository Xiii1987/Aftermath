using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Events;
using UnityEditor;
using UnityEditor.SceneManagement;
using TMPro;
using Aftermath.Prototype;
using Object=UnityEngine.Object;
using Inspector=UnityEditor.Editor;

namespace Aftermath.BuildingWorkshop.Editor
{
    public sealed partial class WorkshopWindow {
        [NonSerialized] InterfaceDesigner interfaceDesigner;
        void DrawInterfaceWorkshop(){
            interfaceDesigner??=new InterfaceDesigner();
            interfaceDesigner.Draw(this);
        }
        internal void InterfaceWindows(Rect view,Action library,Action properties,string title){
            BeginWindows();
            try{
                Window(49301,"Library",false,library);
                Window(49302,title,true,properties);
            }finally{EndWindows();}
            void Window(int id,string name,bool right,Action draw){
                string key="Aftermath.IntW."+id;
                if(view.width<100||view.height<100)view=new Rect(0,90,position.width,Mathf.Max(260,position.height-90));
                float width=Mathf.Clamp(EditorPrefs.GetFloat(key+"w",right?338:224),right?258:180,view.width*(right?.42f:.32f));
                float height=Mathf.Clamp(EditorPrefs.GetFloat(key+"h",view.height),240,view.height);
                var r=FitPanel(new Rect(view.x+EditorPrefs.GetFloat(key+"x",right?view.width-width:0),view.y+EditorPrefs.GetFloat(key+"y",0),width,height),view);
                var moved=GUI.Window(id,r,windowId=>{
                    PanelFrame(new Rect(Vector2.zero,r.size));
                    GUI.Label(new Rect(8,3,width-14,21),name,EditorStyles.boldLabel);
                    GUILayout.BeginArea(new Rect(5,31,width-10,height-46));
                    try{draw();}finally{GUILayout.EndArea();}
                    var grip=new Rect(width-16,height-15,15,14);
                    GUI.Label(grip,"◢");EditorGUIUtility.AddCursorRect(grip,MouseCursor.ResizeUpLeft);
                    var ev=Event.current;int handle=GUIUtility.GetControlID(FocusType.Passive,grip);
                    if(ev.type==EventType.MouseDown&&ev.button==0&&grip.Contains(ev.mousePosition)){GUIUtility.hotControl=handle;ev.Use();}
                    if(GUIUtility.hotControl==handle){
                        if(ev.type==EventType.MouseDrag){
                            EditorPrefs.SetFloat(key+"w",width+ev.delta.x);EditorPrefs.SetFloat(key+"h",height+ev.delta.y);ev.Use();Repaint();
                        }else if(ev.type==EventType.MouseUp){GUIUtility.hotControl=0;ev.Use();}
                    }
                    GUI.DragWindow(new Rect(0,0,width,26));
                },GUIContent.none,GUIStyle.none);
                if(moved.position!=r.position){
                    var pos=FitPanel(moved,view).position-view.position;
                    EditorPrefs.SetFloat(key+"x",pos.x);EditorPrefs.SetFloat(key+"y",pos.y);Repaint();
                }
                interfaceDesigner.Obstacle(right,r);
            }
        }
    }
    internal sealed class InterfaceDesigner {
        int mode,kind,resolution,index=-1,sample;
        string search="",message="",newName="",warning="";
        Vector2 left,right,lower,hierarchy;
        InterfaceTheme theme;
        InterfaceLayout layout;
        GameObject asset,selection,draft;
        UIState state;
        Color background=new Color(.09f,.13f,.12f);
        float zoom=1;
        Vector2 size=new Vector2(340,56);
        readonly Dictionary<Object,Inspector> editors=new();
        readonly HashSet<EntityId> expanded=new();
        List<Object> catalogue;
        readonly string[] resolutions={"1920 × 1080","2560 × 1440","3440 × 1440","1280 × 720"};
        readonly Vector2[] sizes={new(1920,1080),new(2560,1440),new(3440,1440),new(1280,720)};
        bool showTheme,resize,dirty;
        Rect libraryRect,propertiesRect;
        WorkshopWindow host;
        readonly List<(GameObject node,Rect rect,int slot)> hits=new();
        readonly List<(Rect rect,Color color,string text)> fallback=new();
        Texture2D cached;
        Rect lastView;
        double refresh;
        string Label=>"IntW_"+AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(theme));
        bool Element(GameObject g)=>g&&g.GetComponent<InterfaceElement>()&&!g.GetComponent<InterfacePanel>();
        IEnumerable<GameObject> Elements=>catalogue.OfType<GameObject>().Where(g=>Element(g)&&theme&&AssetDatabase.GetLabels(g).Contains(Label));
        IEnumerable<GameObject> Legacy=>catalogue.OfType<GameObject>().Where(g=>Element(g)&&!AssetDatabase.GetLabels(g).Any(l=>l.StartsWith("IntW_")));
        void Link(GameObject g){AssetDatabase.SetLabels(g,AssetDatabase.GetLabels(g).Append(Label).Distinct().ToArray());}
        public void Obstacle(bool rightSide,Rect rect){if(rightSide)propertiesRect=rect;else libraryRect=rect;}
        public bool Modified=>dirty||theme&&EditorUtility.IsDirty(theme)||layout&&EditorUtility.IsDirty(layout);
        void Dirty(){refresh=0;if(host)host.Repaint();}
        void Changed(){dirty=true;message="";Dirty();}
        void Reload(){
            catalogue=AssetDatabase.FindAssets("",new[]{InterfaceFactory.Root}).Select(id=>AssetDatabase.LoadMainAssetAtPath(AssetDatabase.GUIDToAssetPath(id)))
                .Where(o=>o is InterfaceLayout||o is InterfaceTheme||o is GameObject g&&(Element(g)||g.GetComponent<InterfacePanel>())).OrderBy(o=>o.name).ToList();
            var pub=AssetDatabase.LoadAssetAtPath<InterfacePublication>(InterfaceFactory.Published);
            if(!theme)theme=pub&&pub.theme?pub.theme:catalogue.OfType<InterfaceTheme>().FirstOrDefault();
            if(!layout)layout=pub&&pub.layout?pub.layout:catalogue.OfType<InterfaceLayout>().FirstOrDefault();
            var duplicates=catalogue.GroupBy(o=>System.Text.RegularExpressions.Regex.Replace(o.name,@" \d+$","")).Where(g=>g.Count()>1).Select(g=>g.Key);
            warning=string.Join(", ",duplicates);Dirty();
        }
        public InterfaceDesigner(){
            InterfaceFactory.Folder();Reload();Undo.undoRedoPerformed+=Refresh;
            AssemblyReloadEvents.beforeAssemblyReload+=BeforeReload;
        }
        void BeforeReload(){if(Modified)Save();Dispose();}
        void Refresh(){if(!selection)selection=draft;index=layout?Mathf.Min(index,layout.windows.Count-1):-1;Changed();}
        void Release(){
            foreach(var ed in editors.Values)if(ed)Object.DestroyImmediate(ed);
            editors.Clear();expanded.Clear();hits.Clear();selection=null;
            if(draft)PrefabUtility.UnloadPrefabContents(draft);
            draft=null;asset=null;Dirty();
        }
        public void Dispose(){
            Undo.undoRedoPerformed-=Refresh;AssemblyReloadEvents.beforeAssemblyReload-=BeforeReload;
            Release();if(cached)Object.DestroyImmediate(cached);
        }
        public bool Leave(){
            if(!Modified)return true;
            int choice=EditorUtility.DisplayDialogComplex("Unsaved interface","Save your changes before switching?","Save","Cancel","Discard");
            if(choice==1)return false;
            if(choice==0)return Save();
            Discard();return true;
        }
        public void Discard(){
            Release();
            foreach(Object o in new Object[]{theme,layout})if(o&&EditorUtility.IsDirty(o))AssetDatabase.ImportAsset(AssetDatabase.GetAssetPath(o),ImportAssetOptions.ForceUpdate);
            dirty=false;
        }
        public bool Save(){
            try{
                if(draft&&asset&&dirty){
                    foreach(var c in draft.GetComponentsInChildren<Component>(true))
                        if(c&&PrefabUtility.IsPartOfPrefabInstance(c))PrefabUtility.RecordPrefabInstancePropertyModifications(c);
                    var path=AssetDatabase.GetAssetPath(asset);
                    PrefabUtility.SaveAsPrefabAsset(draft,path,out bool ok);
                    if(!ok){message="Could not save "+path;return false;}
                    asset=AssetDatabase.LoadAssetAtPath<GameObject>(path);
                }
                if(theme)AssetDatabase.SaveAssetIfDirty(theme);
                if(layout)AssetDatabase.SaveAssetIfDirty(layout);
                dirty=false;message="Saved";Dirty();return true;
            }catch(Exception ex){message=ex.Message;return false;}
        }
        void Select(GameObject g){
            selection=g;right=Vector2.zero;expanded.Clear();autoOpen.Clear();GUI.FocusControl(null);Dirty();
        }
        void Open(Object o){
            if(!Leave())return;
            Release();index=-1;message="";search="";
            if(o is InterfaceLayout l){layout=l;mode=2;}
            if(o is GameObject g){
                asset=g;mode=g.GetComponent<InterfacePanel>()?1:0;
                draft=PrefabUtility.LoadPrefabContents(AssetDatabase.GetAssetPath(g));
                Select(draft);
                size=Vector2.Max(new Vector2(24,24),((RectTransform)draft.transform).rect.size);
            }
            Dirty();
        }
        GameObject Part(string k){
            var existing=Elements.Concat(catalogue.OfType<GameObject>()).FirstOrDefault(g=>Element(g)&&g.name==k&&g.GetComponent<InterfaceElement>().role==k);
            if(!existing)existing=InterfaceFactory.Save(InterfaceFactory.Create(k),k);
            Link(existing);return existing;
        }
        void Starter(){
            if(!Leave())return;
            Reload();
            var prior=catalogue.OfType<InterfaceLayout>().FirstOrDefault(l=>l.windows.Any(w=>w.panel&&w.panel.survivor));
            if(prior){Open(prior);message="Opened existing survivor layout.";return;}
            if(!TMP_Settings.defaultFontAsset){message="Import TMP Essential Resources first.";return;}
            if(!theme)theme=InterfaceFactory.Theme("Lichwick Green");
            if(!catalogue.OfType<InterfaceTheme>().Any(t=>t.name=="Night"))InterfaceFactory.Theme("Night",true);
            var library=InterfaceFactory.Kinds.ToDictionary(k=>k,Part);
            var panel=catalogue.OfType<GameObject>().Select(g=>g.GetComponent<InterfacePanel>()).FirstOrDefault(p=>p&&p.survivor);
            if(!panel)panel=InterfaceFactory.Panel(library,true);
            var demo=InterfaceFactory.Asset<InterfaceLayout>("Survivor HUD");
            demo.windows.Add(new WindowSlot{panel=panel});EditorUtility.SetDirty(demo);AssetDatabase.SaveAssetIfDirty(demo);
            Reload();Open(demo);index=0;
        }
        static void Check(GameObject g,List<string> errors){
            foreach(var c in g.GetComponentsInChildren<Component>(true)){
                if(!c){errors.Add(g.name+" has a missing script");continue;}
                if(c is InterfacePanel panel&&(panel.min.x<=0||panel.min.y<=0||panel.max.x<panel.min.x||panel.max.y<panel.min.y))
                    errors.Add(panel.name+" has invalid size limits");
                if(c is Transform t&&PrefabUtility.GetPrefabInstanceStatus(t.gameObject)==PrefabInstanceStatus.MissingAsset)
                    errors.Add(t.name+" is missing a nested prefab");
                if(c is InterfaceBinding b&&b.target!=BindingTarget.None){
                    var m=b.Resolve();
                    if(m==null||m.ReturnType!=typeof(void)||(!b.button&&!b.toggle))errors.Add(b.name+" has an invalid context action");
                }
                if(c is ContentSizeFitter f&&c.transform.parent&&c.transform.parent.TryGetComponent<HorizontalOrVerticalLayoutGroup>(out var parent)&&
                    ((parent.childControlWidth&&f.horizontalFit!=ContentSizeFitter.FitMode.Unconstrained)||(parent.childControlHeight&&f.verticalFit!=ContentSizeFitter.FitMode.Unconstrained)))
                    errors.Add(c.name+" has conflicting parent and content sizing");
                UnityEventBase ev=c switch {Button btn=>btn.onClick,Slider s=>s.onValueChanged,Toggle t=>t.onValueChanged,TMP_InputField field=>field.onValueChanged,TMP_Dropdown d=>d.onValueChanged,_=>null};
                if(ev==null)continue;
                for(int i=0;i<ev.GetPersistentEventCount();i++){
                    var target=ev.GetPersistentTarget(i);
                    if(!target||!target.GetType().GetMethods().Any(x=>x.Name==ev.GetPersistentMethodName(i)))errors.Add(c.name+" has a missing listener");
                }
            }
        }
        void Validate(bool publish){
            if(!Save())return;var errors=new List<string>();
            if(!theme||!TMP_Settings.defaultFontAsset)errors.Add("Select a theme and import TMP essentials");
            if(theme&&theme.styles.GroupBy(s=>s.role).Any(group=>group.Count()>1))errors.Add("Duplicate theme roles");
            if(mode!=2&&asset)Check(asset,errors);
            if(mode!=2&&!asset)errors.Add("Select an element or panel");
            if(mode==2){
                if(!layout||layout.windows.Count==0)errors.Add("Add a panel to a layout");
                else{
                    var ids=new HashSet<string>();
                    if(layout.windows.Count(w=>w.panel&&w.panel.survivor)>1)errors.Add("Only one selected survivor inspector is allowed");
                    if(layout.resolution.x<1||layout.resolution.y<1)errors.Add("Invalid resolution");
                    foreach(var slot in layout.windows){
                        if(!slot.panel||string.IsNullOrEmpty(slot.id)||!ids.Add(slot.id)){errors.Add("Missing panel or duplicate ID");continue;}
                        if(slot.panel.survivor&&!slot.panel.GetComponentsInChildren<InterfaceBinding>(true).Any(b=>b.value==InspectorValue.Name))errors.Add("Survivor Inspector needs a name binding");
                        if(slot.anchor.x<0||slot.anchor.x>1||slot.anchor.y<0||slot.anchor.y>1||slot.pivot.x<0||slot.pivot.x>1||slot.pivot.y<0||slot.pivot.y>1)errors.Add("Anchor and pivot must be between 0 and 1");
                        var min=slot.overrideLimits?slot.min:slot.panel.min;var max=slot.overrideLimits?slot.max:slot.panel.max;
                        if(min.x<=0||min.y<=0||max.x<min.x||max.y<min.y||slot.size.x<=0||slot.size.y<=0)errors.Add("Invalid limits on "+slot.panel.name);
                        Check(slot.panel.gameObject,errors);
                    }
                }
            }
            if(errors.Count>0){message=string.Join("\n",errors.Distinct());return;}
            message="Validation passed.";
            if(!publish)return;
            if(mode!=2){
                message="Validated and saved "+asset.name+". Layouts reference this prefab directly.";return;
            }
            var pub=AssetDatabase.LoadAssetAtPath<InterfacePublication>(InterfaceFactory.Published);
            if(!pub){pub=ScriptableObject.CreateInstance<InterfacePublication>();AssetDatabase.CreateAsset(pub,InterfaceFactory.Published);}
            Undo.RecordObject(pub,"Publish layout");pub.layout=layout;pub.theme=theme;pub.choices=catalogue.OfType<InterfaceTheme>().ToArray();
            EditorUtility.SetDirty(pub);AssetDatabase.SaveAssetIfDirty(pub);message="Published "+layout.name+" · "+theme.name;
        }
        bool Button(string label,bool selected=false)=>SuiteNavigation.Button(label,selected,GUILayout.Height(24));
        void Create(){
            if(!Leave())return;
            string name=newName.Trim();
            if(name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars())>=0||name.Contains("/")||name.Contains("\\")){message="Invalid asset name";return;}
            Object next;
            if(mode==0){
                string k=InterfaceFactory.Kinds[kind];
                var g=InterfaceFactory.Create(k);g.name=name.Length>0?name:k;
                var prefab=InterfaceFactory.Save(g,g.name);Link(prefab);next=prefab;
            }else if(mode==1){
                var parts=new[]{"Header","Title","Button","Scroll","Footer"}.ToDictionary(k=>k,Part);
                next=InterfaceFactory.Panel(parts,false,name.Length>0?name:"Panel").gameObject;
            }else{
                next=InterfaceFactory.Asset<InterfaceLayout>(name.Length>0?name:"Layout");AssetDatabase.SaveAssetIfDirty(next);
            }
            newName="";Reload();Open(next);
        }
        void Insert(GameObject prefab){
            if(!draft)return;
            var panel=draft.GetComponent<InterfacePanel>();
            Transform parent=selection?selection.transform:draft.transform;
            bool Container(Transform t)=>t.TryGetComponent<LayoutGroup>(out _)||t.TryGetComponent<ScrollRect>(out _);
            if(prefab.GetComponent<InterfaceElement>().role is "Header" or "Footer" or "Scroll")parent=draft.transform;
            else if(parent==draft.transform)parent=panel.body?panel.body.content:draft.transform;
            else if(!Container(parent))parent=parent.parent;
            if(parent.TryGetComponent<ScrollRect>(out var scroll))parent=scroll.content;
            if(!parent){message="Select a valid container or assign ScrollRect content.";return;}
            var g=InterfaceFactory.Add(prefab,parent);
            Undo.RegisterCreatedObjectUndo(g,"Insert "+prefab.name);
            g.name=GameObjectUtility.GetUniqueNameForSibling(parent,prefab.name);
            PrefabUtility.RecordPrefabInstancePropertyModifications(g);
            Select(g);Changed();
        }
        void Add(InterfacePanel p){
            Undo.RecordObject(layout,"Place panel");
            var s=new WindowSlot{panel=p,size=((RectTransform)p.transform).rect.size,anchor=Vector2.one*.5f,pivot=Vector2.one*.5f,offset=Vector2.zero};
            layout.windows.Add(s);index=layout.windows.Count-1;EditorUtility.SetDirty(layout);Changed();
        }
        void Manage(Object item){
            if(!item)return;
            var menu=new GenericMenu();
            menu.AddItem(new GUIContent("Locate asset"),false,()=>EditorGUIUtility.PingObject(item));
            menu.AddItem(new GUIContent("Duplicate"),false,()=>{
                if(!Leave())return;
                var path=AssetDatabase.GetAssetPath(item);
                var dest=AssetDatabase.GenerateUniqueAssetPath(path);
                if(!AssetDatabase.CopyAsset(path,dest)){message="Copy failed";return;}
                var copy=AssetDatabase.LoadMainAssetAtPath(dest);
                if(copy is InterfaceLayout l){
                    l.identity=AssetDatabase.AssetPathToGUID(dest);EditorUtility.SetDirty(l);AssetDatabase.SaveAssetIfDirty(l);
                }
                if(copy is GameObject g&&Element(g)&&theme)Link(g);
                Reload();
                if(copy is InterfaceTheme t){Release();theme=t;}else Open(copy);
            });
            menu.AddItem(new GUIContent("Move to trash…"),false,()=>{
                if(!Leave())return;
                string path=AssetDatabase.GetAssetPath(item);
                foreach(var file in AssetDatabase.GetAllAssetPaths()){
                    if(file==path||!file.StartsWith("Assets/")||AssetDatabase.IsValidFolder(file))continue;
                    if(AssetDatabase.GetDependencies(file,false).Contains(path)){message="In use by "+file;Dirty();return;}
                }
                if(!EditorUtility.DisplayDialog("Move design to trash?",path,"Move to trash","Cancel"))return;
                Release();if(!AssetDatabase.MoveAssetToTrash(path))message="Could not move "+path;
                Reload();
            });
            menu.ShowAsContext();
        }
        void Library(){
            float height=libraryRect.height>50?libraryRect.height:420;
            if(mode==0&&Button("+ Create New Theme")&&Leave()){
                Release();theme=InterfaceFactory.Theme("Theme");AssetDatabase.SaveAssetIfDirty(theme);Reload();EditorGUIUtility.PingObject(theme);GUIUtility.ExitGUI();
            }
            EditorGUILayout.BeginHorizontal();
            var next=(InterfaceTheme)EditorGUILayout.ObjectField(theme,typeof(InterfaceTheme),false);
            if(theme&&GUILayout.Button("…",GUILayout.Width(22)))Manage(theme);
            EditorGUILayout.EndHorizontal();
            if(next!=theme&&Leave()){
                theme=next;if(mode==0)Release();Dirty();GUIUtility.ExitGUI();
            }
            if(mode!=0){
                GUILayout.Label(mode==1?"Saved panels":"Saved layouts",EditorStyles.boldLabel);
                newName=EditorGUILayout.TextField(newName);
                using(new EditorGUI.DisabledScope(mode==1&&!theme))
                    if(Button(mode==1?"+ New Panel":"+ New Layout")){Create();GUIUtility.ExitGUI();}
                left=EditorGUILayout.BeginScrollView(left,GUILayout.Height(Mathf.Max(54,height*.24f)));
                foreach(var item in catalogue){
                    if(!item)continue;
                    if(mode==1?item is GameObject g&&g.GetComponent<InterfacePanel>():item is InterfaceLayout)
                        if(Button(item.name,item==asset||item==layout)){Open(item);GUIUtility.ExitGUI();}
                }
                EditorGUILayout.EndScrollView();
            }
            GUILayout.Label(mode==2?"Available panels":mode==1?"Available elements":"Theme elements",EditorStyles.boldLabel);
            search=EditorGUILayout.TextField(search,EditorStyles.toolbarSearchField);
            lower=EditorGUILayout.BeginScrollView(lower,GUILayout.ExpandHeight(true));
            var options=mode==2?catalogue.OfType<GameObject>().Where(g=>g&&g.GetComponent<InterfacePanel>()):Elements;
            using(new EditorGUI.DisabledScope(mode==1&&!draft||mode==2&&!layout)){
                foreach(var g in options.Where(g=>g.name.IndexOf(search,StringComparison.OrdinalIgnoreCase)>=0)){
                    if(!Button(g.name,g==asset))continue;
                    if(mode==0)Open(g);else if(mode==1)Insert(g);else Add(g.GetComponent<InterfacePanel>());
                    GUIUtility.ExitGUI();
                }
            }
            if(mode==0&&theme&&Legacy.Any()){
                EditorGUILayout.HelpBox("Unassigned V1 elements are available.",MessageType.Info);
                if(Button("Link existing V1 elements")){foreach(var g in Legacy.ToArray())Link(g);Dirty();GUIUtility.ExitGUI();}
            }
            if(mode==0&&theme){
                var link=(GameObject)EditorGUILayout.ObjectField("Link saved",null,typeof(GameObject),false);
                if(Element(link)){Link(link);Reload();Open(link);GUIUtility.ExitGUI();}
            }
            if(warning.Length>0)EditorGUILayout.HelpBox("Similar asset names: "+warning,MessageType.Warning);
            EditorGUILayout.EndScrollView();
            if(mode==0){
                GUILayout.Label("Create Element",EditorStyles.boldLabel);
                kind=EditorGUILayout.Popup(kind,InterfaceFactory.Kinds);
                newName=EditorGUILayout.TextField(newName);
                using(new EditorGUI.DisabledScope(!theme))if(Button("+ Create "+InterfaceFactory.Kinds[kind])){Create();GUIUtility.ExitGUI();}
            }
            if(!theme)GUILayout.Label("Select or create a theme in ED.",EditorStyles.miniLabel);
            else if(mode==1&&!draft)GUILayout.Label("Open a panel to insert controls.",EditorStyles.miniLabel);
            else if(mode==2&&!layout)GUILayout.Label("Open a layout to place panels.",EditorStyles.miniLabel);
            if((mode==2&&layout)||(mode!=2&&asset)){
                if(Button("Manage selected design…"))Manage(mode==2?(Object)layout:asset);
            }
            if(Button("Survivor starter kit")){Starter();GUIUtility.ExitGUI();}
        }
        void Inspect(Component c,bool initial=false){
            if(!c)return;
            var id=c.GetEntityId();
            if(initial&&autoOpen.Add(id))expanded.Add(id);
            if(!EditorGUILayout.Foldout(expanded.Contains(id),c.GetType().Name,true)){expanded.Remove(id);return;}
            expanded.Add(id);
            if(!editors.TryGetValue(c,out var ed)||!ed)editors[c]=ed=Inspector.CreateEditor(c);
            if(ed)ed.OnInspectorGUI();
        }
        readonly HashSet<EntityId> autoOpen=new();
        void Style(InterfaceElement el){
            var so=new SerializedObject(el);
            void Field(string name)=>EditorGUILayout.PropertyField(so.FindProperty(name),true);
            GUILayout.Label(el.localStyle?"Local style":"Inherited · "+el.role,EditorStyles.boldLabel);
            Field("role");
            if(el.localStyle&&Button("Reset to inherited style")){
                so.FindProperty("localStyle").boolValue=false;
                foreach(var field in new[]{"keepTypography","keepSurface","keepSpacing"})so.FindProperty(field).boolValue=false;
                foreach(var field in new[]{"useThemeFont","useThemeMaterial","useThemeColour","useThemeSize"})so.FindProperty(field).boolValue=true;
            }
            Field("localStyle");
            if(el.localStyle){
                Field("local");

            }else if(theme){
                showTheme=EditorGUILayout.Foldout(showTheme,"Shared style · "+el.role,true);
                if(showTheme){
                    var ts=new SerializedObject(theme);
                    int i=theme.styles.FindIndex(s=>s.role==el.role);
                    if(i>=0){
                        var style=ts.FindProperty("styles").GetArrayElementAtIndex(i);
                        foreach(var key in new[]{"background","text","size","font","preset","sprites","fill","surface","border","outline","spacing","padding","defaultIcon","icon"})
                            EditorGUILayout.PropertyField(style.FindPropertyRelative(key),true);
                        if(ts.ApplyModifiedProperties())Changed();
                    }else if(Button("Add this theme role")){
                        Undo.RecordObject(theme,"Add role");theme.styles.Add(new InterfaceStyle{role=el.role});EditorUtility.SetDirty(theme);Changed();
                    }
                }
            }
            if(el.caption){
                Field("keepTypography");
                if(!el.keepTypography)foreach(string f in new[]{"useThemeFont","useThemeMaterial","useThemeColour","useThemeSize"})Field(f);
                EditorGUILayout.HelpBox("Untick inherited fields to use the native TMP values below.",MessageType.Info);
            }
            if(el.icon)foreach(string f in new[]{"symbol","iconSide","iconOnly","iconSize","gap"})Field(f);
            if(el.surface)Field("keepSurface");
            if(el.GetComponent<LayoutGroup>())Field("keepSpacing");
            if(so.ApplyModifiedProperties())Changed();
            Inspect(el);
        }
        bool Editable(Transform t)=>t!=draft.transform&&(!PrefabUtility.IsPartOfPrefabInstance(t.gameObject)||PrefabUtility.IsAddedGameObjectOverride(t.gameObject)||PrefabUtility.IsAnyPrefabInstanceRoot(t.gameObject)&&!PrefabUtility.IsPartOfPrefabInstance(t.parent.gameObject));
        void Shift(Transform t,int delta){
            Undo.RegisterFullObjectHierarchyUndo(t.parent.gameObject,"Move element");
            t.SetSiblingIndex(Mathf.Clamp(t.GetSiblingIndex()+delta,0,t.parent.childCount-1));Changed();
        }
        void Tree(Transform t,int depth){
            using(new EditorGUILayout.HorizontalScope()){
                GUILayout.Space(depth*8);
                if(SuiteNavigation.Button(t.name,selection==t.gameObject)){Select(t.gameObject);GUIUtility.ExitGUI();}
                var row=GUILayoutUtility.GetLastRect();
                if(Event.current.type==EventType.MouseDrag&&row.Contains(Event.current.mousePosition)){
                    GUIUtility.hotControl=0;DragAndDrop.PrepareStartDrag();
                    DragAndDrop.objectReferences=new Object[]{t.gameObject};DragAndDrop.StartDrag(t.name);Event.current.Use();
                }
                if(Editable(t)){
                    if(GUILayout.Button("↑",GUILayout.Width(22))){Shift(t,-1);GUIUtility.ExitGUI();}
                    if(GUILayout.Button("↓",GUILayout.Width(22))){Shift(t,1);GUIUtility.ExitGUI();}
                    if(GUILayout.Button("×",GUILayout.Width(22))){
                        Select(t.parent.gameObject);Undo.DestroyObjectImmediate(t.gameObject);Changed();GUIUtility.ExitGUI();
                    }
                }
            }
            foreach(Transform child in t)Tree(child,depth+1);
        }
        void SlotProperties(){
            if(!layout){GUILayout.Label("Open or create a layout.");return;}
            var so=new SerializedObject(layout);
            EditorGUILayout.PropertyField(so.FindProperty("resolution"));EditorGUILayout.PropertyField(so.FindProperty("backdrop"));
            if(so.ApplyModifiedProperties())Changed();
            GUILayout.Label("Windows · back to front",EditorStyles.boldLabel);
            for(int i=0;i<layout.windows.Count;i++){
                var slot=layout.windows[i];
                using(new EditorGUILayout.HorizontalScope()){
                    if(SuiteNavigation.Button(slot.panel?slot.panel.name:"Missing",index==i)){index=i;Dirty();}
                    void Edit(Action a){Undo.RecordObject(layout,"Edit window");a();EditorUtility.SetDirty(layout);Changed();GUIUtility.ExitGUI();}
                    if(GUILayout.Button("↑",GUILayout.Width(22))&&i>0)Edit(()=>{layout.windows.RemoveAt(i);layout.windows.Insert(--i,slot);index=i;});
                    if(GUILayout.Button("↓",GUILayout.Width(22))&&i+1<layout.windows.Count)Edit(()=>{layout.windows.RemoveAt(i);layout.windows.Insert(++i,slot);index=i;});
                    if(GUILayout.Button("+",GUILayout.Width(22)))Edit(()=>{var copy=JsonUtility.FromJson<WindowSlot>(JsonUtility.ToJson(slot));copy.id=Guid.NewGuid().ToString("N");layout.windows.Add(copy);index=layout.windows.Count-1;});
                    if(GUILayout.Button("×",GUILayout.Width(22)))Edit(()=>{layout.windows.RemoveAt(i);index=-1;});
                }
            }
            if(index<0||index>=layout.windows.Count)return;
            var item=so.FindProperty("windows").GetArrayElementAtIndex(index);
            EditorGUILayout.SelectableLabel(item.FindPropertyRelative("id").stringValue,GUILayout.Height(18));
            foreach(var f in new[]{"panel","locked","anchor","pivot","offset","size","open","allowMove","allowResize","allowClose","overrideLimits"})
                EditorGUILayout.PropertyField(item.FindPropertyRelative(f));
            if(item.FindPropertyRelative("overrideLimits").boolValue){
                EditorGUILayout.PropertyField(item.FindPropertyRelative("min"));EditorGUILayout.PropertyField(item.FindPropertyRelative("max"));
            }
            if(so.ApplyModifiedProperties())Changed();
            if(Button("Reset remembered placement")){
                PlayerPrefs.DeleteKey("Aftermath.UI.1."+layout.identity+"."+layout.windows[index].id);
                message="Placement cleared for next load.";
            }
        }
        void Properties(){
            right=EditorGUILayout.BeginScrollView(right);
            if(message.Length>0)EditorGUILayout.HelpBox(message,MessageType.Info);
            if(mode==2)SlotProperties();
            else if(draft){
                if(!selection)Select(draft);
                if(mode==1&&Button("Panel settings")){Select(draft);GUIUtility.ExitGUI();}
                GUILayout.Label("Hierarchy",EditorStyles.boldLabel);
                hierarchy=EditorGUILayout.BeginScrollView(hierarchy,GUILayout.Height(112));
                Tree(draft.transform,0);EditorGUILayout.EndScrollView();
                EditorGUI.BeginChangeCheck();
                if(selection.TryGetComponent<InterfaceElement>(out var el)){
                    Style(el);
                    if(el.caption is TMP_Text text&&text.gameObject!=selection)Inspect(text,true);
                }
                foreach(var c in selection.GetComponents<Component>())if(c&&!(c is InterfaceElement))Inspect(c,c is Selectable||c is InterfacePanel||c is InterfaceBinding||c is TMP_Text);
                if(!selection.GetComponent<InterfaceBinding>()&&Button("Add contextual binding")){
                    var b=Undo.AddComponent<InterfaceBinding>(selection);b.button=selection.GetComponent<Button>();b.toggle=selection.GetComponent<Toggle>();
                    b.label=selection.GetComponentInChildren<TMP_Text>(true);b.bar=selection.GetComponent<Slider>();b.portrait=selection.GetComponent<RawImage>();
                }
                if(!selection.GetComponent<InterfaceGrip>()&&Button("Add drag / resize grip"))Undo.AddComponent<InterfaceGrip>(selection);
                if(!selection.GetComponent<InterfaceRows>()&&Button("Add survivor collection"))Undo.AddComponent<InterfaceRows>(selection);
                if(EditorGUI.EndChangeCheck())Changed();
            }else GUILayout.Label(mode==0?"Select or create an element.":"Select or create a panel.");
            if(Application.isPlaying&&Button("Apply theme in Play Mode"))Object.FindAnyObjectByType<InterfaceHost>()?.SwitchTheme(theme);
            EditorGUILayout.EndScrollView();
        }
        void Render(Vector2 logical,Rect view){
            var preview=new PreviewRenderUtility();
            hits.Clear();fallback.Clear();
            if(cached)Object.DestroyImmediate(cached);
            try{
                var root=new GameObject("IntW isolated preview",typeof(RectTransform),typeof(Canvas));
                preview.AddSingleGO(root);
                var canvas=root.GetComponent<Canvas>();canvas.renderMode=RenderMode.WorldSpace;canvas.worldCamera=preview.camera;
                var rect=(RectTransform)root.transform;rect.localScale=Vector3.one;rect.sizeDelta=logical;
                Rect Frame(RectTransform t){
                    var corners=new Vector3[4];t.GetWorldCorners(corners);
                    var lo=new Vector2(float.MaxValue,float.MaxValue);var hi=-lo;
                    foreach(var corner in corners){
                        var p=rect.InverseTransformPoint(corner);
                        var q=view.center+new Vector2(p.x*view.width/logical.x,-p.y*view.height/logical.y);
                        lo=Vector2.Min(lo,q);hi=Vector2.Max(hi,q);
                    }
                    return new Rect(lo,hi-lo);
                }
                void Gather(Transform copy,Transform original,int slot,Rect clip){
                    var frame=Frame((RectTransform)copy);
                    var visible=Rect.MinMaxRect(Mathf.Max(frame.x,clip.x),Mathf.Max(frame.y,clip.y),Mathf.Min(frame.xMax,clip.xMax),Mathf.Min(frame.yMax,clip.yMax));
                    if(visible.width>0&&visible.height>0){
                        if(mode==2?copy.parent==rect:original&&original.GetComponent<InterfaceElement>())
                            hits.Add((original?original.gameObject:null,visible,slot));
                        if(copy.TryGetComponent<Graphic>(out var graphic)&&graphic.enabled)
                            fallback.Add((visible,graphic.color,graphic is TMP_Text txt?txt.text:null));
                    }
                    if(copy.GetComponent<Mask>()||copy.GetComponent<RectMask2D>())clip=visible;
                    for(int i=0;i<copy.childCount;i++){
                        var child=copy.GetChild(i);if(!child.gameObject.activeSelf||!(child is RectTransform))continue;
                        Gather(child,original&&i<original.childCount?original.GetChild(i):null,slot,clip);
                    }
                }
                for(int i=0;i<(mode==2?layout.windows.Count:1);i++){
                    var slot=mode==2?layout.windows[i]:null;
                    var source=slot==null?draft:slot.panel?slot.panel.gameObject:null;
                    if(!source)continue;
                    var clone=Object.Instantiate(source,rect,false);clone.SetActive(true);
                    var r=(RectTransform)clone.transform;
                    foreach(var el in clone.GetComponentsInChildren<InterfaceElement>(true)){
                        el.Apply(theme);if(mode==0)el.Paint(state);
                    }
                    if(mode!=0&&sample!=0)foreach(var b in clone.GetComponentsInChildren<InterfaceBinding>(true)){
                        if(b.value==InspectorValue.Name)b.Text(sample==1?"Alexandra Montgomery-Wetherby":"—");
                        if(b.bar)b.Meter(sample==2?0:68);
                    }
                    if(slot!=null)clone.GetComponent<InterfacePanel>().Setup(slot,null);
                    else{
                        r.anchorMin=r.anchorMax=r.pivot=Vector2.one*.5f;r.anchoredPosition=Vector2.zero;r.sizeDelta=size;
                        if(mode==1){
                            var panel=clone.GetComponent<InterfacePanel>();
                            panel.Setup(new WindowSlot{panel=panel,anchor=Vector2.one*.5f,pivot=Vector2.one*.5f,offset=Vector2.zero,size=size},null);
                        }
                    }
                    LayoutRebuilder.ForceRebuildLayoutImmediate(r);
                    if(mode!=0)clone.GetComponent<InterfacePanel>().Fit();
                    Canvas.ForceUpdateCanvases();
                    if(mode==1&&selection&&clone.GetComponent<InterfacePanel>().body&&clone.GetComponent<InterfacePanel>().body.viewport&&clone.GetComponent<InterfacePanel>().body.content){
                        var scroll=clone.GetComponent<InterfacePanel>().body;
                        if(selection.transform.IsChildOf(draft.GetComponent<InterfacePanel>().body.content)){
                            var path=new Stack<int>();
                            for(var t=selection.transform;t!=draft.transform;t=t.parent)path.Push(t.GetSiblingIndex());
                            Transform node=r;while(path.Count>0)node=node.GetChild(path.Pop());
                            var frame=Frame((RectTransform)node);var window=Frame(scroll.viewport);
                            float range=Frame(scroll.content).height-window.height;
                            if(range>0&&frame.yMax>window.yMax)scroll.verticalNormalizedPosition=Mathf.Clamp01(1-(frame.yMax-window.yMax)/range);
                        }
                    }
                    Canvas.ForceUpdateCanvases();Gather(r,source.transform,i,view);
                }
                preview.BeginPreview(new Rect(0,0,view.width,view.height),GUIStyle.none);
                var camera=preview.camera;camera.orthographic=true;camera.orthographicSize=logical.y*.5f;camera.aspect=logical.x/logical.y;
                camera.transform.SetPositionAndRotation(new Vector3(0,0,-100),Quaternion.identity);
                camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.clear;camera.cullingMask=-1;
                camera.nearClipPlane=.1f;camera.farClipPlane=500;
                Canvas.ForceUpdateCanvases();preview.Render(true);
                var tex=preview.EndPreview();
                var old=RenderTexture.active;var temp=RenderTexture.GetTemporary(tex.width,tex.height,0,RenderTextureFormat.ARGB32);
                try{
                    Graphics.Blit(tex,temp);RenderTexture.active=temp;
                    cached=new Texture2D(tex.width,tex.height,TextureFormat.RGBA32,false){hideFlags=HideFlags.HideAndDontSave};
                    cached.ReadPixels(new Rect(0,0,tex.width,tex.height),0,0);cached.Apply();
                    var pixels=cached.GetRawTextureData<Color32>();
                    bool visible=false;
                    for(int j=0;j<pixels.Length;j+=3)if(pixels[j].a>3&&(pixels[j].a!=pixels[0].a||pixels[j].r!=pixels[0].r||pixels[j].g!=pixels[0].g||pixels[j].b!=pixels[0].b)){visible=true;break;}
                    if(!visible)Object.DestroyImmediate(cached);
                }finally{RenderTexture.active=old;RenderTexture.ReleaseTemporary(temp);}
            }catch(Exception ex){message="Preview: "+ex.Message;if(cached)Object.DestroyImmediate(cached);}
            finally{preview.Cleanup();}
        }
        void Drag(Vector2 delta,Vector2 pointer){
            if(mode==2){
                if(index<0||index>=layout.windows.Count)return;
                var w=layout.windows[index];if(w.locked||!w.panel)return;
                Undo.RecordObject(layout,"Place window");
                if(resize){
                    var old=w.size;w.size=Vector2.Max(w.overrideLimits?w.min:w.panel.min,Vector2.Min(old+delta,w.overrideLimits?w.max:w.panel.max));
                    w.offset+=Vector2.Scale(w.size-old,w.pivot-Vector2.up);
                }else w.offset+=new Vector2(delta.x,-delta.y);
                EditorUtility.SetDirty(layout);
            }else if(selection){
                var r=(RectTransform)selection.transform;
                if(selection==draft){
                    if(!resize)return;
                    Undo.RecordObject(r,"Size panel");size=Vector2.Max(new Vector2(80,60),size+delta);r.sizeDelta=size;
                }else if(r.parent.GetComponent<LayoutGroup>()&&!(r.GetComponent<LayoutElement>()?.ignoreLayout??false)){
                    if(resize){
                        var le=r.GetComponent<LayoutElement>()??Undo.AddComponent<LayoutElement>(selection);
                        Undo.RecordObject(le,"Size element");
                        var current=hits.Find(h=>h.node==selection).rect.size/units;
                        le.preferredWidth=Mathf.Max(8,current.x+delta.x);le.preferredHeight=Mathf.Max(8,current.y+delta.y);
                        le.minHeight=Mathf.Min(le.minHeight,le.preferredHeight);le.minWidth=Mathf.Min(le.minWidth,le.preferredWidth);
                        le.flexibleWidth=le.flexibleHeight=0;
                    }else if(Editable(r)){
                        foreach(var hit in hits)if(hit.node&&hit.node!=selection&&hit.node.transform.parent==r.parent&&hit.rect.Contains(pointer)){
                            Shift(r,hit.node.transform.GetSiblingIndex()-r.GetSiblingIndex());break;
                        }
                    }
                }else{
                    Undo.RecordObject(r,"Edit element");
                    if(resize){r.sizeDelta+=delta;r.anchoredPosition+=Vector2.Scale(delta,r.pivot-Vector2.up);}
                    else r.anchoredPosition+=new Vector2(delta.x,-delta.y);
                }
            }
            Changed();
        }
        float units=1;
        int group;
        void Preview(Rect area){
            if(mode==2?!layout:!draft){
                GUI.Label(area,mode==2?"Open or create a layout":mode==1?"Open or create a panel":"Select or create an element",EditorStyles.centeredGreyMiniLabel);return;
            }

            var logical=mode==2?sizes[resolution]:size*1.22f;
            if(mode==2)logical/=Mathf.Sqrt(logical.x/Mathf.Max(1,layout.resolution.x)*logical.y/Mathf.Max(1,layout.resolution.y))*zoom;
            units=Mathf.Min(area.width/logical.x,area.height/logical.y);
            var view=new Rect(area.center-logical*units*.5f,logical*units);
            var ev=Event.current;int id=GUIUtility.GetControlID(FocusType.Passive,area);
            if(ev.type==EventType.Repaint&&area.width>1&&area.height>1){
                EditorGUI.DrawRect(area,background);
                for(float x=area.x;x<area.xMax;x+=24)EditorGUI.DrawRect(new Rect(x,area.y,1,area.height),new Color(1,1,1,.04f));
                if(mode==2){
                    EditorGUI.DrawRect(view,new Color(.15f,.2f,.18f));
                    if(layout.backdrop)GUI.DrawTexture(view,layout.backdrop,ScaleMode.ScaleAndCrop);
                }
                if(refresh==0||lastView!=view){Render(logical,view);refresh=1;lastView=view;}
                if(mode==2&&layout.windows.Count==0)GUI.Label(view,"Click an available panel to place it",EditorStyles.centeredGreyMiniLabel);
                else if(cached)GUI.DrawTexture(view,cached);
                else{
                    foreach(var draw in fallback){
                        if(draw.text==null)EditorGUI.DrawRect(draw.rect,draw.color);
                        else{var label=new GUIStyle(EditorStyles.boldLabel){alignment=TextAnchor.MiddleCenter,clipping=TextClipping.Clip};label.normal.textColor=draw.color;GUI.Label(draw.rect,draw.text,label);}
                    }
                    GUI.Label(area,"Layout fallback · Canvas output unavailable",EditorStyles.miniLabel);
                }
                foreach(var hit in hits)if(mode==2?hit.slot==index:hit.node==selection){
                    var r=hit.rect;
                    foreach(var edge in new[]{new Rect(r.x,r.y,r.width,1),new Rect(r.x,r.yMax-1,r.width,1),new Rect(r.x,r.y,1,r.height),new Rect(r.xMax-1,r.y,1,r.height)})EditorGUI.DrawRect(edge,SuiteNavigation.Selected);
                    EditorGUI.DrawRect(new Rect(r.xMax-9,r.yMax-9,9,9),Color.white);
                }
            }
            if(mode==0)return;
            if(ev.type==EventType.MouseDown&&ev.button==0&&area.Contains(ev.mousePosition)&&!libraryRect.Contains(ev.mousePosition)&&!propertiesRect.Contains(ev.mousePosition)&&GUIUtility.hotControl==0){
                for(int i=hits.Count-1;i>=0;i--){
                    var hit=hits[i];if(!hit.rect.Contains(ev.mousePosition))continue;
                    if(mode==2){index=hit.slot;right=Vector2.zero;}else Select(hit.node);
                    resize=Vector2.Distance(ev.mousePosition,hit.rect.max)<15;
                    GUIUtility.hotControl=id;Undo.IncrementCurrentGroup();group=Undo.GetCurrentGroup();ev.Use();Dirty();break;
                }
            }
            if(GUIUtility.hotControl==id){
                if(ev.type==EventType.MouseDrag){Drag(ev.delta/units,ev.mousePosition);ev.Use();}
                if(ev.type==EventType.MouseUp){GUIUtility.hotControl=0;Undo.CollapseUndoOperations(group);ev.Use();}
            }
        }
        public void Draw(WorkshopWindow window){
            host=window;
            var ev=Event.current;
            if(ev.type==EventType.KeyDown&&(ev.control||ev.command)&&ev.keyCode==KeyCode.S){Save();ev.Use();}
            using(new EditorGUILayout.HorizontalScope()){
                string[] labels={"ED","PD","LB"};
                for(int i=0;i<3;i++)if(SuiteNavigation.Button(labels[i],i==mode,GUILayout.Width(34),GUILayout.Height(34))&&i!=mode&&Leave()){
                    Release();mode=i;index=-1;search="";message="";GUIUtility.ExitGUI();
                }
                GUILayout.Label(mode==0?"Element Designer":mode==1?"Panel Designer":"Layout Builder",EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                GUILayout.Label(Modified?"Unsaved":"Saved",EditorStyles.miniLabel);
                if(GUILayout.Button("Undo"))Undo.PerformUndo();
                if(GUILayout.Button("Redo"))Undo.PerformRedo();
                if(GUILayout.Button("Reload")&&Leave()){
                    var previous=asset;Reload();if(previous)Open(previous);GUIUtility.ExitGUI();
                }
                using(new EditorGUI.DisabledScope(mode==2?!layout:!draft)){
                    if(GUILayout.Button("Save"))Save();
                    if(GUILayout.Button("Validate"))Validate(false);
                    if(GUILayout.Button("Publish"))Validate(true);
                }
            }
            using(new EditorGUILayout.HorizontalScope()){
                GUILayout.FlexibleSpace();
                EditorGUI.BeginChangeCheck();
                background=EditorGUILayout.ColorField(background,GUILayout.Width(58));
                if(mode==0)state=(UIState)EditorGUILayout.EnumPopup(state,GUILayout.Width(105));
                if(mode!=2){
                    size=Vector2.Max(new Vector2(24,24),EditorGUILayout.Vector2Field("",size,GUILayout.Width(170)));
                }else{
                    resolution=EditorGUILayout.Popup(resolution,resolutions,GUILayout.Width(125));
                    zoom=GUILayout.HorizontalSlider(zoom,.6f,1.6f,GUILayout.Width(84));
                }
                if(mode!=0)sample=EditorGUILayout.Popup(sample,new[]{"Authored","Long name","Empty"},GUILayout.Width(100));
                if(EditorGUI.EndChangeCheck())Dirty();
                if(GUILayout.Button("Refresh",GUILayout.Width(70)))Dirty();
                if(GUILayout.Button("Reset tools",GUILayout.Width(86)))foreach(int id in new[]{49301,49302})foreach(string suffix in new[]{"x","y","w","h"})EditorPrefs.DeleteKey("Aftermath.IntW."+id+suffix);
            }
            var frame=GUILayoutUtility.GetRect(1,10000,1,10000,GUILayout.ExpandHeight(true),GUILayout.ExpandWidth(true));
            {
                float a=Mathf.Clamp(EditorPrefs.GetFloat("Aftermath.IntW.49301w",224),180,frame.width*.32f);
                float b=Mathf.Clamp(EditorPrefs.GetFloat("Aftermath.IntW.49302w",338),258,frame.width*.42f);
                Preview(new Rect(frame.x+a+6,frame.y,Mathf.Max(10,frame.width-a-b-12),frame.height));
                host.InterfaceWindows(frame,Library,Properties,mode==2?"Window placement":selection?selection.name+"  /  Properties":"Properties");
            }
        }
    }
}
