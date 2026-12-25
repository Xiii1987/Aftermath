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
        MaterialPropertyBlock fade;
        static readonly Matrix4x4[] buffer=new Matrix4x4[511];
        static readonly Plane[] planes=new Plane[6];
        static int frame=-1;
        static Vector3 focus;
        static Camera view;

        void LateUpdate()
        {
            if(frame!=Time.frameCount)
            {
                frame=Time.frameCount;
                view=Camera.main;
                if(!view) return;
                GeometryUtility.CalculateFrustumPlanes(view,planes);
                focus=TownshipStream.Focus(view);
            }
            if(!view || !material || !quad) return;
            float density=view.orthographic?1-Mathf.InverseLerp(zoom*.45f,zoom,view.orthographicSize):1;
            if(density<=0) return;
            var bounds=new Bounds(transform.TransformPoint(new Vector3(62.5f,62.5f,0)),new Vector3(140,20,140));
            if(bounds.SqrDistance(focus)>range.y*range.y || !GeometryUtility.TestPlanesAABB(planes,bounds)) return;
            var rp=new RenderParams(material){camera=view,shadowCastingMode=ShadowCastingMode.Off,receiveShadows=false};
            if(hidden>0)
            {
                fade??=new MaterialPropertyBlock();
                fade.SetFloat("_AMStreamHide",hidden);
                rp.matProps=fade;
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
