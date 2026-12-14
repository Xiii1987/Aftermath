using UnityEditor;
using UnityEngine;

namespace Aftermath.BuildingWorkshop.Editor
{
    public sealed partial class WorkshopWindow
    {
        [SerializeField] WallFace selectedFace;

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
