using UnityEngine;

namespace Aftermath.Prototype
{
    public sealed class TownshipTreeRange : MonoBehaviour
    {
        public Vector2 range;
        public float zoom;
        Renderer[] trees;
        void Start()
        {
            trees=GetComponentsInChildren<Renderer>(true);
            InvokeRepeating(nameof(Refresh),0,.3f);
        }
        void Refresh()
        {
            var view=Camera.main;
            if(!view) return;
            Vector3 focus=TownshipStream.Focus(view);
            float density=view.orthographic?1-Mathf.InverseLerp(zoom*.6f,zoom,view.orthographicSize):1;
            foreach(var tree in trees)
            {
                var p=tree.transform.position;
                float threshold=Mathf.Repeat(p.x*.753f+p.z*.347f,1);
                float distance=Mathf.Lerp(range.y,range.x,threshold);
                tree.forceRenderingOff=threshold>=density || (p-focus).sqrMagnitude>distance*distance;
            }
        }
    }
}
