using System;
using UnityEngine;

namespace Aftermath.Prototype
{
    // Local +Y maps to world +Z. Cell indices run west to east, then south to north.
    public sealed class TownshipPlan : ScriptableObject
    {
        public const int DefaultAcross=16, Cells=25, Metres=5;
        public const int ChunkSize=Cells*Metres;
        public static RectInt Window(int centre,int radius,int Across)
        {
            int x=centre%Across,y=centre/Across;
            int left=Mathf.Max(0,x-radius),bottom=Mathf.Max(0,y-radius);
            return new RectInt(left,bottom,Mathf.Min(Across,x+radius+1)-left,Mathf.Min(Across,y+radius+1)-bottom);
        }
        public enum Use : byte { Green, Arterial, Secondary, Local, Housing, Shops, Industry, Link }

        [Serializable] public sealed class EstateOptions
        {
            public int tileMains=1,tileCount=9,tileSpacing=345,tileReach=420,tileAngleMin=58,tileAngleMax=116;
            public int tileDensity=86,tileConnect=75,tileMin=200,tileMax=320,tileTilt=16,tileSetback=1,tileSeparation=5;
            public int tileLength=111,tileArms=7,tileDepth=2,tileHeads=12,tileMix=58,tileFrontage=83,tileBelt=26,tileTrees=82;
            public float tileMainCurve=1,tileYellowCurve=1,tileBlueCurve=1,tileBankClearance=2;
            public int tileResidentialDensity=100,tileShopDensity=100,tileIndustryDensity=100;
            public int tileShopFrontage=240,tileIndustryFrontage=160,tileIndustrySites=2,tileShopRadius=115,tileIndustryRadius=145;
            // V3 targets are per accepted parent (except tileMains, which is town-wide).
            // Keep V2 fields above for existing serialized towns and Experimental comparison.
            public int branchSettingsVersion;
            public int secondaryBranches=6,estateSpineBranches=6,streetBranches=7;
            public int secondarySeparation=120,extraBranchChance=75,cornerTurnChance=65;
            public int blueSpineSeparation=120;
            public void EnsureBranchGrowthSettings(){
                if(branchSettingsVersion==0){
                    // Pre-V3 assets have no per-parent counts. Do not reinterpret their
                    // legacy density/budget fields, or overwrite existing main-road counts.
                    secondaryBranches=6;estateSpineBranches=6;streetBranches=7;
                    secondarySeparation=120;extraBranchChance=75;cornerTurnChance=65;
                }
                if(branchSettingsVersion<2){
                    // Existing towns get only the new setting; preserve all prior
                    // targets and weights. A saved zero is valid from version 2 on.
                    blueSpineSeparation=120;
                    branchSettingsVersion=2;
                }
            }
            public bool tileAssigned=true;
            public string[] groups={"Interwar","1980s Semi","Detached","Terraced"};
        }
        [Serializable] public sealed class EstateArea
        {
            public string title;
            public Use use;
            public int group,count;
            public Vector2[] edges;
        }
        // Stored alongside the plan so a reload never needs to reconstruct a seed.
        [Serializable] public struct EstatePlacement
        {
            public Aftermath.Buildings.BuildingTemplate asset;
            public int unit,gap,group,area;
            public bool pair,mirror;
            public float offset;
        }
        public bool localEstates;
        public EstatePlacement[] placements;
        public EstateArea[] areas;
        public Vector2[] woodland;
        public float estatePlotArea,estateDryArea,yellowLength,yellowFilled;
        public int estateOverlaps,estateRejected,estateUnfilled;
        public string[] estateAudit;
        public string layoutNotice;
        public string layoutInputs;
        // A snapshot of the accepted planner output, not a re-count of rendered segments.
        [Serializable] public struct GrowthRejection
        {
            public string reason;
            public int count;
        }
        [Serializable] public sealed class GrowthReport
        {
            public int mainTarget,secondaryTarget,spineTarget,streetTarget;
            public int mains,secondaries,spines,streets,offshoots;
            public int[] secondaryByMain,spineBySecondary,streetBySpine,offshootBySpine;
            public GrowthRejection[] rejections;
        }
        public GrowthReport growth;

