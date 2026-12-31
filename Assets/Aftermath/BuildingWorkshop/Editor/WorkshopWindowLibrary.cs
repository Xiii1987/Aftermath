using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Aftermath.BuildingWorkshop.Editor
{
    public sealed partial class WorkshopWindow
    {
        Action<Material> detailMaterialAssign;
        Func<Material> detailMaterialRead;
        string detailMaterialLabel;
        void ClearDetailMaterialPicker(){detailMaterialAssign=null;detailMaterialRead=null;detailMaterialLabel=null;}
        void BrowseDetailMaterial(string label,Material current,Func<Material> read,Action<Material> assign,Material inherited=null){
            MaterialCard(label,current,inherited,()=>{
                detailMaterialLabel=label;detailMaterialRead=read;detailMaterialAssign=assign;Repaint();
            });
        }
        void MaterialCard(string label,Material current,Material inherited,Action browse,string button="Browse materials",string fallback="Default"){
            var material=current?current:inherited;
            var caption=material?material.name+(current?"":" (inherited)"):fallback;
            using(new EditorGUILayout.HorizontalScope(EditorStyles.helpBox)){
                var rect=GUILayoutUtility.GetRect(48,48,GUILayout.Width(48),GUILayout.Height(48));
                var thumb=AssetThumbnail(material);
                if(thumb){
                    var previous=GUI.color;
                    if(material&&material.HasProperty("_BaseMap")&&thumb==material.GetTexture("_BaseMap"))
                        GUI.color=previous*ColorOf(material,Color.white);
                    GUI.DrawTexture(rect,thumb,ScaleMode.ScaleToFit);
                    GUI.color=previous;
                }else EditorGUI.DrawRect(rect,ColorOf(material,new Color(.3f,.3f,.3f)));
                TrackAssetHover(material,caption,rect);
                using(new EditorGUILayout.VerticalScope()){
                    GUILayout.Label(label,EditorStyles.miniBoldLabel);
                    GUILayout.Label(new GUIContent(caption,caption),EditorStyles.wordWrappedMiniLabel);
                    if(browse!=null&&GUILayout.Button(button))browse();
                }
            }
        }
        void DrawPlinth(PlinthOptions p,WorkshopWall wall=null){
            p.enabled=EditorGUILayout.Toggle("Base plinth",p.enabled);
            if(!p.enabled)return;
            using(new EditorGUILayout.HorizontalScope()){DrawProfileIcon(PlinthIcon(p.profile));p.profile=(PlinthProfile)EditorGUILayout.EnumPopup("Plinth profile",p.profile);}
            p.height=SuiteNavigation.Slider("Plinth height (m)",p.height,.03f,.9f);
            p.offset=SuiteNavigation.Slider("Plinth offset (m)",p.offset,0,1.5f);
            p.projection=SuiteNavigation.Slider("Plinth projection (m)",p.projection,.003f,.12f);
            p.startExtension=SuiteNavigation.Slider("Start extension (m)",p.startExtension,0,1);
            p.endExtension=SuiteNavigation.Slider("End extension (m)",p.endExtension,0,1);
            BrowseDetailMaterial("Plinth",p.material,()=>wall!=null?wall.localPlinth.material:draft.WallDetail.plinthMaterial,m=>{
                Change("Paint plinth");if(wall!=null){wall.localPlinth.material=m;}else{var detail=draft.WallDetail.Copy();detail.plinthMaterial=m;draft.WallDetail=detail;}
            });
        }
        void DrawWallPlinth(WorkshopWall wall){
            if(wall.partyWall)return;
            EditorGUI.BeginChangeCheck();
            bool local=EditorGUILayout.Toggle("Override plinth",wall.overridePlinth);
            var p=draft.WallDetail.PlinthFor(wall).Copy();
            if(local)DrawPlinth(p,wall);
            if(EditorGUI.EndChangeCheck()){
                Change("Override wall plinth");
                wall.overridePlinth=local;
                if(local)wall.localPlinth=p;
            }
        }
        int facadeLength=1;
        bool facadeReverse;
        static WorkshopFacade NewFacadeTreatment()=>new WorkshopFacade{leftBorder=0,rightBorder=0,bottomBorder=0,topBorder=0};
        void DrawWallFacade(WorkshopWall wall){
            var topology=new WorkshopGeometry.ExteriorTopology(draft,draft.activeStorey);
            var run=WorkshopGeometry.FacadeRun(draft,wall,topology);
            if(run.Count==0)return;
            EditorGUILayout.Space();EditorGUILayout.LabelField("FAÇADE TREATMENT",EditorStyles.boldLabel);
            var opt=wall.facade?.Copy()??NewFacadeTreatment();
            EditorGUI.BeginChangeCheck();
            opt.enabled=EditorGUILayout.Toggle("Recessed façade",opt.enabled);
            if(opt.enabled){
                var style=(WorkshopFacadeStyle)EditorGUILayout.EnumPopup("Preset",opt.style);
                if(style!=opt.style){
                    opt.style=style;
                    opt.courses=style==WorkshopFacadeStyle.TileHanging||style==WorkshopFacadeStyle.TimberCladding;
                    opt.courseSpacing=style==WorkshopFacadeStyle.TimberCladding?.15f:.20f;
                    opt.courseLip=style==WorkshopFacadeStyle.TimberCladding?.008f:.012f;
                }
                float maxDepth=Mathf.Max(0,draft.Thickness(wall)*.5f-.015f);
                opt.recess=SuiteNavigation.Slider("Recess (m)",opt.recess,0,maxDepth);
                BrowseDetailMaterial("Panel material",opt.material,()=>wall.facade?.material,m=>{
                    var copy=wall.facade?.Copy()??opt.Copy();copy.material=m;
                    Change("Paint façade panel");WorkshopGeometry.AssignFacade(draft,wall,copy);
                });
                opt.leftBorder=SuiteNavigation.Slider("Start border (m)",opt.leftBorder,0,1);
                opt.rightBorder=SuiteNavigation.Slider("End border (m)",opt.rightBorder,0,1);
                opt.bottomBorder=SuiteNavigation.Slider("Bottom border (m)",opt.bottomBorder,0,draft.wallHeight*.48f);
                opt.topBorder=SuiteNavigation.Slider("Top border (m)",opt.topBorder,0,draft.wallHeight*.48f);
                opt.courses=EditorGUILayout.Toggle("Overlapping courses",opt.courses);
                if(opt.courses){
                    opt.courseSpacing=SuiteNavigation.Slider("Course spacing (m)",opt.courseSpacing,.08f,.6f);
                    opt.courseLip=SuiteNavigation.Slider("Course lip (m)",opt.courseLip,0,Mathf.Max(0,Mathf.Min(.06f,opt.recess-.001f)));
                    if(opt.style==WorkshopFacadeStyle.TileHanging)TileControls(ref opt.tiles);
                }
                EditorGUILayout.HelpBox("Apply to a straight run for a single continuous panel. Existing openings are cut out; the inner wall and plot stay fixed. Presets change geometry only; choose a suitable material.",MessageType.None);
            }
            if(EditorGUI.EndChangeCheck()){Change("Edit façade treatment");WorkshopGeometry.AssignFacade(draft,wall,opt);}
            if(run.Count>1){
                int at=run.IndexOf(draft.OpeningLeader(wall));
                if(at>=0){
                    facadeReverse=EditorGUILayout.Toggle("Reverse direction",facadeReverse);
                    int limit=facadeReverse?at+1:run.Count-at;
                    facadeLength=limit==1?1:SuiteNavigation.IntSlider("Run length",Mathf.Clamp(facadeLength,1,limit),1,limit);
                    var chosen=run.GetRange(facadeReverse?at+1-facadeLength:at,facadeLength);
                    var first=chosen[0];var last=chosen[chosen.Count-1];
                    var rect=GUILayoutUtility.GetRect(1,14);
                    for(int i=0;i<run.Count;i++)
                        EditorGUI.DrawRect(new Rect(rect.x+rect.width*i/run.Count,rect.y,Mathf.Max(1,rect.width/run.Count-1),12),
                            chosen.Contains(run[i])?new Color(.22f,.8f,.53f):Color.gray);
                    GUILayout.Label($"({first.x}, {first.y}) to ({last.x}, {last.y}) • {chosen.Count} pieces");
                    if(GUILayout.Button(opt.enabled?"Apply façade to length":"Disable façade on length")){
                        Change("Set façade length");foreach(var piece in chosen)WorkshopGeometry.AssignFacade(draft,piece,opt);
                    }
                }
            }
            if(run.Count>1&&GUILayout.Button(opt.enabled?"Apply façade to straight run":"Disable façade on straight run")){
                Change("Set façade across wall run");foreach(var w in run)WorkshopGeometry.AssignFacade(draft,w,opt);
            }
        }
        const string AttachmentFolder=WorkshopAssets.Root+"/Attachments";
        string OpeningCategoryFolder=>OpeningsFolder+(tool==Tool.Door?"/Doors":"/Windows");
        GameObject attachmentBrush;
        int roofPalette;
        Material inspectedMaterial;
        MaterialEditor materialEditor;
        GameObject importCandidate;
        string importContext;
        GameObject[] doorAssets,windowAssets,attachmentAssets;
        GameObject[] FindCategoryAssets(string folder){
            if(folder==AttachmentFolder)return attachmentAssets??(attachmentAssets=FindAssets<GameObject>("t:Prefab",folder));
            if(folder.EndsWith("/Doors",StringComparison.Ordinal))return doorAssets??(doorAssets=FindAssets<GameObject>("t:Prefab",folder));
            return windowAssets??(windowAssets=FindAssets<GameObject>("t:Prefab",folder));
        }
        void ClearCategoryCache(){doorAssets=windowAssets=attachmentAssets=null;}
        void DrawImportControls(string folder,string label,Action<GameObject> assign){
            if(importContext!=folder){importContext=folder;importCandidate=null;importOpen=false;}
            if(!(importOpen=EditorGUILayout.Foldout(importOpen,"Import "+label,true)))return;
            importCandidate=(GameObject)EditorGUILayout.ObjectField("Prefab",importCandidate,typeof(GameObject),false);
            using(new EditorGUI.DisabledScope(importCandidate==null)){
                if(GUILayout.Button("Import into Workshop")){
                    var path=AssetDatabase.GetAssetPath(importCandidate);
                    if(string.IsNullOrEmpty(path)||!path.EndsWith(".prefab",StringComparison.OrdinalIgnoreCase)){
                        status="Create a Unity prefab from your model first.";return;
                    }
                    WorkshopAssets.Folder(folder);
                    GameObject asset=importCandidate;
                    if(!path.StartsWith(folder+"/",StringComparison.Ordinal)){
                        var dest=AssetDatabase.GenerateUniqueAssetPath(folder+"/"+System.IO.Path.GetFileName(path));
                        if(!AssetDatabase.CopyAsset(path,dest)){status="Unable to copy prefab.";return;}
                        asset=AssetDatabase.LoadAssetAtPath<GameObject>(dest);
                    }
                    if(asset!=null){assign(asset);ClearCategoryCache();RefreshAssets();status="Imported "+asset.name;}
                }
            }
        }
        [SerializeField] float materialIconSize=84;
        void DrawAssetGrid<T>(T[] assets,T selected,Action<T> choose,string defaultLabel) where T:Object{
            if(assets==null)assets=Array.Empty<T>();

            assets=Array.FindAll(assets,a=>a&&Matches(a.name));
            float size=TraySize;
            int first=defaultLabel==null?0:1;int count=assets.Length+first;
            int columns=Mathf.Max(1,Mathf.FloorToInt(PaletteGridWidth/(size+10)));
            for(int i=0;i<count;){
                EditorGUILayout.BeginHorizontal();
                for(int col=0;col<columns&&i<count;col++,i++){
                    T asset=first==1&&i==0?null:assets[i-first];string label=asset==null?defaultLabel:asset.name;
                    EditorGUILayout.BeginVertical(GUILayout.Width(size+4));
                    var old=GUI.backgroundColor;if(asset==selected)GUI.backgroundColor=new Color(.45f,.8f,.65f);
                    if(GUILayout.Button(AssetTileContent(asset,label),GUILayout.Width(size),GUILayout.Height(size*.69f)))choose(asset);
                    TrackAssetHover(asset,label,GUILayoutUtility.GetLastRect());GUI.backgroundColor=old;GUILayout.Label(label,EditorStyles.wordWrappedMiniLabel,GUILayout.Width(size));EditorGUILayout.EndVertical();
                }
                GUILayout.FlexibleSpace();EditorGUILayout.EndHorizontal();
            }
        }
        void AssignAttachment(GameObject asset){
            selectOnly=layerErase=false;attachmentBrush=asset;
            if(asset!=null&&replaceAttachment&&SelectedAttachment!=null){Change("Assign attachment model");SelectedAttachment.prefab=asset;replaceAttachment=false;}
        }
        void InspectMaterial(Material m){
            if(m==inspectedMaterial&&materialEditor!=null)return;
            ReleaseMaterialInspector();inspectedMaterial=m;
            if(m!=null)materialEditor=(MaterialEditor)UnityEditor.Editor.CreateEditor(m,typeof(MaterialEditor));
        }
        void ReleaseMaterialInspector(){
            if(materialEditor!=null)DestroyImmediate(materialEditor);
            materialEditor=null;inspectedMaterial=null;
        }
        bool wallDetailOpen=true;
        void DrawWallDetailSettings(bool bandsOnly=false){
            EditorGUILayout.Space();
            wallDetailOpen=EditorGUILayout.Foldout(wallDetailOpen,"ARCHITECTURAL WALL DETAILING",true);
            if(!wallDetailOpen)return;
            var settings=draft.WallDetail.Copy();
            EditorGUI.BeginChangeCheck();
            EditorGUILayout.LabelField("Walls · "+(draft.activeStorey==0?"Ground":"Storey "+draft.activeStorey),EditorStyles.boldLabel);
            if(!bandsOnly){
            bool custom=EditorGUILayout.Toggle("Override thickness",settings.overrideThickness);
            if(custom&&!settings.overrideThickness){
                settings.exteriorThickness=draft.exteriorThickness;
                settings.interiorThickness=draft.interiorThickness;
            }
            settings.overrideThickness=custom;
            if(custom){
                settings.exteriorThickness=SuiteNavigation.Slider("Exterior (m)",settings.exteriorThickness,.04f,.6f);
                settings.interiorThickness=SuiteNavigation.Slider("Interior (m)",settings.interiorThickness,.04f,.6f);
            }
            settings.outwardProjection=SuiteNavigation.Slider("Project exterior (m)",settings.outwardProjection,0,.3f);
            void DrawBand(string label,WorkshopWallBand band){
                band.enabled=EditorGUILayout.Toggle(label,band.enabled);
                if(!band.enabled)return;
                using(new EditorGUI.IndentLevelScope()){
                    band.profile=(WallBandProfile)EditorGUILayout.EnumPopup("Profile",band.profile);
                    band.height=SuiteNavigation.Slider("Height (m)",band.height,.03f,draft.wallHeight*.5f);
                    band.offset=SuiteNavigation.Slider("Inset from edge (m)",band.offset,0,draft.wallHeight-band.height);
                    band.projection=SuiteNavigation.Slider("Projection (m)",band.projection,.005f,.18f);
                    band.material=WorkshopMaterialField(label+" material",band.material);
                    band.tiling=EditorGUILayout.Vector2Field("UV tiling",band.tiling);
                    band.uvOffset=EditorGUILayout.Vector2Field("UV offset",band.uvOffset);
                }
            }
            DrawBand("Top edge trim",settings.topBand);
            DrawBand("Bottom edge trim",settings.bottomBand);
            }
            if(!bandsOnly){
            settings.corners=EditorGUILayout.Toggle("Corner trim",settings.corners);
            if(settings.corners){
                using(new EditorGUILayout.HorizontalScope()){DrawProfileIcon(CornerIcon(settings.cornerProfile));settings.cornerProfile=(WorkshopCornerProfile)EditorGUILayout.EnumPopup("Corner profile",settings.cornerProfile);}
                settings.cornerSegmentHeight=SuiteNavigation.Slider("Course height",settings.cornerSegmentHeight,.05f,.6f);
                settings.cornerMortarGap=SuiteNavigation.Slider("Mortar gap",settings.cornerMortarGap,0,.05f);
                settings.reverseCorners=EditorGUILayout.Toggle("Reverse courses",settings.reverseCorners);
                settings.cornerWidth=SuiteNavigation.Slider("Corner width (m)",settings.cornerWidth,.06f,.45f);
                settings.cornerMaterial=WorkshopMaterialField("Corner material",settings.cornerMaterial);
            }
            }
            if(bandsOnly){
            var plinth=settings.PlinthFor(null);
            DrawPlinth(plinth);
            settings.plinth=plinth.enabled;
            settings.plinthProfile=plinth.profile;
            settings.plinthHeight=plinth.height;
            settings.plinthProjection=plinth.projection;
            settings.plinthStart=plinth.startExtension;settings.plinthEnd=plinth.endExtension;
            settings.plinthOffset=plinth.offset;
            settings.plinthMaterial=plinth.material;
            if(draft.activeStorey+1<draft.StoreyCount){
                settings.stringCourse=EditorGUILayout.Toggle("Storey band",settings.stringCourse);
                if(settings.stringCourse){
                    settings.courseHeight=SuiteNavigation.Slider("Band height (m)",settings.courseHeight,.03f,.4f);
                    settings.courseProfile=(WorkshopWallDetail.CourseProfile)EditorGUILayout.EnumPopup("Band profile",settings.courseProfile);
                    settings.courseStart=SuiteNavigation.Slider("Start extension (m)",settings.courseStart,-.25f,.25f);
                    settings.courseEnd=SuiteNavigation.Slider("End extension (m)",settings.courseEnd,-.25f,.25f);
                    BrowseDetailMaterial("Band material",settings.courseMaterial,()=>draft.WallDetail.courseMaterial,m=>{
                        Change("Paint storey band");draft.WallDetail.courseMaterial=m;
                    },draft.cap??draft.brick);
                }
            }
            }
            settings.projection=SuiteNavigation.Slider("Corner / band projection (m)",settings.projection,.003f,.12f);
            if(EditorGUI.EndChangeCheck()){Change("Edit wall detailing");draft.WallDetail=settings;}
            EditorGUILayout.HelpBox("Exposed wall corners only. Use Corner detailing to override individual corners. Party walls and opening clearances are preserved. Trim uses shared materials and bakes into the shell.",MessageType.None);
            if(GUILayout.Button("Procedural brick lab"))WorkshopBrickLab.Open(RegisterMaterial);
        }
        // Draw shader properties directly rather than depending on the
        // MaterialEditor Inspector layout/expanded state in a custom window.
        // Use its ShaderGUI only for material validation (keywords, passes, queue).
        void DrawEmbeddedMaterialProperties(Material m){
            var shader=m.shader;
            if(shader==null)return;
            bool changed=false;
            void Edit(){Undo.RecordObject(m,"Edit Workshop material");changed=true;}
            var rendered=new System.Collections.Generic.HashSet<string>();
            void Choice(string name,string label,string[] labels,int[] values){
                if(!m.HasProperty(name))return;
                rendered.Add(name);
                int before=(int)m.GetFloat(name),index=System.Array.IndexOf(values,before);
                EditorGUI.BeginChangeCheck();
                int next=EditorGUILayout.Popup(label,Mathf.Max(0,index),labels);
                if(EditorGUI.EndChangeCheck()){Edit();m.SetFloat(name,values[next]);}
            }
            void Toggle(string name,string label){
                if(!m.HasProperty(name))return;
                rendered.Add(name);
                bool before=m.GetFloat(name)>.5f;
                bool next=EditorGUILayout.Toggle(label,before);
                if(next!=before){Edit();m.SetFloat(name,next?1:0);}
            }
            if(shader.name=="Aftermath/Stylise/World"){
                EditorGUILayout.Space();EditorGUILayout.LabelField("Surface options",EditorStyles.boldLabel);
                var mode=Aftermath.Stylise.WorldShaderGUI.Mode(m);
                var next=(Aftermath.Stylise.WorldSurfaceMode)EditorGUILayout.Popup("Surface type",(int)mode,Aftermath.Stylise.WorldShaderGUI.SurfaceNames);
                if(next!=mode){Edit();Aftermath.Stylise.WorldShaderGUI.SetMode(m,next);mode=next;}
                Choice("_Cull","Render face",new[]{"Front","Back","Both"},new[]{2,1,0});
                if(mode==Aftermath.Stylise.WorldSurfaceMode.Transparent){
                    Toggle("_AlphaClip","Alpha clipping");
                    if(changed){
                        if(m.GetFloat("_AlphaClip")>.5f)m.EnableKeyword("_ALPHATEST_ON");else m.DisableKeyword("_ALPHATEST_ON");
                    }
                }
                if(mode!=Aftermath.Stylise.WorldSurfaceMode.Cutout&&m.GetFloat("_AlphaClip")<=.5f)rendered.Add("_Cutoff");
                if(mode!=Aftermath.Stylise.WorldSurfaceMode.Transparent)rendered.Add("_Opacity");
            }
            if(shader.name.StartsWith("Universal Render Pipeline/",System.StringComparison.Ordinal)){
                EditorGUILayout.Space();EditorGUILayout.LabelField("Surface options",EditorStyles.boldLabel);
                Choice("_Surface","Surface type",new[]{"Opaque","Transparent"},new[]{0,1});
                if(m.HasProperty("_Surface")&&m.GetFloat("_Surface")>.5f)Choice("_Blend","Blending",new[]{"Alpha","Premultiply","Additive","Multiply"},new[]{0,1,2,3});
                else rendered.Add("_Blend");
                Choice("_Cull","Render face",new[]{"Front","Back","Both"},new[]{2,1,0});
                Toggle("_AlphaClip","Alpha clipping");
                Toggle("_ReceiveShadows","Receive shadows");
                Choice("_WorkflowMode","Workflow",new[]{"Metallic","Specular"},new[]{1,0});
                Choice("_SmoothnessTextureChannel","Smoothness source",new[]{"Metallic / specular alpha","Albedo alpha"},new[]{0,1});
            }
            EditorGUILayout.Space();EditorGUILayout.LabelField("Shader properties",EditorStyles.boldLabel);
            int count=shader.GetPropertyCount();
            for(int i=0;i<count;i++){
                string name=shader.GetPropertyName(i),label=shader.GetPropertyDescription(i);
                var flags=shader.GetPropertyFlags(i);
                if(rendered.Contains(name)||(flags&(UnityEngine.Rendering.ShaderPropertyFlags.HideInInspector|UnityEngine.Rendering.ShaderPropertyFlags.PerRendererData))!=0||!m.HasProperty(name))continue;
                var type=shader.GetPropertyType(i);
                if(type==UnityEngine.Rendering.ShaderPropertyType.Texture){
                    EditorGUI.BeginChangeCheck();
                    var texture=(Texture)EditorGUILayout.ObjectField(label,m.GetTexture(name),typeof(Texture),false);
                    if(EditorGUI.EndChangeCheck()){Edit();m.SetTexture(name,texture);}
                    if((flags&UnityEngine.Rendering.ShaderPropertyFlags.NoScaleOffset)==0){
                        EditorGUI.indentLevel++;
                        EditorGUI.BeginChangeCheck();var scale=EditorGUILayout.Vector2Field("Tiling",m.GetTextureScale(name));var offset=EditorGUILayout.Vector2Field("Offset",m.GetTextureOffset(name));
                        if(EditorGUI.EndChangeCheck()){Edit();m.SetTextureScale(name,scale);m.SetTextureOffset(name,offset);}
                        EditorGUI.indentLevel--;
                    }
                }else if(type==UnityEngine.Rendering.ShaderPropertyType.Color){
                    EditorGUI.BeginChangeCheck();var value=EditorGUILayout.ColorField(new GUIContent(label),m.GetColor(name),true,true,(flags&UnityEngine.Rendering.ShaderPropertyFlags.HDR)!=0);
                    if(EditorGUI.EndChangeCheck()){Edit();m.SetColor(name,value);}
                }else if(type==UnityEngine.Rendering.ShaderPropertyType.Vector){
                    EditorGUI.BeginChangeCheck();var value=EditorGUILayout.Vector4Field(label,m.GetVector(name));
                    if(EditorGUI.EndChangeCheck()){Edit();m.SetVector(name,value);}
                }else if(type==UnityEngine.Rendering.ShaderPropertyType.Range){
                    var range=shader.GetPropertyRangeLimits(i);EditorGUI.BeginChangeCheck();float value=EditorGUILayout.Slider(label,m.GetFloat(name),range.x,range.y);
                    if(EditorGUI.EndChangeCheck()){Edit();m.SetFloat(name,value);}
                }else if(type==UnityEngine.Rendering.ShaderPropertyType.Int){
                    EditorGUI.BeginChangeCheck();int value=EditorGUILayout.IntField(label,m.GetInteger(name));
                    if(EditorGUI.EndChangeCheck()){Edit();m.SetInteger(name,value);}
                }else if(type==UnityEngine.Rendering.ShaderPropertyType.Float){
                    EditorGUI.BeginChangeCheck();float value=EditorGUILayout.FloatField(label,m.GetFloat(name));
                    if(EditorGUI.EndChangeCheck()){Edit();m.SetFloat(name,value);}
                }
            }
            if(changed){
                materialEditor.customShaderGUI?.ValidateMaterial(m);
                EditorUtility.SetDirty(m);rebuild=true;Repaint();
            }
        }
        bool DrawMaterialInspector(){
            if(inspectedMaterial==null||materialEditor==null)return false;
            if(GUILayout.Button("Building / selection properties")){ReleaseMaterialInspector();return true;}
            EditorGUILayout.LabelField("WORKSHOP MATERIAL",EditorStyles.boldLabel);
            EditorGUILayout.LabelField(inspectedMaterial.name);
            EditorGUILayout.HelpBox("Shared material: edits update every building using this asset. Per-wall UV overrides are separate.",MessageType.Info);
            var shader=(Shader)EditorGUILayout.ObjectField("Shader",inspectedMaterial.shader,typeof(Shader),false);
            if(shader!=null&&shader!=inspectedMaterial.shader){
                materialEditor.SetShader(shader);EditorUtility.SetDirty(inspectedMaterial);rebuild=true;
                var m=inspectedMaterial;ReleaseMaterialInspector();InspectMaterial(m);
            }
            DrawEmbeddedMaterialProperties(inspectedMaterial);
            if(GUILayout.Button("Save material"))AssetDatabase.SaveAssets();
            return true;
        }
    }
}
