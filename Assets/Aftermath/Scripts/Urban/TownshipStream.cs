using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Aftermath.Prototype
{
    // Keep only resource keys in the scene. Each chunk can be released independently.
    public sealed partial class TownshipStream : MonoBehaviour
    {
        public string[] layers;
        public int start=-1;
        public int chunksAcross=TownshipPlan.DefaultAcross;
        public Vector3 home;
        [Range(0,4)] public int radius=1;
        readonly Dictionary<int,GameObject> live=new Dictionary<int,GameObject>();
        readonly HashSet<int> wanted=new HashSet<int>();
        readonly List<int> expired=new List<int>();
        Transform container;
        TownshipPool pool;
        readonly Dictionary<int,TownshipPool.Lease> leases=new Dictionary<int,TownshipPool.Lease>();
        readonly List<Object> shared=new List<Object>();

        void OnDestroy()
        {
            foreach(var lease in leases.Values) lease.DisposeResources();
            leases.Clear();
            foreach(var asset in shared) if(asset) Destroy(asset);
            if(container) Destroy(container.gameObject);
        }

        public static Vector3 Focus(Camera camera)
        {
            var ray=camera.ViewportPointToRay(new Vector3(.5f,.5f));
            return new Plane(Vector3.up,0).Raycast(ray,out float distance)?ray.GetPoint(distance):camera.transform.position;
        }

        IEnumerator Start()
        {
            if(start<0 || layers==null || layers.Length!=5) yield break;
            container=new GameObject("Township chunks").transform;
            container.SetParent(transform,false);
            pool=new TownshipPool(container);
            var cam=Camera.main;
            if(cam) cam.transform.position+=home-Focus(cam);
            bool release=false;
            float nextCleanup=0;
            while(true)
            {
                cam=Camera.main;
                Vector3 centre=cam?Focus(cam):home;
                int x=Mathf.Clamp(Mathf.FloorToInt(centre.x/TownshipPlan.ChunkSize),0,chunksAcross-1);
                int y=Mathf.Clamp(Mathf.FloorToInt(centre.z/TownshipPlan.ChunkSize),0,chunksAcross-1);
                wanted.Clear();
                wanted.Add(start);
                foreach(var cell in TownshipPlan.Window(y*chunksAcross+x,radius,chunksAcross).allPositionsWithin)
                    wanted.Add(cell.y*chunksAcross+cell.x);
                expired.Clear();
                foreach(var entry in live)
                    if(!wanted.Contains(entry.Key))
                    {
                        entry.Value.SetActive(false);
                        leases[entry.Key].Release();
                        leases.Remove(entry.Key);
                        Destroy(entry.Value);
                        expired.Add(entry.Key);
                    }
                foreach(int index in expired) live.Remove(index);
                release|=expired.Count>0;
                int next=-1;
                float best=float.PositiveInfinity;
                foreach(int index in wanted)
                {
                    if(live.ContainsKey(index)) continue;
                    float distance=index==start?-1:Mathf.Abs(index%chunksAcross-x)+Mathf.Abs(index/chunksAcross-y);
                    if(distance<best){ next=index; best=distance; }
                }
                if(next<0)
                {
                    if(release && Time.unscaledTime>nextCleanup)
                    {
                        yield return Resources.UnloadUnusedAssets();
                        release=false;
                        nextCleanup=Time.unscaledTime+5;
                    }
                    yield return new WaitForSecondsRealtime(.15f);
                    continue;
                }
                var root=new GameObject("Chunk "+(next+1));
                root.transform.SetParent(container,false);
                live.Add(next,root);
                var lease=leases[next]=new TownshipPool.Lease(pool);
                foreach(string path in layers)
                {
                    var request=Resources.LoadAsync<TownshipPayload>(path+"/"+next);
                    yield return request;
                    if(request.asset) yield return Activate((TownshipPayload)request.asset,root.transform,lease);
                    else
                    {
                        // Older towns remain playable until rebuilt or explicitly cleared.
                        var legacy=Resources.LoadAsync<GameObject>(path+"/"+next);
                        yield return legacy;
                        if(legacy.asset) Instantiate((GameObject)legacy.asset,root.transform,false);
                        else Debug.LogError("Missing Township layer "+path+"/"+next,this);
                    }
                    yield return null;
                }
            }
        }
    }
}
