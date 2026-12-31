using UnityEditor;
using UnityEngine;

namespace Aftermath.BuildingWorkshop.Editor
{
    public sealed partial class WorkshopWindow
    {
        [SerializeField] WallFace selectedFace;
        [SerializeField] bool showExterior;
        [SerializeField] float previewCut;
        [SerializeField] Vector3 previewPan;
        float PreviewExtent()=>Mathf.Sqrt(draft.width*draft.width+draft.depth*draft.depth+draft.wallHeight*draft.wallHeight*draft.StoreyCount*draft.StoreyCount)*.5f;
        WallFace ExteriorFace(Edge edge,WallFace fallback){
            return draft.ExteriorFace(draft.activeStorey,edge.x,edge.y,edge.vertical,fallback);
        }
        void SetRoofPreview(bool visible){showExterior=visible;rebuild=true;Repaint();}
        Material WorkshopMaterialField(string label,Material current){
            var list=new System.Collections.Generic.List<Material>{null};if(materials!=null)foreach(var m in materials)if(m!=null&&!list.Contains(m))list.Add(m);
            if(current!=null&&!list.Contains(current))list.Add(current);
            int index=Mathf.Max(0,list.IndexOf(current));var labels=list.ConvertAll(m=>m==null?"Default":m.name).ToArray();
            return list[EditorGUILayout.Popup(label,index,labels)];
        }

