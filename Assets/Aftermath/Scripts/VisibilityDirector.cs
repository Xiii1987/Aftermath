using System.Collections.Generic;
using UnityEngine;
using Aftermath.Stylise;

namespace Aftermath.Prototype
{
    public enum ObservationMode { Survivor, Omniscient, Debug }

    [System.Serializable]
    public sealed class VisibilityOptions
    {
        public ObservationMode mode;
        [Min(1)] public float clearRadius=30;
        [Min(.1f)] public float feather=10;
        [Range(.5f,3)] public float blur=1.8f;
        [Range(0,1)] public float desaturation=.24f;
        [Range(.05f,1)] public float fadeSeconds=.3f;
        [Min(0)] public float doorwayRadius=2;
        [Min(0)] public float exitBuffer=2;
        public bool cutRoofs=true;
        public float Outer=>clearRadius+Mathf.Max(.1f,feather);
    }

    // All animated opacity belongs to a leased view, never to the saved population.
    sealed class VisibilityDirector : System.IDisposable
    {
        sealed class Lease
        {
            public int id=-1;
            public float alpha;
            public Renderer[] parts;
            public bool hidden;
        }
        readonly Dictionary<GameObject,Lease> leases=new();
        readonly List<ZombieActor> retiring=new();
        readonly MaterialPropertyBlock block=new();
        static readonly int Hidden=Shader.PropertyToID("_AMHidden");
        readonly LocalActors actors;
        readonly FocusPass pass;
        readonly BuildingFocus buildings;
        readonly Vector4[] eyes=new Vector4[64];
        readonly StyliseController controller;
        readonly VisibilityOptions defaults=new();
        VisibilityOptions options;
        int count;

        public VisibilityDirector(Camera camera,Town town,LocalActors actors,Transform preview)
        {
            this.actors=actors;
            controller=Object.FindFirstObjectByType<StyliseController>();
            buildings=new BuildingFocus(town,preview,camera);
            pass=new FocusPass(camera);
            actors.fadeOnUnload=Retire;
        }
        bool Retire(ZombieActor z)
        {
            if(!leases.TryGetValue(z.view,out var lease)||lease.id!=z.id||lease.alpha<=0)return false;
            retiring.Add(z);
            return true;
        }
        float Coverage(Vector2 point)
        {
            if(options.mode==ObservationMode.Omniscient)return 1;
            float best=float.PositiveInfinity;
            for(int i=0;i<count;i++)
                best=Mathf.Min(best,(point-(Vector2)eyes[i]).sqrMagnitude);
            return 1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(options.clearRadius,options.Outer,Mathf.Sqrt(best)));
        }
        void Apply(ZombieActor z,Lease lease,float alpha)
        {
            bool hide=alpha<=0;
            if(lease.hidden && !hide){
                foreach(var r in lease.parts)if(r)r.forceRenderingOff=false;
                if(z.humanoid)z.humanoid.SetDebugMode(actors.MarkerMode);
                if(z.visual)z.visual.SetDebugMode(actors.MarkerMode);
            }
            lease.hidden=hide;
            lease.alpha=alpha;
            foreach(var r in lease.parts){
                if(!r)continue;
                if(hide){r.forceRenderingOff=true;continue;}
                r.GetPropertyBlock(block);
                block.SetFloat(Hidden,1-alpha);
                r.SetPropertyBlock(block);
            }
        }
        public void Tick()
        {
            options=controller?controller.visibility??defaults:defaults;
            count=0;
            foreach(var a in actors.survivors){
                if(a.state.health<=0)continue;
                if(count==eyes.Length)break;
                eyes[count++]=a.state.position;
            }
            pass.Update(options,eyes,count);
            buildings.Update(options,eyes,count);
            float step=Time.unscaledDeltaTime/Mathf.Max(.05f,options.fadeSeconds);
            foreach(var z in actors.zombies){
                if(!leases.TryGetValue(z.view,out var lease)){
                    lease=new Lease{parts=z.view.GetComponentsInChildren<Renderer>(true)};
                    leases.Add(z.view,lease);
                }
                bool fresh=z.id!=lease.id;
                if(fresh){lease.id=z.id;lease.alpha=0;}
                float target=Coverage(z.position);
                float next=Mathf.MoveTowards(lease.alpha,target,step);
                if(fresh||next!=lease.alpha||lease.hidden)Apply(z,lease,next);
            }
            for(int i=retiring.Count-1;i>=0;i--){
                var z=retiring[i];
                var lease=leases[z.view];
                Apply(z,lease,Mathf.Max(0,lease.alpha-step));
                if(lease.alpha>0)continue;
                actors.ReturnView(z.view);
                retiring.RemoveAt(i);
            }
        }
        public void Dispose()
        {
            actors.fadeOnUnload=null;
            pass.Dispose();
            buildings.Dispose();
            foreach(var z in retiring)if(z.view)actors.ReturnView(z.view);
            foreach(var pair in leases){
                if(!pair.Key)continue;
                foreach(var r in pair.Value.parts)if(r){
                    if(pair.Value.hidden)r.forceRenderingOff=false;
                    r.GetPropertyBlock(block);
                    block.SetFloat(Hidden,0);
                    r.SetPropertyBlock(block);
                }
            }
            actors.SetZombieMarkers(actors.MarkerMode);
        }
    }
}
