using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Aftermath.Buildings;
using static Aftermath.Prototype.TownshipPlan;

namespace Aftermath.Prototype.Editor
{
    internal sealed partial class TownshipPanel
    {
        [SerializeField] string townName="New Town";
        [SerializeField] float panelWidth=380;
        [SerializeField] int splat=4096, resolution=1024, patch=32;
        [SerializeField] float windSpeed=.5f, windAmount=.5f, windStrength=.5f, height=64;
        [SerializeField] Material terrainMaterial;
        [SerializeField] Texture2D newGrass;
        [SerializeField] float newRepeat;
        [SerializeField] TownshipSettings grassSource;
        [SerializeField] int newSeed;
        [SerializeField] int newAcross=4;
        [SerializeField] TownshipSettings seedSource;
        void GrassDefaults()
        {
            if(grassSource==settings) return;
            grassSource=settings;
            var grass=setup.surfaces.grass;
            newGrass=grass?grass.texture:null;
            if(!newGrass && grass && grass.tileVariants!=null)
                newGrass=Array.Find(grass.tileVariants,t=>t!=null);
            newRepeat=grass?grass.repeatWorldUnits:1;
        }

        string Folder=>Path.GetDirectoryName(AssetDatabase.GetAssetPath(settings)).Replace('\\','/');
        string PrefKey=>"Aftermath.Township."+Application.dataPath;
        Terrain ActiveTerrain()
        {
            foreach(var terrain in Terrain.activeTerrains)
                if(terrain.terrainData==settings.terrain) return terrain;
            return null;
        }

        void Splitter()
        {
            Rect rect=GUILayoutUtility.GetRect(6,6,0,10000,GUILayout.ExpandHeight(true));
            EditorGUI.DrawRect(rect,new Color(.1f,.1f,.1f));
            EditorGUIUtility.AddCursorRect(rect,MouseCursor.ResizeHorizontal);
            int id=GUIUtility.GetControlID(FocusType.Passive);
            var e=Event.current;
            if(e.type==EventType.MouseDown && rect.Contains(e.mousePosition))
            { GUIUtility.hotControl=id; e.Use(); }
            if(GUIUtility.hotControl!=id) return;
            if(e.type==EventType.MouseDrag)
            {
                panelWidth=Mathf.Clamp(panelWidth-e.delta.x,340,800);
                e.Use();
                EditorWindow.focusedWindow?.Repaint();
            }
            if(e.type==EventType.MouseUp){ GUIUtility.hotControl=0; e.Use(); }
        }

        void TownControls()
        {
            var next=(TownshipSettings)EditorGUILayout.ObjectField("Town data",EditorUtility.IsPersistent(settings)?settings:null,typeof(TownshipSettings),false);
            if(next && next!=settings && next.options!=null && next.options.surfaces) OpenTown(next);
            GUILayout.Label($"Current seed   {draft.seed}");
            using(new EditorGUI.DisabledScope(UnsavedTerrain)){
                if(GUILayout.Button("Create New Town",GUILayout.Height(32))){
                    var dialog=CreateInstance<NewTownDialog>();
                    dialog.owner=this;
                    dialog.titleContent=new GUIContent("Create New Town");
                    dialog.minSize=new Vector2(415,490);
                    var previous=(townName,newSeed,newAcross,height,splat,resolution,patch,windSpeed,windAmount,
                        windStrength,terrainMaterial,newGrass,newRepeat,grassSource,seedSource);
                    dialogConfirmed=false;
                    dialog.ShowModalUtility();
                    if(!dialogConfirmed)
                        (townName,newSeed,newAcross,height,splat,resolution,patch,windSpeed,windAmount,
                            windStrength,terrainMaterial,newGrass,newRepeat,grassSource,seedSource)=previous;
                    if(dialogConfirmed){
                        dialogConfirmed=false;
                        Flush();
                        SpawnTerrain();
                    }
                    GUIUtility.ExitGUI();
                }
            }
            if(UnsavedTerrain){townName=EditorGUILayout.TextField("Town name",townName);SavePrompt();}

            var terrain=ActiveTerrain();
            if(settings.terrain && !terrain && GUILayout.Button(UnsavedTerrain?"Place temporary terrain":"Place saved terrain")) Place(settings.terrain);
            using(new EditorGUI.DisabledScope(!terrain))
                if(GUILayout.Button("Set Aftermath Shader"))
                    notice=Aftermath.Stylise.EditorTools.TerrainLightingSetup.Apply(terrain,false);
        }

