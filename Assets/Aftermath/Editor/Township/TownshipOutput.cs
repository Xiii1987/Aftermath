using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

namespace Aftermath.Prototype.Editor
{
    [InitializeOnLoad]
    internal static class TownshipOutput
    {
        static Scene scene;
        static GameObject root;
        static TownshipConstruction job;
        static readonly List<Object> owned=new List<Object>();
        static readonly List<int> queue=new List<int>();
        static int cursor, selected;
        static double started;
        public static bool Busy=>job!=null;
        public static bool CanSave=>!Busy && root && scene.IsValid() && scene.isLoaded && string.IsNullOrEmpty(scene.path);
        public static string Status {get;private set;}

        static TownshipOutput()
        {
            AssemblyReloadEvents.beforeAssemblyReload+=Stop;
            EditorApplication.playModeStateChanged+=state=>{
                if (state==PlayModeStateChange.ExitingEditMode) Stop();
            };
        }

        static void Stop()
        {
            if (Busy) Cancel();
            else if (CanSave && scene.rootCount==1) Clear();
        }

        public static void Begin(TownshipBake bake,int centre,int radius)
        {
            if (Busy || !Clear()) return;
            var previous=SceneManager.GetActiveScene();
            try
            {
                TownshipChecks.Validate(bake);
                queue.Clear();
                selected=centre;
                for(int i=0;i<64;i++)
                    if (Mathf.Abs(i%8-centre%8)<=radius && Mathf.Abs(i/8-centre/8)<=radius) queue.Add(i);
                scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);
                SceneManager.SetActiveScene(scene);
                root=new GameObject("Township inspection • "+bake.plan.rules.seed);
                root.transform.rotation=WorldPlane.GridRotation;
                // Keep the fallback preview at the origin visible and completely untouched.
                root.transform.position=new Vector3(3000,0,0);
                job=new TownshipConstruction(bake,root.transform,owned);
                cursor=0;
                started=EditorApplication.timeSinceStartup;
                Status="Preparing Township…";
                EditorApplication.update+=Advance;
            }
            catch(Exception e) { Fail(e); }
            finally { if (previous.IsValid() && previous.isLoaded) SceneManager.SetActiveScene(previous); }
        }

        static void Advance()
        {
            if (!Busy) return;
            if (!root || !scene.IsValid() || !scene.isLoaded ||
                EditorUtility.DisplayCancelableProgressBar("Township",Status,cursor/(float)queue.Count))
            { Cancel(); return; }
            var previous=SceneManager.GetActiveScene();
            try
            {
                if (!SceneManager.SetActiveScene(scene)) throw new InvalidOperationException("Preview scene closed.");
                job.Construct(queue[cursor++]);
                Status=$"Constructed {cursor}/{queue.Count} chunks";
                if (cursor==queue.Count)
                {
                    Finish();
                    Status+=$" in {EditorApplication.timeSinceStartup-started:F1} s. Temporary additive preview at X +3000 m. Save a snapshot to keep it across reloads.";
                    var view=SceneView.lastActiveSceneView;
                    if (view)
                    {
                        Vector2 p=TownshipBake.Origin(selected)+new Vector2(125,125);
                        view.LookAt(root.transform.TransformPoint(p),Quaternion.Euler(30,30,0),140,true);
                    }
                    Debug.Log(Status);
                }
            }
            catch(Exception e) { Fail(e); }
            finally
            {
                if (previous.IsValid() && previous.isLoaded) SceneManager.SetActiveScene(previous);
                if (EditorWindow.focusedWindow) EditorWindow.focusedWindow.Repaint();
            }
        }

        static void Finish()
        {
            EditorApplication.update-=Advance;
            EditorUtility.ClearProgressBar();
            job=null;
        }
        static void Fail(Exception e)
        {
            Finish(); Clear(); Status=e.Message; Debug.LogException(e);
        }
        public static void Cancel()
        {
            Finish(); Clear(); Status="Construction cancelled. Bake retained.";
        }

        public static bool Clear()
        {
            if (Busy) return false;
            if (scene.IsValid() && scene.isLoaded)
            {
                if (scene.rootCount>(root?1:0) || (root && root.scene!=scene))
                {
                    Status="The generated scene contains other objects. Move or save them and close that scene first.";
                    return false;
                }
                if (!string.IsNullOrEmpty(scene.path) && scene.isDirty &&
                    !EditorSceneManager.SaveModifiedScenesIfUserWantsTo(new[]{scene})) return false;
                if (!EditorSceneManager.CloseScene(scene,true)) return false;
            }
            foreach(var obj in owned)
                if (obj && !EditorUtility.IsPersistent(obj)) Object.DestroyImmediate(obj);
            owned.Clear(); root=null; scene=default;
            Status="Preview cleared. Saved assets retained.";
            return true;
        }

        public static void Save()
        {
            if (!CanSave || scene.rootCount!=1) return;
            string folder="Assets/Aftermath/TownshipData";
            string name=AssetDatabase.GenerateUniqueAssetPath(folder+"/TownshipView.unity");
            string path=AssetDatabase.GenerateUniqueAssetPath(name.Replace(".unity",".asset"));
            var bundle=ScriptableObject.CreateInstance<TownshipResources>();
            AssetDatabase.CreateAsset(bundle,path);
            foreach(var obj in owned)
                if (obj && !EditorUtility.IsPersistent(obj))
                {
                    obj.hideFlags=HideFlags.None;
                    AssetDatabase.AddObjectToAsset(obj,bundle);
                }
            EditorUtility.SetDirty(bundle);
            AssetDatabase.SaveAssetIfDirty(bundle);
            AssetDatabase.ImportAsset(path);
            Status=EditorSceneManager.SaveScene(scene,name) ? "Saved "+name : "Scene save failed.";
        }
    }
}
