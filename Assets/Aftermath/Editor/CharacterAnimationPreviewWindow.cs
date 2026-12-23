using System.Linq;
using System.Collections.Generic;
using UnityEngine.Playables;
using UnityEngine.Animations;
using UnityEditor.Animations;
using UnityEditor;
using UnityEngine;
using Aftermath.BuildingWorkshop.Editor;

namespace Aftermath.Prototype
{
    internal sealed class CharacterAnimationPreviewWindow : EditorWindow
    {
        private enum PreviewMode { Profile, SheetAsImported, AllFourSheetRows, Humanoid3D }

        private static readonly string[] Directions = { "S", "SE", "E", "NE", "N", "NW", "W", "SW" };
        private static readonly Color GroundColor = new Color(.3f, .78f, 1f, .8f);
        private static readonly Vector2 SurvivorAnchor = new Vector2(.5f, .035f);

        [SerializeField] private PreviewMode mode=PreviewMode.Humanoid3D;
        [SerializeField] private CharacterVisualProfile profile;
        [SerializeField] private Texture2D sheet;
        [SerializeField] private int direction;
        [SerializeField] private int frame;
        [SerializeField] private bool idle;
        [SerializeField] private bool onionSkin;
        [SerializeField] private bool guides = true;
        [SerializeField] private float speed = 1f;

        private CharacterVisualProfile.DirectionFrames[] sheetFrames;
        private string sheetError;
        private bool playing;
        private double playbackStart;
        private int startingFrame;
        private Vector2 scroll;

        [MenuItem("Window/Aftermath Utilities/Characters/Animation Preview", false, 15)]
        private static void Open()
        {
            var window = GetWindow<CharacterAnimationPreviewWindow>("Character Lab");
            window.minSize = new Vector2(400f, 460f);
            window.UseSelection();
        }

        [MenuItem("Window/Aftermath Utilities/Characters/Character Lab", false, 14)]
        private static void OpenLab()=>WorkshopWindow.Navigate(WorkshopWindow.Page.Characters);
        internal WorkshopWindow host;
        void RefreshPreview(){if(host)host.Repaint();else Repaint();}
        internal void PausePreview(){humanoidPlaying=false;playing=false;float native=calibratedSpeed;bool hadMeasure=measured;ReleaseHumanoid();calibratedSpeed=native;measured=hadMeasure;}
        internal void DrawInSuite(){
            mode=PreviewMode.Humanoid3D;
            using(var view=new EditorGUILayout.ScrollViewScope(scroll)){
                scroll=view.scrollPosition;
                DrawCharacterLibrary();
                EditorGUILayout.Space(12);
                showAnimation=EditorGUILayout.Foldout(showAnimation,"Shared animation calibration",true,EditorStyles.foldoutHeader);
                if(showAnimation)DrawHumanoid();else if(humanoidPreview!=null)PausePreview();
            }
        }

        private void OnEnable()
        {
            ReloadSheet();
            EditorApplication.update += UpdatePlayback;
            EditorApplication.projectChanged += RefreshAssets;
        }

        private void OnDisable()
        {
            EditorApplication.update -= UpdatePlayback;
            EditorApplication.projectChanged -= RefreshAssets;
            ReleaseHumanoid();
        }

        private void UseSelection()
        {
            var selected = Selection.activeObject;
            if(selected is HumanoidCharacterCalibration calibration){
                ReleaseHumanoid();humanoidModel=calibration.model;humanoidClip=calibration.clip;humanoidController=calibration.controller;
                modelScale=calibration.scale;modelYaw=calibration.yaw;calibratedSpeed=calibration.nativeSpeed;authoringPool=calibration.pool;mode=PreviewMode.Humanoid3D;
            }else if(selected is GameObject model){humanoidModel=model;mode=PreviewMode.Humanoid3D;ReleaseHumanoid();}
            else if(selected is AnimationClip clip){humanoidClip=clip;mode=PreviewMode.Humanoid3D;ReleaseHumanoid();}
            else if (selected is CharacterVisualProfile visualProfile)
            {
                profile = visualProfile;
                mode = PreviewMode.Profile;
            }
            else if (selected is Texture2D || selected is Sprite)
            {
                sheet = AssetDatabase.LoadAssetAtPath<Texture2D>(AssetDatabase.GetAssetPath(selected));
                mode = PreviewMode.SheetAsImported;
                ReloadSheet();
            }
            ResetPlayback();
        }

        private void RefreshAssets()
        {
            ReloadSheet();
            ResetPlayback();
            if(humanoidPreview!=null&&!previewAnimator)ReleaseHumanoid();
            RefreshPreview();
        }

        private void ReloadSheet()
        {
            sheetFrames = null;
            sheetError = null;
            if (sheet == null) return;
            var sprites = AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GetAssetPath(sheet))
                .OfType<Sprite>().ToArray();
            CharacterProfileBuilder.TryMap(sprites, out sheetFrames, out sheetError);
        }

