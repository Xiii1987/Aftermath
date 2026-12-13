using System;
using System.IO;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;
using Aftermath.BuildingWorkshop.Editor;

namespace Aftermath.Prototype.Editor
{
    public sealed class UrbanWorldBuilder : EditorWindow
    {
        const string Folder="Assets/Aftermath/UrbanData", ProfilePath=Folder+"/UrbanWorldProfile.asset", BuildingPath=Folder+"/PlaceholderBuilding.asset", PalettePath=Folder+"/UrbanTilePalette.asset", ScenePath="Assets/Aftermath/Scenes/AftermathUrbanDemo.unity", PresetPath="Assets/Aftermath/Resources/AftermathDefault.asset";
        UrbanWorldProfile profile;SandboxSettings preset;UnityEditor.Editor profileEditor;Vector2 scroll;bool roofs,plots,logical;[SerializeField] bool advancedOpen=true,diagnosticsOpen=false;[SerializeField] bool surfaceOpen=true,markingAdvanced,decorationOpen=true;[SerializeField] DefaultAsset decorationFolder;string status="Ready";
        [MenuItem("Aftermath/World Builder",false,4)] static void Open(){var w=GetWindow<UrbanWorldBuilder>("World Builder");w.minSize=new Vector2(360,440);}
        public static void OpenDemo(){if(EditorApplication.isPlayingOrWillChangePlaymode)return;if(AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath)==null){var w=GetWindow<UrbanWorldBuilder>("World Builder");w.Build(false);return;}if(EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())EditorSceneManager.OpenScene(ScenePath);}
        public static void PlayDemo(){PlayWithPreset(null);}
        public static void PlayWithPreset(SandboxSettings selected){if(EditorApplication.isPlayingOrWillChangePlaymode)return;var w=GetWindow<UrbanWorldBuilder>("World Builder");if(selected!=null)w.preset=selected;w.Build(true);}
        static void FolderIfNeeded(string path){if(AssetDatabase.IsValidFolder(path))return;string parent=Path.GetDirectoryName(path).Replace('\\','/');FolderIfNeeded(parent);AssetDatabase.CreateFolder(parent,Path.GetFileName(path));}
        static T Asset<T>(string path) where T:ScriptableObject{var a=AssetDatabase.LoadAssetAtPath<T>(path);if(a!=null)return a;a=CreateInstance<T>();AssetDatabase.CreateAsset(a,path);return a;}
        static UrbanTilePalette Palette(){var p=AssetDatabase.LoadAssetAtPath<UrbanTilePalette>(PalettePath);if(p!=null&&p.Complete)return p;
            if(p==null){p=CreateInstance<UrbanTilePalette>();AssetDatabase.CreateAsset(p,PalettePath);}var tiles=new TileBase[4];string[] names={"Solid","WallHorizontal","WallVertical","WallCross"};
            for(int i=0;i<4;i++){string path=Folder+"/"+names[i]+".png";if(!File.Exists(path)){var texture=new Texture2D(8,8,TextureFormat.RGBA32,false);texture.SetPixels32(UrbanTilePalette.Pixels(i));texture.Apply();File.WriteAllBytes(path,texture.EncodeToPNG());DestroyImmediate(texture);}AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);var importer=(TextureImporter)AssetImporter.GetAtPath(path);importer.textureType=TextureImporterType.Sprite;importer.spriteImportMode=SpriteImportMode.Single;importer.spritePixelsPerUnit=8;importer.filterMode=FilterMode.Point;importer.mipmapEnabled=false;importer.alphaIsTransparency=true;importer.textureCompression=TextureImporterCompression.Uncompressed;var ts=new TextureImporterSettings();importer.ReadTextureSettings(ts);ts.spriteMeshType=SpriteMeshType.FullRect;importer.SetTextureSettings(ts);importer.SaveAndReimport();var sprite=AssetDatabase.LoadAssetAtPath<Sprite>(path);if(sprite==null)throw new InvalidOperationException("Unable to import "+path);if(i==0)p.marker=sprite;string tilePath=Folder+"/"+names[i]+".asset";var tile=Asset<UnityEngine.Tilemaps.Tile>(tilePath);tile.sprite=sprite;tile.flags=TileFlags.None;EditorUtility.SetDirty(tile);tiles[i]=tile;}
            p.solid=tiles[0];p.horizontal=tiles[1];p.vertical=tiles[2];p.cross=tiles[3];var shader=UrbanTilePalette.FindShader();if(shader==null)throw new InvalidOperationException("No compatible sprite shader found");string matPath=Folder+"/UrbanUnlit.mat";var mat=AssetDatabase.LoadAssetAtPath<Material>(matPath);if(mat==null){mat=new Material(shader);AssetDatabase.CreateAsset(mat,matPath);}else{mat.shader=shader;EditorUtility.SetDirty(mat);}p.material=mat;EditorUtility.SetDirty(p);AssetDatabase.SaveAssets();return p;
        }
        void Ensure(){FolderIfNeeded(Folder);FolderIfNeeded("Assets/Aftermath/Resources");FolderIfNeeded("Assets/Aftermath/Scenes");var def=Asset<UrbanBuildingDefinition>(BuildingPath);var defaultProfile=AssetDatabase.LoadAssetAtPath<UrbanWorldProfile>(ProfilePath);if(defaultProfile==null){defaultProfile=CreateInstance<UrbanWorldProfile>();defaultProfile.scaleDefaultsApplied=true;defaultProfile.buildings=new[]{def};AssetDatabase.CreateAsset(defaultProfile,ProfilePath);}if(defaultProfile.palette==null||!defaultProfile.palette.Complete){defaultProfile.palette=Palette();EditorUtility.SetDirty(defaultProfile);}if(profile==null)profile=defaultProfile;UpgradeScale(profile);UrbanSurfaceEditor.Ensure(profile);if(preset==null)preset=Asset<SandboxSettings>(PresetPath);AssetDatabase.SaveAssets();}
        // New profiles receive Foundations defaults from their field initializers.
        // Existing profiles retain their authored values, even if the old migration flag is absent.
        static void UpgradeScale(UrbanWorldProfile p){if(p.scaleDefaultsApplied)return;Undo.RecordObject(p,"Retain existing world profile");p.scaleDefaultsApplied=true;EditorUtility.SetDirty(p);}
        void OnEnable(){try{Ensure();}catch(Exception ex){status=ex.Message;Debug.LogException(ex);}}
        void OnDisable(){if(profileEditor!=null)DestroyImmediate(profileEditor);}
        void OnGUI(){EditorGUILayout.LabelField("AFTERMATH / URBAN WORLD",EditorStyles.boldLabel);EditorGUILayout.HelpBox("One 250 × 250 metre chunk. Preview is saved in AftermathUrbanDemo. Play uses the same seed and profile; neighbouring chunk data is prepared but live streaming is disabled.",MessageType.Info);
            using(new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode)){
                if(profile==null||preset==null){if(GUILayout.Button("Create default assets"))Ensure();return;}
                scroll=EditorGUILayout.BeginScrollView(scroll);
                var next=(UrbanWorldProfile)EditorGUILayout.ObjectField("World profile",profile,typeof(UrbanWorldProfile),false);if(next!=null&&next!=profile){profile=next;UpgradeScale(profile);UrbanSurfaceEditor.Ensure(profile);if(profileEditor!=null)DestroyImmediate(profileEditor);profileEditor=null;}
                var nextPreset=(SandboxSettings)EditorGUILayout.ObjectField("Sandbox preset",preset,typeof(SandboxSettings),false);if(nextPreset!=null)preset=nextPreset;
                int seed=EditorGUILayout.IntField("Seed (sandbox preset)",preset.seed);if(seed!=preset.seed){Undo.RecordObject(preset,"Change world seed");preset.seed=seed;EditorUtility.SetDirty(preset);}
                EditorGUILayout.Space();EditorGUILayout.LabelField("Preview",EditorStyles.boldLabel);roofs=EditorGUILayout.Toggle("Preview roofs",roofs);plots=EditorGUILayout.Toggle("Preview plot boundaries",plots);logical=EditorGUILayout.Toggle("Logical navigation overlay",logical);
                EditorGUILayout.Space();
                EditorGUILayout.BeginHorizontal();if(GUILayout.Button("Generate / refresh demo"))Build(false);if(GUILayout.Button("Generate and Play"))Build(true);EditorGUILayout.EndHorizontal();
                if(GUILayout.Button("Open existing demo"))OpenDemo();
                if(GUILayout.Button("Preview zones only"))UrbanZonePreview.Open(profile,preset.seed);
                EditorGUILayout.Space();EditorGUILayout.LabelField("Building library",EditorStyles.boldLabel);
                int valid=0;if(profile.templates!=null)foreach(var t in profile.templates)if(t!=null&&t.placementWeight>0&&UrbanBuildingVisuals.ValidPrefab(t))valid++;
                EditorGUILayout.LabelField("Published 3D templates: "+valid);
                if(GUILayout.Button("Open Building Workshop"))WorkshopWindow.Open();
                if(GUILayout.Button("Refresh building library"))RefreshLibrary(false);
                if(GUILayout.Button("Create / link 3D starter library"))RefreshLibrary(true);
                EditorGUILayout.LabelField(status,EditorStyles.wordWrappedLabel);
                EditorGUILayout.LabelField($"Through roads: {UrbanChunkGenerator.RoadCount(profile,true)} horizontal / {UrbanChunkGenerator.RoadCount(profile,false)} vertical");
                EditorGUILayout.Space();advancedOpen=EditorGUILayout.Foldout(advancedOpen,"Advanced generation settings",true);
                if(advancedOpen){
                    if(profileEditor==null)profileEditor=UnityEditor.Editor.CreateEditor(profile);if(profileEditor!=null)profileEditor.OnInspectorGUI();
                    EditorGUILayout.Space(8);UrbanSurfaceEditor.Draw(profile,ref surfaceOpen,ref markingAdvanced);
                    EditorGUILayout.Space(8);UrbanDecorationEditor.Draw(profile.surfaceLibrary,ref decorationOpen,ref decorationFolder);
                    UrbanRoadDecalEditor.Draw(profile.surfaceLibrary,ref roadDecalsOpen,ref roadDecalsFolder);
                }
                EditorGUILayout.Space();diagnosticsOpen=EditorGUILayout.Foldout(diagnosticsOpen,"Diagnostics and profiling",true);
                if(diagnosticsOpen){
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
                }
                EditorGUILayout.EndScrollView();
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
        void Build(bool play){if(EditorApplication.isPlayingOrWillChangePlaymode)return;
            UrbanGenerationProfile timing=null;bool completed=false;
            try{
                if(profileGeneration){int step=0;timing=new UrbanGenerationProfile($"Seed: { (preset==null?0:preset.seed) } | Chunk: {UrbanChunk.Size} x {UrbanChunk.Size} | Unity: {Application.unityVersion} | Preview roofs: {roofs} | Plot boundaries: {plots} | Requested play: {play}\nProfile: {AssetDatabase.GetAssetPath(profile)}\nHorizontal roads: {UrbanChunkGenerator.RoadCount(profile,true)} | Vertical roads: {UrbanChunkGenerator.RoadCount(profile,false)}",name=>EditorUtility.DisplayProgressBar("Aftermath generation profiler",name+" (stage progress is approximate)",Mathf.Min(.95f,++step/34f)));}
                using(UrbanGenerationProfile.Measure("Asset preparation and library refresh")){Ensure();if(profile.autoDiscoverDesignerTemplates)SyncLibrary();ValidateLibrary();UrbanSurfaceEditor.MapStarterPieces(profile.surfaceLibrary);if(profile.palette==null||!profile.palette.Complete){profile.palette=Palette();EditorUtility.SetDirty(profile);}if(!profile.palette.Complete)throw new InvalidOperationException("Preview palette is incomplete.");}Town town;using(UrbanGenerationProfile.Measure("Town data generation"))town=Town.Generate(preset,preset.seed,profile);
                var scene=SceneManager.GetActiveScene();using(UrbanGenerationProfile.Measure("Open or prepare scene")){if(scene.path!=ScenePath||SceneManager.sceneCount!=1){if(!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()){timing?.Complete("Cancelled at scene save prompt");return;}scene=AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath)!=null?EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Single):EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);}}
                var game=FindFirstObjectByType<AftermathGame>();if(game==null)game=new GameObject("Aftermath Game").AddComponent<AftermathGame>();game.preset=preset;game.urbanProfile=profile;var cameraRig=AftermathCamera.Resolve(game.gameObject,game.gameplayCamera,out bool newCameraRig);var camera=cameraRig.ViewCamera;game.gameplayCamera=camera;string previousPreview=UrbanSurfaceEditor.PreviousPreviewPath(game.editorPreview);var preview=new GameObject("Urban editor preview (hidden in Play Mode)");var previewResources=new List<UnityEngine.Object>();string previewAsset=null;UrbanTileView newView;try{using(UrbanGenerationProfile.Measure("Preview visual construction"))newView=new UrbanTileView(town,preview.transform,profile.palette,roofs,plots,profile.surfaceLibrary,previewResources,cameraRig.Yaw,cameraRig.pitch,logical);using(UrbanGenerationProfile.Measure("Persist generated preview resources"))previewAsset=UrbanSurfaceEditor.SavePreviewResources(previewResources);}catch{DestroyImmediate(preview);foreach(var resource in previewResources)if(resource!=null&&!EditorUtility.IsPersistent(resource))DestroyImmediate(resource);throw;}using(UrbanGenerationProfile.Measure("Replace old preview hierarchy")){if(game.editorPreview!=null)DestroyImmediate(game.editorPreview);game.editorPreview=preview;EditorUtility.SetDirty(game);}
                cameraRig.ConfigurePreview(new Vector2(Town.Width*.5f,Town.Height*.5f),Town.Height*.55f,newCameraRig);EditorUtility.SetDirty(cameraRig);EditorUtility.SetDirty(camera);

                using(UrbanGenerationProfile.Measure("Save scene")){EditorSceneManager.MarkSceneDirty(scene);if(!EditorSceneManager.SaveScene(scene,ScenePath))throw new IOException("Unable to save urban demo scene");}using(UrbanGenerationProfile.Measure("Save asset database"))AssetDatabase.SaveAssets();using(UrbanGenerationProfile.Measure("Remove old preview resources / dependency scan"))UrbanSurfaceEditor.RemoveOldPreview(previousPreview,previewAsset);status=$"Seed {town.seed}: {town.buildings.Count} buildings ({newView.ModelCount} 3D), {town.Geometry.roads.Count} road routes, {newView.Markings.junctions} junctions, {newView.Markings.approaches} give-way approaches; {newView.Markings.decals} road decals; {newView.Decorations.plants} plants, {newView.Decorations.dirtPatches} dirt patches, {newView.Decorations.transitionCells} blended cells.";
                var sv=SceneView.lastActiveSceneView;if(sv!=null){sv.in2DMode=false;sv.orthographic=true;sv.rotation=camera.transform.rotation;sv.pivot=WorldPlane.ToWorld(cameraRig.previewTarget);sv.size=Town.Height*.75f;sv.Repaint();}Selection.activeGameObject=game.gameObject;Debug.Log("Aftermath urban preview: "+status);if(town.Geometry.blockIds!=null)status+="\n"+UrbanZoning.Summary(town.Geometry);timing?.Complete(status+" | Generated resources: "+previewResources.Count);completed=true;
            }catch(Exception ex){status="Generation failed: "+ex.Message;timing?.Complete(status);Debug.LogException(ex);EditorUtility.ClearProgressBar();EditorUtility.DisplayDialog("World Builder",status,"OK");}
            finally{if(timing!=null){EditorUtility.ClearProgressBar();timing.Dispose();}}
            if(completed&&play)EditorApplication.isPlaying=true;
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