        bool dialogConfirmed;
        sealed class NewTownDialog : EditorWindow
        {
            internal TownshipPanel owner;
            void OnGUI(){
                if(!owner){Close();return;}
                owner.CreationFields();
                GUILayout.FlexibleSpace();
                string safe=System.Text.RegularExpressions.Regex.Replace(owner.townName.Trim(),@"[^a-zA-Z0-9 _-]","_");
                bool exists=AssetDatabase.IsValidFolder(Output+"/"+safe);
                if(exists)EditorGUILayout.HelpBox("Choose an unused town name.",MessageType.Warning);
                using var row=new EditorGUILayout.HorizontalScope();
                if(GUILayout.Button("Cancel"))Close();
                using(new EditorGUI.DisabledScope(exists||safe.Length==0))
                    if(GUILayout.Button("Confirm")){
                        owner.dialogConfirmed=true;
                        Close();
                    }
            }
        }

        void CreationFields(){
            townName=EditorGUILayout.TextField("New town name",townName);
            if(seedSource!=settings){ seedSource=settings; newSeed=draft.seed; }
            newSeed=EditorGUILayout.IntField("New town seed",newSeed);
            newAcross=EditorGUILayout.IntPopup("New town size",newAcross,
                new[]{"500 × 500 m","1 × 1 km","2 × 2 km"},new[]{4,8,16});
            GUILayout.Label($"New terrain • {newAcross*newAcross} chunks",EditorStyles.boldLabel);
            height=EditorGUILayout.Slider("Height range",height,1,512);
            splat=EditorGUILayout.IntPopup("Splat resolution",splat,new[]{"512","1024","2048","4096"},new[]{512,1024,2048,4096});
            resolution=EditorGUILayout.IntPopup("Detail resolution",resolution,new[]{"512","1024","2048","4096"},new[]{512,1024,2048,4096});
            patch=EditorGUILayout.IntPopup("Detail per patch",patch,new[]{"8","16","32","64","128"},new[]{8,16,32,64,128});
            windSpeed=EditorGUILayout.Slider("Wind speed",windSpeed,0,1);
            windAmount=EditorGUILayout.Slider("Wind amount",windAmount,0,1);
            windStrength=EditorGUILayout.Slider("Wind strength",windStrength,0,1);
            terrainMaterial=(Material)EditorGUILayout.ObjectField("Terrain material",terrainMaterial,typeof(Material),false);
            GrassDefaults();
            newGrass=(Texture2D)EditorGUILayout.ObjectField("Grass on save",newGrass,typeof(Texture2D),false);
            newRepeat=EditorGUILayout.Slider("Grass repeat (m)",newRepeat,.1f,32);
            if(!newGrass)EditorGUILayout.HelpBox("Terrain will start without grass.",MessageType.Info);
        }

        void OpenTown(TownshipSettings next)
        {
            Flush();
            EditorPrefs.SetString(PrefKey,AssetDatabase.GetAssetPath(next));
            settings=next;
            setup=next.options;
            selected=Mathf.Clamp(next.selected,0,(next.rules?.Total??256)-1);
            radius=next.radius; shade=next.shade;
            Show(next.mockup);
            baked=next.bake;
            draft=next.rules??new Rules();
            Recount();
            notice="Opened "+next.name;
            GUIUtility.ExitGUI();
        }

        bool UnsavedTerrain=>settings.terrain && !EditorUtility.IsPersistent(settings);

        void SavePrompt()
        {
            EditorGUILayout.HelpBox("Temporary terrain. Grass and files are created only on save. Save before closing the scene or building 3D chunks.",MessageType.Info);
            using(new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(townName)))
                if(GUILayout.Button("Save terrain and town data")) SaveTown(false);
        }

        TerrainData FlatTerrain(int side)
        {
            var data=new TerrainData
            {
                name=townName.Trim()+" Terrain",
                heightmapResolution=513, alphamapResolution=splat,
                size=new Vector3(side,height,side),
                wavingGrassSpeed=windSpeed, wavingGrassAmount=windAmount, wavingGrassStrength=windStrength
            };
            data.SetDetailResolution(resolution,patch);
            return data;
        }

