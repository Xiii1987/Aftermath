using System;
using UnityEngine;
using Aftermath.Buildings;
namespace Aftermath.Prototype
{
    [CreateAssetMenu(menuName="Aftermath/Urban/Surface Library",fileName="UrbanSurfaceLibrary")]
    public sealed class UrbanSurfaceLibrary : ScriptableObject
    {
        public UrbanSurfaceDefinition grass,asphalt,pavement,kerb,concrete,soil;
        public UrbanSurfaceDefinition[] additionalSurfaces;
        // Old libraries retain their original grass-only eligibility until explicitly configured.
        public bool AllowsVegetation(UrbanSurfaceDefinition surface)=>surface!=null&&(surface.vegetationConfigured?surface.allowVegetation:surface==grass);
        public UrbanDecorationLibrary decorations;
        [Header("V1.5 directional kerbs and smooth roads")]
        public Texture2D kerbTop,kerbFace;
        [Min(.1f)] public float kerbRepeatLength=3.6f;
        [Range(0,.3f)] public float kerbFaceWidth=.09f;
        [Range(.15f,.5f)] public float roadMeshSpacing=.25f;
        [Range(.05f,.5f)] public float junctionMarkingGap=.18f;
        [Range(.5f,8)] public float solidApproachLength=3;
        public bool enableRoadDecals=true;
        public UrbanRoadDecalSettings asphaltCracks=new UrbanRoadDecalSettings(.055f,1.3f,.65f),asphaltWorn=new UrbanRoadDecalSettings(.045f,1.1f,.35f),oilStains=new UrbanRoadDecalSettings(.025f,.75f,.5f),pavementCracks=new UrbanRoadDecalSettings(.07f,.8f,.7f),pavementDirt=new UrbanRoadDecalSettings(.12f,.65f,.5f),mossPatches=new UrbanRoadDecalSettings(.07f,.45f,.8f),drainCovers=new UrbanRoadDecalSettings(.025f,.45f,1),manholeCovers=new UrbanRoadDecalSettings(.012f,.65f,1);
        [Tooltip("Generated unlit material supporting URP 2D meshes; leave the default unless intentionally replacing the shader.")] public Material roadMaterial;
        [Serializable] public sealed class PlotMapping { public BuildingPiece piece; public UrbanSurfaceDefinition surface; }
        [Tooltip("Optional explicit mapping from designer ground pieces to base surfaces. Unmapped custom pieces retain their existing placeholder colours.")]
        public PlotMapping[] plotMappings;
        [Header("Road markings: transparent PNG textures; white geometric fallback if empty")]
        public Texture2D centreDash,giveWayDash,giveWayTriangle;
        public Color markingTint=new Color(.90f,.89f,.82f,1f);
        public bool showCentreLines=true,centreLinesOnMinorRoads=false,showGiveWay=true;
        [Tooltip("For equal widths, prefer north-south roads at perpendicular junctions. Otherwise equal-width junctions have no give-way markings.")]
        public bool verticalWinsTies=true;
        [Range(.05f,.4f)] public float kerbWidth=.20f;
        [Range(.05f,.3f)] public float lineWidth=.12f;
        [Range(.4f,3f)] public float centreDashLength=1.8f;
        [Range(.4f,4f)] public float centreDashGap=2f;
        [Range(.25f,1f)] public float giveWayDashLength=.45f;
        [Range(.1f,.7f)] public float giveWayDashGap=.25f;
        [Range(.15f,.7f)] public float giveWayRowGap=.28f;
        [Range(.5f,2f)] public float triangleLength=1.25f;
        [Range(.4f,1.4f)] public float triangleWidth=.85f;
        public bool EnsureRoadDecals(){bool changed=false;
            if(asphaltCracks==null){asphaltCracks=new UrbanRoadDecalSettings(.055f,1.3f,.65f);changed=true;}
            if(asphaltWorn==null){asphaltWorn=new UrbanRoadDecalSettings(.045f,1.1f,.35f);changed=true;}
            if(oilStains==null){oilStains=new UrbanRoadDecalSettings(.025f,.75f,.5f);changed=true;}
            if(pavementCracks==null){pavementCracks=new UrbanRoadDecalSettings(.07f,.8f,.7f);changed=true;}
            if(pavementDirt==null){pavementDirt=new UrbanRoadDecalSettings(.12f,.65f,.5f);changed=true;}
            if(mossPatches==null){mossPatches=new UrbanRoadDecalSettings(.07f,.45f,.8f);changed=true;}
            if(drainCovers==null){drainCovers=new UrbanRoadDecalSettings(.025f,.45f,1);changed=true;}
            if(manholeCovers==null){manholeCovers=new UrbanRoadDecalSettings(.012f,.65f,1);changed=true;}return changed;}
        public UrbanSurfaceDefinition PlotSurface(BuildingPiece piece){
            var mapped=ForPiece(piece);
            if(mapped||!piece)return mapped;
            switch(piece.Label){
                case "Grass":return grass;
                case "Concrete":return concrete;
                case "Paving":return pavement;
                case "Soil":return soil;
                default:return null;
            }
        }
        public bool PlotGrass(UrbanSurfaceDefinition surface)=>surface &&
            (surface==grass||(surface!=pavement&&surface!=concrete&&surface!=soil&&AllowsVegetation(surface)));
        public UrbanSurfaceDefinition ForPiece(BuildingPiece piece)
        {
            if(piece==null)return null;
            if(plotMappings!=null)foreach(var m in plotMappings)if(m!=null&&m.piece==piece)return m.surface;
            return null;
        }
    }
}
