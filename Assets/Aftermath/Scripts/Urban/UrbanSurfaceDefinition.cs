using UnityEngine;
namespace Aftermath.Prototype
{
    [CreateAssetMenu(menuName="Aftermath/Urban/Surface Definition",fileName="SurfaceDefinition")]
    public sealed class UrbanSurfaceDefinition : ScriptableObject
    {
        public Texture2D texture;
        public bool allowVegetation;
        [HideInInspector] public bool vegetationConfigured;
        [Tooltip("Optional equally weighted alternate square textures for grass / plot tiles. Ignored for road meshes.")]
        public Texture2D[] tileVariants;
        [Tooltip("Multiplier applied to artwork. Leave white for original colours.")]
        public Color tint=Color.white;
        public Color placeholder=new Color(.36f,.47f,.29f);
        [Min(.05f),Tooltip("Width and height in world units of one repeated road mesh texture. Tiles always occupy one world unit.")]
        public float repeatWorldUnits=1f;
    }
}