        // The near plane is based on projected preview bounds, independent of zoom.
        // A positive cut moves the plane inward from the frontmost visible bounds.
        float ConfigurePreviewClipping(Vector3 center,Quaternion rotation,float extent){
            Vector3 forward=rotation*Vector3.forward;
            float min=float.PositiveInfinity,max=float.NegativeInfinity;
            void Include(Bounds bounds,Matrix4x4 matrix){
                BoundsDepth(bounds,matrix);

            }
            void BoundsDepth(Bounds bounds,Matrix4x4 matrix){
                Vector3 c=matrix.MultiplyPoint3x4(bounds.center)-center;
                Vector3 e=bounds.extents;
                float depth=Vector3.Dot(c,forward);
                float radius=Mathf.Abs(Vector3.Dot(matrix.MultiplyVector(Vector3.right*e.x),forward))
                            +Mathf.Abs(Vector3.Dot(matrix.MultiplyVector(Vector3.up*e.y),forward))
                            +Mathf.Abs(Vector3.Dot(matrix.MultiplyVector(Vector3.forward*e.z),forward));
                min=Mathf.Min(min,depth-radius);max=Mathf.Max(max,depth+radius);
            }
            void Part(WorkshopGeometry.Part part,Matrix4x4 offset){
                if(part!=null&&part.mesh!=null&&part.mesh.vertexCount>0)Include(part.mesh.bounds,offset*part.matrix);
            }
            void Model(GameObject prefab,Matrix4x4 matrix){
                var root=prefab.transform;
                foreach(var mf in prefab.GetComponentsInChildren<MeshFilter>(true)){
                    if(mf.sharedMesh==null||mf.GetComponent<MeshRenderer>()==null)continue;
                    Include(mf.sharedMesh.bounds,matrix*root.worldToLocalMatrix*mf.transform.localToWorldMatrix);
                }
            }
            void Geo(WorkshopGeometry.Result geo,Matrix4x4 offset){
                Part(geo.shell,offset);Part(geo.ground,offset);
                foreach(var part in geo.inserts)Part(part,offset);
                foreach(var custom in geo.customs){
                    Model(custom.prefab,offset*custom.Matrix);
                }
            }
            Matrix4x4 Offset(int level)=>Matrix4x4.Translate(Vector3.back*((level-draft.activeStorey)*draft.wallHeight));
            if(companion)Model(companion,companion.transform.localToWorldMatrix);
            Geo(geometry,Matrix4x4.identity);
            foreach(var item in otherStoreys)Geo(item.geo,Offset(item.level));
            foreach(var item in previewRoofs)Part(item.part,Offset(item.level));
            // Include the plot and a conservative clearance for decorative furniture.
            if(draft.activeStorey==0){
                Include(new Bounds(new Vector3(draft.width*.5f,draft.depth*.5f,-draft.wallHeight*.5f),new Vector3(draft.width,draft.depth,draft.wallHeight)),Matrix4x4.identity);
                foreach(var item in draft.plotItems){
                    if(item==null||item.prefab==null)continue;
                    var matrix=Matrix4x4.TRS(new Vector3(item.x+.5f,item.y+.5f,-.005f),
                        Quaternion.Euler(0,0,-90*item.rotation)*Quaternion.Inverse(Aftermath.Prototype.WorldPlane.GridRotation),item.prefab.transform.localScale);
                    Model(item.prefab,matrix);
                }
            }
            if(float.IsInfinity(min)||float.IsInfinity(max)){min=-extent;max=extent;}
            float distance=Mathf.Max(10,extent*2,-min+2);
            float near=previewCut<=0?.01f:Mathf.Max(.01f,distance+min+previewCut-.025f);
            preview.camera.farClipPlane=Mathf.Max(500,near+10,distance+max+10);
            preview.camera.nearClipPlane=near;
            return distance;
        }
        readonly System.Collections.Generic.List<(int level,WorkshopGeometry.Result geo)> otherStoreys=new System.Collections.Generic.List<(int,WorkshopGeometry.Result)>();
        readonly System.Collections.Generic.List<(int level,int section,WorkshopGeometry.Part part)> previewRoofs=new System.Collections.Generic.List<(int,int,WorkshopGeometry.Part)>();
        static bool UpperTool(Tool t)=>t==Tool.Ground||t==Tool.Interior||t==Tool.Exterior||t==Tool.Party||t==Tool.Floor||t==Tool.Window||t==Tool.Door||t==Tool.Select||t==Tool.Erase||t==Tool.Paint||t==Tool.Anchor||t==Tool.Roof||t==Tool.Corner;
        void DrawStoreyToolbar(Rect area){
            Shade(area,Charcoal);
            Rect Button(int i)=>new Rect(area.x+3,area.yMax-30-29*i,area.width-6,27);
            for(int i=0;i<draft.StoreyCount;i++){
                var old=GUI.backgroundColor;
                if(draft.activeStorey==i)GUI.backgroundColor=SuiteNavigation.Selected;
                bool pressed=GUI.Button(Button(i),i==0?"Ground":i==1?"First":i==2?"Second":"Level "+i);
                GUI.backgroundColor=old;
                if(pressed&&draft.activeStorey!=i){
                draft.activeStorey=i;ClearSelection();ReleaseMaterialInspector();roofPalette=tool==Tool.Roof?1:0;showExterior=tool==Tool.Roof&&threeD;previewCut=0;previewPan=Vector3.zero;rebuild=true;if(!UpperTool(tool)&&i>0){tool=Tool.Select;selectOnly=layerErase=false;}Repaint();
            }}

            using(new EditorGUI.DisabledScope(draft.StoreyCount>=4||draft.FloorsAt(draft.StoreyCount-1).Count==0)){
                if(GUI.Button(Button(draft.StoreyCount),"+ Storey")){Change("Add upper storey");draft.AddStorey().renderFloor=true;draft.activeStorey=draft.StoreyCount-1;ClearSelection();showExterior=false;previewCut=0;if(tool!=Tool.Paint)SwitchTool(Tool.Exterior);selectOnly=layerErase=false;GUIUtility.ExitGUI();}
            }
            using(new EditorGUI.DisabledScope(draft.activeStorey==0||draft.activeStorey!=draft.StoreyCount-1)){
                if(GUI.Button(Button(draft.StoreyCount+1),"Remove Top",EditorStyles.miniButton)&&EditorUtility.DisplayDialog("Remove upper storey","Remove the top storey and its exterior?","Remove","Cancel")){
                    Change("Remove upper storey");draft.upperStoreys.RemoveAt(draft.upperStoreys.Count-1);draft.activeStorey--;previewCut=0;ClearSelection();GUIUtility.ExitGUI();
                }
            }

        }
        Material RoofPaletteMaterial(){
            var section=SelectedRoof;var detail=section?.detail??draft.RoofDetail;
            switch(roofPalette){case 2:return section!=null?section.wallMaterial:draft.RoofWallMaterial;case 3:return detail.edgeMaterial;case 4:return detail.ridgeMaterial;case 5:return detail.gutterMaterial;case 6:return detail.soffitMaterial;case 7:return detail.flashingMaterial;default:return section!=null?section.material:draft.roofMaterial;}
        }
        void AssignRoofPaletteMaterial(Material material){
            Change("Assign roof material");
            var section=SelectedRoof;
            if(section!=null){if(roofPalette==2)section.wallMaterial=material;else if(roofPalette==1)section.material=material;else{var part=section.detail??new WorkshopRoofDetail();if(roofPalette==3)part.edgeMaterial=material;else if(roofPalette==4)part.ridgeMaterial=material;else if(roofPalette==5)part.gutterMaterial=material;else if(roofPalette==6)part.soffitMaterial=material;else if(roofPalette==7)part.flashingMaterial=material;section.detail=part;}return;}
            if(roofPalette==2)draft.RoofWallMaterial=material;
            else if(roofPalette>=3){var detail=draft.RoofDetail.Copy();if(roofPalette==3)detail.edgeMaterial=material;else if(roofPalette==4)detail.ridgeMaterial=material;else if(roofPalette==5)detail.gutterMaterial=material;else if(roofPalette==6)detail.soffitMaterial=material;else if(roofPalette==7)detail.flashingMaterial=material;draft.RoofDetail=detail;}
            else draft.roofMaterial=material;
        }
        void DrawRoofCourses(WorkshopRoofSection section=null){
            var type=section?.type??draft.RoofType;
            EditorGUILayout.Space();EditorGUILayout.LabelField("TILE COURSES",EditorStyles.boldLabel);
            if(type!=WorkshopRoofType.GabledTerrace&&type!=WorkshopRoofType.MonoPitch&&type!=WorkshopRoofType.SingleHip){
                EditorGUILayout.HelpBox("Overlapping courses are available on gabled, single-hipped and mono-pitched roofs.",MessageType.None);return;
            }
            var detail=(section?.detail??draft.RoofDetail).Copy();EditorGUI.BeginChangeCheck();
            if(type==WorkshopRoofType.GabledTerrace||type==WorkshopRoofType.MonoPitch||type==WorkshopRoofType.SingleHip){
                detail.tileCourses=EditorGUILayout.Toggle("Overlapping courses",detail.tileCourses);
                if(detail.tileCourses){
                    using(new EditorGUILayout.HorizontalScope()){
                        if(GUILayout.Button("Slate")){detail.courseSpacing=.2f;detail.courseLip=.01f;GUI.changed=true;}
                        if(GUILayout.Button("Clay")){detail.courseSpacing=.28f;detail.courseLip=.02f;GUI.changed=true;}
                        if(GUILayout.Button("Concrete")){detail.courseSpacing=.33f;detail.courseLip=.03f;GUI.changed=true;}
                    }
                    detail.courseSpacing=SuiteNavigation.Slider("Course spacing (m)",detail.courseSpacing,.15f,.6f);
                    detail.courseLip=SuiteNavigation.Slider("Lip (m)",detail.courseLip,.005f,.06f);
                    TileControls(ref detail.tiles);
                }
            }
            if(EditorGUI.EndChangeCheck()){Change("Edit roof tile courses");if(section!=null)section.detail=detail;else draft.RoofDetail=detail;}
        }
        static void TileControls(ref WorkshopTileFinish finish){
            finish.width=SuiteNavigation.Slider("Tile width (m)",finish.width,.12f,.8f);
            finish.stagger=SuiteNavigation.Slider("Row stagger",finish.stagger,0,1);
            finish.joint=SuiteNavigation.Slider("Joint (mm)",finish.joint*1000,0,12)*.001f;
            finish.ao=SuiteNavigation.Slider("Contact shading",finish.ao,0,1);
            finish.variation=SuiteNavigation.Slider("Tile variation",finish.variation,0,.3f);
            finish.highlight=SuiteNavigation.Slider("Edge highlight",finish.highlight,0,.5f);
        }
        static void DrawProfileIcon(Vector2[] profile){
            var rect=GUILayoutUtility.GetRect(38,32,GUILayout.Width(38),GUILayout.Height(32));
            if(Event.current.type!=EventType.Repaint||profile.Length<2)return;
            Vector2 min=profile[0],max=profile[0];foreach(var p in profile){min=Vector2.Min(min,p);max=Vector2.Max(max,p);}
            var scale=24/Mathf.Max(.001f,Mathf.Max(max.x-min.x,max.y-min.y));
            var points=new Vector3[profile.Length+1];
            for(int i=0;i<points.Length;i++){var p=(profile[i%profile.Length]-(min+max)*.5f)*scale;points[i]=new Vector3(rect.center.x+p.x,rect.center.y-p.y,0);}
            Handles.BeginGUI();var old=Handles.color;Handles.color=new Color(.6f,.82f,.85f);Handles.DrawAAPolyLine(2,points);Handles.color=old;Handles.EndGUI();
        }
        static Vector2[] PlinthIcon(PlinthProfile profile){
            var points=new System.Collections.Generic.List<Vector2>{Vector2.zero};
            foreach(var seg in WorkshopGeometry.PlinthSegments(profile)){
                points.Add(new Vector2(seg.z,seg.x));points.Add(new Vector2(seg.w,seg.y));
            }
            points.Add(Vector2.up);return points.ToArray();
        }
        static Vector2[] CornerIcon(WorkshopCornerProfile profile){
            if(profile==WorkshopCornerProfile.Bevelled)return new[]{new Vector2(0,0),new Vector2(1,0),new Vector2(1,.3f),new Vector2(.5f,.3f),new Vector2(.3f,.5f),new Vector2(.3f,1),new Vector2(0,1)};
            if(profile==WorkshopCornerProfile.Continuous)return new[]{new Vector2(0,0),new Vector2(1,0),new Vector2(1,.3f),new Vector2(.3f,.3f),new Vector2(.3f,1),new Vector2(0,1)};
            float narrow=profile==WorkshopCornerProfile.StoneQuoins?.5f:profile==WorkshopCornerProfile.Stepped?.75f:.65f;
            return new[]{Vector2.zero,new Vector2(1,0),new Vector2(1,.32f),new Vector2(narrow,.32f),new Vector2(narrow,.65f),new Vector2(1,.65f),new Vector2(1,1),Vector2.up};
        }
        static Vector2[] OpeningTrimIcon(WorkshopOpeningTrimProfile profile){
            switch(profile){
                case WorkshopOpeningTrimProfile.None:return new[]{Vector2.zero,Vector2.right};
                case WorkshopOpeningTrimProfile.Bevelled:return new[]{Vector2.zero,Vector2.right,new Vector2(.8f,.5f),new Vector2(.2f,.5f)};
                case WorkshopOpeningTrimProfile.Stepped:return new[]{Vector2.zero,Vector2.right,new Vector2(1,.25f),new Vector2(.75f,.25f),new Vector2(.75f,.5f),new Vector2(.25f,.5f),new Vector2(.25f,.25f),new Vector2(0,.25f)};
                case WorkshopOpeningTrimProfile.SegmentalArch:return new[]{Vector2.zero,new Vector2(.25f,.3f),new Vector2(.5f,.4f),new Vector2(.75f,.3f),Vector2.right,new Vector2(1,.2f),new Vector2(.75f,.5f),new Vector2(.5f,.6f),new Vector2(.25f,.5f),new Vector2(0,.2f)};
                default:return new[]{Vector2.zero,Vector2.right,new Vector2(1,.5f),new Vector2(0,.5f)};
            }
        }
        static void RoofPartUV(string label,ref Vector2 scale,ref Vector2 offset){
            scale=EditorGUILayout.Vector2Field(label+" UV tiling",scale==Vector2.zero?Vector2.one:scale);
            scale=new Vector2(Mathf.Max(.01f,scale.x),Mathf.Max(.01f,scale.y));
            offset=EditorGUILayout.Vector2Field(label+" UV offset",offset);
        }
        void DrawRoofDetailSettings(WorkshopRoofSection section=null){
            DrawRoofCourses(section);
            EditorGUILayout.Space();EditorGUILayout.LabelField("ROOF EDGE DETAILING",EditorStyles.boldLabel);
            var detail=(section?.detail??draft.RoofDetail).Copy();var type=section?.type??draft.RoofType;EditorGUI.BeginChangeCheck();
            bool separate=EditorGUILayout.Toggle("Independent edge overhangs",detail.separateOverhang);
            if(separate&&!detail.separateOverhang)detail.sideOverhang=Vector4.one*detail.overhang;
            detail.separateOverhang=separate;
            if(!separate)detail.overhang=SuiteNavigation.Slider("Overhang (m)",detail.overhang,0,.5f);
            else{
                detail.sideOverhang.x=SuiteNavigation.Slider("South overhang (m)",detail.sideOverhang.x,0,.5f);
                detail.sideOverhang.y=SuiteNavigation.Slider("East overhang (m)",detail.sideOverhang.y,0,.5f);
                detail.sideOverhang.z=SuiteNavigation.Slider("North overhang (m)",detail.sideOverhang.z,0,.5f);
                detail.sideOverhang.w=SuiteNavigation.Slider("West overhang (m)",detail.sideOverhang.w,0,.5f);
            }
            using(new EditorGUILayout.HorizontalScope()){
                DrawProfileIcon(WorkshopRoof.EdgeProfile(detail.edgeStyle,.12f,.15f,0));
                detail.edgeStyle=(WorkshopRoofEdgeStyle)EditorGUILayout.EnumPopup("Edge profile",detail.edgeStyle);
            }
            if(type!=WorkshopRoofType.None){
                detail.topFlashing=EditorGUILayout.Toggle("Wall abutment flashing",detail.topFlashing);
                if(detail.topFlashing){detail.flashingWidth=SuiteNavigation.Slider("Flashing width (m)",detail.flashingWidth,.04f,.5f);detail.flashingHeight=SuiteNavigation.Slider("Flashing upstand (m)",detail.flashingHeight,.03f,.4f);detail.flashingThickness=SuiteNavigation.Slider("Flashing thickness (m)",detail.flashingThickness,.002f,.08f);detail.flashingStartExtension=SuiteNavigation.Slider("Start extension (m)",detail.flashingStartExtension,0,.5f);detail.flashingEndExtension=SuiteNavigation.Slider("End extension (m)",detail.flashingEndExtension,0,.5f);RoofPartUV("Flashing",ref detail.flashingUVScale,ref detail.flashingUVOffset);if(GUILayout.Button("Browse flashing materials"))roofPalette=7;}
            }
            if(detail.edgeStyle!=WorkshopRoofEdgeStyle.None){
                detail.edgeWidth=SuiteNavigation.Slider("Edge width (m)",detail.edgeWidth,.02f,.5f);
                detail.edgeHeight=SuiteNavigation.Slider("Edge height (m)",detail.edgeHeight,.02f,.8f);
                if(WorkshopRoof.IsFascia(detail.edgeStyle)){
                    detail.fasciaProjection=SuiteNavigation.Slider(new GUIContent("Outward thickness (m)","Extends the outer face of the fascia beyond the tile edge without changing roof overhang. Allowed beyond plot edges on exterior walls; party walls remain protected."),detail.fasciaProjection,0,.25f);
                    detail.edgeDrop=SuiteNavigation.Slider("Drop below roof (m)",detail.edgeDrop,0,.3f);
                }
                RoofPartUV("Fascia",ref detail.edgeUVScale,ref detail.edgeUVOffset);
                EditorGUILayout.LabelField("Edge material",detail.edgeMaterial!=null?detail.edgeMaterial.name:"Default");if(GUILayout.Button("Browse edge materials"))roofPalette=3;
                if(detail.edgeStyle==WorkshopRoofEdgeStyle.FasciaAndSoffit){
                    RoofPartUV("Soffit",ref detail.soffitUVScale,ref detail.soffitUVOffset);
                    EditorGUILayout.LabelField("Soffit material",detail.soffitMaterial!=null?detail.soffitMaterial.name:"Default");if(GUILayout.Button("Browse soffit materials"))roofPalette=6;
                    EditorGUILayout.HelpBox("Soffit fills the remaining overhang beyond the fascia width.",MessageType.None);
                }
            }
            if(type==WorkshopRoofType.GabledTerrace||type==WorkshopRoofType.SingleHip||type==WorkshopRoofType.Hipped||type==WorkshopRoofType.MonoPitch){
                detail.ridge=EditorGUILayout.Toggle("Ridge / hip capping",detail.ridge);
                if(detail.ridge){
                    using(new EditorGUILayout.HorizontalScope()){DrawProfileIcon(new[]{new Vector2(-1,0),new Vector2(0,.7f),new Vector2(1,0),new Vector2(1,-.12f),new Vector2(0,.5f),new Vector2(-1,-.12f)});EditorGUILayout.BeginVertical();
                    detail.ridgeProfile=(RidgeTileProfile)EditorGUILayout.EnumPopup("Ridge tile profile",detail.ridgeProfile);
                    detail.ridgeTiles=EditorGUILayout.Toggle("Overlapping ridge / hip tiles",detail.ridgeTiles);
                    if(detail.ridgeTiles){
                        detail.ridgeTileLength=SuiteNavigation.Slider("Tile length (m)",detail.ridgeTileLength,.15f,1);
                        detail.ridgeTileOverlap=SuiteNavigation.Slider("Tile overlap (m)",detail.ridgeTileOverlap,0,detail.ridgeTileLength*.45f);
                    }
                    detail.ridgeWidth=SuiteNavigation.Slider("Ridge width (m)",detail.ridgeWidth,.05f,.8f);
                    detail.ridgeHeight=SuiteNavigation.Slider("Ridge height (m)",detail.ridgeHeight,.02f,.4f);EditorGUILayout.EndVertical();}
                    detail.ridgeUVScale=EditorGUILayout.Vector2Field("Ridge UV tiling",detail.ridgeUVScale);
                    detail.ridgeUVOffset=EditorGUILayout.Vector2Field("Ridge UV offset",detail.ridgeUVOffset);
                    EditorGUILayout.LabelField("Ridge material",detail.ridgeMaterial!=null?detail.ridgeMaterial.name:"Default");if(GUILayout.Button("Browse ridge materials"))roofPalette=4;
                }
            }
            if(type!=WorkshopRoofType.Flat){
                detail.gutter=EditorGUILayout.Toggle("Eave gutters",detail.gutter);
                if(detail.gutter){
                    using(new EditorGUILayout.HorizontalScope()){DrawProfileIcon(new[]{new Vector2(0,1),new Vector2(0,0),new Vector2(1,0),new Vector2(1,1),new Vector2(.85f,1),new Vector2(.85f,.15f),new Vector2(.15f,.15f),new Vector2(.15f,1)});EditorGUILayout.BeginVertical();
                    detail.gutterWidth=SuiteNavigation.Slider("Gutter width (m)",detail.gutterWidth,.04f,.4f);
                    detail.gutterDepth=SuiteNavigation.Slider("Gutter depth (m)",detail.gutterDepth,.03f,.3f);EditorGUILayout.EndVertical();}
                    detail.downpipes=EditorGUILayout.Toggle("Downpipes",detail.downpipes);if(detail.downpipes){
                        detail.downpipeDiameter=SuiteNavigation.Slider("Pipe diameter (m)",detail.downpipeDiameter,.04f,.12f);
                        int levels=draft.activeStorey+1;
                        detail.downpipeStoreys=SuiteNavigation.IntSlider("Storeys to descend (0 = ground)",Mathf.Clamp(detail.downpipeStoreys,0,levels),0,levels);
                    }
                    RoofPartUV("Gutter",ref detail.gutterUVScale,ref detail.gutterUVOffset);
                    EditorGUILayout.LabelField("Gutter material",detail.gutterMaterial!=null?detail.gutterMaterial.name:"Default");if(GUILayout.Button("Browse gutter materials"))roofPalette=5;
                }
            }
            StackControls(section,detail,type);
            if(EditorGUI.EndChangeCheck()){Change("Edit roof detailing");if(section!=null)section.detail=detail;else draft.RoofDetail=detail;}
            EditorGUILayout.HelpBox("Details bake with this storey's roof. Overhang is limited by plot clearance; only complete exposed non-party-wall runs receive trim.",MessageType.None);
        }
        WorkshopRoofDirection DrawRoofOrientation(WorkshopRoofType type,WorkshopRoofDirection direction,ref bool hipHigh){
            if(type==WorkshopRoofType.GabledTerrace||type==WorkshopRoofType.SingleHip){
                int current=direction==WorkshopRoofDirection.RoadAligned?0:WorkshopRoof.RidgeRunsNorthSouth(direction,draft.roadFrontage)?1:2;
                int next=EditorGUILayout.Popup("Ridge direction",current,new[]{"Road aligned","North–South","East–West"});
                if(next!=current)direction=next==0?WorkshopRoofDirection.RoadAligned:next==1?WorkshopRoofDirection.East:WorkshopRoofDirection.North;
            }else if(type==WorkshopRoofType.MonoPitch){
                int current=(int)direction;
                int next=EditorGUILayout.Popup("Uphill direction",current,new[]{"Road aligned","Rises north","Rises east","Rises south","Rises west"});
                if(next!=current)direction=(WorkshopRoofDirection)next;
            }else return direction;
            if(type==WorkshopRoofType.SingleHip){
                bool ns=WorkshopRoof.RidgeRunsNorthSouth(direction,draft.roadFrontage);
                int current=ns?(hipHigh?0:2):(hipHigh?1:3);
                int next=EditorGUILayout.Popup("Hipped end",current,new[]{"North","East","South","West"});
                if(next!=current){
                    direction=next%2==0?WorkshopRoofDirection.East:WorkshopRoofDirection.North;
                    hipHigh=next<2;
                }
            }
            if(GUILayout.Button("Rotate 90°")){
                if(type==WorkshopRoofType.SingleHip)direction=WorkshopRoof.RotateSingleHip(direction,draft.roadFrontage,ref hipHigh);
                else direction=WorkshopRoof.RotateDirection(direction,draft.roadFrontage);
                GUI.changed=true;
            }
            return direction;
        }
        [SerializeField] int roofSettingsTab;
        bool DrawRoofSettingsTabs(){
            if(!lastSections.ContainsKey("roof"))lastSections["roof"]=roofSettingsTab==1?Section.Gutters:Section.Roof;
            int next=Tabs("roof",new System.Collections.Generic.List<Section>{Section.Roof,Section.Gutters})==Section.Gutters?1:0;
            GUILayout.Label(next==0?"Shape & courses":"Fascia & gutters",EditorStyles.miniBoldLabel);
            if(next!=roofSettingsTab){roofSettingsTab=next;scrollRight=Vector2.zero;Repaint();}
            return next==1;
        }
        void DrawFootprintFit(int level,string label){
            bool canFit=WorkshopRoof.TryFootprintTrim(draft,level,out var remove,out var why);
            using(new EditorGUI.DisabledScope(!canFit)){
                if(GUILayout.Button(canFit?$"{label} ({remove.Count} cells)":label)){
                    if(EditorUtility.DisplayDialog("Fit floor footprint",$"Remove {remove.Count} floor cells outside the enclosed walls on storey {level}? Remaining floors and materials are preserved; roof sections on that storey are trimmed to match. Undo is available.","Fit footprint","Cancel")){
                        Change("Fit upper floor footprint");WorkshopRoof.TrimFootprint(draft,level,remove);ClearSelection();
                        status=$"Removed {remove.Count} unused upper floor cells. Roof coverage updated.";
                    }
                }
            }
            if(!canFit)EditorGUILayout.LabelField(why,EditorStyles.wordWrappedMiniLabel);
        }
        void DrawRoofSettings(){
            EditorGUILayout.Space();EditorGUILayout.LabelField("ROOFS",EditorStyles.boldLabel);
            var levels=new string[draft.StoreyCount];for(int i=0;i<levels.Length;i++)levels[i]=i==0?"Ground":i==1?"First":"Level "+i;
            int level=EditorGUILayout.Popup("Roof above",draft.activeStorey,levels);
            if(level!=draft.activeStorey){draft.activeStorey=level;ClearSelection();rebuild=true;previewPan=Vector3.zero;}
            if(draft.activeStorey+1<draft.StoreyCount){
                int blocked=WorkshopRoof.BlockedCells(draft,level).Count;
                EditorGUILayout.HelpBox($"{blocked} red cells are occupied by the floor above. New storeys copy the lower footprint; painting materials does not change it.",MessageType.Info);
                DrawFootprintFit(level+1,"Fit upper footprint to walls");
            }
            if(level>0)DrawFootprintFit(level,"Fit this storey's footprint to walls");
            if(draft.ManualRoofs){DrawManualRoofSettings();return;}
            EditorGUILayout.HelpBox("Automatic roof (existing designs). Enable individual sections to build separate roofs.",MessageType.None);
            if(GUILayout.Button("Convert existing roof to sections")){Change("Convert roof to sections");var parts=WorkshopRoof.ConvertLegacy(draft,level);draft.RoofSections.Clear();draft.RoofSections.AddRange(parts);draft.ManualRoofs=true;selectedRoofIndex=-1;return;}
            if(GUILayout.Button("Start with empty roof layout")&&EditorUtility.DisplayDialog("Manual roofs","Replace automatic coverage on this storey with an empty layout?","Start empty","Cancel")){Change("Start manual roofs");draft.RoofSections.Clear();draft.ManualRoofs=true;selectedRoofIndex=-1;return;}
            if(DrawRoofSettingsTabs()){
                DrawRoofDetailSettings();
                if(GUILayout.Button(showExterior?"Hide roof":"Show roof")){threeD=true;SetRoofPreview(!showExterior);}
                return;
            }
            EditorGUI.BeginChangeCheck();
            var type=(WorkshopRoofType)EditorGUILayout.EnumPopup("Roof type",draft.roofEnabled?draft.RoofType:WorkshopRoofType.None);
            bool hipHigh=draft.RoofDetail.hipHigh;
            var direction=DrawRoofOrientation(type,draft.RoofDirection,ref hipHigh);
            EditorGUILayout.LabelField("Roof surface",draft.roofMaterial!=null?draft.roofMaterial.name:"Default");if(GUILayout.Button("Browse roof surfaces"))roofPalette=1;
            EditorGUILayout.LabelField("Roof wall",draft.RoofWallMaterial!=null?draft.RoofWallMaterial.name:"UV checker (default)");if(GUILayout.Button("Browse roof wall materials"))roofPalette=2;
            var uvScale=EditorGUILayout.Vector2Field("Roof UV tiling",draft.RoofUVScale);
            uvScale=new Vector2(Mathf.Max(.01f,uvScale.x),Mathf.Max(.01f,uvScale.y));
            var uvOffset=EditorGUILayout.Vector2Field("Roof UV offset",draft.RoofUVOffset);
            EditorGUILayout.HelpBox("1 x 1 repeats the texture once per metre along the roof surface.",MessageType.None);
            float angle=draft.RoofPitch;if(type!=WorkshopRoofType.None&&type!=WorkshopRoofType.Flat)angle=SuiteNavigation.Slider("Roof pitch",angle,5,60);
            if(EditorGUI.EndChangeCheck()){
                Change("Edit storey roof");draft.RoofType=type;draft.roofEnabled=type!=WorkshopRoofType.None;draft.RoofPitch=angle;draft.RoofDirection=direction;var roofDetail=draft.RoofDetail;roofDetail.hipHigh=hipHigh;draft.RoofDetail=roofDetail;draft.RoofUVScale=uvScale;draft.RoofUVOffset=uvOffset;
            }
            DrawRoofCourses();
            if(draft.RoofWallMaterial!=null&&GUILayout.Button("Reset roof wall to UV checker")){Change("Reset roof wall material");draft.RoofWallMaterial=null;}
            if(GUILayout.Button(showExterior?"Hide roof":"Show roof")){threeD=true;SetRoofPreview(!showExterior);}
            if(showExterior)EditorGUILayout.HelpBox("Exterior preview shows all storeys and roofs. Hide roof to edit the active storey.",MessageType.Info);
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
        readonly System.Collections.Generic.Dictionary<Material,Material> dimMaterials=new System.Collections.Generic.Dictionary<Material,Material>();
        Material InactiveMaterial(Material original){
            if(original==null||showExterior)return original;
            if(!dimMaterials.TryGetValue(original,out var dim)||dim==null){
                dim=new Material(original){hideFlags=HideFlags.HideAndDontSave};
                foreach(var property in new[]{"_BaseColor","_Color"})if(dim.HasProperty(property)){
                    var c=original.GetColor(property);dim.SetColor(property,new Color(c.r*.64f,c.g*.64f,c.b*.64f,c.a));
                }
                dimMaterials[original]=dim;
            }
            return dim;
        }
        GameObject signPreviewRoot;
        readonly System.Collections.Generic.List<UnityEngine.Object> signPreviewMaterials=new();
        void ReleaseSignPreview(){
            if(signPreviewRoot)DestroyImmediate(signPreviewRoot);
            signPreviewRoot=null;
            foreach(var obj in signPreviewMaterials)if(obj)DestroyImmediate(obj);
            signPreviewMaterials.Clear();
        }
        void EnsureSignPreview(){
            if(signPreviewRoot)return;
            signPreviewRoot=new GameObject("Workshop sign preview"){hideFlags=HideFlags.HideAndDontSave};
            preview.AddSingleGO(signPreviewRoot);
            int active=draft.activeStorey;
            var materials=new System.Collections.Generic.Dictionary<Font,Material>();
            try{
                for(int level=0;level<draft.StoreyCount;level++){
                    if(level>active&&!showExterior)continue;
                    draft.activeStorey=level;
                    var root=new GameObject("Storey signs"){hideFlags=HideFlags.HideAndDontSave};
                    UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root,signPreviewRoot.scene);
                    root.transform.SetParent(signPreviewRoot.transform,false);
                    root.transform.localPosition=Vector3.back*((level-active)*draft.wallHeight);
                    WorkshopGeometry.BakeSigns(draft,root.transform,true);
                    foreach(var sign in root.GetComponentsInChildren<ShopSign>()){
                        var text=sign.settings.previewText;
                        var random=new System.Random(37);
                        if(string.IsNullOrWhiteSpace(text))text=ShopSign.Choose(sign.settings,random,new System.Collections.Generic.HashSet<string>());
                        if(string.IsNullOrWhiteSpace(text))text="SHOP NAME";
                        sign.paletteRoll=VariantFor(sign.previewSource);
                        sign.settings.inkOptions.Clear();
                        sign.Letter(text,false,random,materials,signPreviewMaterials);
                    }
                }
            }finally{draft.activeStorey=active;}
        }
        void ReleaseStoreyPreview(){
            ReleaseSignPreview();
            foreach(var material in dimMaterials.Values)if(material!=null)DestroyImmediate(material);dimMaterials.Clear();
            foreach(var item in otherStoreys)item.geo.Dispose();otherStoreys.Clear();
            foreach(var item in previewRoofs)item.part?.Dispose();previewRoofs.Clear();
        }
        void BuildStoreyPreview(System.Collections.Generic.List<(int level,WorkshopGeometry.Result geo)> nextStoreys,
            System.Collections.Generic.List<(int level,int section,WorkshopGeometry.Part part)> nextRoofs){
            int active=draft.activeStorey;
            try{
                for(int i=0;i<draft.StoreyCount;i++){
                    if(i!=active&&(i<active||showExterior)){draft.activeStorey=i;nextStoreys.Add((i,WorkshopGeometry.Build(draft,draft.plaster,PreviewGroundMaterial,VisiblePick,Visible(Tool.Corner))));}
                    if(showExterior&&Visible(Tool.Roof)){draft.activeStorey=i;
                        if(draft.ManualRoofs){for(int j=0;j<draft.RoofSections.Count;j++){var section=draft.RoofSections[j];if(section==null)continue;var roof=WorkshopRoof.BuildSingle(draft,i,section);if(roof!=null)nextRoofs.Add((i,j,roof));}}
                        else{var roof=WorkshopRoof.Build(draft,i);if(roof!=null)nextRoofs.Add((i,-1,roof));}
                    }
                }
            }finally{draft.activeStorey=active;}
        }
        int resizeRoofEdge=-1;
        RectInt resizeOriginal,resizeCandidate;
        Vector3 resizeAnchor;
        int resizeControl;
        bool RoofPreviewInput(Ray ray,Rect r,Vector3 pos,Quaternion rot,float aspect,float ortho){
            if(!showExterior||tool!=Tool.Roof){if(resizeRoofEdge>=0){resizeRoofEdge=-1;GUIUtility.hotControl=0;}return false;}
            var ev=Event.current;
            var selected=SelectedRoof;
            if(resizeRoofEdge>=0&&selected==null){resizeRoofEdge=-1;GUIUtility.hotControl=0;}
            if(resizeRoofEdge>=0&&selected!=null){
                if(ev.type==EventType.MouseDrag||ev.type==EventType.MouseUp){
                    var plane=new Plane(Vector3.forward,resizeAnchor);
                    if(plane.Raycast(ray,out float distance)){
                        var p=ray.GetPoint(distance);
                        var next=resizeOriginal;int delta=Mathf.RoundToInt(resizeRoofEdge%2==0?p.y-resizeAnchor.y:p.x-resizeAnchor.x);
                        if(resizeRoofEdge==0)next.yMin=Mathf.Min(next.yMax-1,resizeOriginal.yMin+delta);
                        if(resizeRoofEdge==1)next.xMax=Mathf.Max(next.xMin+1,resizeOriginal.xMax+delta);
                        if(resizeRoofEdge==2)next.yMax=Mathf.Max(next.yMin+1,resizeOriginal.yMax+delta);
                        if(resizeRoofEdge==3)next.xMin=Mathf.Min(next.xMax-1,resizeOriginal.xMin+delta);
                        resizeCandidate=next;
                    }
                    if(ev.type==EventType.MouseUp){
                        if(WorkshopRoof.ValidSection(draft,draft.activeStorey,resizeCandidate,selected,out var reason)){
                            if(!resizeCandidate.Equals(selected.rect)){Change("Resize roof in 3D");selected.rect=resizeCandidate;}
                        }else status=reason;
                        resizeRoofEdge=-1;GUIUtility.hotControl=0;
                    }
                    ev.Use();Repaint();return true;
                }
            }
            if(ev.type!=EventType.MouseDown||ev.button!=0)return false;
            if(selected!=null&&!layerErase&&!ev.shift&&roofAction==RoofAction.Draw){
                var rect=selected.rect;var points=RoofHandles(rect);
                for(int edge=0;edge<4;edge++){
                    var point=points[edge];var screen=ProjectPreview(point,r,pos,rot,aspect,ortho);
                    if(Vector2.Distance(screen,ev.mousePosition)>20)continue;
                    var plane=new Plane(Vector3.forward,point);
                    if(!plane.Raycast(ray,out float d))continue;
                    resizeOriginal=resizeCandidate=rect;resizeRoofEdge=edge;resizeAnchor=ray.GetPoint(d);
                    resizeControl=GUIUtility.GetControlID(FocusType.Passive);GUIUtility.hotControl=resizeControl;
                    ev.Use();return true;
                }
            }
            if(roofAction!=RoofAction.Select||layerErase)return false;
            float best=float.PositiveInfinity;int level=-1,index=-1;
            foreach(var item in previewRoofs){
                if(item.level!=draft.activeStorey)continue;
                var mesh=item.part.mesh;var verts=mesh.vertices;var indices=mesh.triangles;
                var delta=Vector3.back*((item.level-draft.activeStorey)*draft.wallHeight);
                var localRay=new Ray(ray.origin-delta,ray.direction);
                for(int j=0;j+2<indices.Length;j+=3){
                    var tri=new WorkshopGeometry.Triangle{a=verts[indices[j]],b=verts[indices[j+1]],c=verts[indices[j+2]]};
                    if(tri.Hit(localRay,out float depth)&&depth<best){best=depth;level=item.level;index=item.section;}
                }
            }
            if(level<0)return false;
            if(!draft.ManualRoofs&&level==draft.activeStorey&&index<0){status="Convert automatic coverage to sections before editing a roof in 3D.";ev.Use();return true;}
            if(level!=draft.activeStorey)return false;
            selectedRoofIndex=index;ev.Use();Repaint();return true;
        }
        Vector3[] RoofHandles(RectInt rect){
            float z=-draft.wallHeight-.025f;
            return new[]{new Vector3(rect.center.x,rect.yMin,z),new Vector3(rect.xMax,rect.center.y,z),new Vector3(rect.center.x,rect.yMax,z),new Vector3(rect.xMin,rect.center.y,z)};
        }
        void DrawRoofHandles(Rect r,Vector3 pos,Quaternion rot,float aspect,float ortho){
            if(!Visible(Tool.Roof)||!showExterior||tool!=Tool.Roof||SelectedRoof==null)return;
            var rect=resizeRoofEdge>=0?resizeCandidate:SelectedRoof.rect;var points=RoofHandles(rect);
            bool ok=WorkshopRoof.ValidSection(draft,draft.activeStorey,rect,SelectedRoof,out _);
            for(int i=0;i<4;i++){
                var p=ProjectPreview(points[i],r,pos,rot,aspect,ortho);
                var rr=new Rect(p.x-10,p.y-10,20,20);
                if(r.Contains(p)){EditorGUI.DrawRect(new Rect(rr.x-3,rr.y-3,26,26),Color.black);EditorGUI.DrawRect(rr,ok?Color.cyan:Color.red);}
            }
        }
        void DrawOtherStoreys(){
            Matrix4x4 Offset(int level)=>Matrix4x4.Translate(Vector3.back*((level-draft.activeStorey)*draft.wallHeight));
            void Draw(WorkshopGeometry.Part part,Matrix4x4 offset,bool dim=true){
                if(part==null||part.mesh==null)return;
                for(int i=0;i<part.mesh.subMeshCount;i++)if(part.materials[i]!=null)PreviewMesh(part.mesh,offset*part.matrix,dim?InactiveMaterial(part.materials[i]):part.materials[i],i);
            }
            foreach(var item in otherStoreys){
                var offset=Offset(item.level);DrawAttachments(item.level,offset);Draw(item.geo.shell,offset);Draw(item.geo.ground,offset);
                foreach(var part in item.geo.inserts)Draw(part,offset);
                foreach(var custom in item.geo.customs){
                    var root=custom.prefab.transform;
                    var matrix=offset*custom.Matrix;
                    foreach(var mf in custom.prefab.GetComponentsInChildren<MeshFilter>(true)){
                        var mr=mf.GetComponent<MeshRenderer>();if(mf.sharedMesh==null||mr==null)continue;
                        var local=root.worldToLocalMatrix*mf.transform.localToWorldMatrix;var mats=mr.sharedMaterials;
                        int renderer=System.Array.IndexOf(custom.prefab.GetComponentsInChildren<MeshRenderer>(true),mr);for(int i=0;i<Mathf.Min(mf.sharedMesh.subMeshCount,mats.Length);i++){var mat=WorkshopGeometry.OpeningPaintMaterial(custom.wall,renderer,i,mats[i]);if(mat!=null)PreviewMesh(mf.sharedMesh,matrix*local,InactiveMaterial(mat),i);}
                    }
                }
            }
            foreach(var item in previewRoofs)Draw(item.part,Offset(item.level),false);
        }


