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
        void ResetOutdoor(){gardenSelection=null;gardenBrush=new OutdoorProp();}
        void ChooseOutdoor(GameObject asset){
            selectOnly=false;gardenSelection=null;gardenBrush=new OutdoorProp{prefab=asset};layerErase=false;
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
            GUILayout.Label(layerErase?"ERASE • Click a prop to remove it.":selectOnly?"SELECT • Click a prop to inspect it.":!gardenBrush.prefab&&gardenSelection!=null?"MOVE • Drag the prop to a free position.":"PLACE • Choose a prop, then click a free half-metre position.",EditorStyles.wordWrappedMiniLabel);
            if(gardenSelection!=null){
                GUILayout.Label("Selected cell "+gardenSelection.cell);
                if(Selecting&&GUILayout.Button("Move • drag in view")){
                    selectOnly=false;gardenBrush=new OutdoorProp();
                }
            }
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
                if(GUILayout.Button("Clear selection")){gardenSelection=null;selectOnly=false;layerErase=false;}
            }
        }
        static Vector2Int HalfCell(Vector2 point)=>Vector2Int.FloorToInt(point*2);
        static Vector2Int Slot(OutdoorProp item)=>item.cell*2+new Vector2Int(
            item.quadrant.x>0?1:0,item.quadrant.y>0?1:0);
        static void SnapOutdoor(OutdoorProp item,Vector2Int half){
            var fine=item.offset-item.SnapOffset;
            item.cell=half/2;
            item.quadrant=(half-item.cell*2)*2-Vector2Int.one;
            item.offset=fine+item.SnapOffset;
        }
        Vector2Int MoveSlot(OutdoorProp item,Vector2 point){
            var delta=point-boundaryStart;
            return item.quadrant==Vector2Int.zero?
                HalfCell((Vector2)item.cell+Vector2.one*.5f+delta):
                Slot(item)+Vector2Int.RoundToInt(delta*2);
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
                if(Selecting||delta==Vector2Int.zero)return;
                half=MoveSlot(found,point);
            }else if(Selecting||!gardenBrush.prefab)return;
            var end=half/2;
            if(half.x<0||half.y<0||!InsidePlot(end)||draft.FindFloor(end.x,end.y)!=null||
                items.Exists(p=>p!=null&&p!=found&&p.quadrant!=Vector2Int.zero&&Slot(p)==half)){
                status="Choose a free half-metre position inside the plot.";return;
            }
            Change(found==null?"Place outdoor prop":"Move outdoor prop");
            var placed=found??gardenBrush.Copy();
            SnapOutdoor(placed,half);
            if(found==null)items.Add(placed);
            gardenSelection=placed;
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
                        if(mats[k])preview.DrawMesh(mf.sharedMesh,pose,mats[k],k);
                }
            }
        }
    }
}
