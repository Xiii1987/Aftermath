using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using R=Aftermath.BuildingWorkshop.Editor.MaterialLabRecipe;
using static UnityEditor.EditorGUILayout;

namespace Aftermath.BuildingWorkshop.Editor
{
    internal sealed class MaterialLabWindow:ScriptableObject
    {
        static readonly string[][] Styles={
            null,new[]{"Smooth","Rough","Precast"},new[]{"Continuous","Planks"},
            new[]{"Sheet","Corrugated","Ribbed","Galvanised"},new[]{"Smooth","Moulded"},
            new[]{"Smooth plaster","Rough render","Pebbledash"},new[]{"Slate","Clay","Concrete"}
        };
        [SerializeField] R r,target;
        [SerializeField] string labName="New material";
        Action<Material> saved;
        Vector2 scroll,left,orbit=new Vector2(25,-15);
        int view=2,light=1;
        float zoom=1,angle=35;
        Vector2 repeat=Vector2.one;
        bool linked;
        int previewAspect=1; // Square, source texture, custom
        Vector2 customAspect=new Vector2(1,2.5f);
        Mesh model;
        LabMap map;
        Wear add;
        string error;
        double due;
        MaterialLabBake bake;
        PreviewRenderUtility preview;
        Material mat;
        Texture2D colour,normal,surface,flat;
        static void Menu()=>Open(null,Selection.activeObject as Material);
        internal static void Open(Action<Material> callback,Material selected=null){
            var w=WorkshopWindow.Navigate(WorkshopWindow.Page.Materials).LabPanel;
            w.saved=callback;
            var recipe=MaterialLabAssets.Find(selected);
            if(recipe&&recipe!=w.target&&w.DiscardOK())w.Load(recipe);

        }
        void OnEnable(){if(!r)Load(null);Queue();}
        void OnDisable(){Clear();preview?.Cleanup();preview=null;if(mat)DestroyImmediate(mat);}
        void OnDestroy(){if(r)DestroyImmediate(r);}
        void Clear(){
            foreach(var t in new[]{colour,normal,surface,flat})if(t)DestroyImmediate(t);
            colour=normal=surface=flat=null;bake=null;
        }
        void Load(R recipe){
            if(r)DestroyImmediate(r);

            target=recipe;r=recipe?Instantiate(recipe):CreateInstance<R>();
            r.hideFlags=HideFlags.HideAndDontSave;
            labName=recipe&&recipe.output?recipe.output.name:"New material";Remember();
            Queue();
        }
        void LoadMaterial(Material m){
            if(!m)return;
            var recipe=MaterialLabAssets.Find(m);
            if(recipe){Load(recipe);return;}
            string path=AssetDatabase.GetAssetPath(m);
            string json=Path.ChangeExtension(path,null)+" Maps/Recipe.json";
            if(File.Exists(json)){
                Load(null);JsonUtility.FromJsonOverwrite(File.ReadAllText(json),r.brick);
            }else{
                Load(null);r.source=LabSource.Imported;r.albedo=m.mainTexture as Texture2D;
            }
            labName=m.name+" copy";
        }
        void Queue(){due=EditorApplication.timeSinceStartup+.18;error=null;}
        internal void Tick(){if(due>0&&EditorApplication.timeSinceStartup>=due)Refresh(false);}
        Texture2D Texture(Color32[] data,bool linear){
            if(data==null)return null;
            var tex=new Texture2D(bake.w,bake.h,TextureFormat.RGBA32,false,linear){
                hideFlags=HideFlags.HideAndDontSave,wrapMode=TextureWrapMode.Repeat};
            tex.SetPixels32(data);tex.Apply();return tex;
        }
        void Refresh(bool full){
            due=0;Clear();error=null;
            try{
                bake=new MaterialLabBake(r,full);
                colour=Texture(bake.colour,false);
                normal=Texture(bake.normal,true);
                surface=Texture(bake.surface,true);
            }catch(Exception ex){error=ex.Message;}
            Repaint();
        }
        void Save(bool copy){
            try{
                if(!copy&&target&&(!target.output||!EditorUtility.DisplayDialog("Update shared material?",
                    target.output.name+" will change everywhere it is used.","Update original","Cancel")))return;
                if(copy&&string.IsNullOrWhiteSpace(labName)){error="Enter a material name.";return;}
                var recipe=MaterialLabAssets.Save(r,copy?null:target,labName);
                target=recipe;labName=recipe.output.name;Remember();
                Selection.activeObject=recipe.output;
                if(saved!=null&&(!(saved.Target is UnityEngine.Object owner)||owner))saved(recipe.output);
                host.ShowNotification(new GUIContent("Saved "+labName));
            }catch(Exception ex){error=ex.Message;Debug.LogException(ex);}
        }
        void Choose(LabSource source){
            r.source=source;r.style=0;r.painted=false;r.layers.Clear();
            r.Defaults(source==LabSource.Metal?SurfaceClass.Metal:source==LabSource.Wood?SurfaceClass.Wood:
                source==LabSource.Plastic?SurfaceClass.Plastic:r.Imported?SurfaceClass.Generic:SurfaceClass.Masonry);
            r.pigment=source==LabSource.Wood?new Color(.58f,.37f,.21f):
                source==LabSource.Roofing?new Color(.28f,.31f,.35f):new Color(.64f,.63f,.6f);
            r.width=source==LabSource.Brick?256:512;r.height=source==LabSource.Brick?640:512;
            Queue();
        }
        [SerializeField] float sourceWidth=165,propertiesWidth=330;
        string baseline;
        bool DiscardOK()=>!r||!hasUnsavedChanges||EditorUtility.DisplayDialog("Discard unsaved material changes?",labName,"Discard","Cancel");
        internal WorkshopWindow host;
        [SerializeField] bool hasUnsavedChanges;
        internal bool Modified=>hasUnsavedChanges;
        void Repaint(){if(host)host.Repaint();}
        internal void SaveChanges(){
            Save(true);
            if(hasUnsavedChanges)throw new OperationCanceledException("Material was not saved.");

        }
        void Remember(){
            baseline=EditorJsonUtility.ToJson(r)+labName;
            hasUnsavedChanges=false;
        }
        void Divider(bool first){
            var area=GUILayoutUtility.GetRect(7,7,GUILayout.Width(7),GUILayout.ExpandHeight(true));

            EditorGUIUtility.AddCursorRect(area,MouseCursor.ResizeHorizontal);
            var e=Event.current;
            int id=GUIUtility.GetControlID(FocusType.Passive);
            if(e.type==EventType.Repaint){
                bool active=GUIUtility.hotControl==id||area.Contains(e.mousePosition);
                EditorGUI.DrawRect(area,active?new Color(.35f,.65f,.80f):new Color(.32f,.33f,.34f));
                EditorGUI.DrawRect(new Rect(area.center.x-1,area.center.y-14,2,28),new Color(.68f,.72f,.74f));
            }
            if(e.type==EventType.MouseDown&&area.Contains(e.mousePosition)&&e.button==0){GUIUtility.hotControl=id;e.Use();}
            if(GUIUtility.hotControl!=id)return;
            if(e.type==EventType.MouseDrag){
                if(first)sourceWidth=Mathf.Clamp(sourceWidth+e.delta.x,155,Mathf.Max(155,host.position.width-propertiesWidth-245));
                else propertiesWidth=Mathf.Clamp(propertiesWidth-e.delta.x,280,Mathf.Max(280,host.position.width-sourceWidth-245));
                Repaint();e.Use();
            }
            if(e.type==EventType.MouseUp){GUIUtility.hotControl=0;e.Use();}
        }
        internal void Draw(){
            sourceWidth=Mathf.Clamp(sourceWidth,155,Mathf.Max(155,host.position.width-540));
            propertiesWidth=Mathf.Clamp(propertiesWidth,280,Mathf.Max(280,host.position.width-sourceWidth-245));
            using(new HorizontalScope()){
                using(new VerticalScope(GUILayout.Width(sourceWidth))){
                    left=BeginScrollView(left);
                    try{
                        LabelField("Material",EditorStyles.boldLabel);
                        labName=TextField(labName);
                        if(GUILayout.Button("New material")&&DiscardOK()){Load(null);GUI.FocusControl(null);}
                        Space();
                        LabelField("Load definition");
                        var next=(R)ObjectField(target,typeof(R),false);
                        if(next!=target&&DiscardOK())Load(next);
                        LabelField("Load material");
                        var m=(Material)ObjectField(null,typeof(Material),false);
                        if(m&&DiscardOK())LoadMaterial(m);
                        if(target&&target.output)LabelField("Editing copy of "+target.output.name,EditorStyles.wordWrappedMiniLabel);
                        Space();
                        if(GUILayout.Button("Regenerate"))Refresh(false);
                        if(GUILayout.Button("Randomise")){r.brick.seed=Guid.NewGuid().GetHashCode();Queue();}
                        if(GUILayout.Button("Full resolution"))Refresh(true);
                        Space();
                        if(GUILayout.Button(target?"Save as new":"Create material",GUILayout.Height(30)))Save(true);
                        if(target&&GUILayout.Button("Update original…"))Save(false);
                    }finally{EndScrollView();}
                }
                Divider(true);
                using(new VerticalScope()){Preview();}
                Divider(false);
                using(new VerticalScope(GUILayout.Width(propertiesWidth))){
                    scroll=BeginScrollView(scroll);
                    float old=EditorGUIUtility.labelWidth;
                    try{
                        EditorGUIUtility.labelWidth=136;
                        LabelField("Material properties",EditorStyles.boldLabel);
                        var next=(LabSource)Popup("Source",(int)r.source,new[]{"Brick","Concrete","Wood","Metal","Plastic","Render","Roofing","Imported albedo"});
                        if(next!=r.source)Choose(next);
                        Controls();
                    }finally{EditorGUIUtility.labelWidth=old;EndScrollView();}
                }
            }
            hasUnsavedChanges=baseline!=EditorJsonUtility.ToJson(r)+labName;
        }
        Texture2D Input(string label,Texture2D value)=>(Texture2D)ObjectField(label,value,typeof(Texture2D),false);
        void Controls(){
            var b=r.brick;
            EditorGUI.BeginChangeCheck();
            if(r.Imported)r.albedo=Input("Albedo",r.albedo);
            b.seed=IntField("Seed",b.seed);
            if(r.Imported){
                var kind=(SurfaceClass)EnumPopup("Surface class",r.classification);
                if(kind!=r.classification)r.Defaults(kind);
                r.heightMap=Input("Height",r.heightMap);
                r.normalMap=Input("Normal (RGB)",r.normalMap);
                r.surfaceMap=Input("Surface (M/S/AO)",r.surfaceMap);
                r.mask=Input("Effect mask",r.mask);
                r.islands=Input("Island ID colours",r.islands);
                r.preserveAlpha=Toggle("Keep alpha",r.preserveAlpha);
                r.clipAlpha=Toggle("Alpha cutout",r.clipAlpha);
                HelpBox("Original dimensions on save. Use matching RGB PNGs. White mask applies effects. Distinct island colours isolate normal samples.",MessageType.Info);
            }else if(r.source==LabSource.Brick){
                b.englishBond=Toggle("English bond",b.englishBond);
                b.columns=SuiteNavigation.IntSlider("Bricks / metre",b.columns,2,8);
                b.rows=2*SuiteNavigation.IntSlider("Course pairs",b.rows/2,8,24);
                b.brick=ColorField("Brick",b.brick);b.mortar=ColorField("Mortar",b.mortar);
                b.joint=SuiteNavigation.Slider("Joint",b.joint,.003f,.02f);
                b.weather=SuiteNavigation.Slider("Weathering",b.weather,0,1);b.variation=SuiteNavigation.Slider("Variation",b.variation,0,.5f);
            }else{
                var s=r.source;
                int style=Popup("Finish",r.style,Styles[(int)s]);
                if(s==LabSource.Roofing&&style!=r.style)
                    r.pigment=style==1?new Color(.64f,.29f,.17f):style==0?new Color(.28f,.31f,.35f):Color.gray;
                r.style=style;
                r.pigment=ColorField("Base",r.pigment);
                if(s!=LabSource.Roofing){
                    r.painted=Toggle("Painted",r.painted);
                    if(r.painted)r.paint=ColorField("Paint",r.paint);
                }
                if(s==LabSource.Metal||s==LabSource.Wood)r.horizontal=Toggle("Horizontal",r.horizontal);
                if(s==LabSource.Metal||s==LabSource.Wood||s==LabSource.Roofing||s==LabSource.Concrete&&style==2){
                    r.columns=SuiteNavigation.IntSlider("Columns",r.columns,s==LabSource.Concrete||s==LabSource.Metal?0:1,48);
                    if(s!=LabSource.Wood)r.rows=SuiteNavigation.IntSlider("Rows",r.rows,s==LabSource.Concrete||s==LabSource.Metal?0:1,48);
                    if(s==LabSource.Roofing)r.rows=Mathf.Max(2,r.rows/2*2);
                    r.gap=SuiteNavigation.Slider("Joint fraction",r.gap,0,.14f);
                }
                if(s==LabSource.Metal)r.rivets=Toggle("Rivets",r.rivets);
                if(s==LabSource.Wood){
                    r.knots=SuiteNavigation.Slider("Knots",r.knots,0,1);r.distortion=SuiteNavigation.Slider("Distortion",r.distortion,0,2);
                }
                if(s==LabSource.Render||s==LabSource.Concrete){
                    r.pits=SuiteNavigation.Slider("Pitting",r.pits,0,1);r.density=SuiteNavigation.Slider("Aggregate density",r.density,.01f,1);
                }
                r.grain=SuiteNavigation.Slider("Variation",r.grain,0,1);r.frequency=SuiteNavigation.IntSlider("Detail frequency",r.frequency,2,256);
            }
            Space();LabelField("Colour",EditorStyles.boldLabel);
            r.tint=ColorField("Tint",r.tint);r.brightness=SuiteNavigation.Slider("Brightness",r.brightness,-1,1);
            r.contrast=SuiteNavigation.Slider("Contrast",r.contrast,0,2);r.saturation=SuiteNavigation.Slider("Saturation",r.saturation,0,2);
            r.hue=SuiteNavigation.Slider("Hue",r.hue,-.5f,.5f);
            LabelField("Baked weathering",EditorStyles.boldLabel);
            var choices=new System.Collections.Generic.List<Wear>();
            foreach(Wear effect in Enum.GetValues(typeof(Wear))){
                if(effect==Wear.Rust&&r.classification!=SurfaceClass.Metal)continue;
                if(effect==Wear.Peel&&!r.painted&&!r.Imported)continue;
                if(effect==Wear.Crack&&r.classification==SurfaceClass.Metal)continue;
                choices.Add(effect);
            }
            using(new HorizontalScope()){
                add=choices[Popup(Mathf.Max(0,choices.IndexOf(add)),choices.ConvertAll(x=>x.ToString()).ToArray())];
                if(GUILayout.Button("Add layer")){
                    r.layers.Add(new WearLayer{effect=add,colour=add==Wear.Moss?new Color(.24f,.32f,.12f):
                        add==Wear.Rust?new Color(.57f,.22f,.1f):add==Wear.Dust||add==Wear.Scratch?Color.gray:new Color(.17f,.14f,.12f)});
                    Queue();
                }
            }
            for(int i=0;i<r.layers.Count;i++){
                var l=r.layers[i];
                using(new HorizontalScope()){
                    LabelField(l.effect.ToString(),EditorStyles.boldLabel);
                    if(GUILayout.Button("Remove")){r.layers.RemoveAt(i);Queue();break;}
                }
                l.amount=SuiteNavigation.Slider("Amount",l.amount,0,1);l.intensity=SuiteNavigation.Slider("Intensity",l.intensity,0,1);
                l.distribution=SuiteNavigation.Slider("Distribution",l.distribution,0,1);l.scale=SuiteNavigation.IntSlider("Scale",l.scale,1,100);
                l.variation=IntField("Seed offset",l.variation);l.colour=ColorField("Colour",l.colour);
            }
            Space();LabelField("Surface and relief",EditorStyles.boldLabel);
            r.packed=Toggle("Pack M / S / AO",r.packed);
            if(r.packed){
                if(r.Imported&&r.surfaceMap)HelpBox("The supplied surface map sets metallic, smoothness and occlusion.",MessageType.Info);
                else{
                    r.metallic=SuiteNavigation.Slider("Metallic",r.metallic,0,1);
                    b.smoothness=SuiteNavigation.Slider("Smoothness",b.smoothness,0,1);
                }
            }
            if(r.packed)r.ao=SuiteNavigation.Slider("Occlusion",r.ao,0,1);
            EditorGUILayout.Space();
            LabelField("Normal Mapping",EditorStyles.boldLabel);
            if(GUILayout.Button("Reset normal settings")){r.depth=0;r.fine=1;r.radius=0;b.normalStrength=1;Queue();}
            if(r.normal)b.normalStrength=SuiteNavigation.Slider("Normal strength",b.normalStrength,0,5);
            r.normal=Toggle("Normal map",r.normal);
            if(r.normal||r.saveHeight){
                LabelField(r.Imported?(r.heightMap?"Imported height":"Estimated from luminance"):"Procedural height");
                r.invertHeight=Toggle("Invert height",r.invertHeight);
                r.flipY=Toggle("Flip normal Y",r.flipY);
                r.depth=SuiteNavigation.Slider("Broad depth",r.depth,0,4);r.fine=SuiteNavigation.Slider("Fine detail",r.fine,0,4);
                r.radius=SuiteNavigation.IntSlider("Detail radius",r.radius,0,12);r.smoothing=SuiteNavigation.IntSlider("Smoothing",r.smoothing,0,5);
                if(r.Imported&&r.normalMap)r.blend=SuiteNavigation.Slider("Add relief",r.blend,0,1);
            }
            r.saveHeight=Toggle("Export height",r.saveHeight);
            if(!r.Imported){
                if(GUILayout.Button("Square resolution")){
                    var menu=new GenericMenu();
                    foreach(int n in new[]{128,256,512,1024,2048})menu.AddItem(new GUIContent(n.ToString()),false,()=>{r.width=r.height=n;Queue();});
                    menu.ShowAsContext();
                }
                r.width=Mathf.Clamp(DelayedIntField("Width",r.width),16,4096);
                r.height=Mathf.Clamp(DelayedIntField("Height",r.height),16,4096);
            }
            if(EditorGUI.EndChangeCheck())Queue();
            if(!r.packed){
                r.metallic=SuiteNavigation.Slider("Metallic",r.metallic,0,1);
                b.smoothness=SuiteNavigation.Slider("Smoothness",b.smoothness,0,1);
            }

            EditorGUI.BeginChangeCheck();
            r.emissionEnabled=EditorGUILayout.Toggle("Emission Enabled",r.emissionEnabled);
            r.emissionIntensity=Mathf.Max(0,EditorGUILayout.FloatField("Emission intensity",r.emissionIntensity));
            r.emission=ColorField("Emission tint",r.emission);
            if(EditorGUI.EndChangeCheck()&&flat){DestroyImmediate(flat);flat=null;}
        }
        Texture2D Flat(){
            if(flat)return flat;
            if(map==LabMap.Albedo)return colour;
            if(map==LabMap.Normal)return normal;
            if(map==LabMap.Surface)return surface;
            if(map==LabMap.Height)return flat=Texture(bake.height,true);
            var pixels=new Color32[bake.w*bake.h];
            for(int i=0;i<pixels.Length;i++){
                var s=bake.surface[i];
                byte v=map==LabMap.Alpha?bake.colour[i].a:map==LabMap.Metallic?s.r:map==LabMap.Smoothness?s.g:s.b;
                if(map==LabMap.Emission)pixels[i]=(Color)bake.colour[i]*r.emission;
                else pixels[i]=new Color32(v,v,v,255);
            }
            return flat=Texture(pixels,true);
        }
        void Preview(){
            view=SuiteNavigation.Row(view,new[]{"Flat","Plane","Sphere","Cube","Mesh"},24);
            if(view==0){
                var next=(LabMap)EnumPopup(map);
                if(next!=map){map=next;if(flat)DestroyImmediate(flat);flat=null;}
            }else{
                if(view==4)model=(Mesh)ObjectField(model,typeof(Mesh),false);
                light=Popup(light,new[]{"Neutral","Day","Night","Sodium","World globals"});
                angle=SuiteNavigation.Slider("Light angle",angle,-180,180);
                if(view==1||view==3){
                    previewAspect=Popup("Preview proportions",previewAspect,new[]{"Square","Texture ratio","Custom ratio"});
                    if(previewAspect==2){
                        customAspect=Vector2Field("Width : height",customAspect);
                        customAspect.x=Mathf.Clamp(customAspect.x,.05f,20);customAspect.y=Mathf.Clamp(customAspect.y,.05f,20);
                    }
                    if(previewAspect==1)LabelField("Texture proportions",r.width+" : "+r.height);
                }

                if(GUILayout.Button("Reset orbit and zoom")){orbit=new Vector2(25,-15);zoom=1;}
            }
            if(!string.IsNullOrEmpty(error))HelpBox(error,MessageType.Warning);
            Rect rect=GUILayoutUtility.GetRect(50,80,GUILayout.ExpandWidth(true),GUILayout.ExpandHeight(true));
            if(bake!=null)LabelField(bake.w+" × "+bake.h+" preview");
            else LabelField("Preview");
            float width=Mathf.Min(174,Mathf.Max(110,rect.width-12));
            var overlay=new Rect(rect.xMax-width-6,rect.y+6,width,104);
            var e=Event.current;
            // Give overlay controls their own hit area before viewport orbit/pan.
            if(e.type!=EventType.Repaint)DrawTiling(overlay);
            if(view!=0&&rect.Contains(e.mousePosition)&&!overlay.Contains(e.mousePosition)&&GUIUtility.hotControl==0){
                if(e.type==EventType.MouseDrag){orbit.x+=e.delta.x;orbit.y=Mathf.Clamp(orbit.y+e.delta.y,-89,89);e.Use();Repaint();}
                if(e.type==EventType.ScrollWheel){zoom=Mathf.Clamp(zoom*Mathf.Exp(e.delta.y*.05f),.4f,4);e.Use();Repaint();}
            }
            if(e.type!=EventType.Repaint)return;
            if(rect.width>=2&&rect.height>=2)RenderPreview(rect);
            DrawTiling(overlay);
        }
        void DrawTiling(Rect area){
            if(Event.current.type==EventType.Repaint)EditorGUI.DrawRect(area,new Color(.18f,.18f,.18f,.95f));
            GUI.Box(area,GUIContent.none,EditorStyles.helpBox);
            EditorGUI.LabelField(new Rect(area.x+6,area.y+3,area.width-12,18),"Preview tiling",EditorStyles.miniBoldLabel);
            float old=EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth=16;
            try{
                float x=EditorGUI.Slider(new Rect(area.x+6,area.y+24,area.width-12,18),"X",repeat.x,.1f,2f);
                float y=EditorGUI.Slider(new Rect(area.x+6,area.y+44,area.width-12,18),"Y",repeat.y,.1f,2f);
                if(linked){float k=!Mathf.Approximately(x,repeat.x)?x/repeat.x:y/repeat.y;
                    repeat*=Mathf.Clamp(k,.1f/Mathf.Min(repeat.x,repeat.y),2f/Mathf.Max(repeat.x,repeat.y));}
                else repeat=new Vector2(x,y);
                linked=GUI.Toggle(new Rect(area.x+6,area.y+65,area.width*.5f,20),linked,"Link");
                if(GUI.Button(new Rect(area.xMax-62,area.y+65,56,20),"Reset"))repeat=Vector2.one;
                EditorGUI.LabelField(new Rect(area.x+6,area.y+85,area.width-12,15),"Preview only",EditorStyles.miniLabel);
            }finally{EditorGUIUtility.labelWidth=old;}
        }
        void RenderPreview(Rect rect){
            if(bake==null||!colour)return;
            if(view==0){
                var t=Flat();
                if(t){
                    float ratio=(float)t.width/t.height;
                    var size=new Vector2(Mathf.Min(rect.width,rect.height*ratio),Mathf.Min(rect.height,rect.width/ratio));
                    GUI.DrawTextureWithTexCoords(new Rect(rect.center-size*.5f,size),t,new Rect(Vector2.zero,repeat),false);
                }
                else GUI.Label(rect,"Enable normal generation to inspect this map.");
                return;
            }
            var mesh=view==4?model:Resources.GetBuiltinResource<Mesh>(view==1?"Quad.fbx":view==2?"Sphere.fbx":"Cube.fbx");
            if(!mesh||!MaterialLabAssets.World){GUI.Label(rect,"Select a mesh with UVs. Check the World shader.");return;}
            if(preview==null)preview=new PreviewRenderUtility();
            if(!mat)mat=new Material(MaterialLabAssets.World){hideFlags=HideFlags.HideAndDontSave};
            MaterialLabAssets.Apply(mat,r,colour,normal,r.packed?surface:null);
            mat.SetTextureScale("_BaseMap",repeat);
            float a=angle*Mathf.Deg2Rad;
            mat.SetVector("_LabLight",new Vector4(Mathf.Sin(a),.55f,-Mathf.Cos(a),light==2?.18f:1));
            mat.SetVector("_LabPreview",light==4?Vector4.zero:light==2?new Vector4(1,.15f,.21f,.4f):
                light==3?new Vector4(1,1,.49f,.14f):light==1?new Vector4(1,1,.96f,.88f):Vector4.one);
            var cam=preview.camera;
            cam.transform.SetPositionAndRotation(new Vector3(0,0,-3*zoom),Quaternion.identity);
            cam.nearClipPlane=.01f;cam.farClipPlane=30;cam.fieldOfView=34;
            Vector3 proportions=Vector3.one;
            if((view==1||view==3)&&previewAspect!=0){
                float ratio=previewAspect==1?r.width/(float)Mathf.Max(1,r.height):customAspect.x/Mathf.Max(.05f,customAspect.y);
                ratio=Mathf.Clamp(ratio,.025f,40);
                proportions=new Vector3(ratio,1,view==3?ratio:1);
            }
            var size3=Vector3.Scale(mesh.bounds.size,proportions);
            var transform=Matrix4x4.TRS(Vector3.zero,Quaternion.Euler(orbit.y,orbit.x,0),
                proportions*(1.25f/Mathf.Max(.001f,Mathf.Max(size3.x,size3.y,size3.z))))*
                Matrix4x4.Translate(-mesh.bounds.center);
            preview.BeginPreview(rect,GUIStyle.none);
            Texture result;
            try{
                for(int i=0;i<mesh.subMeshCount;i++)preview.DrawMesh(mesh,transform,mat,i);
                preview.Render(true);
            }finally{result=preview.EndPreview();}
            GUI.DrawTexture(rect,result,ScaleMode.StretchToFill,false);
        }
    }
}
