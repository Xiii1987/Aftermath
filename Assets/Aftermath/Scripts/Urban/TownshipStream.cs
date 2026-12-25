using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Aftermath.Prototype
{
    // Only the simulation plan and resource keys persist between visual chunk leases.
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

        internal bool Loading {get;private set;}
        float opacity=1;
        int loaded,total;
        string stage;
        internal event System.Action<GameObject> Shown,Releasing;
        internal IEnumerable<GameObject> ActiveChunks=>live.Values;
        internal static TownshipStream Configured()
        {
            foreach(var s in FindObjectsByType<TownshipStream>(FindObjectsSortMode.None))
                if(s.isActiveAndEnabled && s.start>=0 && s.layers?.Length==5) return s;
            return null;
        }

        void OnGUI()
        {
            if(!Loading) return;
            int depth=GUI.depth;
            Color color=GUI.color;
            GUI.depth=-32000;
            float w=Mathf.Min(460,Screen.width*.8f), x=(Screen.width-w)*.5f,y=Screen.height*.5f;
            void Bar(Rect rect,Color tint)
            {
                tint.a=opacity;
                GUI.color=tint;
                GUI.DrawTexture(rect,Texture2D.whiteTexture);
            }
            Bar(new Rect(0,0,Screen.width,Screen.height),Color.black);
            Bar(new Rect(x,y+12,w,5),Color.gray);
            Bar(new Rect(x,y+12,w*loaded/Mathf.Max(1,total),5),new Color(.75f,.78f,.65f));
            GUI.color=new Color(1,1,1,opacity);
            GUI.Label(new Rect(x,y-66,w,38),"A F T E R M A T H",new GUIStyle(GUI.skin.label){fontSize=24});
            GUI.Label(new Rect(x,y-24,w,28),townName+"    "+loaded+" / "+total+" layers");
            GUI.Label(new Rect(x,y+26,w,88),stage,new GUIStyle(GUI.skin.label){wordWrap=true});
            GUI.color=color;
            GUI.depth=depth;
        }

        // Keep the lease alive until the final transparent frame. A camera reversal
        // changes the target of the existing transition instead of renting twice.
        readonly HashSet<int> fading=new HashSet<int>();
        IEnumerator Transition(int id,GameObject root,float hidden)
        {
            fading.Add(id);
            var renderers=root.GetComponentsInChildren<Renderer>(true);
            var plants=root.GetComponentsInChildren<TownshipPlants>(true);
            var block=new MaterialPropertyBlock();
            int property=Shader.PropertyToID("_AMStreamHide");
            while(true)
            {
                float target=wanted.Contains(id)?0:1;
                hidden=Mathf.MoveTowards(hidden,target,Time.unscaledDeltaTime);
                foreach(var renderer in renderers) if(renderer)
                {
                    renderer.GetPropertyBlock(block);
                    block.SetFloat(property,hidden);
                    renderer.SetPropertyBlock(block);
                }
                foreach(var group in plants) if(group) group.hidden=hidden;
                if(hidden==target) break;
                yield return null;
            }
            fading.Remove(id);
            if(hidden==0) yield break;
            Releasing?.Invoke(root);
            root.SetActive(false);
            foreach(var renderer in renderers) if(renderer)
            {
                renderer.GetPropertyBlock(block);
                block.SetFloat(property,0);
                renderer.SetPropertyBlock(block);
            }
            leases[id].Release();
            leases.Remove(id);
            live.Remove(id);
            Destroy(root);
            release=true;
        }
        bool release;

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
            if(Configured()!=this) yield break;
            Loading=true;
            stage="Preparing colony";
            var game=FindFirstObjectByType<AftermathGame>();
            if(!game) game=new GameObject("Aftermath Game").AddComponent<AftermathGame>();
            game.enabled=true;
            yield return null;
            if(sites==null || sites.Length==0)
                stage="Use Town review → Save and enable streaming, then save the scene to connect the simulation.";
            container=new GameObject("Township chunks").transform;
            container.SetParent(transform,false);
            // The terrain is lowered to clear the authored XY ground overlays.
            // The logical grid and simulation share world zero, not the terrain height.
            container.position=Vector3.zero;
            pool=new TownshipPool(container);
            var cam=Camera.main;
            if(cam) cam.transform.position+=home-Focus(cam);
            bool initial=true;
            float nextCleanup=0;
            while(true)
            {
                cam=Camera.main;
                Vector3 centre=cam?Focus(cam):home;
                int x=Mathf.Clamp(Mathf.FloorToInt(centre.x/TownshipPlan.ChunkSize),0,chunksAcross-1);
                int y=Mathf.Clamp(Mathf.FloorToInt(centre.z/TownshipPlan.ChunkSize),0,chunksAcross-1);
                if(initial){x=start%chunksAcross;y=start/chunksAcross;}
                wanted.Clear();
                wanted.Add(start);
                foreach(var cell in TownshipPlan.Window(y*chunksAcross+x,initial?1:radius,chunksAcross).allPositionsWithin)
                    wanted.Add(cell.y*chunksAcross+cell.x);
                expired.Clear();
                foreach(var entry in live)
                    if(!wanted.Contains(entry.Key) && !fading.Contains(entry.Key)) expired.Add(entry.Key);
                foreach(int index in expired) StartCoroutine(Transition(index,live[index],0));
                if(initial) total=wanted.Count*layers.Length;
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
                    if(initial)
                    {
                        stage="Starting simulation";
                        yield return null;
                        if(sites==null || sites.Length==0)
                        {
                            stage="Town review → Save and enable streaming is required for the simulation.";
                            Debug.LogWarning(stage,this);
                            yield return new WaitForSecondsRealtime(2);
                        }
                        else
                        {
                            try { game.BeginTownship(this); stage="Colony ready"; }
                            catch(System.Exception e){stage=e.Message;Debug.LogException(e,this);yield break;}
                        }
                        while(opacity>0){yield return null;opacity=Mathf.Max(0,opacity-Time.unscaledDeltaTime);}
                        Loading=false;
                        initial=false;
                    }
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
                root.SetActive(false);
                if(initial) stage=next==start?"Loading colony chunk":"Loading surrounding chunk "+(next+1);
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
                        else
                        {
                            stage="Missing Township layer "+path+"/"+next+". Rebuild this layer in Generation.";
                            Debug.LogError(stage,this);
                            lease.Release();
                            leases.Remove(next);
                            Destroy(root);
                            yield break;
                        }
                    }
                    if(initial) loaded++;
                    yield return null;
                }
                live.Add(next,root);
                root.SetActive(true);
                Shown?.Invoke(root);
                if(!initial) StartCoroutine(Transition(next,root,1));
            }
        }
    }
}
