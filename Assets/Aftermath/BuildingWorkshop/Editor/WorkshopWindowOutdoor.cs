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
            GUILayout.Label(layerErase?"ERASE • Click a prop to remove it.":selectOnly?"SELECT • Drag a selected prop to move it.":"PLACE • Choose a prop, then click a free cell.",EditorStyles.wordWrappedMiniLabel);
            if(gardenSelection!=null)GUILayout.Label("Selected cell "+gardenSelection.cell);
            if(item.prefab){
                GUILayout.Label(item.prefab.name,EditorStyles.boldLabel);
                EditorGUI.BeginChangeCheck();
                var mode=(OutdoorProp.Placement)EditorGUILayout.EnumPopup("Placement",item.placement);
                var offset=EditorGUILayout.Vector2Field("Grid offset (m)",item.offset);
                offset=Vector2.Max(-Vector2.one*.5f,Vector2.Min(Vector2.one*.5f,offset));
                var rotation=EditorGUILayout.Vector3Field("Model rotation offset",item.rotation);
                var random=EditorGUILayout.Toggle("Random Y rotation",item.randomYaw);
                if(EditorGUI.EndChangeCheck()){
                    if(gardenSelection!=null)Change("Edit outdoor prop");
                    item.placement=mode;item.offset=offset;item.rotation=rotation;item.randomYaw=random;
                }
                if(gardenSelection!=null&&GUILayout.Button("Delete prop")){
                    Change("Delete outdoor prop");draft.outdoorProps.Remove(item);gardenSelection=null;
                }
                if(GUILayout.Button("Clear selection")){gardenSelection=null;selectOnly=false;layerErase=false;}
            }
        }
        void ApplyOutdoor(Vector2Int end){
            if(draft.activeStorey!=0)return;
            var items=draft.outdoorProps??(draft.outdoorProps=new List<OutdoorProp>());
            var found=items.Find(p=>p!=null&&p.cell==dragCell);
            if(dragErase){
                if(found!=null){Change("Delete outdoor prop");items.Remove(found);gardenSelection=null;}
                return;
            }
            if(found!=null)gardenSelection=found;
            if(found!=null&&end==dragCell)return;
            if(items.Exists(p=>p!=null&&p.cell==end)||draft.FindFloor(end.x,end.y)!=null){
                status="Choose a free outdoor cell.";return;
            }
            if(found!=null){Change("Move outdoor prop");found.cell=end;}
            else if(gardenBrush.prefab){
                Change("Place outdoor prop");var placed=gardenBrush.Copy();placed.cell=end;
                items.Add(placed);gardenSelection=placed;
            }else gardenSelection=null;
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
