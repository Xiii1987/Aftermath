using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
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
        static readonly List<int> changed=new List<int>();
        static readonly Dictionary<string,string> references=new Dictionary<string,string>();
        static TownshipSettings.ChunkRecord[] records;
        static string global;
        static string[] routes,rows;
        static readonly Regex Instance=new Regex(@"""(?:instanceID|entityId)""\s*:\s*-?\d+",RegexOptions.IgnoreCase);
        [Serializable] sealed class Reference { public Object target=null; }

        // JsonUtility uses temporary instance IDs. Persist GUID + local file ID
        // so that reopening Unity doesn't make every chunk look different.
        static string Stable(object value)
        {
            if(value==null) return "null";
            return Instance.Replace(JsonUtility.ToJson(value),match=>{
                string id=match.Value;
                if(id.EndsWith(":0",StringComparison.Ordinal)) return "null";
                if(references.TryGetValue(id,out string known)) return known;
                // Round-trip Unity's own reference token within the current session.
                // A legacy instance ID cannot safely be cast to a native EntityId.
                var obj=JsonUtility.FromJson<Reference>("{\"target\":{"+id+"}}").target;
                if(!obj) return references[id]=match.Value;
                if(!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(obj,out string guid,out long local))
                    return match.Value;
                string identity=guid+":"+local;
                // Prefab contents and Workshop geometry are baked into the output.
                if(obj is GameObject || obj is Aftermath.Buildings.BuildingTemplate)
                    identity+=":"+AssetDatabase.GetAssetDependencyHash(AssetDatabase.GetAssetPath(obj));
                return references[id]=identity;
            });
        }

        [Serializable] sealed class Items<T> { public List<T> list; }
        static string ListKey<T>(List<T> values)=>Stable(new Items<T>{list=values});

        static void PrepareKeys()
        {
            references.Clear();
            var opt=data.settings;
            var lib=opt.surfaces;
            var cfg=lib.decorations;
            var r=data.plan.rules;
            // Version the construction format separately from the seed and actual
            // local geometry. Global plot weights are already resolved into rows.
            var keyBuilder=new StringBuilder("Township-v1|").Append(layer).Append('|').Append(r.seed);
            if(layer!=4) keyBuilder.Append(Stable(new Vector4(r.arterialWidth,r.secondaryWidth,r.linkWidth,r.localWidth)))
                .Append(Stable(new Vector2(r.pavement,r.rounding)));
            // Filter by the fields consumed by each pass. Changing decal artwork
            // must not change the road geometry or vegetation keys.
            if(layer==0)
            {
                var roads=Object.Instantiate(lib);
                try
                {
                    roads.asphaltCracks=roads.asphaltWorn=roads.oilStains=roads.pavementCracks=null;
                    roads.pavementDirt=roads.mossPatches=roads.drainCovers=roads.manholeCovers=null;
                    roads.enableRoadDecals=false;
                    roads.plotMappings=null; roads.additionalSurfaces=null;
                    keyBuilder.Append(Stable(roads)).Append(Stable(lib.asphalt)).Append(Stable(lib.kerb)).Append(Stable(lib.pavement));
                }
                finally { Object.DestroyImmediate(roads); }
            }
            if(layer==2)
            {
                keyBuilder.Append(lib.enableRoadDecals).Append(Stable(new Vector2(lib.kerbWidth,lib.kerbFaceWidth)));
                foreach(var category in new[]{lib.asphaltCracks,lib.asphaltWorn,lib.oilStains,lib.pavementCracks,
                    lib.pavementDirt,lib.mossPatches,lib.drainCovers,lib.manholeCovers}) keyBuilder.Append(Stable(category));
            }
            if(layer==1 || layer==3)
            {
                if(lib.plotMappings!=null) keyBuilder.Append(ListKey(new List<UrbanSurfaceLibrary.PlotMapping>(lib.plotMappings)));
                if(layer==1)
                    keyBuilder.Append(cfg.enableDecorations).Append(cfg.enableTransitions).Append(Stable(cfg.dirtPatches))
                        .Append(Stable(cfg.edgeTint)).Append(Stable(new Vector4(cfg.edgeWidth,cfg.edgeOpacity,cfg.edgeRoughness,cfg.dirtRepeat)))
                        .Append(Stable(new Vector2(cfg.clusterSize,cfg.clustering)));
                else
                {
                    var plants=Object.Instantiate(cfg);
                    try
                    {
                        plants.dirtPatches=null; plants.edgeTint=Color.white; plants.enableTransitions=false;
                        plants.edgeOpacity=plants.edgeRoughness=plants.dirtRepeat=0;
                        keyBuilder.Append(Stable(plants));
                    }
                    finally { Object.DestroyImmediate(plants); }
                }
                foreach(var surface in new[]{lib.grass,lib.asphalt,lib.kerb,lib.concrete,lib.pavement,lib.soil})
                    keyBuilder.Append(Stable(surface));
                if(lib.additionalSurfaces!=null) foreach(var surface in lib.additionalSurfaces) keyBuilder.Append(Stable(surface));
                if(lib.plotMappings!=null) foreach(var mapping in lib.plotMappings) if(mapping!=null) keyBuilder.Append(Stable(mapping.surface));
            }
            if(layer==3) keyBuilder.Append(opt.vegetation).Append(opt.trees).Append(Stable(new Vector2(opt.wind,0)))
                .Append(ListKey(new List<Vector2>(opt.ranges))).Append(ListKey(new List<float>(opt.zoomLimits)));
            if(layer==4) keyBuilder.Append(Stable(new TownshipBake.Options{lamp=opt.lamp,fixtures=opt.fixtures,
                lampHeight=opt.lampHeight,intensity=opt.intensity}));
            global=Hash128.Compute(keyBuilder.ToString()).ToString();
            routes=new string[data.plan.routes.Length];
            rows=new string[data.rows.Length];
        }

        static string Fingerprint(int i)
        {
            var slice=data.slices[i];
            if(layer==4 && slice.lamps.Count==0 || layer==2 && slice.routes.Count==0 ||
                layer==0 && slice.routes.Count==0 && slice.rows.Count==0)
                return "empty-v1";
            var keyBuilder=new StringBuilder(global).Append('|').Append(i);
            if(layer==4) keyBuilder.Append(ListKey(slice.lamps));
            else
            {
                foreach(int id in slice.routes)
                    keyBuilder.Append(routes[id]??=Hash128.Compute(Stable(data.plan.routes[id])).ToString());
                if(layer!=2)
                    foreach(int id in slice.rows)
                    {
                        if(layer==0 && data.rows[id].owner!=i) continue;
                        if(layer==0) keyBuilder.Append('|').Append(id);
                        keyBuilder.Append(rows[id]??=Hash128.Compute(Stable(data.rows[id])).ToString());
                    }
                if(layer==3) keyBuilder.Append(ListKey(slice.trees));
            }
            return Hash128.Compute(keyBuilder.ToString()).ToString();
        }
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
            pending=null;
            changed.Clear();
            int length=Names.Length*TownshipPlan.Total;
            records=settings.records?.Length==length?(TownshipSettings.ChunkRecord[])settings.records.Clone():new TownshipSettings.ChunkRecord[length];
            town=settings; layer=pass; index=total=0; bytes=0;
            paused=false; cleanup=null; began=EditorApplication.timeSinceStartup;
            try
            {
                TownshipChecks.Validate(settings.bake);
                data=Object.Instantiate(settings.bake);
                data.settings=settings.options;
                if(pass>=3) new TownshipPlanner(data.plan.rules).Refresh(data,pass);
                PrepareKeys();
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
                while(index<TownshipPlan.Total)
                {
                    int slot=layer*TownshipPlan.Total+index;
                    var entry=records[slot];
                    string hash=Fingerprint(index);
                    string path=destination+"/"+index;
                    bool reuse=entry.inputs==hash && File.Exists(path+".prefab") && File.Exists(path+"_data.asset");
                    if(!reuse)
                    {
                        if(pending==null)
                        {
                            string folder=Path.GetDirectoryName(AssetDatabase.GetAssetPath(town));
                            pending=AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder(folder.Replace('\\','/'),"Pending_"+Guid.NewGuid().ToString("N")));
                            if(string.IsNullOrEmpty(pending)) throw new IOException("Could not create temporary bake directory");
                        }
                        int previous=total;
                        long priorBytes=bytes;
                        Write();
                        records[slot]=new TownshipSettings.ChunkRecord{inputs=hash,items=total-previous,bytes=bytes-priorBytes};
                        changed.Add(index);
                    }
                    else { total+=entry.items; bytes+=entry.bytes; }
                    index++;
                    Message=$"{changed.Count} rebuilt • {index-changed.Count} reused • {bytes/1048576f:0.0} MB";
                    if(reuse && index%32!=0) continue;
                    if(!reuse) cleanup=Resources.UnloadUnusedAssets();
                    UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
                    return;
                }
                if(changed.Count>0) Publish();
                if(changed.Count>0 || (town.completed&(1<<layer))==0 || town.paths[layer]!=key)
                {
                    town.records=records;
                    town.paths[layer]=key;
                    town.totals[layer]=total;
                    town.sizes[layer]=bytes;
                    town.completed|=1<<layer;
                    EditorUtility.SetDirty(town);
                    AssetDatabase.SaveAssetIfDirty(town);
                }
                Finish(Names[layer]+" complete • "+Message);
            }
            catch(Exception e){ Finish("Bake stopped at chunk "+(index+1)+". "+e.Message); Debug.LogException(e); }
        }

        // The old prefabs remain live throughout the queue. Swap only the
        // changed pairs at the end, undoing completed moves on failure.
        static void Publish()
        {
            if(!AssetDatabase.IsValidFolder(destination))
            {
                Move(pending,destination);
                pending=null;
                return;
            }
            var moves=new Stack<(string from,string to)>();
            void Transfer(string from,string to)
            {
                Move(from,to);
                moves.Push((from,to));
            }
            try
            {
                foreach(int i in changed)
                foreach(string suffix in new[]{"_data.asset",".prefab"})
                {
                    string file=i+suffix;
                    string target=destination+"/"+file;
                    if(File.Exists(target)) Transfer(target,pending+"/old_"+file);
                    Transfer(pending+"/"+file,target);
                }
            }
            catch
            {
                try
                {
                    while(moves.Count>0)
                    {
                        var move=moves.Pop();
                        Move(move.to,move.from);
                    }
                }
                catch
                {
                    Debug.LogError("Restore interrupted. Retained backups in "+pending);
                    pending=null;
                    throw;
                }
                throw;
            }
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
            town=null; records=null; rows=null; routes=null; references.Clear();
            if(data) Object.DestroyImmediate(data);
            if(!string.IsNullOrEmpty(pending) && AssetDatabase.IsValidFolder(pending)) AssetDatabase.DeleteAsset(pending);
            Message=message;
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }
    }
}