        private CharacterVisualProfile.DirectionFrames CurrentDirection
        {
            get
            {
                var directions = mode == PreviewMode.Profile ? (profile == null ? null : profile.directions) : sheetFrames;
                return directions != null && direction < directions.Length ? directions[direction] : null;
            }
        }

        private int FrameCount(CharacterVisualProfile.DirectionFrames data)
        {
            if (data == null) return 0;
            if (idle) return data.idle == null ? 0 : 1;
            int count = data.walk?.Length ?? 0;
            return mode == PreviewMode.AllFourSheetRows ? count + 1 : count;
        }

        private Sprite GetFrame(CharacterVisualProfile.DirectionFrames data, int index)
        {
            if (idle) return data.idle;
            if (mode != PreviewMode.AllFourSheetRows) return data.walk[index];
            return index == 0 ? data.idle : data.walk[index - 1];
        }

        private void ResetPlayback()
        {
            frame = 0;
            RestartClock();
        }

        private void RestartClock()
        {
            playbackStart = EditorApplication.timeSinceStartup;
            startingFrame = frame;
        }

        private void UpdatePlayback()
        {
            if(mode==PreviewMode.Humanoid3D){
                double now=EditorApplication.timeSinceStartup;float dt=(float)System.Math.Min(.1,System.Math.Max(0,now-humanoidTick));humanoidTick=now;
                if(humanoidPlaying&&previewAnimator&&humanoidClip&&humanoidClip.length>0){humanoidTime=Mathf.Repeat(humanoidTime+dt*HumanoidRate,humanoidClip.length);groundTravel+=dt*targetSpeed;RefreshPreview();}
                return;
            }
            if (!playing || idle) return;
            int count = FrameCount(CurrentDirection);
            if (count < 2) return;
            float fps = mode == PreviewMode.Profile && profile != null ? profile.walkFramesPerSecond : 10f;
            double elapsed = (EditorApplication.timeSinceStartup - playbackStart) * Mathf.Max(.1f, fps) * speed;
            int next = (startingFrame + (int)(elapsed % count)) % count;
            if (next == frame) return;
            frame = next;
            RefreshPreview();
        }

        private void OnGUI()
        {
            using (var view = new EditorGUILayout.ScrollViewScope(scroll))
            {
                scroll = view.scrollPosition;
                EditorGUI.BeginChangeCheck();
                mode=(PreviewMode)EditorGUILayout.EnumPopup("Preview source",mode);
                if(EditorGUI.EndChangeCheck()){ReleaseHumanoid();ResetPlayback();}
                if(mode==PreviewMode.Humanoid3D){DrawHumanoid();return;}
                DrawSource();
                direction = Mathf.Clamp(direction, 0, Directions.Length - 1);
                int nextDirection = GUILayout.Toolbar(direction, Directions);
                if (nextDirection != direction)
                {
                    direction = nextDirection;
                    ResetPlayback();
                }
                var data = CurrentDirection;
                int count = FrameCount(data);
                if (count == 0)
                {
                    EditorGUILayout.HelpBox(SourceMessage(), MessageType.Info);
                    return;
                }
                frame = Mathf.Clamp(frame, 0, count - 1);
                DrawPlayback(count);
                var sprite = GetFrame(data, frame);
                var canvas = GUILayoutUtility.GetRect(100f, 285f, GUILayout.ExpandWidth(true));
                DrawPreview(canvas, data, sprite, count);
                DrawPoseStrip(data, count);
                if (sprite != null)
                {
                    Vector2 anchor = Anchor(sprite);
                    EditorGUILayout.LabelField(sprite.name, EditorStyles.boldLabel);
                    EditorGUILayout.LabelField(
                        $"Slice {sprite.rect.width:0} × {sprite.rect.height:0} px    |    Ground anchor {anchor.x:0.##}, {anchor.y:0.##} px from bottom left");
                }
            }
        }

        private string SourceMessage()
        {
            if (mode == PreviewMode.Profile)
                return profile == null ? "Choose a Character Visual Profile." : "No frames assigned for this direction and pose.";
            return sheetError ?? "Choose a sprite sheet sliced into eight columns and four rows.";
        }

        private void DrawSource()
        {
            EditorGUI.BeginChangeCheck();
            if (mode == PreviewMode.Profile)
                profile = (CharacterVisualProfile)EditorGUILayout.ObjectField("Profile", profile, typeof(CharacterVisualProfile), false);
            else
                sheet = (Texture2D)EditorGUILayout.ObjectField("Sprite sheet", sheet, typeof(Texture2D), false);
            if (EditorGUI.EndChangeCheck())
            {
                if (mode != PreviewMode.Profile) idle = false;
                ReloadSheet();
                ResetPlayback();
            }
            if (GUILayout.Button("Load Project Selection")) UseSelection();
            if (mode != PreviewMode.Profile)
                EditorGUILayout.HelpBox(
                    mode == PreviewMode.SheetAsImported
                        ? "The profile importer uses row 1 for idle and rows 2–4 for walking."
                        : "Comparison preview loops rows 1–4 and uses the custom pivot for Male_Walk_8x4.",
                    MessageType.Info);
        }

