using System;
using System.Collections.Generic;
using Aftermath.Buildings;
using UnityEditor;
using UnityEngine;

namespace Aftermath.Prototype.Editor
{
    internal sealed partial class TownshipPanel
    {
        const string Output="Assets/Aftermath/TownshipData";
        [SerializeField] UrbanWorldProfile source;
        [SerializeField] TownshipBake.Options setup=new TownshipBake.Options();
        [SerializeField] TownshipBake baked;
        [SerializeField] string notice;
        [SerializeField] bool showTemplates;
        [SerializeField] TownshipSettings settings;
        [SerializeField] int radius=4, surfaceIndex, category;
        [SerializeField] float shade=.72f;
        bool markings,decalsOpen=true;
        DefaultAsset decalsFolder;

        void Import()
        {
            draft.arterialWidth=source.mainRoadWidth;
            draft.localWidth=source.minorRoadWidth;
            draft.secondaryWidth=Mathf.Lerp(draft.localWidth,draft.arterialWidth,.7f);
            draft.linkWidth=Mathf.Lerp(draft.localWidth,draft.arterialWidth,.35f);
            draft.pavement=source.roadPavementWidth;
            draft.rounding=source.junctionRounding;
            draft.housing=source.residentialZoneWeight;
            draft.shops=source.commercialZoneWeight;
            draft.industry=source.industrialZoneWeight;
            setup.depth=source.maximumPlotDepth;
            setup.fill=source.plotFillPercent;
            setup.terraceChance=source.terraceRowChance;
            setup.surfaces=source.surfaceLibrary;
            setup.palette=source.palette;
            setup.decals=setup.surfaces && setup.surfaces.enableRoadDecals;
            setup.catalogue=source.templates==null ? Array.Empty<BuildingTemplate>() : (BuildingTemplate[])source.templates.Clone();
            notice="Baseline copied. Generate a mockup to apply the new road dimensions.";
        }

        void Discover()
        {
            var ids=AssetDatabase.FindAssets("t:BuildingTemplate",new[]{"Assets/Aftermath"});
            Array.Sort(ids,StringComparer.Ordinal);
            var available=new List<BuildingTemplate>();
            foreach(string id in ids)
            {
                var t=AssetDatabase.LoadAssetAtPath<BuildingTemplate>(AssetDatabase.GUIDToAssetPath(id));
                if (UrbanBuildingVisuals.ValidPrefab(t) && DesignerPlotPacker.TownshipGeometryValid(t)) available.Add(t);
            }
            setup.catalogue=available.ToArray();
            notice=available.Count+" eligible Workshop templates found.";
        }


        void Initialise()
        {
            if (settings)
            {
                if(baked && counts.Count==0 && baked.rows!=null && baked.rows.Length>0) Recount();
                return;
            }
            string path=EditorPrefs.GetString(PrefKey,Output+"/TownshipSettings.asset");
            if(!AssetDatabase.LoadAssetAtPath<TownshipSettings>(path)) path=Output+"/TownshipSettings.asset";
            settings=AssetDatabase.LoadAssetAtPath<TownshipSettings>(path);
            if (!settings)
            {
                source=AssetDatabase.LoadAssetAtPath<UrbanWorldProfile>("Assets/Aftermath/UrbanData/UrbanWorldProfile.asset");
                if(source) Import();

                settings=CreateInstance<TownshipSettings>();
                settings.name="Unsaved town";
                setup.surfaces=TownshipSettings.CopyLibrary(setup.surfaces,settings);
                Remember();
                Flush();
            }
            else
            {
                setup=settings.options;
                selected=Mathf.Clamp(settings.selected,0,settings.rules.Total-1);
                radius=settings.radius; shade=settings.shade;
                if (settings.mockup) Show(settings.mockup);
                baked=settings.bake;
                draft=settings.rules;
                Recount();
                if (setup.weights==null) setup.weights=new List<TownshipBake.Options.Weight>();
            }
        }

