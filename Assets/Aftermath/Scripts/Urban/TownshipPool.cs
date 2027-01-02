using System.Collections;
using System.Collections.Generic;
using Unity.Profiling;
using Aftermath.BuildingWorkshop;
using UnityEngine;

namespace Aftermath.Prototype
{
    // Inactive instances belong to one stream. A global bound prevents the
    // inactive pool becoming a second copy of the town.
    internal sealed class TownshipPool
    {
        internal enum Category { Buildings,Trees,Boundaries,Other }
        static readonly int[] CategoryLimits={24,48,96,24};
        static readonly int[] PerPrefab={6,16,32,8};
        sealed class Stats{
            public int retained,hits,misses,evictions;
            public long bytes;
            public ProfilerMarker hit,miss,evict;
        }
        readonly Stats[] stats=new Stats[4];
        readonly Transform storage;
        readonly Dictionary<(GameObject,Category),Stack<GameObject>> free=new();
        readonly Dictionary<EntityId,long> estimates=new();
        readonly long byteLimit;
        long retainedBytes;
        public long RetainedBytes=>retainedBytes;
        public bool MemoryPressure;
        readonly System.Func<bool> nativeStartAllowed;
        readonly Queue<Object> deferredDestroy=new Queue<Object>();
        readonly HashSet<Object> queuedDestroy=new HashSet<Object>();
        const int DestroyBacklogLimit=64;
        public int PendingDestroyCount=>deferredDestroy.Count;
        public bool DestructionBacklogFull=>PendingDestroyCount>=DestroyBacklogLimit;
        public int NativePending {get;private set;}
        public int NativeActivityFrame {get;private set;}=-1;
        int lastNativeStart=-1,nativeCompleted,destroyScheduled;
        double slowestNativeMs;
        string slowestNativePrefab="";
        static readonly ProfilerMarker DestroySubmit=new ProfilerMarker("Township.Retire.DeferredDestroy");
        static readonly ProfilerMarker NativeSubmit=new ProfilerMarker("Township.Async.Submit");
        static readonly ProfilerMarker NativeComplete=new ProfilerMarker("Township.Async.Complete");
        public void DeferDestroy(Object item){
            if(item&&queuedDestroy.Add(item))deferredDestroy.Enqueue(item);
        }
        // Destroy is integrated by Unity at frame end. Limit submissions as
        // well as managed preparation, rather than issuing hundreds in a slice.
        public int FlushDestroy(int limit){
            int count=0,gameObjects=0;
            while(count<limit&&deferredDestroy.Count>0){
                var item=deferredDestroy.Peek();
                bool hierarchy=item is GameObject;
                if(limit!=int.MaxValue&&hierarchy&&gameObjects>=3)break;
                deferredDestroy.Dequeue();queuedDestroy.Remove(item);
                if(!item)continue;
                bool large=hierarchy&&((GameObject)item).transform.childCount>8;
                using(DestroySubmit.Auto())Object.Destroy(item);
                count++;destroyScheduled++;
                if(hierarchy)gameObjects++;
                if(limit!=int.MaxValue&&large)break;
            }
            return count;
        }
        bool MayStartNative()=>lastNativeStart!=Time.frameCount&&(nativeStartAllowed==null||nativeStartAllowed());
        void NativeStarted(){lastNativeStart=NativeActivityFrame=Time.frameCount;NativePending++;}
        void NativeFinished(GameObject prefab,double started,bool cancelled){
            NativePending=Mathf.Max(0,NativePending-1);NativeActivityFrame=Time.frameCount;
            if(cancelled)return;
            nativeCompleted++;double ms=(Time.realtimeSinceStartupAsDouble-started)*1000;
            if(ms>slowestNativeMs){slowestNativeMs=ms;slowestNativePrefab=prefab?prefab.name:"missing";}
        }
        public TownshipPool(Transform parent,long byteLimit,System.Func<bool> nativeStartAllowed=null)
        {
            this.byteLimit=byteLimit;this.nativeStartAllowed=nativeStartAllowed;
            storage=new GameObject("Reusable township objects").transform;
            storage.SetParent(parent,false);
            storage.gameObject.SetActive(false);
            for(int i=0;i<stats.Length;i++){
                string label="Township.Pool."+((Category)i);
                stats[i]=new Stats{hit=new ProfilerMarker(label+".Hit"),miss=new ProfilerMarker(label+".Miss"),evict=new ProfilerMarker(label+".Evict")};
            }
        }
        // Conservative instance-only estimate. Shared mesh/material/texture
        // assets are deliberately not multiplied per rental.
        public long Estimate(GameObject prefab){
            var id=prefab.GetEntityId();
            if(estimates.TryGetValue(id,out long bytes))return bytes;
            if(estimates.Count>=512)estimates.Clear();
            bytes=1024L+prefab.GetComponentsInChildren<Transform>(true).Length*512L+
                prefab.GetComponentsInChildren<Component>(true).Length*512L;
            estimates.Add(id,bytes);return bytes;
        }
        void Miss(Category category,int count=1){
            var item=stats[(int)category];using(item.miss.Auto())item.misses+=count;
        }
        void Decrement(GameObject prefab,Category category){
            var item=stats[(int)category];item.retained--;
            long bytes=Estimate(prefab);item.bytes-=bytes;retainedBytes-=bytes;
        }
        public string Telemetry(){
            var report=new System.Text.StringBuilder();
            for(int i=0;i<stats.Length;i++){
                var item=stats[i];
                report.Append((Category)i).Append(": ").Append(item.retained).Append(" retained / ")
                    .Append((item.bytes/1048576.0).ToString("F1")).Append(" MiB est, ")
                    .Append(item.hits).Append(" hits, ").Append(item.misses).Append(" misses, ")
                    .Append(item.evictions).Append(" evictions; ");
            }
            report.Append("Native requests ").Append(nativeCompleted).Append(" complete, ").Append(NativePending)
                .Append(" pending, longest request wall time ").Append(slowestNativeMs.ToString("F1")).Append(" ms (").Append(slowestNativePrefab)
                .Append("); destruction ").Append(destroyScheduled).Append(" scheduled, ").Append(PendingDestroyCount).Append(" queued.");
            return report.ToString();
        }

