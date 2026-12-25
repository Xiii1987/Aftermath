using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Aftermath.Prototype.Editor
{
    // Publish only a complete layer. A cancelled job never replaces a working layer.
    internal static class TownshipQueue
    {
        static TownshipSettings town;
        static TownshipBake data;
        static int layer,index,total;
        static long bytes;
        static string pending,destination,key;
        static double began;
        static AsyncOperation cleanup;
        static bool paused;
        public static bool Busy=>town!=null;
        public static string Message { get; private set; }
        public static readonly string[] Names={"Roads and buildings","Surfaces","Decals","Vegetation","Lighting"};

        public static void Begin(TownshipSettings settings,int pass)
        {
            if(Busy || !settings.bake || !settings.terrain) return;
            if(settings.bake.plan!=settings.mockup) throw new InvalidOperationException("Update the building mockup before baking.");
            string folder=Path.GetDirectoryName(AssetDatabase.GetAssetPath(settings)).Replace('\\','/');
            string guid=AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(settings));
            if(!AssetDatabase.IsValidFolder(folder+"/Resources")) AssetDatabase.CreateFolder(folder,"Resources");
            key="Town_"+guid+"_"+pass;
            destination=folder+"/Resources/"+key;
            pending=AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder(folder,"Pending_"+Guid.NewGuid().ToString("N")));
            if(string.IsNullOrEmpty(pending)) throw new IOException("Could not create temporary bake directory");
            town=settings; layer=pass; index=total=0; bytes=0;
            paused=false; cleanup=null; began=EditorApplication.timeSinceStartup;
            try
            {
                TownshipChecks.Validate(settings.bake);
                data=Object.Instantiate(settings.bake);
                data.settings=settings.options;
                if(pass>=3) new TownshipPlanner(data.plan.rules).Refresh(data,pass);
                EditorApplication.update+=Tick;
                AssemblyReloadEvents.beforeAssemblyReload+=Cancel;
                EditorApplication.quitting+=Cancel;
                Message="Preparing "+Names[layer];
            }
            catch(Exception e){ Finish(e.Message); Debug.LogException(e); }
        }

        public static void Draw()
        {
            if(!string.IsNullOrEmpty(Message)) EditorGUILayout.HelpBox(Message,MessageType.Info);
            if(!Busy) return;
            EditorGUI.ProgressBar(EditorGUILayout.GetControlRect(false,20),index/(float)TownshipPlan.Total,
                $"{Names[layer]}   {index} / {TownshipPlan.Total}");
            GUILayout.Label($"{EditorApplication.timeSinceStartup-began:0}s elapsed   •   Unity allocated {UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong()/1048576} MB");
            using(new EditorGUILayout.HorizontalScope())
            {
                if(GUILayout.Button(paused?"Resume":"Pause")) paused=!paused;
                if(GUILayout.Button("Cancel")) Cancel();
            }
        }

        static void Tick()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode){ Cancel(); return; }
            if(paused || cleanup!=null && !cleanup.isDone) return;
            try
            {
                if(index<TownshipPlan.Total)
                {
                    Write();
                    index++;
                    Message=$"{total:N0} items saved • {bytes/1048576f:0.0} MB";
                    cleanup=Resources.UnloadUnusedAssets();
                    UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
                    return;
                }
                string old=pending+"_previous";
                bool replacing=AssetDatabase.IsValidFolder(destination);
                if(replacing) Move(destination,old);
                try { Move(pending,destination); }
                catch { if(replacing) Move(old,destination); throw; }
                pending=null;
                town.paths[layer]=key;
                town.totals[layer]=total;
                town.sizes[layer]=bytes;
                town.completed|=1<<layer;
                EditorUtility.SetDirty(town);
                AssetDatabase.SaveAssets();
                if(replacing) AssetDatabase.DeleteAsset(old);
                Finish(Names[layer]+" complete • "+Message);
            }
            catch(Exception e){ Finish("Bake stopped at chunk "+(index+1)+". "+e.Message); Debug.LogException(e); }
        }

        static void Move(string from,string to)
        {
            string error=AssetDatabase.MoveAsset(from,to);
            if(!string.IsNullOrEmpty(error)) throw new IOException(error);
        }

        static void Write()
        {
            var owned=new List<Object>();
            var scene=EditorSceneManager.NewPreviewScene();
            try
            {
                var root=new GameObject("Layer "+layer);
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root,scene);
                root.transform.rotation=WorldPlane.GridRotation;
                total+=new TownshipConstruction(data,root.transform,owned).Layer(index,layer);
                string path=pending+"/"+index;
                var store=ScriptableObject.CreateInstance<TownshipResources>();
                AssetDatabase.CreateAsset(store,path+"_data.asset");
                foreach(var obj in owned)
                    if(obj && !EditorUtility.IsPersistent(obj))
                    {
                        obj.hideFlags=HideFlags.None;
                        AssetDatabase.AddObjectToAsset(obj,store);
                    }
                EditorUtility.SetDirty(store);
                AssetDatabase.SaveAssetIfDirty(store);
                PrefabUtility.SaveAsPrefabAsset(root,path+".prefab",out bool ok);
                if(!ok) throw new IOException("Could not save "+path);
                bytes+=new FileInfo(path+"_data.asset").Length+new FileInfo(path+".prefab").Length;
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
                foreach(var item in owned) if(item && !EditorUtility.IsPersistent(item)) Object.DestroyImmediate(item);
            }
        }

        static void Cancel()=>Finish("Cancelled. Previous output preserved.");
        static void Finish(string message)
        {
            EditorApplication.update-=Tick;
            AssemblyReloadEvents.beforeAssemblyReload-=Cancel;
            EditorApplication.quitting-=Cancel;
            town=null;
            if(data) Object.DestroyImmediate(data);
            if(!string.IsNullOrEmpty(pending) && AssetDatabase.IsValidFolder(pending)) AssetDatabase.DeleteAsset(pending);
            Message=message;
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }
    }
}
