using System;
using UnityEngine;

namespace Aftermath.BuildingWorkshop.Editor
{
    internal enum LabSource { Brick, Concrete, Wood, Metal, Plastic, Render, Roofing, Imported }
    internal enum SurfaceClass { Generic, Masonry, Wood, Metal, Plastic }
    internal enum LabMap { Albedo, Normal, Height, Surface, Alpha, Metallic, Smoothness, Occlusion, Emission }
    internal enum Wear { Dirt, Dust, Damp, Moss, Scratch, Scuff, Crack, Peel, Rust, Fade, Variation }

    [Serializable] internal class WearLayer
    {
        public Wear effect;
        [Range(0,1)] public float amount=.3f, intensity=.65f, distribution=.5f;
        [Range(1,100)] public int scale=8;
        public int variation;
        public Color colour=new Color(.23f,.18f,.14f);
    }

    internal sealed class MaterialLabRecipe : ScriptableObject
    {
        public LabSource source;
        public SurfaceClass classification;
        public WorkshopBrickLab.Recipe brick=new WorkshopBrickLab.Recipe{normalStrength=1};
        public Texture2D albedo, heightMap, normalMap, surfaceMap, mask, islands;
        public bool preserveAlpha=true, clipAlpha, invertHeight, flipY, normal=true, packed=true, saveHeight;
        public int width=256,height=640,style;
        public Color pigment=Color.gray,paint=Color.white,tint=Color.white,emission=Color.black;
        public bool emissionEnabled;
        public float emissionIntensity=1;
        public bool painted,horizontal,rivets;
        public int columns=6,rows=8,frequency=48;
        public float grain=.45f,density=.5f,gap=.035f,knots=.4f,distortion=.5f,pits=.3f;
        public float brightness,contrast=1,saturation=1,hue,metallic,depth=0,fine=1,blend=0,ao=.5f;
        public int smoothing,radius=0;
        public System.Collections.Generic.List<WearLayer> layers=new System.Collections.Generic.List<WearLayer>();
        public Material output;
        public string folder;
        public int Seed=>brick.seed;
        public bool Imported=>source==LabSource.Imported;
        public void Defaults(SurfaceClass kind){
            classification=kind;
            metallic=kind==SurfaceClass.Metal?.85f:0;
            brick.smoothness=kind==SurfaceClass.Metal?.58f:kind==SurfaceClass.Plastic?.65f:.21f;
        }
    }
}
