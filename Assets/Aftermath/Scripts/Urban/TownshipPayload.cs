using System;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using Aftermath.Buildings;
using UnityEngine;

namespace Aftermath.Prototype
{
    // One native binary asset per layer. All reusable art is referenced, never embedded.
    [PreferBinarySerialization]
    public sealed class TownshipPayload : ScriptableObject
    {
        public static float GardenAt(float max,Vector2 fit,float x)=>
            Mathf.Clamp(max+fit.x+fit.y*x,0,max);

        public static IEnumerable<Vector2> RearSpans(float left,float right,Vector2[] cuts){
            float cursor=left;
            if(cuts!=null)foreach(var cut in cuts){
                if(cut.y<=cursor+.0001f)continue;
                if(cut.x>=right-.0001f)break;
                if(cut.x>cursor+.0001f)yield return new Vector2(cursor,Mathf.Min(right,cut.x));
                cursor=Mathf.Max(cursor,cut.y);
                if(cursor>=right-.0001f)yield break;
            }
            if(right-cursor>.0001f)yield return new Vector2(cursor,right);
        }

        // Fractions of the resolved join-to-target segment. Exactly one
        // owner emits each interval; a neighbouring garden can own all of it.
        [Serializable] public struct SideSpan
        {
            public float from,to;
            public bool startPost,endPost;
        }
        // Coordinates are relative to the row's unshifted frontage.
        [Serializable] public struct SideJoin
        {
            public int x,fromY;
            public Vector2 anchor,join,rear,target;
            // Old chunks have connectors only and retain the other original
            // run. New bilateral joins also own zero or more line intervals.
            public bool usesSharedLine;
            public SideSpan[] sharedSpans;
            public Vector2 OnLine(float fraction)=>Vector2.Lerp(join,target,fraction);
            public bool Contains(Vector2 point){
                // The two triangles cover the absorbed strip (including wedges).
                bool Triangle(Vector2 a,Vector2 b,Vector2 c){
                    float Cross(Vector2 u,Vector2 v)=>u.x*v.y-u.y*v.x;
                    if(Mathf.Abs(Cross(b-a,c-a))<.0001f)return false;
                    float u=Cross(b-a,point-a),v=Cross(c-b,point-b),w=Cross(a-c,point-c);
                    return (u>=0&&v>=0&&w>=0)||(u<=0&&v<=0&&w<=0);
                }
                return Triangle(anchor,join,target)||Triangle(anchor,target,rear);
            }
        }
        // Per-member, frontage-normalised coordinates. Keep references to
        // Workshop source indices so styles and flips survive each generation.
        [Serializable] public struct GardenLine
        {
            public Vector2 a,b;
            public int source;
            public int[] omit;
            // Normalised, authoritative support stations including every shared junction.
            public float[] stations;
            public bool Post(int index)=>omit==null||Array.IndexOf(omit,index)<0;
            // Distribute the remainder over the entire run. A few millimetres
            // of rounding must never create a tiny extra end panel.
            public int Panels(int width)=>stations!=null&&stations.Length>=2?stations.Length-1:
                PanelCount(Vector2.Distance(a,b),width);
            public static int PanelCount(float length,int width)=>Mathf.Max(1,Mathf.CeilToInt((length-.015f)/width));
            public Vector2 Point(int index,int width)=>Vector2.Lerp(a,b,
                stations!=null&&stations.Length>=2?stations[index]:(float)index/Panels(width));
        }
        [Serializable] public struct Garden
        {
            public int member,offset;
            public Vector2[] outline;
            public Vector4[] removed;
            public GardenLine[] lines;
            public bool Removes(Vector2 mid){
                if(removed!=null)foreach(var e in removed)
                    if(mid.x>=Mathf.Min(e.x,e.z)-.001f&&mid.x<=Mathf.Max(e.x,e.z)+.001f&&
                       mid.y>=Mathf.Min(e.y,e.w)-.001f&&mid.y<=Mathf.Max(e.y,e.w)+.001f)return true;
                return false;
            }
        }
        public static bool InPolygon(Vector2[] loop,Vector2 p){
            if(loop==null||loop.Length<3)return false;
            bool inside=false;
            var a=loop[loop.Length-1];
            foreach(var b in loop){
                if((a.y>p.y)!=(b.y>p.y)&&p.x<(b.x-a.x)*(p.y-a.y)/(b.y-a.y)+a.x)inside=!inside;
                a=b;
            }
            return inside;
        }
        public static bool InGarden(Garden[] plans,Vector2 rowPoint){
            if(plans!=null)foreach(var g in plans)
                if(InPolygon(g.outline,rowPoint-Vector2.right*g.offset))return true;
            return false;
        }
        // Optional bake-only snapshots in world coordinates. Indexed in exactly
        // the same row/member order as TownshipStream.sites.
        [Serializable] public struct DebugLoop { public Vector2[] points; public int other; }
        [Serializable] public sealed class PlotDiagnostic {
            public int row,member;
            public Vector2[] original;
            public List<DebugLoop> proposed=new List<DebugLoop>();
            public List<DebugLoop> expanded=new List<DebugLoop>();
            public List<DebugLoop> expandedEdges=new List<DebugLoop>();
            public List<DebugLoop> fill=new List<DebugLoop>();
            public List<DebugLoop> overlaps=new List<DebugLoop>();
        }
        static double DebugCross(Vector2 a,Vector2 b,Vector2 c)=>
            ((double)b.x-a.x)*((double)c.y-a.y)-((double)b.y-a.y)*((double)c.x-a.x);
        // Ear-clipping for concave ownership loops; never alter the result of the solver.
        public static int[] DebugTriangles(Vector2[] polygon){
            if(polygon==null||polygon.Length<3)return Array.Empty<int>();
            var remaining=new List<int>();var triangles=new List<int>();
            double area=0;
            for(int i=0;i<polygon.Length;i++){
                if((polygon[i]-polygon[(i+1)%polygon.Length]).sqrMagnitude>1e-12f)remaining.Add(i);
                area+=DebugCross(polygon[0],polygon[i],polygon[(i+1)%polygon.Length]);
            }
            if(area<0)remaining.Reverse();
            while(remaining.Count>=3){
                bool cut=false;
                for(int i=0;i<remaining.Count;i++){
                    int a=remaining[(i+remaining.Count-1)%remaining.Count],b=remaining[i],c=remaining[(i+1)%remaining.Count];
                    double turn=DebugCross(polygon[a],polygon[b],polygon[c]);
                    if(Math.Abs(turn)<1e-8){remaining.RemoveAt(i);cut=true;break;}
                    if(turn<0)continue;
                    bool contained=false;
                    foreach(int j in remaining){
                        if(j==a||j==b||j==c)continue;
                        if(DebugCross(polygon[a],polygon[b],polygon[j])>=0&&
                            DebugCross(polygon[b],polygon[c],polygon[j])>=0&&
                            DebugCross(polygon[c],polygon[a],polygon[j])>=0){contained=true;break;}
                    }
                    if(contained)continue;
                    triangles.Add(a);triangles.Add(b);triangles.Add(c);
                    remaining.RemoveAt(i);cut=true;break;
                }
                if(!cut)return Array.Empty<int>();
            }
            return triangles.ToArray();
        }
        // Both triangles are CCW. Clip only diagnostic geometry, with a tiny
        // area tolerance to avoid highlighting floating-point contact seams.
        public static Vector2[] DebugIntersection(Vector2 a,Vector2 b,Vector2 c,Vector2 d,Vector2 e,Vector2 f){
            if(Mathf.Max(a.x,Mathf.Max(b.x,c.x))<=Mathf.Min(d.x,Mathf.Min(e.x,f.x))||
                Mathf.Max(d.x,Mathf.Max(e.x,f.x))<=Mathf.Min(a.x,Mathf.Min(b.x,c.x))||
                Mathf.Max(a.y,Mathf.Max(b.y,c.y))<=Mathf.Min(d.y,Mathf.Min(e.y,f.y))||
                Mathf.Max(d.y,Mathf.Max(e.y,f.y))<=Mathf.Min(a.y,Mathf.Min(b.y,c.y)))return Array.Empty<Vector2>();
            var result=new List<Vector2>{a,b,c};
            var clip=new[]{d,e,f};
            for(int i=0;i<3&&result.Count>0;i++){
                var p=clip[i];var q=clip[(i+1)%3];
                var next=new List<Vector2>();var prev=result[result.Count-1];
                double x=DebugCross(p,q,prev);
                foreach(var curr in result){
                    double y=DebugCross(p,q,curr);
                    if((x<0)!=(y<0))next.Add(Vector2.Lerp(prev,curr,(float)(x/(x-y))));
                    if(y>=0)next.Add(curr);
                    prev=curr;x=y;
                }
                result=next;
            }
            double area=0;
            for(int i=1;i+1<result.Count;i++)area+=DebugCross(result[0],result[i],result[i+1]);
            return area>0.0002?result.ToArray():Array.Empty<Vector2>();
        }
        [Serializable] public struct GardenProp
        {
            public GameObject prefab;
            public Vector2 position; // continuous row frame, including member offset
            public Quaternion rotation;
            public Vector3 scale;
            public Vector2Int[] blocked; // world grid, non-trigger collider footprints
        }
        [Serializable] public struct Row
        {
            public Vector2 origin,right;
            public float garden,rearLink;
            // Depth change per metre along the frontage, measured from the deeper end.
            public Vector2 rearFit,linkDirection;
            public Vector2[] sharedRear;
            public TownshipPayload.SideJoin[] sideJoins;
            public GardenProp[] outdoorProps;
            public TownshipPayload.Garden[] gardens;
            public int gap,phase;
            public bool pair,firstMirrored;
            public BuildingTemplate[] members;
            public BoundaryPlan boundaryPlan;
        }
        // Part indices are stable within the baked row. Endpoints and plot
        // member remain available independently of grouped rendering.
        [Serializable] public struct BoundaryPart
        {
            public int plot,group;
            public GameObject prefab;
            public Vector2 a,b;
            public Vector3 position,scale;
            public Quaternion rotation;
            public string name;
            public bool fence,debugFence;
        }
        [Serializable] public sealed class BoundaryGroup
        {
            public int plot;
            public Mesh mesh;
            public MeshRenderer source;
            public int[] parts;
            public List<BoundarySection> sections;
        }
        [Serializable] public sealed class BoundarySection
        {
            public Mesh mesh;
            public MeshRenderer source;
            public Material material;
        }
        [Serializable] public sealed class BoundaryPlan
        {
            public int version;
            public List<BoundaryPart> parts=new List<BoundaryPart>();
            public List<BoundaryGroup> groups=new List<BoundaryGroup>();
        }
        [Serializable] public struct Lamp
        {
            public Vector2 point,inward;
            public GameObject prefab;
            public Material emissiveMaterial;
        }
        [Serializable] public struct Surface
        {
            public Vector3 position;
            public Quaternion rotation;
            public Texture texture;
            public Shader riverShader;
            public Material riverMaterial;
            public Color riverTint;
            public int order;
            public bool paved;
            public Vector3[] vertices;
            public Vector2[] uv;
            public Color32[] colours;
            public int[] triangles;
            [SerializeField] byte[] deflatedV1;
            [SerializeField] int vertexCount,indexCount;
            bool Packed=>deflatedV1!=null && deflatedV1.Length>0;
            public Mesh bakedMesh;
            public int VertexCount=>bakedMesh?bakedMesh.vertexCount:Packed?vertexCount:vertices.Length;
            public int IndexCount=>bakedMesh?(int)bakedMesh.GetIndexCount(0):Packed?indexCount:triangles.Length;
            public Mesh CreateMesh()
            {
                UnpackRoad();
                var mesh=new Mesh{indexFormat=vertices.Length>65535?UnityEngine.Rendering.IndexFormat.UInt32:UnityEngine.Rendering.IndexFormat.UInt16};
                mesh.vertices=vertices;mesh.colors32=colours;mesh.uv=uv;mesh.triangles=triangles;
                if(riverShader){mesh.RecalculateNormals();if(riverMaterial)mesh.RecalculateTangents();}
                return mesh;
            }
#if UNITY_EDITOR
            public void BakeMesh(List<UnityEngine.Object> owned)
            {
                bakedMesh=CreateMesh();
                bakedMesh.name="Baked township surface";
                owned.Add(bakedMesh);
                // Keep legacy decoding for old payloads; new assets need only the mesh.
                vertices=null;colours=null;uv=null;triangles=null;deflatedV1=null;
            }
#endif

#if UNITY_EDITOR
            public void PackRoad()
            {
                if(Packed || vertices.Length==0 || uv.Length!=vertices.Length ||
                    colours.Length!=vertices.Length) return;
                var ids=new Dictionary<(Vector3,Vector2,Color32),int>();
                var remap=new int[vertices.Length];
                int n=0;
                for(int i=0;i<vertices.Length;i++)
                {
                    var key=(vertices[i],uv[i],colours[i]);
                    if(!ids.TryGetValue(key,out int id))
                    {
                        id=n++;
                        ids.Add(key,id);
                        vertices[id]=vertices[i];
                        uv[id]=uv[i];
                        colours[id]=colours[i];
                    }
                    remap[i]=id;
                }
                for(int i=0;i<triangles.Length;i++) triangles[i]=remap[triangles[i]];
                vertexCount=n;
                indexCount=triangles.Length;
                using var buffer=new MemoryStream();
                using(var zip=new DeflateStream(buffer,System.IO.Compression.CompressionLevel.Fastest,true))
                {
                    zip.Write(MemoryMarshal.AsBytes(vertices.AsSpan(0,n)));
                    zip.Write(MemoryMarshal.AsBytes(uv.AsSpan(0,n)));
                    zip.Write(MemoryMarshal.AsBytes(colours.AsSpan(0,n)));
                    zip.Write(MemoryMarshal.AsBytes(triangles.AsSpan()));
                }
                deflatedV1=buffer.ToArray();
                vertices=null;
                uv=null;
                colours=null;
                triangles=null;
            }
#endif
            // Called on a local copy so the resident asset stays compressed.
            public void UnpackRoad()
            {
                if(!Packed) return;
                using var buffer=new MemoryStream(deflatedV1,false);
                using var zip=new DeflateStream(buffer,CompressionMode.Decompress);
                vertices=Read<Vector3>(zip,vertexCount);
                uv=Read<Vector2>(zip,vertexCount);
                colours=Read<Color32>(zip,vertexCount);
                triangles=Read<int>(zip,indexCount);
                deflatedV1=null;
            }

            static T[] Read<T>(Stream stream,int count) where T:unmanaged
            {
                var result=new T[count];
                var bytes=MemoryMarshal.AsBytes(result.AsSpan());
                while(!bytes.IsEmpty)
                {
                    int read=stream.Read(bytes);
                    if(read==0) throw new InvalidDataException("Truncated Township road mesh");
                    bytes=bytes.Slice(read);
                }
                return result;
            }
        }
        [Serializable] public struct Decal
        {
            public Vector2 point,forward,size;
            public float opacity;
        }
        [Serializable] public class Marks
        {
            public Color tint;
            public Texture2D texture;
            public int order;
            public List<Decal> records=new List<Decal>();
            public Mesh bakedMesh;
        }
        [Serializable] public struct Plants
        {
            public Texture2D texture;
            public Color tint;
            public Vector2 range;
            public float zoom,z;
            public bool upright,floating;
            public TownshipPlants.Plant[] records;
        }
        [Serializable] public sealed class StaticPart
        {
            public MeshRenderer source;
            public Mesh mesh;
            public Material[] materials;
            public Matrix4x4 relative;
        }
        [Serializable] public sealed class StaticPrototype
        {
            public GameObject prefab;
            public StaticPart[] parts;
        }
        public List<StaticPrototype> instancedTrees=new List<StaticPrototype>();
        public List<StaticPrototype> instancedOutdoor=new List<StaticPrototype>();
#if UNITY_EDITOR
        public void BakeStaticPrototypes()
        {
            var seen=new HashSet<GameObject>();
            foreach(var tree in trees)
                if(tree!=null&&tree.prefab&&seen.Add(tree.prefab)){
                    var prototype=Describe(tree.prefab,true);
                    if(prototype!=null)instancedTrees.Add(prototype);
                }
            seen.Clear();
            foreach(var row in rows)if(row.outdoorProps!=null)foreach(var prop in row.outdoorProps)
                if(prop.prefab&&seen.Add(prop.prefab)){
                    var prototype=Describe(prop.prefab,false);
                    if(prototype!=null)instancedOutdoor.Add(prototype);
                }
        }
        static StaticPrototype Describe(GameObject prefab,bool tree)
        {
            if(!prefab.activeSelf)return null;
            var parts=new List<StaticPart>();
            foreach(var c in prefab.GetComponentsInChildren<Component>(true)){
                if(c is Transform t){
                    // Native/auto-generated LOD selection stays on Unity's
                    // original GameObject path; never approximate authored LOD.
                    if(tree&&t.name.IndexOf("LOD",StringComparison.OrdinalIgnoreCase)>=0)return null;
                    continue;
                }
                if(c is MeshFilter)continue;
                // Tree physics are disabled by the existing visual loader.
                // Outdoor props with any independent component stay as objects.
                if(tree&&(c is Collider||c is Rigidbody))continue;
                if(!(c is MeshRenderer r)||!r.enabled||r.forceRenderingOff||r.HasPropertyBlock()||
                    r.isPartOfStaticBatch||r.probeAnchor||r.additionalVertexStreams||r.sortingOrder!=0||r.sortingLayerID!=0||
                    r.lightProbeUsage==UnityEngine.Rendering.LightProbeUsage.UseProxyVolume||
                    r.lightProbeUsage==UnityEngine.Rendering.LightProbeUsage.CustomProvided)return null;
                for(var node=r.transform;node;node=node.parent){if(!node.gameObject.activeSelf)return null;if(node==prefab.transform)break;}
                var filter=r.GetComponent<MeshFilter>();var mesh=filter?filter.sharedMesh:null;
                var materials=r.sharedMaterials;
                if(!mesh||mesh.subMeshCount!=materials.Length)return null;
                foreach(var m in materials)
                    if(!m||m.shader.name!="Aftermath/Stylise/World"||m.renderQueue>2500||
                        m.GetVector("_AMPlotSize").x>0||m.GetFloat("_AMCutawayKind")!=0||m.GetFloat("_AMTreeHide")!=0)return null;
                var relative=prefab.transform.worldToLocalMatrix*r.localToWorldMatrix;
                if(relative.determinant<=0)return null;
                parts.Add(new StaticPart{source=r,mesh=mesh,materials=materials,relative=relative});
            }
            return parts.Count==0?null:new StaticPrototype{prefab=prefab,parts=parts.ToArray()};
        }
#endif
        public Vector2 origin,treeRange;
        public float treeZoom,wind,lampHeight,intensity;
        public Shader groundShader,plantShader,litShader;
        public UrbanSurfaceLibrary plotSurfaces;
        public List<Row> rows=new List<Row>();
        public List<Surface> surfaces=new List<Surface>();
        public List<Marks> marks=new List<Marks>();
        public List<Plants> plants=new List<Plants>();
        public List<UrbanTreePlacement> trees=new List<UrbanTreePlacement>();
        public List<Lamp> lamps=new List<Lamp>();

