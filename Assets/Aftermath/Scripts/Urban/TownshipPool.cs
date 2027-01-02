using System.Collections.Generic;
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
            public Renderer plotOverlay;
            public Renderer[] plotStages;
            public void Fence(Renderer renderer)=>fences.Add((renderer,renderer.forceRenderingOff));
            public void SetFencesHidden(bool hidden){
                foreach(var item in fences)if(item.renderer)item.renderer.forceRenderingOff=hidden||item.original;
            }
            public void SetVegetationHidden(bool hidden){
                foreach(var group in foliage)if(group)group.debugHidden=hidden;
                foreach(var range in trees)if(range)range.SetDebugHidden(hidden);
            }
            public void LampMaterials(Renderer renderer,Material[] original)=>lampMaterials.Add((renderer,original));
            void RestoreVisuals(){
                SetFencesHidden(false);
                SetVegetationHidden(false);
                foreach(var item in lampMaterials)if(item.renderer)item.renderer.sharedMaterials=item.original;
                fences.Clear();lampMaterials.Clear();
            }
            readonly bool hideDuringLoad;
            readonly MaterialPropertyBlock loadingBlock=new MaterialPropertyBlock();
            static readonly int StreamHide=Shader.PropertyToID("_AMStreamHide");
            public Lease(TownshipPool pool,bool hideDuringLoad=false){this.pool=pool;this.hideDuringLoad=hideDuringLoad;}
            public void HideWhileLoading(GameObject root){
                if(!hideDuringLoad)return;
                foreach(var renderer in root.GetComponentsInChildren<Renderer>(true)){
                    renderer.GetPropertyBlock(loadingBlock);
                    loadingBlock.SetFloat(StreamHide,1);
                    renderer.SetPropertyBlock(loadingBlock);
                }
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

            public void DisposeResources()
            {
                FinishAsync();
                foreach(var group in foliage) if(group) group.ReleaseBuffer();
                foliage.Clear();
                foreach(var item in owned) if(item) Object.Destroy(item);
                owned.Clear();
            }

            public void Release()
            {
                FinishAsync();
                RestoreVisuals();
                foreach(var range in trees)if(range)range.ResetOcclusion();
                // Nested rentals (fences and posts) must detach first.
                for(int i=rented.Count-1;i>=0;i--)
                    if(rented[i].instance) rented[i].instance.transform.SetParent(pool.storage,false);
                foreach(var entry in props)
                    if(entry.prop && entry.original)
                    {
                        entry.prop.visual=entry.original;
                        entry.original.SetActive(true);
                    }
                foreach(var entry in generated)
                    if(entry.parent)
                        for(int i=entry.parent.childCount-1;i>=entry.count;i--)
                        {
                            var extra=entry.parent.GetChild(i);
                            extra.SetParent(pool.storage,false);
                            Object.Destroy(extra.gameObject);
                        }
                foreach(var entry in rented) if(entry.instance){
                    if(hideDuringLoad)foreach(var renderer in entry.instance.GetComponentsInChildren<Renderer>(true)){
                        renderer.GetPropertyBlock(loadingBlock);
                        loadingBlock.SetFloat(StreamHide,0);
                        renderer.SetPropertyBlock(loadingBlock);
                    }
                    pool.Return(entry.prefab,entry.instance);
                }
                rented.Clear();generated.Clear();props.Clear();
                DisposeResources();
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
