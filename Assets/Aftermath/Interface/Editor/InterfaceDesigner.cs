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
    }
    internal sealed class InterfaceDesigner {
        int mode,kind,resolution,index=-1,sample;
        string search="",message="";
        Vector2 left,right;
        InterfaceTheme theme;
        InterfaceLayout layout;
        GameObject asset,selection;
        UIState state;
        Color background=new Color(.09f,.13f,.12f);
        float zoom=1;
        Vector2 size=new Vector2(340,56);
        readonly Dictionary<Object,Inspector> editors=new();
        readonly HashSet<EntityId> expanded=new();
        List<Object> catalogue;
        readonly string[] resolutions={"1920 × 1080","2560 × 1440","3440 × 1440","1280 × 720"};
        readonly Vector2[] sizes={new(1920,1080),new(2560,1440),new(3440,1440),new(1280,720)};
        bool showTheme,dragging,resize;
        Vector2 previous;
        double refresh;
        Texture2D cached;
        readonly List<Rect> bounds=new();
        void Dirty(){refresh=0;}
        void Reload(){
            catalogue=AssetDatabase.FindAssets("t:Prefab t:InterfaceTheme t:InterfaceLayout",new[]{InterfaceFactory.Root})
                .Select(id=>AssetDatabase.LoadMainAssetAtPath(AssetDatabase.GUIDToAssetPath(id))).Where(o=>o).OrderBy(o=>o.name).ToList();
            if(!theme)theme=catalogue.OfType<InterfaceTheme>().FirstOrDefault();
            if(!layout)layout=catalogue.OfType<InterfaceLayout>().FirstOrDefault();
            Dirty();
        }
        public InterfaceDesigner(){
            InterfaceFactory.Folder();Reload();
            Undo.undoRedoPerformed+=Refresh;
            AssemblyReloadEvents.beforeAssemblyReload+=Dispose;
        }
        void Refresh(){Reload();SceneView.RepaintAll();}
        public void Dispose(){
            Undo.undoRedoPerformed-=Refresh;AssemblyReloadEvents.beforeAssemblyReload-=Dispose;
            foreach(var e in editors.Values)if(e)Object.DestroyImmediate(e);
            editors.Clear();if(cached)Object.DestroyImmediate(cached);
        }
        void Inspect(Object o){
            if(!o)return;
            if(!editors.TryGetValue(o,out var ed)||!ed)editors[o]=ed=Inspector.CreateEditor(o);
            if(ed)ed.OnInspectorGUI();
        }
        void Choose(Object o){
            if(o is InterfaceTheme t){theme=t;showTheme=true;}
            else if(o is InterfaceLayout l){layout=l;index=-1;mode=2;}
            else if(o is GameObject g){asset=g;selection=g;showTheme=false;mode=g.GetComponent<InterfacePanel>()?1:0;}
            Dirty();
        }
        void Demo(){
            if(!TMP_Settings.defaultFontAsset){message="Import TMP Essential Resources first.";return;}
            theme=InterfaceFactory.Theme("Lichwick Green");InterfaceFactory.Theme("Night");
            var library=new Dictionary<string,GameObject>();
            foreach(var k in InterfaceFactory.Kinds)library.Add(k,InterfaceFactory.Save(InterfaceFactory.Create(k),k));
            var panel=InterfaceFactory.Panel(library,true);
            layout=InterfaceFactory.Asset<InterfaceLayout>("Survivor HUD");
            layout.windows.Add(new WindowSlot{panel=panel});EditorUtility.SetDirty(layout);
            AssetDatabase.SaveAssets();Reload();Choose(layout);index=0;
            message="Created editable designs. Validate and publish to enable them.";
        }
        void Copy(Object o){
            var src=AssetDatabase.GetAssetPath(o);var dest=AssetDatabase.GenerateUniqueAssetPath(src);
            if(!AssetDatabase.CopyAsset(src,dest))return;
            var copy=AssetDatabase.LoadMainAssetAtPath(dest);
            if(copy is InterfaceLayout l){l.identity=AssetDatabase.AssetPathToGUID(dest);EditorUtility.SetDirty(l);}
            Reload();Choose(copy);
        }
        void Delete(Object o){
            var path=AssetDatabase.GetAssetPath(o);
            foreach(string file in AssetDatabase.GetAllAssetPaths()){
                if(!file.StartsWith("Assets/")||file==path||!(file.EndsWith(".asset")||file.EndsWith(".prefab")||file.EndsWith(".unity")))continue;
                if(AssetDatabase.GetDependencies(file,false).Contains(path)){message="Referenced by "+file;return;}
            }
            if(EditorUtility.DisplayDialog("Remove design",path,"Move to trash","Cancel")){AssetDatabase.MoveAssetToTrash(path);Reload();}
        }
        void Save(){
            var stage=PrefabStageUtility.GetCurrentPrefabStage();
            if(stage!=null&&stage.prefabContentsRoot.GetComponent<InterfaceElement>())PrefabUtility.SaveAsPrefabAsset(stage.prefabContentsRoot,stage.assetPath);
            AssetDatabase.SaveAssets();Reload();
        }
        static void Check(GameObject g,List<string> errors){
            foreach(var c in g.GetComponentsInChildren<Component>(true)){
                if(!c){errors.Add(g.name+" has a missing script");continue;}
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
            Save();var errors=new List<string>();
            if(!theme||!TMP_Settings.defaultFontAsset)errors.Add("Select a theme and import TMP essentials");
            if(theme&&theme.styles.GroupBy(s=>s.role).Any(group=>group.Count()>1))errors.Add("Duplicate theme roles");
            if(mode!=2&&asset)Check(asset,errors);
            if(mode!=2&&!asset)errors.Add("Select an element or panel");
            if(mode==2||publish){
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
            var pub=AssetDatabase.LoadAssetAtPath<InterfacePublication>(InterfaceFactory.Published);
            if(!pub){pub=ScriptableObject.CreateInstance<InterfacePublication>();AssetDatabase.CreateAsset(pub,InterfaceFactory.Published);}
            Undo.RecordObject(pub,"Publish layout");pub.layout=layout;pub.theme=theme;pub.choices=catalogue.OfType<InterfaceTheme>().ToArray();
            EditorUtility.SetDirty(pub);AssetDatabase.SaveAssets();message="Published "+layout.name+" · "+theme.name;
        }
        void Shift(Transform t,int delta){
            Undo.RegisterFullObjectHierarchyUndo(t.parent.gameObject,"Reorder");
            t.SetSiblingIndex(Mathf.Clamp(t.GetSiblingIndex()+delta,0,t.parent.childCount-1));Dirty();GUIUtility.ExitGUI();
        }
        void Tree(Transform t,int depth){
            using(new EditorGUILayout.HorizontalScope()){
                GUILayout.Space(depth*9);
                if(GUILayout.Toggle(selection==t.gameObject,t.name,"Button"))selection=t.gameObject;
                if(depth>0&&(!PrefabUtility.IsPartOfPrefabInstance(t.gameObject)||PrefabUtility.IsAnyPrefabInstanceRoot(t.gameObject))){
                    if(GUILayout.Button("↑",GUILayout.Width(22)))Shift(t,-1);
                    if(GUILayout.Button("↓",GUILayout.Width(22)))Shift(t,1);
                    if(GUILayout.Button("×",GUILayout.Width(22))){Undo.DestroyObjectImmediate(t.gameObject);GUIUtility.ExitGUI();}
                }
            }
            var r=GUILayoutUtility.GetLastRect();var e=Event.current;
            if((e.type==EventType.DragUpdated||e.type==EventType.DragPerform)&&r.Contains(e.mousePosition)&&DragAndDrop.objectReferences.FirstOrDefault() is GameObject prefab&&EditorUtility.IsPersistent(prefab)&&prefab.GetComponent<InterfaceElement>()&&!prefab.GetComponent<InterfacePanel>()){
                DragAndDrop.visualMode=DragAndDropVisualMode.Copy;
                if(e.type==EventType.DragPerform){DragAndDrop.AcceptDrag();Insert(prefab,t);}
                e.Use();
            }
            foreach(Transform child in t)Tree(child,depth+1);
        }
        void Insert(GameObject g,Transform target){
            if(target.TryGetComponent<ScrollRect>(out var scroll))target=scroll.content;
            selection=InterfaceFactory.Add(g,target);Undo.RegisterCreatedObjectUndo(selection,"Add control");Dirty();
        }
        void AddSlot(InterfacePanel p){
            Undo.RecordObject(layout,"Add window");layout.windows.Add(new WindowSlot{panel=p});index=layout.windows.Count-1;EditorUtility.SetDirty(layout);Dirty();
        }
        void Library(){
            left=EditorGUILayout.BeginScrollView(left,GUILayout.Width(250));
            if(GUILayout.Button("Create Survivor starter kit")){Demo();GUIUtility.ExitGUI();}
            search=EditorGUILayout.TextField(search,EditorStyles.toolbarSearchField);
            if(GUILayout.Button("New theme")){Choose(InterfaceFactory.Theme("Theme"));Reload();}
            if(mode==0&&theme){
                foreach(var preset in theme.styles)if(preset.role.IndexOf(search,StringComparison.OrdinalIgnoreCase)>=0&&GUILayout.Button("Style · "+preset.role,EditorStyles.miniButton)){
                    showTheme=true;var stageForRole=PrefabStageUtility.GetCurrentPrefabStage();
                    if(selection&&stageForRole!=null&&selection.scene==stageForRole.scene&&selection.TryGetComponent<InterfaceElement>(out var chosen)){
                        Undo.RecordObject(chosen,"Assign theme role");chosen.role=preset.role;chosen.localStyle=false;EditorUtility.SetDirty(chosen);
                    }
                }
            }
            if(mode==0){
                kind=EditorGUILayout.Popup(kind,InterfaceFactory.Kinds);
                if(GUILayout.Button("Create element")){
                    var k=InterfaceFactory.Kinds[kind];Choose(InterfaceFactory.Save(InterfaceFactory.Create(k),k));Reload();
                }
            }else if(mode==1&&GUILayout.Button("New panel")){
                var library=new Dictionary<string,GameObject>();
                foreach(var k in new[]{"Header","Title","Button","Scroll","Footer"})
                    library[k]=catalogue.OfType<GameObject>().FirstOrDefault(g=>g.name==k)??InterfaceFactory.Save(InterfaceFactory.Create(k),k);
                Choose(InterfaceFactory.Panel(library,false).gameObject);Reload();
            }else if(mode==2&&GUILayout.Button("New layout")){Choose(InterfaceFactory.Asset<InterfaceLayout>("Layout"));Reload();}
            var stage=PrefabStageUtility.GetCurrentPrefabStage();
            bool editing=stage!=null&&asset&&stage.assetPath==AssetDatabase.GetAssetPath(asset);
            foreach(var o in catalogue.ToArray()){
                if(!o||o.name.IndexOf(search,StringComparison.OrdinalIgnoreCase)<0)continue;
                var g=o as GameObject;var p=g?g.GetComponent<InterfacePanel>():null;
                if((mode==0&&p)||(mode==2&&g&&!p)||(mode!=2&&o is InterfaceLayout))continue;
                using(new EditorGUILayout.HorizontalScope()){
                    if(GUILayout.Button(o.name,EditorStyles.miniButton))Choose(o);
                    var r=GUILayoutUtility.GetLastRect();
                    if(g&&Event.current.type==EventType.MouseDrag&&r.Contains(Event.current.mousePosition)){
                        DragAndDrop.PrepareStartDrag();DragAndDrop.objectReferences=new Object[]{g};DragAndDrop.StartDrag(g.name);Event.current.Use();
                    }
                    if(mode==2&&layout&&p&&GUILayout.Button("+",GUILayout.Width(23)))AddSlot(p);
                    if(mode==1&&editing&&g&&!p&&GUILayout.Button("+",GUILayout.Width(23)))Insert(g,selection&&!EditorUtility.IsPersistent(selection)?selection.transform:stage.prefabContentsRoot.transform);
                    if(GUILayout.Button("⧉",GUILayout.Width(23)))Copy(o);
                    if(GUILayout.Button("×",GUILayout.Width(23)))Delete(o);
                }
            }
            if(mode!=2&&asset){
                if(GUILayout.Button("Edit prefab / native hierarchy")){AssetDatabase.OpenAsset(asset);GUIUtility.ExitGUI();}
                if(editing){GUILayout.Label("Hierarchy",EditorStyles.boldLabel);Tree(stage.prefabContentsRoot.transform,0);}
            }
            if(mode==2&&layout){
                GUILayout.Label("Windows · back to front",EditorStyles.boldLabel);
                for(int i=0;i<layout.windows.Count;i++){
                    var slot=layout.windows[i];
                    using(new EditorGUILayout.HorizontalScope()){
                        if(GUILayout.Toggle(index==i,slot.panel?slot.panel.name:"Missing","Button"))index=i;
                        if(GUILayout.Button("↑",GUILayout.Width(22))&&i>0)Move(i,i-1);
                        if(GUILayout.Button("↓",GUILayout.Width(22))&&i+1<layout.windows.Count)Move(i,i+1);
                        if(GUILayout.Button("+",GUILayout.Width(22))){
                            var n=JsonUtility.FromJson<WindowSlot>(JsonUtility.ToJson(slot));n.id=Guid.NewGuid().ToString("N");
                            Undo.RecordObject(layout,"Duplicate");layout.windows.Add(n);index=layout.windows.Count-1;EditorUtility.SetDirty(layout);Dirty();
                        }
                        if(GUILayout.Button("×",GUILayout.Width(22))){Undo.RecordObject(layout,"Remove");layout.windows.RemoveAt(i);index=-1;EditorUtility.SetDirty(layout);Dirty();break;}
                    }
                }
            }
            EditorGUILayout.EndScrollView();
        }
        void Move(int i,int j){Undo.RecordObject(layout,"Reorder");var w=layout.windows[i];layout.windows.RemoveAt(i);layout.windows.Insert(j,w);index=j;EditorUtility.SetDirty(layout);Dirty();}
        void Properties(){
            right=EditorGUILayout.BeginScrollView(right,GUILayout.Width(350));
            theme=(InterfaceTheme)EditorGUILayout.ObjectField("Active theme",theme,typeof(InterfaceTheme),false);
            showTheme=EditorGUILayout.Foldout(showTheme,"Theme presets and variants",true);
            if(showTheme){
                Inspect(theme);
                EditorGUILayout.HelpBox("Create TMP fonts via Window > TextMeshPro > Font Asset Creator. Duplicate shared material presets before editing outline or underlay. Use sliced sprites for rounded corners.",MessageType.Info);
                if(Application.isPlaying&&GUILayout.Button("Apply in Play Mode"))Object.FindAnyObjectByType<InterfaceHost>()?.SwitchTheme(theme);
            }
            if(mode==2&&layout){
                var so=new SerializedObject(layout);
                EditorGUILayout.PropertyField(so.FindProperty("resolution"));EditorGUILayout.PropertyField(so.FindProperty("backdrop"));
                var windows=so.FindProperty("windows");
                if(index>=0&&index<windows.arraySize){
                    var item=windows.GetArrayElementAtIndex(index);
                    EditorGUILayout.SelectableLabel(item.FindPropertyRelative("id").stringValue,GUILayout.Height(20));
                    foreach(var field in new[]{"panel","locked","anchor","pivot","offset","size","open","overrideLimits","min","max","allowMove","allowResize","allowClose"})
                        EditorGUILayout.PropertyField(item.FindPropertyRelative(field));
                }
                if(so.ApplyModifiedProperties())Dirty();
            }else if(selection){
                var stage=PrefabStageUtility.GetCurrentPrefabStage();
                if(!EditorUtility.IsPersistent(selection)&&stage!=null&&stage.assetPath==AssetDatabase.GetAssetPath(asset)&&selection.scene==stage.scene){
                    GUILayout.Label(selection.name,EditorStyles.boldLabel);
                    var el=selection.GetComponent<InterfaceElement>();
                    if(el){
                        GUILayout.Label(el.localStyle?"LOCAL STYLE":"INHERITED · "+el.role,EditorStyles.helpBox);
                        if(GUILayout.Button("Reset to theme")){Undo.RecordObject(el,"Inherit");el.localStyle=el.keepTypography=el.keepSpacing=el.keepSurface=false;el.useThemeFont=el.useThemeMaterial=el.useThemeColour=el.useThemeSize=true;}
                    }
                    foreach(var c in selection.GetComponents<Component>()){
                        if(!c)continue;var id=c.GetEntityId();
                        if(EditorGUILayout.Foldout(expanded.Contains(id),c.GetType().Name,true)){
                            expanded.Add(id);Inspect(c);
                        }else expanded.Remove(id);
                    }
                    if(!selection.GetComponent<InterfaceBinding>()&&GUILayout.Button("Add contextual binding")){
                        var binding=Undo.AddComponent<InterfaceBinding>(selection);
                        binding.button=selection.GetComponent<Button>();binding.toggle=selection.GetComponent<Toggle>();
                        binding.label=selection.GetComponentInChildren<TMP_Text>(true);binding.bar=selection.GetComponent<Slider>();binding.portrait=selection.GetComponent<RawImage>();
                    }
                    if(!selection.GetComponent<InterfaceRows>()&&GUILayout.Button("Add survivor collection"))Undo.AddComponent<InterfaceRows>(selection);
                    if(!selection.GetComponent<InterfaceGrip>()&&GUILayout.Button("Add drag / resize handle"))Undo.AddComponent<InterfaceGrip>(selection);
                    if(GUILayout.Button("Select in Unity Inspector"))Selection.activeGameObject=selection;
                }else EditorGUILayout.HelpBox("Open Edit prefab and select a hierarchy node. Expand its native components for TMP, layout, materials and UnityEvents. Save before switching designs.",MessageType.Info);
            }
            if(!string.IsNullOrEmpty(message))EditorGUILayout.HelpBox(message,MessageType.Info);
            EditorGUILayout.EndScrollView();
        }
        GameObject Source(){
            var stage=PrefabStageUtility.GetCurrentPrefabStage();
            return stage!=null&&asset&&stage.assetPath==AssetDatabase.GetAssetPath(asset)?stage.prefabContentsRoot:asset;
        }
        void Preview(Rect area){
            if(mode!=2&&!asset)return;
            var screen=mode==2?sizes[resolution]:mode==1?new Vector2(560,680):new Vector2(Mathf.Max(size.x+50,400),Mathf.Max(size.y+50,220));
            float factor=mode==2&&layout?Mathf.Sqrt(screen.x/Mathf.Max(1,layout.resolution.x)*screen.y/Mathf.Max(1,layout.resolution.y))*zoom:1;
            var logical=screen/factor;
            float ratio=Mathf.Min(area.width/screen.x,area.height/screen.y);
            var view=new Rect(area.center-screen*ratio*.5f,screen*ratio);
            if(view.width<2||view.height<2)return;
            var ev=Event.current;
            if(ev.type==EventType.Repaint){
                EditorGUI.DrawRect(view,background);
                if(mode==2&&layout&&layout.backdrop)GUI.DrawTexture(view,layout.backdrop,ScaleMode.ScaleAndCrop);
                else for(float x=view.x;x<view.xMax;x+=32)EditorGUI.DrawRect(new Rect(x,view.y,1,view.height),new Color(1,1,1,.045f));
                if(refresh==0||!cached){
                    Render(logical,view);refresh=EditorApplication.timeSinceStartup;
                }
                if(cached)GUI.DrawTexture(view,cached);
            }
            if(mode!=2||!layout)return;
            for(int i=bounds.Count-1;i>=0;i--){
                var r=bounds[i];if(i>=layout.windows.Count)continue;
                var slot=layout.windows[i];
                if(ev.type==EventType.MouseDown&&r.Contains(ev.mousePosition)){
                    index=i;dragging=!slot.locked;resize=Vector2.Distance(ev.mousePosition,r.max)<17;previous=ev.mousePosition;
                    if(dragging)Undo.RecordObject(layout,"Place panel");ev.Use();
                }
                if(i==index&&ev.type==EventType.Repaint){
                    EditorGUI.DrawRect(new Rect(r.x,r.yMax-1,r.width,1),Color.green);
                    EditorGUI.DrawRect(new Rect(r.xMax-10,r.yMax-10,10,10),Color.green);
                    EditorGUI.DrawRect(new Rect(view.x,r.y,view.width,1),Color.green);
                    EditorGUI.DrawRect(new Rect(r.x,view.y,1,view.height),Color.green);
                }
            }
            if(dragging&&index>=0&&index<layout.windows.Count&&ev.type==EventType.MouseDrag){
                var w=layout.windows[index];Vector2 d=(ev.mousePosition-previous)/(factor*ratio);previous=ev.mousePosition;
                Undo.RecordObject(layout,"Place panel");
                if(resize&&w.panel){
                    var old=w.size;w.size=Vector2.Max(w.overrideLimits?w.min:w.panel.min,Vector2.Min(old+d,w.overrideLimits?w.max:w.panel.max));
                    w.offset+=Vector2.Scale(w.size-old,w.pivot-Vector2.up);
                }else w.offset+=new Vector2(d.x,-d.y);
                EditorUtility.SetDirty(layout);Dirty();ev.Use();
            }
            if(ev.rawType==EventType.MouseUp)dragging=false;
        }
        void Render(Vector2 logical,Rect view){
            var preview=new PreviewRenderUtility();
            try{
                var camera=preview.camera;camera.orthographic=true;camera.orthographicSize=logical.y*.5f;
                camera.transform.position=new Vector3(0,0,-100);camera.transform.rotation=Quaternion.identity;
                camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.clear;camera.nearClipPlane=.1f;camera.farClipPlane=500;
                var root=new GameObject("UI preview",typeof(RectTransform),typeof(Canvas));
                preview.AddSingleGO(root);
                var canvas=root.GetComponent<Canvas>();canvas.renderMode=RenderMode.WorldSpace;canvas.worldCamera=camera;
                var rect=(RectTransform)root.transform;rect.sizeDelta=logical;
                bounds.Clear();
                int count=mode==2?(layout?layout.windows.Count:0):1;
                for(int i=0;i<count;i++){
                    var slot=mode==2?layout.windows[i]:null;
                    var source=slot==null?Source():slot.panel?slot.panel.gameObject:null;
                    if(!source){bounds.Add(default);continue;}
                    var g=Object.Instantiate(source,root.transform,false);g.SetActive(true);
                    var r=(RectTransform)g.transform;
                    foreach(var el in g.GetComponentsInChildren<InterfaceElement>(true)){el.Apply(theme);if(mode==0)el.Paint(state);}
                    foreach(var b in g.GetComponentsInChildren<InterfaceBinding>(true)){
                        if(b.value==InspectorValue.Name)b.Text(sample==1?"Alexandra Montgomery-Wetherby":sample==2?"—":"Morgan Ellis");
                        if(b.bar)b.Meter(sample==2?0:68);
                    }
                    if(slot!=null)g.GetComponent<InterfacePanel>().Setup(slot,null);
                    else{r.anchorMin=r.anchorMax=r.pivot=Vector2.one*.5f;r.anchoredPosition=Vector2.zero;if(mode==0)r.sizeDelta=size;}
                    LayoutRebuilder.ForceRebuildLayoutImmediate(r);
                    if(slot!=null)g.GetComponent<InterfacePanel>().Fit();
                    var pos=(Vector2)r.localPosition+r.rect.min;
                    bounds.Add(new Rect(view.x+(pos.x/logical.x+.5f)*view.width,view.y+(.5f-(pos.y+r.rect.height)/logical.y)*view.height,
                        r.rect.width*view.width/logical.x,r.rect.height*view.height/logical.y));
                }
                preview.BeginPreview(new Rect(0,0,view.width,view.height),GUIStyle.none);
                camera.aspect=logical.x/logical.y;
                Canvas.ForceUpdateCanvases();preview.Render(true);
                var tex=preview.EndPreview();
                var old=RenderTexture.active;var temp=RenderTexture.GetTemporary(tex.width,tex.height,0,RenderTextureFormat.ARGB32);
                try{
                    Graphics.Blit(tex,temp);RenderTexture.active=temp;
                    if(cached)Object.DestroyImmediate(cached);
                    cached=new Texture2D(tex.width,tex.height,TextureFormat.RGBA32,false){hideFlags=HideFlags.HideAndDontSave};
                    cached.ReadPixels(new Rect(0,0,tex.width,tex.height),0,0);cached.Apply();
                }finally{RenderTexture.active=old;RenderTexture.ReleaseTemporary(temp);}
            }finally{preview.Cleanup();}
        }
        public void Draw(EditorWindow host){
            var old=GUI.backgroundColor;GUI.backgroundColor=new Color(.29f,.59f,.43f);
            EditorGUI.BeginChangeCheck();
            using(new EditorGUILayout.HorizontalScope(EditorStyles.toolbar)){
                int next=GUILayout.Toolbar(mode,new[]{"Element Designer","Panel Designer","Layout Builder"});
                if(next!=mode){mode=next;asset=selection=null;index=-1;Dirty();}
                if(GUILayout.Button("Undo"))Undo.PerformUndo();
                if(GUILayout.Button("Redo"))Undo.PerformRedo();
                if(GUILayout.Button("Reload")){AssetDatabase.Refresh();Reload();}
                if(GUILayout.Button("Save"))Save();
                if(GUILayout.Button("Validate"))Validate(false);
                if(mode==2&&GUILayout.Button("Publish"))Validate(true);
                if(mode!=2&&GUILayout.Button("Publish prefab")){Validate(false);if(message=="Validation passed.")message="Saved and validated. Published layouts retain this prefab reference."; }
                if(Application.isPlaying&&GUILayout.Button("Reset placement"))Object.FindAnyObjectByType<InterfaceHost>()?.ResetLayout();
            }
            using(new EditorGUILayout.HorizontalScope()){
                Library();
                using(new EditorGUILayout.VerticalScope()){
                    GUILayout.Label(mode==2?"LAYOUT BUILDER  /  Edit placement":"THEME & PANEL DESIGNER  /  Isolated preview",EditorStyles.boldLabel);
                    using(new EditorGUILayout.HorizontalScope()){
                        background=EditorGUILayout.ColorField(background,GUILayout.Width(65));
                        if(mode==0){state=(UIState)EditorGUILayout.EnumPopup(state);size=EditorGUILayout.Vector2Field("",size);}
                        if(mode==2){resolution=EditorGUILayout.Popup(resolution,resolutions);zoom=GUILayout.HorizontalSlider(zoom,.6f,1.6f);}
                        sample=EditorGUILayout.Popup(sample,new[]{"Sample","Long name","Empty"});
                        if(GUILayout.Button("Refresh"))Dirty();
                    }
                    Preview(GUILayoutUtility.GetRect(10,10000,10,10000,GUILayout.ExpandHeight(true),GUILayout.ExpandWidth(true)));
                }
                Properties();
            }
            GUI.backgroundColor=old;
            if(EditorGUI.EndChangeCheck()){Dirty();host.Repaint();}
        }
    }
}
