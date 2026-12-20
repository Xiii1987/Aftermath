using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;

namespace Aftermath.Prototype
{
    // Only the gameplay camera enqueues this pass. IMGUI remains sharp.
    sealed class FocusPass : ScriptableRenderPass, System.IDisposable
    {
        readonly Camera camera;
        readonly Material material;
        static readonly int Soft = Shader.PropertyToID("_AMSoft");
        sealed class Composite { public TextureHandle sharp, soft; public Material material; }

        public FocusPass(Camera camera)
        {
            this.camera=camera;
            var shader=Resources.Load<Shader>("AftermathFocus");
            if(!shader || !shader.isSupported){
                Debug.LogError("Aftermath focus shader unavailable.");
                return;
            }
            material=CoreUtils.CreateEngineMaterial(shader);
            requiresIntermediateTexture=true;
            renderPassEvent=RenderPassEvent.AfterRenderingPostProcessing;
            RenderPipelineManager.beginCameraRendering+=Begin;
        }

        static Vector4 Ground(Camera cam,float x,float y)
        {
            Ray r=cam.ViewportPointToRay(new Vector3(x,y,0));
            Vector3 p=r.GetPoint(-r.origin.y/r.direction.y);
            return new Vector4(p.x,p.z,0,0);
        }
        public bool enabled;
        bool blur;
        public void Update(VisibilityOptions options,ComputeBuffer eyes,int count)
        {
            enabled=options.mode!=ObservationMode.Omniscient && material;
            if(!enabled)return;
            blur=options.blur>0.0001f;
            material.SetBuffer("_AMEyes",eyes);
            material.SetInteger("_AMCount",count);
            material.SetFloat("_AMSpread",options.blur);
            material.SetVector("_AMRange",new Vector4(options.clearRadius,options.Outer,
                options.desaturation,options.mode==ObservationMode.Debug?1:0));
        }
        void Begin(ScriptableRenderContext context,Camera cam)
        {
            if(enabled && cam==camera){
                var origin=Ground(cam,0,0);
                material.SetVector("_AMOrigin",origin);
                material.SetVector("_AMRight",Ground(cam,1,0)-origin);
                material.SetVector("_AMUp",Ground(cam,0,1)-origin);
                cam.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(this);
            }
        }
        public void Dispose()
        {
            RenderPipelineManager.beginCameraRendering-=Begin;
            CoreUtils.Destroy(material);
        }
        public override void RecordRenderGraph(RenderGraph graph,ContextContainer frame)
        {
            var resources=frame.Get<UniversalResourceData>();
            if(resources.isActiveTargetBackBuffer)return;
            var source=resources.activeColorTexture;
            var desc=graph.GetTextureDesc(source);
            desc.msaaSamples=MSAASamples.None;
            int width=desc.width,height=desc.height;
            material.SetVector("_AMOutputSize",new Vector4(width,height,1f/width,1f/height));
            desc.bindTextureMS=false;
            desc.clearBuffer=false;
            desc.name="Aftermath focus";
            var output=graph.CreateTexture(desc);
            if(!blur){
                graph.AddBlitPass(new RenderGraphUtils.BlitMaterialParameters(source,output,material,4),"Survivor desaturation");
                resources.cameraColor=output;
                return;
            }
            desc.width=Mathf.Max(1,desc.width/4);
            desc.height=Mathf.Max(1,desc.height/4);
            material.SetVector("_AMTexel",new Vector4(1f/width,1f/height,1f/desc.width,1f/desc.height));
            TextureHandle input=source;
            for(int i=0;i<3;i++){
                desc.name=i==0?"Focus quarter":i==1?"Focus X":"Focus Y";
                var target=graph.CreateTexture(desc);
                graph.AddBlitPass(new RenderGraphUtils.BlitMaterialParameters(input,target,material,i),desc.name);
                input=target;
            }
            using(var builder=graph.AddRasterRenderPass<Composite>("Survivor focus",out var data)){
                data.sharp=source; data.soft=input; data.material=material;
                builder.UseTexture(source);
                builder.UseTexture(input);
                builder.SetRenderAttachment(output,0);
                builder.AllowGlobalStateModification(true);
                builder.SetRenderFunc(static (Composite d,RasterGraphContext ctx)=>{
                    ctx.cmd.SetGlobalTexture(Soft,d.soft);
                    Blitter.BlitTexture(ctx.cmd,d.sharp,new Vector4(1,1,0,0),d.material,3);
                });
            }
            resources.cameraColor=output;
        }
    }
}
