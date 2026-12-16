using System;
using UnityEngine;
using Aftermath.Prototype;

namespace Aftermath.Stylise
{
    // A transient one-texel-per-metre height/contact field reconstructed from the
    // existing baked layout once. Never changes generation, saves or simulation RNG.
    public sealed class StyliseShadowField : IDisposable
    {
        const float MaxHeight = 16f;
        const float MaxDistance = 4f;
        UrbanBakedChunk source;
        Transform grid;
        GameObject preview;
        Texture2D field;

        internal void Bind(AftermathGame game)
        {
            Shader.SetGlobalFloat("_AM_ShadowReady",0);
            if(!game || !game.bakedChunk || !game.editorPreview) return;
            if(source != game.bakedChunk || preview != game.editorPreview || !grid)
            {
                Release();
                source = game.bakedChunk;
                preview = game.editorPreview;
                grid = preview.transform.Find("Urban Grid ("+UrbanChunk.Size+" x "+UrbanChunk.Size+")");
                if(!grid) return;
                try { field = Build(source.Restore()); }
                catch(Exception ex) { Debug.LogWarning("Stylise shadow field unavailable: "+ex.Message,game); }
            }
            if(!field || !grid.gameObject.activeInHierarchy) return;
            Shader.SetGlobalTexture("_AM_ShadowField",field);
            Shader.SetGlobalMatrix("_AM_ShadowWorldToGrid",grid.worldToLocalMatrix);
            Shader.SetGlobalFloat("_AM_ShadowGridSize",UrbanChunk.Size);
            Shader.SetGlobalFloat("_AM_ShadowReady",1);
        }

        // Distance transform with diagonal neighbours (chamfer approximation).
        // R = height, G = distance to occupied footprint, B = unused.
        public static Color32[] BuildPixels(UrbanChunk chunk)
        {
            int n = UrbanChunk.Size;
            var pixels = new Color32[UrbanChunk.Count];
            var distance = new float[pixels.Length];
            for(int i=0;i<pixels.Length;i++)
            {
                int id = chunk.buildingIds[i];
                bool occupied = ((id>=0 && chunk.floor[i]) || chunk.roof[i]) ||
                    chunk.wall[i]!=UrbanWall.None || chunk.wallPieces[i]!=null;
                float height = 0;
                if(occupied)
                {
                    int plotId = chunk.plotIds[i];
                    var template = plotId>=0 && plotId<chunk.plots.Count ? chunk.plots[plotId].template : null;
                    height = template!=null ? Mathf.Clamp(template.visualWallHeight,.5f,MaxHeight) : 2.5f;
                }
                distance[i] = occupied ? 0 : MaxDistance+2;
                pixels[i] = new Color32((byte)Mathf.RoundToInt(height/MaxHeight*255),0,0,255);
            }
            const float diagonal = 1.41421356f;
            for(int y=0;y<n;y++) for(int x=0;x<n;x++)
            {
                int i=y*n+x;
                if(x>0) distance[i]=Mathf.Min(distance[i],distance[i-1]+1);
                if(y>0)
                {
                    distance[i]=Mathf.Min(distance[i],distance[i-n]+1);
                    if(x>0) distance[i]=Mathf.Min(distance[i],distance[i-n-1]+diagonal);
                    if(x<n-1) distance[i]=Mathf.Min(distance[i],distance[i-n+1]+diagonal);
                }
            }
            for(int y=n-1;y>=0;y--) for(int x=n-1;x>=0;x--)
            {
                int i=y*n+x;
                if(x<n-1) distance[i]=Mathf.Min(distance[i],distance[i+1]+1);
                if(y<n-1)
                {
                    distance[i]=Mathf.Min(distance[i],distance[i+n]+1);
                    if(x>0) distance[i]=Mathf.Min(distance[i],distance[i+n-1]+diagonal);
                    if(x<n-1) distance[i]=Mathf.Min(distance[i],distance[i+n+1]+diagonal);
                }
                pixels[i].g = (byte)Mathf.RoundToInt(Mathf.Clamp01(distance[i]/MaxDistance)*255);
            }
            return pixels;
        }

        static Texture2D Build(UrbanChunk chunk)
        {
            var pixels = BuildPixels(chunk);
            var texture = new Texture2D(UrbanChunk.Size,UrbanChunk.Size,TextureFormat.RGBA32,false,true)
            {
                name = "Aftermath transient shadow height field",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            texture.SetPixels32(pixels);
            texture.Apply(false,true);
            return texture;
        }

        void Release()
        {
            if(field)
            {
                if(Application.isPlaying) UnityEngine.Object.Destroy(field);
                else UnityEngine.Object.DestroyImmediate(field);
            }
            field = null;
        }
        public void Dispose()
        {
            Shader.SetGlobalFloat("_AM_ShadowReady",0);
            Shader.SetGlobalTexture("_AM_ShadowField",Texture2D.blackTexture);
            Release();
        }
    }
}
