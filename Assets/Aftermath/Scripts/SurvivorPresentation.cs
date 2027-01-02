using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Aftermath.Prototype
{
    // Entirely visual: no colliders, simulation state or per-frame GameObject creation.
    internal sealed class SurvivorPresentation : System.IDisposable
    {
        static readonly int Anchor=Shader.PropertyToID("_AnchorWS");
        static readonly int MainTex=Shader.PropertyToID("_MainTex");
        static readonly int Opacity=Shader.PropertyToID("_LabelOpacity");
        static readonly Color BaseLine=new Color(1,1,1,.58f),Pulse=new Color(3.5f,3.5f,3.5f,.95f);
        const int FontSize=32;
        readonly Camera camera;
        readonly LocalActors actors;
        readonly Transform root;
        readonly Material routeMaterial,backgroundMaterial,fontMaterial;
        readonly Mesh routeMesh;
        readonly MeshRenderer routeRenderer;
        readonly List<Vector3> vertices=new List<Vector3>(256);
        readonly List<Color> colors=new List<Color>(256);
        readonly List<int> triangles=new List<int>(384);
        readonly List<Vector2> uv=new List<Vector2>(128);
        readonly List<int> glyphs=new List<int>(128);
        readonly Dictionary<SurvivorActor,NameView> names=new Dictionary<SurvivorActor,NameView>();
        readonly StringBuilder alphabet=new StringBuilder();
        readonly MaterialPropertyBlock block=new MaterialPropertyBlock();
        readonly Font font;
        readonly UniversalAdditionalCameraData cameraData;
        readonly CameraOverrideOption originalDepth;
        bool atlasDirty=true;
        sealed class NameView
        {
            internal SurvivorActor actor;
            internal Transform head,objectTransform;
            internal Mesh mesh;
            internal MeshRenderer renderer;
            internal string text;
            internal int seen;
        }

        internal SurvivorPresentation(Camera camera,LocalActors actors,Transform parent){
            this.camera=camera;this.actors=actors;
            root=new GameObject("Survivor presentation").transform;
            root.SetParent(parent,false);root.SetPositionAndRotation(Vector3.zero,Quaternion.identity);
            var shader=Resources.Load<Shader>("SurvivorPresentation");
            if(!shader){Debug.LogWarning("Aftermath: SurvivorPresentation shader missing.");return;}
            routeMaterial=new Material(shader){name="Survivor route",renderQueue=3005};
            backgroundMaterial=new Material(shader){name="Survivor label background",renderQueue=3100};
            fontMaterial=new Material(shader){name="Survivor label glyphs",renderQueue=3101};
            fontMaterial.SetFloat("_Font",1);
            font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if(font){fontMaterial.SetTexture(MainTex,font.material.mainTexture);Font.textureRebuilt+=AtlasRebuilt;}
            cameraData=camera.GetComponent<UniversalAdditionalCameraData>();
            if(cameraData){originalDepth=cameraData.requiresDepthOption;cameraData.requiresDepthOption=CameraOverrideOption.On;}
            routeMesh=new Mesh{name="Selected survivor route",indexFormat=IndexFormat.UInt32};
            routeMesh.MarkDynamic();
            routeRenderer=CreateRenderer("Selected survivor route",routeMesh,routeMaterial);
        }
        MeshRenderer CreateRenderer(string name,Mesh mesh,params Material[] materials){
            var go=new GameObject(name);go.transform.SetParent(root,false);
            go.AddComponent<MeshFilter>().sharedMesh=mesh;
            var r=go.AddComponent<MeshRenderer>();r.sharedMaterials=materials;
            r.shadowCastingMode=ShadowCastingMode.Off;r.receiveShadows=false;
            r.lightProbeUsage=LightProbeUsage.Off;r.reflectionProbeUsage=ReflectionProbeUsage.Off;
            return r;
        }
        void AtlasRebuilt(Font changed){if(changed==font)atlasDirty=true;}
        Vector3 Ground(Vector2 p,float extra=.035f)=>WorldPlane.ToWorld(p,actors.ActorSurfaceHeight(p)+extra);
        float PixelMetres=>2*camera.orthographicSize/Mathf.Max(1,camera.pixelHeight);
        void ClearScratch(){vertices.Clear();colors.Clear();triangles.Clear();uv.Clear();glyphs.Clear();}
        void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Color color,List<int> indices){
            int i=vertices.Count;vertices.Add(a);vertices.Add(b);vertices.Add(c);vertices.Add(d);
            for(int j=0;j<4;j++)colors.Add(color);
            indices.Add(i);indices.Add(i+1);indices.Add(i+2);indices.Add(i);indices.Add(i+2);indices.Add(i+3);
        }
        void Stroke(Vector2 a,Vector2 b,float width,Color color,float elevation=.045f){
            Vector2 delta=b-a;if(delta.sqrMagnitude<.000001f)return;
            Vector2 n=new Vector2(-delta.y,delta.x).normalized*(width*.5f);
            Quad(Ground(a+n,elevation),Ground(b+n,elevation),Ground(b-n,elevation),Ground(a-n,elevation),color,triangles);
        }
        void DrawRoute(SurvivorActor actor,bool showPath){
            if(!routeRenderer)return;
            bool show=actor!=null&&actor.state.health>0;
            routeRenderer.enabled=show;if(!show)return;
            ClearScratch();
            Vector2 pos=actor.state.position;
            Vector2 a=pos+new Vector2(-.5f,-.5f),b=pos+new Vector2(.5f,-.5f),
                c=pos+new Vector2(.5f,.5f),d=pos+new Vector2(-.5f,.5f);
            Quad(Ground(a),Ground(b),Ground(c),Ground(d),new Color(1,1,1,.17f),triangles);
            float markerWidth=Mathf.Clamp(PixelMetres*1.3f,.035f,.11f);
            Bracket(a,b,d,markerWidth);Bracket(b,a,c,markerWidth);Bracket(c,b,d,markerWidth);Bracket(d,a,c,markerWidth);
            // Only the route stroke is doubled; selection brackets retain their V1.1 weight.
            float width=Mathf.Clamp(PixelMetres*2.6f,.07f,.22f);
            if(showPath&&!actor.queued&&actor.next<actor.path.Count&&!actor.arrived){
                Vector2 previous=pos;float total=0;
                for(int i=actor.next;i<actor.path.Count;i++){
                    Vector2 next=actor.path[i];total+=Vector2.Distance(previous,next);previous=next;
                }
                const float pulseLength=2.5f;
                float pulseEnd=Mathf.Repeat(Time.unscaledTime*6,total+pulseLength);
                float travelled=0;previous=pos;
                for(int i=actor.next;i<actor.path.Count;i++){
                    Vector2 next=actor.path[i];float length=Vector2.Distance(previous,next);
                    Stroke(previous,next,width,BaseLine);
                    if(length>.0001f){
                        float from=Mathf.Max(0,pulseEnd-pulseLength-travelled),to=Mathf.Min(length,pulseEnd-travelled);
                        if(to>from)Stroke(Vector2.Lerp(previous,next,from/length),Vector2.Lerp(previous,next,to/length),width*1.25f,Pulse,.055f);
                    }
                    travelled+=length;previous=next;
                }
                const float arm=.30f;
                Stroke(previous-Vector2.right*arm,previous+Vector2.right*arm,markerWidth,Color.white,.06f);
                Stroke(previous-Vector2.up*arm,previous+Vector2.up*arm,markerWidth,Color.white,.06f);
            }
            routeMesh.Clear();routeMesh.SetVertices(vertices);routeMesh.SetColors(colors);
            routeMesh.SetTriangles(triangles,0,true);
        }
        void Bracket(Vector2 corner,Vector2 a,Vector2 b,float width){
            Stroke(corner,Vector2.MoveTowards(corner,a,.24f),width,Color.white,.05f);
            Stroke(corner,Vector2.MoveTowards(corner,b,.24f),width,Color.white,.05f);
        }
        NameView View(SurvivorActor actor){
            if(names.TryGetValue(actor,out var v))return v;
            var animator=actor.view.GetComponentInChildren<Animator>(true);
            v=new NameView{actor=actor,head=animator&&animator.avatar&&animator.avatar.isValid&&animator.isHuman?animator.GetBoneTransform(HumanBodyBones.Head):null};
            names.Add(actor,v);atlasDirty=true;return v;
        }
        Vector3 Head(NameView v){
            if(v.head)return v.head.position+Vector3.up*.12f;
            return Ground(v.actor.state.position,v.actor.humanoid&&v.actor.humanoid.HasArtwork?1.6f:.12f);
        }
        static Vector2 Screen(Camera camera,Vector3 world){
            Vector3 p=camera.WorldToScreenPoint(world);return new Vector2(p.x,UnityEngine.Screen.height-p.y);
        }
        // Screen-space capsule from feet to the live head bone; no physics or nav changes.
        internal SurvivorActor Pick(Vector2 pointer){
            SurvivorActor best=null;float score=float.PositiveInfinity;
            foreach(var a in actors.survivors){
                if(a.state.health<=0||!a.view||!a.view.activeInHierarchy)continue;
                var v=View(a);
                Vector3 h=Head(v);if(camera.WorldToViewportPoint(h).z<=0)continue;
                Vector2 foot=Screen(camera,Ground(a.state.position)),head=Screen(camera,h);
                Vector2 delta=head-foot;
                float t=delta.sqrMagnitude>.001f?Mathf.Clamp01(Vector2.Dot(pointer-foot,delta)/delta.sqrMagnitude):0;
                float distance=Vector2.Distance(pointer,foot+delta*t);
                float radius=Mathf.Max(10,.42f/Mathf.Max(.0001f,PixelMetres));
                if(distance<=radius){
                    float rank=distance+camera.WorldToViewportPoint(h).z*.0001f;
                    if(rank<score){score=rank;best=a;}
                }
            }
            return best;
        }
        void BuildName(NameView v){
            if(!v.mesh){
                v.mesh=new Mesh{name="Survivor name"};
                v.renderer=CreateRenderer("Survivor name",v.mesh,backgroundMaterial,fontMaterial);
                v.objectTransform=v.renderer.transform;
            }
            ClearScratch();
            string name=v.actor.state.name??"";
            int width=0,minY=0,maxY=FontSize;
            foreach(char ch in name)if(font.GetCharacterInfo(ch,out var g,FontSize)){
                width+=g.advance;minY=Mathf.Min(minY,g.minY);maxY=Mathf.Max(maxY,g.maxY);
            }
            float x=-width*.5f;
            float bottom=minY-4,top=maxY+3;
            Quad(new Vector3(x-7,bottom,0),new Vector3(x-7,top,0),new Vector3(-x+7,top,0),new Vector3(-x+7,bottom,0),new Color(.035f,.13f,.085f,.88f),triangles);
            for(int i=0;i<4;i++)uv.Add(Vector2.zero);
            foreach(char ch in name){
                if(!font.GetCharacterInfo(ch,out var g,FontSize))continue;
                if(g.maxX>g.minX&&g.maxY>g.minY){
                    Quad(new Vector3(x+g.minX,g.minY,0),new Vector3(x+g.minX,g.maxY,0),new Vector3(x+g.maxX,g.maxY,0),new Vector3(x+g.maxX,g.minY,0),Color.white,glyphs);
                    uv.Add(g.uvBottomLeft);uv.Add(g.uvTopLeft);uv.Add(g.uvTopRight);uv.Add(g.uvBottomRight);
                }
                x+=g.advance;
            }
            v.mesh.Clear();v.mesh.SetVertices(vertices);v.mesh.SetColors(colors);v.mesh.SetUVs(0,uv);
            v.mesh.subMeshCount=2;v.mesh.SetTriangles(triangles,0,false);v.mesh.SetTriangles(glyphs,1,true);
            v.text=name;
        }
        void DrawNames(bool show,SurvivorActor selected){
            int frame=Time.frameCount;
            if(show&&font){
                foreach(var a in actors.survivors){
                    if(a.state.health<=0||!a.view||!a.view.activeInHierarchy)continue;
                    var v=View(a);v.seen=frame;
                    if(v.text!=(a.state.name??""))atlasDirty=true;
                }
                if(atlasDirty){
                    alphabet.Clear();foreach(var v in names.Values)if(v.seen==frame)alphabet.Append(v.actor.state.name);
                    font.RequestCharactersInTexture(alphabet.ToString(),FontSize);
                    fontMaterial.SetTexture(MainTex,font.material.mainTexture);
                    foreach(var v in names.Values)if(v.seen==frame)BuildName(v);
                    atlasDirty=false;
                }
            }
            foreach(var v in names.Values){
                if(!v.renderer)continue;
                if(!show||v.seen!=frame){v.renderer.enabled=false;continue;}
                Vector3 head=Head(v),screen=camera.WorldToViewportPoint(head);
                bool visible=screen.z>0&&screen.x>=-.02f&&screen.x<=1.02f&&screen.y>=0&&screen.y<=1;
                if(!visible){v.renderer.enabled=false;continue;}
                // Fade against the actual projected body size; selected names
                // remain readable across a wider zoom range. Marker-only fallback
                // uses its approximate visible diameter instead of a zero-height body.
                Vector3 foot=camera.WorldToViewportPoint(Ground(v.actor.state.position));
                Vector2 projected=new Vector2((screen.x-foot.x)*camera.pixelWidth,(screen.y-foot.y)*camera.pixelHeight);
                float pixels=Mathf.Max(projected.magnitude,.6f/Mathf.Max(.0001f,PixelMetres));
                bool focused=v.actor==selected;
                float alpha=Mathf.SmoothStep(0,1,Mathf.InverseLerp(focused?4:8,focused?12:20,pixels));
                v.renderer.enabled=alpha>.001f;
                if(!v.renderer.enabled)continue;
                // Half scale reduces both font and its background padding.
                // The depth-tested head anchor still hides labels behind geometry.
                v.objectTransform.SetPositionAndRotation(head+Vector3.up*.30f,camera.transform.rotation);
                v.objectTransform.localScale=Vector3.one*(PixelMetres*.28f);
                Vector3 anchor=head-camera.transform.forward*.12f;
                block.SetVector(Anchor,new Vector4(anchor.x,anchor.y,anchor.z,1));
                block.SetFloat(Opacity,alpha);
                v.renderer.SetPropertyBlock(block);
            }
        }
        internal void Tick(SurvivorActor selected,bool showPath,bool showNames,bool hide){
            if(!root||!routeRenderer)return;
            DrawRoute(hide?null:selected,showPath);DrawNames(!hide&&showNames,selected);
        }
        public void Dispose(){
            if(font)Font.textureRebuilt-=AtlasRebuilt;
            if(cameraData)cameraData.requiresDepthOption=originalDepth;
            foreach(var v in names.Values)if(v.mesh)Object.Destroy(v.mesh);
            names.Clear();
            if(routeMesh)Object.Destroy(routeMesh);
            if(routeMaterial)Object.Destroy(routeMaterial);
            if(backgroundMaterial)Object.Destroy(backgroundMaterial);
            if(fontMaterial)Object.Destroy(fontMaterial);
            if(root){root.gameObject.SetActive(false);Object.Destroy(root.gameObject);}
        }
    }
}