        private void DrawPlayback(int count)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                string[] poses = { "Walk", "Idle" };
                using (new EditorGUI.DisabledScope(mode == PreviewMode.AllFourSheetRows))
                {
                    bool nextIdle = GUILayout.Toolbar(idle ? 1 : 0, poses, GUILayout.Width(110f)) == 1;
                    if (nextIdle != idle)
                    {
                        idle = nextIdle;
                        ResetPlayback();
                        GUIUtility.ExitGUI();
                    }
                }
                using (new EditorGUI.DisabledScope(idle || count < 2))
                {
                    if (GUILayout.Button(playing ? "Pause" : "Play", GUILayout.Width(62f)))
                    {
                        playing = !playing;
                        RestartClock();
                    }
                    if (GUILayout.Button("◀", GUILayout.Width(29f))) SetFrame((frame + count - 1) % count);
                    if (GUILayout.Button("▶", GUILayout.Width(29f))) SetFrame((frame + 1) % count);
                }
                onionSkin = GUILayout.Toggle(onionSkin, "Previous pose");
                guides = GUILayout.Toggle(guides, "Guides");
            }
            float nextSpeed = EditorGUILayout.Slider("Playback speed", speed, .1f, 2f);
            if (!Mathf.Approximately(speed, nextSpeed))
            {
                speed = nextSpeed;
                RestartClock();
            }
        }

        private void SetFrame(int index)
        {
            playing = false;
            frame = index;
            RestartClock();
        }

        private Vector2 Anchor(Sprite sprite)
        {
            if (mode == PreviewMode.Profile && profile.useSpritePivots) return sprite.pivot;
            Vector2 normalized = SurvivorAnchor;
            if (mode == PreviewMode.Profile) normalized = profile.footAnchor;
            if (mode == PreviewMode.AllFourSheetRows) normalized = new Vector2(.5f, .0625f);
            return new Vector2(Mathf.Clamp01(normalized.x) * sprite.rect.width,
                Mathf.Clamp01(normalized.y) * sprite.rect.height);
        }

        private void DrawPreview(Rect area, CharacterVisualProfile.DirectionFrames data, Sprite sprite, int count)
        {
            EditorGUI.DrawRect(area, new Color(.15f, .17f, .19f));
            if (sprite == null)
            {
                GUI.Label(area, "Missing sprite in this frame", EditorStyles.centeredGreyMiniLabel);
                return;
            }
            var reference = mode == PreviewMode.Profile && profile.directions?.Length > 0
                ? profile.directions[0]?.idle : data.idle;
            if (reference == null) reference = sprite;
            float screenPixelsPerUnit = Mathf.Min(area.width * .78f / reference.rect.width,
                area.height * .77f / reference.rect.height) * reference.pixelsPerUnit;
            var origin = new Vector2(area.center.x, area.yMax - area.height * .13f);

            GUI.BeginGroup(area);
            var localOrigin = origin - area.position;
            if (onionSkin && count > 1)
                DrawPose(GetFrame(data, (frame + count - 1) % count), localOrigin, screenPixelsPerUnit, .32f);
            DrawPose(sprite, localOrigin, screenPixelsPerUnit, 1f);
            if (guides)
            {
                EditorGUI.DrawRect(new Rect(0, localOrigin.y, area.width, 1), GroundColor);
                EditorGUI.DrawRect(new Rect(localOrigin.x, localOrigin.y - 9, 1, 18), GroundColor);
            }
            GUI.EndGroup();
        }

        private void DrawPose(Sprite sprite, Vector2 origin, float screenPixelsPerUnit, float opacity)
        {
            if (sprite == null) return;
            float zoom = screenPixelsPerUnit / sprite.pixelsPerUnit;
            var anchor = Anchor(sprite);
            var dest = new Rect(origin.x - anchor.x * zoom,
                origin.y - (sprite.rect.height - anchor.y) * zoom, sprite.rect.width * zoom, sprite.rect.height * zoom);
            DrawSprite(sprite, dest, opacity);
        }

        private static void DrawSprite(Sprite sprite, Rect dest, float opacity)
        {
            if (Event.current.type != EventType.Repaint) return;
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(AssetDatabase.GetAssetPath(sprite));
            if (texture == null) return;
            var rect = sprite.rect;
            var uv = new Rect(rect.x / texture.width, rect.y / texture.height,
                rect.width / texture.width, rect.height / texture.height);
            var previousColor = GUI.color;
            GUI.color = new Color(1, 1, 1, opacity);
            GUI.DrawTextureWithTexCoords(dest, texture, uv, true);
            GUI.color = previousColor;
        }

        private void DrawPoseStrip(CharacterVisualProfile.DirectionFrames data, int count)
        {
            EditorGUILayout.LabelField(idle ? "Idle pose" : "Walk frames in playback order", EditorStyles.miniBoldLabel);
            for (int first = 0; first < count; first += 6)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    for (int index = first; index < Mathf.Min(first + 6, count); index++)
                    {
                        var box = GUILayoutUtility.GetRect(50f, 67f, GUILayout.ExpandWidth(true));
                        if (GUI.Button(box, GUIContent.none)) SetFrame(index);
                        var sprite = GetFrame(data, index);
                        if (sprite != null)
                        {
                            float scale = Mathf.Min((box.width - 6f) / sprite.rect.width, 45f / sprite.rect.height);
                            var image = new Rect(box.center.x - sprite.rect.width * scale / 2, box.y + 3,
                                sprite.rect.width * scale, sprite.rect.height * scale);
                            DrawSprite(sprite, image, 1f);
                        }
                        if (index == frame) EditorGUI.DrawRect(new Rect(box.x, box.yMax - 2, box.width, 2), GroundColor);
                        GUI.Label(new Rect(box.x, box.yMax - 19, box.width, 16),
                            idle ? "Idle" : (index + 1).ToString(), EditorStyles.centeredGreyMiniLabel);
                    }
                }
            }
        }
        [SerializeField] GameObject humanoidModel;
        [SerializeField] AnimationClip humanoidClip;
        [SerializeField] RuntimeAnimatorController humanoidController;
        [SerializeField] float modelScale=1,modelYaw,targetSpeed=1.5f,humanoidTime,calibratedSpeed;
        [SerializeField] bool matchSpeed=true,gameplayView,showContacts=true;
        PreviewRenderUtility humanoidPreview;
        GameObject previewModel;
        Animator previewAnimator;
        PlayableGraph humanoidGraph;
        AnimationClipPlayable clipPlayable;
        Mesh groundMesh;Material groundMaterial;
        Bounds modelBounds;
        bool humanoidPlaying,measured;
        double humanoidTick;
        float groundTravel;
        Vector2 orbit=new Vector2(30,30);
        string analysisMessage="";
        float HumanoidRate=>matchSpeed&&calibratedSpeed>.02f?Mathf.Clamp(targetSpeed/calibratedSpeed,.05f,4):Mathf.Max(.05f,speed);
        void ReleaseHumanoid(){
            humanoidPlaying=false;
            if(humanoidGraph.IsValid())humanoidGraph.Destroy();
            if(humanoidPreview!=null){humanoidPreview.Cleanup();humanoidPreview=null;}
            if(groundMesh)DestroyImmediate(groundMesh);if(groundMaterial)DestroyImmediate(groundMaterial);
            groundMesh=null;groundMaterial=null;previewModel=null;previewAnimator=null;measured=false;calibratedSpeed=0;
        }
        bool EnsureHumanoid(){
            if(humanoidPreview!=null)return previewAnimator!=null;
            if(!humanoidModel||!humanoidClip)return false;
            try{
                humanoidPreview=new PreviewRenderUtility();
                previewModel=new GameObject("Character Lab model"){hideFlags=HideFlags.HideAndDontSave};
                previewModel.transform.SetPositionAndRotation(Vector3.zero,Quaternion.Euler(0,modelYaw,0));
                previewModel.transform.localScale=Vector3.one*Mathf.Max(.01f,modelScale);
                Instantiate(humanoidModel,previewModel.transform,false);
                foreach(var behaviour in previewModel.GetComponentsInChildren<MonoBehaviour>(true))behaviour.enabled=false;
                humanoidPreview.AddSingleGO(previewModel);
                previewAnimator=previewModel.GetComponentsInChildren<Animator>(true).FirstOrDefault(a=>a.avatar&&a.avatar.isValid&&a.avatar.isHuman);
                if(!previewAnimator){
                    var avatar=AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GetAssetPath(humanoidModel)).OfType<Avatar>().FirstOrDefault(a=>a.isValid&&a.isHuman);
                    if(avatar){previewAnimator=previewModel.GetComponentInChildren<Animator>(true);if(!previewAnimator)previewAnimator=previewModel.transform.GetChild(0).gameObject.AddComponent<Animator>();previewAnimator.avatar=avatar;}
                }
                if(!previewAnimator||!previewAnimator.avatar||!previewAnimator.avatar.isValid||!previewAnimator.avatar.isHuman){
                    analysisMessage="No valid Humanoid Avatar. Select the source FBX, set Rig > Animation Type to Humanoid, configure the Avatar and Apply. Then retry.";previewAnimator=null;return false;
                }
                previewAnimator.runtimeAnimatorController=null;previewAnimator.applyRootMotion=false;previewAnimator.cullingMode=AnimatorCullingMode.AlwaysAnimate;
                humanoidGraph=PlayableGraph.Create("Aftermath Character Lab");humanoidGraph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                clipPlayable=AnimationClipPlayable.Create(humanoidGraph,humanoidClip);clipPlayable.SetApplyFootIK(false);
                var output=AnimationPlayableOutput.Create(humanoidGraph,"Humanoid preview",previewAnimator);output.SetSourcePlayable(clipPlayable);humanoidGraph.Play();
                SampleHumanoid(0);
                var renderers=previewModel.GetComponentsInChildren<Renderer>(true);
                if(renderers.Length==0){analysisMessage="No rendered model found.";previewAnimator=null;return false;}
                modelBounds=renderers[0].bounds;foreach(var r in renderers)modelBounds.Encapsulate(r.bounds);
                var cam=humanoidPreview.camera;cam.clearFlags=CameraClearFlags.Color;cam.backgroundColor=new Color(.15f,.17f,.19f);cam.orthographic=true;
                humanoidPreview.lights[0].intensity=1.2f;humanoidPreview.lights[0].transform.rotation=Quaternion.Euler(40,35,0);
                humanoidPreview.lights[1].intensity=.7f;humanoidPreview.ambientColor=Color.gray;
                groundMesh=new Mesh{name="Character Lab ground guide"};
                var vertices=new List<Vector3>();var triangles=new List<int>();
                void Strip(float a,float b,float c,float d){
                    int index=vertices.Count;vertices.AddRange(new[]{new Vector3(a,0,b),new Vector3(a,0,d),new Vector3(c,0,d),new Vector3(c,0,b)});
                    triangles.AddRange(new[]{index,index+1,index+2,index,index+2,index+3});
                }
                for(int i=-10;i<=10;i++){float q=i*.25f;Strip(q-.004f,-2.5f,q+.004f,2.5f);Strip(-2.5f,q-.004f,2.5f,q+.004f);}
                groundMesh.SetVertices(vertices);groundMesh.SetTriangles(triangles,0);groundMesh.RecalculateNormals();
                var shader=Shader.Find("Universal Render Pipeline/Unlit")??Shader.Find("Unlit/Color");
                if(shader)groundMaterial=new Material(shader){color=new Color(.25f,.42f,.44f),hideFlags=HideFlags.HideAndDontSave};
                analysisMessage="Valid Humanoid avatar. Analyse a locomotion clip.";
                return true;
            }catch(System.Exception e){ReleaseHumanoid();analysisMessage=e.Message;return false;}
        }
        void SampleHumanoid(float t){
            if(!humanoidGraph.IsValid())return;
            clipPlayable.SetTime(Mathf.Clamp(t,0,humanoidClip.length));humanoidGraph.Evaluate(0);
            // Simulation drives translation. Keep the sampled character in place.
            previewModel.transform.SetPositionAndRotation(Vector3.zero,Quaternion.Euler(0,modelYaw,0));
        }
        Transform Foot(HumanBodyBones bone)=>previewAnimator?previewAnimator.GetBoneTransform(bone):null;
        void AnalyseHumanoid(){
            if(!EnsureHumanoid()||humanoidClip.length<=0)return;
            var left=Foot(HumanBodyBones.LeftFoot);var right=Foot(HumanBodyBones.RightFoot);
            if(!left||!right){analysisMessage="Both Humanoid foot bones are required.";return;}
            int samples=Mathf.Clamp(Mathf.CeilToInt(humanoidClip.length*60),12,360);
            var l=new Vector3[samples+1];var r=new Vector3[samples+1];float minL=float.MaxValue,minR=float.MaxValue;
            float dt=humanoidClip.length/samples;
            for(int i=0;i<=samples;i++){
                SampleHumanoid(i*dt);l[i]=left.position;r[i]=right.position;minL=Mathf.Min(minL,l[i].y);minR=Mathf.Min(minR,r[i].y);
            }
            var velocities=new List<float>();
            void Contact(Vector3[] samplesFeet,float floor){
                for(int k=1;k<samplesFeet.Length;k++){
                    var a=samplesFeet[k-1];var b=samplesFeet[k];var v=(b-a)/dt;
                    float tolerance=Mathf.Max(.025f,modelBounds.size.y*.045f);
                    if((a.y+b.y)*.5f<=floor+tolerance&&Mathf.Abs(v.y)<.6f&&v.z<-.04f)velocities.Add(-v.z);
                }
            }
            Contact(l,minL);Contact(r,minR);velocities.Sort();
            float rootSpeed=new Vector2(humanoidClip.averageSpeed.x,humanoidClip.averageSpeed.z).magnitude*Mathf.Max(.01f,modelScale);
            calibratedSpeed=rootSpeed>.05f?rootSpeed:velocities.Count>=4?velocities[velocities.Count/2]:0;
            measured=true;
            analysisMessage=rootSpeed>.05f?"Root displacement / duration (scaled to model).":velocities.Count>=4?
                "Estimated from "+velocities.Count+" low, backward-moving foot samples. Check the moving grid.":"No reliable stance samples. Check forward yaw, clip and avatar; enter speed manually.";
            SampleHumanoid(humanoidTime);
        }
        [SerializeField] CharacterLibrary library;
        [SerializeField] CharacterPool authoringPool;
        [SerializeField] bool showAnimation=true;
        [SerializeField] int poolTab;
        GameObject pendingPrefab;
        static Color PoolColor(int i)=>Color.HSVToRGB(Mathf.Repeat(.57f+i*.618034f,1),.53f,.82f);
        void SaveLibrary(){EditorUtility.SetDirty(library);AssetDatabase.SaveAssets();}
        void DrawCharacterLibrary(){
            var game=Object.FindFirstObjectByType<AftermathGame>(FindObjectsInactive.Include);
            if(!library&&game&&game.characterLibrary)library=game.characterLibrary;
            library=(CharacterLibrary)EditorGUILayout.ObjectField("Character library",library,typeof(CharacterLibrary),false);
            using(new EditorGUILayout.HorizontalScope()){
                if(GUILayout.Button("Create library")){
                    string path=EditorUtility.SaveFilePanelInProject("Create character library","CharacterLibrary","asset","Choose library location.");
                    if(!string.IsNullOrEmpty(path)){library=CreateInstance<CharacterLibrary>();AssetDatabase.CreateAsset(library,path);SaveLibrary();}
                }
                using(new EditorGUI.DisabledScope(!library||!game||EditorApplication.isPlaying))
                    if(GUILayout.Button(game&&game.characterLibrary==library?"Assigned to scene":"Assign library to scene")){
                        Undo.RecordObject(game,"Assign character library");game.characterLibrary=library;EditorUtility.SetDirty(game);UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(game.gameObject.scene);
                    }
            }
            if(!library){EditorGUILayout.HelpBox("Create or select a library to populate the three prefab pools.",MessageType.Info);return;}
            if(game&&game.characterLibrary!=library)EditorGUILayout.HelpBox("Assign this library to the scene to spawn from its pools.",MessageType.Warning);
            if(library.characters!=null&&library.characters.Count>0){
                EditorGUILayout.HelpBox("Existing calibration assets can be imported into the prefab list without changing their saved IDs or weights.",MessageType.Info);
                if(GUILayout.Button("Import existing character entries")){
                    Undo.RecordObject(library,"Import legacy character entries");
                    if(library.prefabs==null)library.prefabs=new List<CharacterPoolEntry>();
                    foreach(var c in library.characters){
                        if(!c||!c.model)continue;
                        var entry=CharacterPoolEntry.FromCalibration(c);
                        if(string.IsNullOrEmpty(entry.characterId))entry.characterId=AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(c));
                        if(!string.IsNullOrEmpty(entry.characterId)&&!library.prefabs.Exists(e=>e!=null&&e.pool==entry.pool&&e.characterId==entry.characterId))library.prefabs.Add(entry);
                    }
                    library.characters.Clear();SaveLibrary();
                }
            }
            int next=GUILayout.Toolbar(poolTab,new[]{"Zombies","Male survivors","Female survivors"});
            if(next!=poolTab){poolTab=next;pendingPrefab=null;}
            var pool=(CharacterPool)poolTab;
            if(library.prefabs==null)return;
            var rows=library.prefabs.Where(e=>e!=null&&e.pool==pool).ToList();
            float total=rows.Where(e=>e.model).Sum(e=>Mathf.Max(0,e.spawnWeight));
            Rect bar=GUILayoutUtility.GetRect(1,22,GUILayout.ExpandWidth(true));
            EditorGUI.DrawRect(bar,new Color(.18f,.18f,.18f));
            float x=bar.x;
            if(total>0)for(int i=0;i<rows.Count;i++){
                var e=rows[i];if(!e.model||e.spawnWeight<=0)continue;
                float width=bar.width*e.spawnWeight/total;
                var segment=new Rect(x,bar.y,width,bar.height);EditorGUI.DrawRect(segment,PoolColor(i));
                if(width>65)GUI.Label(segment,new GUIContent(e.model.name+" "+(100*e.spawnWeight/total).ToString("0")+"%",e.model.name),EditorStyles.miniLabel);
                x+=width;
            }
            if(total<=0)GUI.Label(bar,"No weighted prefabs — scene fallback",EditorStyles.centeredGreyMiniLabel);
            for(int i=0;i<rows.Count;i++){
                var e=rows[i];
                using(new EditorGUILayout.HorizontalScope()){
                    var swatch=GUILayoutUtility.GetRect(9,36,GUILayout.Width(9));EditorGUI.DrawRect(swatch,PoolColor(i));
                    var thumb=e.model?(AssetPreview.GetAssetPreview(e.model)??AssetPreview.GetMiniThumbnail(e.model)):null;
                    GUILayout.Label(thumb,GUILayout.Width(38),GUILayout.Height(38));
                    using(new EditorGUILayout.VerticalScope()){
                        EditorGUILayout.LabelField(e.model?e.model.name:"Missing prefab",EditorStyles.boldLabel);
                        EditorGUI.BeginChangeCheck();
                        float weight=EditorGUILayout.Slider("Weight",Mathf.Max(0,e.spawnWeight),0,Mathf.Max(10,e.spawnWeight));
                        if(EditorGUI.EndChangeCheck()){Undo.RecordObject(library,"Change character spawn weight");e.spawnWeight=weight;EditorUtility.SetDirty(library);}
                    }
                    GUILayout.Label(total>0&&e.model?(100*e.spawnWeight/total).ToString("0.0")+"%":"0%",GUILayout.Width(55));
                    using(new EditorGUI.DisabledScope(!e.model))if(GUILayout.Button("Preview",GUILayout.Width(65))){
                        humanoidModel=e.model;modelScale=e.scale;modelYaw=e.yaw;ReleaseHumanoid();showAnimation=true;
                    }
                    if(GUILayout.Button("Remove",GUILayout.Width(65))&&EditorUtility.DisplayDialog("Remove prefab?","Saved characters using this ID will fall back to the scene model. Set weight to zero instead to preserve their appearance.","Remove","Cancel")){
                        Undo.RecordObject(library,"Remove character prefab");library.prefabs.Remove(e);SaveLibrary();GUIUtility.ExitGUI();
                    }
                }
            }
            using(new EditorGUILayout.HorizontalScope()){
                pendingPrefab=(GameObject)EditorGUILayout.ObjectField("Add prefab",pendingPrefab,typeof(GameObject),false);
                string asset= pendingPrefab?AssetDatabase.GetAssetPath(pendingPrefab):"";
                string id=string.IsNullOrEmpty(asset)?"":AssetDatabase.AssetPathToGUID(asset);
                bool duplicate=pendingPrefab&&rows.Exists(e=>e.model==pendingPrefab||e.characterId==id);
                using(new EditorGUI.DisabledScope(string.IsNullOrEmpty(id)||duplicate))
                    if(GUILayout.Button("Add",GUILayout.Width(65))){
                        Undo.RecordObject(library,"Add character prefab");library.prefabs.Add(new CharacterPoolEntry{characterId=id,pool=pool,model=pendingPrefab});pendingPrefab=null;SaveLibrary();
                    }
            }
            if(pendingPrefab&&!pendingPrefab.GetComponentsInChildren<Animator>(true).Any(a=>a.avatar&&a.avatar.isHuman&&a.avatar.isValid))
                EditorGUILayout.HelpBox("This prefab needs an Animator with a valid Humanoid Avatar to appear in-game.",MessageType.Warning);
            using(new EditorGUI.DisabledScope(!EditorUtility.IsDirty(library)))if(GUILayout.Button("Save pool weights"))SaveLibrary();
            if(Event.current.rawType==EventType.MouseUp&&EditorUtility.IsDirty(library))SaveLibrary();
        }
        void DrawHumanoid(){
            EditorGUI.BeginChangeCheck();
            humanoidModel=(GameObject)EditorGUILayout.ObjectField("Humanoid model",humanoidModel,typeof(GameObject),false);
            humanoidClip=(AnimationClip)EditorGUILayout.ObjectField("Animation clip",humanoidClip,typeof(AnimationClip),false);
            humanoidController=(RuntimeAnimatorController)EditorGUILayout.ObjectField("Animator controller",humanoidController,typeof(RuntimeAnimatorController),false);
            modelScale=Mathf.Max(.01f,EditorGUILayout.FloatField("Model scale",modelScale));modelYaw=EditorGUILayout.FloatField("Forward yaw correction",modelYaw);
            if(EditorGUI.EndChangeCheck())ReleaseHumanoid();
            if(GUILayout.Button("Load Project Selection")){UseSelection();mode=PreviewMode.Humanoid3D;}
            if(!EnsureHumanoid()){
                EditorGUILayout.HelpBox(!humanoidModel||!humanoidClip?"Choose an imported humanoid model and an animation clip.":analysisMessage,MessageType.Info);
                if(humanoidModel&&humanoidClip&&GUILayout.Button("Retry preview"))ReleaseHumanoid();
                return;
            }
            using(new EditorGUILayout.HorizontalScope()){
                if(GUILayout.Button(humanoidPlaying?"Pause":"Play")){humanoidPlaying=!humanoidPlaying;humanoidTick=EditorApplication.timeSinceStartup;}
                if(GUILayout.Button("◀ Frame")){humanoidPlaying=false;humanoidTime=Mathf.Max(0,humanoidTime-1/Mathf.Max(1,humanoidClip.frameRate));}
                if(GUILayout.Button("Frame ▶")){humanoidPlaying=false;humanoidTime=Mathf.Min(humanoidClip.length,humanoidTime+1/Mathf.Max(1,humanoidClip.frameRate));}
            }
            humanoidTime=EditorGUILayout.Slider("Time (s)",humanoidTime,0,humanoidClip.length);
            gameplayView=EditorGUILayout.Toggle("Gameplay camera (30° / 30°)",gameplayView);
            showContacts=EditorGUILayout.Toggle("Foot contact guides",showContacts);
            var rect=GUILayoutUtility.GetRect(120,300,GUILayout.ExpandWidth(true));
            if(rect.Contains(Event.current.mousePosition)&&Event.current.type==EventType.MouseDrag&&Event.current.button==0&&!gameplayView){orbit.x+=Event.current.delta.x;orbit.y=Mathf.Clamp(orbit.y-Event.current.delta.y,-10,75);Event.current.Use();RefreshPreview();}
            if(Event.current.type==EventType.Repaint&&rect.width>4){
                SampleHumanoid(humanoidTime);
                var cam=humanoidPreview.camera;float radius=Mathf.Max(.1f,modelBounds.extents.magnitude);
                var rotation=Quaternion.Euler(gameplayView?30:orbit.y,gameplayView?30:orbit.x,0);
                cam.transform.SetPositionAndRotation(modelBounds.center-rotation*Vector3.forward*radius*4,rotation);
                cam.orthographicSize=radius*1.15f;cam.nearClipPlane=.01f;cam.farClipPlane=radius*10+10;
                humanoidPreview.BeginPreview(rect,GUIStyle.none);
                if(groundMaterial&&groundMesh)humanoidPreview.DrawMesh(groundMesh,Matrix4x4.TRS(new Vector3(0,modelBounds.min.y-.005f,-Mathf.Repeat(groundTravel,.25f)),Quaternion.identity,Vector3.one),groundMaterial,0);
                humanoidPreview.Render(true,false);
                GUI.DrawTexture(rect,humanoidPreview.EndPreview(),ScaleMode.StretchToFill,false);
                if(showContacts)foreach(var bone in new[]{HumanBodyBones.LeftFoot,HumanBodyBones.RightFoot}){
                    var foot=Foot(bone);if(!foot)continue;var point=cam.WorldToViewportPoint(foot.position);
                    var screen=new Vector2(rect.x+point.x*rect.width,rect.y+(1-point.y)*rect.height);
                    bool low=foot.position.y-modelBounds.min.y<modelBounds.size.y*.12f;
                    EditorGUI.DrawRect(new Rect(screen.x-3,screen.y-3,6,6),low?Color.green:Color.yellow);
                }
            }
            if(GUILayout.Button("Analyse natural movement speed"))AnalyseHumanoid();
            if(measured||calibratedSpeed>0)EditorGUILayout.LabelField("Estimated native speed",calibratedSpeed.ToString("0.00")+" m/s");
            EditorGUILayout.HelpBox(analysisMessage,MessageType.Info);
            calibratedSpeed=Mathf.Max(0,EditorGUILayout.FloatField("Calibrated speed (m/s)",calibratedSpeed));
            targetSpeed=Mathf.Max(0,EditorGUILayout.FloatField("Simulation speed (m/s)",targetSpeed));
            matchSpeed=EditorGUILayout.Toggle("Match playback to simulation speed",matchSpeed);
            if(!matchSpeed)speed=EditorGUILayout.Slider("Playback multiplier",speed,.05f,4);
            EditorGUILayout.LabelField("Playback multiplier",HumanoidRate.ToString("0.00")+"×");
            EditorGUILayout.HelpBox("Use the fastest locomotion clip when applying the reference speed to the scene. Other locomotion clips can be calibrated individually in the Speed blend tree.",MessageType.None);
            using(new EditorGUI.DisabledScope(!humanoidController||calibratedSpeed<=0||EditorApplication.isPlaying)){
                if(GUILayout.Button("Set matching Speed blend-tree threshold"))CalibrateController();
            }
            authoringPool=(CharacterPool)EditorGUILayout.EnumPopup("Shared animation pool",authoringPool);
            using(new EditorGUI.DisabledScope(!humanoidController||calibratedSpeed<=0||EditorApplication.isPlaying)){
                if(GUILayout.Button("Apply shared controller and reference speed to scene")){
                    var game=Object.FindFirstObjectByType<AftermathGame>(FindObjectsInactive.Include);
                    if(game){
                        Undo.RecordObject(game,"Configure shared animation");
                        if(authoringPool==CharacterPool.Zombie){game.zombieController=humanoidController;game.zombieReferenceSpeed=calibratedSpeed;}
                        else {game.humanoidController=humanoidController;game.maleJogReferenceSpeed=game.femaleJogReferenceSpeed=calibratedSpeed;}
                        EditorUtility.SetDirty(game);UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(game.gameObject.scene);
                    }else analysisMessage="Open the Aftermath scene first.";
                }
            }
        }
        void CalibrateController(){
            var controller=humanoidController as AnimatorController;if(!controller){analysisMessage="Select an editable AnimatorController.";return;}
            int changed=0;
            void VisitMotion(Motion motion){
                if(!(motion is BlendTree tree))return;
                var children=tree.children;bool edited=false;
                for(int i=0;i<children.Length;i++){
                    if(children[i].motion==humanoidClip&&tree.blendType==BlendTreeType.Simple1D&&tree.blendParameter=="Speed"){
                        Undo.RecordObject(tree,"Calibrate locomotion clip");tree.useAutomaticThresholds=false;children[i].threshold=calibratedSpeed;changed++;edited=true;
                    }else VisitMotion(children[i].motion);
                }
                if(edited&&tree.blendType==BlendTreeType.Simple1D&&tree.blendParameter=="Speed"){
                    System.Array.Sort(children,(a,b)=>a.threshold.CompareTo(b.threshold));tree.children=children;EditorUtility.SetDirty(tree);
                }
            }
            void Machine(AnimatorStateMachine machine){foreach(var state in machine.states)VisitMotion(state.state.motion);foreach(var child in machine.stateMachines)Machine(child.stateMachine);}
            foreach(var layer in controller.layers)Machine(layer.stateMachine);
            AssetDatabase.SaveAssets();analysisMessage=changed+" matching Speed motion threshold(s) updated.";
        }
    }
}
