using System;
using System.Collections.Generic;
using UnityEngine;

namespace Aftermath.Prototype
{
    [Serializable] public sealed class UrbanUse
    {
        public BuildingKind kind;
        [Min(0)] public int weight=1;
        public bool pavedPlot;
    }

    // Layout rows are local XY, bottom/front row first. No scene or sprite references required.
    [CreateAssetMenu(menuName="Aftermath/Urban/Building Definition",fileName="BuildingDefinition")]
    public sealed class UrbanBuildingDefinition : ScriptableObject
    {
        [Min(3)] public int plotWidth=6;
        [Min(4)] public int minimumPlotDepth=10;
        [Min(0)] public int placementWeight=1;
        public Vector2Int footprintOffset=new Vector2Int(0,1);
        [Min(0)] public int frontageAnchorX=2;
        public Vector2Int primaryDoor=new Vector2Int(2,0);
        public Vector2Int doorOutward=Vector2Int.down;
        public Vector2Int interior=new Vector2Int(2,1);
        [Tooltip("Bottom/front row first; # = floor, . = empty. Walls must have floor underneath.")]
        public string[] floorRows={"######","######","######","######","######","######","######"};
        [Tooltip(". = none; H = horizontal, V = vertical, X = corner/junction, D = door")]
        public string[] wallRows={"XHDHHX","V....V","V....V","V....V","V....V","V....V","XHHHHX"};
        [Tooltip("# = roof, . = no roof; independent of floor and walls")]
        public string[] roofRows={"######","######","######","######","######","######","######"};
        [Tooltip("Temporary uses of this one placeholder. Real building assets can specify a single use.")]
        public UrbanUse[] uses={new UrbanUse{kind=BuildingKind.House,weight=70},new UrbanUse{kind=BuildingKind.Shop,weight=10,pavedPlot=true},new UrbanUse{kind=BuildingKind.Pharmacy,weight=4,pavedPlot=true},new UrbanUse{kind=BuildingKind.Workshop,weight=7,pavedPlot=true},new UrbanUse{kind=BuildingKind.Warehouse,weight=6,pavedPlot=true},new UrbanUse{kind=BuildingKind.Allotment,weight=3}};
        public int Width=>floorRows!=null&&floorRows.Length>0&&floorRows[0]!=null?floorRows[0].Length:0;
        public int Height=>floorRows==null?0:floorRows.Length;
        public static UrbanBuildingDefinition Default()=>CreateInstance<UrbanBuildingDefinition>();
        public bool Valid(out string error)
        {
            error="Invalid building dimensions";
            if(Width<3||Height<3||plotWidth<3||plotWidth>100||minimumPlotDepth<4||minimumPlotDepth>100||footprintOffset.x<0||footprintOffset.y<0||footprintOffset.x+Width>plotWidth||footprintOffset.y+Height>minimumPlotDepth||frontageAnchorX<0||frontageAnchorX>=plotWidth)return false;
            error="Layer rows must share dimensions and contain only documented characters";
            if(wallRows==null||roofRows==null||wallRows.Length!=Height||roofRows.Length!=Height)return false;
            for(int y=0;y<Height;y++){
                if(floorRows[y]==null||wallRows[y]==null||roofRows[y]==null||floorRows[y].Length!=Width||wallRows[y].Length!=Width||roofRows[y].Length!=Width)return false;
                for(int x=0;x<Width;x++)if("#.".IndexOf(floorRows[y][x])<0||".HVXD".IndexOf(wallRows[y][x])<0||"#.".IndexOf(roofRows[y][x])<0||(wallRows[y][x]!='.'&&floorRows[y][x]!='#')||(roofRows[y][x]=='#'&&floorRows[y][x]!='#'))return false;
            }
            error="Primary door must be a D on the perimeter, opening outside the footprint; interior must be walkable";
            if(!LocalIn(primaryDoor)||wallRows[primaryDoor.y][primaryDoor.x]!='D'||Mathf.Abs(doorOutward.x)+Mathf.Abs(doorOutward.y)!=1||LocalIn(primaryDoor+doorOutward)||!LocalIn(interior)||floorRows[interior.y][interior.x]!='#'||wallRows[interior.y][interior.x]!='.')return false;
            var exit=footprintOffset+primaryDoor+doorOutward;
            error="Door exit must be on the plot or immediately on its front pavement";
            if(exit.x<0||exit.x>=plotWidth||exit.y< -1||exit.y>=minimumPlotDepth)return false;
            // A frontage may connect to a side/back entrance through its own yard.
            var seen=new HashSet<Vector2Int>();var q=new Queue<Vector2Int>();
            for(int x=0;x<plotWidth;x++){var p=new Vector2Int(x,-1);seen.Add(p);q.Enqueue(p);}
            var dirs=new[]{Vector2Int.up,Vector2Int.down,Vector2Int.left,Vector2Int.right};
            while(q.Count>0){var p=q.Dequeue();foreach(var d in dirs){var n=p+d;if(n.x<0||n.x>=plotWidth||n.y< -1||n.y>=minimumPlotDepth||seen.Contains(n))continue;var l=n-footprintOffset;if(LocalIn(l)&&"HVX".IndexOf(wallRows[l.y][l.x])>=0)continue;seen.Add(n);q.Enqueue(n);}}
            error="Some floor cells or the door exit cannot be reached from the plot frontage";
            if(!seen.Contains(exit)||!seen.Contains(footprintOffset+primaryDoor))return false;
            for(int y=0;y<Height;y++)for(int x=0;x<Width;x++)if(floorRows[y][x]=='#'&&".D".IndexOf(wallRows[y][x])>=0&&!seen.Contains(footprintOffset+new Vector2Int(x,y)))return false;
            error="At least one positive-weight building use is required";
            bool validUse=false;if(uses!=null)foreach(var use in uses)if(use!=null&&use.weight>0&&Enum.IsDefined(typeof(BuildingKind),use.kind))validUse=true;
            if(!validUse)return false;error=null;return true;
        }
        bool LocalIn(Vector2Int p)=>p.x>=0&&p.y>=0&&p.x<Width&&p.y<Height;
    }
}
