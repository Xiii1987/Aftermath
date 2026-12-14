using System;
using System.Collections.Generic;
using UnityEngine;
using Aftermath.Buildings;

namespace Aftermath.BuildingWorkshop
{
    public enum WallKind { Solid, Door, Window }
    public enum WallFace { A, B }
    public enum WorkshopOpeningStyle { Plain, Double, GlassDouble, Shutter }
    [Serializable] public sealed class WorkshopWall
    {
        public int x, y;
        public bool vertical; // canonical start -> +X or +Y on XY ground
        public bool exterior = true;
        [Tooltip("Solid shared boundary wall; no door or window openings.")] public bool partyWall;
        public WallKind kind;
        public Material faceA, faceB, cap;
        public Vector2 uvScale=Vector2.one, uvOffset=Vector2.zero;
        public GameObject insertPrefab; // optional: local X width, Y up, +Z towards A
        public float openingWidth, openingHeight, openingSill=-1; // zero width/height retain legacy defaults
        public int openingSpan=1; // leader; continuation cells have span zero and a positive offset
        public int openingOffset;
        public WorkshopOpeningStyle openingStyle;
        public Material openingFrameMaterial,openingInsertMaterial;
        public Vector2Int Start => new Vector2Int(x,y);
        public Vector2Int End => Start + (vertical ? Vector2Int.up : Vector2Int.right);
    }
    [Serializable] public sealed class WorkshopFloor
    {
        public int x,y;
        public BuildingPiece piece; // optional logical floor type, independent of material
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
    }
    [Serializable] public sealed class WorkshopPlotItem
    {
        public int x,y;
        public BuildingPiece piece;
        [Range(0,3)] public int rotation;
        public GameObject prefab; // optional conventional Y-up visual for a logical prop
        public Material material; // optional authored ground appearance; no gameplay effect
    }
    [CreateAssetMenu(menuName="Aftermath/Workshop/Building Design",fileName="BuildingDesign")]
    public sealed class WorkshopDesign : ScriptableObject
    {
        public string buildingName="New Building";
        [Range(1,40)] public int width=8, depth=10;
        [Range(.5f,6)] public float wallHeight=2.5f;
        [Range(.04f,.4f)] public float exteriorThickness=.20f, interiorThickness=.10f;
        [Range(.2f,.9f)] public float doorWidth=.80f, windowWidth=.70f;
        [Min(.2f)] public float doorHeight=2.05f, windowHeight=1.2f;
        [Min(.05f)] public float windowSill=.9f;
        public Material brick, plaster, cap, floor, frame, door, glass;
        public List<Material> paintPalette=new List<Material>();
        public List<WorkshopWall> walls=new List<WorkshopWall>();
        public List<WorkshopFloor> floors=new List<WorkshopFloor>();
        public List<WorkshopAnchor> anchors=new List<WorkshopAnchor>();
        public bool hasEntrance;
        public int entranceX,entranceY;
        public bool entranceVertical;
        public WallFace entranceOutside=WallFace.A;
        public GameObject lastBakedPrefab;
        [Header("World Builder export")]
        public BuildingCategory category=BuildingCategory.Terraced;
        public Frontage roadFrontage=Frontage.South;
        public Vector2Int roadAccessCell=new Vector2Int(-1,-1);
        [Min(0)] public int placementWeight=10;
        public bool allowRearExpansion,allowSideExpansion;
        [Range(0,40)] public int extraRearTiles,extraSideTiles;
        public BuildingPiece expansionGround;
        public bool roofEnabled=true;
        public Material roofMaterial;
        public List<Vector2Int> roofExcluded=new List<Vector2Int>();
        public List<WorkshopPlotItem> plotItems=new List<WorkshopPlotItem>();
        [HideInInspector] public BuildingTemplate worldTemplate;
        [HideInInspector] public bool preserveImportedLayout;
        [HideInInspector] public int importedLayoutHash;
        public WorkshopWall FindWall(int x,int y,bool vertical)=>walls.Find(w=>w!=null&&w.x==x&&w.y==y&&w.vertical==vertical);
        public WorkshopFloor FindFloor(int x,int y)=>floors.Find(f=>f!=null&&f.x==x&&f.y==y);
        public bool ValidEdge(int x,int y,bool vertical)=>x>=0&&y>=0&&(vertical?x<=width&&y<depth:x<width&&y<=depth);
        public float Thickness(WorkshopWall w)=>Mathf.Clamp(w.exterior?exteriorThickness:interiorThickness,.04f,.4f);
        public WorkshopWall OpeningLeader(WorkshopWall w)=>w==null||w.openingOffset<=0?w:FindWall(w.x-(w.vertical?0:w.openingOffset),w.y-(w.vertical?w.openingOffset:0),w.vertical);
        public int Span(WorkshopWall w)=>Mathf.Max(1,w.openingSpan);
        public bool IsEntrance(WorkshopWall w)=>hasEntrance&&w!=null&&w.x==entranceX&&w.y==entranceY&&w.vertical==entranceVertical;
    }
}
