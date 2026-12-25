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
                if (UrbanBuildingVisuals.ValidPrefab(t) && DesignerPlotPacker.IsSpawnable(t)) available.Add(t);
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
            if (!AssetDatabase.IsValidFolder(Output)) AssetDatabase.CreateFolder("Assets/Aftermath","TownshipData");
            string path=EditorPrefs.GetString(PrefKey,Output+"/TownshipSettings.asset");
            if(!AssetDatabase.LoadAssetAtPath<TownshipSettings>(path)) path=Output+"/TownshipSettings.asset";
            settings=AssetDatabase.LoadAssetAtPath<TownshipSettings>(path);
            if (!settings)
            {
                source=AssetDatabase.LoadAssetAtPath<UrbanWorldProfile>("Assets/Aftermath/UrbanData/UrbanWorldProfile.asset");
                if(source) Import();

                settings=CreateInstance<TownshipSettings>();
                AssetDatabase.CreateAsset(settings,AssetDatabase.GenerateUniqueAssetPath(path));
                setup.surfaces=TownshipSettings.CopyLibrary(setup.surfaces,settings);
                Remember();
                Flush();
            }
            else
            {
                setup=settings.options;
                selected=Mathf.Clamp(settings.selected,0,TownshipPlan.Total-1);
                radius=settings.radius; shade=settings.shade;
                baked=settings.bake;
                if (settings.mockup) Show(settings.mockup);
                draft=settings.rules;
                Recount();
                if (setup.weights==null) setup.weights=new List<TownshipBake.Options.Weight>();
            }
        }

        void Remember()
        {
            settings.rules=draft; settings.options=setup;
            settings.selected=selected; settings.radius=radius; settings.shade=shade;
            settings.bake=baked;
            if (plan && EditorUtility.IsPersistent(plan)) settings.mockup=plan;
            EditorUtility.SetDirty(settings);
            EditorApplication.delayCall-=Flush;
            EditorApplication.delayCall+=Flush;
        }

        void Flush()
        {
            EditorApplication.delayCall-=Flush;
            if (settings) AssetDatabase.SaveAssetIfDirty(settings);
        }

        void World()
        {
            GUILayout.Label("2 km × 2 km   /   256 chunks   /   125 m",EditorStyles.boldLabel);
            TownControls();
            setup.palette=(UrbanTilePalette)EditorGUILayout.ObjectField("Tile palette",setup.palette,typeof(UrbanTilePalette),false);
            if (GUILayout.Button("Locate Township settings")) EditorGUIUtility.PingObject(settings);
        }

        void RoadSettings()
        {
                GUILayout.Label("Asphalt and pavement widths (m)",EditorStyles.boldLabel);
                draft.arterialWidth=EditorGUILayout.Slider("A-road",draft.arterialWidth,3,10);
                draft.secondaryWidth=EditorGUILayout.Slider("Secondary",draft.secondaryWidth,3,9);
                draft.linkWidth=EditorGUILayout.Slider("B-road",draft.linkWidth,3,8);
                draft.localWidth=EditorGUILayout.Slider("Residential",draft.localWidth,2,7);
                draft.pavement=EditorGUILayout.Slider("Pavement",draft.pavement,.5f,2.5f);
                draft.rounding=EditorGUILayout.Slider("Junction rounding",draft.rounding,0,4);
            UrbanSurfaceEditor.DrawRoadSettings(setup.surfaces,ref markings);
        }

        int buildingCategory;
        void Buildings()
        {
                setup.depth=EditorGUILayout.IntSlider("Maximum depth",setup.depth,8,100);
                setup.fill=EditorGUILayout.IntSlider("Plot fill %",setup.fill,0,100);
                setup.terraceChance=EditorGUILayout.IntSlider("Terrace bias %",setup.terraceChance,0,100);
                setup.setback=EditorGUILayout.Slider("Setback (m)",setup.setback,.25f,4);
                setup.tolerance=EditorGUILayout.Slider("Bend tolerance (m)",setup.tolerance,.1f,4);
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
                    setup.lamp=(GameObject)EditorGUILayout.ObjectField("Optional prefab",setup.lamp,typeof(GameObject),false);
                    Fixtures();
                    setup.lampHeight=EditorGUILayout.Slider("Height (m)",setup.lampHeight,3,12);
                    setup.intensity=EditorGUILayout.Slider("Light intensity",setup.intensity,0,20);
                    GUILayout.Label("Lamp spacing in metres • zero disables");
                    setup.spacing.x=EditorGUILayout.Slider("A-road",setup.spacing.x,0,100);
                    setup.spacing.y=EditorGUILayout.Slider("Secondary",setup.spacing.y,0,100);
                    setup.spacing.z=EditorGUILayout.Slider("B-road",setup.spacing.z,0,100);
                    setup.spacing.w=EditorGUILayout.Slider("Residential",setup.spacing.w,0,100);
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
            var so=new SerializedObject(cfg);
            category=GUILayout.SelectionGrid(category,new[]{"Global","Dirt (Surfaces)","Large bushes","Small bushes","Long grass","Short grass","Weeds","Trees"},2);
            if(category==1){ EditorGUILayout.HelpBox("Adjust dirt in Surfaces.",MessageType.Info); return; }
            VegetationControls(cfg);
            string[] categories={"","dirtPatches","largeBushes","smallBushes","longGrass","shortGrass","weeds"};
            var field=so.GetIterator();
            bool enter=true;
            while(field.NextVisible(enter))
            {
                enter=false;
                if (field.name=="m_Script" || field.name.StartsWith("edge") || field.name=="enableTransitions" ||
                    field.name=="blendGardenEdges" || field.name=="dirtRepeat") continue;
                bool tree=field.name.StartsWith("tree") || field.name=="enableTrees";
                int index=Array.IndexOf(categories,field.name);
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

        void BakeTown()
        {
            if (!setup.surfaces) { notice="Township surface library is missing."; return; }
            if (setup.catalogue.Length==0) Discover();
            var result=CreateInstance<TownshipBake>();
            result.plan=Instantiate(plan);
            result.plan.hideFlags=HideFlags.None;
            result.plan.name="Resolved township";
            result.settings=JsonUtility.FromJson<TownshipBake.Options>(JsonUtility.ToJson(setup));
            result.settings.surfaces=Instantiate(setup.surfaces);
            result.settings.surfaces.enableRoadDecals=setup.decals;
            result.settings.surfaces.name="Township surfaces";
            try
            {
                new TownshipPlanner(result.plan.rules).Resolve(result);
                TownshipChecks.Validate(result);
                if (!AssetDatabase.IsValidFolder(Output)) AssetDatabase.CreateFolder("Assets/Aftermath","TownshipData");
                string path=AssetDatabase.GenerateUniqueAssetPath(Folder+"/Packed_"+draft.seed+".asset");
                AssetDatabase.CreateAsset(result,path);
                AssetDatabase.AddObjectToAsset(result.plan,result);
                var transient=result.settings.surfaces;
                result.settings.surfaces=TownshipSettings.CopyLibrary(transient,result);
                DestroyImmediate(transient);
                EditorUtility.SetDirty(result);
                AssetDatabase.SaveAssetIfDirty(result);
                baked=result;
                Show(result.plan);
                Remember();
                settings.stage=3; settings.completed=0; settings.start=-1;
                Recount();
                notice="Building preview ready. "+result.rejectedTemplates+" invalid or oversized templates skipped. "+
                    result.unfilled+" frontage attempts had no fit.";
            }
            catch(Exception ex)
            {
                notice=ex.Message;
                Debug.LogException(ex);
                if (!EditorUtility.IsPersistent(result.plan)) DestroyImmediate(result.plan);
                if (!EditorUtility.IsPersistent(result.settings.surfaces)) DestroyImmediate(result.settings.surfaces);
                if (!EditorUtility.IsPersistent(result)) DestroyImmediate(result);
            }
        }


    }
}
