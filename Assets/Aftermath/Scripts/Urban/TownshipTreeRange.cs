using UnityEngine;
using System.Collections.Generic;

namespace Aftermath.Prototype
{
    public sealed class TownshipTreeRange : MonoBehaviour
    {
        public Vector2 range;
        public float zoom;
        readonly List<Renderer> trees=new List<Renderer>();
        bool registered,retiring,warm,started;
        bool debugHidden;
        sealed class Canopy
        {
            public Bounds bounds;
            public Renderer[] renderers;
            public float fade,target;
        }
        readonly List<Canopy> canopies=new List<Canopy>();
        MaterialPropertyBlock fadeBlock;
        int TreeHide;
        void OnEnable()
        {
            fadeBlock ??= new MaterialPropertyBlock();
            TreeHide=Shader.PropertyToID("_AMTreeHide");
        }
        float nextOcclusion;

        internal void BeginRegistration()=>registered=true;
        internal void RegisterTree(Renderer[] rr)
        {
            if(rr.Length==0)return;
            var bounds=rr[0].bounds;
            foreach(var r in rr)if(r){bounds.Encapsulate(r.bounds);trees.Add(r);}
            canopies.Add(new Canopy{bounds=bounds,renderers=rr});
        }
        void FindCanopies()
        {
            foreach(Transform tree in transform)RegisterTree(tree.GetComponentsInChildren<Renderer>(true));
        }
        void Apply(Canopy tree,float value)
        {
            foreach(var r in tree.renderers)
            {
                if(!r)continue;
                r.GetPropertyBlock(fadeBlock);
                fadeBlock.SetFloat(TreeHide,value);
                r.SetPropertyBlock(fadeBlock);
            }
        }
        internal void SetWarm(bool value){
            if(warm==value)return;
            warm=value;
            if(warm)CancelInvoke(nameof(Refresh));
            else if(started&&!retiring)InvokeRepeating(nameof(Refresh),0,.3f);
        }
        internal void BeginRetirement(){retiring=true;CancelInvoke();}
        internal System.Collections.IEnumerator ResetOcclusionSteps()
        {
            foreach(var tree in canopies){
                tree.target=0;
                if(tree.fade>0){Apply(tree,0);tree.fade=0;}
                yield return null;
            }
        }
        internal void ResetOcclusion()
        {
            foreach(var tree in canopies){tree.target=0;if(tree.fade>0){Apply(tree,0);tree.fade=0;}}
        }
        void OnDisable(){if(!warm)ResetOcclusion();}
        void LateUpdate()
        {
            if(retiring||warm)return;
            // The visibility director owns the selected survivor and X-ray toggle.
            // No physics queries, simulation changes or material instances.
            if(Time.unscaledTime>=nextOcclusion)
            {
                nextOcclusion=Time.unscaledTime+.12f;
                FindOccluders();
            }
            float step=Time.unscaledDeltaTime/.3f;
            foreach(var tree in canopies)
            {
                float fade=Mathf.MoveTowards(tree.fade,tree.target,step);
                if(fade!=tree.fade){tree.fade=fade;Apply(tree,fade);}
            }
        }
        void FindOccluders()
        {
            var selected=Shader.GetGlobalVector("_AMSelectedFocus");
            var view=Camera.main;
            if(!view||selected.w<=0||debugHidden){
                foreach(var tree in canopies)tree.target=0;
                return;
            }
            var target=new Vector3(selected.x,selected.y,selected.z);
            var direction=view.orthographic?-view.transform.forward:(view.transform.position-target).normalized;
            float reach=view.orthographic?view.farClipPlane:Vector3.Distance(target,view.transform.position);
            var ray=new Ray(target,direction);
            foreach(var tree in canopies)
            {
                var bounds=tree.bounds;
                bounds.Expand(.5f);
                bool hit=bounds.Contains(target)||(bounds.IntersectRay(ray,out float distance)&&distance<reach);
                // Only loaded, visible trees can obscure the survivor.
                bool visible=false;
                if(hit)foreach(var r in tree.renderers)if(r&&!r.forceRenderingOff){visible=true;break;}
                tree.target=visible?.88f:0;
            }
        }
        internal void SetDebugHidden(bool hidden){
            if(debugHidden==hidden)return;
            debugHidden=hidden;
            if(hidden){foreach(var tree in trees)if(tree)tree.forceRenderingOff=true;}
            else Refresh();
        }
        internal System.Collections.IEnumerator DebugSteps(bool hidden,bool force=false)
        {
            if(debugHidden==hidden&&!force)yield break;
            debugHidden=hidden;
            var view=Camera.main;
            var focus=view?TownshipStream.Focus(view):Vector3.zero;
            float density=view&&view.orthographic?1-Mathf.InverseLerp(zoom*.6f,zoom,view.orthographicSize):1;
            foreach(var tree in trees){
                if(tree){
                    var p=tree.transform.position;
                    float threshold=Mathf.Repeat(p.x*.753f+p.z*.347f,1);
                    float distance=Mathf.Lerp(range.y,range.x,threshold);
                    if(hidden||view)tree.forceRenderingOff=hidden||threshold>=density||(p-focus).sqrMagnitude>distance*distance;
                }
                yield return null;
            }
        }
        void Start()
        {
            if(!registered)FindCanopies();
            started=true;
            if(!warm&&!retiring)InvokeRepeating(nameof(Refresh),0,.3f);
        }
        void Refresh()
        {
            if(warm||retiring)return;
            var view=Camera.main;
            if(!view) return;
            Vector3 focus=TownshipStream.Focus(view);
            float density=view.orthographic?1-Mathf.InverseLerp(zoom*.6f,zoom,view.orthographicSize):1;
            foreach(var tree in trees)
            {
                if(!tree)continue;
                var p=tree.transform.position;
                float threshold=Mathf.Repeat(p.x*.753f+p.z*.347f,1);
                float distance=Mathf.Lerp(range.y,range.x,threshold);
                tree.forceRenderingOff=debugHidden||threshold>=density || (p-focus).sqrMagnitude>distance*distance;
            }
        }
    }
}
