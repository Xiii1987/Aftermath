using System;
using System.Collections.Generic;
using UnityEngine;

namespace Aftermath.Buildings
{
    public enum FenceGroup { None, Rear, Left, Right }
    public enum BoundaryKind { Fence, Gate, Bollard }

    [Serializable]
    public sealed class BuildingBoundary
    {
        public int x,y;
        public bool vertical;
        public int span=1; // Logical length in metres; a missing 1 m variant can use half-scale 2 m artwork.
        public BoundaryKind kind;
        public BoundaryStyle style;
        public bool open, reverseSwing, flipDirection;
        public bool expandable, extendable;
        public FenceGroup fenceGroup;
        public Vector2Int Start=>new Vector2Int(x,y);
        public Vector2Int Direction=>vertical?Vector2Int.up:Vector2Int.right;
        public Vector2Int End=>Start+Direction*span;
        public bool Blocks=>kind==BoundaryKind.Fence||kind==BoundaryKind.Gate&&!open;
        public bool OnPerimeter(int width,int depth)=>vertical?x==0||x==width:y==0||y==depth;
        public BuildingBoundary Copy()=>(BuildingBoundary)MemberwiseClone();
        public static bool Same(BuildingBoundary a,BuildingBoundary b)=>a!=null&&b!=null&&a.x==b.x&&a.y==b.y&&
            a.vertical==b.vertical&&a.span==b.span&&a.kind==b.kind&&a.style==b.style&&a.open==b.open&&a.reverseSwing==b.reverseSwing&&a.flipDirection==b.flipDirection&&
            a.expandable==b.expandable&&a.extendable==b.extendable&&a.fenceGroup==b.fenceGroup;
        public static bool SameList(IList<BuildingBoundary> a,IList<BuildingBoundary> b){
            int count=a?.Count??0;if((b?.Count??0)!=count)return false;
            for(int i=0;i<count;i++)if(!Same(a[i],b[i]))return false;
            return true;
        }
        public bool Covers(int px,int py,bool v)=>kind!=BoundaryKind.Bollard&&vertical==v&&
            (v?px==x&&py>=y&&py<y+span:py==y&&px>=x&&px<x+span);
        // The two tile centres on opposite sides of each unit-length grid edge.
        public void Cells(int offset,out Vector2Int a,out Vector2Int b){
            b=Start+Direction*offset;
            a=b-(vertical?Vector2Int.right:Vector2Int.up);
        }
        public GameObject Model=>style==null?null:kind==BoundaryKind.Bollard?style.bollard:
            kind==BoundaryKind.Gate?style.gateLeaf:span==2?style.twoMetrePanel:style.panel?style.panel:style.twoMetrePanel;
        public bool UsesShortenedPanel=>kind==BoundaryKind.Fence&&span==1&&style&&!style.panel&&style.twoMetrePanel;
        public Vector3 ModelScale=>Model?Vector3.Scale(Model.transform.localScale,UsesShortenedPanel?new Vector3(.5f,1,1):Vector3.one):Vector3.one;

        // Transactional replacement of the clicked unit edge. Retain the old fence
        // style and geometry for the residual metre on either half of either axis.
        public static string ReplaceWithGate(List<BuildingBoundary> candidate,BuildingBoundary gate){
            if(candidate==null||gate==null||gate.kind!=BoundaryKind.Gate||gate.span!=1||!gate.Model)
                return "Choose a style with a 1 m gate leaf.";
            var existing=candidate.Find(b=>b!=null&&b.Covers(gate.x,gate.y,gate.vertical));
            BuildingBoundary remainder=null;
            if(existing!=null&&existing.span==2){
                remainder=existing.Copy();remainder.span=1;
                if(existing.Start==gate.Start){remainder.x+=existing.Direction.x;remainder.y+=existing.Direction.y;}
                if(!remainder.Model)return "The remaining metre needs a fence model.";
            }
            if(existing!=null)candidate.Remove(existing);
            if(remainder!=null)candidate.Add(remainder);
            candidate.Add(gate);
            return null;
        }

        public static string Validate(IList<BuildingBoundary> items,int width,int depth){
            if(items==null)return null;
            var edges=new HashSet<Vector3Int>();var props=new HashSet<Vector2Int>();
            foreach(var b in items){
                if(b==null||!Enum.IsDefined(typeof(BoundaryKind),b.kind)||b.style==null||b.Model==null)
                    return "Boundary needs a valid style and model.";
                if(b.kind==BoundaryKind.Bollard){
                    if(b.span!=1||b.x<0||b.y<0||b.x>=width||b.y>=depth||!props.Add(b.Start))
                        return "Invalid or duplicate bollard.";
                    continue;
                }
                if(b.span<1||b.span>2||b.kind==BoundaryKind.Gate&&b.span!=1||b.x<0||b.y<0||b.x>width||b.y>depth||
                    b.End.x>width||b.End.y>depth)
                    return "Boundary outside plot or unsupported module length.";
                if(b.style.usePosts&&b.style.post==null)return "Boundary style needs a post model.";
                if(b.kind==BoundaryKind.Gate&&(float.IsNaN(b.style.hingeInset)||b.style.hingeInset<0||b.style.hingeInset>.25f))
                    return "Invalid gate hinge inset.";
                for(int i=0;i<b.span;i++){
                    var p=b.Start+b.Direction*i;
                    if(!edges.Add(new Vector3Int(p.x,p.y,b.vertical?1:0)))return "Overlapping boundary modules.";
                }
            }
            return null;
        }
    }
}
