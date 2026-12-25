using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Aftermath.Prototype
{
    // Keep only resource keys in the scene. Each chunk can be released independently.
    public sealed class TownshipStream : MonoBehaviour
    {
        public string[] layers;
        public int start=-1;
        public Vector3 home;
        [Range(0,4)] public int radius=1;
        readonly Dictionary<int,GameObject> live=new Dictionary<int,GameObject>();
        readonly HashSet<int> wanted=new HashSet<int>();
        readonly List<int> expired=new List<int>();
        Transform container;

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
            var cam=Camera.main;
            if(cam) cam.transform.position+=home-Focus(cam);
            bool release=false;
            float nextCleanup=0;
            while(true)
            {
                cam=Camera.main;
                Vector3 centre=cam?Focus(cam):home;
                int x=Mathf.Clamp(Mathf.FloorToInt(centre.x/TownshipPlan.ChunkSize),0,TownshipPlan.Across-1);
                int y=Mathf.Clamp(Mathf.FloorToInt(centre.z/TownshipPlan.ChunkSize),0,TownshipPlan.Across-1);
                wanted.Clear();
                wanted.Add(start);
                foreach(var cell in TownshipPlan.Window(y*TownshipPlan.Across+x,radius).allPositionsWithin)
                    wanted.Add(cell.y*TownshipPlan.Across+cell.x);
                expired.Clear();
                foreach(var entry in live)
                    if(!wanted.Contains(entry.Key)){ Destroy(entry.Value); expired.Add(entry.Key); }
                foreach(int index in expired) live.Remove(index);
                release|=expired.Count>0;
                int next=-1;
                float best=float.PositiveInfinity;
                foreach(int index in wanted)
                {
                    if(live.ContainsKey(index)) continue;
                    float distance=index==start?-1:Mathf.Abs(index%TownshipPlan.Across-x)+Mathf.Abs(index/TownshipPlan.Across-y);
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
                foreach(string path in layers)
                {
                    var request=Resources.LoadAsync<GameObject>(path+"/"+next);
                    yield return request;
                    if(request.asset) Instantiate((GameObject)request.asset,root.transform,false);
                    else Debug.LogError("Missing Township layer "+path+"/"+next,this);
                    yield return null;
                }
            }
        }
    }
}