        // A lane owns at most one native async request and its unclaimed
        // results. Integration happens under an inactive staging parent;
        // ordinary configuration and activation stay on the main thread.
        internal sealed class AsyncSupply
        {
            readonly TownshipPool pool;
            readonly Transform staging;
            readonly Category category;
            readonly Queue<GameObject> ready=new Queue<GameObject>();
            AsyncInstantiateOperation<GameObject> operation;
            GameObject requested;
            double requestedAt;
            public AsyncSupply(TownshipPool pool,Category category)
            {
                this.pool=pool;this.category=category;
                staging=new GameObject("Async Township staging").transform;
                staging.SetParent(pool.storage,false);
            }
            public bool Prepare(GameObject prefab,int count)
            {
                if(operation!=null){
                    if(!operation.isDone)return false;
                    using(NativeComplete.Auto())foreach(var go in operation.Result)if(go)ready.Enqueue(go);
                    operation=null;pool.NativeFinished(requested,requestedAt,false);
                    if(ready.Count==0)throw new System.InvalidOperationException("Township async prefab creation returned no instances.");
                }
                if(ready.Count>0){
                    if(requested!=prefab)throw new System.InvalidOperationException("Township async prefab order changed.");
                    return true;
                }
                // Never create a new instance when an existing rental is free.
                if(pool.HasAvailable(prefab,category))return true;
                if(!pool.MayStartNative())return false;
                requested=prefab;
                // Buildings are the largest Awake/integration units. Keep
                // their requests single-instance; trees retain small batches.
                int batch=Mathf.Clamp(count,1,category==Category.Buildings?1:2);
                pool.Miss(category,batch);requestedAt=Time.realtimeSinceStartupAsDouble;
                using(NativeSubmit.Auto())operation=Object.InstantiateAsync(prefab,batch,staging);
                pool.NativeStarted();
                return false;
            }
            public GameObject Take(GameObject prefab,Transform parent,bool deferred)
            {
                if(ready.Count>0){
                    if(requested!=prefab)throw new System.InvalidOperationException("Unexpected Township prefab rental.");
                    return pool.Attach(ready.Dequeue(),prefab,parent,deferred);
                }
                return pool.Take(prefab,parent,deferred,category);
            }
            public void Cancel()
            {
                // Cancel guarantees no further instances will be created;
                // completed but unclaimed results are children of staging.
                if(operation!=null){
                    if(!operation.isDone)operation.Cancel();
                    pool.NativeFinished(requested,requestedAt,true);operation=null;
                }
                ready.Clear();
                if(staging)pool.DeferDestroy(staging.gameObject);
            }
        }

