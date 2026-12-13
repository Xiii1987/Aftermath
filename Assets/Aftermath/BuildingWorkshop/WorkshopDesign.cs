using System;
using System.Collections.Generic;
using UnityEngine;

namespace Aftermath.BuildingWorkshop
{
    public enum WallKind { Solid, Door, Window }
    public enum WallFace { A, B }
    [Serializable] public sealed class WorkshopWall
    {
        public int x, y;
        public bool vertical; // canonical start -> +X or +Y on XY ground
        public bool exterior = true;
        public WallKind kind;
        public Material faceA, faceB, cap;
        public GameObject insertPrefab; // optional: local X width, Y up, +Z towards A
        public Vector2Int Start => new Vector2Int(x,y);
        public Vector2Int End => Start + (vertical ? Vector2Int.up : Vector2Int.right);
    }
    [Serializable] public sealed class WorkshopFloor
    {
        public int x,y;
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
        public WorkshopWall FindWall(int x,int y,bool vertical)=>walls.Find(w=>w!=null&&w.x==x&&w.y==y&&w.vertical==vertical);
        public WorkshopFloor FindFloor(int x,int y)=>floors.Find(f=>f!=null&&f.x==x&&f.y==y);
        public bool ValidEdge(int x,int y,bool vertical)=>x>=0&&y>=0&&(vertical?x<=width&&y<depth:x<width&&y<=depth);
        public float Thickness(WorkshopWall w)=>Mathf.Clamp(w.exterior?exteriorThickness:interiorThickness,.04f,.4f);
        public bool IsEntrance(WorkshopWall w)=>hasEntrance&&w!=null&&w.x==entranceX&&w.y==entranceY&&w.vertical==entranceVertical;
    }
}
