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

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var controller=(StyliseController)target;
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
                EditorGUILayout.HelpBox("Preview replaces the clock and weather for rendering only. Each effect must be enabled below.",MessageType.Info);
            }
            if(GUILayout.Button("Refresh lighting from baked town"))
            {
                controller.RefreshField();
                EditorApplication.QueuePlayerLoopUpdate();
            }
            var style = serializedObject.FindProperty("style");
            EditorGUILayout.LabelField("Aftermath look",EditorStyles.boldLabel);
            style.enumValueIndex = GUILayout.SelectionGrid(style.enumValueIndex,Names,3,GUILayout.Height(54));
            EditorGUILayout.HelpBox(Tips[Mathf.Clamp(style.enumValueIndex,0,Tips.Length-1)],MessageType.Info);
            DrawPropertiesExcluding(serializedObject,"m_Script","style","preview",
                "shafts","mist","streets","rates","ice");
            void Group(string field,string label) =>
                EditorGUILayout.PropertyField(serializedObject.FindProperty(field),new GUIContent(label),true);
            Group("streets","Street lighting");
            Group("mist","Ground fog and mist");
            Group("shafts","Light shafts");
            Group("ice","Snow and frost");
            Group("rates","Surface change per simulation hour");
            if(serializedObject.ApplyModifiedProperties())
            {
                EditorApplication.QueuePlayerLoopUpdate();
                SceneView.RepaintAll();
            }
            if(((StyliseController)target).fakeShadows)
            {
                bool ready = Shader.GetGlobalFloat("_AM_ShadowReady")>.5f;
                EditorGUILayout.HelpBox(ready ?
                    "Baked town shadow field ready. Scrub the Day Night Controller to move the shadows." :
                    "Shadow field waiting for a generated/baked town. Assign the AftermathGame reference if required.",
                    ready ? MessageType.Info : MessageType.Warning);
            }
        }
    }
}