        void Remember()
        {
            settings.rules=draft; settings.options=setup;
            settings.selected=selected; settings.radius=radius; settings.shade=shade;
            settings.bake=baked && EditorUtility.IsPersistent(baked)?baked:null;
            if (plan && EditorUtility.IsPersistent(plan)) settings.mockup=plan;
            if(!EditorUtility.IsPersistent(settings)) return;
            EditorUtility.SetDirty(settings);
            EditorApplication.delayCall-=Flush;
            EditorApplication.delayCall+=Flush;
        }

        void Flush()
        {
            EditorApplication.delayCall-=Flush;
            if (settings && EditorUtility.IsPersistent(settings)) AssetDatabase.SaveAssetIfDirty(settings);
        }

        void World()
        {
            GUILayout.Label($"{Size} × {Size} m   /   {Total} chunks   /   125 m",EditorStyles.boldLabel);
            TownControls();
            setup.palette=(UrbanTilePalette)EditorGUILayout.ObjectField("Tile palette",setup.palette,typeof(UrbanTilePalette),false);
            if (EditorUtility.IsPersistent(settings) && GUILayout.Button("Locate Township settings")) EditorGUIUtility.PingObject(settings);
        }

        void RoadSettings()
        {
                if(SectionOpen("Asphalt and pavements")){
                draft.arterialWidth=Aftermath.BuildingWorkshop.Editor.SuiteNavigation.Slider("A-road",draft.arterialWidth,3,10);
                Hint("A-road (m)",draft.arterialWidth,3,"Higher values widen the rendered strip.");
                draft.secondaryWidth=Aftermath.BuildingWorkshop.Editor.SuiteNavigation.Slider("Secondary",draft.secondaryWidth,3,9);
                Hint("Secondary (m)",draft.secondaryWidth,2,"Higher values widen the rendered strip.");
                draft.linkWidth=Aftermath.BuildingWorkshop.Editor.SuiteNavigation.Slider("B-road",draft.linkWidth,3,8);
                Hint("B-road (m)",draft.linkWidth,1,"Higher values widen the rendered strip.");
                draft.localWidth=Aftermath.BuildingWorkshop.Editor.SuiteNavigation.Slider("Residential",draft.localWidth,2,7);
                Hint("Residential (m)",draft.localWidth,4,"Higher values widen the rendered strip.");
                draft.pavement=Aftermath.BuildingWorkshop.Editor.SuiteNavigation.Slider("Pavement",draft.pavement,.5f,2.5f);
                Hint("Pavement (m)",draft.pavement,2,"Higher values widen the rendered strip.");
                draft.rounding=Aftermath.BuildingWorkshop.Editor.SuiteNavigation.Slider("Junction rounding",draft.rounding,0,4);
                Hint("Junction rounding (m)",draft.rounding,1,"Higher values soften junction corners.");
                }
            if(SectionOpen("Mesh spacing and markings",false))
                UrbanSurfaceEditor.DrawRoadSettings(setup.surfaces,ref markings);
        }

        int buildingCategory;
        void Buildings()
        {
                setup.depth=Aftermath.BuildingWorkshop.Editor.SuiteNavigation.IntSlider("Maximum depth",setup.depth,8,100);
                setup.fill=Aftermath.BuildingWorkshop.Editor.SuiteNavigation.IntSlider("Plot fill %",setup.fill,0,100);
                if(plan&&plan.localEstates)EditorGUILayout.HelpBox("Estate group weights and street setbacks are set in Estates and Roads. The following three controls apply to legacy plans.",MessageType.Info);
                using(new EditorGUI.DisabledScope(plan&&plan.localEstates)){
                setup.terraceChance=Aftermath.BuildingWorkshop.Editor.SuiteNavigation.IntSlider("Terrace bias %",setup.terraceChance,0,100);
                setup.setback=Aftermath.BuildingWorkshop.Editor.SuiteNavigation.Slider("Setback (m)",setup.setback,.25f,4);
                setup.tolerance=Aftermath.BuildingWorkshop.Editor.SuiteNavigation.Slider("Bend tolerance (m)",setup.tolerance,.1f,4);
                }
                Illustration();
                if (GUILayout.Button("Find published Workshop templates")) { Discover(); Invalidate(3); }
                buildingCategory=GUILayout.Toolbar(buildingCategory,new[]{"Housing","Shops","Industry"});
                GUILayout.Label("Township spawn weights",EditorStyles.boldLabel);
                TemplateControls();
                if(GUILayout.Button("Reset to Workshop weights")) { setup.weights.Clear(); Invalidate(3); }
                showTemplates=EditorGUILayout.Foldout(showTemplates,$"Catalogue ({setup.catalogue.Length})",true);
                if (showTemplates)
                {
                    var so=new SerializedObject(settings);
                    EditorGUILayout.PropertyField(so.FindProperty("options.catalogue"),true);
                    so.ApplyModifiedProperties();
                    setup=settings.options;
                }

        }

