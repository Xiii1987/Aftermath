using System;
using Aftermath.Buildings;
using UnityEditor;
using Aftermath.BuildingWorkshop.Editor;
using UnityEngine;
using static Aftermath.Prototype.TownshipPlan;
using Use = Aftermath.Prototype.TownshipPlan.Use;

namespace Aftermath.Prototype.Editor
{
    internal sealed partial class TownshipPanel : ScriptableObject
    {
        [SerializeField] Rules draft = new Rules();
        [SerializeField] TownshipPlan plan;
        [SerializeField] int selected = 119;
        [SerializeField] int tab=0;
        [SerializeField] bool grid, boundaries=true, labels=true, roadsOnly;
        [SerializeField] float zoom=1;
        [SerializeField] Vector2 focus=new Vector2(.5f,.5f);
        int Across=>draft.Across;
        int Total=>draft.Total;
        int Width=>Across*Cells;
        int Size=>draft.Size;
        Texture2D preview;
        Vector2 scroll;
        static readonly Color32[] Palette = {
            new Color32(20,36,35,255), new Color32(255,132,47,255),
            new Color32(255,212,89,255), new Color32(163,181,187,255),
            new Color32(133,202,165,255), new Color32(77,176,221,255),
            new Color32(177,137,207,255), new Color32(90,161,217,255)
        };

        void OnDestroy() => Release();

        void Release()
        {
            layerPreview=0;
            ReleaseReplay();
            if (preview) DestroyImmediate(preview);
            if (baked && !EditorUtility.IsPersistent(baked)) DestroyImmediate(baked);
            baked=null;
            inspectedPlot=-1;
            plotTemplates.Clear();
            if (plan && !EditorUtility.IsPersistent(plan)) DestroyImmediate(plan);
        }

        void Show(TownshipPlan next)
        {
            // Split legacy cells without mutating saved assets or re-running the seed.
            if (next && next.chunks!=null && next.chunks.Length==64 &&
                Array.TrueForAll(next.chunks,c=>c!=null && c.cells!=null && c.cells.Length==2500))
            {
                const int legacyAcross=DefaultAcross;
                var old=next.chunks;
                next=Instantiate(next);
                next.hideFlags=HideFlags.HideAndDontSave;
                next.chunks=new Chunk[legacyAcross*legacyAcross];
                for(int i=0;i<next.chunks.Length;i++)
                {
                    var part=next.chunks[i]=new Chunk();
                    for(int j=0;j<part.cells.Length;j++)
                    {
                        int x=i%legacyAcross*Cells+j%Cells, y=i/legacyAcross*Cells+j/Cells;
                        part.cells[j]=old[y/50*8+x/50].cells[y%50*50+x%50];
                    }
                }
                notice="Legacy layout converted in memory. Save a new mockup or bake to keep it.";
            }
            if (next && (next.rules == null || next.chunks == null ||
                next.chunks.Length != next.rules.Total || Array.Exists(next.chunks, c =>
                    c == null || c.cells == null || c.cells.Length != Cells*Cells ||
                    Array.Exists(c.cells, v => v >= Palette.Length))))
            {
                EditorUtility.DisplayDialog("Township", "This plan is incomplete.", "OK");
                return;
            }
            Release();
            plan = next;
            if (plan) draft = JsonUtility.FromJson<Rules>(JsonUtility.ToJson(plan.rules));
        }


        static readonly string[] Sections={"Town","Roads","Estates","Buildings","Surfaces","Decals",
            "Vegetation","Lighting","Generation","Town review","Diagnostics","Boundaries","Rivers","Info","Experimental"};

