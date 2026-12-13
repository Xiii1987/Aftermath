using UnityEngine;
namespace Aftermath.Prototype
{
    [CreateAssetMenu(menuName="Aftermath/Urban/World Profile",fileName="UrbanWorldProfile")]
    public sealed class UrbanWorldProfile : ScriptableObject
    {
        public const int ChunkSize=250;
        [Header("Roads: seam-safe shared boundary connections")]
        [HideInInspector] public bool scaleDefaultsApplied;
        [Tooltip("Automatic uses target centre-to-centre spacing; manual uses the two road counts.")]
        public bool automaticRoadSpacing=true;
        [Range(30,90)] public int horizontalRoadSpacing=42;
        [Range(30,100)] public int verticalRoadSpacing=65;
        [Range(2,7)] public int horizontalRoadCount=6, verticalRoadCount=4;
        [Range(0,40)] public int roadSpacingVariation=15;
        [Range(0,100)] public int culDeSacChance=15;
        [Range(0,2)] public int rearAlleyWidth=2;
        [Range(0,100)] public int terraceRowChance=80;
        [Range(0,8)] public int edgeJitter=0;
        [Range(0,12)] public int roadBend=3;
        [Range(0,100)] public int accessStreetChance=45;
        [Range(0,15)] public float curveSmoothing=10;
        [Range(0,4)] public float junctionRounding=0;
        [Range(.5f,2.5f)] public float roadPavementWidth=1.5f;
        [Tooltip("Actual asphalt width, excluding kerbs and pavement.")][Range(2,6)] public float minorRoadWidth=5;
        [Tooltip("Actual asphalt width, excluding kerbs and pavement.")][Range(3,8)] public float mainRoadWidth=7;
        [Header("Town planning / zoning")]
        [Tooltip("Assign connected road-bounded land blocks before packing Workshop properties.")]
        public bool enableZoning=true;
        [Range(0,100)] public int residentialZoneWeight=55,commercialZoneWeight=15,industrialZoneWeight=20,greenZoneWeight=10;
        [Range(0,100)] public int industrialClustering=85;
        [Range(0,100),Tooltip("Chance per suitable residential block, not per building. At most one corner shop in a block.")] public int residentialCornerShopChance=15;
        [Range(0,100),Tooltip("Share of suitable residential blocks that prefer non-terraced houses.")] public int lowDensityResidentialChance=25;
        [Header("Road frontage plots")]
        [Range(8,40)] public int maximumPlotDepth=40;
        [Range(0,100)] public int plotFillPercent=100;
        [Tooltip("Workshop-published templates take precedence when this library is nonempty.")]
        public bool autoDiscoverDesignerTemplates=true;
        public Aftermath.Buildings.BuildingTemplate[] templates;
        public UrbanBuildingDefinition[] buildings;
        public UrbanTilePalette palette;
        [Header("World artwork (optional; geometry settings above change saved layouts)")]
        public UrbanSurfaceLibrary surfaceLibrary;
        [Header("Future expansion: data only, not streamed into the live simulation")]
        public bool allowAdditionalChunkData=false;
    }
}
