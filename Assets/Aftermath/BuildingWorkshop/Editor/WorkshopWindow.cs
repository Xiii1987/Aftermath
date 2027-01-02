using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Aftermath.Buildings;
using Object=UnityEngine.Object;
namespace Aftermath.BuildingWorkshop.Editor
{
    public sealed partial class WorkshopWindow : EditorWindow
    {
        enum Tool { Select, Exterior, Interior, Door, Window, Floor, Paint, Anchor, Entrance, Erase, Access, Ground, Props, Roof, Party, SurfaceMask, Corner, Boundaries, Outdoor }
        [SerializeField] WorkshopDesign draft,source;
        [SerializeField] Tool tool=Tool.Exterior;
        [SerializeField] bool threeD,eraseFloor,collider;
        [SerializeField] int newWidth=8,newDepth=10,selectedX=-1,selectedY=-1,selectedAnchor=-1;
        [SerializeField] bool selectedVertical,selectedFloor;
        [SerializeField] Material brush;
        [SerializeField] BuildingPiece plotBrush;
        [SerializeField] GameObject propPrefab;
        [SerializeField] int propRotation;
        [SerializeField] bool allocationOpen=true;
        [SerializeField] float pitch=-60,yaw=-30,zoom=1;
        [SerializeField] Vector2 scrollLeft,scrollRight;
        [SerializeField] bool dirty;
        string status="Create a design or load a saved one.";
        PreviewRenderUtility preview;WorkshopGeometry.Result geometry;bool rebuild=true;
        Texture lastValidPreview;
        string previewGeometryError;
        bool dragging;int dragControl;Vector2Int dragCell;Edge dragEdge;WallFace dragFace;
        struct Edge {internal int x,y;internal bool vertical;internal WallFace face;}
        public static void Open(){Navigate(Page.Workshop);}
        void OnEnable(){titleContent=new GUIContent("Aftermath Suite");minSize=new Vector2(850,550);wantsMouseMove=true;wantsMouseEnterLeaveWindow=true;Undo.undoRedoPerformed+=OnUndo;saveChangesMessage="Save changed Suite drafts before closing? Materials are saved as new copies.";hasUnsavedChanges=dirty||(lab&&lab.Modified);rebuild=true;}
        void OnDisable(){interfaceDesigner?.Dispose();interfaceDesigner=null;ReleaseStylePreview();if(masonryOpen)RestoreWallStyle();if(StyleOpen){if(pendingStyle&&!EditorUtility.IsPersistent(pendingStyle))DestroyImmediate(pendingStyle);pendingStyle=null;masonryOpen=false;styleWall=null;ClearDetailMaterialPicker();}EndStroke();ReleaseCompanion();if(characterLab)characterLab.PausePreview();ReleasePropPreview();ReleaseLightingEditors();ReleaseStoreyPreview();Undo.undoRedoPerformed-=OnUndo;geometry?.Dispose();geometry=null;lastValidPreview=null;previewGeometryError=null;preview?.Cleanup();preview=null;ReleaseV2Preview();}
        void OnDestroy(){if(characterLab)DestroyImmediate(characterLab);if(lab)DestroyImmediate(lab);if(world)DestroyImmediate(world);if(sandbox)DestroyImmediate(sandbox);if(draft!=null&&!EditorUtility.IsPersistent(draft))DestroyImmediate(draft);}
        public override void SaveChanges(){if(interfaceDesigner!=null&&!interfaceDesigner.Save())throw new OperationCanceledException("Interface save failed.");if(lab&&lab.Modified)lab.SaveChanges();if(dirty&&!SaveDraft())throw new OperationCanceledException("Workshop design was not saved.");base.SaveChanges();}
        public override void DiscardChanges(){interfaceDesigner?.Discard();dirty=false;hasUnsavedChanges=false;base.DiscardChanges();}
        void OnUndo(){publishCheckDirty=true;foreach(var icon in elevations.Values)if(icon)DestroyImmediate(icon);elevations.Clear();ReleasePropPreview();if(draft!=null){draft.activeStorey=Mathf.Clamp(draft.activeStorey,0,draft.StoreyCount-1);ClearSelection();dirty=true;hasUnsavedChanges=true;}rebuild=true;Repaint();}
        bool recordingPaint,paintRecorded;
        void Change(string name){publishCheckDirty=true;
            if(!recordingPaint||!paintRecorded)Undo.RegisterCompleteObjectUndo(draft,recordingPaint?"Paint stroke":name);
            paintRecorded=recordingPaint;
            dirty=true;hasUnsavedChanges=true;rebuild=true;Repaint();}
        bool Confirm()=>!dirty||EditorUtility.DisplayDialog("Unsaved workshop design","Discard unsaved design changes?","Discard","Keep editing");
        void ClearSelection(){buildingOpen=autoRoofOpen=false;selectedGround=null;gardenSelection=null;previewFront=null;previewVariant=0;ClearDetailMaterialPicker();ClearBoundarySelection();selectedRoofIndex=-1;selectedCorner=new Vector2Int(-1,-1);selectedX=selectedY=selectedAnchor=-1;selectedFloor=false;selectedPropX=selectedPropY=-1;}
        void SetDraft(WorkshopDesign d,WorkshopDesign saved){ReleaseStoreyPreview();geometry?.Dispose();geometry=null;lastValidPreview=null;previewGeometryError=null;if(draft!=null&&!EditorUtility.IsPersistent(draft))DestroyImmediate(draft);draft=d;draft.activeStorey=0;draft.cap=WorkshopAssets.GenericCap();draft.wallHeight=WorkshopDesign.StandardStoreyHeight;previewPan=Vector3.zero;wantsMouseMove=true;showExterior=false;previewCut=0;draft.hideFlags=HideFlags.HideAndDontSave;source=saved;ClearSelection();if(draft.paintPalette==null)draft.paintPalette=new List<Material>();if(draft.plotItems==null)draft.plotItems=new List<WorkshopPlotItem>();if(draft.roofExcluded==null)draft.roofExcluded=new List<Vector2Int>();brush=draft.plaster;dirty=false;hasUnsavedChanges=false;rebuild=true;zoom=1;yaw=-30;pitch=-60;tool=Tool.Ground;threeD=false;ResetV2();RefreshAssets();}
        void New(bool example){if(!Confirm())return;var d=CreateInstance<WorkshopDesign>();try{WorkshopAssets.Defaults(d);d.width=Mathf.Clamp(newWidth,1,40);d.depth=Mathf.Clamp(newDepth,1,40);if(example)Example(d);SetDraft(d,null);dirty=true;hasUnsavedChanges=true;status=example?"Example terrace created. Edit, paint and bake it.":"New empty design.";}catch(Exception ex){DestroyImmediate(d);Report(ex);}}
        static void Example(WorkshopDesign d){d.buildingName="Example British Terrace";d.width=5;d.depth=10;for(int y=0;y<10;y++)for(int x=0;x<5;x++)d.floors.Add(new WorkshopFloor{x=x,y=y,material=d.floor});
            void W(int x,int y,bool v,bool ext,WallKind kind=WallKind.Solid,bool brickA=true){d.walls.Add(new WorkshopWall{x=x,y=y,vertical=v,exterior=ext,kind=kind,faceA=ext&&brickA?d.brick:d.plaster,faceB=ext&&!brickA?d.brick:d.plaster,cap=d.cap});}
            for(int x=0;x<5;x++){W(x,0,false,true,x==1?WallKind.Door:x==3?WallKind.Window:WallKind.Solid,false);W(x,10,false,true,x==1?WallKind.Door:x==3?WallKind.Window:WallKind.Solid);}
            for(int y=0;y<10;y++){W(0,y,true,true);W(5,y,true,true,WallKind.Solid,false);}
            for(int y=0;y<5;y++)W(2,y,true,false,y==2?WallKind.Door:WallKind.Solid);
            for(int x=0;x<5;x++)W(x,5,false,false,x==1||x==3?WallKind.Door:WallKind.Solid);
            d.hasEntrance=true;d.entranceX=1;d.entranceY=0;d.entranceOutside=WallFace.B;d.anchors.Add(new WorkshopAnchor{x=3,y=0,face=WallFace.A,label="Front radiator",type="Radiator",height=.4f});}
        void Load(WorkshopDesign saved){if(saved==null||saved==source||!Confirm())return;SetDraft(Instantiate(saved),saved);if(draft.plaster==null){WorkshopAssets.Defaults(draft);dirty=true;hasUnsavedChanges=true;}status="Loaded "+saved.buildingName;}
        void Report(Exception ex){status=ex.Message;Debug.LogException(ex);}
        bool SaveDraft(){if(draft==null)return false;int previous=draft.activeStorey;draft.activeStorey=0;try{var saved=WorkshopAssets.Save(draft,source);if(saved==null)return false;source=saved;draft.worldTemplate=saved.worldTemplate;draft.lastBakedPrefab=saved.lastBakedPrefab;draft.preserveImportedLayout=saved.preserveImportedLayout;draft.importedLayoutHash=saved.importedLayoutHash;dirty=false;hasUnsavedChanges=false;status="Saved editable design: "+AssetDatabase.GetAssetPath(source);return true;}catch(Exception ex){Report(ex);return false;}finally{draft.activeStorey=previous;}}
        bool publishing;
        void QueuePublish(){
            if(publishing||!draft)return;
            var pending=draft;
            publishing=true;
            status="Publication queued";
            EditorApplication.delayCall+=()=>{
                if(!this)return;
                publishing=false;
                if(!pending||draft!=pending||EditorApplication.isPlayingOrWillChangePlaymode){
                    status="Publication cancelled because the active design or editor mode changed.";
                }else Bake();
                Repaint();
            };
        }
        void Bake(){
            if(draft==null)return;
            int previous=draft.activeStorey;draft.activeStorey=0;
            try{
                var check=WorkshopWorldLibrary.CreateDraft(draft);DestroyImmediate(check);
                if(!SaveDraft())return;
                // Bake the saved design (not the transient editor copy); publication
                // shares the file rollback scope with the prefab and generated meshes.
                ReleaseCompanion();
                var prefab=WorkshopAssets.Bake(source,false,publish:p=>WorkshopWorldLibrary.Publish(source,p));
                draft.lastBakedPrefab=source.lastBakedPrefab=prefab;
                var published=source.worldTemplate;draft.worldTemplate=published;
                draft.preserveImportedLayout=source.preserveImportedLayout;draft.importedLayoutHash=source.importedLayoutHash;
                status="Baked and published: "+published.displayName+" → "+AssetDatabase.GetAssetPath(prefab);
                if(published.placementWeight<=0)status+=" (disabled by placement weight)";
                Debug.Log(status,published);
            }catch(Exception ex){
                // The saved design remains editable; failed publication restores its old links.
                if(source){draft.lastBakedPrefab=source.lastBakedPrefab;draft.worldTemplate=source.worldTemplate;}
                Report(ex);
            }finally{draft.activeStorey=previous;}
        }
        bool suiteHomeDown;
        void OnLostFocus(){suiteHomeDown=false;}
        void OnGUI(){
            if(Event.current.type==EventType.KeyUp && Event.current.keyCode==KeyCode.Home)suiteHomeDown=false;
            if(Event.current.type==EventType.KeyDown && Event.current.keyCode==KeyCode.Home &&
                !Event.current.alt && !Event.current.control && !Event.current.command && !Event.current.shift &&
                focusedWindow==this && !EditorGUIUtility.editingTextField && GUIUtility.hotControl==0){
                bool capture=!suiteHomeDown;
                suiteHomeDown=true;
                Event.current.Use();
                if(capture)EditorApplication.delayCall+=()=>{
                    if(!this||focusedWindow!=this)return;
                    try{
                        SuiteClipboardCapture.Copy(position,EditorGUIUtility.pixelsPerPoint);
                        ShowNotification(new GUIContent("Suite screenshot copied"));
                    }catch(Exception ex){ShowNotification(new GUIContent("Screenshot failed: "+ex.Message));}
                };
            }
            var previous=diagramWall;var surface=diagramSurface;
            if(Event.current.type==EventType.Repaint)diagramWall=null;
            previewDiagramWall=previous;previewDiagramSurface=surface;
            DrawSuite();
            if(Event.current.type==EventType.Repaint&&(previous!=diagramWall||surface!=diagramSurface))Repaint();
        }
        static Color ColorOf(Material m,Color fallback){if(m==null)return fallback;if(m.HasProperty("_BaseColor"))return m.GetColor("_BaseColor");if(m.HasProperty("_Color"))return m.GetColor("_Color");return fallback;}
        Vector2 PlanPos(Rect b,float size,float x,float y)=>new Vector2(b.x+x*size,b.yMax-y*size);
        Vector2 GridPos(Rect b,float size,Vector2 p)=>new Vector2((p.x-b.x)/size,(b.yMax-p.y)/size);
        RectInt EditRect=>tool==Tool.Boundaries||tool==Tool.Outdoor?draft.GardenRect:new RectInt(0,0,draft.width,draft.depth);
        Edge NearestEdge(Vector2 p){var rect=EditRect;float dx=Mathf.Abs(p.x-Mathf.Round(p.x)),dy=Mathf.Abs(p.y-Mathf.Round(p.y));bool vertical=dx<dy;int x=vertical?Mathf.Clamp(Mathf.RoundToInt(p.x),rect.xMin,rect.xMax):Mathf.Clamp(Mathf.FloorToInt(p.x),rect.xMin,rect.xMax-1);int y=vertical?Mathf.Clamp(Mathf.FloorToInt(p.y),rect.yMin,rect.yMax-1):Mathf.Clamp(Mathf.RoundToInt(p.y),rect.yMin,rect.yMax);return new Edge{x=x,y=y,vertical=vertical,face=(vertical?p.x<=x:p.y>=y)?WallFace.A:WallFace.B};}
        Vector2Int Cell(Vector2 p)=>new Vector2Int(Mathf.Clamp(Mathf.FloorToInt(p.x),EditRect.xMin,EditRect.xMax-1),Mathf.Clamp(Mathf.FloorToInt(p.y),EditRect.yMin,EditRect.yMax-1));
        WorkshopWall SelectedWall=>draft==null||selectedFloor?null:draft.FindWall(selectedX,selectedY,selectedVertical);
        WorkshopFloor SelectedFloor=>draft==null||!selectedFloor?null:draft.FindFloor(selectedX,selectedY);
        void Select(WorkshopWall w){selectedGround=null;ClearDetailMaterialPicker();if(previewFront!=null&&previewFront!=w)PreviewVariant(null,0);selectedPropX=selectedPropY=-1;w=draft.OpeningLeader(w);selectedFloor=false;selectedAnchor=-1;if(w==null){ClearSelection();return;}selectedX=w.x;selectedY=w.y;selectedVertical=w.vertical;}
        void Select(WorkshopFloor f){ClearSelection();selectedPropX=selectedPropY=-1;selectedFloor=true;selectedAnchor=-1;selectedX=f==null?-1:f.x;selectedY=f==null?-1:f.y;}
        bool paintingStroke;
        void Paint(WorkshopGeometry.Pick p){
            if(p.cap||!VisiblePick(p))return;
            if(brush==null){status="Choose a paint material first.";return;}
            if(p.wall!=null){
                if(p.imported){
                    var wall=draft.OpeningLeader(p.wall);
                    var old=wall.openingPaint?.Find(x=>x!=null&&x.renderer==p.renderer&&x.slot==p.slot);
                    if(old!=null&&old.material==brush)return;
                    Change("Paint imported opening");
                    wall.openingPaint??=new List<WorkshopOpeningPaint>();
                    if(old==null)wall.openingPaint.Add(new WorkshopOpeningPaint{renderer=p.renderer,slot=p.slot,material=brush});else old.material=brush;
                    Select(wall);return;
                }
                if(p.piece!=null){
                    if(p.piece.material!=brush){Change("Paint shopfront piece");p.piece.material=brush;}
                    Select(p.wall);FocusFrontPick(p);return;
                }
                var shop=WorkshopShopfront.Leader(draft,p.wall);
                if(shop!=null&&((int)p.surface>=(int)WorkshopGeometry.Surface.ShopFascia||(!shop.shop.surroundOnly&&p.surface==WorkshopGeometry.Surface.Frame))){
                    var section=p.surface==WorkshopGeometry.Surface.Frame?WorkshopGeometry.Surface.ShopFrame:p.surface;
                    if(WorkshopShopfront.SectionMaterial(draft,shop.shop,section)==brush)return;
                    Change("Paint shopfront "+section);WorkshopShopfront.PaintSection(draft,shop,section,brush);Select(shop);return;
                }
                if(shop!=null&&!shop.shop.surroundOnly&&p.surface==WorkshopGeometry.Surface.Insert){
                    if(shop.shop.glass==brush)return;
                    Change("Paint shopfront glazing");shop.shop.glass=brush;
                    foreach(int offset in new[]{0,shop.shop.door,shop.shop.door+shop.shop.doorSpan})
                        WorkshopShopfront.At(draft,shop,offset).openingInsertMaterial=brush;
                    Select(shop);return;
                }
                var w=draft.OpeningLeader(p.wall);
                if(p.surface==WorkshopGeometry.Surface.Facade&&w.facade!=null){
                    if(w.facade.material==brush)return;
                    var before=w.facade.Copy();
                    var run=WorkshopGeometry.FacadeRun(draft,w,new WorkshopGeometry.ExteriorTopology(draft,draft.activeStorey));
                    Change("Paint façade panel");
                    var painted=before.Copy();painted.material=brush;
                    foreach(var edge in run)if(before.Matches(edge.facade))WorkshopGeometry.AssignFacade(draft,edge,painted);
                    Select(w);return;
                }
                if(p.surface==WorkshopGeometry.Surface.Frame){if(w.openingFrameMaterial==brush)return;Change("Paint opening frame");w.openingFrameMaterial=brush;Select(w);return;}if(p.surface==WorkshopGeometry.Surface.Insert){if(w.openingInsertMaterial==brush)return;Change("Paint opening panel");w.openingInsertMaterial=brush;Select(w);return;}var current=p.cap?w.cap:p.face==WallFace.A?w.faceA:w.faceB;
                if(current==brush)return;Change("Paint wall surface");if(p.face==WallFace.A)w.faceA=brush;else w.faceB=brush;Select(w);
            }else if(p.floor!=null){if(p.floor.material==brush)return;Change("Paint floor");p.floor.material=brush;Select(p.floor);}
            else if(p.ground!=null){if(p.ground.material==brush)return;Change("Paint ground");p.ground.material=brush;}
        }
        void DrawPlan(Rect outer){if(outer.width<20||outer.height<20)return;EditorGUI.DrawRect(outer,new Color(.18f,.20f,.21f));HandlePlanNavigation(outer);int margin=MaskVisible?BuildingSurfaceMaskCell.Margin:0;float size=Mathf.Min((outer.width-30)/(draft.width+2*margin),(outer.height-30)/(draft.depth+2*margin))*planZoom;if(size<1)return;Rect b=new Rect(outer.center.x+planPan.x-draft.width*size*.5f,outer.center.y+planPan.y-draft.depth*size*.5f,draft.width*size,draft.depth*size);
            Rect FloorRect(int x,int y)=>new Rect(b.x+x*size,b.yMax-(y+1)*size,size,size);
            void EdgeLine(Edge e,Color c,float width,float offset=0,float from=0,float to=1){var start=PlanPos(b,size,e.x,e.y);var dir=e.vertical?Vector2.up*-1:Vector2.right;var normal=e.vertical?Vector2.left:Vector2.up*-1;Handles.color=c;Handles.DrawAAPolyLine(width,start+dir*size*from+normal*offset,start+dir*size*to+normal*offset);}
            var ev=Event.current;if(ev.type==EventType.MouseMove||ev.type==EventType.MouseLeaveWindow)Repaint();int control=GUIUtility.GetControlID(FocusType.Passive,outer);if(ev.type==EventType.Repaint){if(Visible(Tool.SurfaceMask)&&MaskVisible)DrawMaskGrid(b,size,outer);EditorGUI.DrawRect(b,new Color(.28f,.31f,.31f));if(Visible(Tool.Floor)&&draft.activeStorey>0){foreach(var lower in draft.FloorsAt(draft.activeStorey-1))EditorGUI.DrawRect(FloorRect(lower.x,lower.y),new Color(.4f,.46f,.42f));}var swatches=new Dictionary<Material,(Texture tex,Color tint)>();
                if(Visible(Tool.Ground))foreach(var item in draft.plotItems)if(item!=null&&item.piece!=null&&item.piece.layer==BuildingLayer.Ground){
                    var rect=FloorRect(item.x,item.y);var mat=item.material;
                    if(!mat)EditorGUI.DrawRect(rect,item.piece.placeholderColor);
                    else{
                        if(!swatches.TryGetValue(mat,out var sample)){
                            sample=(mat.HasProperty("_BaseMap")?mat.GetTexture("_BaseMap"):mat.mainTexture,ColorOf(mat,Color.white));
                            swatches.Add(mat,sample);
                        }
                        var (tex,tint)=sample;
                        if(tex){var old=GUI.color;GUI.color=old*tint;GUI.DrawTexture(rect,tex,ScaleMode.StretchToFill,false);GUI.color=old;}
                        else EditorGUI.DrawRect(rect,tint);
                    }
                }
                if(Visible(Tool.Floor))foreach(var f in draft.floors)if(f!=null)EditorGUI.DrawRect(FloorRect(f.x,f.y),tool==Tool.Ground&&f.surface!=null?f.surface.placeholderColor:!draft.HasFloorPanel(f)?new Color(.15f,.26f,.33f):ColorOf(f.material!=null?f.material:draft.floor,new Color(.6f,.5f,.4f)));
                if(Visible(Tool.Props))foreach(var item in draft.plotItems)if(item!=null&&item.piece!=null&&item.piece.layer==BuildingLayer.Props){var rr=FloorRect(item.x,item.y);rr.x+=size*.15f;rr.y+=size*.15f;rr.width*=.7f;rr.height*=.7f;EditorGUI.DrawRect(rr,item.piece.placeholderColor);if(item==SelectedProp)EditorGUI.DrawRect(new Rect(rr.x,rr.y,rr.width,3),Color.cyan);}
                if(Visible(Tool.Outdoor)&&draft.activeStorey==0&&draft.outdoorProps!=null)foreach(var outdoor in draft.outdoorProps){
                    if(outdoor==null)continue;
                    var rect=FloorRect(outdoor.cell.x,outdoor.cell.y);
                    rect=new Rect(rect.x+size*(.33f+outdoor.offset.x),rect.y+size*(.33f-outdoor.offset.y),size*.34f,size*.34f);
                    EditorGUI.DrawRect(rect,outdoor==gardenSelection?Color.cyan:new Color(.14f,.6f,.26f));
                    if(size>22)GUI.Label(rect,outdoor.placement==OutdoorProp.Placement.Fixed?"F":"R",EditorStyles.centeredGreyMiniLabel);
                }
                if(tool==Tool.Roof||tool==Tool.Select&&showExterior&&Visible(Tool.Roof))DrawRoofPlan(FloorRect);
                if(Visible(Tool.Access)&&draft.activeStorey==0&&BuildingTemplate.OnFrontage(draft.roadAccessCell,draft.width,draft.depth,draft.roadFrontage)){var rr=FloorRect(draft.roadAccessCell.x,draft.roadAccessCell.y);var edgeRect=draft.roadFrontage==Frontage.South?new Rect(rr.x,rr.yMax-3,rr.width,3):draft.roadFrontage==Frontage.North?new Rect(rr.x,rr.y,rr.width,3):draft.roadFrontage==Frontage.West?new Rect(rr.x,rr.y,3,rr.height):new Rect(rr.xMax-3,rr.y,3,rr.height);EditorGUI.DrawRect(edgeRect,Color.cyan);}
                Handles.BeginGUI();Handles.color=new Color(.1f,.12f,.12f,.45f);for(int x=0;x<=draft.width;x++)Handles.DrawLine(PlanPos(b,size,x,0),PlanPos(b,size,x,draft.depth));for(int y=0;y<=draft.depth;y++)Handles.DrawLine(PlanPos(b,size,0,y),PlanPos(b,size,draft.width,y));
                foreach(var w in draft.walls){if(w==null||!Visible(WallLayer(w)))continue;var e=new Edge{x=w.x,y=w.y,vertical=w.vertical};float thick=Mathf.Max(3,draft.Thickness(w)*size);if(tool!=Tool.Paint&&w==SelectedWall)EdgeLine(e,Color.cyan,thick+5);EdgeLine(e,ColorOf(draft.cap,Color.gray),thick);EdgeLine(e,ColorOf(w.faceA!=null?w.faceA:draft.plaster,Color.white),2,thick*.5f);EdgeLine(e,ColorOf(w.faceB!=null?w.faceB:draft.plaster,Color.white),2,-thick*.5f);if(Visible(Tool.Entrance)&&draft.IsEntrance(w)){var p=PlanPos(b,size,w.x+(w.vertical?0:.5f),w.y+(w.vertical?.5f:0));var n=(w.vertical?Vector2.left:Vector2.down)*(draft.entranceOutside==WallFace.A?1:-1);Handles.color=Color.green;Handles.DrawAAPolyLine(3,p,p+n*Mathf.Min(size*.5f,18));Handles.DrawSolidDisc(p+n*Mathf.Min(size*.5f,18),Vector3.forward,3);}}
                foreach(var opening in draft.walls){
                    if(!Visible(opening.kind==WallKind.Door?Tool.Door:Tool.Window)||opening.kind==WallKind.Solid||opening.openingOffset>0)continue;
                    WorkshopGeometry.Opening(draft,opening,0,draft.Span(opening),out float l,out float rr,out _,out _);
                    EdgeLine(new Edge{x=opening.x,y=opening.y,vertical=opening.vertical},opening.kind==WallKind.Door?new Color(.92f,.68f,.3f):new Color(.25f,.8f,.95f),Mathf.Max(3,draft.Thickness(opening)*size)+1,0,l,rr);
                }
                if(Visible(Tool.Anchor))foreach(var a in draft.anchors){var w=draft.FindWall(a.x,a.y,a.vertical);if(w==null)continue;var p=WorkshopGeometry.AttachmentPosition(draft,a);Handles.color=a==SelectedAttachment?Color.yellow:Color.cyan;Handles.DrawSolidDisc(PlanPos(b,size,p.x,p.y),Vector3.forward,a==SelectedAttachment?7:4);}
                if(!Selecting&&b.Contains(ev.mousePosition)&&!OverlayContains(ev.mousePosition,outer)&&(tool==Tool.Props||tool==Tool.Select||tool==Tool.Erase||tool==Tool.Access)){
                    var gp=GridPos(b,size,ev.mousePosition);var cell=Cell(gp);var prop=FindProp(cell.x,cell.y);
                    if(tool==Tool.Props&&plotBrush!=null||prop!=null){var rr=FloorRect(cell.x,cell.y);var c=tool==Tool.Erase||ev.shift?new Color(1,.3f,.25f,.25f):new Color(.3f,.9f,.8f,.20f);EditorGUI.DrawRect(rr,c);}
                    if(tool==Tool.Access){var edge=NearestEdge(gp);if(edge.vertical&&(edge.x==0||edge.x==draft.width)||!edge.vertical&&(edge.y==0||edge.y==draft.depth))EdgeLine(edge,Color.cyan,5);}
                }
                if(!Selecting&&(tool==Tool.Exterior||tool==Tool.Interior||tool==Tool.Party)&&b.Contains(ev.mousePosition)&&!OverlayContains(ev.mousePosition,outer)){
                    var gp=GridPos(b,size,ev.mousePosition);var edge=dragging?dragEdge:NearestEdge(gp);
                    foreach(var a in Run(edge,gp)){
                        bool ok=draft.activeStorey==0||draft.SupportsEdge(draft.activeStorey,a.x,a.y,a.vertical);
                        var tint=ok?new Color(.35f,.85f,.75f):new Color(.95f,.35f,.3f);
                        EdgeLine(a,tint,4);
                        if(tool!=Tool.Interior){
                            var face=ExteriorFace(a,edge.face);var midpoint=PlanPos(b,size,a.x+(a.vertical?0:.5f),a.y+(a.vertical?.5f:0));
                            var outward=(a.vertical?Vector2.left:Vector2.down)*(face==WallFace.A?1:-1);
                            Handles.color=tint;Handles.DrawAAPolyLine(2,midpoint,midpoint+outward*Mathf.Min(14,size*.4f));Handles.DrawSolidDisc(midpoint+outward*Mathf.Min(14,size*.4f),Vector3.forward,2.5f);
                        }
                    }
                }
                if(dragging&&!Selecting){var p=GridPos(b,size,ev.mousePosition);if(tool==Tool.Floor||tool==Tool.Roof||tool==Tool.Ground||tool==Tool.Props||(tool==Tool.Erase&&eraseFloor)){var c=Cell(p);var a=FloorRect(Mathf.Min(c.x,dragCell.x),Mathf.Max(c.y,dragCell.y));a.width=(Mathf.Abs(c.x-dragCell.x)+1)*size;a.height=(Mathf.Abs(c.y-dragCell.y)+1)*size;bool cutting=dragErase||tool==Tool.Roof&&roofAction==RoofAction.Cut;
                    string rejection=null;
                    bool test=tool==Tool.Roof&&!cutting&&(!draft.ManualRoofs||roofAction==RoofAction.Draw);
                    if(test){
                        var rect=DragRect(p);
                        if(draft.ManualRoofs){
                            if(rect.size!=Vector2Int.one||!draft.RoofSections.Exists(section=>section!=null&&section.rect.Contains(dragCell)))
                                WorkshopRoof.ValidSection(draft,draft.activeStorey,rect,null,out rejection);
                        }
                        else{
                            var available=WorkshopRoof.AvailableCells(draft,draft.activeStorey,false);
                            bool any=false;foreach(var q in rect.allPositionsWithin)if(available.Contains(q)){any=true;break;}
                            if(!any)WorkshopRoof.ValidSection(draft,draft.activeStorey,rect,null,out rejection);
                        }
                    }
                    EditorGUI.DrawRect(a,cutting||rejection!=null?new Color(1,.3f,.2f,.3f):new Color(.3f,.9f,.85f,.3f));
                    if(rejection!=null){var tip=new Rect(outer.x+8,outer.yMax-52,Mathf.Max(0,outer.width-16),44);EditorGUI.HelpBox(tip,rejection,MessageType.Warning);}}else if(tool==Tool.Exterior||tool==Tool.Interior||tool==Tool.Party){foreach(var edge in Run(dragEdge,p))EdgeLine(edge,Color.cyan,4);}}
                if(tool==Tool.Corner)DrawCornerPlan(b,size);if(Visible(Tool.Boundaries))DrawBoundaryPlan(b,size,outer);Handles.EndGUI();if(tool!=Tool.Paint&&SelectedFloor!=null){var rr=FloorRect(selectedX,selectedY);EditorGUI.DrawRect(new Rect(rr.x,rr.y,rr.width,2),Color.cyan);}}
            var point=GridPos(b,size,ev.mousePosition);
            bool inside=outer.Contains(ev.mousePosition)&&!OverlayContains(ev.mousePosition,outer);
            HitObjects(new Ray(new Vector3(point.x,point.y,-100),Vector3.forward));
            Rect PaintWallRect(WorkshopWall w){
                var a=PlanPos(b,size,w.x,w.y);
                var end=PlanPos(b,size,w.x+(w.vertical?0:draft.Span(w)),w.y+(w.vertical?draft.Span(w):0));
                float pad=Mathf.Max(3,draft.Thickness(w)*size*.5f);
                return Rect.MinMaxRect(Mathf.Min(a.x,end.x)-pad,Mathf.Min(a.y,end.y)-pad,
                    Mathf.Max(a.x,end.x)+pad,Mathf.Max(a.y,end.y)+pad);
            }
            if(paintingStroke&&ev.type==EventType.Repaint){
                Handles.BeginGUI();
                foreach(var p in stroke){
                    if(p.wall!=null)PaintRect(PaintWallRect(p.wall),true);
                    else PaintRect(FloorRect(p.floor?.x??p.ground.x,p.floor?.y??p.ground.y),true);
                }
                Handles.EndGUI();
            }
            if(tool==Tool.Paint&&inside&&ev.type==EventType.Repaint&&b.Contains(ev.mousePosition)){
                var target=PlanPick(point);
                PaintLabel(outer,target);
                if(target.wall!=null){
                    var w=target.wall;
                    Handles.BeginGUI();
                    PaintRect(PaintWallRect(w),true);
                    Handles.EndGUI();
                }else if(target.floor!=null||target.ground!=null){
                    var q=Cell(point);
                    Handles.BeginGUI();PaintRect(FloorRect(q.x,q.y),true);Handles.EndGUI();
                }
            }
            if(tool==Tool.Select){
                if(inside){
                    var p=GlobalInput(new Ray(new Vector3(point.x,point.y,-100),Vector3.forward),point,outer);
                    if(ev.type==EventType.Repaint){
                        Handles.BeginGUI();
                        if(p.wall!=null)PaintRect(PaintWallRect(p.wall),true);
                        else if(p.floor!=null||p.ground!=null)PaintRect(FloorRect(Mathf.FloorToInt(point.x),Mathf.FloorToInt(point.y)),true);
                        Handles.EndGUI();
                        DrawGlobalLabel(outer);
                    }
                }
                DrawEditFeedback(outer,v=>PlanPos(b,size,v.x,v.y),point,inside);return;
            }
            DrawEditFeedback(outer,v=>PlanPos(b,size,v.x,v.y),point,inside);
            if(RotatingProp&&gardenSelection!=null)TurnInput(PlanPos(b,size,PropPivot.x,PropPivot.y),inside,control);
            GridInput(point,inside,control);
        }
        IEnumerable<Edge> Run(Edge e,Vector2 p){int end=e.vertical?Mathf.Clamp(Mathf.FloorToInt(p.y),EditRect.yMin,EditRect.yMax-1):Mathf.Clamp(Mathf.FloorToInt(p.x),EditRect.xMin,EditRect.xMax-1);int start=e.vertical?e.y:e.x;for(int i=Mathf.Min(start,end);i<=Mathf.Max(start,end);i++)yield return new Edge{x=e.vertical?e.x:i,y=e.vertical?i:e.y,vertical=e.vertical,face=e.face};}
        void ApplyPlan(Vector2 p){var e=dragEdge;var w=draft.FindWall(e.x,e.y,e.vertical);var f=draft.FindFloor(dragCell.x,dragCell.y);float dist=e.vertical?Mathf.Abs(p.x-e.x):Mathf.Abs(p.y-e.y);bool onWall=w!=null&&dist<=.32f&&Visible(WallLayer(w));
            if(tool==Tool.Access){
                var edge=NearestEdge(p);var access=Cell(p);
                Frontage frontage;
                if(edge.vertical&&edge.x==0)frontage=Frontage.West;
                else if(edge.vertical&&edge.x==draft.width)frontage=Frontage.East;
                else if(!edge.vertical&&edge.y==0)frontage=Frontage.South;
                else if(!edge.vertical&&edge.y==draft.depth)frontage=Frontage.North;
                else {status="Click the outer boundary of the plot to set its road frontage.";return;}
                Change("Set road access and frontage");draft.roadFrontage=frontage;draft.roadAccessCell=access;status="Road access: "+frontage+" "+access;return;
            }
            if(tool==Tool.Outdoor){ApplyOutdoor(p);return;}
            if(tool==Tool.Boundaries){ApplyBoundaryPlan(p);return;}
            if(tool==Tool.Roof){ApplyRoofPlan(p);return;}
            if(tool==Tool.Corner){ApplyCornerPlan(p);return;}
            if(tool==Tool.Ground&&draft.activeStorey>0){
                var finish=Cell(p);bool erase=dragErase;
                if(!erase&&(plotBrush==null||plotBrush.layer!=BuildingLayer.Ground)){status="Choose a surface classification.";return;}
                Change("Classify upper floor surface");
                for(int y=Mathf.Min(dragCell.y,finish.y);y<=Mathf.Max(dragCell.y,finish.y);y++)for(int x=Mathf.Min(dragCell.x,finish.x);x<=Mathf.Max(dragCell.x,finish.x);x++){
                    var cell=draft.FindFloor(x,y);if(cell!=null)cell.surface=erase?null:plotBrush;
                }return;
            }
            if(tool==Tool.Ground||tool==Tool.Props){
                var layer=tool==Tool.Ground?BuildingLayer.Ground:BuildingLayer.Props;bool erase=dragErase;
                if(!erase&&(plotBrush==null||plotBrush.layer!=layer)){status="Choose a "+layer+" Building Piece.";return;}
                var end=Cell(p);Change("Edit logical plot items");
                for(int y=Mathf.Min(dragCell.y,end.y);y<=Mathf.Max(dragCell.y,end.y);y++)for(int x=Mathf.Min(dragCell.x,end.x);x<=Mathf.Max(dragCell.x,end.x);x++){
                    var previous=draft.plotItems.Find(item=>item!=null&&item.piece!=null&&item.x==x&&item.y==y&&item.piece.layer==layer);
                    draft.plotItems.RemoveAll(item=>item!=null&&item.piece!=null&&item.x==x&&item.y==y&&item.piece.layer==layer);
                    if(!erase) draft.plotItems.Add(new WorkshopPlotItem{x=x,y=y,piece=plotBrush,rotation=layer==BuildingLayer.Props?propRotation:0,prefab=layer==BuildingLayer.Props?propPrefab:null,material=layer==BuildingLayer.Ground?previous?.material:null});
                }
                if(erase)ClearSelection();
                else if(layer==BuildingLayer.Props)SelectProp(FindProp(end.x,end.y));
                else SelectGround(end);
                return;
            }
            if(tool==Tool.Exterior||tool==Tool.Interior||tool==Tool.Party){if(dragErase){EraseWallRun(e,p);return;}if(draft.activeStorey>0){foreach(var a in Run(e,p))if(!draft.SupportsEdge(draft.activeStorey,a.x,a.y,a.vertical)){status="Wall must be supported by this storey's footprint.";return;}}var checker=WorkshopAssets.WallUVChecker();Change("Draw wall run");foreach(var a in Run(e,p)){var found=draft.FindWall(a.x,a.y,a.vertical);if(found!=null)continue;bool ext=tool!=Tool.Interior;var v=new WorkshopWall{x=a.x,y=a.y,vertical=a.vertical,exterior=ext,partyWall=tool==Tool.Party,faceA=checker,faceB=checker,cap=draft.cap};draft.walls.Add(v);Select(v);}return;}
            if(tool==Tool.Erase && !eraseFloor&&!onWall){var prop=FindProp(dragCell.x,dragCell.y);if(prop!=null){RemoveProp(prop);return;}}
            if(tool==Tool.Floor||tool==Tool.Erase&&eraseFloor){
                var end=Cell(p);
                bool erase=tool==Tool.Erase||dragErase;
                bool panels=draft.activeStorey>0&&(tool==Tool.Erase||!editFootprint);
                if(!panels&&!CanEditFootprint(dragCell,end,erase))return;
                Change(panels?"Edit floor panels":"Edit storey footprint");
                for(int y=Mathf.Min(dragCell.y,end.y);y<=Mathf.Max(dragCell.y,end.y);y++)
                for(int x=Mathf.Min(dragCell.x,end.x);x<=Mathf.Max(dragCell.x,end.x);x++){
                    var old=draft.FindFloor(x,y);
                    if(panels){
                        if(old!=null)draft.SetUpperPanel(old,!erase);
                        else if(!erase)status="Add this cell in Floors > Footprint first.";
                    }else if(erase){EraseStructure(x,y);}
                    else if(old==null)draft.floors.Add(new WorkshopFloor{x=x,y=y});
                }
                if(erase)ClearSelection();else Select(draft.FindFloor(end.x,end.y));
                return;
            }
            if(Selecting){ReleaseMaterialInspector();var prop=FindProp(dragCell.x,dragCell.y);
                var opening=w==null?null:WorkshopOpenings.OpeningAt(draft,w,w.vertical?p.y:p.x);
                if(opening!=null&&!Visible(opening.kind==WallKind.Door?Tool.Door:Tool.Window))opening=null;
                if(onWall||opening!=null&&dist<=.32f){Select(opening??w);selectedFace=dragFace;}else if(Visible(Tool.Props)&&prop!=null)SelectProp(prop);else if(Visible(Tool.Floor)&&f!=null)Select(f);else if(Visible(Tool.Ground))SelectGround(dragCell);else ClearSelection();return;}
            if(tool==Tool.Paint)return;
            if(w==null||!Visible(WallLayer(w))&&(w.kind==WallKind.Solid||!Visible(w.kind==WallKind.Door?Tool.Door:Tool.Window))){status="Choose a visible wall on that grid edge.";return;}
            if(tool==Tool.Door||tool==Tool.Window){
                if(dragErase)w=WorkshopOpenings.OpeningAt(draft,w,w.vertical?p.y:p.x)??w;
                EditOpening(new WorkshopGeometry.Pick{wall=w,face=dragFace},dragErase);
            }
            else if(tool==Tool.Erase)EditOpening(new WorkshopGeometry.Pick{wall=w,face=dragFace},true);
            else if(tool==Tool.Anchor){
                if(!dragErase)PlaceAnchor(new WorkshopGeometry.Pick{wall=w,face=dragFace},new Vector3(p.x,p.y,-AnchorHeight));
            }
            else if(tool==Tool.Entrance){w=draft.OpeningLeader(w);if(w.kind!=WallKind.Door){status="Choose a door edge for the road entrance.";return;}Change("Set road entrance");draft.hasEntrance=true;draft.entranceX=w.x;draft.entranceY=w.y;draft.entranceVertical=w.vertical;draft.entranceOutside=ExteriorFace(e,dragFace);Select(w);}}
        Vector3 CompanionOffset(){
            bool across=draft.roadFrontage==Frontage.North||draft.roadFrontage==Frontage.South;
            int size=across?draft.width:draft.depth;
            int sign=1;
            foreach(var w in draft.Snapshot(0).walls)if(w.partyWall&&w.vertical==across){
                int edge=across?w.x:w.y;
                if(edge==0||edge==size){sign=edge==0?-1:1;break;}
            }
            return (across?Vector3.right:Vector3.up)*(sign*size);
        }
        void PreviewMesh(Mesh mesh,Matrix4x4 matrix,Material material,int slot,MaterialPropertyBlock block=null){
            preview.DrawMesh(mesh,matrix,material,slot,block);
        }
        GameObject companion,companionSource;
        Mesh companionGround;
        bool HasCompanion=>draft.allowMirroredPlots&&source&&source.worldTemplate&&source.worldTemplate.visualPrefab;
        void ReleaseCompanion(){
            if(companion)Object.DestroyImmediate(companion);
            companion=null;companionSource=null;
            if(companionGround)DestroyImmediate(companionGround);companionGround=null;
        }
        void SyncCompanion(){
            if(!HasCompanion){ReleaseCompanion();return;}
            var template=source.worldTemplate;
            if(!companion||companionSource!=template.visualPrefab){
                ReleaseCompanion();
                companionSource=template.visualPrefab;
                companion=preview.InstantiatePrefabInScene(companionSource);
                companion.hideFlags=HideFlags.HideAndDontSave;
            }
            // Undo the normal plot pose to express the runtime mirrored pose in draft coordinates.
            var plot=new Aftermath.Prototype.UrbanPlot{away=Vector2Int.up,right=Vector2Int.right};
            Aftermath.Prototype.UrbanBuildingVisuals.Pose(plot,template,out var origin,out var normal);
            plot.mirrored=true;
            Aftermath.Prototype.UrbanBuildingVisuals.Pose(plot,template,out var point,out var rotation,out var scale);
            var inverse=Quaternion.Inverse(normal);
            var tr=companion.transform;
            tr.localPosition=CompanionOffset()+inverse*(point-origin)+Vector3.forward*(draft.activeStorey*draft.wallHeight);
            tr.localRotation=inverse*rotation;tr.localScale=scale;
        }
        void DrawCompanionGround(){
            if(!companion||!HasCompanion)return;
            var template=source.worldTemplate;
            if(!companionGround){
                companionGround=new Mesh{name="Published companion ground",hideFlags=HideFlags.HideAndDontSave};
                companionGround.vertices=new[]{Vector3.zero,Vector3.right,Vector3.right+Vector3.up,Vector3.up};
                companionGround.uv=new[]{Vector2.zero,Vector2.right,Vector2.one,Vector2.up};
                companionGround.triangles=new[]{0,2,1,0,3,2};
                companionGround.RecalculateNormals();
            }
            var pose=companion.transform.localToWorldMatrix;
            bool painted=companion.transform.Find("Authored ground")!=null;
            foreach(var item in template.placements){
                if(item==null||!item.piece||item.piece.layer!=BuildingLayer.Ground||painted&&item.groundMaterial)continue;
                var material=item.groundMaterial?item.groundMaterial:PreviewGroundMaterial(new WorkshopPlotItem{piece=item.piece});
                if(material)PreviewMesh(companionGround,pose*Matrix4x4.Translate(new Vector3(item.x,item.y,.015f)),material,0);
            }
        }
        void EnsureGeometry(){
            if(!rebuild)return;
            WorkshopGeometry.Result next=null;
            var nextStoreys=new List<(int level,WorkshopGeometry.Result geo)>();
            var nextRoofs=new List<(int level,int section,WorkshopGeometry.Part part)>();
            string issue=null,bayWarning=null;
            int level=draft.activeStorey;
            try{
                issue=WorkshopAssets.Validate(draft,true);
                if(issue==null){
                    try{draft.activeStorey=0;WorkshopGeometry.BayRuns(draft,out var bayIssue);if(bayIssue!=null)bayWarning=bayIssue+" Safe preview fallback shown; correct or disable the bay option before publishing.";}
                    finally{draft.activeStorey=level;}
                    next=WorkshopGeometry.Build(draft,draft.plaster,PreviewGroundMaterial,VisiblePick,Visible(Tool.Corner));
                    BuildStoreyPreview(nextStoreys,nextRoofs);
                }
            }catch(Exception ex){
                issue=ex.Message;
                Debug.LogException(ex);
            }finally{draft.activeStorey=level;}
            // Publish the preview as a single transaction. A failed upper storey
            // or roof must not destroy either the old shell or its companion meshes.
            if(issue!=null){
                next?.Dispose();
                foreach(var item in nextStoreys)item.geo.Dispose();
                foreach(var item in nextRoofs)item.part?.Dispose();
                previewGeometryError="Preview: "+issue;
                status=previewGeometryError+(lastValidPreview!=null?" — showing last valid preview.":"");
            }else{
                ReleaseStoreyPreview();
                geometry?.Dispose();geometry=next;
                otherStoreys.AddRange(nextStoreys);previewRoofs.AddRange(nextRoofs);
                if(bayWarning!=null)status=bayWarning;
                else if(previewGeometryError!=null)status="Preview rebuilt.";
                previewGeometryError=null;
            }
            // Retry on the next edit/undo, not on every Layout or Repaint.
            rebuild=false;
        }
        void DrawPreview(Rect r){if(r.width<8||r.height<8)return;try{EnsureGeometry();
                if(previewGeometryError!=null){
                    // The texture belongs to PreviewRenderUtility and stays valid
                    // until the next BeginPreview/Cleanup. Do not pick stale geometry.
                    if(Event.current.type==EventType.Repaint){
                        if(lastValidPreview!=null)GUI.DrawTexture(r,lastValidPreview,ScaleMode.StretchToFill,false);
                        EditorGUI.HelpBox(new Rect(r.x+8,r.y+8,Mathf.Max(1,r.width-16),60),previewGeometryError+(lastValidPreview!=null?" — showing last valid preview.":""),MessageType.Warning);
                    }
                    return;
                }
                if(geometry==null)return;if(preview==null){preview=new PreviewRenderUtility();preview.camera.clearFlags=CameraClearFlags.Color;preview.camera.backgroundColor=new Color(.16f,.18f,.19f);preview.camera.nearClipPlane=.05f;preview.camera.farClipPlane=500;preview.camera.fieldOfView=60;preview.camera.orthographic=true;preview.lights[0].intensity=1.25f;preview.lights[0].transform.rotation=Quaternion.Euler(35,25,0);preview.lights[1].intensity=.8f;preview.ambientColor=new Color(.65f,.65f,.65f);}
                var ev=Event.current;if(r.Contains(ev.mousePosition)&&!OverlayContains(ev.mousePosition,r)){if(ev.type==EventType.ScrollWheel&&!CyclePaint(ev)){zoom=Mathf.Clamp(zoom*Mathf.Exp(ev.delta.y*.09f),.01f,4);ev.Use();Repaint();}else if(ev.type==EventType.MouseDrag&&ev.button==2){var q=Quaternion.AngleAxis(yaw,Vector3.forward)*Quaternion.Euler(pitch,0,0);float units=2*PreviewExtent()*Mathf.Max(1,r.height/r.width)*zoom*1.2f/r.height;previewPan+=q*new Vector3(-ev.delta.x*units,ev.delta.y*units,0);ev.Use();Repaint();}else if(ev.type==EventType.MouseDrag&&ev.button==1){yaw+=ev.delta.x*.6f;pitch=Mathf.Clamp(pitch+ev.delta.y*.5f,-89,89);ev.Use();Repaint();}}
                var rot=Quaternion.AngleAxis(yaw,Vector3.forward)*Quaternion.Euler(pitch,0,0);var center=new Vector3(draft.width*.5f,draft.depth*.5f,draft.wallHeight*(draft.activeStorey-(draft.StoreyCount-1)*.5f) -draft.wallHeight*.3f)+previewPan;float aspect=r.width/r.height;float extent=Mathf.Sqrt(draft.width*draft.width+draft.depth*draft.depth+draft.wallHeight*draft.wallHeight*draft.StoreyCount*draft.StoreyCount)*.5f;SyncCompanion();if(HasCompanion){var delta=CompanionOffset();center+=delta*.5f;extent+=delta.magnitude*.5f;}float ortho=extent*Mathf.Max(1,1/aspect)*zoom*1.2f;preview.camera.orthographicSize=ortho;
                // Orthographic zoom changes the view size, not the camera clearance.
                float distance=ConfigurePreviewClipping(center,rot,extent);var pos=center-rot*Vector3.forward*distance;
                if(tool!=Tool.Paint)EndStroke();
                WorkshopGeometry.Pick pickHover=default;if(ev.type==EventType.MouseMove||ev.type==EventType.MouseLeaveWindow)Repaint();
                bool inside=r.Contains(ev.mousePosition)&&!OverlayContains(ev.mousePosition,r);
                int gridControl=GUIUtility.GetControlID(FocusType.Passive,r);
                Vector2 point=default;
                if(resizeRoofEdge>=0||dragging||turningProp||maskStroke||inside){
                    float x=((ev.mousePosition.x-r.x)/r.width*2-1)*aspect*ortho,y=(1-(ev.mousePosition.y-r.y)/r.height*2)*ortho;
                    var ray=new Ray(pos+rot*new Vector3(x,y,preview.camera.nearClipPlane),rot*Vector3.forward);
                    point=PreviewPoint(ray);
                    if(tool==Tool.Select){
                        if(inside)pickHover=GlobalInput(ray,point,r);
                    }else{
                    HitObjects(ray);
                    if(RotatingProp&&gardenSelection!=null)TurnInput(ProjectPreview(PropPivot,r,pos,rot,aspect,ortho),inside,gridControl);
                    if(RoofPreviewInput(ray,r,pos,rot,aspect,ortho))return;
                    if(GridTool||(gardenHover!=null||furnitureHover!=null)&&(tool==Tool.Select||tool==Tool.Erase)||dragging)
                        GridInput(point,inside,gridControl);
                    else if(!showExterior&&TryPick(ray,r,pos,rot,aspect,ortho,out var pick,out var hit)){
                        if(selectOnly||tool==Tool.Paint||tool==Tool.Select||tool==Tool.Door||tool==Tool.Window||tool==Tool.Erase||tool==Tool.Anchor||tool==Tool.Props)pickHover=pick;
                        if((ev.type==EventType.MouseDown||tool==Tool.Paint&&paintingStroke&&ev.type==EventType.MouseDrag)&&ev.button==0){
                            if(tool==Tool.Paint){PaintInput(pick,gridControl);return;}
                            if(selectOnly&&!ObjectLayer){ReleaseMaterialInspector();Select(pick.wall);selectedFace=pick.face;}
                            else if(tool==Tool.Anchor){ReleaseMaterialInspector();if(!Selecting&&(layerErase||ev.shift)){if(pick.anchor!=null)RemoveAnchor(pick.anchor);}else if(pick.anchor!=null)SelectAnchor(pick.anchor);else if(!selectOnly)PlaceAnchor(pick,hit);}else if(tool==Tool.Select&&pick.anchor!=null)SelectAnchor(pick.anchor);else if(tool==Tool.Select&&pick.prop!=null)SelectProp(pick.prop);else if(tool==Tool.Erase&&pick.anchor!=null)RemoveAnchor(pick.anchor);else if(tool==Tool.Erase&&pick.prop!=null)RemoveProp(pick.prop);else if(tool==Tool.Door||tool==Tool.Window||tool==Tool.Erase){EditOpening(pick,layerErase||ev.shift||tool==Tool.Erase);}else if(tool==Tool.Select){ReleaseMaterialInspector();if(pick.wall!=null){Select(pick.wall);selectedFace=pick.face;
                                FocusFrontPick(pick);}else if(pick.floor!=null)Select(pick.floor);else if(pick.ground!=null)SelectGround(new Vector2Int(pick.ground.x,pick.ground.y));else ClearSelection();}
                            ev.Use();Repaint();
                        }
                    }else if(!showExterior&&tool==Tool.Select&&ev.type==EventType.MouseDown&&ev.button==0){ClearSelection();ev.Use();Repaint();}
                    }
                }
                if(ev.type!=EventType.Repaint)return;preview.BeginPreview(r,GUIStyle.none);Texture texture=null;try{preview.camera.transform.SetPositionAndRotation(pos,rot);preview.camera.aspect=aspect;
                void Draw(WorkshopGeometry.Part p){if(p==null||p.mesh==null)return;for(int i=0;i<p.mesh.subMeshCount;i++)if(p.materials[i]!=null)PreviewMesh(p.mesh,p.matrix,PreviewSlot(p,i),i,DoorPreview(p,i));}
                DrawCompanionGround();DrawOtherStoreys();DrawAttachments(draft.activeStorey,Matrix4x4.identity);Draw(geometry.ground);Draw(geometry.shell);if(draft.activeStorey==0){if(Visible(Tool.Props))DrawPreviewFurniture();if(Visible(Tool.Outdoor))DrawOutdoorPreview();}foreach(var part in geometry.inserts)Draw(part);foreach(var custom in geometry.customs){var root=custom.prefab.transform;var matrix=custom.Matrix;foreach(var mf in custom.prefab.GetComponentsInChildren<MeshFilter>(true)){var mr=mf.GetComponent<MeshRenderer>();if(mf.sharedMesh==null||mr==null)continue;var local=root.worldToLocalMatrix*mf.transform.localToWorldMatrix;var mats=mr.sharedMaterials;int renderer=System.Array.IndexOf(custom.prefab.GetComponentsInChildren<MeshRenderer>(true),mr);for(int i=0;i<Mathf.Min(mf.sharedMesh.subMeshCount,mats.Length);i++){var mat=WorkshopGeometry.OpeningPaintMaterial(custom.wall,renderer,i,mats[i]);if(mat!=null)PreviewMesh(mf.sharedMesh,matrix*local,PreviewOpening(custom.wall,renderer,i,mat),i,custom.wall.doorColourRenderer==renderer&&custom.wall.doorColourSlot==i?DoorPreview(custom.wall,mat):null);}}}
                if(Visible(Tool.Window))EnsureSignPreview();else ReleaseSignPreview();if(Visible(Tool.Boundaries))DrawBoundaryPreview();if(tool!=Tool.Paint&&pickHover.wall==null&&pickHover.floor==null&&pickHover.ground==null){
                    pickHover.wall=SelectedWall;pickHover.face=selectedFace;
                    if(pickHover.wall==null){pickHover.floor=SelectedFloor;pickHover.ground=selectedGround;}
                }
                DrawHoverMesh(pickHover);
                // The isolated Workshop camera has no town coordinates.
                float townReady=Shader.GetGlobalFloat("_AM_ShadowReady");
                try { Shader.SetGlobalFloat("_AM_ShadowReady",0); preview.Render(true,false); }
                finally { Shader.SetGlobalFloat("_AM_ShadowReady",townReady); }}finally{texture=preview.EndPreview();}if(texture!=null){lastValidPreview=texture;GUI.DrawTexture(r,texture,ScaleMode.StretchToFill,false);}if(showBoundary)DrawPlotBoundary(r,pos,rot,aspect,ortho);DrawRoofHandles(r,pos,rot,aspect,ortho);
            if(tool==Tool.Paint){DrawPaintBoxes(r,pickHover,v=>ProjectPreview(v,r,pos,rot,aspect,ortho));PaintLabel(r,pickHover);}
            if(maskStroke&&ev.type==EventType.Repaint){
                Handles.BeginGUI();
                foreach(var p in maskPreview){
                    Vector2 Corner(int dx,int dy)=>ProjectPreview(new Vector3(p.x+dx,p.y+dy,0),r,pos,rot,aspect,ortho);
                    Handles.DrawSolidRectangleWithOutline(new Vector3[]{Corner(0,0),Corner(1,0),Corner(1,1),Corner(0,1)},new Color(0,1,1,.4f),Color.cyan);
                }
                Handles.EndGUI();
            }
            if(tool==Tool.Select&&inside)DrawGlobalLabel(r);
            DrawEditFeedback(r,v=>ProjectPreview(v,r,pos,rot,aspect,ortho),point,inside);
            if(!showExterior){DrawSelectionBrackets(r,pos,rot,aspect,ortho,pickHover);DrawObjectFeedback(r,pos,rot,aspect,ortho,pickHover);}
            }catch(Exception ex){status="Preview: "+ex.Message;Debug.LogException(ex);ReleaseSignPreview();ReleaseCompanion();lastValidPreview=null;preview?.Cleanup();preview=null;}}
        void DrawPlotDimensions(){
            int width=Mathf.Clamp(EditorGUILayout.DelayedIntField("Plot width",draft.width),1,40);
            int depth=Mathf.Clamp(EditorGUILayout.DelayedIntField("Plot depth",draft.depth),1,40);
            if(width!=draft.width||depth!=draft.depth){
                bool CellFits(int x,int y)=>x>=0&&y>=0&&x<width&&y<depth;
                var garden=BuildingSurfaceMaskCell.GardenRect(width,depth,draft.roadFrontage,draft.rearGardenMask);
                bool clips=draft.outdoorProps?.Exists(p=>p!=null&&!garden.Contains(p.cell))==true||WorkshopBoundaryModels.Validate(draft,draft.boundaries,width,depth)!=null||draft.floors.Exists(f=>f==null||!CellFits(f.x,f.y))||
                    draft.Snapshot(0).plotItems.Exists(item=>item==null||!CellFits(item.x,item.y))||
                    (draft.surfaceMask!=null&&draft.surfaceMask.Exists(cell=>cell==null||!BuildingSurfaceMaskCell.Contains(cell.x,cell.y,width,depth)))||
                    draft.walls.Exists(w=>w==null||w.x<0||w.y<0||(w.vertical?w.x>width||w.y>=depth:w.x>=width||w.y>depth));
                if(!clips){
                    int selected=draft.activeStorey;
                    try{
                        draft.activeStorey=0;
                        foreach(var run in WorkshopGeometry.BayRuns(draft,out _))clips|=run.cells.Exists(p=>!CellFits(p.x,p.y));
                    }finally{draft.activeStorey=selected;}
                }
                for(int level=0;level<draft.StoreyCount;level++){
                    var data=draft.Snapshot(level);
                    clips|=data.floors.Exists(f=>f==null||!CellFits(f.x,f.y))||data.walls.Exists(w=>w==null||w.x<0||w.y<0||(w.vertical?w.x>width||w.y>=depth:w.x>=width||w.y>depth))
                        ||(data.roofSections!=null&&data.roofSections.Exists(r=>r==null||r.rect.xMax>width||r.rect.yMax>depth))
                        ||(data.cornerOverrides!=null&&data.cornerOverrides.Exists(c=>c==null||c.point.x>width||c.point.y>depth));
                }
                if(clips)status="Resize would invalidate authored walls, floors, props or surface mask. Erase affected cells first.";
                else{
                    Change("Resize plot");draft.width=width;draft.depth=depth;
                    for(int level=0;level<draft.StoreyCount;level++)draft.Snapshot(level).roofExcluded?.RemoveAll(p=>!CellFits(p.x,p.y));
                    if(!BuildingTemplate.OnFrontage(draft.roadAccessCell,width,depth,draft.roadFrontage))draft.roadAccessCell=new Vector2Int(-1,-1);
                }
            }
        }
        void DrawAllocation(bool includeDimensions=true){
            EditorGUILayout.Space();allocationOpen=EditorGUILayout.Foldout(allocationOpen,"WORLD GENERATION",true);if(!allocationOpen)return;
            if(includeDimensions)DrawPlotDimensions();
            EditorGUI.BeginChangeCheck();
            var category=(BuildingCategory)EditorGUILayout.EnumPopup("Category",draft.category);
            var frontage=(Frontage)EditorGUILayout.EnumPopup("Road frontage",draft.roadFrontage);
            var access=EditorGUILayout.Vector2IntField("Road access (-1 auto)",draft.roadAccessCell);
            int weight=Mathf.Max(0,EditorGUILayout.IntField(new GUIContent("Placement weight","Relative weight among eligible designs, not a percentage."),draft.placementWeight));
            bool rear=EditorGUILayout.Toggle("Rear expansion",draft.allowRearExpansion),side=EditorGUILayout.Toggle("Side expansion",draft.allowSideExpansion);
            bool mirror=EditorGUILayout.Toggle(new GUIContent("Mirror Property","Require two adjacent, opposite-handed copies of this design. Both must fit."),draft.allowMirroredPlots);
            bool unique=EditorGUILayout.Toggle("Unique per chunk",draft.uniquePerChunk);
            if(unique&&category==BuildingCategory.SemiDetached)EditorGUILayout.HelpBox("Unique buildings cannot form a mandatory same-design semi-detached pair.",MessageType.Warning);
            bool colony=EditorGUILayout.Toggle("Colony eligible",draft.colonyEligible);
            bool terrace=EditorGUILayout.Toggle("Terraced placement",draft.terraceConfigured?draft.terracedPlacement:category==BuildingCategory.Terraced);
            int minTerrace=terrace?SuiteNavigation.IntSlider("Minimum terrace length",Mathf.Clamp(draft.minimumTerraceLength,3,12),3,12):draft.minimumTerraceLength;
            if(terrace)EditorGUILayout.HelpBox("Requires matching party walls on both sides. Side expansion is disabled for terraces. Mirror plots remains independent.",MessageType.Info);
            int gap=draft.category==BuildingCategory.SemiDetached?SuiteNavigation.IntSlider("Pair side gap (m)",Mathf.Clamp(draft.semiDetachedGap,0,8),0,8):draft.semiDetachedGap;
            int re=SuiteNavigation.IntSlider("Maximum rear expansion (m)",draft.extraRearTiles,0,5),se=Mathf.Clamp(EditorGUILayout.IntField("Extra side tiles",draft.extraSideTiles),0,40);
            var ground=(BuildingPiece)EditorGUILayout.ObjectField("Expansion ground",draft.expansionGround,typeof(BuildingPiece),false);
            bool roof=draft.roofEnabled;
            var roofMat=draft.roofMaterial;
            if(EditorGUI.EndChangeCheck()){
                Change("Edit world generation metadata");draft.category=category;
                if(frontage!=draft.roadFrontage&&!BuildingTemplate.OnFrontage(access,draft.width,draft.depth,frontage))access=new Vector2Int(-1,-1);
                draft.roadFrontage=frontage;draft.roadAccessCell=access;draft.placementWeight=weight;draft.uniquePerChunk=unique;draft.colonyEligible=colony;
                draft.semiDetachedGap=gap;draft.allowRearExpansion=rear;draft.allowSideExpansion=side;draft.allowMirroredPlots=mirror;draft.terraceConfigured=true;draft.terracedPlacement=terrace;draft.minimumTerraceLength=minTerrace;draft.extraRearTiles=re;draft.extraSideTiles=se;
                draft.expansionGround=ground;draft.roofEnabled=roof;draft.roofMaterial=roofMat;
            }
            EditorGUILayout.LabelField("Logical plot items: "+draft.plotItems.Count);
            using(new EditorGUI.DisabledScope(true))EditorGUILayout.ObjectField("Published template",draft.worldTemplate,typeof(BuildingTemplate),false);
            if(draft.preserveImportedLayout)EditorGUILayout.HelpBox("Imported starter: original navigation is retained for visual-only edits. Layout edits must pass a new grid validation.",MessageType.Info);
            if(GUILayout.Button("Validate logical layout")){
                BuildingTemplate temp=null;try{temp=WorkshopWorldLibrary.CreateDraft(draft);status="Logical layout is spawnable.";}catch(Exception ex){status=ex.Message;}finally{if(temp!=null)DestroyImmediate(temp);}
            }
        }
        bool DrawSurfaceInspector(bool materialsOnly=false){
            if(SelectedWall==null&&SelectedFloor==null)return false;
            if(GUILayout.Button("Building properties")){OpenBuilding();GUIUtility.ExitGUI();return true;}
                EditorGUILayout.Space();var w=SelectedWall;var f=SelectedFloor;if(!materialsOnly&&w!=null&&DrawShop(w))return true;if(w!=null){if(!materialsOnly){EditorGUILayout.LabelField("SELECTED WALL",EditorStyles.boldLabel);if(WallTransform(w))return true;EditorGUILayout.LabelField($"{w.x}, {w.y} / {(w.vertical?"North–south":"East–west")}");EditorGUI.BeginChangeCheck();bool party=EditorGUILayout.Toggle("Party wall (solid)",w.partyWall);bool outside;WallKind kind;using(new EditorGUI.DisabledScope(party)){outside=EditorGUILayout.Toggle("Exterior thickness",party||w.exterior);kind=(WallKind)EditorGUILayout.EnumPopup("Type",party?WallKind.Solid:w.kind);}if(party){outside=true;kind=WallKind.Solid;}if(EditorGUI.EndChangeCheck()){
                        Change("Edit selected wall");
                        if(draft.Span(w)>1&&(kind!=w.kind||outside!=w.exterior||party!=w.partyWall))WorkshopOpenings.Clear(draft,w);
                        w.exterior=outside;w.partyWall=party;w.kind=kind;
                        if(kind==WallKind.Solid){w.insertPrefab=null;w.openingFrameMaterial=w.openingInsertMaterial=null;w.openingPaint?.Clear();w.doorColours?.Clear();w.doorTints?.Clear();w.doorColourSlot=w.doorColourRenderer=-1;}
                        if(draft.IsEntrance(w)&&kind!=WallKind.Door)draft.hasEntrance=false;
                    }
                    return true;
                    }
                    var kindNow=w.kind;
                    EditorGUI.BeginChangeCheck();
                    var ma=(Material)EditorGUILayout.ObjectField("Face A material",w.faceA,typeof(Material),false);var mb=(Material)EditorGUILayout.ObjectField("Face B material",w.faceB,typeof(Material),false);var mc=draft.cap;using(new EditorGUI.DisabledScope(true))EditorGUILayout.ObjectField("Fixed grey cap",mc,typeof(Material),false);var uvScale=EditorGUILayout.Vector2Field("Wall UV tiling",w.uvScale==Vector2.zero?Vector2.one:w.uvScale);var uvOffset=EditorGUILayout.Vector2Field("Wall UV offset",w.uvOffset);var frameMat=w.kind==WallKind.Solid?w.openingFrameMaterial:(Material)EditorGUILayout.ObjectField("Frame material",w.openingFrameMaterial,typeof(Material),false);var insertMat=w.kind==WallKind.Solid?w.openingInsertMaterial:(Material)EditorGUILayout.ObjectField("Insert material",w.openingInsertMaterial,typeof(Material),false);var insert=kindNow==WallKind.Solid?null:(GameObject)EditorGUILayout.ObjectField("Insert prefab",w.insertPrefab,typeof(GameObject),false);
                    if(EditorGUI.EndChangeCheck()){Change("Edit selected wall");w.faceA=ma;w.faceB=mb;w.cap=mc;w.uvScale=uvScale;w.uvOffset=uvOffset;w.openingFrameMaterial=kindNow==WallKind.Solid?null:frameMat;w.openingInsertMaterial=kindNow==WallKind.Solid?null:insertMat;if(w.insertPrefab!=insert){w.openingPaint?.Clear();w.doorColourSlot=w.doorColourRenderer=-1;w.doorColours?.Clear();w.doorTints?.Clear();}w.insertPrefab=insert;}DrawDoorColours(w);if(GUILayout.Button("Swap Face A / B")){Change("Swap wall faces");var tmp=w.faceA;w.faceA=w.faceB;w.faceB=tmp;}
                    if(GUILayout.Button("Reset wall UVs")){Change("Reset wall UVs");w.uvScale=Vector2.one;w.uvOffset=Vector2.zero;}
                    }
                if(f!=null){EditorGUILayout.LabelField("SELECTED FLOOR",EditorStyles.boldLabel);if(FloorTransform(f))return true;var mat=(Material)EditorGUILayout.ObjectField("Material",f.material,typeof(Material),false);if(mat!=f.material){Change("Edit floor material");f.material=mat;}using(new EditorGUI.DisabledScope(true))EditorGUILayout.ObjectField("Logical floor",f.piece,typeof(BuildingPiece),false);}

            return true;
        }
        void DrawDoorColours(WorkshopWall w){
            if(w.kind!=WallKind.Door||!w.exterior||w.shop?.palettes?.Count>0)return;
            if(!w.insertPrefab&&w.openingStyle==WorkshopOpeningStyle.GlassDouble)return;
            GUILayout.Label("Door colour variation",EditorStyles.boldLabel);
            Material original=w.openingInsertMaterial?w.openingInsertMaterial:draft.door;
            if(w.insertPrefab){
                var names=new List<string>{"Choose painted leaf slot"};
                var slots=new List<(int renderer,int slot,Material material)>{(-1,-1,null)};
                int index=0;
                var renderers=w.insertPrefab.GetComponentsInChildren<MeshRenderer>(true);
                for(int i=0;i<renderers.Length;i++){
                    var mats=renderers[i].sharedMaterials;
                    for(int j=0;j<mats.Length;j++){
                        var mat=WorkshopGeometry.OpeningPaintMaterial(w,i,j,mats[j]);
                        if(!mat)continue;
                        if(w.doorColourRenderer==i&&w.doorColourSlot==j)index=slots.Count;
                        names.Add($"{renderers[i].name} / {j} / {mat.name}");
                        slots.Add((i,j,mat));
                    }
                }
                int next=EditorGUILayout.Popup(index,names.ToArray());
                if(next!=index){Change("Choose door paint slot");w.doorColourRenderer=slots[next].renderer;w.doorColourSlot=slots[next].slot;}
                original=slots[next].material;
            }
            if(!original)return;
            GUILayout.Label("Default · "+original.name,EditorStyles.miniLabel);
            for(int i=0;i<(w.doorColours?.Count??0);i++){
                var colour=w.doorColours[i];
                if(GUILayout.Button("Remove  "+(colour?colour.name:"Missing"))){Change("Remove door colour");w.doorColours.RemoveAt(i);break;}
            }
            if(!original.HasProperty("_BaseColor")&&!original.HasProperty("_Color")){
                EditorGUILayout.HelpBox("This leaf material does not expose a tint.",MessageType.Info);return;
            }
            w.doorTints??=new List<Color>();
            int previewIndex=doorPreviewWall==w?doorPreviewIndex:-1;
            if(GUILayout.Button(previewIndex<0?"Preview: default ✓":"Preview default")){
                doorPreviewWall=w;doorPreviewIndex=-1;Repaint();
            }
            for(int i=0;i<w.doorTints.Count;i++){
                using(new EditorGUILayout.HorizontalScope()){
                    var colour=EditorGUILayout.ColorField(w.doorTints[i],GUILayout.Height(22));
                    if(colour!=w.doorTints[i]){Change("Edit door tint");w.doorTints[i]=colour;doorPreviewWall=w;doorPreviewIndex=i;}
                    if(SuiteNavigation.Button("Preview",previewIndex==i,GUILayout.Width(64))){doorPreviewWall=w;doorPreviewIndex=i;Repaint();}
                    if(GUILayout.Button("×",GUILayout.Width(24))){Change("Remove door tint");w.doorTints.RemoveAt(i);doorPreviewIndex=-1;GUIUtility.ExitGUI();}
                }
            }
            if(GUILayout.Button("Add Colour")){
                Change("Add door tint");w.doorTints.Add(Color.white);doorPreviewWall=w;doorPreviewIndex=w.doorTints.Count-1;GUIUtility.ExitGUI();
            }
        }
        WorkshopWall doorPreviewWall;
        int doorPreviewIndex=-1;
        MaterialPropertyBlock DoorPreview(WorkshopWall wall,Material material){
            if(wall==null||wall!=doorPreviewWall||doorPreviewIndex<0||doorPreviewIndex>=(wall.doorTints?.Count??0))return null;
            return WorkshopBuilding.Tint(material,wall.doorTints[doorPreviewIndex]);
        }
        MaterialPropertyBlock DoorPreview(WorkshopGeometry.Part part,int slot){
            if(part.slots==null||slot>=part.slots.Length||part.slots[slot].role!=-1)return null;
            return DoorPreview(part.slots[slot].lead,part.materials[slot]);
        }
        void DrawRightContent(){if(draft!=null){if(tool==Tool.Outdoor){DrawOutdoorSettings();return;}if(tool==Tool.Boundaries){DrawBoundaryInspector();return;}if(DrawMaterialInspector())return;if(tool==Tool.Roof||tool==Tool.Corner){if(tool==Tool.Roof)DrawRoofSettings();else DrawCornerInspector();return;}if(DrawGroundInspector()||DrawContextInspector()||DrawSurfaceInspector())return;EditorGUILayout.LabelField("BUILDING PROPERTIES",EditorStyles.boldLabel);EditorGUI.BeginChangeCheck();string name=EditorGUILayout.TextField("Name",draft.buildingName);float H=WorkshopDesign.StandardStoreyHeight;EditorGUILayout.LabelField("Storey height","2.5 m (standard)");float ext=SuiteNavigation.Slider("Exterior thickness",draft.exteriorThickness,.04f,.4f);float intr=SuiteNavigation.Slider("Interior thickness",draft.interiorThickness,.04f,.4f);float dw=draft.doorWidth,dh=draft.doorHeight,ww=draft.windowWidth,wh=draft.windowHeight,sill=draft.windowSill;if(EditorGUI.EndChangeCheck()){Change("Change module dimensions");draft.buildingName=name;draft.wallHeight=H;draft.exteriorThickness=ext;draft.interiorThickness=intr;draft.doorWidth=dw;draft.doorHeight=Mathf.Clamp(dh,.2f,H-.05f);draft.windowWidth=ww;draft.windowHeight=Mathf.Max(.2f,wh);draft.windowSill=Mathf.Clamp(sill,.05f,H-.2f);}
                if(draft.activeStorey==0)DrawAllocation();else{bool render=EditorGUILayout.Toggle("Render upper floor",draft.RenderFloor);if(render!=draft.RenderFloor){Change("Toggle upper floor surface");draft.upperStoreys[draft.activeStorey-1].renderFloor=render;}}if(GUILayout.Button(showExterior?"Hide roof":"Show roof")){threeD=true;SetRoofPreview(!showExterior);}EditorGUILayout.LabelField($"Plot: {draft.width} × {draft.depth} m");EditorGUILayout.LabelField($"{draft.walls.Count} wall edges • {draft.floors.Count} footprint cells");EditorGUILayout.HelpBox("Use the Doors / Windows palette for opening sizes. Wall UVs: one repeat per 1 × 2.5 m section.",MessageType.None);
                if(GUILayout.Button("Replace legacy wall placeholders")&&EditorUtility.DisplayDialog("UV checker","Replace missing faces and faces using the original Brick/Plaster placeholder assets on all storeys of this draft? Any deliberately painted faces using those same assets will also change. Other materials, openings, floors and roofs are untouched.","Replace","Cancel")){
                    var checker=WorkshopAssets.WallUVChecker();Change("Replace legacy wall placeholders");
                    int count=WorkshopAssets.ReplaceLegacyWallPlaceholders(draft,checker);
                    status=count+" wall faces set to UV checker.";RefreshAssets();
                }
                DrawWallDetailSettings();
                 EditorGUILayout.Space();EditorGUILayout.LabelField("ATTACHMENTS",EditorStyles.boldLabel);
                foreach(var attachment in draft.anchors)if(GUILayout.Button(attachment.label+" ("+attachment.x+","+attachment.y+")"))SelectAnchor(attachment);
                EditorGUILayout.Space();EditorGUILayout.LabelField("BAKE",EditorStyles.boldLabel);EditorGUILayout.LabelField("Visual-only prefab (no workshop colliders)",EditorStyles.miniLabel);EditorGUILayout.LabelField(draft.activeStorey>0?"Road entrance belongs to ground floor":draft.hasEntrance?"Road entrance assigned":"Road entrance not assigned",EditorStyles.miniLabel);using(new EditorGUI.DisabledScope(true))EditorGUILayout.ObjectField("Last prefab",draft.lastBakedPrefab,typeof(GameObject),false);}
        }
        void DrawBuildingSection(Section section){
            switch(section){
                case Section.General:
                    EditorGUILayout.LabelField("BUILDING PROPERTIES",EditorStyles.boldLabel);EditorGUI.BeginChangeCheck();string name=EditorGUILayout.TextField("Name",draft.buildingName);float H=WorkshopDesign.StandardStoreyHeight;EditorGUILayout.LabelField("Storey height","2.5 m (standard)");float ext=SuiteNavigation.Slider("Exterior thickness",draft.exteriorThickness,.04f,.4f);float intr=SuiteNavigation.Slider("Interior thickness",draft.interiorThickness,.04f,.4f);float dw=draft.doorWidth,dh=draft.doorHeight,ww=draft.windowWidth,wh=draft.windowHeight,sill=draft.windowSill;if(EditorGUI.EndChangeCheck()){Change("Change module dimensions");draft.buildingName=name;draft.wallHeight=H;draft.exteriorThickness=ext;draft.interiorThickness=intr;draft.doorWidth=dw;draft.doorHeight=Mathf.Clamp(dh,.2f,H-.05f);draft.windowWidth=ww;draft.windowHeight=Mathf.Max(.2f,wh);draft.windowSill=Mathf.Clamp(sill,.05f,H-.2f);}

                    DrawPlotDimensions();
                    if(draft.activeStorey!=0){
                        bool render=EditorGUILayout.Toggle("Render upper floor",draft.RenderFloor);
                        if(render!=draft.RenderFloor){Change("Toggle upper floor surface");draft.upperStoreys[draft.activeStorey-1].renderFloor=render;}
                    }
                    if(GUILayout.Button(showExterior?"Hide roof":"Show roof")){threeD=true;SetRoofPreview(!showExterior);}
                    break;
                case Section.World:
                    if(draft.activeStorey==0)DrawAllocation(false);
                    else EditorGUILayout.HelpBox("World generation settings belong to the ground storey.",MessageType.Info);
                    break;
                case Section.WallDetail:
                                    if(GUILayout.Button("Replace legacy wall placeholders")&&EditorUtility.DisplayDialog("UV checker","Replace missing faces and faces using the original Brick/Plaster placeholder assets on all storeys of this draft? Any deliberately painted faces using those same assets will also change. Other materials, openings, floors and roofs are untouched.","Replace","Cancel")){
                    var checker=WorkshopAssets.WallUVChecker();Change("Replace legacy wall placeholders");
                    int count=WorkshopAssets.ReplaceLegacyWallPlaceholders(draft,checker);
                    status=count+" wall faces set to UV checker.";RefreshAssets();
                }

                    DrawWallDetailSettings();break;
                case Section.Bands:DrawWallDetailSettings(true);break;
                case Section.Attachments:
                                     EditorGUILayout.Space();EditorGUILayout.LabelField("ATTACHMENTS",EditorStyles.boldLabel);
                foreach(var attachment in draft.anchors)if(GUILayout.Button(attachment.label+" ("+attachment.x+","+attachment.y+")"))SelectAnchor(attachment);

                    break;
                case Section.Validation:
                                    EditorGUILayout.Space();EditorGUILayout.LabelField("BAKE",EditorStyles.boldLabel);EditorGUILayout.LabelField("Visual-only prefab (no workshop colliders)",EditorStyles.miniLabel);EditorGUILayout.LabelField(draft.activeStorey>0?"Road entrance belongs to ground floor":draft.hasEntrance?"Road entrance assigned":"Road entrance not assigned",EditorStyles.miniLabel);using(new EditorGUI.DisabledScope(true))EditorGUILayout.ObjectField("Last prefab",draft.lastBakedPrefab,typeof(GameObject),false);

                    break;
            }
        }

    }
}
