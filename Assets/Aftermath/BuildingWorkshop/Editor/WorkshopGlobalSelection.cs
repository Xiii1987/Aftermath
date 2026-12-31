using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using Aftermath.Buildings;

namespace Aftermath.BuildingWorkshop.Editor
{
    public sealed partial class WorkshopWindow
    {
        struct GlobalTarget
        {
            internal Tool layer;
            internal WorkshopGeometry.Pick pick;
            internal OutdoorProp outdoor;
            internal int index;
            internal float depth;
            internal Vector2Int corner;
        }
        readonly List<GlobalTarget> globalHits=new List<GlobalTarget>();
        void OfferTarget(Tool layer,float depth,WorkshopGeometry.Pick pick=default,int index=-1,OutdoorProp outdoor=null,Vector2Int corner=default){
            if(!Visible(layer)||draft.activeStorey>0&&!UpperTool(layer)||!(depth<float.MaxValue))return;
            if(pick.wall!=null)pick.wall=draft.OpeningLeader(pick.wall);
            var target=new GlobalTarget{layer=layer,pick=pick,index=index,depth=depth,outdoor=outdoor,corner=corner};
            for(int i=0;i<globalHits.Count;i++){
                var h=globalHits[i];
                if(h.layer!=layer||h.index!=index||h.outdoor!=outdoor||h.corner!=corner||h.pick.wall!=pick.wall||
                    h.pick.anchor!=pick.anchor||h.pick.prop!=pick.prop||h.pick.floor!=pick.floor||h.pick.ground!=pick.ground)continue;
                if(depth<h.depth)globalHits[i]=target;
                return;
            }
            globalHits.Add(target);
        }
        void SceneCandidates(Ray ray){
            foreach(var triangle in geometry.picks){
                var p=triangle.pick;
                if(!triangle.Hit(ray,out float depth))continue;
                if(p.anchor!=null)OfferTarget(Tool.Anchor,depth,p);
                else if(p.prop!=null)OfferTarget(Tool.Props,depth,p);
                else if(p.floor!=null)OfferTarget(Tool.Floor,depth,p);
                else if(p.ground!=null&&draft.activeStorey==0)OfferTarget(Tool.Ground,depth,p);
                else if(p.wall!=null){
                    if(!draft.walls.Contains(p.wall))continue;
                    bool opening=p.wall.kind!=WallKind.Solid&&p.surface!=WorkshopGeometry.Surface.Shell&&p.surface!=WorkshopGeometry.Surface.Facade;
                    if(opening)p.face=Vector3.Dot(ray.direction,WorkshopGeometry.Normal(p.wall))<0?WallFace.A:WallFace.B;
                    OfferTarget(opening?(p.wall.kind==WallKind.Door?Tool.Door:Tool.Window):WallLayer(p.wall),depth,p);
                }
            }
            if(!showExterior||!Visible(Tool.Roof))return;
            foreach(var roof in previewRoofs){
                if(roof.level!=draft.activeStorey||!roof.part.mesh)continue;
                var mesh=roof.part.mesh;var v=mesh.vertices;var ids=mesh.triangles;
                float nearest=float.PositiveInfinity;
                for(int i=0;i+2<ids.Length;i+=3){
                    var tri=new WorkshopGeometry.Triangle{a=v[ids[i]],b=v[ids[i+1]],c=v[ids[i+2]]};
                    if(tri.Hit(ray,out var d)&&d<nearest)nearest=d;
                }
                OfferTarget(Tool.Roof,nearest,default,roof.section);
            }
        }
        void PlanCandidates(Vector2 point){
            var cell=Vector2Int.FloorToInt(point);
            var edge=NearestEdge(point);
            var wall=draft.FindWall(edge.x,edge.y,edge.vertical);
            if(wall!=null&&Visible(WallLayer(wall))&&Mathf.Abs(edge.vertical?point.x-edge.x:point.y-edge.y)<.26f&&
                point.x>=-.26f&&point.y>=-.26f&&point.x<=draft.width+.26f&&point.y<=draft.depth+.26f){
                var opening=WorkshopOpenings.OpeningAt(draft,wall,wall.vertical?point.y:point.x);
                if(opening!=null)OfferTarget(opening.kind==WallKind.Door?Tool.Door:Tool.Window,.1f,new WorkshopGeometry.Pick{wall=opening,face=edge.face});
                OfferTarget(WallLayer(wall),.15f,new WorkshopGeometry.Pick{wall=wall,face=edge.face});
            }
            var corner=Vector2Int.RoundToInt(point);
            if(Visible(Tool.Corner)&&Vector2.Distance(point,corner)<.13f&&InsidePlot(cell)&&
                new WorkshopGeometry.ExteriorTopology(draft,draft.activeStorey).Corner(corner,out _,out _))
                OfferTarget(Tool.Corner,.12f,corner:corner);
            var floor=draft.FindFloor(cell.x,cell.y);
            if(floor!=null)OfferTarget(Tool.Floor,1,new WorkshopGeometry.Pick{floor=floor});
            if(draft.activeStorey==0){
                var ground=draft.plotItems.Find(p=>p?.piece&&p.piece.layer==BuildingLayer.Ground&&p.x==cell.x&&p.y==cell.y);
                if(ground!=null)OfferTarget(Tool.Ground,2,new WorkshopGeometry.Pick{ground=ground});
            }
            if(draft.ManualRoofs&&Visible(Tool.Roof)&&showExterior)
                for(int i=0;i<draft.RoofSections.Count;i++)if(draft.RoofSections[i].rect.Contains(cell))OfferTarget(Tool.Roof,3,default,i);
        }
        void ObjectCandidates(Ray ray,Vector2 point){
            if(Visible(Tool.Anchor))foreach(var a in draft.anchors){
                if(a==null||!a.prefab)continue;
                float depth=threeD?BoxDistance(ray,WorkshopGeometry.AttachmentMatrix(draft,a),ModelBox(a.prefab)):
                    Vector2.Distance(point,WorkshopGeometry.AttachmentPosition(draft,a))<.22f?.04f:float.PositiveInfinity;
                OfferTarget(Tool.Anchor,depth,new WorkshopGeometry.Pick{anchor=a});
            }
            if(draft.activeStorey!=0)return;
            if(Visible(Tool.Outdoor)&&draft.outdoorProps!=null)foreach(var item in draft.outdoorProps){
                if(item==null||!item.prefab)continue;
                float d=BoxDistance(ray,GardenPose(item),ModelBox(item.prefab));
                if(!threeD&&Vector2.Distance(point,(Vector2)item.cell+Vector2.one*.5f+item.offset)<.24f)d=.03f;
                OfferTarget(Tool.Outdoor,d,default,-1,item);
            }
            if(Visible(Tool.Props))foreach(var item in draft.plotItems){
                if(item==null||!item.piece||item.piece.layer!=BuildingLayer.Props)continue;
                var matrix=item.prefab?WorkshopGeometry.PropMatrix(item):WorkshopGeometry.PlaceholderMatrix(item);
                float d=BoxDistance(ray,matrix,ModelBox(item.prefab));
                if(!threeD&&item.x==Mathf.FloorToInt(point.x)&&item.y==Mathf.FloorToInt(point.y))d=.08f;
                OfferTarget(Tool.Props,d,new WorkshopGeometry.Pick{prop=item});
            }
            if(!Visible(Tool.Boundaries))return;
            for(int i=0;i<Boundaries.Count;i++){
                var b=Boundaries[i];if(b==null)continue;
                bool bollard=b.kind==BoundaryKind.Bollard;
                Vector2 mid=bollard?(Vector2)b.Start+Vector2.one*.5f:((Vector2)b.Start+b.End)*.5f;
                var size=bollard?new Vector3(.36f,.36f,1):new Vector3(b.vertical?.22f:b.span,b.vertical?b.span:.22f,1.8f);
                var bounds=new Bounds(new Vector3(mid.x,mid.y,-size.z*.5f),size);
                if(bounds.IntersectRay(ray,out var d))OfferTarget(Tool.Boundaries,threeD?d:.11f,default,i);
            }
        }
        WorkshopGeometry.Pick GlobalInput(Ray ray,Vector2 point,Rect view){
            var e=Event.current;
            gardenHover=null;furnitureHover=null;
            if(e.type!=EventType.Repaint&&(e.type!=EventType.MouseDown||e.button!=0||GUIUtility.hotControl!=0))return default;
            globalHits.Clear();
            if(threeD)SceneCandidates(ray);else PlanCandidates(point);
            ObjectCandidates(ray,point);
            if(globalHits.Count==0){
                if(e.type==EventType.MouseDown){ClearSelection();e.Use();Repaint();}
                return default;
            }
            globalHits.Sort((a,b)=>a.depth.CompareTo(b.depth));
            var h=globalHits[CurrentHit(globalHits.Count)];
            gardenHover=h.outdoor;furnitureHover=h.pick.prop;
            if(e.type==EventType.MouseDown){
                e.Use();GUI.FocusControl(null);SwitchTool(h.layer);ClearSelection();fromGlobal=true;
                for(int i=0;i<GroupTools.Length;i++)if(System.Array.IndexOf(GroupTools[i],h.layer)>=0)expandedGroups|=1<<i;
                selectOnly=CanSelectHere;layerErase=false;
                switch(h.layer){
                    case Tool.Outdoor:PropMode(PropAction.Select);gardenSelection=h.outdoor;break;
                    case Tool.Props:furnitureAction=PropAction.Select;SelectProp(h.pick.prop);break;
                    case Tool.Anchor:SelectAnchor(h.pick.anchor);break;
                    case Tool.Roof:roofAction=RoofAction.Select;selectedRoofIndex=h.index;autoRoofOpen=h.index<0;break;
                    case Tool.Boundaries:boundaryAction=BoundaryAction.Select;selectedBoundary=h.index;boundarySelection.Add(h.index);break;
                    case Tool.Corner:selectedCorner=h.corner;break;
                    case Tool.Floor:Select(h.pick.floor);break;
                    case Tool.Ground:selectedGround=h.pick.ground;break;
                    default:Select(h.pick.wall);selectedFace=h.pick.face;FocusFrontPick(h.pick);break;
                }
                scrollRight=Vector2.zero;Repaint();
            }
            return h.pick;
        }
        void DrawGlobalLabel(Rect view){
            if(globalHits.Count==0||Event.current.type!=EventType.Repaint)return;
            int i=CurrentHit(globalHits.Count);
            var h=globalHits[i];var m=Event.current.mousePosition;
            var label=new Rect(Mathf.Clamp(m.x+14,view.x,Mathf.Max(view.x,view.xMax-164)),Mathf.Max(view.y,m.y-28),160,23);
            Shade(label,HeaderGreen);
            GUI.Label(label,"  "+ToolName(h.layer)+(globalHits.Count>1?$"   {i+1}/{globalHits.Count}":""),EditorStyles.whiteBoldLabel);
            if(h.layer==Tool.Boundaries||h.layer==Tool.Roof||h.layer==Tool.Corner||h.layer==Tool.Anchor){
                Handles.BeginGUI();var old=Handles.color;Handles.color=Color.cyan;
                Handles.DrawWireDisc(m,Vector3.forward,9);Handles.color=old;Handles.EndGUI();
            }
        }
    }
}
