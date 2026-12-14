using UnityEditor;
using UnityEngine;

namespace Aftermath.BuildingWorkshop.Editor
{
    public sealed partial class WorkshopWindow
    {
        [SerializeField] WallFace selectedFace;
        [SerializeField] bool showExterior;
        readonly System.Collections.Generic.List<(int level,WorkshopGeometry.Result geo)> otherStoreys=new System.Collections.Generic.List<(int,WorkshopGeometry.Result)>();
        readonly System.Collections.Generic.List<(int level,WorkshopGeometry.Part part)> previewRoofs=new System.Collections.Generic.List<(int,WorkshopGeometry.Part)>();
        static bool UpperTool(Tool t)=>t==Tool.Exterior||t==Tool.Party||t==Tool.Floor||t==Tool.Window||t==Tool.Door||t==Tool.Select||t==Tool.Erase||t==Tool.Paint;
        void DrawStoreyToolbar(){
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            GUILayout.Label("Storeys",EditorStyles.miniLabel,GUILayout.Width(48));
            for(int i=0;i<draft.StoreyCount;i++)if(GUILayout.Toggle(draft.activeStorey==i,i==0?"Ground":i==1?"First":i==2?"Second":"Level "+i,EditorStyles.toolbarButton)&&draft.activeStorey!=i){
                draft.activeStorey=i;ClearSelection();showExterior=false;rebuild=true;if(!UpperTool(tool)&&i>0)tool=Tool.Select;Repaint();
            }
            using(new EditorGUI.DisabledScope(draft.StoreyCount>=4||draft.FloorsAt(draft.StoreyCount-1).Count==0)){
                if(GUILayout.Button("+ Storey",EditorStyles.toolbarButton)){Change("Add upper storey");draft.AddStorey();draft.activeStorey=draft.StoreyCount-1;ClearSelection();showExterior=false;tool=Tool.Exterior;threeD=false;GUIUtility.ExitGUI();}
            }
            using(new EditorGUI.DisabledScope(draft.activeStorey==0||draft.activeStorey!=draft.StoreyCount-1)){
                if(GUILayout.Button("Remove top",EditorStyles.toolbarButton)&&EditorUtility.DisplayDialog("Remove upper storey","Remove the top storey and its exterior?","Remove","Cancel")){
                    Change("Remove upper storey");draft.upperStoreys.RemoveAt(draft.upperStoreys.Count-1);draft.activeStorey--;ClearSelection();GUIUtility.ExitGUI();
                }
            }
            GUILayout.FlexibleSpace();EditorGUILayout.EndHorizontal();
        }
        void DrawRoofSettings(){
            EditorGUILayout.Space();EditorGUILayout.LabelField("ROOF / STOREY",EditorStyles.boldLabel);
            EditorGUI.BeginChangeCheck();
            var type=(WorkshopRoofType)EditorGUILayout.EnumPopup("Roof type",draft.roofEnabled?draft.RoofType:WorkshopRoofType.None);
            var mat=(Material)EditorGUILayout.ObjectField("Roof material",draft.roofMaterial,typeof(Material),false);
            float angle=draft.RoofPitch;if(type!=WorkshopRoofType.None&&type!=WorkshopRoofType.Flat)angle=EditorGUILayout.Slider("Roof pitch",angle,5,60);
            bool floor=draft.RenderFloor;if(draft.activeStorey>0)floor=EditorGUILayout.Toggle("Render upper floor",floor);
            if(EditorGUI.EndChangeCheck()){
                Change("Edit storey roof");draft.RoofType=type;draft.roofEnabled=type!=WorkshopRoofType.None;draft.roofMaterial=mat;draft.RoofPitch=angle;
                if(draft.activeStorey>0)draft.upperStoreys[draft.activeStorey-1].renderFloor=floor;
            }
            if(GUILayout.Button("Preview entire exterior")){threeD=true;showExterior=true;tool=Tool.Select;rebuild=true;Repaint();}
            if(showExterior)EditorGUILayout.HelpBox("Exterior preview shows all baked storeys and roofs. Turn it off to edit the active storey.",MessageType.Info);
        }
        bool CanEditFootprint(Vector2Int start,Vector2Int end,bool erase){
            int level=draft.activeStorey;
            bool InRect(int x,int y)=>x>=Mathf.Min(start.x,end.x)&&x<=Mathf.Max(start.x,end.x)&&y>=Mathf.Min(start.y,end.y)&&y<=Mathf.Max(start.y,end.y);
            if(!erase&&level>0){
                for(int y=Mathf.Min(start.y,end.y);y<=Mathf.Max(start.y,end.y);y++)for(int x=Mathf.Min(start.x,end.x);x<=Mathf.Max(start.x,end.x);x++)if(!draft.ContainsCell(level-1,x,y)){status="Upper footprint cannot extend beyond the storey below.";return false;}
            }
            if(erase){
                if(level+1<draft.StoreyCount&&draft.FloorsAt(level+1).Exists(f=>InRect(f.x,f.y))){status="Remove the supported footprint above first.";return false;}
                if(level>0){
                    bool Remains(int x,int y)=>!InRect(x,y)&&draft.ContainsCell(level,x,y);
                    foreach(var w in draft.walls)if(!Remains(w.x,w.y)&&!Remains(w.x-(w.vertical?1:0),w.y-(w.vertical?0:1))){status="Remove the walls supported by these cells first.";return false;}
                }
            }return true;
        }
        void ReleaseStoreyPreview(){
            foreach(var item in otherStoreys)item.geo.Dispose();otherStoreys.Clear();
            foreach(var item in previewRoofs)item.part?.Dispose();previewRoofs.Clear();
        }
        void BuildStoreyPreview(){
            int active=draft.activeStorey;
            try{
                for(int i=0;i<draft.StoreyCount;i++){
                    if(i!=active&&(i<active||showExterior)){draft.activeStorey=i;otherStoreys.Add((i,WorkshopGeometry.Build(draft,draft.plaster,PreviewGroundMaterial)));}
                    if(showExterior){draft.activeStorey=i;var roof=WorkshopRoof.Build(draft,i);if(roof!=null)previewRoofs.Add((i,roof));}
                }
            }finally{draft.activeStorey=active;}
        }
        void DrawOtherStoreys(){
            Matrix4x4 Offset(int level)=>Matrix4x4.Translate(Vector3.back*((level-draft.activeStorey)*draft.wallHeight));
            void Draw(WorkshopGeometry.Part part,Matrix4x4 offset){
                if(part==null||part.mesh==null)return;
                for(int i=0;i<part.mesh.subMeshCount;i++)if(part.materials[i]!=null)preview.DrawMesh(part.mesh,offset*part.matrix,part.materials[i],i);
            }
            foreach(var item in otherStoreys){
                var offset=Offset(item.level);Draw(item.geo.shell,offset);Draw(item.geo.ground,offset);
                foreach(var part in item.geo.inserts)Draw(part,offset);
                foreach(var custom in item.geo.customs){
                    var root=custom.prefab.transform;var scale=root.localScale;scale.z*=custom.depthScale;
                    var matrix=offset*Matrix4x4.TRS(custom.position,custom.rotation,scale);
                    foreach(var mf in custom.prefab.GetComponentsInChildren<MeshFilter>(true)){
                        var mr=mf.GetComponent<MeshRenderer>();if(mf.sharedMesh==null||mr==null)continue;
                        var local=root.worldToLocalMatrix*mf.transform.localToWorldMatrix;var mats=mr.sharedMaterials;
                        for(int i=0;i<Mathf.Min(mf.sharedMesh.subMeshCount,mats.Length);i++)if(mats[i]!=null)preview.DrawMesh(mf.sharedMesh,matrix*local,mats[i],i);
                    }
                }
            }
            foreach(var item in previewRoofs)Draw(item.part,Offset(item.level));
        }