        [SerializeField] bool estateOverlay,groupOverlay,landOverlay;
        string layoutHint;
        int hintTier;
        bool SectionOpen(string label,bool initial=true){
            string key="Aftermath.Township.V11."+label;
            bool before=EditorPrefs.GetBool(key,initial);
            var style=new GUIStyle(EditorStyles.foldoutHeader){fontSize=14,fontStyle=FontStyle.Bold,fixedHeight=24};
            bool after=EditorGUILayout.Foldout(before,label,true,style);
            if(after!=before)EditorPrefs.SetBool(key,after);
            return after;
        }
        void Hint(string label,float value,int tier,string explanation){
            if(Event.current.type!=EventType.MouseMove||!GUILayoutUtility.GetLastRect().Contains(Event.current.mousePosition))return;
            layoutHint=$"{label}  {value:0.##}   {explanation}";
            hintTier=tier;
        }
        void EstateLayoutControls(bool roads){
            var cfg=draft.local??=new EstateOptions();
            if(cfg.groups==null||cfg.groups.Length!=4)cfg.groups=new EstateOptions().groups;
            int Slide(string label,int value,int min,int max)=>IntCard(label,value,min,max);
            if(roads){
                if(roadTab!=0)return;
                cfg.EnsureBranchGrowthSettings();
                cfg.tileMains=Slide("Main Roads",cfg.tileMains,1,3);
                cfg.secondaryBranches=Slide("Secondary Road Branches",cfg.secondaryBranches,0,12);
                cfg.estateSpineBranches=Slide("Estate Spine Branches",cfg.estateSpineBranches,0,10);
                cfg.streetBranches=Slide("Street Branches",cfg.streetBranches,0,10);
                GUILayout.Label("Secondary per main · spines per secondary · streets per spine",EditorStyles.miniLabel);
                draft.seed=EditorGUILayout.IntField("Layout seed",draft.seed);
                if(SectionOpen("Advanced",false)){
                    GUILayout.Label("Main A-roads",EditorStyles.boldLabel);
                    cfg.tileMainCurve=Card("A-road curvature",cfg.tileMainCurve,0,1);
                    GUILayout.Label("Secondary routes",EditorStyles.boldLabel);
                    cfg.tileYellowCurve=Card("Yellow curvature",cfg.tileYellowCurve,0,1);
                    cfg.tileAngleMin=Slide("Min bearing (°)",cfg.tileAngleMin,40,125);
                    cfg.tileAngleMax=Slide("Max bearing (°)",Math.Max(cfg.tileAngleMin,cfg.tileAngleMax),cfg.tileAngleMin,140);
                    cfg.secondarySeparation=Slide("Secondary Separation (m)",cfg.secondarySeparation,0,400);
                    cfg.tileReach=Slide("Length (m)",cfg.tileReach,300,640);
                    GUILayout.Label("Estate spines",EditorStyles.boldLabel);
                    cfg.tileBlueCurve=Card("Blue curvature",cfg.tileBlueCurve,0,1);
                    cfg.tileConnect=Slide("Connect (%)",cfg.tileConnect,0,100);
                    cfg.tileMin=Slide("Min spine reach (m)",cfg.tileMin,140,340);
                    cfg.tileMax=Slide("Max spine reach (m)",Math.Max(cfg.tileMin,cfg.tileMax),cfg.tileMin,440);
                    cfg.tileTilt=Slide("Rotation ± (°)",cfg.tileTilt,0,28);
                    cfg.tileSetback=Slide("Setback (m)",cfg.tileSetback,0,10);
                    cfg.tileSeparation=Slide("Estate Plot Clearance (m)",cfg.tileSeparation,0,24);
                    cfg.blueSpineSeparation=Slide("Blue Spine Separation (m)",cfg.blueSpineSeparation,0,250);
                    GUILayout.Label("Local streets",EditorStyles.boldLabel);
                    cfg.tileLength=Slide("Length (m)",cfg.tileLength,45,190);
                    cfg.tileDepth=Slide("Depth",cfg.tileDepth,1,2);
                    cfg.extraBranchChance=Slide("Extra grey-to-grey branches (%)",cfg.extraBranchChance,0,100);
                    cfg.cornerTurnChance=Slide("Corner turns (%)",cfg.cornerTurnChance,0,100);
                    cfg.tileHeads=Slide("Turning heads (%)",cfg.tileHeads,0,100);
                }
            }else{
                if(estateTab==0){
                    cfg.tileResidentialDensity=Slide("Residential density (%)",cfg.tileResidentialDensity,0,100);
                    Hint("Residential density (%)",cfg.tileResidentialDensity,4,"Higher percentages retain more fitting homes.");
                    cfg.tileMix=Slide("Semi weight (%)",cfg.tileMix,1,99);
                    Hint("Semi weight (%)",cfg.tileMix,4,"Higher values favour paired units within the selected group.");
                    cfg.tileFrontage=Slide("Roadside (%)",cfg.tileFrontage,0,100);
                    Hint("Roadside (%)",cfg.tileFrontage,2,"Higher values fill more accessible roadside frontage.");
                }
                if(estateTab==1){
                    var db=WorkshopGroups.Load();
                    if(db){
                        var choices=db.groups.FindAll(g=>g!=null).ConvertAll(g=>g.title.Trim());
                        for(int i=0;i<cfg.groups.Length;i++){
                            if(!choices.Contains(cfg.groups[i]))choices.Add(cfg.groups[i]);
                            int index=EditorGUILayout.Popup("Group "+(i+1),choices.IndexOf(cfg.groups[i]),choices.ToArray());
                            cfg.groups[i]=choices[index];
                            var selectedGroup=db.groups.Find(g=>g!=null&&g.title.Trim()==choices[index]);
                            if(selectedGroup!=null)GUILayout.Label($"Weight {selectedGroup.weight} · {selectedGroup.members.Count} assigned",EditorStyles.miniLabel);
                        }
                        if(GUILayout.Button("Inspect Workshop group weights"))Selection.activeObject=db;
                    }
                    if(plan&&plan.estateAudit!=null&&SectionOpen("Eligibility at last update",false))
                        foreach(var line in plan.estateAudit)EditorGUILayout.HelpBox(line,MessageType.Info);
                    cfg.tileAssigned=GUILayout.Toggle(cfg.tileAssigned,"Include published group / zone assets");
                }
                if(estateTab==2){
                    cfg.tileShopDensity=Slide("Shop density (%)",cfg.tileShopDensity,0,100);
                    Hint("Shop density (%)",cfg.tileShopDensity,5,"Higher values reserve more high-street frontage.");
                    cfg.tileShopFrontage=Slide("High-street frontage (m)",cfg.tileShopFrontage,60,800);
                    Hint("High-street frontage (m)",cfg.tileShopFrontage,5,"Raises the target combined shop frontage.");
                    cfg.tileShopRadius=Slide("High-street radius (m)",cfg.tileShopRadius,60,350);
                    Hint("High-street radius (m)",cfg.tileShopRadius,5,"Allows shops farther from the high street.");
                }
                if(estateTab==3){
                    cfg.tileIndustryDensity=Slide("Industry density (%)",cfg.tileIndustryDensity,0,100);
                    Hint("Industry density (%)",cfg.tileIndustryDensity,6,"Higher values fill more available yard frontage.");
                    cfg.tileIndustrySites=Slide("Industrial sites",cfg.tileIndustrySites,1,6);
                    Hint("Industrial sites",cfg.tileIndustrySites,6,"Requests more separate trading estates.");
                    cfg.tileIndustryFrontage=Slide("Frontage per site (m)",cfg.tileIndustryFrontage,40,800);
                    Hint("Frontage per site (m)",cfg.tileIndustryFrontage,6,"Allows longer industrial spines and more occupied frontage.");
                    cfg.tileIndustryRadius=Slide("Site radius (m)",cfg.tileIndustryRadius,60,350);
                    Hint("Site radius (m)",cfg.tileIndustryRadius,6,"Increases the reach of internal industrial streets.");
                }
                if(estateTab==4){
                    cfg.tileBelt=Slide("Belt width (m)",cfg.tileBelt,0,55);
                    Hint("Belt width (m)",cfg.tileBelt,0,"Extends the band of woodland near development.");
                    cfg.tileTrees=Slide("Tree density (%)",cfg.tileTrees,0,100);
                    Hint("Tree density (%)",cfg.tileTrees,0,"Higher percentages keep more safe woodland samples.");
                }
            }
        }

        void DrawSection()
        {
            // Defer editable copies until a tool actually needs them. Never edit
            // the previous town's surface library from a temporary session.
            if(tab>=1 && tab<=7 && UnsavedTerrain && EditorUtility.IsPersistent(setup.surfaces))
                setup.surfaces=TownshipSettings.CopyLibrary(setup.surfaces,settings);
            if(Event.current.type==EventType.MouseMove){layoutHint=null;hintTier=0;}
            if((tab==1||tab==2)&&EditorWindow.mouseOverWindow){
                EditorWindow.mouseOverWindow.wantsMouseMove=true;
                if(Event.current.type==EventType.MouseMove)EditorWindow.mouseOverWindow.Repaint();
            }
            switch(tab)
            {
                case 0: World(); break;
                case 13:
                    GUILayout.Label(settings.name,EditorStyles.boldLabel);
                    GUILayout.Label($"{Size} × {Size} m   /   Seed {draft.seed}");
                    GUILayout.Label($"{Across} × {Across}  •  {Total} chunks of 125 m");
                    break;
                case 14: ExperimentControls(); break;
                case 1:
                    EstateLayoutControls(true);
                    RoadSettings(); break;
                case 2:
                    EstateLayoutControls(false);
                    break;
                case 3: Buildings(); break;
                case 4: Surfaces(); break;
                case 5: Decals(); break;
                case 6: Vegetation(); break;
                case 7: Lighting(); break;
                case 8: Generation(); break;
                case 9: Review(); break;
                case 11: BoundaryControls(); break;
                case 12:
                    EditorGUI.BeginChangeCheck();
                    draft.enableRiver=EditorGUILayout.Toggle("Enable River",draft.enableRiver);
                    draft.local??=new EstateOptions();
                    draft.local.tileBankClearance=Card("Bank clearance (m)",draft.local.tileBankClearance,0,12);
                    draft.riverWidth=Card("River width (m)",draft.riverWidth,8,36);
                    draft.meanderStrength=Card("Meander strength",draft.meanderStrength,0,1);
                    if(EditorGUI.EndChangeCheck()){
                        Invalidate(1);
                        settings.start=-1;
                        notice="River layout changed. Update Mockup to rebuild crossings.";
                    }

                    EditorGUI.BeginChangeCheck();
                    setup.bridgeParapet=(Material)EditorGUILayout.ObjectField("Bridge Wall Material",setup.bridgeParapet,typeof(Material),false);
                    if(EditorGUI.EndChangeCheck()){settings.completed&=~1;Remember();}
                    break;
                case 10:
                    GUILayout.Label($"Workshop catalogue   {setup.catalogue.Length} templates");
                    if (baked)
                    {
                        GUILayout.Label($"Skipped templates   {baked.rejectedTemplates}");
                        GUILayout.Label($"Unfilled attempts   {baked.unfilled}");
                        if (GUILayout.Button("Check bake and chunk seams"))
                        {
                            Selection.activeObject=baked;
                            EditorApplication.ExecuteMenuItem("Aftermath/Checks/Selected Township bake");
                        }
                    }
                    if (GUILayout.Button("Run layout checks")) EditorApplication.ExecuteMenuItem("Aftermath/Checks/Township layouts");
                    if (!string.IsNullOrEmpty(TownshipOutput.Status)) EditorGUILayout.HelpBox(TownshipOutput.Status,MessageType.Info);
                    break;
            }
        }