        void Lighting()
        {
                setup.lights=GUILayout.Toggle(setup.lights,"Streetlights");
                if (setup.lights)
                {
                    EditorGUILayout.LabelField("Township baked placement",EditorStyles.boldLabel);
                    setup.lamp=(GameObject)EditorGUILayout.ObjectField("Optional prefab",setup.lamp,typeof(GameObject),false);
                    setup.lampEmission=(Material)EditorGUILayout.ObjectField("Emissive Material",setup.lampEmission,typeof(Material),false);
                    EditorGUILayout.HelpBox("Assign only the diffuser material. Streetlight colour, exposure and schedule are in Stylise / Lighting.",MessageType.Info);
                    Fixtures();
                    setup.lampHeight=Aftermath.BuildingWorkshop.Editor.SuiteNavigation.Slider("Height (m)",setup.lampHeight,3,12);
                    setup.intensity=Aftermath.BuildingWorkshop.Editor.SuiteNavigation.Slider("Light intensity",setup.intensity,0,20);
                    GUILayout.Label("Lamp spacing in metres • zero disables");
                    setup.spacing.x=Aftermath.BuildingWorkshop.Editor.SuiteNavigation.Slider("A-road",setup.spacing.x,0,100);
                    setup.spacing.y=Aftermath.BuildingWorkshop.Editor.SuiteNavigation.Slider("Secondary",setup.spacing.y,0,100);
                    setup.spacing.z=Aftermath.BuildingWorkshop.Editor.SuiteNavigation.Slider("B-road",setup.spacing.z,0,100);
                    setup.spacing.w=Aftermath.BuildingWorkshop.Editor.SuiteNavigation.Slider("Residential",setup.spacing.w,0,100);
                }

        }

