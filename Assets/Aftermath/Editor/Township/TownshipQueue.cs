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
        static int across,chunkCount;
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
                // Template dimensions and ground masks affect generated surfaces.
                if(obj is Aftermath.Buildings.BuildingTemplate || ((layer==0||layer==3)&&obj is GameObject))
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
            var keyBuilder=new StringBuilder("Township-records-v2|").Append(layer).Append('|').Append(r.seed);
            // Visual payload schema versions are per pass; lighting is unchanged.
            if(layer==0)keyBuilder.Append("|boundary-groups-v24|surface-mesh-v23|outdoor-instances-v23|");
            if(layer==1)keyBuilder.Append("|surface-mesh-v23|");
            if(layer==2)keyBuilder.Append("|decal-mesh-v23|");
            if(layer==3)keyBuilder.Append("|tree-prototypes-v23|");
            if(layer==0||layer==1||layer==3)keyBuilder.Append("|garden-obstacles-v9|");
            if(layer!=4)keyBuilder.Append("|road-corners-v31|");
            if(layer==1||layer==3)keyBuilder.Append("|underplant-v31|");
            if(layer==3)keyBuilder.Append("|industrial-building-buffer-v35|");
            if(layer==4)keyBuilder.Append("|road-driven-lamps-v35|");
            if(data.plan.river?.Active==true)
            {
                keyBuilder.Append(layer==0 || layer==3 ? "|river-v2|" : "|river-v1|").Append(Stable(data.plan.river));
                if(layer==0)keyBuilder.Append(Stable(new Reference{target=opt.bridgeParapet}));
            }
            if(layer==0)keyBuilder.Append("|plot-wetness-v3|");
            if(layer==1||layer==3)keyBuilder.Append("|shared-rear-v3-industrial|")
                .Append(ListKey(new List<TownshipPlan.District>(data.plan.districts??Array.Empty<TownshipPlan.District>())))
                .Append(Stable(new Vector2(r.industry,r.housing))).Append(r.shops);
            if(across!=TownshipPlan.DefaultAcross) keyBuilder.Append("|across=").Append(across);
            if(layer!=4) keyBuilder.Append(Stable(new Vector4(r.arterialWidth,r.secondaryWidth,r.linkWidth,r.localWidth)))
                .Append(Stable(new Vector2(r.pavement,r.rounding)));
            // Filter by the fields consumed by each pass. Changing decal artwork
            // must not change the road geometry or vegetation keys.
            if(layer==0)
            {
                keyBuilder.Append("|road-strips-v1|");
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
                keyBuilder.Append("moss-rotation-v1").Append(lib.enableRoadDecals).Append(Stable(new Vector2(lib.kerbWidth,lib.kerbFaceWidth)));
                foreach(var category in new[]{lib.asphaltCracks,lib.asphaltWorn,lib.oilStains,lib.pavementCracks,
                    lib.pavementDirt,lib.mossPatches,lib.drainCovers,lib.manholeCovers}) keyBuilder.Append(Stable(category));
            }
            if(layer==1 || layer==3)
            {
                if(lib.plotMappings!=null) keyBuilder.Append(ListKey(new List<UrbanSurfaceLibrary.PlotMapping>(lib.plotMappings)));
                if(layer==1)
                    keyBuilder.Append("paved-v1").Append(cfg.enableDecorations).Append(cfg.enableTransitions).Append(Stable(cfg.dirtPatches))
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
            if(layer==3) keyBuilder.Append("garden-foliage-v1").Append(opt.vegetation).Append(opt.trees).Append(Stable(new Vector2(opt.wind,0)))
                .Append(ListKey(new List<Vector2>(opt.ranges))).Append(ListKey(new List<float>(opt.zoomLimits)));
            if(layer==4) keyBuilder.Append("diffuser-v2").Append(Stable(new TownshipBake.Options{lamp=opt.lamp,lampEmission=opt.lampEmission,fixtures=opt.fixtures,
                lampHeight=opt.lampHeight,intensity=opt.intensity}));
            global=Hash128.Compute(keyBuilder.ToString()).ToString();
            routes=new string[data.plan.routes.Length];
            rows=new string[data.rows.Length];
        }

        static string Fingerprint(int i)
        {
            var slice=data.slices[i];
            if(layer==4 && slice.lamps.Count==0 || layer==2 && slice.routes.Count==0 ||
                layer==0 && slice.routes.Count==0 && slice.rows.Count==0 && data.plan.river?.Active!=true)
                return "empty-records-v2";
            var keyBuilder=new StringBuilder(global).Append('|').Append(i);
            if(layer==1||layer==3)keyBuilder.Append(Convert.ToBase64String(data.plan.GetChunk(i%across,i/across).cells));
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
        static string lastStats, lastHeading;
        static readonly SortedDictionary<string,int> breakdown=new SortedDictionary<string,int>();
        static string SizeText(long n)=>EditorUtility.FormatBytes(n);

        static void Log(string line)
        {
            events.Add(DateTime.Now.ToString("HH:mm:ss")+"   "+line);
        }

        public static void Begin(TownshipSettings settings,int pass,bool allLayers=false)
        {
            if(Busy || !settings.bake || !settings.terrain) return;
            town=settings;
            across=settings.bake.plan.rules.Across;
            chunkCount=across*across;
            logTown=AssetDatabase.GetAssetPath(settings);
            events.Clear();
            lastStats=null; breakdown.Clear();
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
            int length=Names.Length*chunkCount;
            records=town.records?.Length==length?(TownshipSettings.ChunkRecord[])town.records.Clone():new TownshipSettings.ChunkRecord[length];
            total=0; bytes=0;
            TownshipChecks.Validate(town.bake);
            data=Object.Instantiate(town.bake);
            data.settings=town.options;
            if(layer>=3) new TownshipPlanner(data.plan.rules).Refresh(data,layer);
            if(layer==3 && data.plan.river?.Active==true) TownshipSettings.RiverPlants(data.settings.surfaces.decorations);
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
            int done=(layer-first)*chunkCount+index;
            int count=steps*chunkCount;
            float fraction=success?1f:Mathf.Min(.999f,done/(float)count);
            EditorGUI.ProgressBar(EditorGUILayout.GetControlRect(false,22),fraction,
                $"{Mathf.FloorToInt(fraction*100)}%   •   Layer {layer-first+1}/{steps}   •   {Names[layer]}");
            GUILayout.Label($"Current layer   {index} / {chunkCount} chunks");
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
            if(expanded)
            {
                DrawEvents();
                if(lastStats!=null)
                {
                    GUILayout.Label(lastHeading,EditorStyles.boldLabel);
                    EditorGUILayout.HelpBox(lastStats,MessageType.None);
                    if(breakdown.Count>0) GUILayout.Label("Buildings owned by this chunk",EditorStyles.boldLabel);
                    foreach(var item in breakdown) EditorGUILayout.LabelField(item.Key,item.Value.ToString());
                }
            }
        }

        static void DrawEvents()
        {
            GUILayout.Label("Event log  •  newest first",EditorStyles.boldLabel);
            // Only draw the visible rows, even for a full 1,280-step run.
            const float line=20;
            var rect=EditorGUILayout.GetControlRect(false,210);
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
                while(index<chunkCount)
                {
                    var timer=System.Diagnostics.Stopwatch.StartNew();
                    int slot=layer*chunkCount+index;
                    var entry=records[slot];
                    string hash=Fingerprint(index);
                    string path=destination+"/"+index;
                    bool reuse=entry.inputs==hash && File.Exists(path+".asset") && new FileInfo(path+".asset").Length==entry.bytes;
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
                        Write(timer);
                        records[slot]=new TownshipSettings.ChunkRecord{inputs=hash,items=total-previous,bytes=bytes-priorBytes};
                        changed.Add(index);
                    }
                    else { total+=entry.items; bytes+=entry.bytes; }
                    index++;
                    if(reuse) reused++; else rebuilt++;
                    Log($"#{index} • {(reuse?"reused":"staged")} • {records[slot].items:N0} {Units[layer]} • {SizeText(records[slot].bytes)} • {timer.Elapsed.TotalMilliseconds:0} ms");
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
                    // Invalidate only after successful staged publication, never on cancellation.
                    if(changed.Count>0&&layer==0)town.completed&=1;
                    if(changed.Count>0&&layer==1)town.completed&=~(1<<3);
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
                    $"All layers complete for {chunkCount} chunks. Open Town review to select the colony start.");
            }
            catch(Exception e)
            {
                string step=prepare?"preparation":index>=chunkCount?"publishing":"chunk "+(index+1);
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
                foreach(string suffix in new[]{"_data.asset",".prefab",".asset"})
                {
                    string file=i+suffix;
                    string target=destination+"/"+file;
                    if(File.Exists(target)) Transfer(target,pending+"/old_"+file);
                    if(suffix==".asset") Transfer(pending+"/"+file,target);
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

        static void Write(System.Diagnostics.Stopwatch timer)
        {
            var owned=new List<Object>();
            var scene=EditorSceneManager.NewPreviewScene();
            var output=ScriptableObject.CreateInstance<TownshipPayload>();
            int vertices=0, triangles=0, marks=0, plants=0, boundaryGroups=0,boundaryParts=0,groupedParts=0;
            var bakedMeshes=new List<Mesh>();
            var boundaryDiagnostics=new Dictionary<string,int>();
            try
            {
                var root=new GameObject("Layer "+layer);
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root,scene);
                root.transform.rotation=WorldPlane.GridRotation;
                total+=new TownshipConstruction(data,root.transform,owned).Layer(index,layer,output);
                // Only procedurally fitted geometry is emitted by Layer. Never
                // traverse or copy a published prefab's meshes or materials.
                foreach(var filter in root.GetComponentsInChildren<MeshFilter>(true))
                {
                    var mesh=filter.sharedMesh;
                    if(!mesh || EditorUtility.IsPersistent(mesh) || !owned.Contains(mesh))
                        throw new InvalidOperationException("Unexpected external mesh in Township geometry.");
                    var renderer=filter.GetComponent<MeshRenderer>();
                    var material=renderer.sharedMaterial;
                    var piece=new TownshipPayload.Surface{
                        position=root.transform.InverseTransformPoint(filter.transform.position),
                        rotation=Quaternion.Inverse(root.transform.rotation)*filter.transform.rotation,
                        texture=material.HasProperty("_MainTex")?material.GetTexture("_MainTex"):null,
                        order=renderer.sortingOrder,paved=filter.name=="Workshop pavement"||filter.name.StartsWith("Workshop hard • ",StringComparison.Ordinal)||filter.name=="Industrial concrete",vertices=mesh.vertices,uv=mesh.uv,
                        colours=mesh.colors32,triangles=mesh.triangles};
                    if(piece.texture==Texture2D.whiteTexture) piece.texture=null;
                    if(layer==0)piece.PackRoad();
                    vertices+=piece.VertexCount;
                    triangles+=piece.IndexCount/3;
                    output.surfaces.Add(piece);
                }
                for(int i=0;i<output.surfaces.Count;i++){
                    var piece=output.surfaces[i];piece.BakeMesh(owned);output.surfaces[i]=piece;bakedMeshes.Add(piece.bakedMesh);
                }
                foreach(var g in output.marks){
                    marks+=g.records.Count;
                    if(g.records.Count==0)continue;
                    var piece=TownshipPayload.MarkSurface(g);piece.BakeMesh(owned);g.bakedMesh=piece.bakedMesh;bakedMeshes.Add(g.bakedMesh);
                }
                for(int i=0;i<output.rows.Count;i++){
                    var row=output.rows[i];row.boundaryPlan=UrbanBuildingVisuals.BakeBoundaryPlan(row,root.transform,owned,boundaryDiagnostics);
                    output.rows[i]=row;boundaryParts+=row.boundaryPlan.parts.Count;
                    foreach(var group in row.boundaryPlan.groups){
                        boundaryGroups++;groupedParts+=group.parts.Length;
                        foreach(var section in group.sections)bakedMeshes.Add(section.mesh);
                    }
                }
                if(boundaryParts>0){
                    var report=new StringBuilder($"Township boundary bake chunk {index+1}: {groupedParts}/{boundaryParts} parts in {boundaryGroups} runs. ");
                    var names=new List<string>(boundaryDiagnostics.Keys);names.Sort(StringComparer.Ordinal);
                    foreach(var name in names)report.Append(name).Append(": ").Append(boundaryDiagnostics[name]).Append("; ");
                    if(groupedParts==0)Debug.LogWarning(report.ToString());else Debug.Log(report.ToString());
                }
                output.BakeStaticPrototypes();
                foreach(var g in output.plants) plants+=g.records.Length;
                string path=pending+"/"+index+".asset";
                double built=timer.Elapsed.TotalMilliseconds;
                AssetDatabase.CreateAsset(output,path);
                foreach(var mesh in bakedMeshes)AssetDatabase.AddObjectToAsset(mesh,output);
                EditorUtility.SetDirty(output);
                AssetDatabase.SaveAssetIfDirty(output);
                if(!EditorUtility.IsPersistent(output) || !File.Exists(path)) throw new IOException("Failed to write "+path);
                long size=new FileInfo(path).Length;
                bytes+=size;
                double written=timer.Elapsed.TotalMilliseconds;
                breakdown.Clear();
                int houses=0;
                foreach(int id in data.slices[index].rows)
                {
                    var row=data.rows[id];
                    if(row.owner!=index) continue;
                    for(int j=0;j<row.count;j++)
                    {
                        var t=row.At(j);
                        string title=string.IsNullOrWhiteSpace(t.displayName)?t.name:t.displayName;
                        breakdown.TryGetValue(title,out int count);
                        breakdown[title]=count+1;
                        houses++;
                    }
                }
                lastHeading=$"Last bake • #{index+1} ({index%across}, {index/across}) • {Names[layer]}";
                lastStats=$"{SizeText(size)} layer file • {written:0} ms ({built:0} build, {written-built:0} write)\n"+
                    $"{vertices:N0} vertices • {triangles:N0} triangles • {output.surfaces.Count} fitted surfaces\n"+
                    $"{output.rows.Count} building rows • {marks:N0} decals • {plants:N0} plants\n"+
                    $"{output.trees.Count} trees • {output.lamps.Count} lights • {houses} buildings in chunk\n"+
                    $"{groupedParts}/{boundaryParts} boundary parts → {boundaryGroups} runs • {bakedMeshes.Count} baked meshes";
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
                foreach(var item in owned) if(item && !EditorUtility.IsPersistent(item)) Object.DestroyImmediate(item);
                if(output && !EditorUtility.IsPersistent(output)) Object.DestroyImmediate(output);
            }
        }

        // Only known generated file names, directly under this town's output
        // folders. Never delete a whole town, a layout, or shared Workshop art.
        public static void ClearBakedData(TownshipSettings settings)
        {
            if(Busy || !settings || !EditorUtility.IsPersistent(settings)) return;
            string asset=AssetDatabase.GetAssetPath(settings);
            string folder=Path.GetDirectoryName(asset).Replace('\\','/');
            string guid=AssetDatabase.AssetPathToGUID(asset);
            if(string.IsNullOrEmpty(guid) || !folder.StartsWith("Assets/",StringComparison.Ordinal))
            {
                EditorUtility.DisplayDialog("Clear baked data","Select a saved town under Assets first.","OK");
                return;
            }
            var dirs=new List<string>();
            var files=new List<string>();
            long size=0;
            for(int i=0;i<Names.Length;i++)
            {
                string dir=folder+"/Resources/Town_"+guid+"_"+i;
                if(AssetDatabase.IsValidFolder(dir)) dirs.Add(dir);
            }
            // Older cancelled jobs used a random staging name within the town.
            // Don't guess ownership when multiple town settings share a folder.
            bool soleOwner=true;
            foreach(string path in Directory.GetFiles(folder,"*.asset"))
            {
                string candidate=path.Replace('\\','/');
                if(candidate!=asset && AssetDatabase.GetMainAssetTypeAtPath(candidate)==typeof(TownshipSettings))
                { soleOwner=false; break; }
            }
            if(soleOwner && folder.StartsWith("Assets/Aftermath/TownshipData/",StringComparison.Ordinal))
                foreach(string dir in AssetDatabase.GetSubFolders(folder))
                    if(Regex.IsMatch(Path.GetFileName(dir),@"^Pending_[0-9a-f]{32}$")) dirs.Add(dir);
            foreach(string dir in dirs)
            foreach(string file in Directory.GetFiles(dir))
            {
                string name=Path.GetFileName(file);
                var match=Regex.Match(name,@"^(?:old_)?([0-9]{1,3})(?:_data\.asset|\.prefab|\.asset)$");
                if(!match.Success || int.Parse(match.Groups[1].Value)>=settings.rules.Total) continue;
                string path=file.Replace('\\','/');
                if(name.EndsWith(".asset"))
                {
                    var type=AssetDatabase.GetMainAssetTypeAtPath(path);
                    if(type!=(name.EndsWith("_data.asset")?typeof(TownshipResources):typeof(TownshipPayload))) continue;
                }
                size+=new FileInfo(path).Length;
                files.Add(path);
            }
            if(files.Count==0 && settings.completed==0)
            {
                EditorUtility.DisplayDialog("Clear baked data","No generated chunks found for "+settings.name+". Cancelled jobs normally remove staged files.","OK");
                return;
            }
            if(!EditorUtility.DisplayDialog("Clear baked data",
                $"Remove {files.Count:N0} generated files ({SizeText(size)}) for {settings.name}?\n{folder}\n\nKeeps terrain, town settings, packed layout and Workshop assets. Rebuild before streaming. This cannot be undone.",
                "Clear baked data","Cancel")) return;
            int failed=0;
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach(string file in files) if(!AssetDatabase.DeleteAsset(file)) failed++;
            }
            finally { AssetDatabase.StopAssetEditing(); }
            foreach(string dir in dirs)
                if(Directory.Exists(dir) && Directory.GetFileSystemEntries(dir).Length==0) AssetDatabase.DeleteAsset(dir);
            settings.completed=0;
            settings.records=null;
            settings.paths=new string[Names.Length];
            settings.totals=new int[Names.Length];
            settings.sizes=new long[Names.Length];
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssetIfDirty(settings);
            foreach(var terrain in Terrain.activeTerrains)
                if(terrain.terrainData==settings.terrain && terrain.TryGetComponent<TownshipStream>(out var stream))
                {
                    stream.start=-1; stream.layers=null;
                    EditorSceneManager.MarkSceneDirty(terrain.gameObject.scene);
                }
            logTown=null;
            EditorUtility.DisplayDialog("Clear baked data",$"Removed {files.Count-failed:N0} files. {failed} failed. Save the scene to keep streaming disabled.","OK");
        }

        static void Cancel()=>Finish("Cancelled. Staged files discarded. Published layers retained.");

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
