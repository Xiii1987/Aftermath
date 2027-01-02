using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Aftermath.Prototype
{
    public sealed class TownshipPlants : MonoBehaviour
    {
        [Serializable] public struct Plant
        {
            public Vector2 point, size;
            public float angle, rank;
        }
        public Plant[] plants;
        public Material material;
        public Mesh quad;
        public Vector2 range;
        public float zoom;
        public bool upright;
        internal float hidden;
        internal bool debugHidden;
        // Match the two float4s in TownshipPlants.shader. One immutable upload per group.
        struct Instance
        {
            public Vector4 centreRank, sizeRotation;
        }
        const int Across=10, Count=Across*Across;
        const float PatchSize=(float)TownshipPlan.ChunkSize/Across;
        struct Run { public int first,length; }
        readonly int[] ends=new int[Count];
        readonly Bounds[] patches=new Bounds[Count];
        readonly Run[] runs=new Run[Count];
        int runCount, lastRevision=-1;
        GraphicsBuffer instances;
        Bounds bounds;
        MaterialPropertyBlock props;
        static readonly Matrix4x4[] buffer=new Matrix4x4[511];
        static readonly Plane[] planes=new Plane[6];
        static int frame=-1, revision;
        static Matrix4x4 cameraMatrix;
        static Vector3 focus;
        static Camera view;
        static readonly int Data=Shader.PropertyToID("_AMPlants");
        static readonly int First=Shader.PropertyToID("_AMFirst");
        static readonly int FocusDensity=Shader.PropertyToID("_AMFocusDensity");
        static readonly int Limits=Shader.PropertyToID("_AMLimits");
        static readonly int Hide=Shader.PropertyToID("_AMStreamHide");

        static int Patch(Vector2 p) =>
            Mathf.Clamp(Mathf.FloorToInt(p.y/PatchSize),0,Across-1)*Across+
            Mathf.Clamp(Mathf.FloorToInt(p.x/PatchSize),0,Across-1);

        internal void Prepare()
        {
            if(instances!=null || plants==null || plants.Length==0 || !material ||
                SystemInfo.graphicsShaderLevel<45 || !SystemInfo.supportsComputeShaders ||
                SystemInfo.maxComputeBufferInputsVertex<1) return;

            var matrix=transform.localToWorldMatrix;
            var cursor=new int[Count];
            foreach(var p in plants) cursor[Patch(p.point)]++;
            int offset=0;
            for(int i=0;i<Count;i++)
            {
                int n=cursor[i];
                cursor[i]=offset;
                offset+=n;
                ends[i]=offset;
            }
            var records=new Instance[plants.Length];
            float wind=Mathf.Abs(material.GetFloat("_Wind"));
            bounds=new Bounds(matrix.MultiplyPoint3x4(plants[0].point),Vector3.zero);
            foreach(var p in plants)
            {
                int patch=Patch(p.point);
                int index=cursor[patch]++;
                Vector3 pos=matrix.MultiplyPoint3x4(p.point);
                float angle=p.angle*Mathf.Deg2Rad;
                records[index]=new Instance{
                    centreRank=new Vector4(pos.x,pos.y,pos.z,p.rank),
                    sizeRotation=new Vector4(p.size.x,p.size.y,Mathf.Cos(angle),Mathf.Sin(angle))};
                // Include wind displacement and any billboard orientation at patch boundaries.
                float radius=p.size.magnitude+wind*Mathf.Abs(p.size.x);
                var card=new Bounds(pos,Vector3.one*(2*radius));
                if(index==(patch==0?0:ends[patch-1])) patches[patch]=card;
                else patches[patch].Encapsulate(card);
                bounds.Encapsulate(card);
            }
            instances=new GraphicsBuffer(GraphicsBuffer.Target.Structured,records.Length,32);
            instances.SetData(records);
            material.EnableKeyword("AM_PLANT_BUFFER");
            props=new MaterialPropertyBlock();
            props.SetBuffer(Data,instances);
            props.SetVector(Limits,new Vector4(range.x,range.y,upright?1:0,0));
            lastRevision=-1;
        }

        internal void ReleaseBuffer()
        {
            instances?.Dispose();
            instances=null;
            props=null;
        }

        void OnDisable()=>ReleaseBuffer();

        // Adjacent visible patches share a draw. No per-plant CPU work after Prepare.
        void Cull()
        {
            runCount=0;
            lastRevision=revision;
            float far2=range.y*range.y;
            bool Visible(Bounds b)=>b.SqrDistance(focus)<=far2 && GeometryUtility.TestPlanesAABB(planes,b);
            if(!Visible(bounds)) return;
            int first=0;
            for(int i=0;i<Count;i++)
            {
                int end=ends[i];
                if(end==first) continue;
                if(Visible(patches[i]))
                {
                    if(runCount>0 && runs[runCount-1].first+runs[runCount-1].length==first)
                        runs[runCount-1].length+=end-first;
                    else runs[runCount++]=new Run{first=first,length=end-first};
                }
                first=end;
            }
        }

        void LateUpdate()
        {
            if(debugHidden) return;
            if(frame!=Time.frameCount)
            {
                frame=Time.frameCount;
                view=Camera.main;
                if(!view) return;
                var vp=view.projectionMatrix*view.worldToCameraMatrix;
                if(!vp.Equals(cameraMatrix))
                {
                    cameraMatrix=vp;
                    GeometryUtility.CalculateFrustumPlanes(vp,planes);
                    focus=TownshipStream.Focus(view);
                    revision++;
                }
            }
            if(!view || !material || !quad || plants==null || plants.Length==0) return;
            float density=view.orthographic?1-Mathf.InverseLerp(zoom*.45f,zoom,view.orthographicSize):1;
            float streamHidden=TownshipStream.StreamingFogEnabled?hidden:0;
            if(density<=0 || streamHidden>=1) return;
            if(instances==null) Prepare();
            if(instances==null) { DrawLegacy(density); return; }
            if(lastRevision!=revision) Cull();
            if(runCount==0) return;
            props.SetFloat(Hide,streamHidden);
            props.SetVector(FocusDensity,new Vector4(focus.x,focus.y,focus.z,density));
            var rp=new RenderParams(material){camera=view,worldBounds=bounds,matProps=props,
                shadowCastingMode=ShadowCastingMode.Off,receiveShadows=false};
            for(int i=0;i<runCount;i++)
            {
                props.SetFloat(First,runs[i].first);
                Graphics.RenderMeshPrimitives(rp,quad,0,runs[i].length);
            }
        }

        // Keep the original instanced path for devices without vertex structured buffers.
        void DrawLegacy(float density)
        {
            var box=new Bounds(transform.TransformPoint(new Vector3(62.5f,62.5f,0)),new Vector3(140,20,140));
            if(box.SqrDistance(focus)>range.y*range.y || !GeometryUtility.TestPlanesAABB(planes,box)) return;
            var rp=new RenderParams(material){camera=view,shadowCastingMode=ShadowCastingMode.Off,receiveShadows=false};
            if(TownshipStream.StreamingFogEnabled && hidden>0)
            {
                props??=new MaterialPropertyBlock();
                props.SetFloat("_AMStreamHide",hidden);
                rp.matProps=props;
            }
            int n=0;
            var matrix=transform.localToWorldMatrix;
            foreach(var p in plants)
            {
                if(p.rank>=density) continue;
                Vector3 world=matrix.MultiplyPoint3x4(p.point);
                float limit=Mathf.Lerp(range.y,range.x,p.rank/density);
                if((world-focus).sqrMagnitude>=limit*limit) continue;
                var rotation=upright?view.transform.rotation:WorldPlane.GridRotation*Quaternion.AngleAxis(p.angle,Vector3.forward);
                buffer[n++]=Matrix4x4.TRS(world,rotation,new Vector3(p.size.x,p.size.y,1));
                if(n==buffer.Length){ Graphics.RenderMeshInstanced(rp,quad,0,buffer,n); n=0; }
            }
            if(n>0) Graphics.RenderMeshInstanced(rp,quad,0,buffer,n);
        }
    }
}
