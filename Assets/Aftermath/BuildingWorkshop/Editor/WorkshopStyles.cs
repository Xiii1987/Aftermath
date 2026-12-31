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
        void BeginStyle(){
            styleScroll=Vector2.zero;ClearDetailMaterialPicker();GUI.FocusControl(null);
            if(tool==Tool.Boundaries)masonryOpen=true;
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
            if(pendingStyle&&!EditorUtility.IsPersistent(pendingStyle))DestroyImmediate(pendingStyle);
            pendingStyle=null;styleWall=null;masonryOpen=false;ClearDetailMaterialPicker();GUI.FocusControl(null);
        }
        void SaveOpeningStyle(){
            var a=pendingStyle;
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
                GUILayout.Label("Create Style   /   "+(masonryOpen?"Brick garden wall":ToolName(tool)),EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                if(GUILayout.Button("Cancel",EditorStyles.toolbarButton)){CloseStyle();GUIUtility.ExitGUI();}
            }
            if(detailMaterialAssign!=null){TrayHeader();materialScroll=EditorGUILayout.BeginScrollView(materialScroll);try{DrawTrayAssets();}finally{EditorGUILayout.EndScrollView();}return;}
            using(new EditorGUILayout.HorizontalScope()){
                GUILayout.FlexibleSpace();
                using(new EditorGUILayout.VerticalScope("box",GUILayout.Width(Mathf.Min(680,position.width-40)))){
                    styleScroll=EditorGUILayout.BeginScrollView(styleScroll);
                    try{
                        if(masonryOpen)WallStyleForm();else OpeningStyleForm(pendingStyle);
                    }finally{EditorGUILayout.EndScrollView();}
                }
                GUILayout.FlexibleSpace();
            }
        }
        void WallStyleForm(){
            BrowseDetailMaterial("Brick",gardenBrick,()=>gardenBrick,m=>gardenBrick=m);
            BrowseDetailMaterial("Slab / stone",gardenStone,()=>gardenStone,m=>gardenStone=m);
            gardenWallHeight=SuiteNavigation.Slider("Height (m)",gardenWallHeight,.4f,2.4f);
            gardenWallDepth=SuiteNavigation.Slider("Thickness (m)",gardenWallDepth,.1f,.45f);
            pierPitch=SuiteNavigation.IntSlider("Pier spacing (m)",pierPitch,1,2);
            var area=GUILayoutUtility.GetRect(200,145,GUILayout.ExpandWidth(true));
            float scale=Mathf.Min(130/(gardenWallHeight+.3f),area.width/(pierPitch+.5f));
            float h=scale*gardenWallHeight,w=scale*pierPitch,d=(gardenWallDepth+.12f)*scale;
            float x=area.center.x-w*.5f;
            var brick=ColorOf(gardenBrick,new Color(.6f,.32f,.22f));var stone=ColorOf(gardenStone,Color.grey);
            Shade(new Rect(x,area.yMax-h,w,h),brick);Shade(new Rect(x,area.yMax-h-4,w,4),stone);
            for(int i=0;i<2;i++){
                Shade(new Rect(x+i*w-d/2,area.yMax-h-10,d,h+10),brick*.9f);
                Shade(new Rect(x+i*w-d/2-1,area.yMax-h-14,d+2,4),stone);
            }
            using(new EditorGUI.DisabledScope(!gardenBrick||!gardenStone))
                if(GUILayout.Button("Save new wall style"))MakeGardenWall();
        }
        void OpeningStyleForm(OpeningStyleAsset a){
            a.detail=styleWall.architecturalDetail;
            a.displayName=EditorGUILayout.TextField("Style name",a.displayName);
            StylePreview(GUILayoutUtility.GetRect(180,128,GUILayout.ExpandWidth(true)),a.Preset(),a);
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
            string issue=InvalidDimensions(a.Preset());
            if(string.IsNullOrWhiteSpace(a.displayName)||a.displayName.IndexOfAny(System.IO.Path.GetInvalidFileNameChars())>=0||a.displayName.IndexOfAny("\\:*?\"<>|/".ToCharArray())>=0)issue="Enter a valid style name.";
            if(issue!=null)EditorGUILayout.HelpBox(issue,MessageType.Warning);
            else if(SizeIssue(a.Preset()) is string fit)EditorGUILayout.HelpBox(fit,MessageType.Info);
            using(new EditorGUI.DisabledScope(issue!=null))if(GUILayout.Button("Create Style",GUILayout.Height(30)))SaveOpeningStyle();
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
