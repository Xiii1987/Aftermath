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
        Texture2D field, surfaces, lamps;
        UrbanChunk layout;
        Color32[] pixels;
        StreetModels models;
        (float,float,float,float,float,GameObject) previous;

        internal void Bind(AftermathGame game, StreetLighting settings, bool cones)
        {
            Shader.SetGlobalFloat("_AM_ShadowReady",0);
            if(!game || (Application.isPlaying && game.CurrentTown!=null && game.CurrentTown.Geometry==null)
                || !game.bakedChunk || !game.editorPreview)
            {
                if(layout!=null) Release();
                source=null;
                return;
            }
            if(source != game.bakedChunk || preview != game.editorPreview || !grid)
            {
                Release();
                source = game.bakedChunk;
                preview = game.editorPreview;
                grid = preview.transform.Find("Urban Grid ("+UrbanChunk.Size+" x "+UrbanChunk.Size+")");
                if(!grid) return;
                try
                {
                    using (UrbanGenerationProfile.Measure("Illumination footprint and exposure"))
                    {
                        layout = Application.isPlaying && game.CurrentTown!=null ? game.CurrentTown.Geometry : source.Restore();
                        pixels = BuildPixels(layout,grid);
                        field = Build(pixels,"Height and owner");
                        surfaces = Build(TownLighting.BakeSurfaces(layout,pixels),"Enclosure and openings");
                    }
                }
                catch(Exception ex) { Release(); Debug.LogException(ex,game); }
            }
            if(!field || !grid.gameObject.activeInHierarchy) return;
            var key=(settings.radius,settings.height,settings.mainSpacing,settings.minorSpacing,settings.prefabHeight,settings.prefab);
            if(settings.enabled && (models==null || !previous.Equals(key)))
            {
                using (UrbanGenerationProfile.Measure("Illumination street lights"))
                {
                    ReleaseLamps();
                    var sources=TownLighting.Place(layout,game.urbanProfile,settings);
                    lamps=Build(TownLighting.BakeLights(pixels,sources),"Artificial light");
                    models=new StreetModels(grid,sources,settings);
                    previous=key;
                }
            }
            models?.Show(settings.enabled,cones);
            Shader.SetGlobalTexture("_AM_Lights",settings.enabled && lamps ? lamps : Texture2D.blackTexture);
            Shader.SetGlobalTexture("_AM_Surfaces",surfaces);
            Shader.SetGlobalTexture("_AM_ShadowField",field);
            Shader.SetGlobalMatrix("_AM_ShadowWorldToGrid",grid.worldToLocalMatrix);
            Shader.SetGlobalFloat("_AM_ShadowGridSize",UrbanChunk.Size);
            Shader.SetGlobalFloat("_AM_ShadowReady",1);
        }

        // Distance transform with diagonal neighbours (chamfer approximation).
        // R = height, G = distance to occupied footprint, BA = 16-bit owner (zero outside).
        public static Color32[] BuildPixels(UrbanChunk chunk,Transform visualGrid=null)
        {
            int n = UrbanChunk.Size;
            var pixels = new Color32[UrbanChunk.Count];
            var distance = new float[pixels.Length];
            var heights = new float[chunk.plots.Count];
            for(int i=0;i<heights.Length;i++)
            {
                var t=chunk.plots[i].template;
                var data=t && t.visualPrefab ? t.visualPrefab.GetComponent<Aftermath.BuildingWorkshop.WorkshopBuilding>() : null;
                int levels=data && data.storeys!=null ? Mathf.Max(1,data.storeys.Length) : 1;
                heights[i]=t ? Mathf.Clamp(t.visualWallHeight*levels,.5f,MaxHeight) : 2.5f;
            }
            for(int i=0;i<pixels.Length;i++)
            {
                int id = chunk.buildingIds[i];
                bool occupied = ((id>=0 && chunk.floor[i]) || chunk.roof[i]) ||
                    chunk.wall[i]!=UrbanWall.None || chunk.wallPieces[i]!=null;
                int plot = chunk.plotIds[i];
                int owner = occupied ? (plot>=0 ? plot+1 : id>=0 ? id+1 : 65535) : 0;
                float height = !occupied ? 0 : plot>=0 && plot<heights.Length ? heights[plot] : 2.5f;
                // Small plot features contribute contact without casting a storey-high shadow.
                distance[i] = occupied || chunk.propPieces[i] ? 0 : MaxDistance+2;
                pixels[i] = new Color32((byte)Mathf.RoundToInt(height/MaxHeight*255),0,(byte)(owner&255),(byte)(owner>>8));
            }
            // Tree silhouettes cast an approximate height-field shadow without
            // real-time shadow casters. The trunk alone participates in navigation.
            void TreeCell(Vector2Int cell,float height){
                if(!UrbanChunk.In(cell))return;
                int i=UrbanChunk.I(cell);
                var old=pixels[i];
                if(old.r!=0)return;
                pixels[i]=new Color32((byte)Mathf.RoundToInt(Mathf.Clamp01(height/MaxHeight)*255),0,254,255);
                distance[i]=0;
            }
            foreach(var tree in chunk.trees)if(tree!=null)TreeCell(tree.cell,tree.height);
            if(visualGrid){
                var modelsRoot=visualGrid.Find("3D buildings");
                if(modelsRoot)foreach(Transform building in modelsRoot)
                    foreach(Transform prop in building){
                        if(prop.name=="Upper storeys and roofs")continue;
                        float height=0;
                        foreach(var renderer in prop.GetComponentsInChildren<Renderer>(true)){
                            bool canopy=false;
                            for(var t=renderer.transform;t&&t!=building;t=t.parent)
                                if(t.name.IndexOf("canopy",StringComparison.OrdinalIgnoreCase)>=0){canopy=true;break;}
                            if(canopy)height=Mathf.Max(height,renderer.bounds.max.y-prop.position.y);
                        }
                        if(height>0)TreeCell(Town.Cell(WorldPlane.ToLogical(prop.position)),height);
                    }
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

        static Texture2D Build(Color32[] pixels,string label)
        {
            var texture = new Texture2D(UrbanChunk.Size,UrbanChunk.Size,TextureFormat.RGBA32,false,true)
            {
                name = "Aftermath "+label,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            texture.SetPixels32(pixels);
            texture.Apply(false,true);
            return texture;
        }

        internal static void Destroy(UnityEngine.Object obj)
        {
            if(!obj) return;
            if(Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
        }
        void ReleaseLamps()
        {
            models?.Dispose();
            models=null;
            Destroy(lamps);
            lamps=null;
        }
        void Release()
        {
            ReleaseLamps();
            Destroy(field);
            Destroy(surfaces);
            surfaces=field=null;
            layout=null;
            pixels=null;
        }
        public void Dispose()
        {
            Shader.SetGlobalFloat("_AM_ShadowReady",0);
            foreach(var key in new[]{"_AM_ShadowField","_AM_Surfaces","_AM_Lights"})
                Shader.SetGlobalTexture(key,Texture2D.blackTexture);
            Release();
        }
    }
}
