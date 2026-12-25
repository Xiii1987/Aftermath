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
        [SerializeField] int buildTab;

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

        void ConstructionSettings()
        {
            buildTab=GUILayout.Toolbar(buildTab,new[]{"Baseline","Plots","Details"});
            if (buildTab==0)
            {
                if (!source) source=AssetDatabase.LoadAssetAtPath<UrbanWorldProfile>("Assets/Aftermath/UrbanData/UrbanWorldProfile.asset");
                source=(UrbanWorldProfile)EditorGUILayout.ObjectField("Read-only profile",source,typeof(UrbanWorldProfile),false);
                using(new EditorGUI.DisabledScope(!source))
                    if (GUILayout.Button("Import World Builder settings")) Import();
                setup.surfaces=(UrbanSurfaceLibrary)EditorGUILayout.ObjectField("Surface library",setup.surfaces,typeof(UrbanSurfaceLibrary),false);
                GUILayout.Label("Asphalt and pavement widths (m)",EditorStyles.boldLabel);
                draft.arterialWidth=EditorGUILayout.Slider("A-road",draft.arterialWidth,3,10);
                draft.secondaryWidth=EditorGUILayout.Slider("Secondary",draft.secondaryWidth,3,9);
                draft.linkWidth=EditorGUILayout.Slider("B-road",draft.linkWidth,3,8);
                draft.localWidth=EditorGUILayout.Slider("Residential",draft.localWidth,2,7);
                draft.pavement=EditorGUILayout.Slider("Pavement",draft.pavement,.5f,2.5f);
                draft.rounding=EditorGUILayout.Slider("Junction rounding",draft.rounding,0,4);
            }
            else if (buildTab==1)
            {
                setup.depth=EditorGUILayout.IntSlider("Maximum depth",setup.depth,8,100);
                setup.fill=EditorGUILayout.IntSlider("Plot fill %",setup.fill,0,100);
                setup.terraceChance=EditorGUILayout.IntSlider("Terrace bias %",setup.terraceChance,0,100);
                setup.setback=EditorGUILayout.Slider("Setback (m)",setup.setback,.25f,4);
                setup.tolerance=EditorGUILayout.Slider("Bend tolerance (m)",setup.tolerance,.1f,4);
                if (GUILayout.Button("Find published Workshop templates")) Discover();
                showTemplates=EditorGUILayout.Foldout(showTemplates,$"Catalogue ({setup.catalogue.Length})",true);
                if (showTemplates)
                {
                    var so=new SerializedObject(this);
                    EditorGUILayout.PropertyField(so.FindProperty("setup.catalogue"),true);
                    so.ApplyModifiedProperties();
                }
            }
            else
            {
                setup.decals=GUILayout.Toggle(setup.decals,"Road decals");
                setup.vegetation=GUILayout.Toggle(setup.vegetation,"Vegetation and dirt");
                setup.trees=GUILayout.Toggle(setup.trees,"Trees");
                setup.lights=GUILayout.Toggle(setup.lights,"Streetlights");
                if (setup.lights)
                {
                    setup.lamp=(GameObject)EditorGUILayout.ObjectField("Optional prefab",setup.lamp,typeof(GameObject),false);
                    setup.lampHeight=EditorGUILayout.Slider("Height (m)",setup.lampHeight,3,12);
                    setup.intensity=EditorGUILayout.Slider("Light intensity",setup.intensity,0,20);
                    GUILayout.Label("Lamp spacing in metres • zero disables");
                    setup.spacing.x=EditorGUILayout.Slider("A-road",setup.spacing.x,0,100);
                    setup.spacing.y=EditorGUILayout.Slider("Secondary",setup.spacing.y,0,100);
                    setup.spacing.z=EditorGUILayout.Slider("B-road",setup.spacing.z,0,100);
                    setup.spacing.w=EditorGUILayout.Slider("Residential",setup.spacing.w,0,100);
                }
            }
        }

        void BakeTown()
        {
            if (!setup.surfaces) { notice="Assign a surface library under Build / Baseline."; return; }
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
                string path=AssetDatabase.GenerateUniqueAssetPath(Output+"/Township_"+draft.seed+".asset");
                AssetDatabase.CreateAsset(result,path);
                AssetDatabase.AddObjectToAsset(result.plan,result);
                AssetDatabase.AddObjectToAsset(result.settings.surfaces,result);
                EditorUtility.SetDirty(result);
                AssetDatabase.SaveAssetIfDirty(result);
                baked=result;
                Show(result.plan);
                notice="Baked 64 slices. "+result.rejectedTemplates+" invalid or oversized templates skipped. "+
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

        void OutputControls()
        {
            bool busy=TownshipOutput.Busy;
            using(new EditorGUI.DisabledScope(busy || EditorApplication.isPlayingOrWillChangePlaymode))
            {
                var chosen=(TownshipBake)EditorGUILayout.ObjectField("Load bake",baked,typeof(TownshipBake),false);
                if (chosen && chosen!=baked && chosen.plan)
                {
                    baked=chosen;
                    Show(baked.plan);
                    setup=JsonUtility.FromJson<TownshipBake.Options>(JsonUtility.ToJson(baked.settings));
                    notice="Loaded saved bake.";
                    GUIUtility.ExitGUI();
                }
                bool ready=plan && plan.routes!=null && plan.routes.Length>0 && JsonUtility.ToJson(plan.rules)==JsonUtility.ToJson(draft);
                using(new EditorGUI.DisabledScope(!ready))
                    if (GUILayout.Button("Bake Township",GUILayout.Height(26))) { BakeTown(); GUIUtility.ExitGUI(); }
                if (!ready) GUILayout.Label("Generate a mockup before baking.",EditorStyles.miniLabel);
                bool current=baked && plan==baked.plan;
                if (current) EditorGUILayout.HelpBox($"Saved bake • {baked.rows.Length} rows • {baked.lampCount} lamps. Generation always uses the saved settings. Re-bake after edits.",MessageType.None);
                using(new EditorGUI.DisabledScope(!current))
                {
                    if (GUILayout.Button("Generate Selected")) TownshipOutput.Begin(baked,selected,0);
                    if (GUILayout.Button("Generate Surrounding")) TownshipOutput.Begin(baked,selected,1);
                    if (GUILayout.Button("Generate All")) TownshipOutput.Begin(baked,selected,8);
                }
                if (TownshipOutput.CanSave && GUILayout.Button("Save 3D snapshot")) TownshipOutput.Save();
                if (GUILayout.Button("Clear Generated")) TownshipOutput.Clear();
            }
            if (busy && GUILayout.Button("Cancel construction")) TownshipOutput.Cancel();
            if (!string.IsNullOrEmpty(notice)) EditorGUILayout.HelpBox(notice,MessageType.Info);
            if (!string.IsNullOrEmpty(TownshipOutput.Status)) EditorGUILayout.HelpBox(TownshipOutput.Status,MessageType.Info);
        }
    }
}