        internal sealed class Lease
        {
            readonly TownshipPool pool;
            readonly List<(GameObject prefab, GameObject instance,Category category)> rented=new();
            readonly List<(Transform parent,int count)> generated=new List<(Transform,int)>();
            readonly List<(PropInstance prop,GameObject original)> props=new List<(PropInstance,GameObject)>();
            // An interrupted load can discard a root before Unity ever calls OnDisable.
            public readonly List<TownshipPlants> foliage=new List<TownshipPlants>();
            public readonly List<Object> owned=new List<Object>();
            readonly List<(Renderer renderer,bool original)> fences=new List<(Renderer,bool)>();
            readonly List<(Renderer renderer,Material[] original)> lampMaterials=new List<(Renderer,Material[])>();
            public readonly List<TownshipTreeRange> trees=new List<TownshipTreeRange>();
            public BuildingFocus focus;
            public readonly int ownerId;
            public long EstimatedBytes {get;private set;}
            public int boundaryGroups,boundaryParts,groupedBoundaryParts,bakedSurfaces,instancedTrees,nativeTrees,instancedParts,instancedOutdoor;
            public int RentalCount=>rented.Count;
            public void DeferDestroy(Object item)=>pool.DeferDestroy(item);
            readonly HashSet<Mesh> bakedMeshes=new();
            public void TrackBakedMesh(Mesh mesh){if(mesh)bakedMeshes.Add(mesh);}
            readonly List<GameObject> visualRoots=new();
            readonly HashSet<GameObject> knownRoots=new();
            readonly List<bool> activeBeforeWarm=new();
            int warmCursor;
            bool warmPrepared;
            public bool WarmReady=>warmPrepared&&warmCursor==visualRoots.Count;
            public bool AwakeReady=>!warmPrepared;
            public void TrackRoot(GameObject root){
                if(root&&knownRoots.Add(root))visualRoots.Add(root);
            }
            // Suspend arbitrary visual scripts/real lights by toggling each
            // prepared rental/root, not the entire dense chunk at once.
            // Foliage components retain their immutable GPU buffers separately.
            public void BeginWarm(){
                if(warmPrepared)return;
                warmPrepared=true;warmCursor=0;
                activeBeforeWarm.Clear();
                foreach(var group in foliage)if(group)group.warm=true;
                foreach(var range in trees)if(range)range.SetWarm(true);
                if(plotOverlay)plotOverlay.enabled=false;
                if(plotStages!=null)foreach(var renderer in plotStages)if(renderer)renderer.enabled=false;
            }
            public void WarmStep(bool sleep){
                if(sleep){
                    if(warmCursor>=visualRoots.Count)return;
                    var go=visualRoots[warmCursor++];
                    bool active=go&&go.activeSelf;
                    activeBeforeWarm.Add(active);
                    if(active)go.SetActive(false);
                }else{
                    if(warmCursor>0){
                        int index=--warmCursor;
                        var go=visualRoots[index];bool active=activeBeforeWarm[index];
                        activeBeforeWarm.RemoveAt(index);
                        if(go&&active)go.SetActive(true);
                    }
                    if(warmCursor==0){
                        warmPrepared=false;
                        foreach(var group in foliage)if(group)group.warm=false;
                        foreach(var range in trees)if(range)range.SetWarm(false);
                    }
                }
            }
            public IEnumerator EstimateResources(){
                foreach(var group in foliage){
                    if(group&&group.plants!=null)EstimatedBytes+=group.plants.LongLength*32L;
                    yield return null;
                }
                foreach(var item in owned){
                    if(item)EstimatedBytes+=UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(item);
                    yield return null;
                }
                if(focus!=null)EstimatedBytes+=focus.EstimatedBytes;
                EstimatedBytes+=instancedParts*192L;
                foreach(var range in trees){if(range)EstimatedBytes+=range.InstancedBytes;yield return null;}
                foreach(var mesh in bakedMeshes){
                    if(mesh)EstimatedBytes+=UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(mesh);
                    yield return null;
                }
            }
            public readonly List<Renderer> renderers=new List<Renderer>();
            readonly HashSet<Renderer> knownRenderers=new HashSet<Renderer>();
            bool fencesHidden,vegetationHidden,diagnosticPending;
            public bool DiagnosticsDirty=>fencesHidden||vegetationHidden||diagnosticPending;
            public Renderer plotOverlay;
            public Renderer[] plotStages;
            public void Fence(Renderer renderer){
                fences.Add((renderer,renderer.forceRenderingOff));
                if(fencesHidden)renderer.forceRenderingOff=true;
            }
            public void SetFencesHidden(bool hidden){
                if(fencesHidden==hidden)return;
                fencesHidden=hidden;
                foreach(var item in fences)if(item.renderer)item.renderer.forceRenderingOff=hidden||item.original;
            }
            public void SetVegetationHidden(bool hidden){
                if(vegetationHidden==hidden)return;
                vegetationHidden=hidden;
                foreach(var group in foliage)if(group)group.debugHidden=hidden;
                foreach(var range in trees)if(range)range.SetDebugHidden(hidden);
            }
            public IEnumerator DiagnosticSteps(bool hideFences,bool hideVegetation){
                bool interrupted=diagnosticPending;
                diagnosticPending=true;
                if(interrupted||fencesHidden!=hideFences){
                    foreach(var item in fences){
                        if(item.renderer)item.renderer.forceRenderingOff=hideFences||item.original;
                        yield return null;
                    }
                    fencesHidden=hideFences;
                }
                if(interrupted||vegetationHidden!=hideVegetation){
                    foreach(var group in foliage){
                        if(group)group.debugHidden=hideVegetation;
                        yield return null;
                    }
                    foreach(var range in trees)if(range){
                        var steps=range.DebugSteps(hideVegetation,interrupted);
                        while(steps.MoveNext())yield return null;
                    }
                    vegetationHidden=hideVegetation;
                }
                diagnosticPending=false;
            }
            public void LampMaterials(Renderer renderer,Material[] original)=>lampMaterials.Add((renderer,original));
            readonly MaterialPropertyBlock loadingBlock=new MaterialPropertyBlock();
            static readonly int ChunkOwner=Shader.PropertyToID("_AMChunkOwner");
            readonly Dictionary<Renderer,MaterialPropertyBlock> originals=new();
            readonly List<(Renderer renderer,int slot,MaterialPropertyBlock original)> materialOriginals=new();
            readonly HashSet<Renderer> ownershipOnly=new();
            readonly List<Material> slots=new();
            public Lease(TownshipPool pool,int ownerId){this.pool=pool;this.ownerId=ownerId;}
            public bool OwnershipOnly(Renderer renderer)=>ownershipOnly.Contains(renderer);
            public void HideWhileLoading(GameObject root){
                TrackRoot(root);
                TrackRenderers(root.GetComponentsInChildren<Renderer>(true));
            }
            public void TrackRenderers(Renderer[] parts){
                foreach(var renderer in parts){
                    if(!renderer||!knownRenderers.Add(renderer))continue;
                    renderers.Add(renderer);EstimatedBytes+=256;
                    bool hadBlock=renderer.HasPropertyBlock();
                    MaterialPropertyBlock original=null;
                    if(hadBlock){
                        original=new MaterialPropertyBlock();
                        renderer.GetPropertyBlock(original);
                        if(original.isEmpty)original=null;
                        // Material-index blocks take precedence over the
                        // renderer block; preserve and tag only existing ones.
                        renderer.GetSharedMaterials(slots);
                        for(int i=0;i<slots.Count;i++){
                            renderer.GetPropertyBlock(loadingBlock,i);
                            if(loadingBlock.isEmpty)continue;
                            var previous=new MaterialPropertyBlock();
                            renderer.GetPropertyBlock(previous,i);
                            materialOriginals.Add((renderer,i,previous));
                            loadingBlock.SetFloat(ChunkOwner,ownerId+1);
                            renderer.SetPropertyBlock(loadingBlock,i);
                        }
                    }else ownershipOnly.Add(renderer);
                    originals.Add(renderer,original);
                    renderer.GetPropertyBlock(loadingBlock);
                    loadingBlock.SetFloat(ChunkOwner,ownerId+1);
                    renderer.SetPropertyBlock(loadingBlock);
                }
            }

