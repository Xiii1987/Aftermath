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
        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var style = serializedObject.FindProperty("style");
            EditorGUILayout.LabelField("Aftermath look",EditorStyles.boldLabel);
            style.enumValueIndex = GUILayout.SelectionGrid(style.enumValueIndex,Names,3,GUILayout.Height(54));
            EditorGUILayout.HelpBox(Tips[Mathf.Clamp(style.enumValueIndex,0,Tips.Length-1)],MessageType.Info);
            DrawPropertiesExcluding(serializedObject,"m_Script","style");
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
