using System;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;
using Aftermath.BuildingWorkshop.Editor;

namespace Aftermath.Prototype.Editor
{
    public sealed partial class UrbanWorldBuilder : ScriptableObject
    {
        const string Folder="Assets/Aftermath/UrbanData", ProfilePath=Folder+"/UrbanWorldProfile.asset", BuildingPath=Folder+"/PlaceholderBuilding.asset", PalettePath=Folder+"/UrbanTilePalette.asset", ScenePath="Assets/Aftermath/Scenes/AftermathUrbanDemo.unity", PresetPath="Assets/Aftermath/Resources/AftermathDefault.asset";
        UrbanWorldProfile profile;SandboxSettings preset;UnityEditor.Editor profileEditor;Vector2 scroll;bool roofs=true,plots,logical;[SerializeField] bool advancedOpen=true,diagnosticsOpen=false;[SerializeField] bool surfaceOpen=true,markingAdvanced,decorationOpen=true;[SerializeField] DefaultAsset decorationFolder;string status="Ready";
        static void Open(){WorkshopWindow.Navigate(WorkshopWindow.Page.World);}
        public static void OpenDemo(){if(EditorApplication.isPlayingOrWillChangePlaymode)return;if(AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath)==null){Open();Debug.LogWarning("Generate the baseline in World Builder first.");return;}if(EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())EditorSceneManager.OpenScene(ScenePath);}
        public static void PlayDemo(){PlayWithPreset(null);}
        public static void PlayWithPreset(SandboxSettings selected){if(EditorApplication.isPlayingOrWillChangePlaymode)return;var w=WorkshopWindow.Navigate(WorkshopWindow.Page.World).WorldPanel;if(selected!=null)w.preset=selected;var game=FindFirstObjectByType<AftermathGame>();if(game==null||game.bakedChunk==null||game.editorPreview==null){Debug.LogWarning("Open and generate the baked baseline in World Builder first.");return;}if(selected!=null){game.preset=selected;EditorSceneManager.MarkSceneDirty(game.gameObject.scene);}EditorApplication.isPlaying=true;}
        static void FolderIfNeeded(string path){if(AssetDatabase.IsValidFolder(path))return;string parent=Path.GetDirectoryName(path).Replace('\\','/');FolderIfNeeded(parent);AssetDatabase.CreateFolder(parent,Path.GetFileName(path));}
        static T Asset<T>(string path) where T:ScriptableObject{var a=AssetDatabase.LoadAssetAtPath<T>(path);if(a!=null)return a;a=CreateInstance<T>();AssetDatabase.CreateAsset(a,path);return a;}
        static UrbanTilePalette Palette(){var p=AssetDatabase.LoadAssetAtPath<UrbanTilePalette>(PalettePath);if(p!=null&&p.Complete)return p;
            if(p==null){p=CreateInstance<UrbanTilePalette>();AssetDatabase.CreateAsset(p,PalettePath);}var tiles=new TileBase[4];string[] names={"Solid","WallHorizontal","WallVertical","WallCross"};
            for(int i=0;i<4;i++){string path=Folder+"/"+names[i]+".png";if(!File.Exists(path)){var texture=new Texture2D(8,8,TextureFormat.RGBA32,false);texture.SetPixels32(UrbanTilePalette.Pixels(i));texture.Apply();File.WriteAllBytes(path,texture.EncodeToPNG());DestroyImmediate(texture);}AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);var importer=(TextureImporter)AssetImporter.GetAtPath(path);importer.textureType=TextureImporterType.Sprite;importer.spriteImportMode=SpriteImportMode.Single;importer.spritePixelsPerUnit=8;importer.filterMode=FilterMode.Point;importer.mipmapEnabled=false;importer.alphaIsTransparency=true;importer.textureCompression=TextureImporterCompression.Uncompressed;var ts=new TextureImporterSettings();importer.ReadTextureSettings(ts);ts.spriteMeshType=SpriteMeshType.FullRect;importer.SetTextureSettings(ts);importer.SaveAndReimport();var sprite=AssetDatabase.LoadAssetAtPath<Sprite>(path);if(sprite==null)throw new InvalidOperationException("Unable to import "+path);if(i==0)p.marker=sprite;string tilePath=Folder+"/"+names[i]+".asset";var tile=Asset<UnityEngine.Tilemaps.Tile>(tilePath);tile.sprite=sprite;tile.flags=TileFlags.None;EditorUtility.SetDirty(tile);tiles[i]=tile;}
            p.solid=tiles[0];p.horizontal=tiles[1];p.vertical=tiles[2];p.cross=tiles[3];var shader=UrbanTilePalette.FindShader();if(shader==null)throw new InvalidOperationException("No compatible sprite shader found");string matPath=Folder+"/UrbanUnlit.mat";var mat=AssetDatabase.LoadAssetAtPath<Material>(matPath);if(mat==null){mat=new Material(shader);AssetDatabase.CreateAsset(mat,matPath);}else{mat.shader=shader;EditorUtility.SetDirty(mat);}p.material=mat;EditorUtility.SetDirty(p);AssetDatabase.SaveAssets();return p;
        }
        static void EnsureStylisedPalette(UrbanTilePalette palette){
            if(palette==null||palette.material==null||palette.material.shader==null)return;
            var material=palette.material;
            string name=material.shader.name;
            if(name!="Sprites/Default"&&name!="Universal Render Pipeline/2D/Sprite-Unlit-Default"&&name!="Universal Render Pipeline/2D/Sprite-Lit-Default")return;
            var shader=UrbanTilePalette.FindShader();
            if(shader==null||shader.name!="Aftermath/Stylise/Sprite"||!shader.isSupported)return;
            Undo.RecordObject(material,"Upgrade ground palette to Stylise");
            material.shader=shader;
            EditorUtility.SetDirty(material);
        }
        void Ensure(){FolderIfNeeded(Folder);FolderIfNeeded("Assets/Aftermath/Resources");FolderIfNeeded("Assets/Aftermath/Scenes");var def=Asset<UrbanBuildingDefinition>(BuildingPath);var defaultProfile=AssetDatabase.LoadAssetAtPath<UrbanWorldProfile>(ProfilePath);if(defaultProfile==null){defaultProfile=CreateInstance<UrbanWorldProfile>();defaultProfile.scaleDefaultsApplied=true;defaultProfile.buildings=new[]{def};AssetDatabase.CreateAsset(defaultProfile,ProfilePath);}if(defaultProfile.palette==null||!defaultProfile.palette.Complete){defaultProfile.palette=Palette();EditorUtility.SetDirty(defaultProfile);}if(profile==null)profile=defaultProfile;EnsureStylisedPalette(profile.palette);UpgradeScale(profile);UrbanSurfaceEditor.Ensure(profile);if(preset==null)preset=Asset<SandboxSettings>(PresetPath);AssetDatabase.SaveAssets();}
        // New profiles receive Foundations defaults from their field initializers.
        // Existing profiles retain their authored values, even if the old migration flag is absent.
        static void UpgradeScale(UrbanWorldProfile p){if(p.scaleDefaultsApplied)return;Undo.RecordObject(p,"Retain existing world profile");p.scaleDefaultsApplied=true;EditorUtility.SetDirty(p);}
        void OnEnable(){try{Ensure();}catch(Exception ex){status=ex.Message;Debug.LogException(ex);}}
        void OnDisable(){if(profileEditor!=null)DestroyImmediate(profileEditor);if(buildRoutine!=null)FinishBuild("Generation interrupted. Regenerate the baseline.");}
        [SerializeField] int section;
        [SerializeField] bool buildingCatalogueOpen,roadMarkingsOpen;
        static readonly string[] Sections={"World","Roads","Zoning","Buildings","Surfaces","Vegetation","Preview","Diagnostics"};
        void Fields(params string[] names){
            var so=new SerializedObject(profile);so.Update();foreach(var name in names){var p=so.FindProperty(name);if(p!=null)EditorGUILayout.PropertyField(p,true);}so.ApplyModifiedProperties();
        }
        internal WorkshopWindow host;
        void Repaint(){if(host)host.Repaint();}
        internal void Draw(){
            EditorGUILayout.LabelField("AFTERMATH / WORLD BUILDER",EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Baseline chunk  •  "+UrbanChunk.Size+" × "+UrbanChunk.Size+" m",EditorStyles.miniLabel);
            using(new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode||buildRoutine!=null)){
                if(profile==null||preset==null){if(GUILayout.Button("Create default assets"))Ensure();return;}
                section=Mathf.Clamp(section,0,Sections.Length-1);
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.BeginVertical(GUILayout.Width(105));
                for(int i=0;i<Sections.Length;i++){if(SuiteNavigation.Button(Sections[i],section==i,GUILayout.Height(28))){section=i;scroll=Vector2.zero;}}
                EditorGUILayout.EndVertical();
                scroll=EditorGUILayout.BeginScrollView(scroll,GUILayout.ExpandHeight(true));
                EditorGUILayout.LabelField(Sections[section],EditorStyles.boldLabel);
                switch(section){
                    case 0:
                        var next=(UrbanWorldProfile)EditorGUILayout.ObjectField("World profile",profile,typeof(UrbanWorldProfile),false);
                        if(next!=null&&next!=profile){profile=next;UpgradeScale(profile);UrbanSurfaceEditor.Ensure(profile);if(profileEditor!=null)DestroyImmediate(profileEditor);profileEditor=null;}
                        var nextPreset=(SandboxSettings)EditorGUILayout.ObjectField("Sandbox preset",preset,typeof(SandboxSettings),false);if(nextPreset!=null)preset=nextPreset;
                        int seed=EditorGUILayout.DelayedIntField("Seed",preset.seed);if(seed!=preset.seed){Undo.RecordObject(preset,"Change world seed");preset.seed=seed;EditorUtility.SetDirty(preset);}
                        Fields("palette");EditorGUILayout.HelpBox("Generate once here. Play reuses the saved scene and layout. Seed/profile edits only change the next generation.",MessageType.Info);break;
                    case 1:
                        EditorGUILayout.LabelField("Network spacing",EditorStyles.boldLabel);
                        Fields("automaticRoadSpacing","horizontalRoadSpacing","verticalRoadSpacing","horizontalRoadCount","verticalRoadCount","roadSpacingVariation","edgeJitter");
                        UrbanInspectorVisuals.RoadNetwork(profile);
                        EditorGUILayout.LabelField("Local connections",EditorStyles.boldLabel);
                        Fields("culDeSacChance","rearAlleyWidth","accessStreetChance");
                        UrbanInspectorVisuals.RoadConnections(profile);
                        EditorGUILayout.LabelField("Road shape",EditorStyles.boldLabel);
                        Fields("roadBend","curveSmoothing","junctionRounding");
                        UrbanInspectorVisuals.RoadShape(profile);
                        EditorGUILayout.LabelField("Cross section",EditorStyles.boldLabel);
                        Fields("roadPavementWidth","minorRoadWidth","mainRoadWidth");
                        UrbanInspectorVisuals.RoadWidths(profile);
                        UrbanSurfaceEditor.DrawRoadSettings(profile.surfaceLibrary,ref roadMarkingsOpen);
                        EditorGUILayout.LabelField($"Through roads: {UrbanChunkGenerator.RoadCount(profile,true)} horizontal / {UrbanChunkGenerator.RoadCount(profile,false)} vertical");
                        UrbanRoadDecalEditor.Draw(profile.surfaceLibrary,ref roadDecalsOpen,ref roadDecalsFolder);break;
                    case 2:
                        Fields("enableZoning","residentialZoneWeight","commercialZoneWeight","industrialZoneWeight","greenZoneWeight");
                        UrbanInspectorVisuals.ZoneWeights(profile);
                        Fields("industrialClustering","residentialCornerShopChance","lowDensityResidentialChance");
                        UrbanInspectorVisuals.ZoneLayout(profile);break;
                    case 3:
                        Fields("maximumPlotDepth","plotFillPercent","terraceRowChance");
                        UrbanInspectorVisuals.Plots(profile);
                        EditorGUILayout.LabelField("Published templates: "+(profile.templates==null?0:profile.templates.Length));
                        EditorGUILayout.HelpBox("The published library is refreshed automatically on Generate.",MessageType.Info);
                        if(GUILayout.Button("Open Building Workshop")){WorkshopWindow.Open();GUIUtility.ExitGUI();}
                        DrawWeights();
                        buildingCatalogueOpen=EditorGUILayout.Foldout(buildingCatalogueOpen,"Published building catalogue",true,EditorStyles.foldoutHeader);
                        if(buildingCatalogueOpen){DrawBuildingCatalogue();Fields("buildings");}break;
                    case 4:UrbanSurfaceEditor.Draw(profile,ref surfaceOpen,ref markingAdvanced);break;
                    case 5:UrbanDecorationEditor.Draw(profile.surfaceLibrary,ref decorationOpen,ref decorationFolder);break;
                    case 6:
                        if(GUILayout.Button("Open lighting controls")){WorkshopWindow.Navigate(WorkshopWindow.Page.Lighting);GUIUtility.ExitGUI();}
                        roofs=EditorGUILayout.Toggle("Preview roofs",roofs);plots=EditorGUILayout.Toggle("Plot boundaries",plots);logical=EditorGUILayout.Toggle("Logical navigation overlay",logical);
                        EditorGUILayout.HelpBox("Preview settings apply on Generate. Play shows full buildings and roofs.",MessageType.Info);break;
                    case 7:DrawDiagnostics();break;
                }
                EditorGUILayout.EndScrollView();EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.Space();
            EditorGUILayout.LabelField(status,EditorStyles.wordWrappedMiniLabel);
            var bar=GUILayoutUtility.GetRect(20,20,GUILayout.ExpandWidth(true));EditorGUI.ProgressBar(bar,progress,progressLabel);
            using(new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode||buildRoutine!=null||profile==null||preset==null)){
                var color=GUI.backgroundColor;GUI.backgroundColor=new Color(.40f,.85f,.43f);
                if(GUILayout.Button("GENERATE",GUILayout.Height(38)))Build(false);GUI.backgroundColor=color;
            }
        }
        void DrawBuildingCatalogue(){
            if(profile.templates==null)return;
            int columns=Mathf.Max(1,Mathf.FloorToInt((host.position.width-140)/100));
            for(int i=0;i<profile.templates.Length;){
                EditorGUILayout.BeginHorizontal();
                for(int j=0;j<columns&&i<profile.templates.Length;j++,i++){
                    var t=profile.templates[i];if(t==null)continue;
                    EditorGUILayout.BeginVertical(GUILayout.Width(92));
                    var image=t.visualPrefab==null?null:AssetPreview.GetAssetPreview(t.visualPrefab);if(image==null&&t.visualPrefab!=null)Repaint();
                    if(GUILayout.Button(image==null?new GUIContent(t.displayName):new GUIContent(image,t.displayName),GUILayout.Width(88),GUILayout.Height(64)))Selection.activeObject=t;
                    GUILayout.Label(t.displayName,EditorStyles.wordWrappedMiniLabel,GUILayout.Width(88));EditorGUILayout.EndVertical();
                }
                GUILayout.FlexibleSpace();EditorGUILayout.EndHorizontal();
            }
        }
        void DrawDiagnostics(){
            profileGeneration=EditorGUILayout.Toggle("Profile generation",profileGeneration);
            using(new EditorGUI.DisabledScope(!File.Exists(UrbanGenerationProfile.ReportPath))){
                EditorGUILayout.BeginHorizontal();
                if(GUILayout.Button("Copy last generation report"))EditorGUIUtility.systemCopyBuffer=File.ReadAllText(UrbanGenerationProfile.ReportPath);
                if(GUILayout.Button("Show report file"))EditorUtility.RevealInFinder(UrbanGenerationProfile.ReportPath);
                EditorGUILayout.EndHorizontal();
            }
            if(GUILayout.Button("Run building pipeline checks"))WorkshopPipelineTests.Run(profile,preset);
            if(GUILayout.Button("Run zoning checks"))UrbanZonePreview.RunChecks(profile,preset.seed);
            if(GUILayout.Button("Run Workshop geometry checks"))WorkshopTests.Run();
            if(GUILayout.Button("Run generator tests"))UrbanGeneratorTests.Run(profile);
            if(GUILayout.Button("Run surface / marking tests"))UrbanSurfaceTests.Run();
            if(GUILayout.Button("Run decoration tests"))UrbanDecorationTests.Run();
            if(GUILayout.Button("Run distance / optimization tests"))UrbanDistanceTests.Run();
            if(GUILayout.Button("Validate baked baseline")){
                try{var game=FindFirstObjectByType<AftermathGame>();if(game==null||game.bakedChunk==null||game.editorPreview==null)throw new InvalidOperationException("No baked baseline.");var chunk=game.bakedChunk.Restore();status="Baked baseline verified: "+chunk.plots.Count+" plots, hash "+chunk.LayoutHash();}
                catch(Exception ex){status=ex.Message;}
            }
        }
        [SerializeField] bool roadDecalsOpen=true;
        [SerializeField] DefaultAsset roadDecalsFolder;
        void RefreshLibrary(bool createStarters){
            try{
                if(createStarters){Aftermath.Buildings.Editor.StarterBuildings.Create();WorkshopStarterLibrary.Create();}
                SyncLibrary();UrbanSurfaceEditor.MapStarterPieces(profile.surfaceLibrary);AssetDatabase.SaveAssets();
                status="3D library ready: "+profile.templates.Length+" spawnable templates.";
            }catch(Exception ex){status=ex.Message;Debug.LogWarning("Aftermath: "+status);}
        }
        void SyncLibrary(){
            if(profile==null)return;
            var next=WorkshopWorldLibrary.Refresh();
            if(next.Length==0)throw new InvalidOperationException("No spawnable 3D Workshop templates. Create / link 3D starter library or bake and publish a reachable Workshop design.");
            bool changed=profile.templates==null||profile.templates.Length!=next.Length;
            if(!changed)for(int k=0;k<next.Length;k++)if(profile.templates[k]!=next[k]){changed=true;break;}
            if(changed){
                Undo.RecordObject(profile,"Refresh Workshop building library");profile.templates=next;
                if(profileEditor!=null){DestroyImmediate(profileEditor);profileEditor=null;}EditorUtility.SetDirty(profile);AssetDatabase.SaveAssets();
            }
        }
        void ValidateLibrary(){
            int count=0;if(profile.templates!=null)foreach(var t in profile.templates){
                if(t==null||t.placementWeight<=0)continue;
                if(Aftermath.Buildings.Editor.StarterBuildings.Retired(t))throw new InvalidOperationException("Retired starter template: "+t.name+". Create / link 3D starter library and refresh the template list.");
                if(!UrbanBuildingVisuals.ValidPrefab(t)||!DesignerPlotPacker.IsSpawnable(t))throw new InvalidOperationException("Invalid 3D template: "+t.name+". Refresh the Workshop library or remove this template.");
                count++;
            }
            if(count==0)throw new InvalidOperationException("No enabled 3D building templates. Refresh the Workshop library.");
        }
        [SerializeField] bool profileGeneration=true;
        IEnumerator buildRoutine;
        UrbanGenerationProfile timing;
        float progress;
        string progressLabel="Ready";
        bool buildSucceeded,requestedPlay;
        void Stage(float value,string label){progress=value;progressLabel=label;Repaint();}
        void Build(bool play){
            if(EditorApplication.isPlayingOrWillChangePlaymode||buildRoutine!=null)return;
            requestedPlay=play;buildSucceeded=false;status="Preparing baseline...";
            buildRoutine=BuildStages();Stage(0,"Preparing");EditorApplication.update+=AdvanceBuild;
        }
        void AdvanceBuild(){
            if(buildRoutine==null)return;
            if(EditorApplication.isPlayingOrWillChangePlaymode){FinishBuild("Generation interrupted by Play.");return;}
            try{if(!buildRoutine.MoveNext())FinishBuild(buildSucceeded?null:"Generation cancelled.");}
            catch(Exception ex){Debug.LogException(ex);FinishBuild("Generation failed: "+ex.Message);}
        }
        void FinishBuild(string error){
            EditorApplication.update-=AdvanceBuild;
            var routine=buildRoutine;buildRoutine=null;(routine as IDisposable)?.Dispose();
            if(error!=null){status=error;Stage(0,"Stopped");}
            else Stage(1,"Baseline baked");
            timing?.Complete(status);timing?.Dispose();timing=null;
            if(error==null&&requestedPlay)EditorApplication.isPlaying=true;
            Repaint();
        }
        IEnumerator BuildStages(){
            if(profileGeneration)timing=new UrbanGenerationProfile($"Seed: {preset.seed} | Chunk: {UrbanChunk.Size} x {UrbanChunk.Size} | Unity: {Application.unityVersion}");
            Stage(.03f,"Refresh building library");yield return null;
            using(UrbanGenerationProfile.Measure("Asset preparation and library refresh")){Ensure();SyncLibrary();ValidateLibrary();UrbanSurfaceEditor.MapStarterPieces(profile.surfaceLibrary);if(profile.palette==null||!profile.palette.Complete){profile.palette=Palette();EditorUtility.SetDirty(profile);}}
            Stage(.12f,"Prepare scene");yield return null;
            var scene=SceneManager.GetActiveScene();
            if(scene.path!=ScenePath||SceneManager.sceneCount!=1){
                if(!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())yield break;
                scene=AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath)!=null?EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Single):EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            }
            Stage(.22f,"Generate town layout");yield return null;
            Town town;using(UrbanGenerationProfile.Measure("Town data generation"))town=Town.Generate(preset,preset.seed,profile);
            var game=FindFirstObjectByType<AftermathGame>();if(game==null)game=new GameObject("Aftermath Game").AddComponent<AftermathGame>();
            var cameraRig=AftermathCamera.Resolve(game.gameObject,game.gameplayCamera,out bool newCameraRig);var camera=cameraRig.ViewCamera;
            var previous=game.editorPreview;var previousBake=game.bakedChunk;string previousPreview=UrbanSurfaceEditor.PreviousPreviewPath(previous);
            var preview=new GameObject("Baked baseline chunk");var resources=new List<UnityEngine.Object>();string previewAsset=null;
            UrbanBakedChunk baked=null;string bakedPath=null;bool installed=false;UrbanTileView newView=null;
            try{
                Stage(.48f,"Build roads, buildings, roofs and vegetation");yield return null;
                using(UrbanGenerationProfile.Measure("Preview visual construction"))newView=new UrbanTileView(town,preview.transform,profile.palette,roofs,plots,profile.surfaceLibrary,resources,cameraRig.Yaw,cameraRig.pitch,logical);
                Stage(.77f,"Persist visual resources and logical layout");yield return null;
                using(UrbanGenerationProfile.Measure("Persist generated preview resources"))previewAsset=UrbanSurfaceEditor.SavePreviewResources(resources);
                baked=UrbanBakedChunk.Capture(town.Geometry,profile);baked.Restore();
                bakedPath=AssetDatabase.GenerateUniqueAssetPath(Folder+"/BakedBaseline.asset");AssetDatabase.CreateAsset(baked,bakedPath);AssetDatabase.SaveAssets();
                Stage(.91f,"Save baked scene");yield return null;
                game.preset=preset;game.urbanProfile=profile;game.gameplayCamera=camera;game.editorPreview=preview;game.bakedChunk=baked;EditorUtility.SetDirty(game);
                var lighting=Aftermath.Stylise.IlluminationPreview.Connect(game);
                lighting.RefreshField();
                if(lighting.isActiveAndEnabled) lighting.Apply();
                if(previous!=null)previous.SetActive(false);
                cameraRig.ConfigurePreview(new Vector2(Town.Width*.5f,Town.Height*.5f),Town.Height*.55f,newCameraRig);EditorUtility.SetDirty(cameraRig);EditorUtility.SetDirty(camera);
                EditorSceneManager.MarkSceneDirty(scene);if(!EditorSceneManager.SaveScene(scene,ScenePath))throw new IOException("Unable to save baked baseline scene");
                installed=true;
                if(previous!=null)DestroyImmediate(previous);
                EditorSceneManager.MarkSceneDirty(scene);if(!EditorSceneManager.SaveScene(scene,ScenePath))throw new IOException("Unable to save cleaned baseline scene");
                AssetDatabase.SaveAssets();UrbanSurfaceEditor.RemoveOldPreview(previousPreview,previewAsset);
                // Leave previous layout assets on disk: they may be referenced by another scene.
                status=$"Seed {town.seed}: {town.buildings.Count} buildings ({newView.ModelCount} 3D), {town.Geometry.roads.Count} road routes, {newView.Markings.junctions} junctions, {newView.Decorations.plants} plants. Layout hash {baked.layoutHash}.";
                if(town.Geometry.blockIds!=null)status+="\n"+UrbanZoning.Summary(town.Geometry);
                var sv=SceneView.lastActiveSceneView;if(sv!=null){sv.in2DMode=false;sv.orthographic=true;sv.rotation=camera.transform.rotation;sv.pivot=WorldPlane.ToWorld(cameraRig.previewTarget);sv.size=Town.Height*.75f;sv.Repaint();}
                Selection.activeGameObject=game.gameObject;buildSucceeded=true;Debug.Log("Aftermath baked baseline: "+status);
            }finally{
                if(!installed){
                    game.editorPreview=previous;game.bakedChunk=previousBake;if(previous!=null)previous.SetActive(true);
                    if(preview!=null)DestroyImmediate(preview);
                    foreach(var resource in resources)if(resource!=null&&!EditorUtility.IsPersistent(resource))DestroyImmediate(resource);
                    if(!string.IsNullOrEmpty(previewAsset))AssetDatabase.DeleteAsset(previewAsset);
                    if(!string.IsNullOrEmpty(bakedPath))AssetDatabase.DeleteAsset(bakedPath);else if(baked!=null)DestroyImmediate(baked);
                }
            }
        }
        public static void Tests(){UrbanGeneratorTests.Run();}
    }
    static class UrbanGeneratorTests
    {
        static void Check(bool ok,string reason){if(!ok)throw new InvalidOperationException(reason);}
        static bool EdgeRoad(UrbanChunk c,int x,int y)=>c.IsRoad(new Vector2Int(x,y));
        public static void Run(UrbanWorldProfile selected=null){
            var preset=ScriptableObject.CreateInstance<SandboxSettings>();var profile=selected==null?ScriptableObject.CreateInstance<UrbanWorldProfile>():UnityEngine.Object.Instantiate(selected);
            var def=UrbanBuildingDefinition.Default();if(profile.templates==null||profile.templates.Length==0)profile.buildings=new[]{def};
            try{
                const int n=UrbanChunk.Size;Check(n==250&&Town.Width==250&&Town.Height==250,"Wrong world size");Check(Town.RegionAt(249,249)==Town.RegionCols*Town.RegionRows-1,"Far region index");
                // Use default density for geometry tests; keep the selected building library.
                profile.automaticRoadSpacing=true;profile.horizontalRoadSpacing=42;profile.verticalRoadSpacing=65;profile.roadSpacingVariation=15;profile.edgeJitter=4;profile.roadBend=4;profile.plotFillPercent=100;profile.maximumPlotDepth=40;profile.minorRoadWidth=5;profile.mainRoadWidth=7;profile.roadPavementWidth=1.5f;
                int total=0;var watch=System.Diagnostics.Stopwatch.StartNew();
                for(int seed=0;seed<3;seed++){
                    var t=Town.Generate(preset,seed,profile);var g=t.Geometry;Check(g.navigation.Length==62500,"Wrong grid array size");Check(t.regions.Count==Town.RegionCols*Town.RegionRows,"Region count");Check(t.buildings.Count>0,"No buildings");total+=t.buildings.Count;
                    Check(g.roads.Count>=UrbanChunkGenerator.RoadCount(profile,true)+UrbanChunkGenerator.RoadCount(profile,false),"Missing through roads");
                    // Flood fill once; all building interiors must be reachable from colony.
                    var queue=new Queue<Vector2Int>();var seen=new bool[UrbanChunk.Count];var origin=t.Colony.Interior;queue.Enqueue(origin);seen[UrbanChunk.I(origin)]=true;var dirs=new[]{Vector2Int.up,Vector2Int.down,Vector2Int.left,Vector2Int.right};
                    while(queue.Count>0){var q=queue.Dequeue();foreach(var d in dirs){var next=q+d;if(!t.Walk(next.x,next.y))continue;int i=UrbanChunk.I(next);if(seen[i])continue;seen[i]=true;queue.Enqueue(next);}}
                    var nav=new Navigation(t);var path=new List<Vector2>();int checkedPaths=0;
                    foreach(var p in g.plots){if(checkedPaths++<8)Check(nav.Find(Town.Center(t.Colony.Interior),p.interior,path),"A* failed on reachable plot");Check(g.IsRoad(p.roadAccess),"Missing road access");Check(t.Walk(p.exit.x,p.exit.y),"Door exit not walkable");Check(seen[UrbanChunk.I(p.interior)],"Unreachable interior "+p.id);for(int v=0;v<p.depth;v++)for(int u=0;u<p.width;u++){int i=UrbanChunk.I(p.At(u,v));Check(g.plotIds[i]==p.id,"Overlapping plot");Check(!g.roadOverlap[i]||(!g.floor[i]&&g.wall[i]==UrbanWall.None&&g.propPieces[i]==null),"Road covers structure");}}
                    if(seed==0){var repeat=Town.Generate(preset,seed,profile);Check(t.LayoutHash==repeat.LayoutHash,"Nondeterministic seed");var east=UrbanChunkGenerator.Generate(seed,Vector2Int.right,profile);var north=UrbanChunkGenerator.Generate(seed,Vector2Int.up,profile);for(int k=0;k<n;k++){Check(EdgeRoad(g,n-1,k)==EdgeRoad(east,0,k),"East seam mismatch");Check(EdgeRoad(g,k,n-1)==EdgeRoad(north,k,0),"North seam mismatch");}}
                }
                profile.automaticRoadSpacing=false;profile.horizontalRoadCount=3;profile.verticalRoadCount=2;profile.accessStreetChance=0;var manual=UrbanChunkGenerator.Generate(42,Vector2Int.zero,profile);Check(manual.roads.Count==5,"Manual count not respected");
                profile.allowAdditionalChunkData=false;var source=new UrbanChunkSource(1,profile);Check(!source.TryGenerate(Vector2Int.right,out _),"Neighbour generation should be off");profile.allowAdditionalChunkData=true;Check(source.TryGenerate(Vector2Int.right,out var extra)&&extra.coordinate==Vector2Int.right,"Neighbour data provider failed");
                string msg=$"250m grid, {total} plots across 3 seeds, deterministic layout, full edge seams, manual counts, region bounds, plot clearance, reachability and chunk gate passed. Generator test elapsed: {watch.Elapsed.TotalSeconds:F1}s (includes repeated layouts, excludes meshes).";Debug.Log(msg);EditorUtility.DisplayDialog("Urban Generator Tests",msg,"OK");
            }catch(Exception ex){Debug.LogException(ex);EditorUtility.DisplayDialog("Urban Generator Tests",ex.Message,"OK");}finally{UnityEngine.Object.DestroyImmediate(def);UnityEngine.Object.DestroyImmediate(profile);UnityEngine.Object.DestroyImmediate(preset);}
        }
    }
}
