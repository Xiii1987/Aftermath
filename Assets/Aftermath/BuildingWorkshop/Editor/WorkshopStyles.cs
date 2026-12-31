using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
namespace Aftermath.BuildingWorkshop.Editor
{
    public sealed partial class WorkshopWindow
    {
        [SerializeField] OpeningStyleAsset styleBrush;
        OpeningStyleAsset[] savedOpenings;
        OpeningStyleAsset pendingStyle;
        OpeningStyleAsset editingStyle;
        void EditDesign(){
            editingStyle=styleBrush;
            var a=pendingStyle=Instantiate(editingStyle);
            a.hideFlags=HideFlags.HideAndDontSave;
            styleWall=new WorkshopWall{kind=a.door?WallKind.Door:WallKind.Window,exterior=true};
            a.CopyTo(styleWall);a.detail=styleWall.architecturalDetail;
            styleScroll=Vector2.zero;ClearDetailMaterialPicker();GUI.FocusControl(null);ResetStyleCamera();
            GUIUtility.ExitGUI();
        }
        WorkshopWall styleWall;
        Vector2 styleScroll;
        bool StyleOpen=>pendingStyle||masonryOpen;
        OpeningStyleAsset[] SavedStyles()=>savedOpenings??=FindAssets<OpeningStyleAsset>("t:OpeningStyleAsset");
        void UseStyle(OpeningStyleAsset style){
            ClearDetailMaterialPicker();
            selectOnly=layerErase=false;
            openingChoice=-1;openingPrefab=null;styleBrush=style;
            openingTileSpan=style.span;openingHeight=style.height;openingSill=style.sill;openingWidth=style.width;
            openingRotation=Vector3.zero;
            status=SizeIssue(style.Preset())??("Selected "+style.displayName);
            Repaint();
        }
        static string InvalidDimensions(WorkshopOpenings.Preset p){
            if(p.span<1||!(p.width>=.1f&&p.width<=p.span))return "Width must fit the reserved tile span (minimum 0.1 m).";
            if(!(p.sill>=0&&p.height>=.1f)||float.IsInfinity(p.height+p.sill))return "Enter a finite height and a non-negative sill.";
            return null;
        }
        string SizeIssue(WorkshopOpenings.Preset p)=>StyleFit(draft,p);
        internal static string StyleFit(WorkshopDesign draft,WorkshopOpenings.Preset p){
            var invalid=InvalidDimensions(p);
            if(invalid!=null)return invalid;
            if(p.span>Mathf.Max(draft.width,draft.depth))return "The reserved span is larger than this plot.";
            if(p.sill>draft.wallHeight-.15f)return "The sill must start on this storey.";
            if(p.sill+p.height>draft.OpeningCeiling)return $"Opening requires {p.sill+p.height:0.###} m. Available height is {draft.OpeningCeiling:0.###} m. Placement blocked.";
            return null;
        }
        string StyleLocationIssue(WorkshopWall wall,WorkshopOpenings.Preset preset){
            if(!styleBrush||styleBrush.detail?.extension?.bay!=true)return null;
            if(draft.activeStorey!=0)return "Bay styles require a ground-floor wall.";
            var probe=Instantiate(draft);
            try{
                var target=probe.FindWall(wall.x,wall.y,wall.vertical);
                var leader=WorkshopOpenings.Apply(probe,target,WallKind.Window,preset);
                styleBrush.CopyTo(leader);
                return WorkshopGeometry.BayEligibility(probe,leader,leader.architecturalDetail.extension);
            }finally{DestroyImmediate(probe);}
        }
        Material previousGardenBrick,previousGardenStone;
        float previousGardenHeight,previousGardenDepth;
        int previousPierPitch;
        void RestoreWallStyle(){
            gardenBrick=previousGardenBrick;gardenStone=previousGardenStone;
            gardenWallHeight=previousGardenHeight;gardenWallDepth=previousGardenDepth;pierPitch=previousPierPitch;
        }
        void BeginStyle(){
            editingStyle=null;
            styleScroll=Vector2.zero;ClearDetailMaterialPicker();GUI.FocusControl(null);ResetStyleCamera();
            if(tool==Tool.Boundaries){
                previousGardenBrick=gardenBrick;previousGardenStone=gardenStone;
                previousGardenHeight=gardenWallHeight;previousGardenDepth=gardenWallDepth;previousPierPitch=pierPitch;
                masonryOpen=true;
            }
            else{
                var a=pendingStyle=CreateInstance<OpeningStyleAsset>();
                a.hideFlags=HideFlags.HideAndDontSave;a.door=tool==Tool.Door;
                a.displayName=a.door?"New door":"New window";
                var p=HasOpeningSelection&&!openingPrefab?CurrentOpening():OpeningPresets[0];
                a.width=p.width;a.height=p.height;a.span=p.span;a.sill=p.sill;a.profile=p.style;
                styleWall=new WorkshopWall{kind=a.door?WallKind.Door:WallKind.Window,exterior=true,architecturalDetail=a.detail};
                if(styleBrush)styleBrush.CopyTo(styleWall);
                var selected=SelectedWall;
                if(selected!=null&&!selected.insertPrefab&&selected.kind==styleWall.kind){
                    WorkshopGeometry.Opening(draft,selected,0,draft.Span(selected),out var l,out var r,out var low,out var high);
                    a.width=selected.openingWidth>0?selected.openingWidth:r-l;a.height=selected.openingHeight>0?selected.openingHeight:high-low;
                    a.sill=a.door?0:selected.openingSill>=0?selected.openingSill:low;a.span=draft.Span(selected);a.profile=selected.openingStyle;
                    styleWall.openingFrameMaterial=selected.openingFrameMaterial;styleWall.openingInsertMaterial=selected.openingInsertMaterial;
                    styleWall.architecturalDetail=selected.architecturalDetail?.Copy()??new WorkshopOpeningDetail();
                }
                a.detail=styleWall.architecturalDetail;a.frame=styleWall.openingFrameMaterial;a.insert=styleWall.openingInsertMaterial;
            }
            GUIUtility.ExitGUI();
        }
        void CloseStyle(){
            if(masonryOpen)RestoreWallStyle();
            if(pendingStyle&&!EditorUtility.IsPersistent(pendingStyle))DestroyImmediate(pendingStyle);
            editingStyle=null;pendingStyle=null;styleWall=null;masonryOpen=false;ReleaseStylePreview();ClearDetailMaterialPicker();GUI.FocusControl(null);
        }
        void SaveOpeningStyle(){
            var a=pendingStyle;
            if(editingStyle){
                var target=editingStyle;
                Undo.RecordObject(target,"Edit opening design");
                target.displayName=a.displayName.Trim();target.span=a.span;target.profile=a.profile;
                target.width=a.width;target.height=a.height;target.sill=a.sill;
                target.frame=a.frame;target.insert=a.insert;target.detail=a.detail.Copy();
                EditorUtility.SetDirty(target);AssetDatabase.SaveAssetIfDirty(target);
                if(elevations.TryGetValue(target.stableId,out var old)){
                    elevations.Remove(target.stableId);if(old)DestroyImmediate(old);
                }
                CloseStyle();UseStyle(target);GUIUtility.ExitGUI();return;
            }
            var folder=WorkshopAssets.Root+"/OpeningStyles";
            WorkshopAssets.Folder(folder);
            string file=AssetDatabase.GenerateUniqueAssetPath(folder+"/"+a.displayName.Trim()+".asset");
            a.stableId=Guid.NewGuid().ToString("N");a.hideFlags=HideFlags.None;
            AssetDatabase.CreateAsset(a,file);
            if(!EditorUtility.IsPersistent(a)){status="Could not save style.";return;}
            AssetDatabase.SaveAssetIfDirty(a);
            CloseStyle();savedOpenings=null;trayQuery="";UseStyle(a);GUIUtility.ExitGUI();
        }
        void DrawStyleDialog(){
            var ev=Event.current;
            if(ev.type==EventType.KeyDown&&ev.keyCode==KeyCode.Escape){
                ev.Use();if(detailMaterialAssign!=null)ClearDetailMaterialPicker();else CloseStyle();GUIUtility.ExitGUI();
            }
            using(new EditorGUILayout.HorizontalScope(EditorStyles.toolbar)){
                GUILayout.Label((editingStyle?"Edit Design   /   ":"Create Style   /   ")+(masonryOpen?"Brick garden wall":ToolName(tool)),EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                if(GUILayout.Button("Cancel",EditorStyles.toolbarButton)){CloseStyle();GUIUtility.ExitGUI();}
            }
            if(detailMaterialAssign!=null){if(GUILayout.Button("Return to style",EditorStyles.toolbarButton)){ClearDetailMaterialPicker();GUIUtility.ExitGUI();}TrayHeader();materialScroll=EditorGUILayout.BeginScrollView(materialScroll);try{DrawTrayAssets();}finally{EditorGUILayout.EndScrollView();}return;}
            EnsureStylePreview();
            using(new EditorGUILayout.HorizontalScope()){
                float left=Mathf.Clamp(position.width*.36f,260,440);
                using(new EditorGUILayout.VerticalScope("box",GUILayout.Width(left),GUILayout.ExpandHeight(true))){
                    styleScroll=EditorGUILayout.BeginScrollView(styleScroll);
                    try{
                        if(masonryOpen)WallStyleForm();else OpeningStyleForm(pendingStyle);
                    }finally{EditorGUILayout.EndScrollView();}
                }
                using(new EditorGUILayout.VerticalScope("box",GUILayout.ExpandWidth(true),GUILayout.ExpandHeight(true))){
                    using(new EditorGUILayout.HorizontalScope()){
                        GUILayout.Label("Live 3D preview",EditorStyles.boldLabel);
                        GUILayout.FlexibleSpace();
                        if(GUILayout.Button("Reset camera",GUILayout.Width(100))){ResetStyleCamera();Repaint();}
                    }
                    var area=GUILayoutUtility.GetRect(80,100,GUILayout.ExpandWidth(true),GUILayout.ExpandHeight(true));
                    DrawLiveStylePreview(area);
                    GUILayout.Label("Drag to orbit  ·  Scroll to zoom",EditorStyles.miniLabel);
                }
            }
        }
        void WallStyleForm(){
            BrowseDetailMaterial("Brick",gardenBrick,()=>gardenBrick,m=>gardenBrick=m);
            BrowseDetailMaterial("Slab / stone",gardenStone,()=>gardenStone,m=>gardenStone=m);
            gardenWallHeight=SuiteNavigation.Slider("Height (m)",gardenWallHeight,.4f,2.4f);
            gardenWallDepth=SuiteNavigation.Slider("Thickness (m)",gardenWallDepth,.1f,.45f);
            pierPitch=SuiteNavigation.IntSlider("Pier spacing (m)",pierPitch,1,2);
            if(stylePreviewIssue!=null)EditorGUILayout.HelpBox(stylePreviewIssue,MessageType.Warning);
            if(GUILayout.Button("Update Mockup"))UpdateStyleMockup();
            using(new EditorGUI.DisabledScope(!gardenBrick||!gardenStone||stylePreviewIssue!=null))
                if(GUILayout.Button("Save new wall style"))MakeGardenWall();
        }
        void OpeningStyleForm(OpeningStyleAsset a){
            a.detail=styleWall.architecturalDetail;
            a.displayName=EditorGUILayout.TextField("Style name",a.displayName);
            var tabs=new List<Section>{Section.Dimensions};
            if(a.door)tabs.Add(Section.Canopy);
            else{tabs.Add(Section.Frame);tabs.Add(Section.Glazing);tabs.Add(Section.Bay);}
            if(!a.detail.extension.bay)tabs.Add(Section.Trim);
            tabs.Add(Section.Materials);
            var section=Tabs("new."+tool,tabs);
            if(section==Section.Dimensions){
                a.span=EditorGUILayout.DelayedIntField("Tile span",a.span);
                a.width=EditorGUILayout.DelayedFloatField("Width (m)",a.width);
                a.height=EditorGUILayout.DelayedFloatField("Height (m)",a.height);
                if(a.door)a.profile=(WorkshopOpeningStyle)EditorGUILayout.EnumPopup("Door profile",a.profile);
                else a.sill=EditorGUILayout.DelayedFloatField("Sill (m)",a.sill);
            }else if(section==Section.Materials){
                BrowseDetailMaterial("Frame",a.frame,()=>a.frame,m=>a.frame=styleWall.openingFrameMaterial=m,draft.frame);
                BrowseDetailMaterial(a.door?"Leaf / insert":"Glazing",a.insert,()=>a.insert,m=>a.insert=styleWall.openingInsertMaterial=m,a.door&&a.profile!=WorkshopOpeningStyle.GlassDouble?draft.door:draft.glass);
            }else{
                DrawOpeningDetail(styleWall,section);a.detail=styleWall.architecturalDetail;
            }
            EnsureStylePreview();
            string issue=InvalidDimensions(a.Preset())??stylePreviewIssue;
            if(string.IsNullOrWhiteSpace(a.displayName)||a.displayName.IndexOfAny(System.IO.Path.GetInvalidFileNameChars())>=0||a.displayName.IndexOfAny("\\:*?\"<>|/".ToCharArray())>=0)issue="Enter a valid style name.";
            if(issue!=null)EditorGUILayout.HelpBox(issue,MessageType.Warning);
            else if(SizeIssue(a.Preset()) is string fit)EditorGUILayout.HelpBox(fit,MessageType.Info);
            if(GUILayout.Button("Update Mockup"))UpdateStyleMockup();
            using(new EditorGUI.DisabledScope(issue!=null))if(GUILayout.Button(editingStyle?"Save Design":"Create Style",GUILayout.Height(30)))SaveOpeningStyle();
        }
        PreviewRenderUtility styleRenderer;
        WorkshopGeometry.Result styleGeometry,styleUpper;
        WorkshopGeometry.Part styleRoof;
        Mesh styleWallMesh,stylePierMesh;
        string styleSignature,stylePreviewIssue;
        Vector3 styleTarget;
        float styleRadius=2,styleYaw=28,stylePitch=17,styleZoom=1;
        int styleOrbitControl;
        void ResetStyleCamera(){styleYaw=28;stylePitch=17;styleZoom=1;}
        void ReleaseStylePreview(){
            styleGeometry?.Dispose();styleGeometry=null;
            styleUpper?.Dispose();styleUpper=null;
            styleRoof?.Dispose();styleRoof=null;
            if(styleWallMesh)DestroyImmediate(styleWallMesh);
            if(stylePierMesh)DestroyImmediate(stylePierMesh);
            styleWallMesh=stylePierMesh=null;
            styleRenderer?.Cleanup();styleRenderer=null;
            styleSignature=stylePreviewIssue=null;styleOrbitControl=0;
        }
        void UpdateStyleMockup(){
            styleSignature=null;
            EnsureStylePreview();
            Repaint();
        }
        void EnsureStylePreview(){
            if(!StyleOpen)return;
            string signature=masonryOpen
                ? $"wall:{gardenWallHeight:R}:{gardenWallDepth:R}:{pierPitch}"
                : EditorJsonUtility.ToJson(pendingStyle);
            if(signature==styleSignature)return;
            styleSignature=signature;stylePreviewIssue=null;
            WorkshopGeometry.Result next=null,nextUpper=null;
            WorkshopGeometry.Part roof=null;
            WorkshopDesign fixture=null;
            Mesh wallMesh=null,pierMesh=null;
            try{
                if(masonryOpen){
                    wallMesh=WallModule(pierPitch,gardenWallHeight,gardenWallDepth,false);
                    pierMesh=WallModule(0,gardenWallHeight,gardenWallDepth,true);
                    if(styleWallMesh)DestroyImmediate(styleWallMesh);
                    if(stylePierMesh)DestroyImmediate(stylePierMesh);
                    styleWallMesh=wallMesh;stylePierMesh=pierMesh;
                    styleTarget=new Vector3(0,gardenWallHeight*.5f,0);styleRadius=Mathf.Max(1,pierPitch*.8f);
                    return;
                }
                var a=pendingStyle;
                var preset=a.Preset();
                var invalid=InvalidDimensions(preset);
                if(invalid!=null)throw new InvalidOperationException(invalid);
                if(preset.span>36)throw new InvalidOperationException("The preview supports up to 36 tiles.");
                fixture=CreateInstance<WorkshopDesign>();
                fixture.hideFlags=HideFlags.HideAndDontSave;
                fixture.width=preset.span+4;fixture.depth=6;
                fixture.brick=draft.brick;fixture.plaster=draft.plaster;fixture.cap=draft.cap;
                fixture.floor=draft.floor;fixture.frame=draft.frame;fixture.door=draft.door;fixture.glass=draft.glass;
                fixture.roofMaterial=draft.roofMaterial;fixture.RoofWallMaterial=draft.RoofWallMaterial;
                int right=preset.span+3;
                for(int x=1;x<right;x++){
                    fixture.walls.Add(new WorkshopWall{x=x,y=2});
                    fixture.walls.Add(new WorkshopWall{x=x,y=4});
                    for(int y=2;y<4;y++)fixture.floors.Add(new WorkshopFloor{x=x,y=y});
                }
                for(int y=2;y<4;y++){
                    fixture.walls.Add(new WorkshopWall{x=1,y=y,vertical=true});
                    fixture.walls.Add(new WorkshopWall{x=right,y=y,vertical=true});
                }
                if(a.detail?.extension?.bay==true&&a.detail.extension.twoStoreys){
                    var upper=fixture.AddStorey();
                    foreach(var w in fixture.walls)upper.walls.Add(new WorkshopWall{x=w.x,y=w.y,vertical=w.vertical});
                    if(a.detail.extension.integratedRoof){
                        upper.roofEnabled=true;upper.roofType=WorkshopRoofType.GabledTerrace;
                        upper.roofDirection=WorkshopRoofDirection.North;
                        upper.roofPitch=Mathf.Max(35,a.detail.extension.pitch+5);
                    }
                }
                var lead=WorkshopOpenings.Apply(fixture,fixture.FindWall(2,2,false),a.door?WallKind.Door:WallKind.Window,preset);
                a.CopyTo(lead);
                var error=WorkshopOpenings.Validate(fixture);
                if(error!=null)throw new InvalidOperationException(error);
                next=WorkshopGeometry.Build(fixture,fixture.brick);
                if(a.detail?.extension?.bay==true&&a.detail.extension.twoStoreys){
                    fixture.activeStorey=1;
                    nextUpper=WorkshopGeometry.Build(fixture,fixture.brick);
                    if(a.detail.extension.integratedRoof)roof=WorkshopRoof.Build(fixture,1);
                }
                styleUpper?.Dispose();styleUpper=nextUpper;nextUpper=null;
                styleGeometry?.Dispose();styleRoof?.Dispose();
                styleGeometry=next;styleRoof=roof;next=null;roof=null;
                styleTarget=new Vector3(2+preset.span*.5f,2,-(preset.sill+preset.height*.5f));
                styleRadius=Mathf.Max(1.2f,Mathf.Max(preset.width,preset.height)*.85f);
                if(a.detail?.extension?.bay==true&&a.detail.extension.twoStoreys){
                    styleTarget.z=-2.5f;styleRadius=Mathf.Max(styleRadius,3.6f);
                }
            }catch(Exception ex){
                stylePreviewIssue=ex.Message;
                if(!(ex is InvalidOperationException))Debug.LogException(ex);
            }finally{
                nextUpper?.Dispose();next?.Dispose();roof?.Dispose();
                if(fixture)DestroyImmediate(fixture);
                Repaint();
            }
        }
        void DrawLiveStylePreview(Rect area){
            var e=Event.current;
            int id=GUIUtility.GetControlID(FocusType.Passive,area);
            if(e.type==EventType.MouseDown&&e.button==0&&area.Contains(e.mousePosition)&&GUIUtility.hotControl==0){
                GUIUtility.hotControl=id;styleOrbitControl=id;e.Use();
            }else if(GUIUtility.hotControl==id&&styleOrbitControl==id){
                if(e.type==EventType.MouseDrag){
                    styleYaw+=e.delta.x*.6f;stylePitch=Mathf.Clamp(stylePitch+e.delta.y*.5f,-75,75);e.Use();Repaint();
                }else if(e.type==EventType.MouseUp){GUIUtility.hotControl=0;styleOrbitControl=0;e.Use();}
            }
            if(e.type==EventType.ScrollWheel&&area.Contains(e.mousePosition)){
                styleZoom=Mathf.Clamp(styleZoom*Mathf.Exp(e.delta.y*.08f),.35f,4);e.Use();Repaint();
            }
            if(e.type!=EventType.Repaint||area.width<2||area.height<2)return;
            if(masonryOpen?styleWallMesh==null:styleGeometry==null){EditorGUI.DrawRect(area,Charcoal);return;}
            if(styleRenderer==null){
                styleRenderer=new PreviewRenderUtility();
                styleRenderer.ambientColor=new Color(.65f,.65f,.65f);
                styleRenderer.lights[0].intensity=1.25f;
                styleRenderer.lights[0].transform.rotation=Quaternion.Euler(35,25,0);
                styleRenderer.lights[1].intensity=.8f;
            }
            var camera=styleRenderer.camera;
            camera.clearFlags=CameraClearFlags.Color;camera.backgroundColor=new Color(.16f,.18f,.19f);
            camera.orthographic=true;camera.nearClipPlane=.05f;camera.farClipPlane=500;
            camera.orthographicSize=styleRadius*styleZoom*Mathf.Max(1,area.height/area.width);
            var up=masonryOpen?Vector3.up:Vector3.back;
            var direction=masonryOpen?Quaternion.Euler(-stylePitch,styleYaw,0)*Vector3.back:
                Quaternion.AngleAxis(styleYaw,up)*Quaternion.AngleAxis(stylePitch,Vector3.right)*new Vector3(0,-1,0);
            camera.transform.position=styleTarget+direction.normalized*20;
            camera.transform.rotation=Quaternion.LookRotation(styleTarget-camera.transform.position,up);
            styleRenderer.BeginPreview(area,GUIStyle.none);
            Texture image=null;
            try{
                void DrawPart(WorkshopGeometry.Part p,bool upper=false){
                    if(p?.mesh==null)return;
                    for(int i=0;i<p.mesh.subMeshCount;i++){
                        var mat=p.materials!=null&&i<p.materials.Length?p.materials[i]:null;
                        if(mat)styleRenderer.DrawMesh(p.mesh,upper?Matrix4x4.Translate(Vector3.back*WorkshopDesign.StandardStoreyHeight)*p.matrix:p.matrix,mat,i);
                    }
                }
                if(masonryOpen){
                    var mats=new[]{gardenBrick?gardenBrick:draft.brick,gardenStone?gardenStone:draft.cap};
                    void Module(Mesh mesh,float x){
                        if(!mesh)return;
                        for(int i=0;i<mesh.subMeshCount;i++)if(mats[i])
                            styleRenderer.DrawMesh(mesh,Matrix4x4.Translate(Vector3.right*x),mats[i],i);
                    }
                    Module(styleWallMesh,0);Module(stylePierMesh,-pierPitch*.5f);Module(stylePierMesh,pierPitch*.5f);
                }else{
                    DrawPart(styleGeometry.shell);DrawPart(styleGeometry.ground);
                    foreach(var p in styleGeometry.inserts)DrawPart(p);
                    if(styleUpper!=null){
                        DrawPart(styleUpper.shell,true);
                        foreach(var part in styleUpper.inserts)DrawPart(part,true);
                    }
                    DrawPart(styleRoof,true);
                }
                styleRenderer.Render(true);
            }finally{image=styleRenderer.EndPreview();}
            if(image)GUI.DrawTexture(area,image,ScaleMode.StretchToFill,false);
        }
        readonly Dictionary<string,Texture2D> elevations=new Dictionary<string,Texture2D>();
        void CachedElevation(Rect tile,WorkshopOpenings.Preset p,OpeningStyleAsset a){
            if(Event.current.type!=EventType.Repaint||InvalidDimensions(p)!=null)return;
            string key=a?a.stableId:tool+"."+p.name;
            if(string.IsNullOrEmpty(key))return;
            if(!elevations.TryGetValue(key,out var image)||!image){
                const int width=180,height=124;
                var pixels=new Color32[width*height];
                void Fill(Rect r,Color c){
                    int left=Mathf.Max(0,Mathf.RoundToInt(r.xMin)),right=Mathf.Min(width,Mathf.RoundToInt(r.xMax));
                    int top=Mathf.Max(0,Mathf.RoundToInt(r.yMin)),bottom=Mathf.Min(height,Mathf.RoundToInt(r.yMax));
                    for(int y=top;y<bottom;y++)for(int x=left;x<right;x++)pixels[(height-y-1)*width+x]=c;
                }
                StylePreview(new Rect(0,0,width,height),p,a,Fill);
                image=new Texture2D(width,height,TextureFormat.RGBA32,true){hideFlags=HideFlags.HideAndDontSave};
                image.SetPixels32(pixels);image.Apply(true,true);elevations[key]=image;
            }
            GUI.DrawTexture(tile,image,ScaleMode.ScaleToFit);
        }
        void StylePreview(Rect area,WorkshopOpenings.Preset p,OpeningStyleAsset a,Action<Rect,Color> fillRect=null){
            fillRect??=Shade;
            if(Event.current.type!=EventType.Repaint||InvalidDimensions(p)!=null)return;
            float scale=Mathf.Min((area.width-12)/p.width,(area.height-10)/p.height);
            float w=scale*p.width,h=scale*p.height;
            var rect=new Rect(area.center.x-w/2,area.center.y-h/2,w,h);
            var f=a?a.detail?.windowFrame:null;
            var frame=ColorOf(a?a.frame:null,new Color(.79f,.82f,.79f));
            bool door=tool==Tool.Door;
            var fill=ColorOf(a?a.insert:null,door&&p.style!=WorkshopOpeningStyle.GlassDouble?new Color(.35f,.26f,.17f):new Color(.24f,.42f,.5f));
            float t=Mathf.Clamp((f?.width??.045f)*scale,1,Mathf.Max(1,Mathf.Min(w,h)*.3f));
            fillRect(rect,frame);fillRect(new Rect(rect.x+t,rect.y+t,Mathf.Max(0,w-2*t),Mathf.Max(0,h-2*t)),fill);
            int cols=door?(p.style==WorkshopOpeningStyle.Double||p.style==WorkshopOpeningStyle.GlassDouble?1:0):Mathf.Clamp(f?.verticalBars??0,0,8);
            int rows=door?(p.style==WorkshopOpeningStyle.Shutter?10:0):Mathf.Clamp(f?.horizontalBars??0,0,8);
            float bar=Mathf.Max(1,scale*(f?.barWidth??.02f));
            for(int i=1;i<=cols;i++){
                float dx=f!=null&&(f.verticalBarIndex<0||f.verticalBarIndex==i-1)?f.verticalOffset:0;
                fillRect(new Rect(rect.x+w*(i+dx)/(cols+1)-bar/2,rect.y,bar,h),frame);
            }
            for(int i=1;i<=rows;i++){
                float dy=f!=null&&(f.horizontalBarIndex<0||f.horizontalBarIndex==i-1)?f.horizontalOffset:0;
                fillRect(new Rect(rect.x,rect.yMax-h*(i+dy)/(rows+1)-bar/2,w,bar),frame);
            }
        }
    }
}