        void Surfaces()
        {
            var lib=setup.surfaces;
            var list=new List<UrbanSurfaceDefinition>();
            void Add(UrbanSurfaceDefinition d) { if(d && !list.Contains(d)) list.Add(d); }
            Add(lib.grass); Add(lib.asphalt); Add(lib.pavement); Add(lib.kerb); Add(lib.concrete); Add(lib.soil);
            if(lib.additionalSurfaces!=null) foreach(var extra in lib.additionalSurfaces) Add(extra);
            if(lib.plotMappings!=null) foreach(var m in lib.plotMappings) if(m!=null) Add(m.surface);
            if(list.Count==0) return;
            surfaceIndex=EditorGUILayout.Popup("Surface",Mathf.Clamp(surfaceIndex,0,list.Count-1),list.ConvertAll(x=>x.name).ToArray());
            UrbanInspectorVisuals.TexturePreview(list[surfaceIndex].texture);
            if (list.Count>0 && AssetDatabase.GetAssetPath(list[surfaceIndex])==AssetDatabase.GetAssetPath(settings))
            {
                var detail=new SerializedObject(list[surfaceIndex]);
                foreach(var key in new[]{"texture","tint","placeholder","repeatWorldUnits","tileVariants","allowVegetation"})
                    EditorGUILayout.PropertyField(detail.FindProperty(key),true);
                if (detail.hasModifiedProperties && detail.FindProperty("allowVegetation").boolValue!=list[surfaceIndex].allowVegetation)
                    detail.FindProperty("vegetationConfigured").boolValue=true;
                if(detail.ApplyModifiedProperties())
                {
                    var edited=list[surfaceIndex];
                    Invalidate(4); settings.completed&=~8;
                    if(edited==lib.asphalt || edited==lib.kerb || edited==lib.pavement) settings.completed&=~1;
                }
            }
            var edges=new SerializedObject(lib.decorations);
            GUILayout.Label("Dirt and grass edges",EditorStyles.boldLabel);
            foreach(var key in new[]{"enableTransitions","edgeWidth","edgeRoughness","edgeOpacity","edgeTint","dirtRepeat","dirtPatches"})
                EditorGUILayout.PropertyField(edges.FindProperty(key),true);
            if(edges.ApplyModifiedProperties()) Invalidate(4);
            var so=new SerializedObject(lib);
            foreach(var key in new[]{"kerbTop","kerbFace","kerbRepeatLength","kerbFaceWidth","kerbWidth"})
                EditorGUILayout.PropertyField(so.FindProperty(key),true);
            if(so.ApplyModifiedProperties()){ settings.completed&=~5; Remember(); }
            EditorGUILayout.PropertyField(so.FindProperty("plotMappings"),true);
            if(so.ApplyModifiedProperties()){ settings.completed&=~8; Invalidate(4); }
        }

        void Vegetation()
        {
            setup.vegetation=GUILayout.Toggle(setup.vegetation,"Ground vegetation");
            setup.trees=GUILayout.Toggle(setup.trees,"Trees");
            var cfg=setup.surfaces.decorations;
            if(draft.enableRiver || category>=8) TownshipSettings.RiverPlants(cfg);
            var so=new SerializedObject(cfg);
            category=GUILayout.SelectionGrid(category,new[]{"Global","Dirt (Surfaces)","Large bushes","Small bushes","Long grass","Short grass","Weeds","Trees","Riverbank","Water"},2);
            if(category==1){ EditorGUILayout.HelpBox("Adjust dirt in Surfaces.",MessageType.Info); return; }
            if(category==7)
            {
                setup.useTreeCatalogue=EditorGUILayout.Toggle("Use manual tree list",setup.useTreeCatalogue);
                setup.overallTreeDensity=Aftermath.BuildingWorkshop.Editor.SuiteNavigation.Slider("Overall Tree Density",setup.overallTreeDensity,0,8);
                setup.greenZoneDensity=Aftermath.BuildingWorkshop.Editor.SuiteNavigation.Slider("Green Zone trees / ha",setup.greenZoneDensity*10000,0,10000)*.0001f;
                setup.greenbeltDensity=Aftermath.BuildingWorkshop.Editor.SuiteNavigation.Slider("Open land trees / ha",setup.greenbeltDensity*10000,0,2500)*.0001f;
                setup.treeClustering=Aftermath.BuildingWorkshop.Editor.SuiteNavigation.Slider("Clustering",setup.treeClustering,0,1);
                if(setup.treeClustering>0)setup.groveSize=Aftermath.BuildingWorkshop.Editor.SuiteNavigation.Slider("Grove scale (m)",setup.groveSize,6,100);
                if(!setup.useTreeCatalogue) EditorGUILayout.HelpBox("Uses *_LOD prefabs in Assets/Models/Trees/Prefab. Falls back to the manual list.",MessageType.Info);
            }
            VegetationControls(cfg);
            string[] categories={"","dirtPatches","largeBushes","smallBushes","longGrass","shortGrass","weeds","","riverbank","water"};
            var field=so.GetIterator();
            bool enter=true;
            while(field.NextVisible(enter))
            {
                enter=false;
                if (field.name=="m_Script" || field.name.StartsWith("edge") || field.name=="enableTransitions" ||
                    field.name=="blendGardenEdges" || field.name=="dirtRepeat") continue;
                if(field.name=="treeDensity") continue;
                if(field.name=="treeSpacing"&&category==7){
                    field.floatValue=Aftermath.BuildingWorkshop.Editor.SuiteNavigation.Slider(new GUIContent("Min trunk gap (m)","Canopies can overlap. Road, building and access exclusions still apply."),field.floatValue,1,Mathf.Max(20,field.floatValue));
                    continue;
                }
                bool tree=field.name.StartsWith("tree") || field.name=="enableTrees";
                int index=field.name=="riverbankWidth"?8:Array.IndexOf(categories,field.name);
                if (category!=(tree?7:Mathf.Max(0,index))) continue;
                EditorGUILayout.PropertyField(field,true);
            }
            if(so.ApplyModifiedProperties())
            {
                if(category==0) settings.completed&=~2;
                Invalidate(6);
            }
        }

