using System;
using System.Collections.Generic;
using UnityEngine;

namespace Aftermath.Buildings
{
    public enum BuildingCategory { Detached, SemiDetached, Terraced, Bungalow, Flats, Shop, Industrial, Other }

    [Serializable]
    public sealed class BuildingPlacement
    {
        public int x, y;
        public Material groundMaterial; // visual-only; non-null means authored ground mesh
        public BuildingPiece piece;
        [Range(0, 3)] public int rotation; // Clockwise quarter-turns.
        public BuildingPlacement Copy() => new BuildingPlacement { x = x, y = y, piece = piece, rotation = rotation, groundMaterial=groundMaterial };
    }

    [Serializable] public sealed class OutdoorProp
    {
        // Zero retains the original one-metre centre. Offset includes this snap for old readers.
        public Vector2Int quadrant;
        public Vector2 SnapOffset => (Vector2)quadrant*.25f;
        public enum Placement { Fixed, FollowRearBoundary }
        public Placement placement;
        public GameObject prefab;
        public Vector2Int cell;
        public Vector2 offset; // metres from the centre of the authored cell
        public Vector3 rotation;
        public bool randomYaw;
        public OutdoorProp Copy()=>(OutdoorProp)MemberwiseClone();
        public Quaternion Orientation(float yaw)=>Quaternion.Euler(-90,0,0)*Quaternion.Euler(0,yaw,0)*
            Quaternion.Euler(rotation)*prefab.transform.localRotation;
    }

    [Serializable] public sealed class BuildingSurfaceMaskCell
    {
        public const int Margin=2;
        // The protected grid stays unchanged. The rear strip is expressed in authored coordinates.
        public static RectInt GardenRect(int w,int h,Frontage f,bool enabled){
            if(!enabled)return new RectInt(0,0,w,h);
            switch(f){
                case Frontage.North:return new RectInt(0,-Margin,w,h+Margin);
                case Frontage.East:return new RectInt(-Margin,0,w+Margin,h);
                case Frontage.West:return new RectInt(0,0,w+Margin,h);
                default:return new RectInt(0,0,w,h+Margin);
            }
        }
        public static bool RearCell(int x,int y,int w,int h,Frontage f)=>
            GardenRect(w,h,f,true).Contains(new Vector2Int(x,y))&&
            !new RectInt(0,0,w,h).Contains(new Vector2Int(x,y));
        public int x,y;
        public Aftermath.Prototype.UrbanSurfaceDefinition surface; // null = no override
        public BuildingSurfaceMaskCell Copy()=>new BuildingSurfaceMaskCell{x=x,y=y,surface=surface};
        public static bool Contains(int x,int y,int width,int height)=>x>=-Margin&&y>=-Margin&&x<width+Margin&&y<height+Margin&&(x<0||y<0||x>=width||y>=height);
    }

    [CreateAssetMenu(menuName = "Aftermath/Building Template", fileName = "NewBuildingTemplate")]
    public sealed class BuildingTemplate : ScriptableObject
    {
        public int formatVersion = 2;
        [Min(0)] public int placementWeight = 10;
        public bool uniquePerChunk;
        public bool colonyEligible=true;
        public bool allowRearExpansion = true, allowSideExpansion = false;
        public bool allowMirroredPlots;
        public bool terracedPlacement, terraceConfigured;
        [Min(3)] public int minimumTerraceLength=3;
        public bool TerracedPlacement=>terraceConfigured?terracedPlacement:category==BuildingCategory.Terraced;
        [Min(0)] public int semiDetachedGap=1; // reserve on each outside edge of a matched pair
        [Min(0)] public int extraRearTiles = 6, extraSideTiles = 0;
        public BuildingPiece expansionGround;
        public string displayName = "New Building";
        public BuildingCategory category;
        [Min(1)] public int width = 10, height = 10;
        public Frontage frontage = Frontage.South;
        // Coordinates are local to the plot; (0,0) is its south-west cell.
        public Vector2Int accessCell = new Vector2Int(4, 0);
        public Vector2Int entranceCell = new Vector2Int(-1, -1);
        public List<BuildingPlacement> placements = new List<BuildingPlacement>();
        public bool rearGardenMask;
        public bool ContainsGarden(int x,int y)=>BuildingSurfaceMaskCell.GardenRect(width,height,frontage,rearGardenMask).Contains(new Vector2Int(x,y));
        public List<BuildingSurfaceMaskCell> surfaceMask=new List<BuildingSurfaceMaskCell>();
        public List<OutdoorProp> outdoorProps=new List<OutdoorProp>();
        public List<BuildingBoundary> boundaries=new List<BuildingBoundary>();
        public GameObject visualPrefab;
        [Min(.5f)] public float visualWallHeight=2.5f;
        public Material visualRoofMaterial;

        public bool Contains(int x, int y) => x >= 0 && y >= 0 && x < width && y < height;
        public bool IsWalkable(int x, int y)
        {
            if (!Contains(x, y)) return false;
            if (placements == null) return true;
            foreach (var p in placements)
                if (p != null && p.piece != null && p.x == x && p.y == y &&
                    p.piece.layer != BuildingLayer.Roof && p.piece.blocksMovement) return false;
            return true;
        }
        public static bool OnFrontage(Vector2Int p, int w, int h, Frontage f)
        {
            if (p.x < 0 || p.y < 0 || p.x >= w || p.y >= h) return false;
            switch (f) { case Frontage.North: return p.y == h-1; case Frontage.East: return p.x == w-1;
                case Frontage.South: return p.y == 0; default: return p.x == 0; }
        }
        public static Vector2Int DefaultAccess(int w, int h, Frontage f)
        {
            switch (f) { case Frontage.North: return new Vector2Int((w-1)/2,h-1); case Frontage.East: return new Vector2Int(w-1,(h-1)/2);
                case Frontage.South: return new Vector2Int((w-1)/2,0); default: return new Vector2Int(0,(h-1)/2); }
        }
    }
}