        public static Surface MarkSurface(Marks group)
        {
            if(group.bakedMesh)return new Surface{position=Vector3.forward*WorldPlane.GroundOverlayLocalZ(group.order),
                rotation=Quaternion.identity,texture=group.texture,order=group.order,bakedMesh=group.bakedMesh};
            int n=group.records.Count;
            var s=new Surface{position=Vector3.forward*WorldPlane.GroundOverlayLocalZ(group.order),
                rotation=Quaternion.identity,texture=group.texture,order=group.order,vertices=new Vector3[n*4],
                uv=new Vector2[n*4],colours=new Color32[n*4],triangles=new int[n*6]};
            for(int j=0;j<n;j++)
            {
                var d=group.records[j];
                int i=j*4,k=j*6;
                var a=new Vector2(d.forward.y,-d.forward.x)*(d.size.x*.5f);
                var b=d.forward*(d.size.y*.5f);
                s.vertices[i]=d.point-a-b; s.vertices[i+1]=d.point+a-b;
                s.vertices[i+2]=d.point+a+b; s.vertices[i+3]=d.point-a+b;
                s.uv[i]=Vector2.zero; s.uv[i+1]=Vector2.right; s.uv[i+2]=Vector2.one; s.uv[i+3]=Vector2.up;
                Color c=group.tint; c.a*=d.opacity;
                for(int m=0;m<4;m++) s.colours[i+m]=c;
                s.triangles[k]=i; s.triangles[k+1]=i+2; s.triangles[k+2]=i+1;
                s.triangles[k+3]=i; s.triangles[k+4]=i+3; s.triangles[k+5]=i+2;
            }
            return s;
        }

        public void AddMark(Texture2D texture,int order,Vector2 point,Vector2 forward,Vector2 size,float opacity,Color? tint=null)
        {
            Marks group=null;
            foreach(var g in marks) if(g.texture==texture && g.order==order){ group=g; break; }
            if(group==null){ group=new Marks{texture=texture,order=order,tint=tint??Color.white}; marks.Add(group); }
            group.records.Add(new Decal{point=point,forward=forward,size=size,opacity=opacity});
        }
    }
}