        void EditOpening3D(WorkshopGeometry.Pick pick,bool remove)
        {
            var w=draft.OpeningLeader(pick.wall);
            if(w==null){status="Choose a wall section.";return;}
            if(remove){
                if(w.kind==WallKind.Solid){status="Walls are erased in floor plan only.";return;}
                Change("Remove opening");WorkshopOpenings.Clear(draft,w);Select(w);selectedFace=pick.face;return;
            }
            var preset=CurrentOpening();
            var error=WorkshopOpenings.CanPlace(draft,w,preset.span);
            if(error!=null){status=error;return;}
            Change("Place 3D opening");
            var leader=WorkshopOpenings.Apply(draft,w,tool==Tool.Door?WallKind.Door:WallKind.Window,preset);
            leader.insertPrefab=openingPrefab;Select(leader);selectedFace=pick.face;
        }

        void DrawSelectionBrackets(Rect r,Vector3 pos,Quaternion rot,float aspect,float ortho,WorkshopGeometry.Pick hover)
        {
            if(Event.current.type!=EventType.Repaint)return;
            var inverse=Quaternion.Inverse(rot);
            Vector3 Project(Vector3 p){var q=inverse*(p-pos);return new Vector3(r.center.x+q.x/(ortho*aspect)*r.width*.5f,r.center.y-q.y/ortho*r.height*.5f,0);}
            void Brackets(WorkshopWall w,WallFace face,Color color){
                if(w==null)return;
                float side=(face==WallFace.A?1:-1)*draft.Thickness(w)*.5f;
                float span=draft.Span(w);
                var points=new[]{Project(WorkshopGeometry.FittedPoint(draft,w,0,side,0)),Project(WorkshopGeometry.FittedPoint(draft,w,span,side,0)),Project(WorkshopGeometry.FittedPoint(draft,w,span,side,draft.wallHeight)),Project(WorkshopGeometry.FittedPoint(draft,w,0,side,draft.wallHeight))};
                foreach(var pt in points)if(!r.Contains(new Vector2(pt.x,pt.y)))return;
                var old=Handles.color;Handles.color=color;
                for(int i=0;i<4;i++){
                    var a=points[i];var b=points[(i+3)%4]-a;var c=points[(i+1)%4]-a;
                    Handles.DrawAAPolyLine(1.5f,a+b.normalized*Mathf.Min(12,b.magnitude*.23f),a,a+c.normalized*Mathf.Min(12,c.magnitude*.23f));
                }
                Handles.color=old;
            }
            Handles.BeginGUI();
            try{
                var selected=SelectedWall;
                if(selected!=null)Brackets(selected,selectedFace,new Color(.48f,.76f,1f,.95f));
                var w=draft.OpeningLeader(hover.wall);
                if(w!=null&&w!=selected)Brackets(w,hover.face,new Color(1,1,1,.85f));
            }finally{Handles.EndGUI();}
        }
    }
}
