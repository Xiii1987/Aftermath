using System;
using System.Collections.Generic;
using Aftermath.Buildings;
using UnityEngine;

namespace Aftermath.Prototype
{
    // One native binary asset per layer. All reusable art is referenced, never embedded.
    [PreferBinarySerialization]
    public sealed class TownshipPayload : ScriptableObject
    {
        [Serializable] public struct Row
        {
            public Vector2 origin,right;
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
            public Vector3[] vertices;
            public Vector2[] uv;
            public Color32[] colours;
            public int[] triangles;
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
