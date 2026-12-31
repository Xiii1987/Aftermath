using UnityEditor;
using UnityEngine;
using Aftermath.Buildings;
using System.Collections.Generic;

namespace Aftermath.BuildingWorkshop.Editor
{
    public sealed partial class WorkshopWindow
    {
        int selectedPropX=-1,selectedPropY=-1;
        int anchorSlot=1;
        WorkshopPlotItem FindProp(int x,int y)=>draft.plotItems.Find(p=>p!=null&&p.piece!=null&&p.piece.layer==BuildingLayer.Props&&p.x==x&&p.y==y);
        WorkshopPlotItem SelectedProp=>draft==null?null:FindProp(selectedPropX,selectedPropY);
        WorkshopAnchor SelectedAttachment=>draft!=null&&selectedAnchor>=0&&selectedAnchor<draft.anchors.Count?draft.anchors[selectedAnchor]:null;
        void SelectProp(WorkshopPlotItem p){ClearSelection();selectedPropX=p.x;selectedPropY=p.y;}
        void SelectAnchor(WorkshopAnchor a){ClearSelection();selectedAnchor=draft.anchors.IndexOf(a);}
        void RemoveProp(WorkshopPlotItem p){Change("Erase furniture");draft.plotItems.Remove(p);ClearSelection();}
        void RemoveAnchor(WorkshopAnchor a){Change("Erase attachment");draft.anchors.Remove(a);ClearSelection();}
        float AnchorHeight=>draft.wallHeight*(anchorSlot==0?1f/3:anchorSlot==1?.5f:2f/3);
        void PlaceAnchor(WorkshopGeometry.Pick pick,Vector3 hit){
            if(attachmentBrush==null){status="Select an attachment asset from the catalogue first.";return;}
            if(pick.wall==null||pick.cap){status="Choose a wall face.";return;}
            var w=pick.wall;
            int segment=Mathf.Clamp(Mathf.FloorToInt(w.vertical?hit.y-w.y:hit.x-w.x),0,draft.Span(w)-1);
            w=draft.FindWall(w.x+(w.vertical?0:segment),w.y+(w.vertical?segment:0),w.vertical)??w;
            var existing=draft.anchors.Find(a=>a.x==w.x&&a.y==w.y&&a.vertical==w.vertical&&a.face==pick.face&&Mathf.Abs(a.height-AnchorHeight)<.02f);
            if(existing!=null){SelectAnchor(existing);return;}
            Change("Place wall attachment");
            var anchor=new WorkshopAnchor{x=w.x,y=w.y,vertical=w.vertical,face=pick.face,height=AnchorHeight,prefab=attachmentBrush};
            draft.anchors.Add(anchor);SelectAnchor(anchor);
        }
        Vector3 ProjectPreview(Vector3 p,Rect r,Vector3 pos,Quaternion rot,float aspect,float ortho){
            var q=Quaternion.Inverse(rot)*(p-pos);
            return new Vector3(r.center.x+q.x/(ortho*aspect)*r.width*.5f,r.center.y-q.y/ortho*r.height*.5f,q.z);
        }
        bool TryPick(Ray ray,Rect r,Vector3 pos,Quaternion rot,float aspect,float ortho,out WorkshopGeometry.Pick pick,out Vector3 hit){
            float depth;bool found=tool==Tool.Paint||selectOnly&&!ObjectLayer?PaintRay(ray,out pick,out depth):geometry.Raycast(ray,out pick,out depth);hit=found?ray.GetPoint(depth):Vector3.zero;
            foreach(var level in otherStoreys){var delta=Vector3.back*((level.level-draft.activeStorey)*draft.wallHeight);if(level.geo.Raycast(new Ray(ray.origin-delta,ray.direction),out _,out float otherDepth)&&otherDepth<depth-.002f){pick=default;hit=Vector3.zero;return false;}}
            if(!Visible(Tool.Anchor)||tool!=Tool.Select&&tool!=Tool.Erase&&tool!=Tool.Anchor)return found;
            float best=18;
            foreach(var a in draft.anchors){
                var point=WorkshopGeometry.AttachmentPosition(draft,a);
                var p=ProjectPreview(point,r,pos,rot,aspect,ortho);
                if(p.z<preview.camera.nearClipPlane)continue;
                float distance=Vector2.Distance(new Vector2(p.x,p.y),Event.current.mousePosition);
                // Prevent selecting markers through an unrelated foreground surface.
                if(distance>=best||found&&p.z-preview.camera.nearClipPlane>depth+.18f)continue;
                best=distance;pick=new WorkshopGeometry.Pick{anchor=a};hit=point;found=true;
            }
            return found;
        }
        void FocusSelection(){
            Vector3 target;
            if(gardenSelection!=null&&tool==Tool.Outdoor&&gardenSelection.prefab)target=GardenPose(gardenSelection).MultiplyPoint3x4(ModelBox(gardenSelection.prefab).center);
            else if(SelectedAttachment!=null)target=WorkshopGeometry.AttachmentPosition(draft,SelectedAttachment);
            else if(SelectedProp!=null)target=WorkshopGeometry.PropPosition(SelectedProp)+Vector3.back*WorkshopGeometry.PropHeight(SelectedProp)*.5f;
            else if(SelectedWall!=null)target=WorkshopGeometry.FittedPoint(draft,SelectedWall,draft.Span(SelectedWall)*.5f+SelectedWall.openingAlignment,0,draft.wallHeight*.5f);
            else if(SelectedFloor!=null)target=new Vector3(SelectedFloor.x+.5f,SelectedFloor.y+.5f,0);
            else {previewPan=Vector3.zero;zoom=1;previewCut=0;Repaint();return;}
            var center=new Vector3(draft.width*.5f,draft.depth*.5f,draft.wallHeight*(draft.activeStorey-(draft.StoreyCount-1)*.5f)-draft.wallHeight*.3f);
            if(HasCompanion)center+=CompanionOffset()*.5f;
            previewPan=target-center;zoom=Mathf.Clamp(3/Mathf.Max(1,PreviewExtent()),.2f,1);previewCut=0;Repaint();
        }
        void DrawSelectedOpening(WorkshopWall w){
            WorkshopGeometry.Opening(draft,w,0,draft.Span(w),out float l,out float r,out float low,out float high);
            EditorGUI.BeginChangeCheck();
            float width=SuiteNavigation.Slider("Opening width",r-l,.1f,draft.Span(w));
            float sill=w.kind==WallKind.Door?0:SuiteNavigation.Slider("Sill",low,0,draft.wallHeight-.15f);
            float height=SuiteNavigation.Slider("Opening height",high-low,.1f,Mathf.Max(.1f,draft.OpeningCeiling-sill));
            var rotation=w.insertPrefab!=null?EditorGUILayout.Vector3Field("Model rotation offset",w.openingRotation):w.openingRotation;
            if(EditorGUI.EndChangeCheck()){var error=WorkshopOpenings.CanPosition(draft,w,draft.Span(w),width,w.openingAlignment,height+sill);if(error!=null){status=error;return;}Change("Resize opening");w.openingWidth=width;w.openingHeight=height;w.openingSill=sill;w.openingRotation=rotation;}
            if(GUILayout.Button("Restore solid wall")){Change("Remove opening");WorkshopOpenings.Clear(draft,w);}
        }
        void DrawAttachments(int level,Matrix4x4 offset){if(!Visible(Tool.Anchor))return;
            int old=draft.activeStorey;draft.activeStorey=level;
            try{
                foreach(var a in draft.anchors){
                    if(a.prefab==null||draft.FindWall(a.x,a.y,a.vertical)==null)continue;
                    var root=a.prefab.transform;var matrix=offset*WorkshopGeometry.AttachmentMatrix(draft,a);
                    foreach(var mf in a.prefab.GetComponentsInChildren<MeshFilter>(true)){
                        var mr=mf.GetComponent<MeshRenderer>();if(mf.sharedMesh==null||mr==null)continue;
                        var local=root.worldToLocalMatrix*mf.transform.localToWorldMatrix;var mats=mr.sharedMaterials;
                        for(int i=0;i<Mathf.Min(mf.sharedMesh.subMeshCount,mats.Length);i++)if(mats[i]!=null)PreviewMesh(mf.sharedMesh,matrix*local,level==old?mats[i]:InactiveMaterial(mats[i]),i);
                    }
                }
            }finally{draft.activeStorey=old;}
        }
        void DrawObjectFeedback(Rect r,Vector3 pos,Quaternion rot,float aspect,float ortho,WorkshopGeometry.Pick hover){
            Handles.BeginGUI();var old=Handles.color;
            try{
                Vector3 Project(Vector3 p)=>ProjectPreview(p,r,pos,rot,aspect,ortho);
                void Marker(Vector3 p,Color c,float radius){
                    var q=Project(p);if(q.z<preview.camera.nearClipPlane||!r.Contains(new Vector2(q.x,q.y)))return;q.z=0;
                    Handles.color=c;Handles.DrawSolidDisc(q,Vector3.forward,radius);
                }
                if(Visible(Tool.Anchor)&&(tool==Tool.Anchor||tool==Tool.Select||tool==Tool.Erase)){
                    foreach(var a in draft.anchors){
                        var point=WorkshopGeometry.AttachmentPosition(draft,a);var screen=Project(point);
                        var ray=new Ray(pos+rot*new Vector3((screen.x-r.center.x)*2*ortho*aspect/r.width,(r.center.y-screen.y)*2*ortho/r.height,preview.camera.nearClipPlane),rot*Vector3.forward);
                        if(geometry.Raycast(ray,out var occluder,out var depth)&&occluder.anchor!=a&&screen.z-preview.camera.nearClipPlane>depth+.12f)continue;
                        Marker(point,a==hover.anchor&&tool==Tool.Erase?Color.red:a==SelectedAttachment?Color.cyan:new Color(.7f,.85f,1,.85f),a==SelectedAttachment?10:6);
                    }
                    if(!Selecting&&tool==Tool.Anchor&&attachmentBrush!=null&&hover.wall!=null&&!hover.cap){
                        var w=hover.wall;Marker(WorkshopGeometry.AnchorPosition(draft,w,hover.face,.5f,AnchorHeight),new Color(.3f,1,.7f),5);
                    }
                }
                var prop=hover.prop??SelectedProp;
                if(prop!=null){
                    var points=new List<Vector3>();
                    foreach(var t in geometry.picks)if(t.pick.prop==prop){points.Add(Project(t.a));points.Add(Project(t.b));points.Add(Project(t.c));}
                    if(points.Count>0){
                        float l=float.PositiveInfinity,b=float.PositiveInfinity,rr=float.NegativeInfinity,top=float.NegativeInfinity;
                        foreach(var p in points){l=Mathf.Min(l,p.x);rr=Mathf.Max(rr,p.x);b=Mathf.Min(b,p.y);top=Mathf.Max(top,p.y);}
                        var rect=Rect.MinMaxRect(Mathf.Max(l,r.x),Mathf.Max(b,r.y),Mathf.Min(rr,r.xMax),Mathf.Min(top,r.yMax));
                        if(rect.width>0&&rect.height>0){
                            var c=tool==Tool.Erase&&hover.prop!=null?new Color(1,.3f,.25f):prop==SelectedProp?Color.cyan:Color.white;
                            EditorGUI.DrawRect(rect,new Color(c.r,c.g,c.b,.10f));Handles.color=c;
                            foreach(var corner in new[]{new Vector2(rect.xMin,rect.yMin),new Vector2(rect.xMax,rect.yMin),new Vector2(rect.xMax,rect.yMax),new Vector2(rect.xMin,rect.yMax)}){
                                var dx=corner.x==rect.xMin?1:-1;var dy=corner.y==rect.yMin?1:-1;
                                Handles.DrawAAPolyLine(1.5f,corner+Vector2.right*dx*9,corner,corner+Vector2.up*dy*9);
                            }
                        }
                    }
                }
            }finally{Handles.color=old;Handles.EndGUI();}
        }
        bool DrawContextInspector(){
            var p=SelectedProp;var a=SelectedAttachment;
            if(p==null&&a==null)return false;
            if(GUILayout.Button("Building properties")){OpenBuilding();GUIUtility.ExitGUI();return true;}
            if(p!=null){
                EditorGUILayout.LabelField("FURNITURE",EditorStyles.boldLabel);
                EditorGUILayout.LabelField(p.piece.Label);
                EditorGUI.BeginChangeCheck();
                var cell=EditorGUILayout.Vector2IntField("Grid cell",new Vector2Int(p.x,p.y));
                int rotation=SuiteNavigation.IntSlider("Grid rotation",p.rotation,0,3);
                var offset=EditorGUILayout.Vector3Field("Position offset",p.offset);
                var visualRotation=EditorGUILayout.Vector3Field("Rotation offset",p.visualRotation);
                var scale=EditorGUILayout.Vector3Field("Scale",WorkshopGeometry.SafeScale(p.visualScale));
                var prefab=(GameObject)EditorGUILayout.ObjectField("Model",p.prefab,typeof(GameObject),false);
                if(EditorGUI.EndChangeCheck()){
                    var occupied=FindProp(cell.x,cell.y);
                    if(cell.x<0||cell.y<0||cell.x>=draft.width||cell.y>=draft.depth||occupied!=null&&occupied!=p){status="Choose an empty cell inside the plot.";return true;}
                    if(!FurnitureFits(p,cell,rotation,prefab))return true;
                Change("Edit furniture");p.x=cell.x;p.y=cell.y;p.rotation=rotation;p.offset=offset;p.visualRotation=visualRotation;p.visualScale=scale;p.prefab=prefab;SelectProp(p);
                }
                EditorGUILayout.HelpBox("Loot settings will be added here later.",MessageType.Info);
                if(GUILayout.Button("Browse furniture assets")){tool=Tool.Props;roofPalette=0;replaceFurniture=true;propPrefab=p.prefab;plotBrush=p.piece;}
                if(GUILayout.Button("Remove furniture"))RemoveProp(p);
            }else{
                EditorGUILayout.LabelField("WALL ATTACHMENT",EditorStyles.boldLabel);
                EditorGUI.BeginChangeCheck();
                string label=EditorGUILayout.TextField("Name",a.label);
                var location=EditorGUILayout.Vector2IntField("Wall origin",new Vector2Int(a.x,a.y));
                bool vertical=EditorGUILayout.Toggle("North–south",a.vertical);
                var face=(WallFace)EditorGUILayout.EnumPopup("Wall face",a.face);
                var prefab=(GameObject)EditorGUILayout.ObjectField("Model",a.prefab,typeof(GameObject),false);
                if(GUILayout.Button("Browse attachment assets")){tool=Tool.Anchor;roofPalette=0;replaceAttachment=true;attachmentBrush=a.prefab;ReleaseMaterialInspector();}
                float along=SuiteNavigation.Slider("Along wall",a.along,0,1);
                float h=SuiteNavigation.Slider("Height",a.height,0,draft.wallHeight);
                var offset=EditorGUILayout.Vector3Field("Position offset",a.offset);
                var rotation=EditorGUILayout.Vector3Field("Rotation",a.rotation);
                var scale=EditorGUILayout.Vector3Field("Scale",WorkshopGeometry.SafeScale(a.scale));
                if(EditorGUI.EndChangeCheck()){if(draft.FindWall(location.x,location.y,vertical)==null){status="Choose an existing wall.";return true;}
                    Change("Edit wall attachment");a.x=location.x;a.y=location.y;a.vertical=vertical;a.face=face;a.label=label;a.prefab=prefab;a.along=along;a.height=h;a.offset=offset;a.rotation=rotation;a.scale=scale;}
                if(GUILayout.Button("Remove attachment"))RemoveAnchor(a);
            }
            return true;
        }
    }
}