        // Create the flat terrain before publishing the new settings and grass layer.
        void SpawnTerrain()
        {
            var data=FlatTerrain(newAcross*ChunkSize);
            Place(data);
            var session=CreateInstance<TownshipSettings>();
            session.name=townName.Trim();
            session.terrain=data;
            session.radius=1;
            session.rules=JsonUtility.FromJson<Rules>(JsonUtility.ToJson(draft));
            session.rules.seed=newSeed;
            session.rules.chunksAcross=newAcross;
            (session.rules.local??=new EstateOptions()).EnsureBranchGrowthSettings();
            selected=session.selected=(newAcross/2-1)*(newAcross+1);
            focus=Vector2.one*.5f;
            zoom=1;
            session.options=JsonUtility.FromJson<TownshipBake.Options>(JsonUtility.ToJson(setup));
            settings=session;
            setup=session.options;
            draft=session.rules;
            grassSource=session;
            radius=session.radius;
            Show(null);
            Recount();
            notice="Temporary terrain created.";
            SaveTown(false);
            GUIUtility.ExitGUI();
        }

        void Place(TerrainData data)
        {
            var previous=settings.terrain?ActiveTerrain():null;
            foreach(var current in Terrain.activeTerrains)
                if(current==previous || current.GetComponent<TownshipStream>())
                {
                    Undo.RecordObject(current.gameObject,"Switch Township terrain");
                    current.gameObject.SetActive(false);
                }
            var go=Terrain.CreateTerrainGameObject(data);
            go.name=data.name;
            go.transform.position=Vector3.down*(WorldPlane.TerrainLocalZ+.003f);
            if(EditorUtility.IsPersistent(data)) go.AddComponent<TownshipStream>();
            if(terrainMaterial) go.GetComponent<Terrain>().materialTemplate=terrainMaterial;
            Undo.RegisterCreatedObjectUndo(go,"Place town");
            Selection.activeGameObject=go;
        }

