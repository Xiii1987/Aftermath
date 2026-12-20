using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Aftermath.Buildings;

namespace Aftermath.BuildingWorkshop.Editor
{
    public sealed partial class WorkshopWindow
    {
        const string PropFolder=WorkshopAssets.Root+"/PropDefinitions";
        [SerializeField] PropDefinition currentProp;
        PropDefinition[] propLibrary;
        Vector2 propListScroll,propSettingsScroll;
        string propSearch="",propMessage="";
        PreviewRenderUtility propView;
        GameObject previewPropRoot;
        int sampleSeed=1,activeSocket=-1;
        float propYaw=-35,propPitch=24,propZoom=1;
        bool orbitProp,moveSocket;
        Vector3 dragSocketOrigin;
        Vector2 dragMouse;
        void ReleasePropPreview(){
            propView?.Cleanup();propView=null;previewPropRoot=null;
        }
        void OpenProp(PropDefinition asset){
            ReleasePropPreview();currentProp=asset;activeSocket=-1;propMessage="";
            propSettingsScroll=Vector2.zero;propZoom=1;propLibrary=null;Repaint();
        }
        void NewProp(){
            WorkshopAssets.Folder(PropFolder);
            string path=EditorUtility.SaveFilePanelInProject("New prop","New Prop","asset","Choose a new definition",PropFolder);
            if(string.IsNullOrEmpty(path))return;
            if(System.IO.File.Exists(path)){propMessage="Choose a new filename.";return;}
            var asset=CreateInstance<PropDefinition>();
            AssetDatabase.CreateAsset(asset,path);OpenProp(asset);
        }
        void PublishProp(){
            var d=currentProp;
            string error=d.ValidateGraph();
            if(error!=null){propMessage=error;return;}
            if(!AssetDatabase.Contains(d.model)||!PrefabUtility.IsPartOfPrefabAsset(d.model)){propMessage="Choose a prefab or imported model.";return;}
            bool floor=d.placement==PropDefinition.Placement.Furniture;
            string folder=floor?FurnitureFolder:AttachmentFolder;
            WorkshopAssets.Folder(folder);
            string path=d.published?AssetDatabase.GetAssetPath(d.published):"";
            if(d.published){
                var old=d.published.GetComponent<PropInstance>();
                if(!old||old.definition!=d){propMessage="This prefab belongs to another definition. Duplicate using New prop.";return;}
                if(!path.StartsWith(folder+"/",StringComparison.Ordinal)){
                    string dest=AssetDatabase.GenerateUniqueAssetPath(folder+"/"+d.name+".prefab");
                    string failure=AssetDatabase.MoveAsset(path,dest);
                    if(!string.IsNullOrEmpty(failure)){propMessage=failure;return;}
                    path=dest;
                }
            }else path=AssetDatabase.GenerateUniqueAssetPath(folder+"/"+d.name+".prefab");
            var scene=EditorSceneManager.NewPreviewScene();
            try{
                var root=new GameObject(d.name);
                SceneManager.MoveGameObjectToScene(root,scene);
                var instance=root.AddComponent<PropInstance>();
                instance.definition=d;
                instance.visual=PropInstance.Model(d,root.transform);
                var saved=PrefabUtility.SaveAsPrefabAsset(root,path,out bool ok);
                if(!ok||!saved)throw new InvalidOperationException("Could not save "+path);
                d.published=saved;EditorUtility.SetDirty(d);AssetDatabase.SaveAssets();
                RefreshAssets();propMessage="Published to "+path;
            }finally{EditorSceneManager.ClosePreviewScene(scene);}
        }
        void DrawPropWorkshop(){
            if(propLibrary==null)propLibrary=FindAssets<PropDefinition>("t:PropDefinition");
            using(new EditorGUILayout.HorizontalScope()){
                using(new EditorGUILayout.VerticalScope(GUILayout.Width(176))){
                    if(GUILayout.Button("+ New prop",GUILayout.Height(28))){NewProp();GUIUtility.ExitGUI();}
                    propSearch=EditorGUILayout.TextField(propSearch,EditorStyles.toolbarSearchField);
                    if(GUILayout.Button("Refresh library"))propLibrary=FindAssets<PropDefinition>("t:PropDefinition");
                    using(var list=new EditorGUILayout.ScrollViewScope(propListScroll)){
                        propListScroll=list.scrollPosition;
                        foreach(var d in propLibrary){
                            if(!d||(d.name+" "+d.category).IndexOf(propSearch,StringComparison.OrdinalIgnoreCase)<0)continue;
                            if(SuiteNavigation.Button(d.name,d==currentProp,GUILayout.Height(24))){OpenProp(d);GUIUtility.ExitGUI();}
                        }
                    }
                }
                if(!currentProp){
                    EditorGUILayout.HelpBox("Create a prop or open a definition. Assign an imported model, then publish to the Building Workshop.",MessageType.Info);
                    return;
                }
                using(new EditorGUILayout.VerticalScope(GUILayout.ExpandWidth(true))){
                    using(new EditorGUILayout.HorizontalScope()){
                        GUILayout.Label(currentProp.name,EditorStyles.boldLabel);
                        if(GUILayout.Button("Roll preview",GUILayout.Width(104))){sampleSeed++;ReleasePropPreview();}
                        if(GUILayout.Button("Reset view",GUILayout.Width(90))){propYaw=-35;propPitch=24;propZoom=1;}
                    }
                    var rect=GUILayoutUtility.GetRect(100,100,GUILayout.ExpandWidth(true),GUILayout.ExpandHeight(true));
                    DrawPropView(rect);
                    GUILayout.Label("Drag to orbit • Scroll to zoom • Drag a numbered point to move it in the view plane",EditorStyles.wordWrappedMiniLabel);
                    if(!string.IsNullOrEmpty(propMessage))EditorGUILayout.HelpBox(propMessage,MessageType.Info);
                }
                using(new EditorGUILayout.VerticalScope(GUILayout.Width(Mathf.Clamp(position.width*.33f,290,430)))){
                    using(new EditorGUILayout.HorizontalScope()){
                        if(GUILayout.Button("Save definition")){AssetDatabase.SaveAssetIfDirty(currentProp);propMessage="Definition saved.";}
                        if(GUILayout.Button("Publish to Workshop")){
                            try{PublishProp();}catch(Exception ex){propMessage=ex.Message;Debug.LogException(ex);}
                        }
                    }
                    using(var scroll=new EditorGUILayout.ScrollViewScope(propSettingsScroll)){
                        propSettingsScroll=scroll.scrollPosition;
                        using var so=new SerializedObject(currentProp);
                        void Field(string key)=>EditorGUILayout.PropertyField(so.FindProperty(key),true);
                        Field("model");Field("familyModels");Field("category");Field("placement");
                        if(currentProp.placement==PropDefinition.Placement.Furniture){
                            Field("logicalPiece");Field("extraCells");
                            if(currentProp.logicalPiece)GUILayout.Label(currentProp.logicalPiece.blocksMovement?"Blocks navigation":"Walkable",EditorStyles.miniLabel);
                        }
                        Field("offset");Field("rotation");Field("scale");
                        Field("finishes");
                        GUILayout.Label("Attachment points",EditorStyles.boldLabel);
                        EditorGUILayout.HelpBox("Add choices to each point. Probability 1 and a single choice always places that prop. Positions are in metres from the prop origin.",MessageType.Info);
                        Field("sockets");
                        if(GUILayout.Button("+ Attachment point")){
                            so.ApplyModifiedProperties();Undo.RecordObject(currentProp,"Add attachment point");
                            currentProp.sockets.Add(new PropDefinition.Socket());
                            activeSocket=currentProp.sockets.Count-1;
                            EditorUtility.SetDirty(currentProp);ReleasePropPreview();GUIUtility.ExitGUI();
                        }
                        Field("interactions");Field("functionalTags");Field("potentialLoot");
                        if(so.ApplyModifiedProperties()){ReleasePropPreview();propMessage="";Repaint();}
                        if(currentProp.published)EditorGUILayout.ObjectField("Published prefab",currentProp.published,typeof(GameObject),false);
                    }
                }
            }
        }
        void DrawPropView(Rect r){
            if(r.width<10||r.height<10)return;
            if(!currentProp.model){GUI.Box(r,"Assign a model to preview this prop");return;}
            if(currentProp.model.GetComponentInChildren<PropInstance>(true)){GUI.Box(r,"Select the original model, not a published prop");return;}
            if(propView==null){
                propView=new PreviewRenderUtility();
                previewPropRoot=new GameObject("Prop preview");
                propView.AddSingleGO(previewPropRoot);
                var instance=previewPropRoot.AddComponent<PropInstance>();
                instance.definition=currentProp;instance.visual=PropInstance.Model(currentProp,previewPropRoot.transform);
                instance.Populate(sampleSeed);
                propView.lights[0].intensity=1.1f;propView.lights[0].transform.rotation=Quaternion.Euler(40,30,0);
                propView.ambientColor=Color.gray;
            }
            var bounds=new Bounds(Vector3.zero,Vector3.one*.25f);
            foreach(var renderer in previewPropRoot.GetComponentsInChildren<Renderer>())bounds.Encapsulate(renderer.bounds);
            float aspect=r.width/r.height;
            float size=bounds.extents.magnitude*1.2f*propZoom*Mathf.Max(1,1/aspect);
            var rotation=Quaternion.Euler(propPitch,propYaw,0);
            var cam=propView.camera;
            cam.orthographic=true;cam.orthographicSize=size;cam.aspect=aspect;
            cam.nearClipPlane=.01f;cam.farClipPlane=bounds.size.magnitude*4+20;
            cam.transform.SetPositionAndRotation(bounds.center-rotation*Vector3.forward*(bounds.size.magnitude+5),rotation);
            cam.clearFlags=CameraClearFlags.Color;cam.backgroundColor=new Color(.13f,.15f,.16f);
            var ev=Event.current;
            if(ev.type==EventType.Repaint){
                propView.BeginPreview(r,GUIStyle.none);
                Texture tex;
                try{propView.Render(true,false);}finally{tex=propView.EndPreview();}
                GUI.DrawTexture(r,tex,ScaleMode.StretchToFill,false);
            }
            Vector2 Project(Vector3 point){
                var v=Quaternion.Inverse(rotation)*(point-bounds.center);
                return r.center+new Vector2(v.x,-v.y)*(r.height/(2*size));
            }
            GUI.BeginGroup(r);
            Handles.BeginGUI();
            Color old=Handles.color;Handles.color=new Color(.35f,.9f,.58f,.85f);
            if(currentProp.placement==PropDefinition.Placement.Furniture){
                void Cell(Vector2Int pos){
                    Vector3 p=new Vector3(pos.x,0,pos.y);
                    Vector3 Corner(float x,float z)=>Project(p+new Vector3(x,0,z))-r.position;
                    Handles.DrawAAPolyLine(2,Corner(-.5f,-.5f),Corner(.5f,-.5f),Corner(.5f,.5f),Corner(-.5f,.5f),Corner(-.5f,-.5f));
                }
                Cell(Vector2Int.zero);foreach(var cell in currentProp.extraCells)Cell(cell);
            }
            Handles.color=old;Handles.EndGUI();GUI.EndGroup();
            for(int i=0;i<currentProp.sockets.Count;i++){
                var point=currentProp.sockets[i];if(point==null)continue;
                var pos=Project(point.position);
                if(!r.Contains(pos))continue;
                var hit=new Rect(pos.x-11,pos.y-11,22,22);
                EditorGUI.DrawRect(hit,i==activeSocket?new Color(.88f,.56f,.12f):new Color(.13f,.52f,.37f));
                GUI.Label(hit,(i+1).ToString(),EditorStyles.centeredGreyMiniLabel);
                if(ev.type==EventType.MouseDown&&ev.button==0&&hit.Contains(ev.mousePosition)){
                    activeSocket=i;moveSocket=true;dragMouse=ev.mousePosition;dragSocketOrigin=point.position;
                    Undo.RegisterCompleteObjectUndo(currentProp,"Move attachment point");ev.Use();Repaint();
                }
            }
            if(ev.type==EventType.MouseDown&&ev.button==0&&r.Contains(ev.mousePosition)){orbitProp=true;ev.Use();}
            if(ev.type==EventType.ScrollWheel&&r.Contains(ev.mousePosition)){propZoom=Mathf.Clamp(propZoom*Mathf.Exp(ev.delta.y*.06f),.2f,5);ev.Use();Repaint();}
            if(ev.type==EventType.MouseDrag&&moveSocket&&activeSocket>=0&&activeSocket<currentProp.sockets.Count){
                var delta=ev.mousePosition-dragMouse;
                currentProp.sockets[activeSocket].position=dragSocketOrigin+rotation*new Vector3(delta.x,-delta.y,0)*(2*size/r.height);
                EditorUtility.SetDirty(currentProp);ev.Use();Repaint();
            }else if(ev.type==EventType.MouseDrag&&orbitProp){
                propYaw+=ev.delta.x*.45f;propPitch=Mathf.Clamp(propPitch-ev.delta.y*.45f,-89,89);ev.Use();Repaint();
            }
            if(ev.rawType==EventType.MouseUp&&(moveSocket||orbitProp)){
                if(moveSocket)ReleasePropPreview();
                moveSocket=orbitProp=false;Repaint();
            }
        }
    }
}
