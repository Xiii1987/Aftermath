using System;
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
            public BuildingTemplate[] catalogue=Array.Empty<BuildingTemplate>();
            public int depth=40, fill=100, terraceChance=80;
            public float tolerance=1.8f, setback=.6f;
            public bool vegetation=true, trees=true, lights=true, decals=true;
            public GameObject lamp;
            public Vector4 spacing=new Vector4(28,32,36,42);
            public float lampHeight=6, intensity=2;
        }

        [Serializable] public sealed class Row
        {
            public int owner, route, count, gap, width, depth;
            public bool pair, firstMirrored;
            public Vector2 origin, right;
            public Vector2 Away => new Vector2(-right.y,right.x);
            public float span;
            public float[] apron;
            public BuildingTemplate template;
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
        public Options settings;
        public Row[] rows;
        public Slice[] slices=new Slice[64];
        public int rejectedTemplates, unfilled, lampCount;
        public static Vector2 Origin(int i) => new Vector2(i%8*250,i/8*250);
        public static int Owner(Vector2 p) => Mathf.Clamp((int)(p.y/250),0,7)*8+Mathf.Clamp((int)(p.x/250),0,7);
    }
}
