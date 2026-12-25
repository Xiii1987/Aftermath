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
        readonly TownshipStream stream;
        readonly Camera streamCamera;
        readonly Dictionary<GameObject,BuildingFocus> streamed=new();
        void ShowChunk(GameObject chunk)=>streamed[chunk]=new BuildingFocus(town,chunk.transform,streamCamera,true);
        void ReleaseChunk(GameObject chunk)
        {
            if(streamed.TryGetValue(chunk,out var focus)) focus.Dispose();
            streamed.Remove(chunk);
        }
        Vector4[] eyes=new Vector4[16];

        readonly Dictionary<int,Vector4> lastEyes=new();
        readonly HashSet<int> living=new();
        readonly List<int> expired=new();
        readonly StyliseController controller;
        readonly VisibilityOptions defaults=new();
        VisibilityOptions options;
        int count;
        Texture2D coverageMask;
        readonly byte[] coveragePixels;
        readonly Town town;
        Vector4[] maskEyes=System.Array.Empty<Vector4>();
        int maskCount=-1;
        float maskRadius=-1,maskOuter=-1;

        public VisibilityDirector(Camera camera,Town town,LocalActors actors,Transform preview)
        {
            this.town=town;coveragePixels=new byte[town.tiles.Length];
            this.actors=actors;
            controller=Object.FindFirstObjectByType<StyliseController>();
            stream=preview.GetComponent<TownshipStream>();
            streamCamera=camera;
            if(stream)
            {
                stream.Shown+=ShowChunk;
                stream.Releasing+=ReleaseChunk;
                foreach(var chunk in stream.ActiveChunks) ShowChunk(chunk);
            }
            else buildings=new BuildingFocus(town,preview,camera);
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
        // Rasterise the union of every survivor's circle into the logical town grid.
        // Texel centres are tile centres, and bilinear sampling keeps the edge smooth.
        void UpdateCoverageMask()
        {
            bool active=options.mode!=ObservationMode.Omniscient;
            Shader.SetGlobalVector("_AM_VisibilitySettings",new Vector4(active?1:0,
                Mathf.Clamp01(options.desaturation),options.mode==ObservationMode.Debug?1:0,0));
            if(!active)return;
            if(!coverageMask){
                coverageMask=new Texture2D(town.Side,town.Side,TextureFormat.R8,false,true){
                    name="Aftermath survivor visibility",filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp
                };
                Shader.SetGlobalTexture("_AM_VisibilityMask",coverageMask);
                Shader.SetGlobalVector("_AM_VisibilityGrid",new Vector4(1f/town.Side,1f/town.Side,0,0));
                maskCount=-1;
            }
            float inner=Mathf.Max(0,options.clearRadius),outer=Mathf.Max(inner+.01f,options.Outer);
            bool dirty=count!=maskCount||inner!=maskRadius||outer!=maskOuter;
            if(!dirty)for(int i=0;i<count;i++)if(eyes[i]!=maskEyes[i]){dirty=true;break;}
            if(!dirty)return;
            if(maskEyes.Length<count)System.Array.Resize(ref maskEyes,eyes.Length);
            System.Array.Copy(eyes,maskEyes,count);
            maskCount=count;maskRadius=inner;maskOuter=outer;
            System.Array.Clear(coveragePixels,0,coveragePixels.Length);
            float inner2=inner*inner,outer2=outer*outer,invFeather=1/(outer-inner);
            for(int i=0;i<count;i++){
                Vector4 eye=eyes[i];
                int minX=Mathf.Max(0,Mathf.FloorToInt(eye.x-outer));
                int maxX=Mathf.Min(town.Side-1,Mathf.CeilToInt(eye.x+outer));
                int minY=Mathf.Max(0,Mathf.FloorToInt(eye.y-outer));
                int maxY=Mathf.Min(town.Side-1,Mathf.CeilToInt(eye.y+outer));
                byte peak=(byte)Mathf.RoundToInt(255*Mathf.Clamp01(eye.z));
                for(int y=minY;y<=maxY;y++){
                    float dy=y+.5f-eye.y;
                    for(int x=minX;x<=maxX;x++){
                        int index=y*town.Side+x;
                        if(coveragePixels[index]>=peak)continue;
                        float dx=x+.5f-eye.x,d2=dx*dx+dy*dy;
                        if(d2>=outer2)continue;
                        float t=d2<=inner2?0:(Mathf.Sqrt(d2)-inner)*invFeather;
                        byte value=(byte)Mathf.Clamp(Mathf.RoundToInt(peak*(1-t*t*(3-2*t))),0,255);
                        if(value>coveragePixels[index])coveragePixels[index]=value;
                    }
                }
            }
            coverageMask.SetPixelData(coveragePixels,0);
            coverageMask.Apply(false,false);
        }
        public void Tick(SurvivorActor selected,bool selectedXray)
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
            Vector4 selectedFocus=Vector4.zero;
            if(selectedXray&&selected!=null&&selected.state.health>0){
                var p=selected.state.position;
                selectedFocus=new Vector4(p.x,.85f,p.y,1);
            }
            Shader.SetGlobalVector("_AMSelectedFocus",selectedFocus);
            Shader.SetGlobalVector("_AMWallCut",new Vector4(options.cutWalls?options.wallRadius:0,options.wallFalloff,0,0));
            UpdateCoverageMask();
            pass.Update(options);
            count=livingCount;
            buildings?.Update(options,selected);
            foreach(var focus in streamed.Values) focus.Update(options,selected);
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

            Shader.SetGlobalVector("_AMSelectedFocus",Vector4.zero);
            Shader.SetGlobalVector("_AM_VisibilitySettings",Vector4.zero);
            if(coverageMask)Object.Destroy(coverageMask);
            pass.Dispose();

            buildings?.Dispose();
            if(stream){stream.Shown-=ShowChunk;stream.Releasing-=ReleaseChunk;}
            foreach(var focus in streamed.Values) focus.Dispose();
            streamed.Clear();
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