            public void RegisterLegacy(GameObject root){
                HideWhileLoading(root);
                foreach(var group in root.GetComponentsInChildren<TownshipPlants>(true)){
                    group.ownerId=ownerId;
                    foliage.Add(group);
                }
                foreach(var range in root.GetComponentsInChildren<TownshipTreeRange>(true))trees.Add(range);
                focus.RegisterLegacy(root.transform);
            }

            readonly List<AsyncSupply> supplies=new List<AsyncSupply>(2);
            bool ownsIntegrationBudget;
            float previousIntegrationBudget;
            public AsyncSupply CreateSupply(Category category)
            {
                if(!ownsIntegrationBudget){
                    previousIntegrationBudget=AsyncInstantiateOperation.GetIntegrationTimeMS();
                    // Reserve 1 ms for native integration, separate from the
                    // shared 3 ms managed lane scheduler. Unity treats this
                    // as a target rather than a hard pre-emption limit.
                    AsyncInstantiateOperation.SetIntegrationTimeMS(1f);
                    ownsIntegrationBudget=true;
                }
                var supply=new AsyncSupply(pool,category);
                supplies.Add(supply);return supply;
            }
            public void FinishAsync()
            {
                foreach(var supply in supplies)supply.Cancel();
                supplies.Clear();
                if(ownsIntegrationBudget){
                    AsyncInstantiateOperation.SetIntegrationTimeMS(previousIntegrationBudget);
                    ownsIntegrationBudget=false;
                }
            }
            public GameObject Rent(GameObject prefab,Transform parent,bool deferred=false,AsyncSupply supply=null,Category category=Category.Other)
            {
                var go=supply==null?pool.Take(prefab,parent,deferred,category):supply.Take(prefab,parent,deferred);
                rented.Add((prefab,go,category));EstimatedBytes+=pool.Estimate(prefab);TrackRoot(go);
                if(!deferred)HideWhileLoading(go);
                return go;
            }