        WorkshopWall OpeningStart(WorkshopWall clicked,int span,float width=0,float alignment=0){
            if(clicked==null||clicked.kind!=WallKind.Solid)return clicked;
            WorkshopWall best=null;float score=float.PositiveInfinity;
            for(int i=0;i<span;i++){
                var w=draft.FindWall(clicked.x-(clicked.vertical?0:i),clicked.y-(clicked.vertical?i:0),clicked.vertical);
                if(WorkshopOpenings.CanPlace(draft,w,span,width,alignment)!=null)continue;
                float s=Mathf.Abs(i-(span-1)*.5f);if(s<score){best=w;score=s;}
            }return best??clicked;
        }
        void EditOpening(WorkshopGeometry.Pick pick,bool remove)
        {
            var w=remove?draft.OpeningLeader(pick.wall):pick.wall;
            if(w==null){status="Choose a wall section.";return;}
            if(remove){
                if(w.kind==WallKind.Solid){
                    if(tool==Tool.Erase){
                        var edge=new Edge{x=w.x,y=w.y,vertical=w.vertical,face=pick.face};
                        EraseWallRun(edge,new Vector2(w.x+.5f,w.y+.5f));
                    }
                    return;
                }if(tool==Tool.Door&&w.kind!=WallKind.Door||tool==Tool.Window&&w.kind!=WallKind.Window)return;
                Change("Remove opening");WorkshopOpenings.Clear(draft,w);Select(w);selectedFace=pick.face;return;
            }
            if(!HasOpeningSelection){status="Select an opening from the catalogue first.";return;}
            var preset=CurrentOpening(pick.face);
            var issue=SizeIssue(preset);if(issue!=null){status=issue;return;}
            w=OpeningStart(w,preset.span,preset.width,preset.alignment);var error=WorkshopOpenings.CanPlace(draft,w,preset.span,preset.width,preset.alignment,preset.height+preset.sill);
            if(error!=null){status=error;return;}
            var conflict=StyleLocationIssue(w,preset);if(conflict!=null){status=conflict;return;}
            Change("Place opening");
            var leader=WorkshopOpenings.Apply(draft,w,tool==Tool.Door?WallKind.Door:WallKind.Window,preset);
            if(leader.insertPrefab!=openingPrefab){leader.openingPaint?.Clear();leader.doorColours?.Clear();leader.doorTints?.Clear();leader.doorColourSlot=leader.doorColourRenderer=-1;}leader.insertPrefab=openingPrefab;if(styleBrush)styleBrush.CopyTo(leader);Select(leader);selectedFace=pick.face;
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
                // Draw visible corners even when zoom crops the remaining corners.
                var old=Handles.color;Handles.color=color;
                for(int i=0;i<4;i++){
                    var a=points[i];if(!r.Contains(new Vector2(a.x,a.y)))continue;var b=points[(i+3)%4]-a;var c=points[(i+1)%4]-a;
                    Handles.DrawAAPolyLine(3.5f,a+b.normalized*Mathf.Min(12,b.magnitude*.23f),a,a+c.normalized*Mathf.Min(12,c.magnitude*.23f));
                }
                Handles.color=old;
            }
            void OpeningOverlay(WorkshopWall w,WallFace face,float l,float right,float low,float high,Color color){
                if(w==null)return;
                float side=(face==WallFace.A?1:-1)*draft.Thickness(w)*.5f;
                var p=new[]{Project(WorkshopGeometry.FittedPoint(draft,w,l,side,low)),Project(WorkshopGeometry.FittedPoint(draft,w,right,side,low)),Project(WorkshopGeometry.FittedPoint(draft,w,right,side,high)),Project(WorkshopGeometry.FittedPoint(draft,w,l,side,high))};
                // Clip via GUI group instead of hiding a whole preview when zoomed.
                GUI.BeginGroup(r);
                try{
                    for(int i=0;i<p.Length;i++)p[i]-=new Vector3(r.x,r.y,0);
                    Handles.DrawSolidRectangleWithOutline(p,new Color(color.r,color.g,color.b,.14f),new Color(color.r,color.g,color.b,.8f));
                }finally{GUI.EndGroup();}
            }
            Handles.BeginGUI();
            try{
                var selected=SelectedWall;
                if(tool!=Tool.Paint&&selected!=null)Brackets(selected,selectedFace,new Color(.48f,.76f,1f,.95f));
                var w=draft.OpeningLeader(hover.wall);
                if(w!=null){
                    bool removing=tool==Tool.Erase||((tool==Tool.Door||tool==Tool.Window)&&(layerErase||Event.current.shift));
                    if(removing){
                        if(w.kind!=WallKind.Solid){
                            WorkshopGeometry.Opening(draft,w,0,draft.Span(w),out float l,out float rr,out float low,out float high);
                            OpeningOverlay(w,hover.face,l,rr,low,high,new Color(1,.35f,.3f,.95f));
                        }
                    }else if(!Selecting&&(tool==Tool.Door||tool==Tool.Window)&&HasOpeningSelection){
                        var preset=CurrentOpening(hover.face);if(SizeIssue(preset)!=null){Brackets(w,hover.face,Color.red);return;}var target=OpeningStart(hover.wall,preset.span,preset.width,preset.alignment);
                        var error=WorkshopOpenings.CanPlace(draft,target,preset.span,preset.width,preset.alignment,preset.height+preset.sill);
                        float width=Mathf.Min(preset.span,preset.width),low=tool==Tool.Door?0:preset.sill,high=Mathf.Min(draft.OpeningCeiling,low+preset.height);
                        OpeningOverlay(target,hover.face,(preset.span-width)*.5f+preset.alignment,(preset.span+width)*.5f+preset.alignment,low,high,error==null?new Color(.35f,.95f,.72f,.95f):new Color(1,.35f,.3f,.95f));
                    }else Brackets(w,hover.face,new Color(1,1,1,.85f));
                }
            }finally{Handles.EndGUI();}
        }
        enum RoofAction { Draw, Select, Cut }
        RoofAction roofAction;
        int selectedRoofIndex=-1,mergeRoofIndex;
        void DrawRoofMerge(WorkshopRoofSection branch){
            if(branch.type!=WorkshopRoofType.GabledTerrace)return;
            var sections=draft.RoofSections;
            var existing=string.IsNullOrEmpty(branch.mergeInto)?null:sections.Find(q=>q!=null&&q!=branch&&q.mergeId==branch.mergeInto);
            if(existing!=null){
                bool valid=WorkshopRoof.TryMergeRect(draft,draft.activeStorey,branch,existing,out var shape);
                EditorGUILayout.LabelField(valid?$"Merged into section {sections.IndexOf(existing)+1} ({shape.width}×{shape.height} m generated)":"Merge needs review (sections no longer meet)",EditorStyles.wordWrappedMiniLabel);
            }
            if(!string.IsNullOrEmpty(branch.mergeInto)&&GUILayout.Button("Unmerge roof")){Change("Unmerge roof");branch.mergeInto=null;}
            var targets=new System.Collections.Generic.List<WorkshopRoofSection>();
            var names=new System.Collections.Generic.List<string>();
            foreach(var other in sections){
                if(other==branch||other==null||!WorkshopRoof.TryMergeRect(draft,draft.activeStorey,branch,other,out _))continue;
                if(!string.IsNullOrEmpty(branch.mergeId)&&other.mergeInto==branch.mergeId)continue;
                targets.Add(other);names.Add($"Section {sections.IndexOf(other)+1} ({other.rect.width}×{other.rect.height} m)");
            }
            if(targets.Count==0){EditorGUILayout.HelpBox("Place a perpendicular gable touching or overlapping this section to merge.",MessageType.None);return;}
            mergeRoofIndex=EditorGUILayout.Popup("Merge into",Mathf.Clamp(mergeRoofIndex,0,targets.Count-1),names.ToArray());
            if(GUILayout.Button("Merge roofs")){
                var host=targets[mergeRoofIndex];
                Change("Merge perpendicular roofs");
                if(string.IsNullOrEmpty(host.mergeId))host.mergeId=System.Guid.NewGuid().ToString("N");
                if(string.IsNullOrEmpty(branch.mergeId))branch.mergeId=System.Guid.NewGuid().ToString("N");
                branch.mergeInto=host.mergeId;
                status="Merged roof sections. Original rectangles remain editable.";
            }
        }
        Vector2Int selectedCorner=new Vector2Int(-1,-1);
        bool layerErase,dragErase;
        static bool LayerCanErase(Tool t)=>t==Tool.Outdoor||t==Tool.Boundaries||t==Tool.Ground||t==Tool.SurfaceMask||t==Tool.Floor||t==Tool.Exterior||t==Tool.Interior||t==Tool.Party||t==Tool.Door||t==Tool.Window||t==Tool.Props||t==Tool.Anchor||t==Tool.Roof||t==Tool.Corner;
        WorkshopRoofSection SelectedRoof=>draft!=null&&draft.ManualRoofs&&selectedRoofIndex>=0&&selectedRoofIndex<draft.RoofSections.Count?draft.RoofSections[selectedRoofIndex]:null;
        RectInt DragRect(Vector2 p){
            var end=Cell(p);return new RectInt(Mathf.Min(dragCell.x,end.x),Mathf.Min(dragCell.y,end.y),Mathf.Abs(end.x-dragCell.x)+1,Mathf.Abs(end.y-dragCell.y)+1);
        }
        void DrawRoofPlan(System.Func<int,int,Rect> cellRect){
            var available=WorkshopRoof.AvailableCells(draft,draft.activeStorey,false);
            var blocked=WorkshopRoof.BlockedCells(draft,draft.activeStorey);
            foreach(var q in blocked){
                var cell=cellRect(q.x,q.y);EditorGUI.DrawRect(cell,new Color(.85f,.19f,.14f,.65f));
                float inset=Mathf.Min(3,cell.width*.2f);EditorGUI.DrawRect(new Rect(cell.x+inset,cell.center.y-1,Mathf.Max(0,cell.width-2*inset),2),new Color(1,.66f,.55f,.85f));
            }
            foreach(var q in available){
                int index=draft.ManualRoofs?draft.RoofSections.FindIndex(r=>r!=null&&r.rect.Contains(q)):-1;
                bool covered=draft.ManualRoofs?index>=0&&draft.RoofSections[index].type!=WorkshopRoofType.None:draft.roofEnabled&&!draft.roofExcluded.Contains(q);
                EditorGUI.DrawRect(cellRect(q.x,q.y),covered?(index>=0&&index==selectedRoofIndex?new Color(.25f,.9f,.75f,.6f):new Color(.25f,.55f,.95f,.45f)):new Color(.5f,.7f,.85f,.12f));
            }
            if(draft.ManualRoofs)for(int i=0;i<draft.RoofSections.Count;i++){
                var r=draft.RoofSections[i].rect;var a=cellRect(r.xMin,r.yMax-1);var z=cellRect(r.xMax-1,r.yMin);
                var c=i==selectedRoofIndex?Color.cyan:new Color(.35f,.65f,1);
                EditorGUI.DrawRect(new Rect(a.x,a.y,z.xMax-a.x,2),c);EditorGUI.DrawRect(new Rect(a.x,z.yMax-2,z.xMax-a.x,2),c);
                EditorGUI.DrawRect(new Rect(a.x,a.y,2,z.yMax-a.y),c);EditorGUI.DrawRect(new Rect(z.xMax-2,a.y,2,z.yMax-a.y),c);
                if(draft.RoofSections[i].type==WorkshopRoofType.GabledTerrace){
                    bool ns=WorkshopRoof.RidgeRunsNorthSouth(draft.RoofSections[i].direction,draft.roadFrontage);
                    var box=Rect.MinMaxRect(a.x,a.y,z.xMax,z.yMax);float inset=Mathf.Min(4,Mathf.Min(box.width,box.height)*.2f);
                    var ridge=ns?new Rect(box.center.x-1,box.y+inset,2,Mathf.Max(0,box.height-2*inset)):new Rect(box.x+inset,box.center.y-1,Mathf.Max(0,box.width-2*inset),2);
                    EditorGUI.DrawRect(ridge,new Color(.95f,.95f,.95f,.9f));
                }
            }
        }
        void ApplyRoofPlan(Vector2 p){
            if(Selecting){
                selectedRoofIndex=draft.ManualRoofs?draft.RoofSections.FindIndex(s=>s.rect.Contains(dragCell)):-1;
                Repaint();return;
            }
            var r=DragRect(p);bool cut=dragErase||roofAction==RoofAction.Cut;
            if(!draft.ManualRoofs&&roofAction==RoofAction.Select){status="Convert automatic coverage to sections to select a roof.";return;}
            if(!draft.ManualRoofs){
                var available=WorkshopRoof.AvailableCells(draft,draft.activeStorey,false);
                if(!cut){bool any=false;foreach(var q in r.allPositionsWithin)if(available.Contains(q)){any=true;break;}if(!any){WorkshopRoof.ValidSection(draft,draft.activeStorey,r,null,out var automaticReason);status=automaticReason??"No available roof cells.";return;}}
                Change(cut?"Cut automatic roof coverage":"Restore automatic roof coverage");
                if(!cut)draft.roofEnabled=true;
                foreach(var q in r.allPositionsWithin)if(available.Contains(q)){if(cut){if(!draft.roofExcluded.Contains(q))draft.roofExcluded.Add(q);}else draft.roofExcluded.Remove(q);}
                return;
            }
            if(cut){
                if(!draft.RoofSections.Exists(s=>s.rect.Overlaps(r)))return;
                Change("Cut roof sections");var pieces=WorkshopRoof.Cut(draft.RoofSections,r);draft.RoofSections.Clear();draft.RoofSections.AddRange(pieces);selectedRoofIndex=-1;return;
            }
            if(roofAction==RoofAction.Select||r.size==Vector2Int.one){
                int index=draft.RoofSections.FindIndex(s=>s.rect.Contains(dragCell));
                if(roofAction==RoofAction.Select||index>=0){selectedRoofIndex=index;Repaint();return;}
            }
            if(!WorkshopRoof.ValidSection(draft,draft.activeStorey,r,null,out var reason)){status=reason;return;}
            Change("Draw roof section");var section=WorkshopRoof.FromLegacy(draft.Snapshot(draft.activeStorey),r);draft.RoofSections.Add(section);selectedRoofIndex=draft.RoofSections.Count-1;
        }
        void DrawManualRoofSettings(){
            EditorGUILayout.HelpBox("Draw, select or cut rectangles in Floor plan. Shift-drag cuts. Blue = roof, white line = gable ridge, red = blocked by upper footprint. Place perpendicular gables touching or overlapping, select the branch, then Merge roofs.",MessageType.None);
            var names=new string[draft.RoofSections.Count+1];names[0]="New section defaults";
            for(int i=0;i<draft.RoofSections.Count;i++){var r=draft.RoofSections[i].rect;names[i+1]=$"{i+1}: {draft.RoofSections[i].type} ({r.width}×{r.height} m)";}
            selectedRoofIndex=EditorGUILayout.Popup("Section",Mathf.Clamp(selectedRoofIndex+1,0,names.Length-1),names)-1;
            var s=SelectedRoof;
            if(DrawRoofSettingsTabs()){
                DrawRoofDetailSettings(s);
                if(GUILayout.Button(threeD?"Return to roof plan":"Preview roofs in 3D")){threeD=!threeD;SetRoofPreview(threeD);}
                return;
            }
            if(s!=null){
                var r=s.rect;
                EditorGUI.BeginChangeCheck();
                int x=EditorGUILayout.DelayedIntField("X",r.x),y=EditorGUILayout.DelayedIntField("Y",r.y),w=EditorGUILayout.DelayedIntField("Width (m)",r.width),h=EditorGUILayout.DelayedIntField("Depth (m)",r.height);
                if(EditorGUI.EndChangeCheck()){
                    var next=new RectInt(x,y,w,h);
                    if(WorkshopRoof.ValidSection(draft,draft.activeStorey,next,s,out var reason)){Change("Move or resize roof section");s.rect=next;}else status=reason;
                }
                DrawRoofMerge(s);
                if(GUILayout.Button("Delete section")){Change("Delete roof section");draft.RoofSections.RemoveAt(selectedRoofIndex);selectedRoofIndex=-1;return;}
            }
            EditorGUI.BeginChangeCheck();
            var type=(WorkshopRoofType)EditorGUILayout.EnumPopup("Roof type",s?.type??draft.RoofType);
            bool hipHigh=(s?.detail??draft.RoofDetail).hipHigh;
            var direction=DrawRoofOrientation(type,s?.direction??draft.RoofDirection,ref hipHigh);
            float angle=s?.pitch??draft.RoofPitch;if(type!=WorkshopRoofType.Flat&&type!=WorkshopRoofType.None)angle=SuiteNavigation.Slider("Pitch",angle,5,60);
            var scale=EditorGUILayout.Vector2Field("UV tiling",s?.uvScale??draft.RoofUVScale);scale=new Vector2(Mathf.Max(.01f,scale.x),Mathf.Max(.01f,scale.y));
            var offset=EditorGUILayout.Vector2Field("UV offset",s?.uvOffset??draft.RoofUVOffset);
            if(EditorGUI.EndChangeCheck()){Change("Edit roof section");if(s!=null){
                var candidate=s.Copy();candidate.type=type;candidate.direction=direction;
                if(draft.RoofSections.Exists(q=>q!=null&&q!=s&&q.rect.Overlaps(s.rect)&&!WorkshopRoof.CrossGable(draft,candidate,q))){
                    status="Separate joined roofs before changing the ridge axis or roof type.";return;
                }
                s.type=type;s.direction=direction;s.detail??=new WorkshopRoofDetail();s.detail.hipHigh=hipHigh;s.pitch=angle;s.uvScale=scale;s.uvOffset=offset;}else{draft.RoofType=type;draft.RoofDirection=direction;var roofDetail=draft.RoofDetail;roofDetail.hipHigh=hipHigh;draft.RoofDetail=roofDetail;draft.RoofPitch=angle;draft.RoofUVScale=scale;draft.RoofUVOffset=offset;}}
            // UnityEngine.Object can be a destroyed/missing native object even
            // when its managed reference is non-null. Use Unity's null equality
            // instead of ?.name, which bypasses it and can abort the inspector.
            var surfaceMaterial=s!=null?s.material:draft.roofMaterial;
            var wallMaterial=s!=null?s.wallMaterial:draft.RoofWallMaterial;
            EditorGUILayout.LabelField("Roof surface",surfaceMaterial!=null?surfaceMaterial.name:"Default");if(GUILayout.Button("Browse roof surfaces"))roofPalette=1;
            EditorGUILayout.LabelField("Roof wall",wallMaterial!=null?wallMaterial.name:"UV checker (default)");if(GUILayout.Button("Browse roof wall materials"))roofPalette=2;
            if(s!=null&&s.type==WorkshopRoofType.GabledTerrace){
                EditorGUI.BeginChangeCheck();
                bool show=EditorGUILayout.Toggle("Valley flashing",s.valleyFlashing);
                float width=s.valleyWidth;var metal=s.valleyMaterial;
                var tiling=s.valleyUVScale;var shift=s.valleyUVOffset;
                if(show){
                    width=SuiteNavigation.Slider("Strip on this slope (m)",width,.03f,.5f);
                    metal=(Material)EditorGUILayout.ObjectField("Valley material",metal,typeof(Material),false);
                    RoofPartUV("Valley",ref tiling,ref shift);
                }
                if(EditorGUI.EndChangeCheck()){Change("Edit valley flashing");s.valleyFlashing=show;s.valleyWidth=width;s.valleyMaterial=metal;s.valleyUVScale=tiling;s.valleyUVOffset=shift;}
            }
            DrawRoofCourses(s);
            if(wallMaterial!=null&&GUILayout.Button("Reset roof wall to UV checker")){Change("Reset roof wall material");if(s!=null)s.wallMaterial=null;else draft.RoofWallMaterial=null;}
            if(GUILayout.Button(threeD?"Return to roof plan":"Preview roofs in 3D")){threeD=!threeD;SetRoofPreview(threeD);}
        }
        void DrawCornerPlan(Rect b,float size){
            var topology=new WorkshopGeometry.ExteriorTopology(draft,draft.activeStorey);
            for(int x=0;x<=draft.width;x++)for(int y=0;y<=draft.depth;y++){
                var p=new Vector2Int(x,y);if(!topology.Corner(p,out _,out _))continue;
                var settings=draft.CornerSettings(draft.activeStorey,p);
                Handles.color=p==selectedCorner?Color.cyan:settings.enabled?new Color(.9f,.75f,.4f):new Color(.65f,.65f,.65f);
                Handles.DrawSolidDisc(PlanPos(b,size,x,y),Vector3.forward,p==selectedCorner?6:4);
            }
        }
        void ApplyCornerPlan(Vector2 p){
            var q=new Vector2Int(Mathf.RoundToInt(p.x),Mathf.RoundToInt(p.y));
            if(!new WorkshopGeometry.ExteriorTopology(draft,draft.activeStorey).Corner(q,out _,out _)){status="Choose an exposed external wall corner.";return;}
            selectedCorner=q;
            if(dragErase){var c=draft.CornerSettings(draft.activeStorey,q).Copy();c.enabled=false;Change("Disable corner trim");draft.CornerOverrides.RemoveAll(o=>o.point==q);draft.CornerOverrides.Add(c);}
        }
        void DrawCornerInspector(){
            EditorGUILayout.LabelField("CORNER DETAILING",EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Select a corner in the floor plan. Set storey-wide defaults below, or override one corner. Erase disables that corner.",MessageType.None);
            DrawWallDetailSettings();
            if(!new WorkshopGeometry.ExteriorTopology(draft,draft.activeStorey).Corner(selectedCorner,out _,out _))return;
            var p=selectedCorner;var existing=draft.CornerOverrides.Find(c=>c.point==p);
            EditorGUILayout.LabelField("Corner "+p,EditorStyles.boldLabel);
            var c=draft.CornerSettings(draft.activeStorey,p).Copy();
            EditorGUI.BeginChangeCheck();
            c.enabled=EditorGUILayout.Toggle("Enabled",c.enabled);
            using(new EditorGUILayout.HorizontalScope()){DrawProfileIcon(CornerIcon(c.profile));c.profile=(WorkshopCornerProfile)EditorGUILayout.EnumPopup("Profile",c.profile);}
            c.material=WorkshopMaterialField("Material",c.material);
            c.width=SuiteNavigation.Slider("Width (m)",c.width,.06f,.45f);c.projection=SuiteNavigation.Slider("Projection (m)",c.projection,.003f,.12f);
            c.segmentHeight=SuiteNavigation.Slider("Course height (m)",c.segmentHeight,.05f,.6f);c.mortarGap=SuiteNavigation.Slider("Mortar gap (m)",c.mortarGap,0,c.segmentHeight*.35f);
            c.reverse=EditorGUILayout.Toggle("Reverse courses",c.reverse);
            c.startHeight=SuiteNavigation.Slider("Start (m)",c.startHeight,0,draft.wallHeight);
            bool full=EditorGUILayout.Toggle("Continue to roof",c.endHeight<=0);
            c.endHeight=full?0:SuiteNavigation.Slider("End (m)",c.endHeight<=0?draft.wallHeight:c.endHeight,Mathf.Max(.01f,c.startHeight),draft.wallHeight);
            if(EditorGUI.EndChangeCheck()){Change("Edit corner override");draft.CornerOverrides.RemoveAll(o=>o.point==p);draft.CornerOverrides.Add(c);}
            if(existing!=null&&GUILayout.Button("Reset to automatic")){Change("Reset corner override");draft.CornerOverrides.RemoveAll(o=>o.point==p);}
        }
        void DrawOpeningDetail(WorkshopWall w,Section section){
            if((!w.exterior||w.partyWall)&&w.kind!=WallKind.Window&&w.architecturalDetail?.extension?.bay!=true)return;
            EditorGUILayout.Space();EditorGUILayout.LabelField("OPENING ARCHITECTURAL DETAIL",EditorStyles.boldLabel);
            var detail=w.architecturalDetail?.Copy()??new WorkshopOpeningDetail();
            EditorGUI.BeginChangeCheck();
            void Trim(string label,WorkshopOpeningTrim t,bool arch){
                EditorGUILayout.LabelField(label,EditorStyles.boldLabel);
                using(new EditorGUILayout.HorizontalScope()){DrawProfileIcon(OpeningTrimIcon(t.profile));t.profile=(WorkshopOpeningTrimProfile)EditorGUILayout.EnumPopup("Profile",t.profile);}
                if(!arch&&t.profile==WorkshopOpeningTrimProfile.SegmentalArch)t.profile=WorkshopOpeningTrimProfile.Square;
                if(t.profile==WorkshopOpeningTrimProfile.None)return;
                BrowseDetailMaterial(label,t.material,()=>{var d=w.architecturalDetail;return d==null?null:(label=="Stone sill"?d.sill:label=="Lintel / head"?d.lintel:d.surround).material;},m=>{
                    if(w!=styleWall)Change("Paint "+label);var d=w.architecturalDetail?.Copy()??new WorkshopOpeningDetail();
                    (label=="Stone sill"?d.sill:label=="Lintel / head"?d.lintel:d.surround).material=m;w.architecturalDetail=d;
                });
                t.height=EditorGUILayout.Slider(label=="Side surrounds"?"Width (m)":"Height (m)",t.height,.025f,.45f);
                if(label=="Stone sill")t.verticalOffset=EditorGUILayout.Slider("Vertical Offset (m)",t.verticalOffset,-.1f,.15f);
                t.projection=SuiteNavigation.Slider("Projection (m)",t.projection,.003f,.2f);
                t.extension=SuiteNavigation.Slider("Extension (m)",t.extension,0,.35f);
                t.uvScale=EditorGUILayout.Vector2Field("UV tiling",t.uvScale==Vector2.zero?Vector2.one:t.uvScale);
                t.uvScale=new Vector2(Mathf.Max(.01f,t.uvScale.x),Mathf.Max(.01f,t.uvScale.y));
                t.uvOffset=EditorGUILayout.Vector2Field("UV offset",t.uvOffset);
                t.uvAngle=EditorGUILayout.FloatField("UV rotation (°)",t.uvAngle);
                if(GUILayout.Button("Reset "+label+" UVs")){t.uvScale=Vector2.one;t.uvOffset=Vector2.zero;t.uvAngle=0;GUI.changed=true;}
            }
            if(section==Section.Frame||section==Section.Glazing)WindowFrameControls(detail.windowFrame,section);
            if(section==Section.Bay||section==Section.Canopy)ExtensionControls(w,detail.extension);
            if(section==Section.Trim&&w.exterior&&w.kind==WallKind.Window&&!detail.extension.bay)Trim("Stone sill",detail.sill,false);
            if(section==Section.Trim&&w.exterior&&(w.kind!=WallKind.Window||!detail.extension.bay)){Trim("Lintel / head",detail.lintel,true);Trim("Side surrounds",detail.surround,false);}
            if(EditorGUI.EndChangeCheck()){if(w!=styleWall)Change("Edit opening trim");w.architecturalDetail=detail;}
        }
        void EraseWallRun(Edge edge,Vector2 p){
            var walls=new System.Collections.Generic.List<WorkshopWall>();
            foreach(var e in Run(edge,p)){
                var w=draft.FindWall(e.x,e.y,e.vertical);
                if(w!=null&&(tool==Tool.Erase|| (tool==Tool.Party?w.partyWall:tool==Tool.Exterior?w.exterior&&!w.partyWall:!w.exterior)))walls.Add(w);
            }
            if(walls.Count==0)return;
            var leaders=new System.Collections.Generic.HashSet<WorkshopWall>();
            foreach(var w in walls){var leader=draft.OpeningLeader(w);if(leader!=null&&leader.kind!=WallKind.Solid)leaders.Add(leader);}
            foreach(var w in walls)foreach(var opening in draft.walls){
                if(opening.kind==WallKind.Solid||opening.openingOffset>0||!WorkshopOpenings.SameLine(w,opening)||leaders.Contains(opening))continue;
                WorkshopGeometry.Opening(draft,opening,0,draft.Span(opening),out float l,out float r,out _,out _);float start=WorkshopOpenings.Along(opening),a=WorkshopOpenings.Along(w);
                if(start+l<a+1-.0001f&&start+r>a+.0001f){status="Remove the aligned opening before erasing its supporting wall.";return;}
            }
            Change("Erase wall run");foreach(var leader in leaders)WorkshopOpenings.Clear(draft,leader);
            foreach(var w in walls){if(draft.IsEntrance(w))draft.hasEntrance=false;draft.walls.Remove(w);draft.anchors.RemoveAll(a=>a.x==w.x&&a.y==w.y&&a.vertical==w.vertical);}
            ClearSelection();
        }
    }
}