        void SaveTown(bool copy)
        {
            string safe=System.Text.RegularExpressions.Regex.Replace(townName.Trim(),@"[^a-zA-Z0-9 _-]","_");
            if(string.IsNullOrEmpty(safe)) return;
            GrassDefaults();
            Flush();
            if(!AssetDatabase.IsValidFolder(Output)) AssetDatabase.CreateFolder("Assets/Aftermath","TownshipData");
            if(AssetDatabase.IsValidFolder(Output+"/"+safe))
            {
                var existing=AssetDatabase.LoadAssetAtPath<TownshipSettings>(Output+"/"+safe+"/"+safe+".asset");
                if(UnsavedTerrain || copy || !existing || !existing.terrain || existing.options==null || !existing.options.surfaces || existing.rules==null)
                {
                    notice="That town folder already exists. Choose a different name for Save As.";
                    return;
                }
                if(existing.rules.Across!=draft.Across)
                {
                    notice="Town size differs. Open the existing town or choose a different name.";
                    return;
                }
                // Keep the terrain, library and stream GUIDs. Only the layout
                // inputs change when starting the same town again.
                var active=ActiveTerrain();
                if(active){
                    active.terrainData=existing.terrain;
                    if(active.TryGetComponent<TerrainCollider>(out var c)) c.terrainData=existing.terrain;
                    if(!active.GetComponent<TownshipStream>()) Undo.AddComponent<TownshipStream>(active.gameObject);
                    EditorSceneManager.MarkSceneDirty(active.gameObject.scene);
                }
                existing.rules=JsonUtility.FromJson<Rules>(JsonUtility.ToJson(draft));
                existing.stage=existing.completed=0;
                if(plan && settings.stage>0 && settings.stage<=2){
                    existing.mockup=SaveLayout(Instantiate(plan),Output+"/"+safe);
                    existing.stage=settings.stage;
                    existing.bake=null;
                }
                existing.start=-1;
                EditorUtility.SetDirty(existing);
                AssetDatabase.SaveAssetIfDirty(existing);
                OpenTown(existing);
                return;
            }
            string folder=AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder(Output,safe));
            if(string.IsNullOrEmpty(folder)) throw new IOException("Could not create town folder.");
            var elapsed=System.Diagnostics.Stopwatch.StartNew();
            var next=CreateInstance<TownshipSettings>();
            var temporary=copy?null:ActiveTerrain();
            var data=copy?FlatTerrain(Size):Instantiate(settings.terrain);
            data.name=safe+" Terrain";
            try
            {
                // Keep editable definitions in the settings file. No catalogue scan,
                // terrain surface bake or full-resolution CPU alphamap on creation.
                AssetDatabase.CreateAsset(next,folder+"/"+safe+".asset");
                next.rules=JsonUtility.FromJson<Rules>(JsonUtility.ToJson(draft));
                next.episode=settings.episode;
                next.boundarySettings=settings.boundarySettings;
                next.options=JsonUtility.FromJson<TownshipBake.Options>(JsonUtility.ToJson(setup));
                next.options.surfaces=TownshipSettings.CopyLibrary(setup.surfaces,next);
                var grass=next.options.surfaces.grass;
                grass.texture=newGrass;
                grass.repeatWorldUnits=newRepeat;
                EditorUtility.SetDirty(grass);
                next.radius=1;
                next.selected=selected;
                if(plan && baked && settings.stage==3)
                {
                    next.bake=SavePacked(baked,folder);
                    next.mockup=next.bake.plan;
                    next.stage=3;
                }
                else if(plan)
                {
                    next.mockup=Instantiate(plan);
                    next.mockup.hideFlags=HideFlags.None;
                    AssetDatabase.CreateAsset(next.mockup,folder+"/Layout.asset");
                    next.stage=Math.Min(2,settings.stage);
                }
                AssetDatabase.CreateAsset(data,folder+"/"+safe+" Terrain.asset");
                if(newGrass)
                {
                    var layer=new TerrainLayer {diffuseTexture=newGrass,tileSize=Vector2.one*newRepeat};
                    AssetDatabase.CreateAsset(layer,folder+"/Grass.terrainlayer");
                    data.terrainLayers=new[]{layer};
                    // Normally Unity initialises the first layer at full weight.
                    // Only initialise explicitly if this editor left a blank mask.
                    if(data.GetAlphamaps(0,0,1,1)[0,0,0]<.999f)
                    {
                        int rows=Math.Min(128,data.alphamapHeight);
                        var strip=new float[rows,data.alphamapWidth,1];
                        for(int y=0;y<rows;y++)
                        for(int x=0;x<data.alphamapWidth;x++) strip[y,x,0]=1;
                        for(int z=0;z<data.alphamapHeight;z+=rows) data.SetAlphamaps(0,z,strip);
                    }
                }
                EditorUtility.SetDirty(data);
                next.terrain=data;
                EditorUtility.SetDirty(next);
                AssetDatabase.SaveAssetIfDirty(next);
                AssetDatabase.SaveAssetIfDirty(data);
            }
            catch(Exception e)
            {
                if(data && !EditorUtility.IsPersistent(data)) DestroyImmediate(data);
                if(next && !EditorUtility.IsPersistent(next)) DestroyImmediate(next);
                AssetDatabase.DeleteAsset(folder);
                notice=e.Message; Debug.LogException(e); return;
            }
            if(temporary)
            {
                Undo.RecordObject(temporary,"Save Township terrain");
                temporary.terrainData=data;
                if(temporary.TryGetComponent<TerrainCollider>(out var collider))
                {
                    Undo.RecordObject(collider,"Save Township collider");
                    collider.terrainData=data;
                }
                if(!temporary.GetComponent<TownshipStream>()) Undo.AddComponent<TownshipStream>(temporary.gameObject);
                EditorSceneManager.MarkSceneDirty(temporary.gameObject.scene);
            }
            else Place(data);
            Debug.Log($"Township created {safe} in {elapsed.ElapsedMilliseconds} ms with {data.terrainLayers.Length} terrain layers.",data);
            if(temporary){
                try{Aftermath.Stylise.EditorTools.TerrainLightingSetup.Apply(temporary,false);}
                catch(Exception ex){Debug.LogException(ex);EditorUtility.DisplayDialog("Town saved","Shader setup failed. "+ex.Message,"OK");}
            }
            OpenTown(next);
        }

        // Selecting a category, opening a foldout or panning must not stale a bake.
        string Inputs()
        {
            if(tab==0 || tab>7 || TownshipQueue.Busy || Event.current.type==EventType.Repaint ||
                Event.current.type==EventType.Layout) return "";
            if(tab==2) return JsonUtility.ToJson(draft);
            string values=tab==1?JsonUtility.ToJson(draft):JsonUtility.ToJson(setup);
            if(tab==3 || tab==7) return values;
            var lib=setup.surfaces;
            if(tab==6) return values+JsonUtility.ToJson(lib.decorations);
            if(tab==4) return values+JsonUtility.ToJson(lib)+JsonUtility.ToJson(lib.decorations)+
                JsonUtility.ToJson(lib.grass)+JsonUtility.ToJson(lib.concrete)+JsonUtility.ToJson(lib.soil)+
                JsonUtility.ToJson(lib.asphalt)+JsonUtility.ToJson(lib.pavement)+JsonUtility.ToJson(lib.kerb);
            return values+JsonUtility.ToJson(lib);
        }

        void Invalidate(int page)
        {
            if(page<=3)failedUpdate=false;
            if(layerPreview!=0){
                if(page<=3)layerPreview=0;
                if(preview)DestroyImmediate(preview);
            }
            if(page<=3)
            {
                settings.stage=Math.Min(settings.stage,page-1);
                settings.completed=0;
            }
            else
            {
                int mask=1<<(page-3);
                // Plot mask changes also affect vegetation. Cosmetic dirt edits do not.
                settings.completed&=~mask;
            }
            Remember();
        }

        static TownshipPlan SaveLayout(TownshipPlan next,string folder)
        {
            string path=folder+"/Layout.asset";
            var layout=AssetDatabase.LoadAssetAtPath<TownshipPlan>(path);
            if(layout)
            {
                EditorUtility.CopySerialized(next,layout);
                DestroyImmediate(next);
                next=layout;
                EditorUtility.SetDirty(layout);
                AssetDatabase.SaveAssetIfDirty(layout);
            }
            else if(File.Exists(path)) throw new IOException("Unexpected asset at "+path);
            else AssetDatabase.CreateAsset(next,path);
            return next;
        }

        void AssignTerrainSurfaces()
        {
            var data=settings.terrain;
            var lib=setup.surfaces;
            if(!data || !lib || !EditorUtility.IsPersistent(data)) return;
            var layers=new List<TerrainLayer>(data.terrainLayers);
            var definitions=new List<UrbanSurfaceDefinition>();
            void Add(UrbanSurfaceDefinition d)
            {
                if(d && !definitions.Contains(d)) definitions.Add(d);
            }
            Add(lib.grass); Add(lib.asphalt); Add(lib.pavement);
            Add(lib.kerb); Add(lib.concrete); Add(lib.soil);
            if(lib.additionalSurfaces!=null) foreach(var d in lib.additionalSurfaces) Add(d);
            if(lib.plotMappings!=null) foreach(var m in lib.plotMappings) if(m!=null) Add(m.surface);
            int added=0;
            foreach(var d in definitions)
            {
                var texture=d.texture;
                if(!texture && d.tileVariants!=null) texture=Array.Find(d.tileVariants,t=>t!=null);
                if(!texture) continue;
                var size=Vector2.one*Mathf.Max(.01f,d.repeatWorldUnits);
                if(layers.Exists(l=>l && l.diffuseTexture==texture && l.tileSize==size)) continue;
                var layer=new TerrainLayer { diffuseTexture=texture,tileSize=size };
                string safe=System.Text.RegularExpressions.Regex.Replace(d.name,@"[^a-zA-Z0-9 _-]","_");
                AssetDatabase.CreateAsset(layer,AssetDatabase.GenerateUniqueAssetPath(Folder+"/"+safe+".terrainlayer"));
                layers.Add(layer);
                added++;
            }
            if(added>0)
            {
                Undo.RecordObject(data,"Assign Township terrain surfaces");
                data.terrainLayers=layers.ToArray();
                EditorUtility.SetDirty(data);
                AssetDatabase.SaveAssetIfDirty(data);
            }
            notice=$"Terrain surfaces assigned: {added} added, {layers.Count} total. Chunk bakes unchanged.";
        }

        void Actions()
        {
            if(tab<3 || tab>7) return;
            if(!settings.terrain){ EditorGUILayout.HelpBox("Create a town in Main first.",MessageType.Info); return; }
            if(UnsavedTerrain && tab>=3){ SavePrompt(); return; }

            if(tab>=4&&baked&&baked.plan==plan&&settings.stage==3){
                if(GUILayout.Button((VisibleLayer(tab)?"Refresh ":"Preview ")+Sections[tab]+(tab==5?" • selected chunk":""))){
                    layerPreview|=1<<tab;
                    if(tab==5){
                        zoom=Across;
                        focus=new Vector2(selected%Across+.5f,selected/Across+.5f)/Across;
                    }
                    if(preview)DestroyImmediate(preview);
                }
            }
            if(tab==4)
                using(new EditorGUI.DisabledScope(!EditorUtility.IsPersistent(settings.terrain) || TownshipQueue.Busy))
                    if(GUILayout.Button("Assign Surfaces to Terrain")) AssignTerrainSurfaces();
            int pass=tab-3;
            EnsureBoundarySettings();
            bool available=CurrentMockup && (pass==0 || (settings.completed&1)!=0&&!BoundarySettingsChanged());
            if(BoundarySettingsChanged())EditorGUILayout.HelpBox("Boundary settings changed. Bake Roads and Buildings before updating further layers.",MessageType.Warning);
            if(!available) EditorGUILayout.HelpBox(pass==0?"Update building preview first.":"Bake roads and buildings first.",MessageType.Info);
            using(new EditorGUI.DisabledScope(!available))
                if(GUILayout.Button(pass==0?"Bake Roads and Buildings":"Update "+Sections[tab],GUILayout.Height(32)))
                {
                    if(pass==0&&!PreviewBuildings()){GUIUtility.ExitGUI();return;}
                    KeepBuildingPreview();
                    Flush();
                    TownshipQueue.Begin(settings,pass);
                    GUIUtility.ExitGUI();
                }
        }

        List<Vector3> Homes(int chunk)
        {
            var homes=new List<Vector3>();
            var preferred=new List<Vector3>();
            if(!baked || baked.rows==null) return homes;
            foreach(var row in baked.rows)
            {
                if(row.owner!=chunk) continue;
                int x=row.gap;
                for(int i=0;i<row.count;i++)
                {
                    var t=row.At(i);
                    if(!t) continue;
                    int w=TownshipBake.Row.WidthOf(t);
                    var point=row.origin+row.right*(x+w*.5f)+row.Away*(TownshipBake.Row.DepthOf(t)*.5f);
                    if(Group(t)==0 && baked.Owner(point)==chunk)
                    {
                        homes.Add(WorldPlane.ToWorld(point));
                        if(t.colonyEligible) preferred.Add(WorldPlane.ToWorld(point));
                    }
                    x+=w;
                }
            }
            return preferred.Count>0?preferred:homes;
        }

        // Keep the expensive footprint shared. Only the changed perimeter needs
        // world-space edges, including the fractional last panel of each side.
        static Vector4[] GardenEdges(TownshipBake.Row row,int member,int offset,bool mirror)
        {
            if(row.garden<=0&&row.sideJoins==null&&row.gardens==null)return null;
            var template=row.At(member);
            int w=TownshipBake.Row.WidthOf(template),h=TownshipBake.Row.DepthOf(template);
            var lines=new List<Vector4>();
            Vector2 Point(int x,bool extended){
                float depth=extended?TownshipPayload.GardenAt(row.garden,row.rearFit,x):0;
                return row.origin+row.right*x+row.Away*(h+depth);
            }
            void Add(Vector2 a,Vector2 b)=>lines.Add(new Vector4(a.x,a.y,b.x,b.y));
            if(row.sideJoins!=null)foreach(var j in row.sideJoins)
                if((j.x==offset&&member==0)||(j.x==offset+w&&member==row.count-1)){
                    Vector2 World(Vector2 p)=>row.origin+row.right*p.x+row.Away*p.y;
                    Add(World(j.anchor),World(j.join));Add(World(j.rear),World(j.target));
                    if(j.usesSharedLine&&j.sharedSpans!=null)foreach(var piece in j.sharedSpans)
                        Add(World(j.OnLine(piece.from)),World(j.OnLine(piece.to)));
                }
            if(row.gardens!=null)foreach(var plan in row.gardens)if(plan.member==member){
                Vector2 WorldPoint(Vector2 p)=>row.origin+row.right*(offset+p.x)+row.Away*p.y;
                foreach(var line in plan.lines)Add(WorldPoint(line.a),WorldPoint(line.b));
                if(template.rearGardenMask&&template.boundaries!=null)foreach(var panel in template.boundaries){
                    if(panel==null||!panel.Blocks||panel.kind==BoundaryKind.Bollard)continue;
                    for(int k=0;k<panel.span;k++){
                        panel.Cells(k,out var a,out var b);
                        a=UrbanSurfaceConnections.NormalCell(template,a.x,a.y);b=UrbanSurfaceConnections.NormalCell(template,b.x,b.y);
                        if(mirror){a.x=w-1-a.x;b.x=w-1-b.x;}
                        var mid=((Vector2)a+b+Vector2.one)*.5f;
                        if(mid.y<=h||panel.kind==BoundaryKind.Fence&&plan.Removes(mid))continue;
                        var tangent=new Vector2(a.y-b.y,b.x-a.x)*.5f;
                        Add(WorldPoint(mid-tangent),WorldPoint(mid+tangent));
                    }
                }
            }
            if(row.garden<=0)return lines.ToArray();
            foreach(var panel in template.boundaries){
                if(panel==null||!panel.Blocks)continue;
                for(int k=0;k<panel.span;k++){
                    panel.Cells(k,out var a,out var b);
                    a=UrbanSurfaceConnections.NormalCell(template,a.x,a.y);
                    b=UrbanSurfaceConnections.NormalCell(template,b.x,b.y);
                    if(Mathf.Max(a.y,b.y)==h){
                        int x=offset+(mirror?w-1-a.x:a.x);
                        // Where the visible panel was removed, the retained
                        // neighbour occupies the same exact world line. Keep
                        // that line blocked even for an unexpanded owner.
                        Add(Point(x,true),Point(x+1,true));
                    }else if(a.y==h-1 && b.y==a.y && (Mathf.Min(a.x,b.x)<0||Mathf.Max(a.x,b.x)==w)){
                        int side=Mathf.Max(a.x,b.x);
                        int x=offset+(mirror?w-side:side);
                        if(row.sideJoins==null||!Array.Exists(row.sideJoins,j=>j.x==x))
                            Add(Point(x,false),Point(x,true));
                    }
                }
            }
            return lines.ToArray();
        }

        void ConfigureSimulation(TownshipStream stream)
        {
            var shapes=new List<TownshipStream.Footprint>();
            var indices=new Dictionary<(Aftermath.Buildings.BuildingTemplate,bool,int,int,int,string),int>();
            var sites=new List<TownshipStream.Site>();
            foreach(var row in baked.rows)
            {
                int offset=row.gap;
                for(int i=0;i<row.count;i++)
                {
                    var template=row.At(i);
                    bool mirror=row.pair && ((i%2==1)^row.firstMirrored);
                    int extra=Mathf.CeilToInt(row.garden);
                    int skipLeft=-1,skipRight=-1;
                    if(row.sideJoins!=null)foreach(var j in row.sideJoins){
                        if(i==0&&j.x==offset)skipLeft=j.fromY;
                        if(i==row.count-1&&j.x==offset+TownshipBake.Row.WidthOf(template))skipRight=j.fromY;
                    }
                    TownshipPayload.Garden? plan=null;
                    if(row.gardens!=null)foreach(var g in row.gardens)if(g.member==i){plan=g;break;}
                    // Shape sharing depends on which authored units were removed,
                    // independent of how far this particular garden expanded.
                    string mask=plan.HasValue?string.Join("|",Array.ConvertAll(plan.Value.removed,
                        e=>Vector2Int.RoundToInt(new Vector2(e.x,e.y)).ToString()+"/"+Vector2Int.RoundToInt(new Vector2(e.z,e.w)).ToString())):"";
                    if(!indices.TryGetValue((template,mirror,extra,skipLeft,skipRight,mask),out int shape))
                    {
                        shape=shapes.Count;
                        indices.Add((template,mirror,extra,skipLeft,skipRight,mask),shape);
                        shapes.Add(DesignerPlotPacker.SimulationFootprint(template,mirror,extra,true,skipLeft,skipRight,plan));
                    }
                    sites.Add(new TownshipStream.Site{origin=row.origin+row.right*offset,
                        right=row.right,shape=shape,owner=row.owner,
                        plotLoop=plan?.outline,gardenEdges=GardenEdges(row,i,offset,mirror),sideJoins=row.sideJoins,
                        garden=row.garden,rearFit=row.rearFit,linkDirection=row.linkDirection,frontOffset=offset,
                        rearLink=i==row.count-1?row.rearLink:0});
                    offset+=shapes[shape].width;
                }
            }
            var blocked=new HashSet<Vector2Int>();
            foreach(var row in baked.rows)if(row.outdoorProps!=null)foreach(var prop in row.outdoorProps)
                if(prop.blocked!=null)blocked.UnionWith(prop.blocked);
            stream.outdoorObstacles=new List<Vector2Int>(blocked).ToArray();
            stream.shapes=shapes.ToArray();
            stream.sites=sites.ToArray();
            stream.plotDiagnostics=baked.plotDiagnostics;
            stream.seed=baked.plan.rules.seed;
            ApplyEpisode(stream);
            stream.palette=setup.palette;
            stream.routes=baked.plan.routes;
            stream.river=baked.plan.river;
            stream.rules=baked.plan.rules;
        }

        void ApplyEpisode(TownshipStream stream)
        {
            stream.townName=settings.name;
            stream.episode=JsonUtility.FromJson<TownshipStream.Episode>(JsonUtility.ToJson(settings.episode??new TownshipStream.Episode()));
        }

        bool reviewGrowthParents;
        void Review()
        {
            GUILayout.Label(settings.name,EditorStyles.boldLabel);
            if(HasBranchLayout){
                DrawGrowthCounts(plan.growth,ref reviewGrowthParents);
                if(!CurrentMockup)EditorGUILayout.HelpBox("Counts refer to the last accepted mockup.",MessageType.Info);
                if(SectionOpen("Growth rejection diagnostics",false)){
                    if(plan.growth.rejections!=null)foreach(var rejection in plan.growth.rejections)
                        GUILayout.Label($"{rejection.reason}: {rejection.count}",EditorStyles.wordWrappedMiniLabel);
                    if(!string.IsNullOrEmpty(plan.layoutNotice))EditorGUILayout.HelpBox(plan.layoutNotice,MessageType.Info);
                }
            }else if(plan)EditorGUILayout.HelpBox("This saved layout predates branch growth. Update Mockup to generate V3 counts.",MessageType.Info);
            if(UnsavedTerrain){ SavePrompt(); return; }
            if(!EditorUtility.IsPersistent(settings)) return;
            using(var town=new SerializedObject(settings)){
                EditorGUILayout.PropertyField(town.FindProperty("episode"),new GUIContent("Episode branding"),true);
                town.ApplyModifiedProperties();
            }
            var active=ActiveTerrain();
            var target=active?active.GetComponent<TownshipStream>():null;
            using(new EditorGUI.DisabledScope(!target))
                if(GUILayout.Button("Apply branding to active town")){
                    Undo.RecordObject(target,"Update episode branding");
                    ApplyEpisode(target);
                    EditorUtility.SetDirty(target);
                    EditorSceneManager.MarkSceneDirty(active.gameObject.scene);
                    Flush();
                    notice="Branding updated. Save the scene to keep it.";
                }
            if(GUILayout.Button("Save town data")){ KeepBuildingPreview(); Remember(); Flush(); notice="Town data saved."; }
            townName=EditorGUILayout.TextField("Copy name",townName);
            if(GUILayout.Button("Save As • new terrain and layout")) SaveTown(true);
            EditorGUILayout.HelpBox("Open towns in Main. Copies require a fresh bake.",MessageType.None);
            if(!plan || plan.routes==null) return;
            double metres=0;
            foreach(var road in plan.routes)
                for(int i=1;i<road.points.Length;i++) metres+=Vector2.Distance(road.points[i],road.points[i-1]);
            GUILayout.Label($"{metres/1000:0.0} km of roads");
            long bytes=0;
            for(int i=0;i<5;i++)
            {
                bool done=(settings.completed&(1<<i))!=0;
                GUILayout.Label((done?"✓  ":"○  ")+TownshipQueue.Names[i]+(done?$"   {settings.totals[i]:N0}":"   needs bake"));
                if(done) bytes+=settings.sizes[i];
            }
            GUILayout.Label($"Chunk files   {bytes/1048576f:0.0} MB");
            if(baked) Distribution(-1);
            radius=EditorGUILayout.IntSlider("Streaming radius",radius,0,4);
            var choices=Homes(selected);
            using(new EditorGUI.DisabledScope(choices.Count==0))
                if(GUILayout.Button($"Set colony start • chunk {selected+1} ({choices.Count} homes)"))
                { settings.start=selected; Remember(); }
            if(settings.start>=0) GUILayout.Label($"Colony start   {settings.start+1}");
            var terrain=ActiveTerrain();
            var homes=Homes(settings.start);
            if(!terrain) EditorGUILayout.HelpBox("Place this town’s terrain in World.",MessageType.Info);
            if(choices.Count==0) EditorGUILayout.HelpBox("Select a chunk on the map with a residential building.",MessageType.None);
            EnsureBoundarySettings();
            if(BoundarySettingsChanged())EditorGUILayout.HelpBox("Boundary settings changed. Rebuild all chunk layers before enabling streaming.",MessageType.Warning);
            using(new EditorGUI.DisabledScope(!terrain || settings.completed!=31 || homes.Count==0 || settings.stage!=3 || BoundarySettingsChanged()))
            if(GUILayout.Button("Save and enable streaming",GUILayout.Height(32)))
            {
                var stream=terrain.GetComponent<TownshipStream>();
                if(!stream) stream=Undo.AddComponent<TownshipStream>(terrain.gameObject);
                Undo.RecordObject(stream,"Configure town streaming");
                ConfigureSimulation(stream);
                stream.enabled=true;
                stream.layers=(string[])settings.paths.Clone();
                stream.chunksAcross=baked.plan.rules.Across;
                stream.start=settings.start;
                stream.home=homes[new System.Random(draft.seed^settings.start).Next(homes.Count)];
                stream.radius=radius;
                EditorUtility.SetDirty(stream);
                EditorSceneManager.MarkSceneDirty(terrain.gameObject.scene);
                Remember(); Flush();
                notice="Stream configured. Save the scene to keep the start point. Township simulation configured.";
            }
        }
    }
}
