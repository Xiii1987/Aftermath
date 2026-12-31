using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Aftermath.Buildings;
using Aftermath.Prototype;

namespace Aftermath.BuildingWorkshop.Editor
{
    public sealed partial class WorkshopWindow
    {
        [SerializeField] bool showSurfaceMask=true;
        [SerializeField] UrbanSurfaceDefinition maskBrush;
        bool maskStroke;
        readonly List<Vector2Int> maskPreview=new List<Vector2Int>();
        Vector2Int lastMaskCell;
        bool MaskVisible=>draft.activeStorey==0&&(showSurfaceMask||tool==Tool.SurfaceMask);
        bool MaskCell(Vector2Int p)=>BuildingSurfaceMaskCell.Contains(p.x,p.y,draft.width,draft.depth);
        void DrawMaskControls(){
            GUILayout.Label("External surface mask",EditorStyles.boldLabel);
            bool rear=EditorGUILayout.Toggle("2 m rear garden strip",draft.rearGardenMask);
            if(rear!=draft.rearGardenMask){
                if(!rear&&(draft.boundaries.Exists(b=>b!=null&&(!new RectInt(0,0,draft.width+1,draft.depth+1).Contains(b.Start)||!new RectInt(0,0,draft.width+1,draft.depth+1).Contains(b.End)))||
                    draft.outdoorProps.Exists(p=>p!=null&&!new RectInt(0,0,draft.width,draft.depth).Contains(p.cell)))){
                    status="Remove rear-strip boundaries and props before disabling the strip.";
                }else{Change("Toggle rear garden strip");draft.rearGardenMask=rear;}
            }
            if(draft.rearGardenMask)EditorGUILayout.HelpBox("The green hatched rear strip belongs to the authored garden. Paint grass or planting surfaces and place fences and props there.",MessageType.Info);
            EditorGUILayout.HelpBox("Paint the striped two-tile margin. Left-drag paints; Shift-drag erases. Painted exterior cells fill with the chosen surface when connected to existing road pavement. Disconnected or unpainted ground, neighbouring plots and asphalt stay unchanged.",MessageType.Info);
            GUILayout.Label("Brush: "+(maskBrush==null?"No override":maskBrush.name));
            GUILayout.Label("Painted cells: "+(draft.surfaceMask==null?0:draft.surfaceMask.FindAll(c=>c!=null&&c.surface!=null).Count));
            if(GUILayout.Button("Clear mask")&&draft.surfaceMask!=null&&draft.surfaceMask.Count>0){
                Change("Clear external surface mask");draft.surfaceMask.Clear();
            }
        }
        void DrawMaskCatalogue(){
            GUILayout.Label("Hard ground surfaces",EditorStyles.boldLabel);
            if(GUILayout.Button("No override"))maskBrush=null;
            var lib=surfaceLibrary;if(lib==null)return;
            var items=new List<UrbanSurfaceDefinition>();
            void Add(UrbanSurfaceDefinition item){if(item!=null&&item!=lib.asphalt&&item!=lib.kerb&&(draft.rearGardenMask||!lib.AllowsVegetation(item)&&item!=lib.grass&&item!=lib.soil)&&!items.Contains(item))items.Add(item);}
            Add(lib.pavement);Add(lib.concrete);if(draft.rearGardenMask){Add(lib.grass);Add(lib.soil);}
            if(lib.additionalSurfaces!=null)foreach(var item in lib.additionalSurfaces)Add(item);
            items.RemoveAll(item=>!Matches(item.name));float size=TraySize;int columns=Mathf.Max(1,Mathf.FloorToInt(PaletteGridWidth/(size+10)));
            for(int i=0;i<items.Count;){GUILayout.BeginHorizontal();for(int j=0;j<columns&&i<items.Count;j++,i++){
                var item=items[i];var old=GUI.backgroundColor;if(item==maskBrush)GUI.backgroundColor=new Color(.45f,.8f,.65f);
                GUILayout.BeginVertical(GUILayout.Width(size+4));if(GUILayout.Button(item.texture==null?new GUIContent(item.name):new GUIContent(item.texture,item.name),GUILayout.Width(size),GUILayout.Height(size*.7f)))maskBrush=item;
                GUILayout.Label(item.name,EditorStyles.wordWrappedMiniLabel,GUILayout.Width(size));GUILayout.EndVertical();GUI.backgroundColor=old;
            }GUILayout.FlexibleSpace();GUILayout.EndHorizontal();}
            if(maskBrush!=null&&maskBrush.texture!=null){var rect=GUILayoutUtility.GetRect(100,90,GUILayout.ExpandWidth(true));if(Event.current.type==EventType.Repaint)GUI.DrawTexture(rect,maskBrush.texture,ScaleMode.ScaleToFit);}
        }
        void DrawMaskGrid(Rect b,float size,Rect outer){
            int m=BuildingSurfaceMaskCell.Margin;
            var cells=new Dictionary<Vector2Int,BuildingSurfaceMaskCell>();
            if(draft.surfaceMask!=null)foreach(var cell in draft.surfaceMask)if(cell!=null&&cell.surface!=null)cells[new Vector2Int(cell.x,cell.y)]=cell;
            var hover=GridPos(b,size,Event.current.mousePosition);var cursor=new Vector2Int(Mathf.FloorToInt(hover.x),Mathf.FloorToInt(hover.y));
            Handles.BeginGUI();
            var previous=Handles.color;
            for(int y=-m;y<draft.depth+m;y++)for(int x=-m;x<draft.width+m;x++){
                var p=new Vector2Int(x,y);if(!MaskCell(p))continue;
                var rect=new Rect(b.x+x*size,b.yMax-(y+1)*size,size,size);if(!rect.Overlaps(outer))continue;
                bool painted=cells.TryGetValue(p,out var cell);var style=painted?cell.surface:null;
                bool rear=draft.rearGardenMask&&BuildingSurfaceMaskCell.RearCell(x,y,draft.width,draft.depth,draft.roadFrontage);
                var color=painted?(style==null?new Color(.56f,.55f,.51f):style.placeholder):rear?new Color(.25f,.38f,.22f):new Color(.22f,.24f,.24f);
                EditorGUI.DrawRect(rect,color);
                if(painted&&style!=null&&style.texture!=null)GUI.DrawTexture(rect,style.texture,ScaleMode.StretchToFill);
                // Clipped diagonal hatch strokes; the building grid stays plain.
                Handles.color=new Color(.93f,.78f,.33f,painted?.16f:.10f);
                for(float k=-.75f;k<1;k+=.25f){
                    float ax=Mathf.Max(0,k),ay=Mathf.Max(0,-k),bx=Mathf.Min(1,k+1),by=Mathf.Min(1,1-k);
                    Handles.DrawLine(new Vector3(rect.x+ax*size,rect.y+ay*size),new Vector3(rect.x+bx*size,rect.y+by*size));
                }
                Handles.color=new Color(.82f,.72f,.44f,.24f);
                Handles.DrawLine(new Vector3(rect.x,rect.y),new Vector3(rect.xMax,rect.y));
                Handles.DrawLine(new Vector3(rect.x,rect.y),new Vector3(rect.x,rect.yMax));
                if(tool==Tool.SurfaceMask&&(maskStroke&&maskPreview.Contains(p)||cursor==p&&!OverlayContains(Event.current.mousePosition,outer)))
                    EditorGUI.DrawRect(rect,(layerErase||Event.current.shift)?new Color(1,.3f,.2f,.28f):new Color(.4f,.9f,.65f,.28f));
            }
            Handles.color=new Color(.89f,.76f,.42f,.8f);Handles.DrawAAPolyLine(2,new Vector3(b.x,b.y),new Vector3(b.xMax,b.y),new Vector3(b.xMax,b.yMax),new Vector3(b.x,b.yMax),new Vector3(b.x,b.y));
            Handles.color=previous;Handles.EndGUI();
        }
        void MaskInput(Vector2 gp,bool inside,int control){
            var ev=Event.current;var q=new Vector2Int(Mathf.FloorToInt(gp.x),Mathf.FloorToInt(gp.y));
            void Paint(Vector2Int p){
                if(!MaskCell(p))return;
                bool rear=draft.rearGardenMask&&draft.GardenRect.Contains(p);
                if(!dragErase&&!rear&&maskBrush&&surfaceLibrary&&surfaceLibrary.AllowsVegetation(maskBrush))return;
                if(maskStroke){if(!maskPreview.Contains(p))maskPreview.Add(p);return;}
                if(draft.surfaceMask==null)draft.surfaceMask=new List<BuildingSurfaceMaskCell>();
                draft.surfaceMask.RemoveAll(cell=>cell!=null&&cell.x==p.x&&cell.y==p.y);
                if(!dragErase&&maskBrush!=null)draft.surfaceMask.Add(new BuildingSurfaceMaskCell{x=p.x,y=p.y,surface=maskBrush});
            }
            if(ev.type==EventType.MouseDown&&ev.button==0&&inside&&MaskCell(q)){
                GUIUtility.keyboardControl=0;dragErase=layerErase||ev.shift;maskPreview.Clear();maskStroke=true;lastMaskCell=q;GUIUtility.hotControl=control;Paint(q);ev.Use();Repaint();
            }else if(maskStroke&&GUIUtility.hotControl==control&&ev.type==EventType.MouseDrag&&ev.button==0){
                if(inside){
                    // Interpolate fast drags to avoid skipped cells.
                    int steps=Mathf.Min(200,Mathf.Max(Mathf.Abs(q.x-lastMaskCell.x),Mathf.Abs(q.y-lastMaskCell.y)));
                    for(int i=1;i<=steps;i++){var pos=Vector2.Lerp(lastMaskCell,q,i/(float)steps);Paint(new Vector2Int(Mathf.RoundToInt(pos.x),Mathf.RoundToInt(pos.y)));}
                    lastMaskCell=q;
                }ev.Use();Repaint();
            }else if(maskStroke&&GUIUtility.hotControl==control&&ev.type==EventType.MouseUp&&ev.button==0){maskStroke=false;GUIUtility.hotControl=0;
                if(maskPreview.Count>0){
                    Change(dragErase?"Erase external surface mask":"Paint external surface mask");
                    foreach(var p in maskPreview)Paint(p);
                }
                maskPreview.Clear();ev.Use();Repaint();}
        }
    }
}