        void Decals()
        {
            UrbanRoadDecalEditor.Draw(setup.surfaces,ref decalsOpen,ref decalsFolder);
            setup.decals=setup.surfaces.enableRoadDecals;
        }

        void BuildingMockupButton()
        {
            bool capture=EditorGUILayout.Toggle("Capture plot diagnostics",settings.capturePlotDiagnostics);
            if(capture!=settings.capturePlotDiagnostics){settings.capturePlotDiagnostics=capture;Remember();}
            bool ready=plan && settings.stage>=2 && plan.routes!=null && plan.routes.Length>0;
            if(!ready) EditorGUILayout.HelpBox("Update Roads and Estates first.",MessageType.Info);
            using(new EditorGUI.DisabledScope(!ready))
                if(GUILayout.Button("Update Mockup",GUILayout.Height(30)))
                {
                    PreviewBuildings();
                    GUIUtility.ExitGUI();
                }
            if(baked && settings.stage<3)
                EditorGUILayout.HelpBox("Showing the previous building mix. Update Mockup to apply your changes.",MessageType.Info);
            else if(baked) GUILayout.Label("Click a plot to identify its building.",EditorStyles.miniLabel);
        }

        // Publish a copy only when the user saves or starts construction.
        static TownshipBake SavePacked(TownshipBake previewBake,string folder)
        {
            var saved=Instantiate(previewBake);
            saved.hideFlags=HideFlags.None;
            saved.plan=Instantiate(previewBake.plan);
            saved.plan.hideFlags=HideFlags.None;
            saved.plan.name="Resolved township";
            string path=folder+"/Packed_"+saved.plan.rules.seed+".asset";
            var current=AssetDatabase.LoadAssetAtPath<TownshipBake>(path);
            if(current)
            {
                if(!current.plan || AssetDatabase.GetAssetPath(current.plan)!=path)
                    throw new InvalidOperationException("Unexpected packed town. Check "+path);
                var layout=current.plan;
                EditorUtility.CopySerialized(saved.plan,layout);
                DestroyImmediate(saved.plan);
                saved.plan=layout;
                // The town owns the editable library. Avoid cloning another set
                // of surface subassets on each generation.
                saved.settings.surfaces=previewBake.settings.surfaces;
                EditorUtility.CopySerialized(saved,current);
                DestroyImmediate(saved);
                EditorUtility.SetDirty(layout);
                EditorUtility.SetDirty(current);
                AssetDatabase.SaveAssetIfDirty(current);
                return current;
            }
            if(System.IO.File.Exists(path)) throw new InvalidOperationException("Unexpected asset at "+path);
            AssetDatabase.CreateAsset(saved,path);
            AssetDatabase.AddObjectToAsset(saved.plan,saved);
            saved.settings.surfaces=TownshipSettings.CopyLibrary(previewBake.settings.surfaces,saved);
            EditorUtility.SetDirty(saved);
            AssetDatabase.SaveAssetIfDirty(saved);
            return saved;
        }

