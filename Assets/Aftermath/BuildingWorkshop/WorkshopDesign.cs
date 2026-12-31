using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;
using Aftermath.Buildings;

namespace Aftermath.BuildingWorkshop
{
    public enum PlinthProfile { Plain, Chamfered, Stepped, Rounded, Banded, Recessed }
    [Serializable] public sealed class PlinthOptions
    {
        public bool enabled;
        public PlinthProfile profile;
        public float height=.15f, offset, projection=.025f;
        public float startExtension,endExtension;
        public Material material;
        public PlinthOptions Copy()=>(PlinthOptions)MemberwiseClone();
        public float Bottom=>Mathf.Clamp(offset,0,1.5f);
        public float Top=>enabled?Bottom+Mathf.Clamp(height,.03f,.9f):0;
    }
    public enum WallKind { Solid, Door, Window }
    public enum WallFace { A, B }
    public enum WorkshopOpeningStyle { Plain, Double, GlassDouble, Shutter }
    public enum ShopTrimProfile { Square, Bevelled, Rounded, Stepped, Fluted }
    public enum ShopSignMode { Legacy, RichText, Image, ImageAndText }
    public enum FrontPart { Fascia, Cornice, Pilaster, Stallriser, Frame, Shutter, Housing, Panel, Border }
    public enum ShopFace { Front, Side, Bevel, Cap }
    [Serializable] public class FrontUV {
        public ShopFace face;
        public FrontPart part;
        public Vector2 tiling=Vector2.one,offset;
        public bool flipU,flipV,metres,stretch;
        public float angle;
        public Vector2 Map(Vector2 original,Vector2 physical,Vector2 fit){
            var uv=metres?physical:stretch?fit:original;
            if(flipU)uv.x=1-uv.x;
            if(flipV)uv.y=1-uv.y;
            float radians=angle*Mathf.Deg2Rad,c=Mathf.Cos(radians),s=Mathf.Sin(radians);
            return Vector2.Scale(new Vector2(c*uv.x-s*uv.y,s*uv.x+c*uv.y),tiling)+offset;
        }
        public FrontUV Copy()=>(FrontUV)MemberwiseClone();
    }
    [Serializable] public class FrontPiece {
        public FrontPart part;
        public bool hidden,horizontal;
        public float x,bottom,width=.12f,height=2,depth=.12f;
        public int count=1;
        public Vector2 step;
        public ShopTrimProfile profile;
        public float relief=1;
        public Material material;
        public List<FrontUV> faces=new List<FrontUV>();
        public FrontPiece Copy(){
            var p=(FrontPiece)MemberwiseClone();
            p.faces=faces?.ConvertAll(f=>f.Copy())??new List<FrontUV>();
            return p;
        }
    }
    [Serializable] public sealed class ShopPalette
    {
        public string title="Variation";
        public Color ink;
        // Slots 0..8 follow FrontPart, 9 is the generated insert. Null inherits the authored slot.
        public Material[] parts=new Material[10];
        public List<Material> pieces=new List<Material>();
        [Serializable] public struct CustomSlot { public int bay,renderer,slot; public Material material; }
        public List<CustomSlot> openings=new List<CustomSlot>();
        public ShopPalette Copy(){
            var copy=(ShopPalette)MemberwiseClone();
            copy.parts=(Material[])parts.Clone();
            copy.pieces=new List<Material>(pieces);
            copy.openings=new List<CustomSlot>(openings);
            return copy;
        }
        public Material Resolve(int role,int piece,Material original){
            if(piece>=0&&piece<pieces.Count&&pieces[piece])return pieces[piece];
            return role>=0&&role<parts.Length&&parts[role]?parts[role]:original;
        }
        public Material Opening(int bay,int renderer,int slot,Material original){
            foreach(var item in openings)
                if(item.bay==bay&&item.renderer==renderer&&item.slot==slot&&item.material)return item.material;
            return original;
        }
    }
    [Serializable] public sealed class ShopFront
    {
        public bool manual;
        public int hiddenParts;
        public List<FrontPiece> pieces=new List<FrontPiece>();
        public List<FrontUV> faces=new List<FrontUV>();
        public bool Visible(FrontPart part)=>(hiddenParts&(1<<(int)part))==0;
        public float raiseTop,headerOffset,overhang;
        // Zero width tracks the whole run, including legacy assets.
        public float signWidth,signOffset;
        public bool linkCornice,framed;
        public float borderWidth=.02f,borderDepth=.012f;
        public ShopTrimProfile borderProfile;
        public Material borderMaterial;
        public int verticalBars,horizontalBars,extraPillars;
        public ShopSignMode signMode;
        public TMPro.TMP_FontAsset typeface;
        public string template="{BusinessName}";
        public Texture2D artwork;
        public Vector2 imageScale=Vector2.one,imageOffset,textBounds=Vector2.one;
        public bool keepAspect=true,autoFit=true,wrap;
        public float fontSize=32,spacing,wordGap,lineGap,textAngle,textDepth,outline;
        public Color outlineColour=Color.black;
        public bool shadow;
        public Vector2 shadowOffset=new Vector2(.25f,-.25f);
        public Color shadowColour=new Color(0,0,0,.65f);
        public TMPro.TextAlignmentOptions alignment=TMPro.TextAlignmentOptions.Center;
        public bool UsesName=>signMode==ShopSignMode.Legacy||signMode!=ShopSignMode.Image&&(template??"").Contains("{BusinessName}");
        public int span=5,door=2,doorSpan=1,divisions=2,style;
        public float recess,fascia=.34f,projection=.09f,pier=.12f,baseHeight=.32f,frame=.05f,cornice=.055f;
        // Serialized opt-in preserves the look of existing authored frontages.
        public bool independentProjections;
        public float panelProjection=.0585f,pillarProjection=.105f,frameProjection=.09f,fasciaProjection=.09f,corniceProjection=.13f,stallriserProjection=.072f;
        public ShopTrimProfile pillarProfile,frameProfile;
        public float pillarProfileAmount=1,frameProfileAmount=1;
        public Material panelMaterial;
        public bool sharedFrontUV;
        public bool surroundOnly; // legacy shopfronts retain their generated bays
        public string previewText;
        public float letteringScale=1;
        public Vector2 letteringOffset;
        public bool transom=true,shutters,closed;
        public Material trim,glass,sign,shutter;
        public Material corniceMaterial,pilasterMaterial,stallriserMaterial,shutterHousingMaterial;
        public bool lettering;
        [HideInInspector] public string fixedName; // retained for legacy published prefabs
        public List<string> fixedNames=new List<string>();
        public Color ink=Color.white;
        public List<Color> inkOptions=new List<Color>();
        public List<string> endings=new List<string>();
        public List<Font> fonts=new List<Font>();
        public List<ShopPalette> palettes=new List<ShopPalette>();
        public ShopFront Copy(){
            var copy=(ShopFront)MemberwiseClone();
            copy.palettes=palettes?.ConvertAll(p=>p.Copy())??new List<ShopPalette>();
            copy.pieces=pieces?.ConvertAll(p=>p.Copy())??new List<FrontPiece>();
            copy.faces=faces?.ConvertAll(f=>f.Copy())??new List<FrontUV>();
            copy.fixedNames=fixedNames==null?new List<string>():new List<string>(fixedNames);
            if(!string.IsNullOrWhiteSpace(copy.fixedName)){
                string legacy=copy.fixedName.Trim();
                if(!copy.fixedNames.Exists(n=>string.Equals(n?.Trim(),legacy,StringComparison.OrdinalIgnoreCase)))copy.fixedNames.Add(legacy);
                copy.fixedName=null;
            }
            copy.endings=endings==null?new List<string>():new List<string>(endings);
            copy.inkOptions=inkOptions==null?new List<Color>():new List<Color>(inkOptions);
            copy.fonts=fonts==null?new List<Font>():new List<Font>(fonts);
            return copy;
        }
    }
    [Serializable] public struct WorkshopTileFinish
    {
        public float width,stagger,joint,ao,variation,highlight;
        public static WorkshopTileFinish Slate=>new WorkshopTileFinish{
            width=.30f,stagger=.5f,joint=.004f,ao=.45f,variation=.08f,highlight=.15f};
    }
    public enum WorkshopFacadeStyle { FlatPanel, TileHanging, TimberCladding, UPVCCladding, RenderedPanel, RecessedBrickwork }
    [Serializable] public sealed class WorkshopFacade
    {
        public bool enabled;
        public WorkshopFacadeStyle style;
        public float recess=.05f,leftBorder,rightBorder,bottomBorder,topBorder;
        public bool courses;
        public WorkshopTileFinish tiles=WorkshopTileFinish.Slate;
        public float courseSpacing=.20f,courseLip=.012f;
        public Material material;
        public WorkshopFacade Copy()=>(WorkshopFacade)MemberwiseClone();
        public bool Matches(WorkshopFacade other)=>other!=null&&enabled&&other.enabled&&style==other.style&&
            recess==other.recess&&leftBorder==other.leftBorder&&rightBorder==other.rightBorder&&
            bottomBorder==other.bottomBorder&&topBorder==other.topBorder&&courses==other.courses&&
            courseSpacing==other.courseSpacing&&courseLip==other.courseLip&&tiles.Equals(other.tiles)&&material==other.material;
    }
    [Serializable] public sealed class WorkshopOpeningPaint { public int renderer,slot; public Material material; }
    [Serializable] public sealed class WorkshopWall
    {
        public int x, y;
        public bool vertical; // canonical start -> +X or +Y on XY ground
        public bool exterior = true;
        [Tooltip("Solid shared boundary wall; no door or window openings.")] public bool partyWall;
        public bool hasShop;
        public ShopFront shop;
        public bool overridePlinth;
        public PlinthOptions localPlinth=new PlinthOptions();
        public WorkshopFacade facade;
        public WallKind kind;
        public Material faceA, faceB, cap;
        public Vector2 uvScale=Vector2.one, uvOffset=Vector2.zero;
        public GameObject insertPrefab; // optional: local X width, Y up, +Z towards A
        public float openingWidth, openingHeight, openingSill=-1; // zero width/height retain legacy defaults
        public Vector3 openingRotation;
        [Range(-1,1)] public float openingAlignment; // metres along the canonical wall direction
        public int openingSpan=1; // leader; continuation cells have span zero and a positive offset
        public int openingOffset;
        public WorkshopOpeningStyle openingStyle;
        public Material openingFrameMaterial,openingInsertMaterial;
        // Explicitly scoped to the leaf. Imported doors require an authored renderer and slot.
        public List<Material> doorColours=new List<Material>(); // Legacy material alternatives.
        public List<Color> doorTints=new List<Color>();
        public int doorColourRenderer=-1,doorColourSlot=-1;
        public List<WorkshopOpeningPaint> openingPaint=new List<WorkshopOpeningPaint>();
        public WorkshopOpeningDetail architecturalDetail;
        public Vector2Int Start => new Vector2Int(x,y);
        public Vector2Int End => Start + (vertical ? Vector2Int.up : Vector2Int.right);
    }
    [Serializable] public sealed class WorkshopFloor
    {
        public int x,y;
        public bool openBelow; // Preserve footprint, paint and roof support when flooring is removed.
        public BuildingPiece piece; // legacy logical floor type, independent of material
        public BuildingPiece surface; // optional authored surface classification, independent of paint
        public Material material;
    }
    [Serializable] public sealed class WorkshopAnchor
    {
        public string label = "Attachment";
        public string type = "Generic";
        public int x,y;
        public bool vertical;
        public WallFace face;
        [Range(0,1)] public float along = .5f;
        [Min(0)] public float height = 1.2f;
        public float roll;
        public GameObject prefab;
        public Vector3 offset,rotation;
        public Vector3 scale=Vector3.one;
    }
    [Serializable] public sealed class WorkshopPlotItem
    {
        public int x,y;
        public BuildingPiece piece;
        [Range(0,3)] public int rotation;
        public GameObject prefab; // optional conventional Y-up visual for a logical prop
        public Material material; // optional authored ground appearance; no gameplay effect
        public Vector3 offset,visualRotation;
        public Vector3 visualScale=Vector3.one;
    }
    public enum WorkshopRoofType { Flat, Hipped, GabledTerrace, MonoPitch, None, SingleHip }
    public enum PorchProfile { None, Slab, Bracketed, MonoPitch, Gabled }
    public enum CanopyBrace { Straight, CurvedTimber, Scroll, SolidCorbel }
    public enum BayRoofProfile { Hipped, Gabled }
    public enum BayValleyTreatment { Flashing, None, Valley }
    [Serializable] public sealed class OpeningExtension {
        public BayRoofProfile roofProfile;
        public BayValleyTreatment valleyTreatment;
        public float valleyWidth=.10f,flashingWidth=.12f;
        public bool bay,twoStoreys,flat,brackets,tileCourses,integratedRoof,followMainRoofCourses;
        public CanopyBrace brace;
        public int sideBars=-1;
        public float sillThickness=.055f,sillProjection=.075f;
        public bool hangingTiles;
        public float bandSpacing=.2f,bandLip=.012f;
        public WorkshopTileFinish bandTiles=WorkshopTileFinish.Slate,tiles=WorkshopTileFinish.Slate;
        public Vector2 roofScale=Vector2.one,roofOffset;
        public Vector2 masonryUVScale=Vector2.one,masonryUVOffset,bandUVScale=Vector2.one,bandUVOffset;
        public float courseSpacing=.32f,courseLip=.02f;
        public PorchProfile porch;
        public float depth=.65f,angle=55,band=.85f,width=1.6f,offset=.08f,pitch=22;
        public Material masonry,bandFinish,frame,glass,sill,roof,fascia,support,flashing;
        public OpeningExtension Copy()=>(OpeningExtension)MemberwiseClone();
    }
    [Serializable] public sealed class RoofStack {
        public Vector2 center=new Vector2(1.5f,1.5f);
        public Vector2 brickScale=Vector2.one,brickOffset;
        public float width=.85f,depth=.5f,height=1.1f,coping=.08f;
        public int pots=2;
        public Material brick,cap,lead,clay;
        public RoofStack Copy()=>(RoofStack)MemberwiseClone();
    }
    // Preserve the numeric values of the original four serialized styles.
    public enum RidgeTileProfile { Continuous, Angled, HalfRound }
    public enum WorkshopRoofEdgeStyle { None, Fascia, Flashing, Parapet, SteppedFascia, BevelledFascia, MouldedFascia, FasciaAndSoffit }
    [Serializable] public sealed class WorkshopRoofDetail
    {
        public WorkshopRoofEdgeStyle edgeStyle;
        public bool ridge, gutter, tileCourses;
        public RidgeTileProfile ridgeProfile;
        public bool ridgeTiles;
        public float ridgeTileLength=.45f,ridgeTileOverlap=.07f;
        public bool topFlashing, downpipes;
        [Min(0)] public int downpipeStoreys; // zero = reach ground automatically
        public float flashingWidth=.18f,flashingHeight=.15f,downpipeDiameter=.075f;
        public float flashingStartExtension,flashingEndExtension;
        public float flashingThickness=.012f;
        public bool separateOverhang;
        public Vector4 sideOverhang; // south, east, north, west
        public float Overhang(int side)=>separateOverhang?sideOverhang[side]:overhang;
        public Vector2 ridgeUVScale=Vector2.one,ridgeUVOffset=Vector2.zero;
        public Vector2 edgeUVScale=Vector2.one,edgeUVOffset;
        public Vector2 gutterUVScale=Vector2.one,gutterUVOffset;
        public Vector2 soffitUVScale=Vector2.one,soffitUVOffset;
        public Vector2 flashingUVScale=Vector2.one,flashingUVOffset;
        public WorkshopTileFinish tiles=WorkshopTileFinish.Slate;
        public float courseSpacing=.32f,courseLip=.02f;
        public float overhang;
        // Extra thickness outside the tile edge; edgeWidth remains the inward depth.
        public float fasciaProjection;
        public float edgeWidth=.12f,edgeHeight=.15f,ridgeWidth=.25f,ridgeHeight=.08f,gutterWidth=.12f,gutterDepth=.08f;
        [Min(0)] public float edgeDrop;
        public Material edgeMaterial,ridgeMaterial,gutterMaterial,soffitMaterial,flashingMaterial;
        public bool hipHigh;
        public List<RoofStack> stacks=new List<RoofStack>();
        public List<float> pipeOffsets=new List<float>();
        public WorkshopRoofDetail Copy(){
            var copy=(WorkshopRoofDetail)MemberwiseClone();
            copy.stacks=stacks?.ConvertAll(s=>s.Copy())??new List<RoofStack>();
            copy.pipeOffsets=pipeOffsets==null?new List<float>():new List<float>(pipeOffsets);
            return copy;
        }
    }
    public enum WorkshopRoofDirection { RoadAligned, North, East, South, West }
    [Serializable] public sealed class WorkshopRoofSection
    {
        public RectInt rect;
        public string mergeId,mergeInto;
        public WorkshopRoofType type=WorkshopRoofType.GabledTerrace;
        public bool valleyFlashing=true;
        public float valleyWidth=.18f;
        public Vector2 valleyUVScale=Vector2.one,valleyUVOffset;
        public Material valleyMaterial;
        public WorkshopRoofDirection direction;
        public float pitch=35;
        public Material material,wallMaterial;
        public Vector2 uvScale=Vector2.one,uvOffset=Vector2.zero;
        public WorkshopRoofDetail detail=new WorkshopRoofDetail();
        public WorkshopRoofSection Copy(){var copy=(WorkshopRoofSection)MemberwiseClone();copy.detail=detail?.Copy()??new WorkshopRoofDetail();return copy;}
    }
    public enum WorkshopCornerProfile { Continuous, Alternating, StoneQuoins, Stepped, Bevelled }
    [Serializable] public sealed class WorkshopCornerDetail
    {
        public Vector2Int point;
        public bool enabled=true;
        public WorkshopCornerProfile profile;
        public float width=.18f,projection=.025f,segmentHeight=.24f,mortarGap=.008f,startHeight=0,endHeight=0;
        public bool reverse;
        public Material material;
        public WorkshopCornerDetail Copy()=>(WorkshopCornerDetail)MemberwiseClone();
    }
    public enum WorkshopOpeningTrimProfile { None, Square, Bevelled, Stepped, SegmentalArch }
    [Serializable] public sealed class WorkshopOpeningTrim
    {
        public WorkshopOpeningTrimProfile profile;
        public float height=.12f,projection=.08f,extension=.10f;
        [Range(0,1)] public float contactShading=.45f;
        public Vector2 uvScale=Vector2.one,uvOffset;
        public float uvAngle;
        public Vector2 MapUV(Vector2 value){
            var uv=Vector2.Scale(value,uvScale==Vector2.zero?Vector2.one:uvScale);
            float angle=uvAngle*Mathf.Deg2Rad,c=Mathf.Cos(angle),s=Mathf.Sin(angle);
            return new Vector2(c*uv.x-s*uv.y,s*uv.x+c*uv.y)+uvOffset;
        }
        public Material material;
        public float verticalOffset;
        public WorkshopOpeningTrim Copy()=>(WorkshopOpeningTrim)MemberwiseClone();
    }
    public enum WindowFrameProfile { Legacy, Square, BevelledTimber, SteppedUPVC, SlimAluminium, Minimal }
    [Serializable] public sealed class WindowFrameSettings {
        public WindowFrameProfile profile;
        public float width=.045f,depth=.055f,bevel=.012f,glassRecess;
        public int verticalBars,horizontalBars,verticalBarIndex=-1,horizontalBarIndex=-1;
        public float barWidth=.022f,barDepth=.025f,verticalOffset,horizontalOffset;
        public WindowFrameSettings Copy()=>(WindowFrameSettings)MemberwiseClone();
    }
    [Serializable] public sealed class WorkshopOpeningDetail
    {
        public WorkshopOpeningTrim sill=new WorkshopOpeningTrim(),lintel=new WorkshopOpeningTrim(),surround=new WorkshopOpeningTrim();
        public OpeningExtension extension=new OpeningExtension();
        public WindowFrameSettings windowFrame=new WindowFrameSettings();
        public WorkshopOpeningDetail Copy()=>new WorkshopOpeningDetail{windowFrame=windowFrame?.Copy()??new WindowFrameSettings(),extension=extension?.Copy()??new OpeningExtension(),sill=sill?.Copy()??new WorkshopOpeningTrim(),lintel=lintel?.Copy()??new WorkshopOpeningTrim(),surround=surround?.Copy()??new WorkshopOpeningTrim()};
    }
    public enum WallBandProfile { Square, Bevelled, Stepped }
    [Serializable] public sealed class WorkshopWallBand
    {
        public bool enabled;
        public float height=.22f,projection=.08f,offset;
        public WallBandProfile profile;
        public Material material;
        public Vector2 tiling=Vector2.one,uvOffset;
        public WorkshopWallBand Copy()=>(WorkshopWallBand)MemberwiseClone();
    }
    [Serializable] public sealed class WorkshopWallDetail
    {
        public bool corners,plinth,stringCourse;
        public PlinthProfile plinthProfile;
        public float plinthOffset,plinthProjection;
        public float plinthStart,plinthEnd;
        public PlinthOptions PlinthFor(WorkshopWall wall){
            if(wall!=null&&wall.overridePlinth&&wall.localPlinth!=null)return wall.localPlinth;
            return new PlinthOptions{enabled=plinth,profile=plinthProfile,height=plinthHeight,
                startExtension=plinthStart,endExtension=plinthEnd,offset=plinthOffset,projection=plinthProjection>0?plinthProjection:projection,material=plinthMaterial};
        }
        public float cornerWidth=.18f,plinthHeight=.15f,courseHeight=.10f,projection=.025f;
        public Material cornerMaterial,plinthMaterial,courseMaterial;
        public enum CourseProfile { FlatBrick, Projecting, BevelledStone, SteppedMoulding }
        public CourseProfile courseProfile;
        public float courseStart,courseEnd;
        public WorkshopCornerProfile cornerProfile;
        public float cornerSegmentHeight=.24f,cornerMortarGap=.008f;
        public bool reverseCorners;
        public bool overrideThickness;
        public float exteriorThickness=.2f,interiorThickness=.1f,outwardProjection;
        public WorkshopWallBand topBand=new WorkshopWallBand(),bottomBand=new WorkshopWallBand();
        public WorkshopWallDetail Copy(){
            var copy=(WorkshopWallDetail)MemberwiseClone();
            copy.topBand=topBand?.Copy()??new WorkshopWallBand();
            copy.bottomBand=bottomBand?.Copy()??new WorkshopWallBand();
            return copy;
        }
    }
    [Serializable] public sealed class WorkshopStorey
    {
        public List<WorkshopWall> walls=new List<WorkshopWall>();
        // Footprint cells are required even when no upper interior mesh is wanted.
        public List<WorkshopFloor> floors=new List<WorkshopFloor>();
        public bool renderFloor;
        public bool roofEnabled=true;
        public WorkshopRoofType roofType=WorkshopRoofType.Flat;
        public WorkshopRoofDirection roofDirection;
        public Material roofMaterial,roofWallMaterial;
        public Vector2 roofUVScale=Vector2.one,roofUVOffset=Vector2.zero;
        public List<Vector2Int> roofExcluded=new List<Vector2Int>();
        public float roofPitch=35;
        public WorkshopRoofDetail roofDetail=new WorkshopRoofDetail();
        public bool manualRoofs;
        public List<WorkshopRoofSection> roofSections=new List<WorkshopRoofSection>();
        public List<WorkshopCornerDetail> cornerOverrides=new List<WorkshopCornerDetail>();
        public WorkshopWallDetail wallDetail=new WorkshopWallDetail();
        public List<WorkshopAnchor> anchors=new List<WorkshopAnchor>();
        public List<WorkshopPlotItem> plotItems=new List<WorkshopPlotItem>();
    }
    [CreateAssetMenu(menuName="Aftermath/Workshop/Building Design",fileName="BuildingDesign")]
    public sealed class WorkshopDesign : ScriptableObject
    {
        public string buildingName="New Building";
        [Range(1,40)] public int width=8, depth=10;
        [Range(.5f,6)] public float wallHeight=StandardStoreyHeight;
        public const float StandardStoreyHeight=2.5f;
        [Range(.04f,.4f)] public float exteriorThickness=.20f, interiorThickness=.10f;
        [Range(.2f,.9f)] public float doorWidth=.80f, windowWidth=.70f;
        [Min(.2f)] public float doorHeight=2.05f, windowHeight=1.2f;
        [Min(.05f)] public float windowSill=.9f;
        public Material brick, plaster, cap, floor, frame, door, glass;
        public List<Material> paintPalette=new List<Material>();
        [FormerlySerializedAs("walls"),SerializeField] List<WorkshopWall> groundWalls=new List<WorkshopWall>();
        [FormerlySerializedAs("floors"),SerializeField] List<WorkshopFloor> groundFloors=new List<WorkshopFloor>();
        [FormerlySerializedAs("anchors"),SerializeField] List<WorkshopAnchor> groundAnchors=new List<WorkshopAnchor>();
        [FormerlySerializedAs("hasEntrance"),SerializeField] bool groundEntrance;
        public List<WorkshopStorey> upperStoreys=new List<WorkshopStorey>();
        [NonSerialized] public int activeStorey;
        WorkshopStorey Active=>activeStorey>0&&upperStoreys!=null&&activeStorey<=upperStoreys.Count?upperStoreys[activeStorey-1]:null;
        public int StoreyCount=>1+(upperStoreys?.Count??0);
        public List<WorkshopWall> walls {get=>Active?.walls??groundWalls;set{if(Active!=null)Active.walls=value;else groundWalls=value;}}
        public List<WorkshopFloor> floors {get=>Active?.floors??groundFloors;set{if(Active!=null)Active.floors=value;else groundFloors=value;}}
        public List<WorkshopAnchor> anchors {get=>Active?.anchors??groundAnchors;set{if(Active!=null)Active.anchors=value;else groundAnchors=value;}}
        public bool hasEntrance {get=>activeStorey==0&&groundEntrance;set{if(activeStorey==0)groundEntrance=value;}}
        public bool RenderFloor=>Active==null||Active.renderFloor;
        public bool HasFloorPanel(WorkshopFloor cell)=>Active==null||(RenderFloor&&!cell.openBelow);
        public void SetUpperPanels(bool present){
            if(Active==null)return;
            Active.renderFloor=true;
            foreach(var cell in floors)cell.openBelow=!present;
        }
        public void SetUpperPanel(WorkshopFloor cell,bool present){
            if(Active==null||cell==null)return;
            // Convert a legacy hidden floor to individual voids before restoring one tile.
            if(!RenderFloor)SetUpperPanels(false);
            cell.openBelow=!present;
        }
        public List<WorkshopFloor> FloorsAt(int level)=>level==0?groundFloors:upperStoreys[level-1].floors;
        public bool ContainsCell(int level,int x,int y)=>FloorsAt(level).Exists(f=>f!=null&&f.x==x&&f.y==y);
        public bool SupportsEdge(int level,int x,int y,bool vertical)=>ContainsCell(level,x,y)||ContainsCell(level,x-(vertical?1:0),y-(vertical?0:1));
        public WallFace ExteriorFace(int level,int x,int y,bool vertical,WallFace fallback){
            bool a=ContainsCell(level,x-(vertical?1:0),y);
            bool b=ContainsCell(level,x,y-(vertical?0:1));
            return a==b?fallback:a?WallFace.B:WallFace.A;
        }
        public WorkshopStorey AddStorey(){
            if(upperStoreys==null)upperStoreys=new List<WorkshopStorey>();
            var level=new WorkshopStorey();foreach(var f in FloorsAt(StoreyCount-1))if(f!=null)level.floors.Add(new WorkshopFloor{x=f.x,y=f.y});
            upperStoreys.Add(level);return level;
        }
        public WorkshopStorey Snapshot(int level)=>level==0?new WorkshopStorey{walls=groundWalls,floors=groundFloors,anchors=groundAnchors,plotItems=groundPlotItems,renderFloor=true,roofEnabled=groundRoofEnabled,roofType=groundRoofType,roofDirection=groundRoofDirection,roofMaterial=groundRoofMaterial,roofWallMaterial=groundRoofWallMaterial,roofExcluded=groundRoofExcluded,roofPitch=groundRoofPitch,roofUVScale=groundRoofUVScale,roofUVOffset=groundRoofUVOffset,roofDetail=groundRoofDetail,wallDetail=groundWallDetail,manualRoofs=groundManualRoofs,roofSections=groundRoofSections,cornerOverrides=groundCornerOverrides}:upperStoreys[level-1];
        public int entranceX,entranceY;
        public bool entranceVertical;
        public WallFace entranceOutside=WallFace.A;
        public GameObject lastBakedPrefab;
        [Header("World Builder export")]
        public BuildingCategory category=BuildingCategory.Terraced;
        public Frontage roadFrontage=Frontage.South;
        public Vector2Int roadAccessCell=new Vector2Int(-1,-1);
        [Min(0)] public int placementWeight=10;
        public bool uniquePerChunk;
        public bool colonyEligible=true;
        public bool allowRearExpansion,allowSideExpansion;
        public bool allowMirroredPlots;
        public bool terracedPlacement, terraceConfigured;
        [Min(3)] public int minimumTerraceLength=3;
        public bool TerracedPlacement=>terraceConfigured?terracedPlacement:category==BuildingCategory.Terraced;
        [Range(0,8)] public int semiDetachedGap=0;
        [Range(0,40)] public int extraRearTiles,extraSideTiles;
        public BuildingPiece expansionGround;
        public bool rearGardenMask;
        public RectInt GardenRect=>BuildingSurfaceMaskCell.GardenRect(width,depth,roadFrontage,rearGardenMask);
        public List<BuildingSurfaceMaskCell> surfaceMask=new List<BuildingSurfaceMaskCell>();
        public List<OutdoorProp> outdoorProps=new List<OutdoorProp>();
        public List<BuildingBoundary> boundaries=new List<BuildingBoundary>();
        [FormerlySerializedAs("roofEnabled"),SerializeField] bool groundRoofEnabled=true;
        [FormerlySerializedAs("roofMaterial"),SerializeField] Material groundRoofMaterial;
        [FormerlySerializedAs("roofExcluded"),SerializeField] List<Vector2Int> groundRoofExcluded=new List<Vector2Int>();
        [FormerlySerializedAs("plotItems"),SerializeField] List<WorkshopPlotItem> groundPlotItems=new List<WorkshopPlotItem>();
        public Material groundRoofWallMaterial;
        public Material RoofWallMaterial{get=>Active!=null?Active.roofWallMaterial:groundRoofWallMaterial;set{if(Active!=null)Active.roofWallMaterial=value;else groundRoofWallMaterial=value;}}
        public WorkshopRoofType groundRoofType=WorkshopRoofType.Flat;
        [SerializeField] WorkshopRoofDirection groundRoofDirection;
        public WorkshopRoofDirection RoofDirection{get=>Active?.roofDirection??groundRoofDirection;set{if(Active!=null)Active.roofDirection=value;else groundRoofDirection=value;}}
        public float groundRoofPitch=35;
        [SerializeField] WorkshopWallDetail groundWallDetail=new WorkshopWallDetail();
        public WorkshopWallDetail WallDetail{
            get=>(Active!=null?Active.wallDetail:groundWallDetail)??new WorkshopWallDetail();
            set{if(Active!=null)Active.wallDetail=value;else groundWallDetail=value;}
        }
        [SerializeField] WorkshopRoofDetail groundRoofDetail=new WorkshopRoofDetail();
        [SerializeField] bool groundManualRoofs;
        [SerializeField] List<WorkshopRoofSection> groundRoofSections=new List<WorkshopRoofSection>();
        [SerializeField] List<WorkshopCornerDetail> groundCornerOverrides=new List<WorkshopCornerDetail>();
        public bool ManualRoofs{get=>Active?.manualRoofs??groundManualRoofs;set{if(Active!=null)Active.manualRoofs=value;else groundManualRoofs=value;}}
        public List<WorkshopRoofSection> RoofSections{get{if(Active!=null)return Active.roofSections??(Active.roofSections=new List<WorkshopRoofSection>());return groundRoofSections??(groundRoofSections=new List<WorkshopRoofSection>());}}
        public List<WorkshopCornerDetail> CornerOverrides{get{if(Active!=null)return Active.cornerOverrides??(Active.cornerOverrides=new List<WorkshopCornerDetail>());return groundCornerOverrides??(groundCornerOverrides=new List<WorkshopCornerDetail>());}}
        public WorkshopCornerDetail CornerSettings(int level,Vector2Int point){
            var data=Snapshot(level);var item=data.cornerOverrides?.Find(c=>c!=null&&c.point==point);
            if(item!=null)return item;
            var s=data.wallDetail??new WorkshopWallDetail();
            return new WorkshopCornerDetail{point=point,enabled=s.corners,profile=s.cornerProfile,width=s.cornerWidth,projection=s.projection,segmentHeight=s.cornerSegmentHeight,mortarGap=s.cornerMortarGap,reverse=s.reverseCorners,material=s.cornerMaterial};
        }
        public WorkshopRoofDetail RoofDetail{
            get=> (Active!=null?Active.roofDetail:groundRoofDetail)??new WorkshopRoofDetail();
            set{if(Active!=null)Active.roofDetail=value;else groundRoofDetail=value;}
        }
        [SerializeField] Vector2 groundRoofUVScale=Vector2.one,groundRoofUVOffset=Vector2.zero;
        public Vector2 RoofUVScale{get=>Active?.roofUVScale??groundRoofUVScale;set{if(Active!=null)Active.roofUVScale=value;else groundRoofUVScale=value;}}
        public Vector2 RoofUVOffset{get=>Active?.roofUVOffset??groundRoofUVOffset;set{if(Active!=null)Active.roofUVOffset=value;else groundRoofUVOffset=value;}}
        public bool roofEnabled{get=>Active?.roofEnabled??groundRoofEnabled;set{if(Active!=null)Active.roofEnabled=value;else groundRoofEnabled=value;}}
        public Material roofMaterial{get=>Active!=null?Active.roofMaterial:groundRoofMaterial;set{if(Active!=null)Active.roofMaterial=value;else groundRoofMaterial=value;}}
        public List<Vector2Int> roofExcluded{get=>Active?.roofExcluded??groundRoofExcluded;set{if(Active!=null)Active.roofExcluded=value;else groundRoofExcluded=value;}}
        public List<WorkshopPlotItem> plotItems{get=>Active?.plotItems??groundPlotItems;set{if(Active!=null)Active.plotItems=value;else groundPlotItems=value;}}
        public WorkshopRoofType RoofType{get=>Active?.roofType??groundRoofType;set{if(Active!=null)Active.roofType=value;else groundRoofType=value;}}
        public float RoofPitch{get=>Active?.roofPitch??groundRoofPitch;set{if(Active!=null)Active.roofPitch=value;else groundRoofPitch=value;}}
        [HideInInspector] public BuildingTemplate worldTemplate;
        [HideInInspector] public bool preserveImportedLayout;
        [HideInInspector] public int importedLayoutHash;
        public WorkshopWall FindWall(int x,int y,bool vertical)=>walls.Find(w=>w!=null&&w.x==x&&w.y==y&&w.vertical==vertical);
        public WorkshopFloor FindFloor(int x,int y)=>floors.Find(f=>f!=null&&f.x==x&&f.y==y);
        public bool ValidEdge(int x,int y,bool vertical)=>x>=0&&y>=0&&(vertical?x<=width&&y<depth:x<width&&y<=depth);
        public float Thickness(WorkshopWall w)=>Thickness(w,activeStorey);
        public float Thickness(WorkshopWall w,int level){
            var detail=level>0&&level<StoreyCount?upperStoreys[level-1].wallDetail:groundWallDetail;
            if(detail!=null&&detail.overrideThickness)
                return Mathf.Clamp(w.exterior?detail.exteriorThickness:detail.interiorThickness,.04f,.6f);
            return Mathf.Clamp(w.exterior?exteriorThickness:interiorThickness,.04f,.4f);
        }
        public float OpeningCeiling=>wallHeight*(StoreyCount-activeStorey)-.05f;
        public WorkshopWall OpeningLeader(WorkshopWall w)=>w==null||w.openingOffset<=0?w:FindWall(w.x-(w.vertical?0:w.openingOffset),w.y-(w.vertical?w.openingOffset:0),w.vertical);
        public int Span(WorkshopWall w)=>Mathf.Max(1,w.openingSpan);
        public bool IsEntrance(WorkshopWall w)=>hasEntrance&&w!=null&&w.x==entranceX&&w.y==entranceY&&w.vertical==entranceVertical;
    }
}
