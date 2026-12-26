using UnityEditor;
using UnityEngine;

namespace Aftermath.Stylise
{
    [CustomEditor(typeof(StyliseController))]
    public sealed class StyliseInspector : Editor
    {
        static readonly string[] Names = {"Original","Graphic novel","Cartoon","Painted","Noir","Custom"};
        static readonly string[] Tips = {
            "Original colour grading. Disable fake shadows and weather for the V2 look.",
            "Muted comic colours, texture ink, rim shading and halftone.",
            "Bright colours, bold contours and simplified shading.",
            "Soft painterly grading, gentle texture ink and paper grain.",
            "High-contrast monochrome print with pronounced halftone.",
            "Use the individual art controls below."
        };
        bool animate, thaw;
        double last;
        void OnEnable() { EditorApplication.update+=Tick; }
        void OnDisable() { EditorApplication.update-=Tick; }
        void Tick()
        {
            if(!target) return;
            var controller=(StyliseController)target;
            double now=EditorApplication.timeSinceStartup;
            if(!controller.preview.enabled || (!animate && !thaw) || now-last<.066) return;
            float dt=(float)System.Math.Min(.25,now-last);
            last=now;
            if(thaw)
            {
                var p=controller.preview;
                var state=new Prototype.SurfaceWeather { wetness=p.wetness, snow=p.snow, frost=p.frost };
                state.Advance(controller.rates,Prototype.WeatherKind.Clear,0,8,dt*.5f);
                p.wetness=state.wetness; p.snow=state.snow; p.frost=state.frost;
                thaw=p.wetness+p.snow+p.frost>0;
                Repaint();
            }
            if(!Application.isPlaying) EditorApplication.QueuePlayerLoopUpdate();
            SceneView.RepaintAll();
        }

        void Preview(StyliseController controller)
        {
            EditorGUILayout.LabelField("Operation Illumination",EditorStyles.boldLabel);
            int index=GUILayout.SelectionGrid(-1,IlluminationPreview.Labels,2);
            if(GUILayout.Button("Return to simulation") || index>=0)
            {
                Undo.RecordObject(controller,"Lighting preview");
                controller.debugPreviewInPlay=Application.isPlaying&&index>=0;
                thaw=index==10;
                animate=index>=0;
                last=EditorApplication.timeSinceStartup;
                if(index>=0) controller.preview=IlluminationPreview.Scenario(index);
                else controller.preview.enabled=false;
                EditorUtility.SetDirty(controller);
                serializedObject.Update();
                EditorApplication.QueuePlayerLoopUpdate();
                SceneView.RepaintAll();
            }
            EditorGUILayout.PropertyField(serializedObject.FindProperty("preview"),new GUIContent("Environment preview"),true);
            if(Application.isPlaying){
                if(controller.preview.enabled)controller.debugPreviewInPlay=EditorGUILayout.Toggle("Override simulation",controller.debugPreviewInPlay);
                var sim=controller.game?controller.game.Simulation:null;
                EditorGUILayout.LabelField("Environment source",controller.UsePreview?"Debug preview":
                    sim==null?"Waiting for simulation":!sim.settings.IsEnabled(Aftermath.Prototype.Module.Weather)?"Weather module disabled":
                    $"Simulation • {sim.weather} • rain {sim.rain:P0}");
            }
            if(controller.UsePreview)
            {
                animate=EditorGUILayout.Toggle("Animate in Scene view",animate);
                if(thaw && GUILayout.Button("Pause drying and thawing")) thaw=false;
                EditorGUILayout.HelpBox("Preview replaces the clock and weather for rendering only. Each effect must be enabled in its own section.",MessageType.Info);
            }
            if(GUILayout.Button("Refresh lighting from baked town"))
            {
                controller.RefreshField();
                EditorApplication.QueuePlayerLoopUpdate();
            }
        }