        void KeepBuildingPreview()
        {
            if(!baked || EditorUtility.IsPersistent(baked) || settings.stage!=3) return;
            var saved=SavePacked(baked,Folder);
            Show(saved.plan);
            baked=saved;
            Recount();
            Remember();
        }

        static bool SameRows(TownshipBake previous,TownshipBake current)
        {
            if(previous.rows==null || previous.rows.Length!=current.rows.Length) return false;
            for(int i=0;i<current.rows.Length;i++)
                if(JsonUtility.ToJson(previous.rows[i])!=JsonUtility.ToJson(current.rows[i])) return false;
            return true;
        }

        bool PreviewBuildings(bool repack=false)
        {
            if (!setup.surfaces) { notice="Township surface library is missing."; return false; }
            if (setup.catalogue.Length==0) Discover();
            EnsureBoundarySettings();
            bool layoutChanged=plan.localEstates&&plan.layoutInputs!=EstateInputs(setup);
            bool preserve=!layoutChanged&&!repack&&baked&&baked.partyFenceVersion==2&&baked.plan==plan&&settings.stage==3&&baked.rows!=null&&
                !Array.Exists(baked.rows,TownshipPlanner.RepeatedTerrace)&&!Array.Exists(baked.rows,row=>{
                    for(int j=0;j<row.count;j++)if(row.At(j).rearGardenMask!=(TownshipGardenDressing.Outline(row,j)!=null&&Array.Exists(TownshipGardenDressing.Outline(row,j),v=>v.y>TownshipBake.Row.DepthOf(row.At(j))+.001f)))return true;
                    return false;
                });
            var result=preserve?Instantiate(baked):CreateInstance<TownshipBake>();
            result.boundarySettings=settings.boundarySettings;
            result.plan=Instantiate(plan);
            result.plan.hideFlags=HideFlags.None;
            result.plan.name="Resolved township";
            result.settings=JsonUtility.FromJson<TownshipBake.Options>(JsonUtility.ToJson(setup));
            result.settings.surfaces=setup.surfaces;
            try
            {
                // Refresh the entire dependent layout on an explicit repack or a catalogue edit.
                // Ordinary bakes keep the persisted assignments and route indices.
                if(result.plan.localEstates&&!preserve&&(repack||layoutChanged))
                    BuildEstatePlan(result.plan,result.settings);
                var planner=new TownshipPlanner(result.plan.rules);
                if(preserve)planner.RebuildBoundaries(result,settings.capturePlotDiagnostics);
                else planner.Resolve(result,buildDetails:false,captureDiagnostics:settings.capturePlotDiagnostics);
                TownshipChecks.Validate(result);
                if(!layoutChanged&&!repack&&settings.stage==3 && baked && baked.plan==plan &&
                    baked.partyFenceVersion==2&&SameRows(baked,result)&&!BoundarySettingsChanged())
                {
                    baked.plotDiagnostics=result.plotDiagnostics;
                    if(EditorUtility.IsPersistent(baked)){
                        EditorUtility.SetDirty(baked);AssetDatabase.SaveAssetIfDirty(baked);
                    }
                    DestroyImmediate(result.plan);
                    DestroyImmediate(result);
                    if(roadsOnly && preview) DestroyImmediate(preview);
                    roadsOnly=false;
                    notice="Building assignments and boundaries are already up to date.";
                    return true;
                }
                roadsOnly=false;
                Show(result.plan);
                baked=result;
                settings.stage=3; settings.completed=0; settings.start=-1;
                Remember();
                Recount();
                notice="Building preview ready. "+result.rejectedTemplates+" ineligible catalogue templates. "+
                    result.unfilled+" rejected frontage positions. "+result.plan.layoutNotice;
                return true;
            }
            catch(Exception ex)
            {
                notice=ex.Message;
                Debug.LogException(ex);
                if (!EditorUtility.IsPersistent(result.plan)) DestroyImmediate(result.plan);

                if (!EditorUtility.IsPersistent(result)) DestroyImmediate(result);
                return false;
            }
        }


    }
}
