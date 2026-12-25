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

        static readonly string[] Units={"buildings","plots","decals","plants and trees","lights"};
        static readonly List<string> events=new List<string>();
        static Vector2 logScroll;
        static string logTown;
        static int first,last,rebuilt,reused;
        static bool prepare,success;
        static double elapsed;

        static void Log(string line)
        {
            events.Add(DateTime.Now.ToString("HH:mm:ss")+"   "+line);
        }

        public static void Begin(TownshipSettings settings,int pass,bool allLayers=false)
        {
            if(Busy || !settings.bake || !settings.terrain) return;
            town=settings;
            logTown=AssetDatabase.GetAssetPath(settings);
            events.Clear();
            logScroll=Vector2.zero;
            first=layer=pass;
            last=allLayers?Names.Length-1:pass;
            index=rebuilt=reused=0;
            paused=success=false;
            prepare=true;
            cleanup=null;
            began=EditorApplication.timeSinceStartup;
            Message=allLayers?"Starting all five layers":"Starting "+Names[layer];
            Log(settings.name+" • "+Message);
            EditorApplication.update+=Tick;
            AssemblyReloadEvents.beforeAssemblyReload+=Cancel;
            EditorApplication.quitting+=Cancel;
        }

        static void PreparePass()
        {
            if(!town || !town.bake || town.bake.plan!=town.mockup)
                throw new InvalidOperationException("Update the building mockup before baking.");
            string folder=Path.GetDirectoryName(logTown).Replace('\\','/');
            string guid=AssetDatabase.AssetPathToGUID(logTown);
            if(!AssetDatabase.IsValidFolder(folder+"/Resources")) AssetDatabase.CreateFolder(folder,"Resources");
            key="Town_"+guid+"_"+layer;
            destination=folder+"/Resources/"+key;
            pending=null;
            changed.Clear();
            int length=Names.Length*TownshipPlan.Total;
            records=town.records?.Length==length?(TownshipSettings.ChunkRecord[])town.records.Clone():new TownshipSettings.ChunkRecord[length];
            total=0; bytes=0;
            TownshipChecks.Validate(town.bake);
            data=Object.Instantiate(town.bake);
            data.settings=town.options;
            if(layer>=3) new TownshipPlanner(data.plan.rules).Refresh(data,layer);
            PrepareKeys();
            prepare=false;
            Message="Processing "+Names[layer];
            Log(Message);
        }

        public static void Draw(TownshipSettings settings,bool expanded)
        {
            bool hasRun=events.Count>0 && logTown==AssetDatabase.GetAssetPath(settings);
            if(!hasRun)
            {
                if(expanded) EditorGUILayout.HelpBox("Each layer runs one chunk at a time. Unchanged chunks are reused.",MessageType.Info);
                return;
            }
            if(!Busy && !expanded){ EditorGUILayout.HelpBox(Message,MessageType.Info); return; }
            int steps=last-first+1;
            int done=(layer-first)*TownshipPlan.Total+index;
            int count=steps*TownshipPlan.Total;
            float fraction=success?1f:Mathf.Min(.999f,done/(float)count);
            EditorGUI.ProgressBar(EditorGUILayout.GetControlRect(false,22),fraction,
                $"{Mathf.FloorToInt(fraction*100)}%   •   Layer {layer-first+1}/{steps}   •   {Names[layer]}");
            GUILayout.Label($"Current layer   {index} / {TownshipPlan.Total} chunks");
            GUILayout.Label($"Run total   {rebuilt} rebuilt   •   {reused} reused");
            EditorGUILayout.HelpBox(Message,MessageType.Info);
            double seconds=Busy?EditorApplication.timeSinceStartup-began:elapsed;
            GUILayout.Label($"{seconds:0}s elapsed   •   Unity allocated {UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong()/1048576} MB");
            if(Busy)
            {
                using(new EditorGUILayout.HorizontalScope())
                {
                    if(GUILayout.Button(paused?"Resume":"Pause"))
                    {
                        paused=!paused;
                        Log(paused?"Paused":"Resumed");
                    }
                    if(GUILayout.Button("Cancel")) Cancel();
                }
            }
            if(expanded) DrawEvents();
        }

        static void DrawEvents()
        {
            GUILayout.Label("Event log  •  newest first",EditorStyles.boldLabel);
            // Only draw the visible rows, even for a full 1,280-step run.
            const float line=20;
            var rect=EditorGUILayout.GetControlRect(false,300);
            var content=new Rect(0,0,Mathf.Max(1,rect.width-18),Mathf.Max(rect.height,events.Count*line));
            logScroll=GUI.BeginScrollView(rect,logScroll,content);
            int start=Mathf.Max(0,(int)(logScroll.y/line));
            int end=Mathf.Min(events.Count,start+2+(int)(rect.height/line));
            for(int i=start;i<end;i++)
            {
                string entry=events[events.Count-1-i];
                GUI.Label(new Rect(0,i*line,content.width,line),new GUIContent(entry,entry),EditorStyles.miniLabel);
            }
            GUI.EndScrollView();
        }

        static void Tick()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode){ Cancel(); return; }
            if(paused || cleanup!=null && !cleanup.isDone) return;
            try
            {
                if(prepare)
                {
                    PreparePass();
                    UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
                    return;
                }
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
                    if(reuse) reused++; else rebuilt++;
                    Log($"Chunk {index} • {(reuse?"reused":"built")} • {records[slot].items:N0} {Units[layer]}");
                    Message=$"{Names[layer]} • {changed.Count} rebuilt • {index-changed.Count} reused • {bytes/1048576f:0.0} MB";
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
                Log("Saved "+Message);
                if(layer<last)
                {
                    ReleasePass();
                    layer++;
                    index=0;
                    prepare=true;
                    Message="Preparing "+Names[layer];
                    cleanup=Resources.UnloadUnusedAssets();
                    UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
                    return;
                }
                success=true;
                Finish(first==last?"Complete • "+Message:
                    $"All layers complete for {TownshipPlan.Total} chunks. Open Town review to select the colony start.");
            }
            catch(Exception e)
            {
                string step=prepare?"preparation":index>=TownshipPlan.Total?"publishing":"chunk "+(index+1);
                Finish(Names[layer]+" stopped during "+step+". "+e.Message);
                Debug.LogException(e);
            }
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

        static void Cancel()=>Finish("Cancelled. Previously published layers are retained.");

        static void ReleasePass()
        {
            records=null; rows=null; routes=null; references.Clear();
            if(data) Object.DestroyImmediate(data);
            data=null;
            if(!string.IsNullOrEmpty(pending) && AssetDatabase.IsValidFolder(pending)) AssetDatabase.DeleteAsset(pending);
            pending=null;
        }

        static void Finish(string message)
        {
            EditorApplication.update-=Tick;
            AssemblyReloadEvents.beforeAssemblyReload-=Cancel;
            EditorApplication.quitting-=Cancel;
            town=null;
            elapsed=EditorApplication.timeSinceStartup-began;
            ReleasePass();
            Log(message);
            Message=message;
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }
    }
}
