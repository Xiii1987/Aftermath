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
            public TownshipTreeRange trees;
            public Renderer plotOverlay;
            public Renderer[] plotStages;
            public void Fence(Renderer renderer)=>fences.Add((renderer,renderer.forceRenderingOff));
            public void SetFencesHidden(bool hidden){
                foreach(var item in fences)if(item.renderer)item.renderer.forceRenderingOff=hidden||item.original;
            }
            public void SetVegetationHidden(bool hidden){
                foreach(var group in foliage)if(group)group.debugHidden=hidden;
                if(trees)trees.SetDebugHidden(hidden);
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

            public GameObject Rent(GameObject prefab,Transform parent,bool deferred=false)
            {
                var go=pool.Take(prefab,parent,deferred);
                rented.Add((prefab,go));
                if(!deferred)HideWhileLoading(go);
                return go;
            }

            public GameObject Workshop(GameObject prefab,Transform parent)
            {
                var go=Rent(prefab,parent,true);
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
                foreach(var group in foliage) if(group) group.ReleaseBuffer();
                foliage.Clear();
                foreach(var item in owned) if(item) Object.Destroy(item);
                owned.Clear();
            }

            public void Release()
            {
                RestoreVisuals();
                if(trees)trees.ResetOcclusion();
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

        GameObject Take(GameObject prefab,Transform parent,bool deferred)
        {
            GameObject go=null;
            if(free.TryGetValue(prefab,out var stack))
                while(!go && stack.Count>0){ go=stack.Pop(); retained--; }
            if(!go) go=Object.Instantiate(prefab,storage,false);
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
