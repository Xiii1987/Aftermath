using System;
using System.Collections.Generic;
using Aftermath.Buildings;
using UnityEditor;
using UnityEngine;

namespace Aftermath.BuildingWorkshop.Editor
{
    public sealed partial class WorkshopWindow
    {
        enum BoundaryAction { Draw, Select, Gate, Bollard }
        [SerializeField] BoundaryAction boundaryAction;
        [SerializeField] BoundaryStyle boundaryBrush;
        [SerializeField] bool preferTwoMetres, newGateOpen=true, newGateReverse;
        BoundaryStyle[] boundaryStyles=Array.Empty<BoundaryStyle>();
        int selectedBoundary=-1;
        Vector2 boundaryStart;
        bool boundaryShift;
        readonly HashSet<int> boundarySelection=new HashSet<int>();
        void ClearBoundarySelection(){boundarySelection.Clear();selectedBoundary=-1;}
        void SelectBoundaryRange(Vector2 end){
            if(!boundaryShift)ClearBoundarySelection();
            if((end-boundaryStart).sqrMagnitude<.01f){
                if(end.x<EditRect.xMin-.15f||end.y<EditRect.yMin-.15f||end.x>EditRect.xMax+.15f||end.y>EditRect.yMax+.15f)return;
                var item=BoundaryAt(dragEdge);var prop=BollardAt(dragCell);
                float dist=dragEdge.vertical?Mathf.Abs(end.x-dragEdge.x):Mathf.Abs(end.y-dragEdge.y);
                if(prop!=null&&(item==null||dist>.25f))item=prop;
                int index=Boundaries.IndexOf(item);
                if(index>=0&&!boundarySelection.Add(index))boundarySelection.Remove(index);
            }else{
                var lo=Vector2.Min(boundaryStart,end)-Vector2.one*.05f;
                var hi=Vector2.Max(boundaryStart,end)+Vector2.one*.05f;
                for(int i=0;i<Boundaries.Count;i++){
                    var panel=Boundaries[i];
                    if(panel==null||panel.kind!=BoundaryKind.Fence)continue;
                    Vector2 mid=((Vector2)panel.Start+panel.End)*.5f;
                    if(mid.x>=lo.x&&mid.x<=hi.x&&mid.y>=lo.y&&mid.y<=hi.y)boundarySelection.Add(i);
                }
            }
            selectedBoundary=-1;
            foreach(int i in boundarySelection)if(i<Boundaries.Count){selectedBoundary=i;break;}
            Repaint();
        }
        internal static Color FenceColour(FenceGroup group)=>group==FenceGroup.Rear?new Color(1,.78f,.08f):
            group==FenceGroup.Left?new Color(.15f,.48f,1):new Color(.73f,.28f,1);
        bool DrawFencePermissions(BuildingBoundary current){
            var fences=new List<BuildingBoundary>();
            if(boundarySelection.Count==0)fences.Add(current);
            else foreach(int i in boundarySelection)if(i<Boundaries.Count)fences.Add(Boundaries[i]);
            bool multiple=fences.Count>1;
            if(multiple)EditorGUILayout.LabelField(fences.Count+" boundaries selected");
            fences.RemoveAll(f=>f==null||f.kind!=BoundaryKind.Fence);
            if(fences.Count==0)return multiple;
            void Permission(string label,bool move){
                bool Read(BuildingBoundary f)=>move?f.expandable:f.extendable;
                bool first=Read(fences[0]);
                EditorGUI.showMixedValue=fences.Exists(f=>Read(f)!=first);
                EditorGUI.BeginChangeCheck();
                bool value=EditorGUILayout.Toggle(label,first);
                EditorGUI.showMixedValue=false;
                if(!EditorGUI.EndChangeCheck())return;
                Change("Edit fence expansion permissions");
                foreach(var f in fences)if(move)f.expandable=value;else f.extendable=value;
            }
            Permission("Expandable",true);
            Permission("Extendable",false);
            void Assign(FenceGroup group){
                if(!GUILayout.Button(group==FenceGroup.None?"Clear Fence Group":$"Set {group} Fence Group"))return;
                Change("Assign fence group");
                foreach(var fence in fences)fence.fenceGroup=group;
                Repaint();
            }
            Assign(FenceGroup.Rear);
            Assign(FenceGroup.Left);
            Assign(FenceGroup.Right);
            Assign(FenceGroup.None);
            EditorGUILayout.HelpBox("Mark rear fences Expandable to move them. Mark side ends Extendable to reach the new rear. Enable both on rear panels for angled joins. Set rear distance in Building Properties. Gates stay fixed.",MessageType.Info);
            return multiple;
        }
        List<BuildingBoundary> Boundaries=>draft.boundaries??(draft.boundaries=new List<BuildingBoundary>());
        BuildingBoundary SelectedBoundary=>selectedBoundary>=0&&selectedBoundary<Boundaries.Count?Boundaries[selectedBoundary]:null;

