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
        [Serializable] public struct Row
        {
            public Vector2 origin,right;
            public float garden,rearLink;
            // Depth change per metre along the frontage, measured from the deeper end.
            public Vector2 rearFit,linkDirection;
            public Vector2[] sharedRear;
            public TownshipPayload.SideJoin[] sideJoins;
            public int gap,phase;
            public bool pair,firstMirrored;
            public BuildingTemplate[] members;
        }
        [Serializable] public struct Lamp
        {
            public Vector2 point,inward;
            public GameObject prefab;
        }
        [Serializable] public struct Surface
        {
            public Vector3 position;
            public Quaternion rotation;
            public Texture texture;
            public int order;
            public bool paved;
            public Vector3[] vertices;
            public Vector2[] uv;
            public Color32[] colours;
            public int[] triangles;
            [SerializeField] byte[] deflatedV1;
            [SerializeField] int vertexCount,indexCount;
            bool Packed=>deflatedV1!=null && deflatedV1.Length>0;
            public int VertexCount=>Packed?vertexCount:vertices.Length;
            public int IndexCount=>Packed?indexCount:triangles.Length;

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
        }
        [Serializable] public struct Plants
        {
            public Texture2D texture;
            public Color tint;
            public Vector2 range;
            public float zoom,z;
            public bool upright;
            public TownshipPlants.Plant[] records;
        }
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

        public void AddMark(Texture2D texture,int order,Vector2 point,Vector2 forward,Vector2 size,float opacity,Color? tint=null)
        {
            Marks group=null;
            foreach(var g in marks) if(g.texture==texture && g.order==order){ group=g; break; }
            if(group==null){ group=new Marks{texture=texture,order=order,tint=tint??Color.white}; marks.Add(group); }
            group.records.Add(new Decal{point=point,forward=forward,size=size,opacity=opacity});
        }
    }
}
