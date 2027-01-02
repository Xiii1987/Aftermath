using UnityEngine;
using System.Collections.Generic;
using UnityEngine.Rendering;
using Unity.Profiling;

namespace Aftermath.Prototype
{
    // Per-lease draw lists. Identical materials/mesh slots share a submission.
    // Non-zero canopy fades are submitted separately so no tree inherits
    // another tree's occlusion, while the normal case stays fully batched.
    internal sealed class TownshipStaticDraws
    {
        internal sealed class Batch
        {
            public Mesh mesh;
            public int submesh;
            public RenderParams parameters;
            readonly Matrix4x4[] matrices=new Matrix4x4[500];
            readonly Matrix4x4[] single=new Matrix4x4[1];
            public int used;
            public void Add(Matrix4x4 matrix,float fade,Camera camera){
                parameters.camera=camera;
                if(fade>0){
                    parameters.matProps.SetFloat("_AMTreeHide",fade);single[0]=matrix;
                    Graphics.RenderMeshInstanced(parameters,mesh,submesh,single,1);
                }else{
                    matrices[used++]=matrix;
                    if(used==matrices.Length)Flush(camera);
                }
            }
            public void Flush(Camera camera){
                if(used==0)return;
                parameters.camera=camera;parameters.matProps.SetFloat("_AMTreeHide",0);
                Graphics.RenderMeshInstanced(parameters,mesh,submesh,matrices,used);used=0;
            }
        }
        internal sealed class Instance
        {
            internal Matrix4x4 matrix;
            internal Bounds bounds;
            internal Vector3 position;
            internal bool visible=true;
            internal Batch batch;
            public void Draw(float fade,Camera camera)=>batch.Add(matrix,fade,camera);
        }
        readonly Dictionary<(MeshRenderer,Mesh,int),Batch> batches=new();
        readonly Dictionary<Material,Material> materials=new();
        readonly List<Object> owned;
        readonly int owner;
        public TownshipStaticDraws(int owner,List<Object> owned){this.owner=owner;this.owned=owned;}
        public long EstimatedBytes=>batches.Count*33000L;
        public static bool Usable(TownshipPayload.StaticPrototype prototype,Matrix4x4 matrix){
            if(!SystemInfo.supportsInstancing||prototype==null||prototype.parts==null||prototype.parts.Length==0||matrix.determinant<=0)return false;
            foreach(var part in prototype.parts){
                if(part==null||!part.source||!part.mesh||part.materials==null||part.mesh.subMeshCount!=part.materials.Length)return false;
                foreach(var m in part.materials)
                    if(!m||m.shader.name!="Aftermath/Stylise/World"||m.renderQueue>2500)return false;
            }
            return true;
        }
        public IEnumerable<Instance> Register(TownshipPayload.StaticPrototype prototype,Matrix4x4 basis){
            foreach(var part in prototype.parts){
                var matrix=basis*part.relative;var source=part.source;
                var b=part.mesh.bounds;var center=matrix.MultiplyPoint3x4(b.center);
                var x=matrix.MultiplyVector(Vector3.right*b.extents.x);
                var y=matrix.MultiplyVector(Vector3.up*b.extents.y);
                var z=matrix.MultiplyVector(Vector3.forward*b.extents.z);
                var extent=new Vector3(Mathf.Abs(x.x)+Mathf.Abs(y.x)+Mathf.Abs(z.x),
                    Mathf.Abs(x.y)+Mathf.Abs(y.y)+Mathf.Abs(z.y),Mathf.Abs(x.z)+Mathf.Abs(y.z)+Mathf.Abs(z.z));
                var slots=part.materials;
                for(int i=0;i<slots.Length;i++){
                    var key=(source,part.mesh,i);
                    if(!batches.TryGetValue(key,out var batch)){
                        var original=slots[i];
                        if(!materials.TryGetValue(original,out var material)){
                            material=new Material(original){enableInstancing=true};materials.Add(original,material);owned.Add(material);
                        }
                        var props=new MaterialPropertyBlock();props.SetFloat("_AMChunkOwner",owner+1);
                        batch=new Batch{mesh=part.mesh,submesh=i,parameters=new RenderParams(material){
                            layer=source.gameObject.layer,renderingLayerMask=source.renderingLayerMask,
                            shadowCastingMode=source.shadowCastingMode,receiveShadows=source.receiveShadows,
                            motionVectorMode=source.motionVectorGenerationMode,matProps=props,
                            lightProbeUsage=source.lightProbeUsage,reflectionProbeUsage=source.reflectionProbeUsage}};
                        batches.Add(key,batch);
                    }
                    yield return new Instance{matrix=matrix,bounds=new Bounds(center,extent*2),position=matrix.MultiplyPoint3x4(Vector3.zero),batch=batch};
                }
            }
        }
        public void Flush(Camera camera){foreach(var batch in batches.Values)batch.Flush(camera);}
    }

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
            public List<TownshipStaticDraws.Instance> instances;
            public float fade,target;
        }
        readonly List<Canopy> canopies=new List<Canopy>();
        TownshipStaticDraws staticDraws;
        static readonly ProfilerMarker InstanceDraw=new ProfilerMarker("Township.Trees.InstancedDraw");
        internal long InstancedBytes=>staticDraws?.EstimatedBytes??0;
        internal bool RegisterInstanced(TownshipPayload.StaticPrototype prototype,Matrix4x4 matrix,TownshipPool.Lease lease){
            if(matrix.determinant<=0)return false;
            staticDraws??=new TownshipStaticDraws(lease.ownerId,lease.owned);
            var instances=new List<TownshipStaticDraws.Instance>(staticDraws.Register(prototype,matrix));
            if(instances.Count==0)return false;
            var bounds=instances[0].bounds;
            foreach(var instance in instances)bounds.Encapsulate(instance.bounds);
            canopies.Add(new Canopy{bounds=bounds,renderers=System.Array.Empty<Renderer>(),instances=instances});
            lease.instancedTrees++;lease.instancedParts+=instances.Count;
            var camera=Camera.main;
            if(camera)RefreshInstances(canopies[canopies.Count-1],camera,TownshipStream.Focus(camera),
                camera.orthographic?1-Mathf.InverseLerp(zoom*.6f,zoom,camera.orthographicSize):1);
            return true;
        }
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
            var camera=Camera.main;
            if(staticDraws!=null&&!debugHidden&&camera){
                using(InstanceDraw.Auto()){
                    foreach(var tree in canopies)if(tree.instances!=null)
                        foreach(var part in tree.instances)if(part.visible)part.Draw(tree.fade,camera);
                    staticDraws.Flush(camera);
                }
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
                if(hit){
                    foreach(var r in tree.renderers)if(r&&!r.forceRenderingOff){visible=true;break;}
                    if(!visible&&tree.instances!=null)foreach(var part in tree.instances)if(part.visible){visible=true;break;}
                }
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
        void RefreshInstances(Canopy tree,Camera view,Vector3 focus,float density)
        {
            foreach(var part in tree.instances){
                var p=part.position;
                float threshold=Mathf.Repeat(p.x*.753f+p.z*.347f,1);
                float distance=Mathf.Lerp(range.y,range.x,threshold);
                part.visible=threshold<density&&(p-focus).sqrMagnitude<=distance*distance;
            }
        }
        void Refresh()
        {
            if(warm||retiring)return;
            var view=Camera.main;
            if(!view) return;
            Vector3 focus=TownshipStream.Focus(view);
            float density=view.orthographic?1-Mathf.InverseLerp(zoom*.6f,zoom,view.orthographicSize):1;
            foreach(var canopy in canopies)if(canopy.instances!=null)RefreshInstances(canopy,view,focus,density);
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
