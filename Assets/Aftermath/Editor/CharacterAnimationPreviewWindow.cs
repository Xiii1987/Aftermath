using System.Linq;
using System.Collections.Generic;
using UnityEngine.Playables;
using UnityEngine.Animations;
using UnityEditor.Animations;
using UnityEditor;
using UnityEngine;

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
        private static void OpenLab(){var window=GetWindow<CharacterAnimationPreviewWindow>("Character Lab");window.mode=PreviewMode.Humanoid3D;window.UseSelection();}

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
                ReleaseHumanoid();editingCalibration=calibration;existingCharacter=calibration;humanoidModel=calibration.model;humanoidClip=calibration.clip;humanoidController=calibration.controller;
                modelScale=calibration.scale;modelYaw=calibration.yaw;calibratedSpeed=calibration.nativeSpeed;authoringPool=calibration.pool;authoringWeight=calibration.spawnWeight;authoringPortrait=calibration.portrait;authoringFootOffset=calibration.footOffset;mode=PreviewMode.Humanoid3D;
            }else if(selected is GameObject model){editingCalibration=null;humanoidModel=model;mode=PreviewMode.Humanoid3D;ReleaseHumanoid();}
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
            Repaint();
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
                if(humanoidPlaying&&humanoidClip&&humanoidClip.length>0){humanoidTime=Mathf.Repeat(humanoidTime+dt*HumanoidRate,humanoidClip.length);groundTravel+=dt*targetSpeed;Repaint();}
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
            Repaint();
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
                previewAnimator=previewModel.GetComponentInChildren<Animator>(true);
                if(!previewAnimator||!previewAnimator.avatar||!previewAnimator.avatar.isValid||!previewAnimator.avatar.isHuman){
                    analysisMessage="Model requires a valid Humanoid Avatar.";previewAnimator=null;return false;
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
        [SerializeField] float authoringWeight=1,authoringFootOffset=.002f;
        [SerializeField] Texture2D authoringPortrait;
        [SerializeField] HumanoidCharacterCalibration existingCharacter,editingCalibration;
        [SerializeField] bool showLibrary=true;
        void RegisterCharacter(HumanoidCharacterCalibration data){
            if(!library||!data)return;
            string path=AssetDatabase.GetAssetPath(data);
            if(string.IsNullOrEmpty(path)){analysisMessage="Save the calibration asset first.";return;}
            if(string.IsNullOrEmpty(data.characterId)){
                Undo.RecordObject(data,"Assign permanent character ID");
                data.characterId=AssetDatabase.AssetPathToGUID(path);EditorUtility.SetDirty(data);
            }
            if(library.characters==null)library.characters=new List<HumanoidCharacterCalibration>();
            if(library.characters.Contains(data))return;
            if(library.characters.Exists(c=>c&&c.characterId==data.characterId)){
                analysisMessage="Duplicate character ID; create a new calibration asset instead.";return;
            }
            Undo.RecordObject(library,"Register character");library.characters.Add(data);EditorUtility.SetDirty(library);AssetDatabase.SaveAssets();
        }
        void DrawCharacterLibrary(){
            showLibrary=EditorGUILayout.Foldout(showLibrary,"Character Library",true);
            if(!showLibrary)return;
            var game=Object.FindFirstObjectByType<AftermathGame>();
            if(!library&&game&&game.characterLibrary)library=game.characterLibrary;
            library=(CharacterLibrary)EditorGUILayout.ObjectField("Library",library,typeof(CharacterLibrary),false);
            using(new EditorGUILayout.HorizontalScope()){
                if(GUILayout.Button("Create library")){
                    string path=EditorUtility.SaveFilePanelInProject("Create character library","CharacterLibrary","asset","Choose library location.");
                    if(!string.IsNullOrEmpty(path)){library=CreateInstance<CharacterLibrary>();AssetDatabase.CreateAsset(library,path);AssetDatabase.SaveAssets();}
                }
                using(new EditorGUI.DisabledScope(!library||!game||EditorApplication.isPlaying)){
                    if(GUILayout.Button("Assign library to scene")){
                        Undo.RecordObject(game,"Assign character library");game.characterLibrary=library;EditorUtility.SetDirty(game);UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(game.gameObject.scene);
                    }
                }
            }
            if(!library){EditorGUILayout.HelpBox("Create or select a character library. Existing scene assignments remain fallbacks.",MessageType.Info);return;}
            existingCharacter=(HumanoidCharacterCalibration)EditorGUILayout.ObjectField("Existing calibration",existingCharacter,typeof(HumanoidCharacterCalibration),false);
            using(new EditorGUI.DisabledScope(!existingCharacter))if(GUILayout.Button("Register existing calibration"))RegisterCharacter(existingCharacter);
            if(library.characters==null)return;
            for(int i=0;i<library.characters.Count;i++){
                var c=library.characters[i];
                using(new EditorGUILayout.HorizontalScope()){
                    if(c){
                        var preview=c.model?(AssetPreview.GetAssetPreview(c.model)??AssetPreview.GetMiniThumbnail(c.model)):null;
                        GUILayout.Label(preview,GUILayout.Width(48),GUILayout.Height(48));
                        using(new EditorGUILayout.VerticalScope()){
                            EditorGUILayout.LabelField(c.name+" ("+c.pool+")",EditorStyles.boldLabel);
                            var so=new SerializedObject(c);so.Update();EditorGUILayout.PropertyField(so.FindProperty("spawnWeight"));so.ApplyModifiedProperties();
                            if(GUILayout.Button("Load / edit")){Selection.activeObject=c;UseSelection();}
                        }
                    }else GUILayout.Label("Missing calibration");
                    if(GUILayout.Button("Remove",GUILayout.Width(65))&&EditorUtility.DisplayDialog("Remove character?","Removes the entry from new spawns. Existing saved IDs will use the scene fallback if the asset is unavailable.","Remove","Cancel")){
                        Undo.RecordObject(library,"Remove character");library.characters.RemoveAt(i);EditorUtility.SetDirty(library);AssetDatabase.SaveAssets();GUIUtility.ExitGUI();
                    }
                }
                if(c&&string.IsNullOrEmpty(c.characterId)){
                    if(GUILayout.Button("Assign stable ID to "+c.name)){
                        Undo.RecordObject(c,"Assign permanent ID");c.characterId=AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(c));EditorUtility.SetDirty(c);AssetDatabase.SaveAssets();
                    }
                }
            }
            EditorGUILayout.HelpBox("Pool entries use stable asset IDs and weighted selection. Keep old assets registered if you need to restore their appearance from saves; use weight 0 to retire them from future spawns.",MessageType.Info);
        }
        void DrawHumanoid(){
            DrawCharacterLibrary();
            EditorGUI.BeginChangeCheck();
            humanoidModel=(GameObject)EditorGUILayout.ObjectField("Humanoid model",humanoidModel,typeof(GameObject),false);
            humanoidClip=(AnimationClip)EditorGUILayout.ObjectField("Animation clip",humanoidClip,typeof(AnimationClip),false);
            humanoidController=(RuntimeAnimatorController)EditorGUILayout.ObjectField("Animator controller",humanoidController,typeof(RuntimeAnimatorController),false);
            modelScale=Mathf.Max(.01f,EditorGUILayout.FloatField("Model scale",modelScale));modelYaw=EditorGUILayout.FloatField("Forward yaw correction",modelYaw);
            if(EditorGUI.EndChangeCheck())ReleaseHumanoid();
            if(GUILayout.Button("Load Project Selection"))UseSelection();
            if(!EnsureHumanoid()){EditorGUILayout.HelpBox(string.IsNullOrEmpty(analysisMessage)?"Choose an imported humanoid model and animation clip.":analysisMessage,MessageType.Info);return;}
            using(new EditorGUILayout.HorizontalScope()){
                if(GUILayout.Button(humanoidPlaying?"Pause":"Play")){humanoidPlaying=!humanoidPlaying;humanoidTick=EditorApplication.timeSinceStartup;}
                if(GUILayout.Button("◀ Frame")){humanoidPlaying=false;humanoidTime=Mathf.Max(0,humanoidTime-1/Mathf.Max(1,humanoidClip.frameRate));}
                if(GUILayout.Button("Frame ▶")){humanoidPlaying=false;humanoidTime=Mathf.Min(humanoidClip.length,humanoidTime+1/Mathf.Max(1,humanoidClip.frameRate));}
            }
            humanoidTime=EditorGUILayout.Slider("Time (s)",humanoidTime,0,humanoidClip.length);
            gameplayView=EditorGUILayout.Toggle("Gameplay camera (30° / 30°)",gameplayView);
            showContacts=EditorGUILayout.Toggle("Foot contact guides",showContacts);
            var rect=GUILayoutUtility.GetRect(120,300,GUILayout.ExpandWidth(true));
            if(rect.Contains(Event.current.mousePosition)&&Event.current.type==EventType.MouseDrag&&Event.current.button==0&&!gameplayView){orbit.x+=Event.current.delta.x;orbit.y=Mathf.Clamp(orbit.y-Event.current.delta.y,-10,75);Event.current.Use();Repaint();}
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
                if(GUILayout.Button("Apply zombie model and controller to scene")){
                    var game=Object.FindFirstObjectByType<AftermathGame>();if(game!=null){
                        Undo.RecordObject(game,"Configure zombie from Character Lab");
                        game.zombieModel=humanoidModel;game.zombieController=humanoidController;game.zombieModelScale=modelScale;game.zombieModelYawOffset=modelYaw;
                        game.zombieReferenceSpeed=calibratedSpeed;EditorUtility.SetDirty(game);UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(game.gameObject.scene);
                    }else analysisMessage="Open the Aftermath scene first.";
                }
            }
            EditorGUILayout.LabelField("Character registration",EditorStyles.boldLabel);
            authoringPool=(CharacterPool)EditorGUILayout.EnumPopup("Pool",authoringPool);
            authoringWeight=Mathf.Max(0,EditorGUILayout.FloatField("Spawn weight",authoringWeight));
            authoringPortrait=(Texture2D)EditorGUILayout.ObjectField("Portrait",authoringPortrait,typeof(Texture2D),false);
            authoringFootOffset=EditorGUILayout.FloatField("Foot height offset",authoringFootOffset);
            if(editingCalibration&&GUILayout.Button("Update "+editingCalibration.name)){
                Undo.RecordObject(editingCalibration,"Update character calibration");
                WriteCalibration(editingCalibration);EditorUtility.SetDirty(editingCalibration);AssetDatabase.SaveAssets();
            }
            if(GUILayout.Button(library?"Save calibration and register in library":"Save reusable humanoid calibration")){
                string path=EditorUtility.SaveFilePanelInProject("Save character calibration",humanoidModel.name+" Calibration","asset","Choose an asset path.");
                if(!string.IsNullOrEmpty(path)){
                    var data=CreateInstance<HumanoidCharacterCalibration>();WriteCalibration(data);AssetDatabase.CreateAsset(data,path);data.characterId=AssetDatabase.AssetPathToGUID(path);EditorUtility.SetDirty(data);
                    if(library)RegisterCharacter(data);AssetDatabase.SaveAssets();Selection.activeObject=data;existingCharacter=data;editingCalibration=data;
                }
            }
        }
        void WriteCalibration(HumanoidCharacterCalibration data){
            data.model=humanoidModel;data.controller=humanoidController;data.clip=humanoidClip;
            data.scale=modelScale;data.yaw=modelYaw;data.nativeSpeed=calibratedSpeed;data.pool=authoringPool;
            data.spawnWeight=authoringWeight;data.portrait=authoringPortrait;data.footOffset=authoringFootOffset;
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