        void Generation()
        {
            if(EditorUtility.IsPersistent(settings) && GUILayout.Button("Clear baked data"))
            {
                TownshipQueue.ClearBakedData(settings);
                GUIUtility.ExitGUI();
            }
            if(!settings.terrain)
            {
                EditorGUILayout.HelpBox("Create or open a town in Main first.",MessageType.Info);
                return;
            }
            if(UnsavedTerrain){ SavePrompt(); return; }
            if(!CurrentMockup)
            {
                EditorGUILayout.HelpBox("Update Mockup first.",MessageType.Info);
                return;
            }
            GUILayout.Label($"{settings.name}   •   {Total} chunks",EditorStyles.boldLabel);
            for(int pass=0;pass<TownshipQueue.Names.Length;pass++){
                bool stale=(settings.completed&(1<<pass))==0;
                using(new EditorGUILayout.HorizontalScope()){
                    using(new EditorGUI.DisabledScope(pass>0&&((settings.completed&1)==0||BoundarySettingsChanged()))){
                        string label=pass==0?"Regenerate buildings":"Regenerate "+TownshipQueue.Names[pass];
                        if(GUILayout.Button(label,GUILayout.Height(25))){
                            if(pass==0&&!PreviewBuildings(repack:true)){GUIUtility.ExitGUI();return;}
                            KeepBuildingPreview();Flush();
                            TownshipQueue.Begin(settings,pass);
                            GUIUtility.ExitGUI();
                        }
                    }
                    GUILayout.Label(stale?"Out of date":"Current",EditorStyles.miniLabel,GUILayout.Width(78));
                }
            }
            EditorGUILayout.HelpBox("Buildings share a bake layer with existing roads. Changed plots invalidate dependent layers.",MessageType.Info);
            if(GUILayout.Button("Start Chunk Generation",GUILayout.Height(34)))
            {
                if(!PreviewBuildings()){GUIUtility.ExitGUI();return;}
                KeepBuildingPreview();
                Flush();
                TownshipQueue.Begin(settings,0,allLayers:true);
                GUIUtility.ExitGUI();
            }
        }

        public void Draw()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorGUILayout.HelpBox("Exit Play mode to edit the Township.",MessageType.Info);
                return;
            }
            Initialise();
            tab=Mathf.Clamp(tab,0,Sections.Length-1);
            if(catalogueTown!=settings && !TownshipQueue.Busy && !TownshipOutput.Busy){
                catalogueTown=settings;
                v4SettingsLoaded=false;
                tileSpace=null;
                failedUpdate=false;
                Discover(true);
                externalChanges=plan&&plan.localEstates&&plan.layoutInputs!=EstateInputs(setup);
            }
            using var row=new EditorGUILayout.HorizontalScope();
            using(new EditorGUILayout.VerticalScope(GUILayout.Width(90),GUILayout.ExpandHeight(true))){
                for(int i=0;i<Pages.Length;i++){
                    if(i==5)GUILayout.FlexibleSpace();
                    bool active=Array.IndexOf(Pages[i],tab)>=0;
                    if(active)lastPage[i]=tab;
                    var old=GUI.backgroundColor;
                    if(i==5)GUI.backgroundColor=new Color(.22f,1,.46f);
                    if(SuiteNavigation.Button(Layers[i],active,GUILayout.Height(42)))Navigate(lastPage[i]);
                    GUI.backgroundColor=old;
                }
            }
            TickReplay();
            EditorGUI.BeginChangeCheck();
            var area=GUILayoutUtility.GetRect(1,10000,1,10000,GUILayout.ExpandWidth(true),GUILayout.ExpandHeight(true));
            if(tab==14)ExperimentMap(area);
            else if(plan){
                if(!preview&&!ReplayPartial&&Event.current.type==EventType.Repaint)Bake();
                float size=Mathf.Min(area.width,area.height);
                if(size>1&&(preview||ReplayPartial))Map(new Rect(area.center.x-size*.5f,area.center.y-size*.5f,size,size));
            }else GUI.Label(area,"Create or open a town in Main, then update the mockup.",EditorStyles.centeredGreyMiniLabel);
            if(EditorGUI.EndChangeCheck()&&tab!=14)Remember();
            Splitter();
            using var dock=new EditorGUILayout.VerticalScope(GUILayout.Width(panelWidth),GUILayout.ExpandHeight(true));
            int layer=Array.FindIndex(Pages,p=>Array.IndexOf(p,tab)>=0);
            GUILayout.Label(Layers[layer],EditorStyles.boldLabel);
            if(Pages[layer].Length>1){
                using var tabs=new EditorGUILayout.HorizontalScope();
                float width=(panelWidth-12)/Pages[layer].Length;
                foreach(int page in Pages[layer])
                    if(TabIcon(Sections[page],Icons[page],tab==page,width,48))Navigate(page);
            }
            if(tab==1){
                // Keep a previously selected Widths/Markings subsection selected.
                // Former tier tabs are now represented by Growth > Advanced.
                if(!roadTabsV3){roadTab=roadTab==4?1:roadTab==5?2:0;roadTabsV3=true;}
                roadTab=Mathf.Clamp(roadTab,0,RoadTabs.Length-1);
                Submenu(ref roadTab,RoadTabs);
            }
            if(tab==2)Submenu(ref estateTab,EstateTabs);
            if(tab==3)Submenu(ref buildingCategory,BuildingTabs);
            bool busy=TownshipOutput.Busy||TownshipQueue.Busy;
            if(tab==3){
                using(new EditorGUI.DisabledScope(busy))
                    if(SuiteNavigation.Button("Refresh Published Buildings",true,GUILayout.Height(30),GUILayout.ExpandWidth(true)))
                        Discover(true);
            }
            EditorGUI.BeginChangeCheck();
            using(var controls=new EditorGUILayout.ScrollViewScope(scroll,GUILayout.ExpandHeight(true))){
                scroll=controls.scrollPosition;
                using(new EditorGUI.DisabledScope(busy)){
                    string before=Inputs();
                    string roadRules=tab==1 && before.Length>0?JsonUtility.ToJson(draft):null;
                    EditorGUI.BeginChangeCheck();
                    DrawSection();
                    if(EditorGUI.EndChangeCheck() && before!=Inputs())
                    {
                        if(tab==1 && roadRules==JsonUtility.ToJson(draft))
                        {
                            // Marking artwork and line widths don't change the layout.
                            settings.completed&=~1;
                            Remember();
                        }
                        else Invalidate(tab);
                    }

                    if(tab>=3&&tab<=7)Actions();
                    if(tab==9&&plan)Inspector();
                }
                if(tab==8||TownshipQueue.Busy)TownshipQueue.Draw(settings,tab==8);
                if(!string.IsNullOrEmpty(notice))EditorGUILayout.HelpBox(notice,failedUpdate?MessageType.Error:MessageType.None);
            }
            if(EditorGUI.EndChangeCheck()&&tab!=14)Remember();
            // Diagnostic UI is outside the settings change check and is never saved.
            DrawGenerationReplay();
            bool current=CurrentMockup;
            var tint=GUI.contentColor;
            GUI.contentColor=failedUpdate?new Color(1,.42f,.35f):current?new Color(.47f,1,.63f):new Color(1,.75f,.24f);
            GUILayout.Label(failedUpdate?"Mockup update failed":current?"Mockup up to date":"Pending layout changes",EditorStyles.boldLabel);
            GUI.contentColor=tint;

