using System;
using static Aftermath.Prototype.TownshipPlan;
using System.Collections.Generic;
using UnityEngine;
using Aftermath.Buildings;

namespace Aftermath.Prototype.Editor
{
    // Editor construction manifest. Assets from the Workshop are references only.
    public sealed class TownshipBake : ScriptableObject
    {
        [Serializable] public sealed class Options
        {
            public UrbanSurfaceLibrary surfaces;
            [HideInInspector] public Material bridgeDeck,bridgePavement; // Retain V1 asset references.
            [InspectorName("Bridge Wall Material")] public Material bridgeParapet;
            public UrbanTilePalette palette;
            public BuildingTemplate[] catalogue=Array.Empty<BuildingTemplate>();
            [Serializable] public class Weight
            {
                public BuildingTemplate template;
                public int amount, maximum;
            }
            public List<Weight> weights=new List<Weight>();
            public int WeightOf(BuildingTemplate t)
            {
                var local=weights?.Find(w=>w.template==t);
                return local==null?t.placementWeight:local.amount;
            }
            public int depth=40, fill=100, terraceChance=80;
            public float tolerance=1.8f, setback=.6f;
            public bool vegetation=true, trees=true, lights=true, decals=true;
            public bool useTreeCatalogue;
            [Range(0,8)] public float overallTreeDensity=1;
            [Range(0,1)] public float greenZoneDensity=.0015f;
            [Range(0,.25f)] public float greenbeltDensity=.0015f;
            [Range(0,1)] public float treeClustering;
            [Range(6,100)] public float groveSize=30;
            public GameObject lamp;
            public Material lampEmission;
            [Serializable] public class Fixture { public GameObject prefab; public Material emissiveMaterial; public int weight=1; }
            public List<Fixture> fixtures=new List<Fixture>();
            public Vector2[] ranges={Vector2.zero,new Vector2(400,500),new Vector2(250,350),
                new Vector2(100,150),new Vector2(60,100),new Vector2(70,100),new Vector2(650,800)};
            public float[] zoomLimits={0,240,145,85,60,70,500};
            public float wind=.08f;
            public Vector4 spacing=new Vector4(28,32,36,42);
            public float lampHeight=6, intensity=2;
        }

        [Serializable] public sealed class Row
        {
            public int owner, route, count, gap, width, depth;
            public bool pair, firstMirrored;
            public Vector2 origin,right;
            public float garden,rearLink;
            // Depth change per metre along the frontage, measured from the deeper end.
            public Vector2 rearFit,linkDirection;
            public Vector2[] sharedRear;
            public TownshipPayload.SideJoin[] sideJoins;
            public TownshipPayload.GardenProp[] outdoorProps;
            public TownshipPayload.Garden[] gardens;
            // Include resolved strips in every intersected chunk's ground and exclusion passes.
            public float GardenPadding {
                get {
                    float pad=11;
                    if(gardens!=null)foreach(var g in gardens)foreach(var p in g.outline)
                        pad=Mathf.Max(pad,1+Mathf.Max(Mathf.Max(-p.x,p.x-WidthOf(At(g.member))),p.y-depth));
                    return pad;
                }
            }
            public Vector2 Away => new Vector2(-right.y,right.x);
            public float span;
            public float[] apron;
            public BuildingTemplate template;
            // Old bakes have a single template and uniform widths.
            public BuildingTemplate[] members;
            public BuildingTemplate At(int index) => members!=null && members.Length>0 ? members[index] : template;
            public static int WidthOf(BuildingTemplate t) => t.frontage==Frontage.East || t.frontage==Frontage.West ? t.height : t.width;
            public static int DepthOf(BuildingTemplate t) => t.frontage==Frontage.East || t.frontage==Frontage.West ? t.width : t.height;
        }

        [Serializable] public struct Lamp { public Vector2 point, inward; }
        [Serializable] public sealed class Slice
        {
            public List<int> routes=new List<int>();
            public List<int> rows=new List<int>();
            public List<Lamp> lamps=new List<Lamp>();
            public List<UrbanTreePlacement> trees=new List<UrbanTreePlacement>();
        }

        public TownshipPlan plan;
        public bool authoredGardens;
        public int partyFenceVersion;
        public string boundarySettings; // Snapshot used for this ownership bake.
        internal TownshipPlanner.LabSettings BoundaryConfig(){
            var cfg=new TownshipPlanner.LabSettings();
            if(!string.IsNullOrEmpty(boundarySettings))JsonUtility.FromJsonOverwrite(boundarySettings,cfg);
            return cfg;
        }
        public Options settings;
        public Row[] rows;
        public TownshipPayload.PlotDiagnostic[] plotDiagnostics;
        public Slice[] slices;
        int Across=>plan.rules.Across;
        public int rejectedTemplates, unfilled, lampCount;
        public Vector2 Origin(int i) => new Vector2(i%Across*ChunkSize,i/Across*ChunkSize);
        public int Owner(Vector2 p) => Mathf.Clamp((int)(p.y/ChunkSize),0,Across-1)*Across+Mathf.Clamp((int)(p.x/ChunkSize),0,Across-1);
    }
}
