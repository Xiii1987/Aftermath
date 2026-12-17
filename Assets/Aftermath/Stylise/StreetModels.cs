using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using static Aftermath.Stylise.StyliseShadowField;

namespace Aftermath.Stylise
{
    // One mesh each for the fallback columns and the soft camera-facing cones.
    internal sealed class StreetModels : System.IDisposable
    {
        readonly GameObject root, cones;
        readonly Mesh columns, beams;
        readonly Material material, metal;
        readonly List<Vector3> vertices=new List<Vector3>();
        readonly List<Vector2> uv=new List<Vector2>();
        readonly List<int> triangles=new List<int>();

        static GameObject Child(string name, Transform parent)
        {
            var go=new GameObject(name) { hideFlags=HideFlags.HideAndDontSave };
            go.transform.SetParent(parent,false);
            return go;
        }

        public StreetModels(Transform grid,List<TownLighting.Source> lamps,StreetLighting settings)
        {
            root=Child("Aftermath street lighting",grid);
            root.transform.localRotation=Quaternion.Euler(-90,0,0);
            cones=Child("Sodium mist",root.transform);
            material=new Material(Resources.Load<Shader>("AftermathAtmosphere")) { hideFlags=HideFlags.HideAndDontSave };
            float h=settings.height;
            foreach(var lamp in lamps)
            {
                Vector3 p=new Vector3(lamp.position.x,0,lamp.position.y);
                var rotation=Quaternion.LookRotation(new Vector3(lamp.forward.x,0,lamp.forward.y));
                if(settings.prefab)
                {
                    var model=Object.Instantiate(settings.prefab,root.transform,false);
                    model.hideFlags=HideFlags.HideAndDontSave;
                    model.transform.localPosition=p;
                    model.transform.localRotation=rotation;
                    model.transform.localScale*=h/Mathf.Max(.1f,settings.prefabHeight);
                    foreach(var light in model.GetComponentsInChildren<Light>(true)) light.enabled=false;
                    foreach(var collider in model.GetComponentsInChildren<Collider>(true)) collider.enabled=false;
                    foreach(var collider in model.GetComponentsInChildren<Collider2D>(true)) collider.enabled=false;
                    foreach(var body in model.GetComponentsInChildren<Rigidbody>(true)) body.isKinematic=true;
                    foreach(var body in model.GetComponentsInChildren<Rigidbody2D>(true)) body.simulated=false;
                    foreach(var r in model.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode=ShadowCastingMode.Off;
                }
                else
                {
                    Box(p,rotation,new Vector3(0,h*.5f,0),new Vector3(.11f,h,.11f));
                    Box(p,rotation,new Vector3(0,.45f,0),new Vector3(.19f,.9f,.19f));
                    Box(p,rotation,new Vector3(0,h,.38f),new Vector3(.1f,.1f,.85f));
                    Box(p,rotation,new Vector3(0,h-.05f,.81f),new Vector3(.34f,.2f,.62f));
                }
            }
            if(vertices.Count>0)
            {
                metal=new Material(material) { hideFlags=HideFlags.HideAndDontSave, renderQueue=2000 };
                metal.SetFloat("_Mode",1);
                metal.SetFloat("_Depth",1);
                columns=Upload(root,metal);
            }
            foreach(var lamp in lamps)
            {
                var centre=lamp.position+lamp.forward*(settings.prefab ? 0 : .81f);
                Vector3 p=new Vector3(centre.x,0,centre.y);
                // Width is expanded in the vertex stage, along camera right.
                Quad(p,p,p+Vector3.up*h,p+Vector3.up*h);
            }
            beams=Upload(cones,material);
            var bounds=beams.bounds;
            bounds.Expand(h*2);
            beams.bounds=bounds;
            vertices.TrimExcess();
            triangles.TrimExcess();
            uv.TrimExcess();
        }

        void Box(Vector3 p,Quaternion r,Vector3 centre,Vector3 size)
        {
            Vector3 Corner(int i) => p+r*(centre+new Vector3((i%2-.5f)*size.x,
                ((i>>1)%2-.5f)*size.y,((i>>2)-.5f)*size.z));
            void Face(int a,int b,int c,int d) => Quad(Corner(a),Corner(b),Corner(c),Corner(d));
            Face(0,1,3,2); Face(4,6,7,5); Face(0,2,6,4);
            Face(1,5,7,3); Face(0,4,5,1); Face(2,3,7,6);
        }

        void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d)
        {
            int i=vertices.Count;
            vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
            uv.Add(Vector2.zero); uv.Add(Vector2.right); uv.Add(Vector2.one); uv.Add(Vector2.up);
            triangles.Add(i); triangles.Add(i+1); triangles.Add(i+2);
            triangles.Add(i); triangles.Add(i+2); triangles.Add(i+3);
        }

        Mesh Upload(GameObject go,Material mat)
        {
            var mesh=new Mesh { name=go.name, hideFlags=HideFlags.HideAndDontSave, indexFormat=IndexFormat.UInt32 };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0,uv);
            mesh.SetTriangles(triangles,0);
            vertices.Clear(); triangles.Clear(); uv.Clear();
            go.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=mat;
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            renderer.receiveShadows=false;
            renderer.sortingOrder=8;
            return mesh;
        }

        public void Show(bool enabled,bool haze)
        {
            if(root && root.activeSelf!=enabled) root.SetActive(enabled);
            if(cones && cones.activeSelf!=haze) cones.SetActive(haze);
        }

        public void Dispose()
        {
            if(root) root.SetActive(false);
            Destroy(root); Destroy(columns); Destroy(beams); Destroy(material); Destroy(metal);
        }
    }
}
