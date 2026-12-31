using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Aftermath.Buildings;

namespace Aftermath.BuildingWorkshop.Editor
{
    public sealed partial class WorkshopWindow
    {
        const string GardenFolder=WorkshopAssets.Root+"/OutdoorProps";
        GameObject[] gardenLibrary;
        OutdoorProp gardenBrush=new OutdoorProp(),gardenSelection;
        enum PropAction { Place, Select, Move, Rotate, Erase }
        PropAction propAction;
        OutdoorProp clipboardProp,priorBrush;
        void OutdoorKeys(Event e){
            if(tool!=Tool.Outdoor||draft.activeStorey!=0||EditorGUIUtility.editingTextField||
                GUIUtility.hotControl!=0||e.type!=EventType.KeyDown||e.alt||e.shift)return;
            if(e.control||e.command){
                if(e.keyCode==KeyCode.C&&gardenSelection?.prefab)clipboardProp=gardenSelection.Copy();
                else if(e.keyCode==KeyCode.V&&clipboardProp?.prefab){
                    PropMode(PropAction.Place);priorBrush=gardenBrush;
                    gardenBrush=clipboardProp.Copy();gardenSelection=null;
                }else return;
            }else switch(e.keyCode){
                case KeyCode.G:PropMode(PropAction.Move);break;
                case KeyCode.R:PropMode(PropAction.Rotate);break;
                case KeyCode.W:PropMode(PropAction.Select);break;
                default:return;
            }
            e.Use();Repaint();
        }
        bool turningProp;
        float turnStart,turnYaw;
        const float TurnRadius=56;
        bool RotatingProp=>tool==Tool.Outdoor&&propAction==PropAction.Rotate;
        void PropMode(PropAction mode){
            if(priorBrush!=null){gardenBrush=priorBrush;priorBrush=null;}
            propAction=mode;
            selectOnly=mode==PropAction.Select;
            layerErase=mode==PropAction.Erase;
            ReleaseMaterialInspector();Repaint();
        }
        Vector3 PropPivot=>new Vector3(gardenSelection.cell.x+.5f+gardenSelection.offset.x,
            gardenSelection.cell.y+.5f+gardenSelection.offset.y,0);
        void TurnInput(Vector2 centre,bool inside,int control){
            var ev=Event.current;
            var v=ev.mousePosition-centre;
            float angle=Mathf.Atan2(v.y,v.x)*Mathf.Rad2Deg;
            if(!turningProp&&inside&&ev.type==EventType.MouseDown&&ev.button==0&&Mathf.Abs(v.magnitude-TurnRadius)<17){
                turnStart=angle;turnYaw=gardenSelection.rotation.y;
                turningProp=true;GUIUtility.hotControl=control;ev.Use();
            }else if(turningProp&&ev.type==EventType.MouseDrag){
                float yaw=Mathf.Repeat(turnYaw+Mathf.DeltaAngle(turnStart,angle),360);
                if(!ev.shift)yaw=Mathf.Round(yaw/15)*15;
                if(!Mathf.Approximately(yaw,gardenSelection.rotation.y)){
                    if(!turnRecorded){Change("Rotate outdoor prop");turnRecorded=true;}
                    gardenSelection.rotation.y=yaw;Repaint();
                }
                ev.Use();
            }else if(turningProp&&ev.rawType==EventType.MouseUp){
                turningProp=turnRecorded=false;GUIUtility.hotControl=0;ev.Use();Repaint();
            }
        }
        bool turnRecorded;
        void TurnRing(Vector3 centre){
            Handles.color=Color.black;Handles.DrawWireDisc(centre,Vector3.forward,TurnRadius,10);
            Handles.color=new Color(1,.76f,.12f);Handles.DrawWireDisc(centre,Vector3.forward,TurnRadius,6);
            float a=gardenSelection.rotation.y*Mathf.Deg2Rad;
            var arm=new Vector3(Mathf.Sin(a),-Mathf.Cos(a))*TurnRadius;
            Handles.DrawAAPolyLine(6,centre,centre+arm);
            Handles.DrawSolidDisc(centre+arm,Vector3.forward,11);
            GUI.Label(new Rect(centre.x-28,centre.y+TurnRadius+5,56,20),
                Mathf.RoundToInt(gardenSelection.rotation.y)+"°",EditorStyles.helpBox);
        }
        void ResetOutdoor(){priorBrush=null;propAction=PropAction.Place;gardenSelection=null;gardenBrush=new OutdoorProp();}
        void ChooseOutdoor(GameObject asset){
            PropMode(PropAction.Place);gardenSelection=null;gardenBrush=new OutdoorProp{prefab=asset};
        }
        void DrawOutdoorCatalogue(){
            var list=new List<CatalogueTile>();
            foreach(var asset in gardenLibrary??System.Array.Empty<GameObject>()){
                if(!asset)continue;
                list.Add(new CatalogueTile{name=asset.name,asset=asset,selected=(gardenSelection??gardenBrush).prefab==asset,
                    choose=()=>ChooseOutdoor(asset)});
            }
            DrawCatalogue(list);
        }
        void DrawOutdoorSettings(){
            GUILayout.Label("OUTDOOR PROP",EditorStyles.boldLabel);
            if(draft.activeStorey!=0){GUILayout.Label("Switch to the ground floor to edit garden props.");return;}
            if(gardenSelection!=null&&draft.outdoorProps?.Contains(gardenSelection)!=true)gardenSelection=null;
            var item=gardenSelection??gardenBrush;
            GUILayout.Label("W Select   G Move   R Rotate   Ctrl+C / Ctrl+V",EditorStyles.miniLabel);
            GUILayout.Label(propAction switch {
                PropAction.Select=>"SELECT • Click a prop to inspect it.",
                PropAction.Move=>"MOVE • Hold and drag a prop to a free position.",
                PropAction.Rotate=>"ROTATE • Select a prop and drag the gold ring. Hold Shift for fine turns.",
                PropAction.Erase=>"ERASE • Click a prop to remove it.",
                _=>"PLACE • Choose a prop and click a free half-metre position."
            },EditorStyles.wordWrappedMiniLabel);
            if(gardenSelection!=null)GUILayout.Label("Selected cell "+gardenSelection.cell);
            if(item.prefab){
                GUILayout.Label(item.prefab.name,EditorStyles.boldLabel);
                EditorGUI.BeginChangeCheck();
                var mode=(OutdoorProp.Placement)EditorGUILayout.EnumPopup("Placement",item.placement);
                var offset=EditorGUILayout.Vector2Field("Fine offset (m)",item.offset-item.SnapOffset);
                offset=Vector2.Max(-Vector2.one*.5f,Vector2.Min(Vector2.one*.5f,offset));
                var rotation=EditorGUILayout.Vector3Field("Model rotation offset",item.rotation);
                var random=EditorGUILayout.Toggle("Random Y rotation",item.randomYaw);
                if(EditorGUI.EndChangeCheck()){
                    if(gardenSelection!=null)Change("Edit outdoor prop");
                    item.placement=mode;item.offset=item.SnapOffset+offset;item.rotation=rotation;item.randomYaw=random;
                }
                if(gardenSelection!=null&&GUILayout.Button("Delete prop")){
                    Change("Delete outdoor prop");draft.outdoorProps.Remove(item);gardenSelection=null;
                }
                if(GUILayout.Button("Clear selection")){gardenSelection=null;}
            }
        }
        static Vector2Int HalfCell(Vector2 point)=>Vector2Int.FloorToInt(point*2);
        static Vector2Int Slot(OutdoorProp item)=>item.cell*2+new Vector2Int(
            item.quadrant.x>0?1:0,item.quadrant.y>0?1:0);
        static void SnapOutdoor(OutdoorProp item,Vector2Int half){
            var fine=item.offset-item.SnapOffset;
            item.cell=Vector2Int.FloorToInt((Vector2)half*.5f);
            item.quadrant=(half-item.cell*2)*2-Vector2Int.one;
            item.offset=fine+item.SnapOffset;
        }
        Vector2Int MoveSlot(OutdoorProp item,Vector2 point){
            var delta=point-boundaryStart;
            return item.quadrant==Vector2Int.zero?
                HalfCell((Vector2)item.cell+Vector2.one*.5f+delta):
                Slot(item)+Vector2Int.RoundToInt(delta*2);
        }
        bool FreeOutdoor(Vector2Int half,OutdoorProp ignore=null){
            var cell=Vector2Int.FloorToInt((Vector2)half*.5f);
            return draft.GardenRect.Contains(cell)&&draft.FindFloor(cell.x,cell.y)==null&&
                draft.outdoorProps?.Exists(p=>p!=null&&p!=ignore&&p.quadrant!=Vector2Int.zero&&Slot(p)==half)!=true;
        }
        void ApplyOutdoor(Vector2 point,OutdoorProp found=null){
            if(draft.activeStorey!=0)return;
            var items=draft.outdoorProps??(draft.outdoorProps=new List<OutdoorProp>());
            if(dragErase){
                if(found!=null){Change("Delete outdoor prop");items.Remove(found);ClearSelection();}
                return;
            }
            var half=HalfCell(point);
            if(found!=null){
                ReleaseMaterialInspector();ClearSelection();gardenSelection=found;
                var delta=Vector2Int.RoundToInt((point-boundaryStart)*2);
                if(propAction!=PropAction.Move||delta==Vector2Int.zero)return;
                half=MoveSlot(found,point);
            }else if(propAction!=PropAction.Place||!gardenBrush.prefab)return;
            if(!FreeOutdoor(half,found)){
                status="Choose a free half-metre position inside the plot.";return;
            }
            Change(found==null?"Place outdoor prop":"Move outdoor prop");
            var placed=found??gardenBrush.Copy();
            SnapOutdoor(placed,half);
            if(found==null)items.Add(placed);
            gardenSelection=placed;
            if(priorBrush!=null)PropMode(PropAction.Select);
        }
        void DrawOutdoorPreview(){
            if(draft.outdoorProps==null)return;
            foreach(var item in draft.outdoorProps){
                if(item==null||!item.prefab)continue;
                var root=item.prefab.transform;
                var matrix=GardenPose(item);
                var hidden=new HashSet<Renderer>();
                foreach(var group in root.GetComponentsInChildren<LODGroup>()){
                    var levels=group.GetLODs();
                    for(int k=1;k<levels.Length;k++)foreach(var r in levels[k].renderers)hidden.Add(r);
                }
                foreach(var mf in root.GetComponentsInChildren<MeshFilter>()){
                    var mr=mf.GetComponent<MeshRenderer>();
                    if(!mr||!mr.enabled||!mf.sharedMesh||hidden.Contains(mr))continue;
                    var pose=matrix*root.worldToLocalMatrix*mf.transform.localToWorldMatrix;
                    var mats=mr.sharedMaterials;
                    for(int k=0;k<Mathf.Min(mats.Length,mf.sharedMesh.subMeshCount);k++)
                        if(mats[k])PreviewMesh(mf.sharedMesh,pose,mats[k],k);
                }
            }
        }
    }
}