            public GameObject Workshop(GameObject prefab,Transform parent)=>Workshop(prefab,parent,null);
            public GameObject Workshop(GameObject prefab,Transform parent,AsyncSupply supply)
            {
                bool building=prefab.GetComponent<WorkshopBuilding>()!=null;
                var go=Rent(prefab,parent,true,supply,building?Category.Buildings:Category.Boundaries);
                if(!building){HideWhileLoading(go);go.SetActive(prefab.activeSelf);return go;}
                // Remember authored children. Row-specific signs, socket props
                // and generated roof/prop meshes must not survive recycling.
                generated.Add((go.transform,go.transform.childCount));
                foreach(var sign in go.GetComponentsInChildren<ShopSign>(true))
                    generated.Add((sign.transform,sign.transform.childCount));
                foreach(var prop in go.GetComponentsInChildren<PropInstance>(true))
                {
                    generated.Add((prop.transform,prop.transform.childCount));
                    if(!prop.visual) continue;
                    // Populate can replace the model and change its materials.
                    var original=prop.visual;
                    props.Add((prop,original));
                    prop.visual=Object.Instantiate(original,prop.transform,false);
                    original.SetActive(false);
                }
                return go;
            }

            static readonly ProfilerMarker Deactivate=new ProfilerMarker("Township.Retire.Deactivation");
            static readonly ProfilerMarker Restore=new ProfilerMarker("Township.Retire.Restoration");
            static readonly ProfilerMarker Recycle=new ProfilerMarker("Township.Retire.Recycling");
            static readonly ProfilerMarker Destruction=new ProfilerMarker("Township.Retire.Destruction");
            bool released;
            public void DisposeResources()
            {
                FinishAsync();
                focus?.Dispose();
                foreach(var group in foliage)if(group)group.ReleaseBuffer();
                foliage.Clear();
                foreach(var item in owned)if(item)Object.Destroy(item);
                owned.Clear();
            }
            public IEnumerator ReleaseSteps(GameObject root)
            {
                if(released)yield break;
                released=true;
                FinishAsync();
                // Stop tree refresh before returning any renderer to another lease.
                foreach(var range in trees)if(range){
                    range.BeginRetirement();
                    var reset=range.ResetOcclusionSteps();
                    while(reset.MoveNext())yield return null;
                    range.enabled=false;
                    yield return null;
                }
                // Nested rentals (fences and posts) detach before their parent.
                // The storage parent is inactive, splitting OnDisable work.
                for(int i=rented.Count-1;i>=0;i--){
                    using(Deactivate.Auto())if(rented[i].instance)rented[i].instance.transform.SetParent(pool.storage,false);
                    yield return null;
                }
                using(Deactivate.Auto())if(root)root.SetActive(false);
                yield return null;
                // Warm suspension changed activeSelf. Restore only while
                // rents are under inactive storage, never in the live scene.
                while(warmCursor>0){
                    int index=--warmCursor;
                    var go=visualRoots[index];
                    if(go&&activeBeforeWarm[index])go.SetActive(true);
                    yield return null;
                }

                if(focus!=null){
                    var steps=focus.DisposeSteps(true);
                    while(steps.MoveNext())yield return null;
                }
                // Restore exactly the authored blocks captured before ownership
                // tagging. Clearing originally empty blocks permits future batching.
                foreach(var pair in originals){
                    using(Restore.Auto())if(pair.Key)pair.Key.SetPropertyBlock(pair.Value);
                    yield return null;
                }
                foreach(var item in materialOriginals){
                    using(Restore.Auto())if(item.renderer)item.renderer.SetPropertyBlock(item.original,item.slot);
                    yield return null;
                }
                foreach(var item in fences){
                    using(Restore.Auto())if(item.renderer&&item.renderer.forceRenderingOff!=item.original)item.renderer.forceRenderingOff=item.original;
                    yield return null;
                }
                foreach(var item in lampMaterials){
                    using(Restore.Auto())if(item.renderer)item.renderer.sharedMaterials=item.original;
                    yield return null;
                }
                foreach(var entry in props){
                    using(Restore.Auto())if(entry.prop&&entry.original){
                        entry.prop.visual=entry.original;
                        entry.original.SetActive(true);
                    }
                    yield return null;
                }
                foreach(var entry in generated)if(entry.parent)
                    for(int i=entry.parent.childCount-1;i>=entry.count;i--){
                        using(Destruction.Auto()){
                            var extra=entry.parent.GetChild(i);
                            extra.SetParent(pool.storage,false);
                            pool.DeferDestroy(extra.gameObject);
                        }
                        yield return null;
                    }
                foreach(var entry in rented){
                    using(Recycle.Auto())if(entry.instance)pool.Return(entry.prefab,entry.instance,entry.category);
                    yield return null;
                }
                foreach(var group in foliage){
                    using(Destruction.Auto())if(group)group.ReleaseBuffer();
                    yield return null;
                }
                foreach(var item in owned){
                    using(Destruction.Auto())if(item)pool.DeferDestroy(item);
                    yield return null;
                }
                using(Destruction.Auto())if(root)pool.DeferDestroy(root);
                rented.Clear();generated.Clear();props.Clear();fences.Clear();
                lampMaterials.Clear();renderers.Clear();knownRenderers.Clear();
                foliage.Clear();owned.Clear();trees.Clear();focus=null;originals.Clear();materialOriginals.Clear();ownershipOnly.Clear();visualRoots.Clear();knownRoots.Clear();activeBeforeWarm.Clear();
            }
        }

