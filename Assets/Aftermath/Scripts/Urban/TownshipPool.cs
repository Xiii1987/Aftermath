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
        readonly Transform storage;
        readonly Dictionary<GameObject,Stack<GameObject>> free=new Dictionary<GameObject,Stack<GameObject>>();
        int retained;
        public TownshipPool(Transform parent)
        {
            storage=new GameObject("Reusable township objects").transform;
            storage.SetParent(parent,false);
            storage.gameObject.SetActive(false);
        }

        // A lane owns at most one native async request and its unclaimed
        // results. Integration happens under an inactive staging parent;
        // ordinary configuration and activation stay on the main thread.
        internal sealed class AsyncSupply
        {
            readonly TownshipPool pool;
            readonly Transform staging;
            readonly Queue<GameObject> ready=new Queue<GameObject>();
            AsyncInstantiateOperation<GameObject> operation;
            GameObject requested;
            public AsyncSupply(TownshipPool pool)
            {
                this.pool=pool;
                staging=new GameObject("Async Township staging").transform;
                staging.SetParent(pool.storage,false);
            }
            public bool Prepare(GameObject prefab,int count)
            {
                if(operation!=null){
                    if(!operation.isDone)return false;
                    foreach(var go in operation.Result)if(go)ready.Enqueue(go);
                    operation=null;
                    if(ready.Count==0)throw new System.InvalidOperationException("Township async prefab creation returned no instances.");
                }
                if(ready.Count>0){
                    if(requested!=prefab)throw new System.InvalidOperationException("Township async prefab order changed.");
                    return true;
                }
                // Never create a new instance when an existing rental is free.
                if(pool.HasAvailable(prefab))return true;
                requested=prefab;
                operation=Object.InstantiateAsync(prefab,Mathf.Clamp(count,1,4),staging);
                return false;
            }
            public GameObject Take(GameObject prefab,Transform parent,bool deferred)
            {
                if(ready.Count>0){
                    if(requested!=prefab)throw new System.InvalidOperationException("Unexpected Township prefab rental.");
                    return pool.Attach(ready.Dequeue(),prefab,parent,deferred);
                }
                return pool.Take(prefab,parent,deferred);
            }
            public void Cancel()
            {
                // Cancel guarantees no further instances will be created;
                // completed but unclaimed results are children of staging.
                if(operation!=null&&!operation.isDone)operation.Cancel();
                operation=null;
                ready.Clear();
                if(staging)Object.Destroy(staging.gameObject);
            }
        }

        internal sealed class Lease
        {
            readonly TownshipPool pool;
            readonly List<(GameObject prefab, GameObject instance)> rented=new List<(GameObject,GameObject)>();
            readonly List<(Transform parent,int count)> generated=new List<(Transform,int)>();
            readonly List<(PropInstance prop,GameObject original)> props=new List<(PropInstance,GameObject)>();
            // An interrupted load can discard a root before Unity ever calls OnDisable.
            public readonly List<TownshipPlants> foliage=new List<TownshipPlants>();
            public readonly List<Object> owned=new List<Object>();
            readonly List<(Renderer renderer,bool original)> fences=new List<(Renderer,bool)>();
            readonly List<(Renderer renderer,Material[] original)> lampMaterials=new List<(Renderer,Material[])>();
            public readonly List<TownshipTreeRange> trees=new List<TownshipTreeRange>();
            public BuildingFocus focus;
            public readonly List<Renderer> renderers=new List<Renderer>();
            readonly HashSet<Renderer> knownRenderers=new HashSet<Renderer>();
            bool fencesHidden,vegetationHidden;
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
                if(fencesHidden!=hideFences){
                    fencesHidden=hideFences;
                    foreach(var item in fences){
                        if(item.renderer)item.renderer.forceRenderingOff=hideFences||item.original;
                        yield return null;
                    }
                }
                if(vegetationHidden!=hideVegetation){
                    vegetationHidden=hideVegetation;
                    foreach(var group in foliage){
                        if(group)group.debugHidden=hideVegetation;
                        yield return null;
                    }
                    foreach(var range in trees)if(range){
                        var steps=range.DebugSteps(hideVegetation);
                        while(steps.MoveNext())yield return null;
                    }
                }
            }
            public void LampMaterials(Renderer renderer,Material[] original)=>lampMaterials.Add((renderer,original));
            readonly bool hideDuringLoad;
            readonly MaterialPropertyBlock loadingBlock=new MaterialPropertyBlock();
            static readonly int StreamHide=Shader.PropertyToID("_AMStreamHide");
            public Lease(TownshipPool pool,bool hideDuringLoad=false){this.pool=pool;this.hideDuringLoad=hideDuringLoad;}
            public void HideWhileLoading(GameObject root)=>TrackRenderers(root.GetComponentsInChildren<Renderer>(true));
            public void TrackRenderers(Renderer[] parts){
                foreach(var renderer in parts){
                    if(!renderer||!knownRenderers.Add(renderer))continue;
                    renderers.Add(renderer);
                    if(!hideDuringLoad)continue;
                    renderer.GetPropertyBlock(loadingBlock);
                    loadingBlock.SetFloat(StreamHide,1);
                    renderer.SetPropertyBlock(loadingBlock);
                }
            }

            public void RegisterLegacy(GameObject root){
                HideWhileLoading(root);
                foreach(var group in root.GetComponentsInChildren<TownshipPlants>(true)){
                    group.hidden=hideDuringLoad?1:0;
                    foliage.Add(group);
                }
                foreach(var range in root.GetComponentsInChildren<TownshipTreeRange>(true))trees.Add(range);
                focus.RegisterLegacy(root.transform);
            }

            readonly List<AsyncSupply> supplies=new List<AsyncSupply>(2);
            bool ownsIntegrationBudget;
            float previousIntegrationBudget;
            public AsyncSupply CreateSupply()
            {
                if(!ownsIntegrationBudget){
                    previousIntegrationBudget=AsyncInstantiateOperation.GetIntegrationTimeMS();
                    // Reserve 1 ms for native integration, separate from the
                    // shared 3 ms managed lane scheduler. Unity treats this
                    // as a target rather than a hard pre-emption limit.
                    AsyncInstantiateOperation.SetIntegrationTimeMS(1f);
                    ownsIntegrationBudget=true;
                }
                var supply=new AsyncSupply(pool);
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
            public GameObject Rent(GameObject prefab,Transform parent,bool deferred=false,AsyncSupply supply=null)
            {
                var go=supply==null?pool.Take(prefab,parent,deferred):supply.Take(prefab,parent,deferred);
                rented.Add((prefab,go));
                if(!deferred)HideWhileLoading(go);
                return go;
            }

            public GameObject Workshop(GameObject prefab,Transform parent)=>Workshop(prefab,parent,null);
            public GameObject Workshop(GameObject prefab,Transform parent,AsyncSupply supply)
            {
                var go=Rent(prefab,parent,true,supply);
                if(!go.GetComponent<WorkshopBuilding>()){HideWhileLoading(go);go.SetActive(prefab.activeSelf);return go;}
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

                if(focus!=null){
                    var steps=focus.DisposeSteps(true);
                    while(steps.MoveNext())yield return null;
                }
                // Original focus blocks also reset stream visibility; other
                // renderers need exactly one reset, never a new hierarchy walk.
                foreach(var renderer in renderers){
                    using(Restore.Auto())if(renderer&&(focus==null||!focus.Marked(renderer))){
                        renderer.GetPropertyBlock(loadingBlock);
                        loadingBlock.SetFloat(StreamHide,0);
                        renderer.SetPropertyBlock(loadingBlock);
                    }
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
                            Object.Destroy(extra.gameObject);
                        }
                        yield return null;
                    }
                foreach(var entry in rented){
                    using(Recycle.Auto())if(entry.instance)pool.Return(entry.prefab,entry.instance);
                    yield return null;
                }
                foreach(var group in foliage){
                    using(Destruction.Auto())if(group)group.ReleaseBuffer();
                    yield return null;
                }
                foreach(var item in owned){
                    using(Destruction.Auto())if(item)Object.Destroy(item);
                    yield return null;
                }
                using(Destruction.Auto())if(root)Object.Destroy(root);
                rented.Clear();generated.Clear();props.Clear();fences.Clear();
                lampMaterials.Clear();renderers.Clear();knownRenderers.Clear();
                foliage.Clear();owned.Clear();trees.Clear();focus=null;
            }
        }

        bool HasAvailable(GameObject prefab)
        {
            if(!free.TryGetValue(prefab,out var stack))return false;
            while(stack.Count>0&&!stack.Peek()){stack.Pop();retained--;}
            return stack.Count>0;
        }

        GameObject Take(GameObject prefab,Transform parent,bool deferred)
        {
            GameObject go=null;
            if(free.TryGetValue(prefab,out var stack))
                while(!go && stack.Count>0){ go=stack.Pop(); retained--; }
            if(!go) go=Object.Instantiate(prefab,storage,false);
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

        void Return(GameObject prefab,GameObject go)
        {
            if(!free.TryGetValue(prefab,out var stack)) free.Add(prefab,stack=new Stack<GameObject>());
            int limit=prefab.GetComponent<WorkshopBuilding>()?8:24;
            if(retained>=128 || stack.Count>=limit){ Object.Destroy(go); return; }
            stack.Push(go);
            retained++;
        }
    }
}