        internal static readonly string[] Sections={"Environment Preview","Art Direction","Day & Night",
            "Visibility","Shadows","Streetlights","Fog & Atmosphere","Rain & Wetness","Snow & Frost"};
        // Render exactly the same serialised settings in named sections.
        // The normal inspector still exposes all groups outside the Suite.
        public override void OnInspectorGUI(){
            serializedObject.Update();
            for(int i=0;i<Sections.Length;i++){
                EditorGUILayout.LabelField(Sections[i],EditorStyles.boldLabel);
                Section(i);
                EditorGUILayout.Space(8);
            }
            ApplyChanges();
        }
        internal void DrawSection(int section){
            serializedObject.Update();
            Section(section);
            ApplyChanges();
        }
        void Section(int section){
            var controller=(StyliseController)target;
            void Fields(params string[] fields){
                foreach(var field in fields)EditorGUILayout.PropertyField(serializedObject.FindProperty(field),true);
            }
            void Group(string root,params string[] fields){
                var group=serializedObject.FindProperty(root);
                foreach(var field in fields)EditorGUILayout.PropertyField(group.FindPropertyRelative(field),true);
            }
            switch(section){
                case 0:Preview(controller);break;
                case 1:
                    var style=serializedObject.FindProperty("style");
                    style.enumValueIndex=GUILayout.SelectionGrid(style.enumValueIndex,Names,3,GUILayout.Height(54));
                    EditorGUILayout.HelpBox(Tips[Mathf.Clamp(style.enumValueIndex,0,Tips.Length-1)],MessageType.Info);
                    Fields("globalTint","shadowTint","lightDirection","ambient","saturation","contrast","bands",
                        "colourLevels","posterise","textureInk","rimInk","halftone","paperGrain");
                    break;
                case 2:Fields("nightExposureMultiplier");break;
                case 3:Fields("visibility");break;
                case 4:
                    Fields("fakeShadows","game","castStrength","contactStrength","castDistance","contactRadius","alleyOcclusion","actorContact",
                        "cloudDirection","cloudSoftness","cloudShadows","cloudStrength","cloudSize","cloudSpeed");
                    if(controller.fakeShadows){
                        bool ready=Shader.GetGlobalFloat("_AM_ShadowReady")>.5f;
                        EditorGUILayout.HelpBox(ready?"Baked town shadow field ready. Scrub the clock to move shadows.":
                            "Shadow field waiting for a generated/baked town. Assign the AftermathGame reference if required.",
                            ready?MessageType.Info:MessageType.Warning);
                    }
                    break;
                case 5:
                    EditorGUILayout.LabelField("Shared lighting and diffuser",EditorStyles.boldLabel);
                    Group("streets","enabled","colour","intensity","radius","height","falloff","onHour","offHour","twilightHours","diffuserExposure");
                    EditorGUILayout.HelpBox("Township: edit lamp variants, diffuser materials and spacing in Township → Lighting, then rebuild the lamp layer. The settings below place lights only in the legacy World Builder.",MessageType.Info);
                    EditorGUILayout.LabelField("Legacy World Builder placement",EditorStyles.boldLabel);
                    Group("streets","mainRoads","minorRoads","accessStreets","mainSpacing","minorSpacing","accessSpacing","prefab","prefabHeight");
                    DrawCameraPostProcessing(controller);
                    break;
                case 6:Fields("mist","shafts");break;
                case 7:
                    Fields("rainEffects","previewRain","wetDarkening");
                    Group("rates","wettingPerHour","dryingPerHour");break;
                case 8:
                    Fields("ice");
                    Group("rates","snowPerHour","meltPerHour","frostPerHour","thawPerHour");break;
            }
        }
        static void DrawCameraPostProcessing(StyliseController controller){
            var camera=controller.game&&controller.game.gameplayCamera?controller.game.gameplayCamera:Camera.main;
            if(!camera){EditorGUILayout.HelpBox("No gameplay camera found.",MessageType.Warning);return;}
            var settings=camera.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            bool post=settings&&settings.renderPostProcessing;
            EditorGUILayout.LabelField("Gameplay camera HDR",camera.allowHDR?"Enabled":"Disabled");
            EditorGUILayout.LabelField("Post-processing",post?"Enabled":"Disabled");
            if((!post||!camera.allowHDR)&&GUILayout.Button("Enable HDR and post-processing")){
                Undo.RecordObject(camera,"Enable camera HDR");camera.allowHDR=true;
                if(!settings)settings=Undo.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>(camera.gameObject);
                Undo.RecordObject(settings,"Enable post-processing");settings.renderPostProcessing=true;
                EditorUtility.SetDirty(camera);EditorUtility.SetDirty(settings);
            }
            var bloom=UnityEngine.Rendering.VolumeManager.instance.stack?.GetComponent<UnityEngine.Rendering.Universal.Bloom>();
            EditorGUILayout.LabelField("Current volume stack Bloom",bloom!=null&&bloom.active&&bloom.intensity.value>0?"Active":"Inactive / not evaluated");
            EditorGUILayout.HelpBox("Bloom requires an active Volume override with intensity above zero. The existing profile, exposure and actual light pool are not changed.",MessageType.Info);
        }
        void ApplyChanges(){
            if(serializedObject.ApplyModifiedProperties())
            {
                EditorApplication.QueuePlayerLoopUpdate();
                SceneView.RepaintAll();
            }
        }
    }
}