        void DrawBoundaryCatalogue(){
            if(boundaryStyles.Length==0){EditorGUILayout.HelpBox("Create a Boundary Style and assign your imported models. Refresh assets to find new styles.",MessageType.Info);return;}
            foreach(var style in boundaryStyles){
                if(style==null)continue;
                var model=boundaryAction==BoundaryAction.Gate?style.gateLeaf:boundaryAction==BoundaryAction.Bollard?style.bollard:style.panel!=null?style.panel:style.twoMetrePanel;
                var old=GUI.backgroundColor;if(style==boundaryBrush)GUI.backgroundColor=new Color(.45f,.8f,.65f);
                if(GUILayout.Button(new GUIContent(style.name,model!=null?AssetThumbnail(model):null,style.name),GUILayout.Height(48))){
                    boundaryBrush=style;Repaint();
                }
                TrackAssetHover(model,style.name,GUILayoutUtility.GetLastRect());
                GUI.backgroundColor=old;
            }
        }
        void DrawBoundaryControls(){
            var next=(BoundaryAction)SuiteNavigation.Row((int)boundaryAction,new[]{"Draw","Select","Gate","Bollard"},24);
            if(next!=boundaryAction){boundaryAction=next;layerErase=false;ClearBoundarySelection();}
            boundaryBrush=(BoundaryStyle)EditorGUILayout.ObjectField("Style",boundaryBrush,typeof(BoundaryStyle),false);
            if(boundaryBrush!=null&&GUILayout.Button("Inspect style"))Selection.activeObject=boundaryBrush;
            if(GUILayout.Button("Create new style")){
                WorkshopAssets.Folder(WorkshopAssets.Root+"/Boundaries");
                var path=EditorUtility.SaveFilePanelInProject("New boundary style","Boundary Style","asset","Create a reusable style",WorkshopAssets.Root+"/Boundaries");
                if(!string.IsNullOrEmpty(path)){
                    if(AssetDatabase.LoadMainAssetAtPath(path)!=null){status="Choose a new filename; existing styles are not overwritten.";}
                    else{
                        var style=CreateInstance<BoundaryStyle>();AssetDatabase.CreateAsset(style,path);AssetDatabase.SaveAssets();
                        boundaryBrush=style;Selection.activeObject=style;RefreshAssets();GUIUtility.ExitGUI();
                    }
                }
            }
            if(boundaryAction==BoundaryAction.Draw)preferTwoMetres=EditorGUILayout.Toggle("Prefer 2 m panels",preferTwoMetres);
            if(boundaryAction==BoundaryAction.Gate){newGateOpen=EditorGUILayout.Toggle("Gate open",newGateOpen);newGateReverse=EditorGUILayout.Toggle("Reverse swing",newGateReverse);}
            if(boundaryAction==BoundaryAction.Select)EditorGUILayout.HelpBox("Click or box-select fence centres. Shift-click toggles, Shift-drag adds.",MessageType.None);
            else GUILayout.Label("Floor plan: drag straight runs. Shift-drag or Erase removes complete modules. 2 m panels work on shared borders. Odd runs use the native 1 m panel, or a shortened 2 m panel if none is assigned.",EditorStyles.wordWrappedMiniLabel);
        }
        void DrawBoundaryInspector(){
            EditorGUILayout.LabelField("BOUNDARIES",EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Modules / gates / bollards",Boundaries.Count.ToString());
            if(threeD&&GUILayout.Button("Edit in floor plan"))threeD=false;
            var b=SelectedBoundary;
            if(b!=null&&DrawFencePermissions(b))return;
            var rotationStyle=b!=null?b.style:boundaryBrush;
            if(rotationStyle){
                float angle=EditorGUILayout.Slider("Style X rotation",rotationStyle.modelRotationX,-180,180);
                if(angle!=rotationStyle.modelRotationX){
                    Undo.RecordObject(rotationStyle,"Rotate boundary models");
                    rotationStyle.modelRotationX=angle;
                    EditorUtility.SetDirty(rotationStyle);
                    rebuild=true;Repaint();
                }
            }
            if(b==null){EditorGUILayout.HelpBox("Select a boundary to edit it.",MessageType.None);return;}
            EditorGUILayout.LabelField(b.kind+" at "+b.Start);
            EditorGUILayout.LabelField("Length",b.kind==BoundaryKind.Bollard?"Standalone":b.span+" m");
            if(b.UsesShortenedPanel)EditorGUILayout.HelpBox("Using the 2 m model at half width. Assign a native 1 m model to the style to replace it.",MessageType.Info);
            EditorGUI.BeginChangeCheck();
            var start=EditorGUILayout.Vector2IntField("Start",b.Start);
            bool vertical=b.kind==BoundaryKind.Bollard?b.vertical:EditorGUILayout.Toggle("North–south",b.vertical);
            var style=(BoundaryStyle)EditorGUILayout.ObjectField("Style",b.style,typeof(BoundaryStyle),false);
            bool open=b.open,reverse=b.reverseSwing,flip=b.flipDirection;
            if(b.kind==BoundaryKind.Fence)
                flip=EditorGUILayout.Toggle(new GUIContent("Flip Direction","Turn this panel 180° without moving its posts."),flip);
            if(b.kind==BoundaryKind.Gate){open=EditorGUILayout.Toggle("Open",open);reverse=EditorGUILayout.Toggle("Reverse swing",reverse);}
            if(EditorGUI.EndChangeCheck()){
                var copy=b.Copy();copy.x=start.x;copy.y=start.y;copy.vertical=vertical;copy.style=style;copy.open=open;copy.reverseSwing=reverse;copy.flipDirection=flip;
                var candidate=new List<BuildingBoundary>(Boundaries);candidate[selectedBoundary]=copy;
                if(AcceptBoundaries(candidate,"Edit boundary"))selectedBoundary=candidate.IndexOf(copy);
            }
            if(GUILayout.Button("Delete selected boundary")){
                var candidate=new List<BuildingBoundary>(Boundaries);candidate.RemoveAt(selectedBoundary);
                if(AcceptBoundaries(candidate,"Delete boundary"))selectedBoundary=-1;
            }
        }

        bool AcceptBoundaries(List<BuildingBoundary> next,string undo){
            string error=WorkshopBoundaryModels.Validate(draft,next,draft.width,draft.depth);
            if(error!=null&&!(next.Count<Boundaries.Count&&next.TrueForAll(b=>Boundaries.Contains(b)))){status=error;return false;}
            Change(undo);ClearBoundarySelection();draft.boundaries=next;status=error??undo;return true;
        }
        Edge BoundaryTarget(Vector2 point){
            var target=NearestEdge(point);
            if(boundaryAction!=BoundaryAction.Gate||BoundaryAt(target)!=null)return target;
            float best=.22f*.22f;
            foreach(var item in Boundaries){
                if(item==null||item.kind==BoundaryKind.Bollard)continue;
                Vector2 relative=point-(Vector2)item.Start;
                float along=Vector2.Dot(relative,item.Direction);
                float distance=(relative-(Vector2)item.Direction*Mathf.Clamp(along,0,item.span)).sqrMagnitude;
                if(distance>=best)continue;
                best=distance;
                int offset=Mathf.Clamp(Mathf.FloorToInt(along),0,item.span-1);
                var cell=item.Start+item.Direction*offset;
                target=new Edge{x=cell.x,y=cell.y,vertical=item.vertical,face=target.face};
            }
            return target;
        }
        BuildingBoundary BoundaryAt(Edge edge)=>Boundaries.Find(b=>b!=null&&b.Covers(edge.x,edge.y,edge.vertical));
        BuildingBoundary BollardAt(Vector2Int p)=>Boundaries.Find(b=>b!=null&&b.kind==BoundaryKind.Bollard&&b.Start==p);
        void ApplyBoundaryPlan(Vector2 p){
            if(draft.activeStorey!=0){status="Boundaries belong to the ground plot.";return;}
            var candidate=new List<BuildingBoundary>(Boundaries);
            if(boundaryAction==BoundaryAction.Bollard){
                var existing=BollardAt(dragCell);
                if(dragErase){if(existing!=null){candidate.Remove(existing);if(AcceptBoundaries(candidate,"Erase bollard"))selectedBoundary=-1;}return;}
                if(existing!=null){selectedBoundary=Boundaries.IndexOf(existing);return;}
                if(boundaryBrush==null||boundaryBrush.bollard==null){status="Choose a style with a bollard model.";return;}
                var prop=new BuildingBoundary{x=dragCell.x,y=dragCell.y,kind=BoundaryKind.Bollard,style=boundaryBrush};
                candidate.Add(prop);if(AcceptBoundaries(candidate,"Place bollard"))selectedBoundary=candidate.IndexOf(prop);return;
            }
            var run=new List<Edge>(Run(dragEdge,p));
            if(dragErase){
                foreach(var edge in run){var found=BoundaryAt(edge);if(found!=null)candidate.Remove(found);}
                if(candidate.Count!=Boundaries.Count&&AcceptBoundaries(candidate,"Erase boundary run"))selectedBoundary=-1;return;
            }
            if(boundaryAction==BoundaryAction.Select){SelectBoundaryRange(p);return;}
            if(boundaryAction==BoundaryAction.Gate){
                var edge=dragEdge;var existing=BoundaryAt(edge);
                var style=boundaryBrush!=null&&boundaryBrush.gateLeaf?boundaryBrush:existing?.style;
                var gate=new BuildingBoundary{x=edge.x,y=edge.y,vertical=edge.vertical,kind=BoundaryKind.Gate,
                    style=style,open=newGateOpen,reverseSwing=newGateReverse};
                var error=BuildingBoundary.ReplaceWithGate(candidate,gate);
                if(error!=null){status=error;return;}
                if(AcceptBoundaries(candidate,"Place gate"))selectedBoundary=candidate.IndexOf(gate);return;
            }
            if(boundaryBrush==null){status="Choose a boundary style.";return;}
            BuildingBoundary last=null;
            for(int i=0;i<run.Count;i++){
                var edge=run[i];if(BoundaryAt(edge)!=null)continue;
                var b=new BuildingBoundary{x=edge.x,y=edge.y,vertical=edge.vertical,style=boundaryBrush};
                if((preferTwoMetres||boundaryBrush.panel==null)&&boundaryBrush.twoMetrePanel!=null&&
                    i+1<run.Count&&BoundaryAt(run[i+1])==null){b.span=2;i++;}
                candidate.Add(b);last=b;
            }
            if(last!=null&&AcceptBoundaries(candidate,"Draw boundary run"))selectedBoundary=candidate.IndexOf(last);
        }

        void DrawBoundaryPlan(Rect b,float size,Rect outer){
            if(draft.activeStorey!=0)return;
            for(int index=0;index<Boundaries.Count;index++){
                var item=Boundaries[index];
                if(item==null)continue;var tint=item.kind==BoundaryKind.Gate?(item.open?Color.green:new Color(1,.6f,.2f)):new Color(.74f,.55f,.27f);
                if(tool==Tool.Boundaries&&(item==SelectedBoundary||boundarySelection.Contains(index)))tint=Color.cyan;
                Handles.color=tint;
                if(item.kind==BoundaryKind.Bollard){Handles.DrawSolidDisc(PlanPos(b,size,item.x+.5f,item.y+.5f),Vector3.forward,Mathf.Max(3,size*.15f));continue;}
                var a=PlanPos(b,size,item.x,item.y);var z=PlanPos(b,size,item.End.x,item.End.y);
                if(item.kind==BoundaryKind.Fence&&item.fenceGroup!=FenceGroup.None){
                    if(tint==Color.cyan)Handles.DrawAAPolyLine(8,a,z);
                    Handles.color=FenceColour(item.fenceGroup);
                }
                Handles.DrawAAPolyLine(4,a,z);Handles.DrawSolidDisc(a,Vector3.forward,3);Handles.DrawSolidDisc(z,Vector3.forward,3);
                if(item.kind==BoundaryKind.Gate&&item.open){
                    Handles.color=new Color(.2f,.9f,.3f,.9f);var direction=z-a;
                    var turn=new Vector2(-direction.y,direction.x)*(item.reverseSwing?1:-1);
                    Handles.DrawAAPolyLine(2,a,a+turn*.9f);
                }
            }
            var ev=Event.current;
            if(tool!=Tool.Boundaries||(!dragging&&(!b.Contains(ev.mousePosition)||OverlayContains(ev.mousePosition,outer))))return;
            var gp=GridPos(b,size,ev.mousePosition);
            if(dragging&&boundaryAction==BoundaryAction.Select&&!dragErase){
                var start=PlanPos(b,size,boundaryStart.x,boundaryStart.y);
                var end=ev.mousePosition;
                Handles.DrawSolidRectangleWithOutline(new Vector3[]{start,new Vector2(start.x,end.y),end,new Vector2(end.x,start.y)},new Color(0,1,1,.12f),Color.cyan);
                return;
            }
            Handles.color=dragErase&&dragging||(ev.shift&&boundaryAction!=BoundaryAction.Select)||layerErase?new Color(1,.3f,.2f):Color.cyan;
            if(boundaryAction==BoundaryAction.Bollard){var cell=Cell(gp);Handles.DrawWireDisc(PlanPos(b,size,cell.x+.5f,cell.y+.5f),Vector3.forward,Mathf.Max(3,size*.18f));return;}
            var edge=dragging?dragEdge:BoundaryTarget(gp);
            foreach(var item in boundaryAction==BoundaryAction.Gate&&!dragErase?new[]{edge}:Run(edge,gp)){
                var a=PlanPos(b,size,item.x,item.y);var z=PlanPos(b,size,item.x+(item.vertical?0:1),item.y+(item.vertical?1:0));
                Handles.DrawAAPolyLine(2,a,z);
                if(boundaryAction!=BoundaryAction.Draw&&!dragErase)break;
            }
        }
        void DrawBoundaryPreview(){
            var offset=Matrix4x4.Translate(Vector3.forward*draft.activeStorey*draft.wallHeight);
            foreach(var part in WorkshopBoundaryModels.Parts(draft)){
                MaterialPropertyBlock colours=null;
                if(tool==Tool.Boundaries&&part.group!=FenceGroup.None){
                    colours=new MaterialPropertyBlock();
                    colours.SetColor("_BaseColor",FenceColour(part.group));
                    colours.SetColor("_Color",FenceColour(part.group));
                }
                var root=part.model.transform;var matrix=offset*part.Matrix;
                foreach(var mf in part.model.GetComponentsInChildren<MeshFilter>(false)){
                    var renderer=mf.GetComponent<MeshRenderer>();if(renderer==null||!renderer.enabled||mf.sharedMesh==null)continue;
                    var local=root.worldToLocalMatrix*mf.transform.localToWorldMatrix;var mats=renderer.sharedMaterials;
                    for(int i=0;i<Mathf.Min(mats.Length,mf.sharedMesh.subMeshCount);i++)if(mats[i]!=null)preview.DrawMesh(mf.sharedMesh,matrix*local,mats[i],i,colours);
                }
            }
        }
    }
}