            using(new EditorGUI.DisabledScope(busy||!settings.terrain)){
                if(GUILayout.Button("Update Mockup",GUILayout.Height(38))){
                    GUI.FocusControl(null);
                    failedUpdate=true;
                    try{
                        failedUpdate=!PreviewBuildings(fullLayout:true);
                        if(!failedUpdate)externalChanges=false;
                    }
                    catch(Exception ex){notice=ex.Message;Debug.LogException(ex);}
                    GUIUtility.ExitGUI();
                }
            }
        }

        bool HasBranchLayout=>plan&&plan.localEstates&&plan.growth!=null&&
            plan.layoutInputs!=null&&plan.layoutInputs.StartsWith(BranchLayoutVersion,StringComparison.Ordinal);
        bool CurrentMockup=>!failedUpdate&&HasBranchLayout&&settings.stage==3&&baked&&baked.plan==plan&&!externalChanges;
        bool externalChanges;
        TownshipSettings catalogueTown;
        bool failedUpdate;
        [SerializeField] int roadTab,estateTab;
        [SerializeField] bool roadTabsV3;
        [SerializeField] int[] lastPage={0,12,2,4,7,8,10};
        static readonly int[][] Pages={new[]{0,13},new[]{12,1},new[]{2,3},new[]{4,5,6},new[]{7},new[]{8,9},new[]{10,11,14}};
        static readonly string[] Layers={"Main","World","Buildings","Surfaces","Lighting","Generate","Debug"};
        static readonly string[] Icons={"SceneAsset Icon","Grid Icon","Prefab Icon","GameObject Icon","Material Icon","Texture Icon","Terrain Icon","Light Icon","PlayButton","ViewToolZoom","console.infoicon","RectTool","Terrain Icon","console.infoicon","Settings"};
        static readonly string[] RoadTabs={"Growth","Widths","Markings"};
        static readonly string[] EstateTabs={"Housing","Groups","Shops","Industry","Greenbelt"};
        static readonly string[] BuildingTabs={"Housing","Shops","Industry"};
        void Navigate(int page){
            if(tab==page)return;
            GUI.FocusControl(null);
            layoutHint=null;tab=page;scroll=Vector2.zero;
            GUIUtility.ExitGUI();
        }
        bool TabIcon(string title,string icon,bool active,float width,float height){
            Rect rect=GUILayoutUtility.GetRect(width,height,GUILayout.Width(width),GUILayout.Height(height));
            if(Event.current.type==EventType.Repaint){
                bool dark=EditorGUIUtility.isProSkin;
                bool hover=rect.Contains(Event.current.mousePosition);
                var border=dark?new Color(.16f,.16f,.16f):new Color(.45f,.45f,.45f);
                var face=dark?new Color(.34f,.34f,.34f):new Color(.85f,.85f,.85f);
                if(hover)face*=1.08f;
                if(active)face*=SuiteNavigation.Selected;
                DrawRoundedTab(rect,border);
                DrawRoundedTab(new Rect(rect.x+1,rect.y+1,rect.width-2,rect.height-2),face);
            }
            bool click=GUI.Button(rect,new GUIContent("",title),GUIStyle.none);

            if(Event.current.type==EventType.Repaint){
                var image=EditorGUIUtility.IconContent(icon).image;
                const float iconSize=18, labelHeight=16;
                float top=rect.y+(rect.height-iconSize-labelHeight)*.5f;
                if(image)GUI.DrawTexture(new Rect(rect.center.x-iconSize*.5f,top,iconSize,iconSize),image,ScaleMode.ScaleToFit);
                var label=new GUIStyle(EditorStyles.label){
                    alignment=TextAnchor.MiddleCenter,fontSize=10,
                    padding=new RectOffset(),clipping=TextClipping.Clip
                };
                GUI.Label(new Rect(rect.x+2,top+iconSize,rect.width-4,labelHeight),title,label);
            }
            return click;
        }
        static Texture2D tabCorners;
        static void DrawRoundedTab(Rect rect,Color color){
            if(!tabCorners){
                const int size=24;
                tabCorners=new Texture2D(size,size,TextureFormat.RGBA32,false){
                    hideFlags=HideFlags.HideAndDontSave,filterMode=FilterMode.Bilinear
                };
                var pixels=new Color[size*size];
                for(int y=0;y<size;y++)for(int x=0;x<size;x++){
                    float dx=Mathf.Max(6-(x+.5f),Mathf.Max(0,x+.5f-18));
                    float dy=Mathf.Max(6-(y+.5f),Mathf.Max(0,y+.5f-18));
                    pixels[y*size+x]=new Color(1,1,1,Mathf.Clamp01(6.5f-Mathf.Sqrt(dx*dx+dy*dy)));
                }
                tabCorners.SetPixels(pixels);
                tabCorners.Apply();
                AssemblyReloadEvents.beforeAssemblyReload+=ReleaseTabCorners;
            }
            // Preserve the corner radius at every inspector width.
            float[] xs={rect.x,rect.x+8,rect.xMax-8,rect.xMax};
            float[] ys={rect.y,rect.y+8,rect.yMax-8,rect.yMax};
            float[] uv={0,8f/24,16f/24,1};
            var old=GUI.color;
            GUI.color=color;
            for(int y=0;y<3;y++)for(int x=0;x<3;x++)
                GUI.DrawTextureWithTexCoords(
                    new Rect(xs[x],ys[y],xs[x+1]-xs[x],ys[y+1]-ys[y]),tabCorners,
                    new Rect(uv[x],uv[2-y],uv[x+1]-uv[x],uv[3-y]-uv[2-y]));
            GUI.color=old;
        }
        static void ReleaseTabCorners(){
            if(tabCorners)DestroyImmediate(tabCorners);
            tabCorners=null;
            AssemblyReloadEvents.beforeAssemblyReload-=ReleaseTabCorners;
        }
        void Submenu(ref int index,string[] labels){
            // Wrap at a readable minimum size as the inspector is resized.
            const float minimumSide=64, gap=4;
            float available=Mathf.Max(minimumSide,panelWidth-12);
            int columns=Mathf.Clamp(Mathf.FloorToInt((available+gap)/(minimumSide+gap)),1,labels.Length);
            float side=Mathf.Min(76,(available-gap*(columns-1))/columns);
            using(new EditorGUILayout.VerticalScope()){
                for(int first=0;first<labels.Length;first+=columns){
                    using(new EditorGUILayout.HorizontalScope()){
                        int last=Mathf.Min(first+columns,labels.Length);
                        for(int i=first;i<last;i++){
                            if(i>first)GUILayout.Space(gap);
                            string icon=labels==RoadTabs?RoadIcons[i]:CategoryIcons[i];
                            if(TabIcon(labels[i],icon,index==i,side,side)&&index!=i){
                                GUI.FocusControl(null);index=i;scroll=Vector2.zero;GUIUtility.ExitGUI();
                            }
                        }
                        GUILayout.FlexibleSpace();
                    }
                }
            }
            GUILayout.Label(labels[index],EditorStyles.boldLabel);
        }
        static readonly string[] RoadIcons={"Grid Icon","ScaleTool","Settings"};
        static readonly string[] CategoryIcons={"Prefab Icon","Folder Icon","GameObject Icon","Settings","Terrain Icon"};

        int IntCard(string title,int value,int min,int max)=>Mathf.RoundToInt(Card(title,value,min,max,true));
        float Card(string title,float value,float min,float max,bool integer=false){
            var frame=EditorGUILayout.GetControlRect(false,88);
            var aid=new Rect(frame.xMax-80,frame.y+8,72,72);
            var left=new Rect(frame.x+10,frame.center.y-22,frame.width-101,19);
            EditorGUI.LabelField(left,title,EditorStyles.boldLabel);
            left.y+=25;
            value=integer?EditorGUI.IntSlider(left,(int)value,(int)min,(int)max):EditorGUI.Slider(left,value,min,max);
            if(Event.current.type==EventType.Repaint){
                var green=new Color(.28f,.77f,.48f);
                EditorGUI.DrawRect(new Rect(frame.x,frame.y,frame.width,1),green);
                EditorGUI.DrawRect(new Rect(frame.x,frame.yMax-1,frame.width,1),green);
                EditorGUI.DrawRect(new Rect(frame.x,frame.y,1,frame.height),green);
                EditorGUI.DrawRect(new Rect(frame.xMax-1,frame.y,1,frame.height),green);
                Diagram(aid,title,Mathf.InverseLerp(min,max,value),value);
            }
            return value;
        }

        void Diagram(Rect box,string title,float t,float value){
            GUI.BeginGroup(box);
            EditorGUI.DrawRect(new Rect(0,0,72,72),new Color(.08f,.16f,.15f));
            var colour=tab==12?new Color(.23f,.66f,.92f):tab!=1?new Color(.52f,.84f,.6f):
                roadTab!=0?new Color(.4f,.74f,1):title.StartsWith("A-road")?new Color(1,.52f,.19f):
                title.StartsWith("Yellow")||title.Contains("bearing")||title.StartsWith("Secondary")?new Color(1,.84f,.29f):new Color(.4f,.74f,1);
            var old=Handles.color;
            void Line(Vector2 a,Vector2 b,float width,Color c){
                Handles.color=c;
                Handles.DrawAAPolyLine(width,new Vector3[]{a,b});
            }
            if((tab==1||tab==14&&v6Experiment)&&V6CountDiagram(title,Mathf.RoundToInt(value))){}
            else if(tab==12){
                for(int y=0;y<72;y++){
                    float x=36+Mathf.Sin(y*.09f)*(title.StartsWith("Meander")?t*19:7);
                    float w=title.StartsWith("River")?value:14;
                    float bank=title.StartsWith("Bank")?value:3;
                    EditorGUI.DrawRect(new Rect(x-w/2-bank,y,w+2*bank,1),new Color(.44f,.69f,.36f));
                    EditorGUI.DrawRect(new Rect(x-w/2,y,w,1),colour);
                }
            }else if(title.Contains("curvature")||title=="Count"){
                int n=title=="Count"?(int)value:1;
                for(int k=0;k<n;k++){
                    float y=72f*(k+1)/(n+1);
                    var p=new Vector2(2,y);
                    for(int x=3;x<=70;x+=2){
                        var q=new Vector2(x,y+Mathf.Sin((x-2)*.09f)*(n==1?t*22:4));
                        Line(p,q,4,colour);p=q;
                    }
                }
            }else if(title.Contains("bearing")||title.Contains("Rotation")){
                Line(new Vector2(3,57),new Vector2(69,57),4,Color.gray);
                float a=value*Mathf.Deg2Rad;
                Line(new Vector2(36,57),new Vector2(36,57)+new Vector2(Mathf.Cos(a),-Mathf.Sin(a))*32,4,colour);
            }else if(title.StartsWith("Estate Plot Clearance")){
                float gap=2+14*t;
                var green=new Color(.52f,.84f,.6f);
                EditorGUI.DrawRect(new Rect(5,12,31-gap,48),green);
                EditorGUI.DrawRect(new Rect(36+gap,12,31-gap,48),green);
                Line(new Vector2(36-gap,36),new Vector2(36+gap,36),2,Color.white);
            }else if(title.Contains("Spacing")||title.Contains("Separation")||title.Contains("Setback")){
                float gap=5+21*t;
                for(int sign=-1;sign<=1;sign+=2)
                    Line(new Vector2(36+sign*gap,5),new Vector2(36+sign*gap,67),7,colour);
                Line(new Vector2(36-gap,36),new Vector2(36+gap,36),2,Color.white);
            }else if(title.Contains("size")||title.Contains("radius")||title.Contains("depth")){
                float side=14+46*t;
                EditorGUI.DrawRect(new Rect(36-side/2,36-side/2,side,side),colour);
            }else if(title.Contains("rounding")){
                float radius=2+28*t;
                Line(new Vector2(8,0),new Vector2(8,62-radius),6,colour);
                Line(new Vector2(8+radius,62),new Vector2(72,62),6,colour);
                var centre=new Vector2(8+radius,62-radius);
                Vector2 Arc(float a)=>centre+radius*new Vector2(-Mathf.Cos(a),Mathf.Sin(a));
                for(int i=0;i<16;i++)Line(Arc(i*Mathf.PI/32),Arc((i+1)*Mathf.PI/32),6,colour);
            }else if(tab==1&&roadTab==1){
                Line(new Vector2(36,0),new Vector2(36,72),26,Color.gray);
                Line(new Vector2(36,0),new Vector2(36,72),6+18*t,colour);
            }else{
                Line(new Vector2(4,58),new Vector2(68,58),5,Color.gray);
                bool count=title.Contains("stations")||title.Contains("budget")||title.Contains("sites");
                int n=count?(int)value:title.Contains("%")||title.Contains("density")?Mathf.RoundToInt(t*6):3;
                for(int i=0;i<n;i++){
                    float x=36+(i-(n-1)*.5f)*(n>3?62f/n:14+10*t);
                    Line(new Vector2(x,56),new Vector2(x,45-38*t),Mathf.Min(5,48f/n),colour);
                }
            }
            Handles.color=old;
            GUI.EndGroup();
        }

        void Inspector()
        {
                GUILayout.Space(10);
                GUILayout.Label($"Seed {plan.rules.seed}   /   Chunk {selected+1}   ({selected%Across}, {selected/Across})", EditorStyles.boldLabel);

                if (plan.routes!=null && plan.routes.Length>0)
                {
                    int main=0,secondary=0,links=0;
                    foreach (var road in plan.routes)
                        if (road.use==Use.Arterial) main++;
                        else if (road.use==Use.Secondary) secondary++;
                        else if (road.use==Use.Link) links++;
                    GUILayout.Label($"{main} main   /   {secondary} secondary   /   {links} B   /   {plan.routes.Length-main-secondary-links} local");
                    GUILayout.Label($"{plan.plots.Length:N0} plots   /   {plan.districts.Length} districts");
                    labels=GUILayout.Toggle(labels,"District labels");
                    EditorGUI.BeginChangeCheck();
                    boundaries=GUILayout.Toggle(boundaries,"Plot boundaries");
                    if(plan.localEstates){
                        GUILayout.Label($"Plot coverage {100*plan.estatePlotArea/Mathf.Max(1,plan.estateDryArea):F1}% · overlaps {plan.estateOverlaps}");
                        GUILayout.Label($"Yellow frontage {plan.yellowFilled:F0} / {plan.yellowLength:F0} m");
                        landOverlay=GUILayout.Toggle(landOverlay,"Land use and road hierarchy");
                        groupOverlay=GUILayout.Toggle(groupOverlay,"Residential groups");
                        estateOverlay=GUILayout.Toggle(estateOverlay,"Estate outlines and hover");
                        if(!string.IsNullOrEmpty(plan.layoutNotice))EditorGUILayout.HelpBox(plan.layoutNotice,MessageType.Warning);
                    }
                    if(baked&&baked.plan==plan&&settings.stage==3){
                        GUILayout.Label("Preview layers",EditorStyles.miniBoldLabel);
                        roadsOnly=!GUILayout.Toggle(!roadsOnly,"Building footprints");
                        ToggleLayer(4,"Surface colours");
                        ToggleLayer(5,"Decals • selected chunk");
                        ToggleLayer(6,"Trees");
                        ToggleLayer(7,"Streetlamps and coverage");
                    }else roadsOnly=GUILayout.Toggle(roadsOnly,"Roads only");
                    if (EditorGUI.EndChangeCheck() && preview) DestroyImmediate(preview);
                }
                else EditorGUILayout.HelpBox("Legacy cell plan. Generate to try the new layouts.",MessageType.Info);
                grid=GUILayout.Toggle(grid,"125 m chunk boundaries");
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("−")) zoom=Mathf.Max(1,zoom/1.5f);
                    if (GUILayout.Button("Fit")) zoom=1;
                    if (GUILayout.Button("+")) zoom=Mathf.Min(16,zoom*1.5f);
                    if (GUILayout.Button("Zoom to chunk"))
                    {
                        zoom=Across;
                        focus=new Vector2(selected%Across+.5f,selected/Across+.5f)/Across;
                    }
                }
                GUILayout.Label("Wheel to zoom   •   Drag to pan   •   Click to inspect");
                var counts = new int[Palette.Length];
                foreach (byte v in plan.chunks[selected].cells) counts[v]++;
                for (int i=0;i<counts.Length;i++)
                {
                    var line = EditorGUILayout.GetControlRect();
                    EditorGUI.DrawRect(new Rect(line.x,line.y+2,14,14),Palette[i]);
                    line.xMin += 22;
                    EditorGUI.LabelField(line, ((Use)i).ToString(), (100f*counts[i]/(Cells*Cells)).ToString("0.0")+"%");
                }

            }
        [SerializeField] int layerPreview;

        bool VisibleLayer(int page)=>baked&&baked.plan==plan&&settings.stage==3&&
            (layerPreview&(1<<page))!=0;
        void ToggleLayer(int page,string label){
            int bit=1<<page;
            if(GUILayout.Toggle((layerPreview&bit)!=0,label))layerPreview|=bit;
            else layerPreview&=~bit;
        }
        static Color32 SurfaceColour(UrbanSurfaceDefinition surface,Color fallback)=>
            surface?surface.placeholder:fallback;

        void SurfacePreview(Color32[] pixels){
            var lib=setup.surfaces;
            foreach(var row in baked.rows)
            for(int j=0;j<row.count;j++){
                var plot=TownshipConstruction.Member(row,j);
                var t=plot.template;
                void Paint(int x,int y,Color32 colour){
                    var p=row.origin+row.right*(x+.5f)+row.Away*(y+.5f);
                    if(p.x>=0&&p.y>=0&&p.x<Size&&p.y<Size)pixels[(int)p.y*Size+(int)p.x]=colour;
                }
                if(t.category==BuildingCategory.Shop||t.category==BuildingCategory.Industrial)
                    for(int y=0;y<plot.depth;y++)for(int x=0;x<plot.width;x++)
                        Paint(plot.front.x+x,y,SurfaceColour(lib.concrete,Color.gray));
                foreach(var item in t.placements){
                    if(item==null||!item.piece||item.piece.layer!=BuildingLayer.Ground)continue;
                    var cell=UrbanSurfaceConnections.WorldCell(plot,t,item.x,item.y);
                    var tint=SurfaceColour(lib.PlotSurface(item.piece),item.piece.placeholderColor);
                    var mat=item.groundMaterial;
                    if(mat&&mat.HasProperty("_BaseColor"))tint=mat.GetColor("_BaseColor");
                    else if(mat&&mat.HasProperty("_Color"))tint=mat.GetColor("_Color");
                    tint.a=255;
                    Paint(cell.x,cell.y,tint);
                }
            }
        }

        void PlacementPreview(Color32[] pixels,int layer){
            void Disc(Vector2 p,float radius,Color32 colour){
                int r=Mathf.CeilToInt(radius);
                for(int y=(int)p.y-r;y<=(int)p.y+r;y++)
                for(int x=(int)p.x-r;x<=(int)p.x+r;x++){
                    if((uint)x>=Size||(uint)y>=Size||(new Vector2(x+.5f,y+.5f)-p).sqrMagnitude>radius*radius)continue;
                    int k=y*Size+x;
                    pixels[k]=colour.a==255?colour:Color.Lerp(pixels[k],new Color(1,.59f,.12f),colour.a/255f);
                }
            }
            if(layer==5){
                var origin=baked.Origin(selected);
                var geo=new TownshipRoadGeometry(plan,baked.slices[selected].routes.ToArray(),origin);
                var chunk=new TownshipChunk(plan.rules.seed,selected,Across);
                geo.Rasterize(chunk);
                foreach(var mark in TownshipRoadDecals.Plan(chunk,geo,setup.surfaces))
                    Disc(origin+mark.center,1.1f,new Color32(255,72,170,255));
                return;
            }
            // Refresh writes only to scratch slices. Reuse the resolved rows and road indices.
            var scratch=CreateInstance<TownshipBake>();
            try{
                scratch.plan=plan;scratch.rows=baked.rows;scratch.settings=setup;
                scratch.slices=Array.ConvertAll(baked.slices,s=>new TownshipBake.Slice{routes=s.routes});
                new TownshipPlanner(plan.rules).Refresh(scratch,layer-3);
                for(int i=0;i<scratch.slices.Length;i++){
                    var slice=scratch.slices[i];
                    foreach(var tree in slice.trees)
                        Disc(scratch.Origin(i)+(Vector2)tree.cell+Vector2.one*.5f,2,new Color32(116,248,96,255));
                    foreach(var lamp in slice.lamps){
                        if(setup.intensity>0)Disc(lamp.point+lamp.inward*1.12f,(setup.lampHeight-.22f)*Mathf.Tan(55*Mathf.Deg2Rad),new Color32(255,150,32,110));
                        Disc(lamp.point,2,new Color32(255,251,185,255));
                    }
                }
            }finally{DestroyImmediate(scratch);}
        }

        void Bake()
        {
            bool legacy=plan.routes==null || plan.routes.Length==0;
            int n=legacy ? Width : Size;
            var pixels=new Color32[n*n];
            if (legacy)
            {
                for (int i=0;i<pixels.Length;i++) pixels[i]=Palette[(int)plan.At(i%n,i/n)];
            }
            else
            {
                bool surfaces=VisibleLayer(4);
                var ground=surfaces?SurfaceColour(setup.surfaces.grass,Palette[0]):Palette[0];
                for (int i=0;i<pixels.Length;i++) pixels[i]=ground;
                if(plan.river?.Active==true)
                for(int y=0;y<n;y++)
                {
                    var banks=plan.river.Banks(y+.5f);
                    for(int x=(int)banks.x;x<banks.y;x++)pixels[y*n+x]=new Color32(67,121,112,255);
                }
                var colours=PlotColours();
                int lotIndex=0;
                if(surfaces)SurfacePreview(pixels);
                if (!roadsOnly)
                foreach (var lot in plan.plots)
                {
                    var tint=lotIndex<colours.Count?colours[lotIndex]:Palette[(int)lot.use];
                    if(plan.localEstates&&landOverlay)tint=ZoneColour(lot.use);
                    if(plan.localEstates&&groupOverlay&&lot.use==Use.Housing)tint=GroupColour(plan.placements[lotIndex].group);
                    lotIndex++;
                    Color32 garden=Color.Lerp(Palette[0],tint,.19f);
                    Color32 line=Color.Lerp(Palette[0],tint,.42f);
                    float w=lot.frontage*.5f, h=lot.depth*.5f;
                    int span=Mathf.CeilToInt(Mathf.Sqrt(w*w+h*h))+1;
                    var normal=new Vector2(-lot.along.y,lot.along.x);
                    for (int y=(int)lot.centre.y-span;y<=(int)lot.centre.y+span;y++)
                    for (int x=(int)lot.centre.x-span;x<=(int)lot.centre.x+span;x++)
                    {
                        if ((uint)x>=Size || (uint)y>=Size) continue;
                        var delta=new Vector2(x+.5f,y+.5f)-lot.centre;
                        float a=Mathf.Abs(Vector2.Dot(delta,lot.along)), b=Mathf.Abs(Vector2.Dot(delta,normal));
                        if (a>w || b>h) continue;
                        int pixel=y*Size+x;
                        if(a<w*.78f && b<h*.48f) pixels[pixel]=tint;
                        else if(boundaries && (a>w-.9f || b>h-.9f))pixels[pixel]=line;
                        else if(!surfaces)pixels[pixel]=garden;
                    }
                }
                for (int pass=1;pass>=0;pass--)
                for (int k=plan.routes.Length-1;k>=0;k--)
                {
                    var road=plan.routes[k];
                    float radius=TownshipPlan.Asphalt(plan.rules,road.use)*.5f+pass*plan.rules.pavement;
                    int span=Mathf.CeilToInt(radius);
                    var colour=pass==1 ? new Color32(8,18,21,255) : Palette[(int)road.use];
                    if(surfaces)colour=SurfaceColour(pass==1?setup.surfaces.pavement:setup.surfaces.asphalt,colour);
                    if(plan.localEstates&&landOverlay&&pass==0)
                        colour=road.use==Use.Local?new Color32(172,176,175,255):Palette[(int)road.use];
                    for (int i=1;i<road.points.Length;i++)
                    for (int j=0;j<=4;j++)
                    {
                        var p=Vector2.Lerp(road.points[i-1],road.points[i],j*.25f);
                        for (int y=(int)p.y-span;y<=(int)p.y+span;y++)
                        for (int x=(int)p.x-span;x<=(int)p.x+span;x++)
                            if ((uint)x<Size && (uint)y<Size && (new Vector2(x+.5f,y+.5f)-p).sqrMagnitude<=radius*radius)
                                pixels[y*Size+x]=colour;
                    }
                }
            }
            // Composite translucent coverage first so points remain legible.
            if(!legacy)for(int layer=7;layer>=5;layer--)
                if(VisibleLayer(layer))PlacementPreview(pixels,layer);
            preview=new Texture2D(n,n,TextureFormat.RGBA32,!legacy)
                {filterMode=legacy ? FilterMode.Point : FilterMode.Trilinear,hideFlags=HideFlags.HideAndDontSave};
            preview.SetPixels32(pixels);
            preview.Apply(!legacy,true);
        }

        void Map(Rect rect)
        {
            float size=rect.width;
            GUI.BeginGroup(rect);
            var bounds=new Rect(0,0,size,size);
            var e=Event.current;
            bool partial=ReplayPartial;
            var offset=e.mousePosition/size-new Vector2(.5f,.5f);
            offset.y=-offset.y;
            if (GUIUtility.hotControl==0 && bounds.Contains(e.mousePosition))
            {
                if (e.type==EventType.ScrollWheel)
                {
                    float old=zoom;
                    zoom=Mathf.Clamp(old*Mathf.Pow(1.15f,-e.delta.y),1,16);
                    focus+=offset*(1/old-1/zoom);
                    e.Use();
                }
                else if (e.type==EventType.MouseDrag)
                {
                    focus+=new Vector2(-e.delta.x,e.delta.y)/(size*zoom);
                    e.Use();
                }
                else if (e.type==EventType.MouseDown && e.button==0)
                {
                    if(tab==3&&!partial) InspectBuilding((focus+offset/zoom)*Size);
                    var p=(focus+offset/zoom)*Across;
                    int oldSelection=selected;
                    selected=Mathf.Clamp((int)p.x,0,Across-1)+Across*Mathf.Clamp((int)p.y,0,Across-1);
                    if(VisibleLayer(5)&&oldSelection!=selected){
                        DestroyImmediate(preview);
                        e.Use();GUI.EndGroup();return;
                    }
                    GUI.changed=true;
                    e.Use();
                }
                if (e.type==EventType.Used && EditorWindow.focusedWindow) EditorWindow.focusedWindow.Repaint();
            }
            float half=.5f/zoom;
            focus=new Vector2(Mathf.Clamp(focus.x,half,1-half),Mathf.Clamp(focus.y,half,1-half));
            var texture=partial?ReplayMapTexture():preview;
            if(texture)GUI.DrawTextureWithTexCoords(bounds,texture,new Rect(focus.x-half,focus.y-half,2*half,2*half));
            Vector2 ScreenPoint(float x,float y) => new Vector2((x-focus.x+half)*size*zoom,(focus.y+half-y)*size*zoom);
            if(!partial&&plan.localEstates&&estateOverlay&&plan.areas!=null){
                if(bounds.Contains(e.mousePosition)&&EditorWindow.mouseOverWindow){
                    EditorWindow.mouseOverWindow.wantsMouseMove=true;
                    if(e.type==EventType.MouseMove)EditorWindow.mouseOverWindow.Repaint();
                }
                if(e.type==EventType.Repaint){
                    var world=(focus+offset/zoom)*Size;
                    var oldColour=Handles.color;
                    string hover=null;
                    foreach(var area in plan.areas){
                        Handles.color=groupOverlay&&area.group>=0?GroupColour(area.group):Color.white;
                        bool inside=false;
                        for(int i=1;i<area.edges.Length;i+=2){
                            var a=area.edges[i-1];var b=area.edges[i];
                            Handles.DrawAAPolyLine(1.5f,ScreenPoint(a.x/Size,a.y/Size),ScreenPoint(b.x/Size,b.y/Size));
                            if((a.y>world.y)!=(b.y>world.y)&&world.x<a.x+(world.y-a.y)*(b.x-a.x)/(b.y-a.y))inside=!inside;
                        }
                        if(inside)hover=$"{area.title} · {area.use} · {area.count} plots";
                    }
                    Handles.color=oldColour;
                    if(hover!=null&&bounds.Contains(e.mousePosition))GUI.Box(new Rect(4,size-28,size-8,24),hover);
                }
            }
            if(plan.localEstates&&plan.routes!=null&&layoutHint!=null&&e.type==EventType.Repaint&&(tab==1||tab==2)){
                var old=Handles.color;Handles.color=new Color(1,.94f,.25f,.8f);
                Vector2 Project(Vector2 p)=>ScreenPoint(p.x/Size,p.y/Size);
                if(hintTier>=1&&hintTier<=4)foreach(var road in plan.routes){
                    int tier=road.use==Use.Arterial?3:road.use==Use.Secondary?2:road.use==Use.Link?1:4;
                    if(tier!=hintTier)continue;
                    Handles.DrawAAPolyLine(2.5f,Array.ConvertAll(road.points,p=>(Vector3)Project(p)));
                    if(tier==2&&layoutHint.StartsWith("Spacing")){
                        float closest=float.PositiveInfinity;
                        Vector2 from=road.points[0],to=from;
                        foreach(var neighbour in plan.routes){
                            if(neighbour==road||neighbour.use!=Use.Secondary)continue;
                            var d=neighbour.points[0]-from;
                            if(d.sqrMagnitude<.01f||d.sqrMagnitude>=closest)continue;
                            closest=d.sqrMagnitude;to=neighbour.points[0];
                        }
                        if(closest<float.PositiveInfinity){
                            Handles.DrawDottedLine(Project(from),Project(to),4);
                            var mid=Project((from+to)*.5f);
                            GUI.Box(new Rect(mid.x-32,mid.y-10,64,20),$"{(to-from).magnitude:F0} m");
                        }
                    }
                }
                if(hintTier>=5||layoutHint.StartsWith("Setback"))foreach(var lot in plan.plots){
                    if(hintTier==5&&lot.use!=Use.Shops||hintTier==6&&lot.use!=Use.Industry||
                        hintTier==4&&plan.routes[lot.route].use!=Use.Local)continue;
                    var normal=new Vector2(-lot.along.y,lot.along.x);
                    var front=lot.centre-normal*(lot.depth*.5f);
                    if(hintTier==4)Handles.DrawAAPolyLine(2,Project(front),Project(front-normal*plan.rules.local.tileSetback));
                    else Handles.DrawAAPolyLine(2,Project(front-lot.along*lot.frontage*.5f),Project(front+lot.along*lot.frontage*.5f));
                }
                Handles.color=old;
                var help=new Rect(6,6,size-12,46);
                EditorGUI.DrawRect(help,new Color(.03f,.09f,.08f,.97f));
                GUI.Label(help,layoutHint,new GUIStyle(EditorStyles.whiteLabel){wordWrap=true});
            }
            if (grid || tab==9)
            {
                float step=size*zoom/Across;
                var origin=ScreenPoint((selected%Across)/(float)Across,(selected/Across+1)/(float)Across);
                EditorGUI.DrawRect(new Rect(origin.x,origin.y,step,step),new Color(1,1,1,.14f));
                for (int i=1;i<Across;i++)
                {
                    var p=ScreenPoint(i/(float)Across,i/(float)Across);
                    EditorGUI.DrawRect(new Rect(p.x,0,1,size),Color.black);
                    EditorGUI.DrawRect(new Rect(0,p.y,size,1),Color.black);
                }
            }
            if (!partial && labels && plan.districts!=null)
            {
                int shops=0, works=0;
                foreach (var district in plan.districts)
                {
                    var p=ScreenPoint(district.centre.x/Size,district.centre.y/Size);
                    string name=district.use==Use.Shops ? (++shops==1 ? "High Street" : "Local shops "+shops) : "Trading estate "+(++works);
                    var box=new Rect(p.x-53,p.y-10,106,20);
                    EditorGUI.DrawRect(box,new Color(.03f,.08f,.09f,.9f));
                    GUI.Label(box,name,EditorStyles.whiteMiniLabel);
                }
            }
            if(tab==9)
            {
                var region=TownshipPlan.Window(selected,radius,Across);
                var tl=ScreenPoint(region.xMin/(float)Across,region.yMax/(float)Across);
                var br=ScreenPoint(region.xMax/(float)Across,region.yMin/(float)Across);
                var dark=new Color(.015f,.03f,.04f,shade);
                EditorGUI.DrawRect(new Rect(0,0,size,Mathf.Max(0,tl.y)),dark);
                EditorGUI.DrawRect(new Rect(0,br.y,size,Mathf.Max(0,size-br.y)),dark);
                EditorGUI.DrawRect(new Rect(0,tl.y,Mathf.Max(0,tl.x),br.y-tl.y),dark);
                EditorGUI.DrawRect(new Rect(br.x,tl.y,Mathf.Max(0,size-br.x),br.y-tl.y),dark);
                var edge=new Color(1,.75f,.35f);
                foreach(float y in new[]{tl.y,br.y}) EditorGUI.DrawRect(new Rect(tl.x,y,br.x-tl.x,2),edge);
                foreach(float x in new[]{tl.x,br.x}) EditorGUI.DrawRect(new Rect(x,tl.y,2,br.y-tl.y),edge);
                var middle=ScreenPoint((selected%Across+.5f)/Across,(selected/Across+.5f)/Across);
                EditorGUI.DrawRect(new Rect(middle.x-4,middle.y-4,8,8),edge);
            }
            if(!partial&&tab==3 && !roadsOnly && inspectedPlot>=0 && inspectedPlot<plotTemplates.Count)
            {
                var lot=plan.plots[inspectedPlot];
                var template=plotTemplates[inspectedPlot];
                if(template)
                {
                    var centre=ScreenPoint(lot.centre.x/Size,lot.centre.y/Size);
                    if(bounds.Contains(centre))
                    {
                        string caption=Title(template)+"  •  "+lot.frontage+" × "+lot.depth+" m";
                        float w=Mathf.Min(size,EditorStyles.boldLabel.CalcSize(new GUIContent(caption)).x+24);
                        var box=new Rect(Mathf.Clamp(centre.x-w*.5f,0,size-w),Mathf.Max(0,centre.y-36),w,24);
                        EditorGUI.DrawRect(new Rect(centre.x-3,centre.y-3,6,6),Color.white);
                        EditorGUI.DrawRect(box,new Color(.05f,.07f,.09f,.96f));
                        EditorGUI.DrawRect(new Rect(box.x,box.y,5,24),Shade(template));
                        GUI.Label(new Rect(box.x+10,box.y+3,w-10,18),caption,EditorStyles.whiteLabel);
                    }
                }
            }
            if(tab==11 && e.type==EventType.Repaint)DrawBoundaryLab(bounds,p=>ScreenPoint(p.x/Size,p.y/Size));
            if(ReplayAvailable)DrawReplayRejections(bounds,p=>ScreenPoint(p.x/mockupReplay.size,p.y/mockupReplay.size));
            float metres=zoom>5 ? 25 : 100;
            EditorGUI.DrawRect(new Rect(12,size-13,size*zoom*metres/(partial?mockupReplay.size:Size),2),Color.white);
            GUI.Label(new Rect(12,size-32,65,18),metres+" m",EditorStyles.whiteMiniLabel);
            GUI.EndGroup();
        }
    }
}
