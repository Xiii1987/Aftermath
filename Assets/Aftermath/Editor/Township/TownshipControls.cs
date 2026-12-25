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
            if (settings) return;
            if (!AssetDatabase.IsValidFolder(Output)) AssetDatabase.CreateFolder("Assets/Aftermath","TownshipData");
            string path=Output+"/TownshipSettings.asset";
            settings=AssetDatabase.LoadAssetAtPath<TownshipSettings>(path);
            if (!settings)
            {
                source=AssetDatabase.LoadAssetAtPath<UrbanWorldProfile>("Assets/Aftermath/UrbanData/UrbanWorldProfile.asset");
                if(source) Import();
                if(setup.catalogue==null || setup.catalogue.Length==0) Discover();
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
            if (settings) AssetDatabase.SaveAssetIfDirty(settings);
        }

        void World()
        {
            GUILayout.Label("2 km × 2 km   /   256 chunks   /   125 m",EditorStyles.boldLabel);
            draft.seed=EditorGUILayout.IntField("Seed",draft.seed);
            draft.density=EditorGUILayout.Slider("Density",draft.density,0,1);
            draft.falloff=EditorGUILayout.Slider("Edge falloff",draft.falloff,0,1.5f);
            EditorGUILayout.HelpBox("Township saves these settings automatically. Generate a layout in Mockups, then choose a starting area.",MessageType.Info);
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
                if (GUILayout.Button("Find published Workshop templates")) Discover();
                buildingCategory=GUILayout.Toolbar(buildingCategory,new[]{"Housing","Shops","Industry"});
                GUILayout.Label("Township spawn weights",EditorStyles.boldLabel);
                foreach(var t in setup.catalogue)
                {
                    if (!t) continue;
                    int group=t.category==BuildingCategory.Shop?1:t.category==BuildingCategory.Industrial?2:0;
                    if(group!=buildingCategory) continue;
                    int before=setup.WeightOf(t);
                    int next=Mathf.Clamp(EditorGUILayout.IntField(string.IsNullOrEmpty(t.displayName)?t.name:t.displayName,before),0,100000);
                    if(next==before) continue;
                    setup.weights.RemoveAll(w=>w.template==t);
                    if(next!=t.placementWeight) setup.weights.Add(new TownshipBake.Options.Weight{template=t,amount=next});
                }
                if(GUILayout.Button("Reset to Workshop weights")) { setup.weights.Clear(); Remember(); }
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
                detail.ApplyModifiedProperties();
            }
            var so=new SerializedObject(lib);
            foreach(var key in new[]{"kerbTop","kerbFace","kerbRepeatLength","kerbFaceWidth","kerbWidth","plotMappings"})
                EditorGUILayout.PropertyField(so.FindProperty(key),true);
            so.ApplyModifiedProperties();
        }

        void Vegetation()
        {
            setup.vegetation=GUILayout.Toggle(setup.vegetation,"Vegetation and dirt");
            setup.trees=GUILayout.Toggle(setup.trees,"Trees");
            var cfg=setup.surfaces.decorations;
            var so=new SerializedObject(cfg);
            category=GUILayout.SelectionGrid(category,new[]{"Global","Dirt","Large bushes","Small bushes","Long grass","Short grass","Weeds","Trees"},2);
            string[] categories={"","dirtPatches","largeBushes","smallBushes","longGrass","shortGrass","weeds"};
            var field=so.GetIterator();
            bool enter=true;
            while(field.NextVisible(enter))
            {
                enter=false;
                if (field.name=="m_Script") continue;
                bool tree=field.name.StartsWith("tree") || field.name=="enableTrees";
                int index=Array.IndexOf(categories,field.name);
                if (category!=(tree?7:Mathf.Max(0,index))) continue;
                EditorGUILayout.PropertyField(field,true);
            }
            so.ApplyModifiedProperties();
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
                string path=AssetDatabase.GenerateUniqueAssetPath(Output+"/Township_"+draft.seed+".asset");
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
                notice="Baked 256 chunks. "+result.rejectedTemplates+" invalid or oversized templates skipped. "+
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


        void Generate()
        {
            var next=CreateInstance<TownshipPlan>();
            next.hideFlags=HideFlags.HideAndDontSave;
            next.rules=draft;
            new TownshipPlanner(draft).Build(next);
            baked=null;
            Show(next);
            notice="Layout generated. Save a mockup or bake to pack actual buildings.";
            Remember();
            GUIUtility.ExitGUI();
        }

        bool Ready=>plan && plan.routes!=null && plan.routes.Length>0 && JsonUtility.ToJson(draft)==JsonUtility.ToJson(plan.rules);

        void Mockups()
        {
            if (GUILayout.Button("Generate mockup",GUILayout.Height(32))) Generate();
            var chosen=(TownshipBake)EditorGUILayout.ObjectField("Load bake",baked,typeof(TownshipBake),false);
            if (chosen && chosen!=baked && chosen.plan)
            {
                Show(chosen.plan);
                baked=plan==chosen.plan && chosen.slices.Length==TownshipPlan.Total?chosen:null;
                notice=baked?"Saved bake loaded. Re-bake to apply the current construction settings.":"Legacy layout opened. Bake again for 125 m chunks.";
                Remember();
                GUIUtility.ExitGUI();
            }
                var saved = (TownshipPlan)EditorGUILayout.ObjectField("Load plan",
                    plan && EditorUtility.IsPersistent(plan) ? plan : null,typeof(TownshipPlan),false);
                if (saved && saved != plan) { baked=null; Show(saved); Remember(); GUIUtility.ExitGUI(); }
                if (!plan) return;
                if (JsonUtility.ToJson(draft)!=JsonUtility.ToJson(plan.rules))
                    EditorGUILayout.HelpBox("Settings changed. Generate to apply. Save uses the displayed plan.",MessageType.Info);
                if (GUILayout.Button("Save displayed plan as new asset"))
                {
                    string path = EditorUtility.SaveFilePanelInProject("Save township","Township_"+plan.rules.seed,"asset","Choose a location");
                    if (!string.IsNullOrEmpty(path))
                    {
                        var copy = Instantiate(plan);
                        copy.hideFlags = HideFlags.None;
                        AssetDatabase.CreateAsset(copy,AssetDatabase.GenerateUniqueAssetPath(path));
                        AssetDatabase.SaveAssetIfDirty(copy);
                        baked=null; Show(copy); Remember();
                        GUIUtility.ExitGUI();
                    }
                }

            using(new EditorGUI.DisabledScope(!Ready))
                if(GUILayout.Button("Bake & choose starting area",GUILayout.Height(32)))
                {
                    BakeTown();
                    if (baked && plan==baked.plan) Switch(9);
                    GUIUtility.ExitGUI();
                }
        }

        void StartArea()
        {
            if(!plan)
            {
                EditorGUILayout.HelpBox("Generate or load a mockup first.",MessageType.Info);
                if(GUILayout.Button("Open Mockups")) Switch(8);
                return;
            }
            GUILayout.Label("Click the map to choose a centre.",EditorStyles.wordWrappedLabel);
            int x=EditorGUILayout.IntSlider("Column",selected%TownshipPlan.Across+1,1,TownshipPlan.Across)-1;
            int y=EditorGUILayout.IntSlider("Row",selected/TownshipPlan.Across+1,1,TownshipPlan.Across)-1;
            selected=y*TownshipPlan.Across+x;
            radius=EditorGUILayout.IntSlider("Radius in chunks",radius,0,4);
            shade=EditorGUILayout.Slider("Outside shading",shade,0,1);
            var area=TownshipPlan.Window(selected,radius);
            int count=area.width*area.height;
            GUILayout.Label($"{area.width} × {area.height}   /   {count} chunks",EditorStyles.boldLabel);
            GUILayout.Label($"{area.width*TownshipPlan.ChunkSize} × {area.height*TownshipPlan.ChunkSize} metres");
            if (baked && baked.plan==plan)
            {
                var rows=new HashSet<int>();
                int buildings=0,trees=0,lamps=0;
                foreach(var cell in area.allPositionsWithin)
                {
                    var slice=baked.slices[cell.x+cell.y*TownshipPlan.Across];
                    foreach(int id in slice.rows) if(rows.Add(id)) buildings+=baked.rows[id].count;
                    trees+=slice.trees.Count; lamps+=slice.lamps.Count;
                }
                GUILayout.Label($"{buildings:N0} buildings  •  {trees:N0} trees  •  {lamps:N0} lamps");
            }
            if (count>25) EditorGUILayout.HelpBox("Large preview. Try radius 1 or 2 first if memory is tight.",MessageType.Warning);
            EditorGUILayout.HelpBox("Generation opens a standalone inspection scene. Save any preview you want to keep before replacing it.",MessageType.None);
            using(new EditorGUI.DisabledScope(!Ready))
            {
                if (baked && plan==baked.plan && GUILayout.Button("Generate starting area",GUILayout.Height(34)))
                {
                    Remember();
                    TownshipOutput.Begin(baked,selected,radius,shade);
                    GUIUtility.ExitGUI();
                }
                if(GUILayout.Button("Bake current settings & generate",GUILayout.Height(28)))
                {
                    var previous=baked;
                    BakeTown();
                    if(baked && baked!=previous) TownshipOutput.Begin(baked,selected,radius,shade);
                    GUIUtility.ExitGUI();
                }
            }
            if (!Ready) EditorGUILayout.HelpBox("Regenerate the mockup to apply your layout changes.",MessageType.Info);
            if (TownshipOutput.CanSave && GUILayout.Button("Save 3D snapshot")) TownshipOutput.Save();
            if (GUILayout.Button("Clear generated area")) TownshipOutput.Clear();
            if (!string.IsNullOrEmpty(TownshipOutput.Status)) EditorGUILayout.HelpBox(TownshipOutput.Status,MessageType.Info);
        }
    }
}
