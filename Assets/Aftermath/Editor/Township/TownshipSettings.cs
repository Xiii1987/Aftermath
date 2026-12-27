using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Aftermath.Prototype.Editor
{
    public sealed class TownshipSettings : ScriptableObject
    {
        internal static void RiverPlants(UrbanDecorationLibrary cfg)
        {
            if(!cfg || cfg.riversInitialised)return;
            void Populate(UrbanDecorationLibrary.Category cat,string[] names)
            {
                if(cat.textures!=null && cat.textures.Length>0)return;
                cat.textures=System.Array.ConvertAll(names,name=>AssetDatabase.LoadAssetAtPath<Texture2D>(
                    "Assets/Aftermath/RiverPlants/"+name+".png"));
            }
            Populate(cfg.riverbank,new[]{"Common Reeds","Bulrushes","Soft Rushes","Sedges","Yellow Flag Iris","Marsh Marigolds","Water Mint"});
            Populate(cfg.water,new[]{"White Water Lilies","Duckweed","Water Crowfoot"});
            cfg.riversInitialised=true;
            EditorUtility.SetDirty(cfg);
        }

        public bool capturePlotDiagnostics=true;
        public string boundarySettings; // Per-town editable Lab configuration.
        public TownshipStream.Episode episode=new TownshipStream.Episode();
        public TownshipPlan.Rules rules;
        public TownshipBake.Options options;
        public TownshipPlan mockup;
        public TownshipBake bake;
        public int selected=119, radius=4;
        public float shade=.72f;
        public TerrainData terrain;
        public int stage, completed, start=-1;
        public string[] paths=new string[5];
        public long[] sizes=new long[5];
        public int[] totals=new int[5];
        [System.Serializable] public struct ChunkRecord
        {
            public string inputs;
            public int items;
            public long bytes;
        }
        [HideInInspector] public ChunkRecord[] records;

        // Only artwork and Workshop assets are shared. Editable library records
        // belong to the settings file or to an individual immutable bake.
        internal static UrbanSurfaceLibrary CopyLibrary(UrbanSurfaceLibrary original,ScriptableObject owner)
        {
            bool persist=EditorUtility.IsPersistent(owner);
            var lib=original?Instantiate(original):CreateInstance<UrbanSurfaceLibrary>();
            lib.name="Township surfaces";
            if(persist) AssetDatabase.AddObjectToAsset(lib,owner);
            var copies=new Dictionary<UrbanSurfaceDefinition,UrbanSurfaceDefinition>();
            UrbanSurfaceDefinition Copy(UrbanSurfaceDefinition item,string name=null)
            {
                if (item && copies.TryGetValue(item,out var cached)) return cached;
                if (!item && name==null) return null;
                var copy=item?Instantiate(item):CreateInstance<UrbanSurfaceDefinition>();
                copy.name=item?item.name:name;
                if (item) copies.Add(item,copy);
                if(persist) AssetDatabase.AddObjectToAsset(copy,owner);
                return copy;
            }
            lib.grass=Copy(lib.grass,"Grass");
            lib.pavement=Copy(lib.pavement,"Paving");
            lib.concrete=Copy(lib.concrete,"Concrete");
            lib.asphalt=Copy(lib.asphalt,"Asphalt");
            lib.soil=Copy(lib.soil,"Soil");
            lib.kerb=Copy(lib.kerb,"Kerb");
            if (lib.additionalSurfaces!=null)
                for(int i=0;i<lib.additionalSurfaces.Length;i++) lib.additionalSurfaces[i]=Copy(lib.additionalSurfaces[i]);
            if (lib.plotMappings!=null)
                foreach(var link in lib.plotMappings) if (link!=null) link.surface=Copy(link.surface);
            lib.decorations=lib.decorations?Instantiate(lib.decorations):CreateInstance<UrbanDecorationLibrary>();
            lib.decorations.name="Township vegetation";
            if(persist) AssetDatabase.AddObjectToAsset(lib.decorations,owner);
            lib.EnsureRoadDecals();
            EditorUtility.SetDirty(lib);
            return lib;
        }
    }
}