        bool HasAvailable(GameObject prefab,Category category)
        {
            if(!free.TryGetValue((prefab,category),out var stack))return false;
            while(stack.Count>0&&!stack.Peek()){stack.Pop();Decrement(prefab,category);}
            if(stack.Count==0){free.Remove((prefab,category));return false;}
            return true;
        }

        GameObject Take(GameObject prefab,Transform parent,bool deferred,Category category)
        {
            GameObject go=null;
            if(free.TryGetValue((prefab,category),out var stack)){
                while(!go&&stack.Count>0){go=stack.Pop();Decrement(prefab,category);}
                if(stack.Count==0)free.Remove((prefab,category));
            }
            if(!go){Miss(category);go=Object.Instantiate(prefab,storage,false);}
            else{var item=stats[(int)category];using(item.hit.Auto())item.hits++;}
            return Attach(go,prefab,parent,deferred);
        }

        GameObject Attach(GameObject go,GameObject prefab,Transform parent,bool deferred)
        {
            go.transform.localPosition=prefab.transform.localPosition;
            go.transform.localRotation=prefab.transform.localRotation;
            go.transform.localScale=prefab.transform.localScale;
            // Storage is inactive, so a complete model can be configured before
            // its first active frame even while the chunk root is already active.
            go.SetActive(!deferred&&prefab.activeSelf);
            go.transform.SetParent(parent,false);
            return go;
        }

        void Return(GameObject prefab,GameObject go,Category category)
        {
            var key=(prefab,category);var item=stats[(int)category];
            free.TryGetValue(key,out var stack);
            long bytes=Estimate(prefab);int index=(int)category;
            if(MemoryPressure||item.retained>=CategoryLimits[index]||(stack!=null&&stack.Count>=PerPrefab[index])||retainedBytes+bytes>byteLimit){
                using(item.evict.Auto())item.evictions++;
                DeferDestroy(go);return;
            }
            if(stack==null)free.Add(key,stack=new Stack<GameObject>());
            stack.Push(go);item.retained++;item.bytes+=bytes;retainedBytes+=bytes;
        }
        public IEnumerator Trim(){
            var keys=new List<(GameObject,Category)>(free.Keys);
            foreach(var key in keys){
                var item=stats[(int)key.Item2];
                while(free.TryGetValue(key,out var stack)&&stack.Count>0){
                    var go=stack.Pop();Decrement(key.Item1,key.Item2);
                    if(stack.Count==0)free.Remove(key);
                    using(item.evict.Auto())item.evictions++;
                    if(go)DeferDestroy(go);
                    yield return null;
                }
            }
        }
    }
}
