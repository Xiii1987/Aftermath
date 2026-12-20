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
        [Min(1)] public float clearRadius=35;
        [Min(.1f)] public float feather=10;
        [Range(0,3)] public float blur=0;
        [Range(0,1)] public float desaturation=1;
        [Range(.05f,1)] public float fadeSeconds=.3f;
        [Min(0)] public float doorwayRadius=2;
        [Min(0)] public float exitBuffer=2;
        public bool cutRoofs=true;
        [Min(.05f)] public float roofFadeSeconds=1;
        [Min(0)] public float roofRestoreDelay=.5f;
        public bool cutWalls=true,cutCanopies=true;
        [Min(.1f)] public float wallRadius=4,wallFalloff=1.4f;
        [Min(.1f)] public float canopyRadius=4,canopyFalloff=1.4f;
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
        Vector4[] eyes=new Vector4[16];
        ComputeBuffer eyeBuffer;
        readonly Dictionary<int,Vector4> lastEyes=new();
        readonly HashSet<int> living=new();
        readonly List<int> expired=new();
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
            count=0;living.Clear();
            foreach(var a in actors.survivors){
                if(a.state.health<=0)continue;
                if(count==eyes.Length)System.Array.Resize(ref eyes,eyes.Length*2);
                var pos=a.state.position;
                var eye=new Vector4(pos.x,pos.y,1,0);
                living.Add(a.state.id);lastEyes[a.state.id]=eye;
                eyes[count++]=eye;
            }
            int livingCount=count;
            expired.Clear();
            // Collect expired survivors before modifying the dictionary.
            foreach(var pair in lastEyes)if(!living.Contains(pair.Key))expired.Add(pair.Key);
            foreach(int id in expired){
                var eye=lastEyes[id];
                eye.z=Mathf.Max(0,eye.z-Time.unscaledDeltaTime/Mathf.Max(.05f,options.fadeSeconds));
                if(eye.z<=0){lastEyes.Remove(id);continue;}
                lastEyes[id]=eye;
                if(count==eyes.Length)System.Array.Resize(ref eyes,eyes.Length*2);
                eyes[count++]=eye;
            }
            if(eyeBuffer==null||eyeBuffer.count<eyes.Length){
                eyeBuffer?.Release();
                eyeBuffer=new ComputeBuffer(eyes.Length,16);
            }
            if(count>0)eyeBuffer.SetData(eyes,0,0,count);
            Shader.SetGlobalBuffer("_AMSurvivors",eyeBuffer);
            Shader.SetGlobalInt("_AMSurvivorCount",livingCount);
            Shader.SetGlobalFloat("_AMRoofCut",options.cutRoofs?Mathf.Max(.1f,options.wallRadius):0);
            Shader.SetGlobalVector("_AMWallCut",new Vector4(options.cutWalls?options.wallRadius:0,options.wallFalloff,options.cutCanopies?options.canopyRadius:0,options.canopyFalloff));
            pass.Update(options,eyeBuffer,count);
            count=livingCount;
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
            Shader.SetGlobalInt("_AMSurvivorCount",0);
            pass.Dispose();
            eyeBuffer?.Release();eyeBuffer=null;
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
