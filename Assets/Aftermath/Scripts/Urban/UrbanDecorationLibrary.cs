using System;
using UnityEngine;

namespace Aftermath.Prototype
{
    [CreateAssetMenu(menuName="Aftermath/Urban/Ground Decoration Library",fileName="GroundDecorations")]
    public sealed class UrbanDecorationLibrary : ScriptableObject
    {
        [Serializable] public sealed class Variant {
            public Texture2D texture;
            [Min(0)] public float weight=1;
            [Min(.05f)] public float sizeMultiplier=1;
        }
        [Serializable] public sealed class Category
        {
            public bool enabled=true;
            public Texture2D[] textures=new Texture2D[0];
            public Variant[] variants=new Variant[0];
            [Range(0,1),Tooltip("Chance per eligible one-metre tile before clustering and clearance checks.")] public float density=.1f;
            [Min(.05f),Tooltip("Width of the artwork in world units before random scale. Height follows image aspect.")] public float width=.6f;
            [Min(.1f)] public float minScale=.8f,maxScale=1.2f;
            [Range(0,1)] public float edgeBias=.25f;
            public bool randomRotation;
            public Color tint=Color.white;
            public static Category Default(float density,float width,float edge,bool rotate=false)=>new Category{density=density,width=width,edgeBias=edge,randomRotation=rotate};
        }
        public bool enableDecorations=true;
        [Header("Dense vegetation")]
        public bool denseGrass=true;
        [Range(0,1.8f),Tooltip("Scatter width in tiles. 1 covers the entire tile; above 1 allows candidates to cross tile boundaries, subject to footprint validation.")] public float grassScatterSpread=1.4f;
        [Range(1,12)] public int grassAttempts=6;
        [Range(0,1)] public float grassCoverageFloor=.55f;
        [Range(0,1)] public float grassOverlap=1f;
        [Range(0,1)] public float grassClusterStrength=.8f;
        [Tooltip("Off by default: wild decorations stay outside authored plots. Enable to add a separate garden-only overlay below building floors.")]
        public bool decorateGardenGrass=false;
        [Range(0,1)] public float clustering=.65f;
        [Min(.05f)] public float clusterSize=5f;
        [Range(0,.5f)] public float plantClearance=.06f;
        public Category dirtPatches=Category.Default(.065f,1.05f,.6f,true);
        public Category largeBushes=Category.Default(.025f,1.45f,.45f);
        public Category smallBushes=Category.Default(.055f,.8f,.55f);
        public Category longGrass=Category.Default(.13f,.65f,.6f);
        public Category shortGrass=Category.Default(.20f,.43f,.2f);
        public Category weeds=Category.Default(.09f,.45f,.7f);
        [Header("Rivers")]
        [Range(.5f,10)] public float riverbankWidth=3;
        public Category riverbank=Category.Default(.52f,.95f,.45f);
        public Category water=Category.Default(.26f,1.05f,.85f,true);
        [HideInInspector] public bool riversInitialised;
        [Header("Green Zone trees")]
        public bool enableTrees=true;
        [Range(0,.025f),Tooltip("Chance per eligible square metre. Default is roughly one tree per 200 m² before spacing checks.")]
        public float treeDensity=.005f;
        [Min(1)] public float treeSpacing=8;
        [Min(0)] public int treeClearance=2;
        [Min(.1f)] public float treeMinScale=.85f,treeMaxScale=1.15f;
        public TreeVariant[] trees=new TreeVariant[0];
        [Serializable] public sealed class TreeVariant {
            public GameObject prefab;
            [Min(0)] public float weight=1;
            [Min(.1f)] public float height=8;
        }
        [Header("Material transitions")]
        public bool enableTransitions=true;
        [Tooltip("Also blend grass inside plots against paths, yards and buildings. Does not place wild vegetation there.")]
        public bool blendGardenEdges=true;
        [Range(.1f,1.5f)] public float edgeWidth=.48f;
        [Range(0,1)] public float edgeRoughness=.7f;
        [Range(0,1)] public float edgeOpacity=.85f;
        [Min(.05f)] public float dirtRepeat=1.3f;
        [Tooltip("Multiplies the soil texture; if no soil texture is assigned, the soil placeholder colour is used.")]
        public Color edgeTint=Color.white;
    }
}