        [Serializable]
        public class Rules
        {
            // Zero is the original 2 km layout for assets saved before size selection.
            public int chunksAcross;
            public EstateOptions local=new EstateOptions();
            public int Across=>chunksAcross==4 || chunksAcross==8 ? chunksAcross : DefaultAcross;
            public int Total=>Across*Across;
            public int Size=>Across*ChunkSize;
            public float plotBuffer=5;
            public float sideSearch=15, rearSearch=12;
            public bool enableRiver;
            public float riverWidth=18, meanderStrength=.75f;
            public int seed = 11388;
            public float density = .85f, falloff = .96f;
            public int housing = 70, shops = 20, industry = 10;
            public int links = 4;
            public float arterialWidth=7.5f, secondaryWidth=6.5f, linkWidth=5.5f, localWidth=4.5f;
            public float pavement=1.5f, rounding=1;
            public int mains = 2, feeders = 10, streets = 180;
            public float bend = .68f, spacing = 60, length = 220, closes = .32f;
            public int centres = 3, estates = 2;
            public float retailRadius = 135, industrialRadius = 185, mixed = .04f;
            public Layout layout;
            public float frontage = 9, gardenDepth = 19;
        }

        public static int Priority(Use use) => use==Use.Arterial ? 4 : use==Use.Secondary ? 3 : use==Use.Link ? 2 : 1;
        public static float Asphalt(Rules rules,Use use) => use==Use.Arterial ? rules.arterialWidth :
            use==Use.Secondary ? rules.secondaryWidth : use==Use.Link ? rules.linkWidth : rules.localWidth;

        public enum Layout { Mixed, Crescents, ShortCloses }

        // Continuous geometry in metres. Keep the original cell format for V1 assets.
        [Serializable]
        public class Route
        {
            public Use use;
            public Vector2[] points;
            public bool plainLocalEnd; // Legacy local routes retain their turning heads.
            public bool squareEnd; // V3.1 trimmed terminal: straight asphalt, wrapped pavement.
            public Vector2 bridgeStart,bridgeEnd;
            public bool HasBridge=>(bridgeEnd-bridgeStart).sqrMagnitude>0;
        }

        [Serializable]
        public struct Plot
        {
            public Use use;
            public Vector2 centre, along;
            public float frontage, depth;
            public int route;
        }

        [Serializable]
        public struct District
        {
            public Use use;
            public Vector2 centre;
            public float radius;
        }

        [Serializable]
        public class Chunk
        {
            public byte[] cells = new byte[Cells * Cells];
            public Use At(int x, int y) => (Use)cells[y * Cells + x];
        }

        public TownshipRiver river;
        public Route[] routes;
        public Plot[] plots;
        public District[] districts;
        public Rules rules;
        public Chunk[] chunks;
        public Chunk GetChunk(int x, int y)
        {
            int Across=rules.Across;
            if ((uint)x >= Across || (uint)y >= Across) throw new ArgumentOutOfRangeException();
            return chunks[y * Across + x];
        }

        public bool IndustrialAt(Vector2 point){
            int x=Mathf.FloorToInt(point.x/Metres),y=Mathf.FloorToInt(point.y/Metres);
            if((uint)x>=rules.Across*Cells||(uint)y>=rules.Across*Cells||rules.industry<=0)return false;
            var use=At(x,y);
            // A single metre of an industrial plot can stamp an entire
            // five-metre map cell. PlotGround supplies the actual yard.
            // Only fill unbuilt ground inside a real industrial district.
            if(use!=Use.Green&&use!=Use.Industry)return false;
            if(districts==null)return false;
            foreach(var d in districts){
                float weight=d.use==Use.Shops?rules.shops:rules.industry;
                float radius=d.radius*Mathf.Clamp(1.55f*weight/(weight+rules.housing*.14f+1),.35f,1.2f);
                if((point-d.centre).sqrMagnitude<radius*radius)return d.use==Use.Industry;
            }
            return false;
        }
        public Use At(int x, int y) => GetChunk(x / Cells, y / Cells).At(x % Cells, y % Cells);
    }
}
