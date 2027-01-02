using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Aftermath.Prototype
{
    [Serializable] public sealed class SavedTown
    {
        public SurfaceWeather surfaces;
        public int version=4,seed,minute,layoutHash,initialZombies,zombieKills,chunkX,chunkY;public string settingsJson;public WeatherKind weather;public float temperature,rain,wind;
        public List<BuildingState> buildings;public List<RegionState> regions;public List<SurvivorState> survivors;public List<ZombieRecord> zombies;public List<SimulationEvent> events;
    }
    [DisallowMultipleComponent]
    public sealed partial class AftermathGame : MonoBehaviour
    {
        public SandboxSettings preset;
        public UrbanWorldProfile urbanProfile;
        public GameObject editorPreview; // persistent baked scene geometry
        public UrbanBakedChunk bakedChunk;
        public Camera gameplayCamera;
        [Header("Character visuals (3D)")]
        public bool showZombieMarkers;
        public bool showSurvivorNames=true;
        public CharacterLibrary characterLibrary;
        [Min(0)] public float autosaveSeconds=120;
        [Header("Observation HUD portraits (optional)")]
        public Texture2D maleSurvivorPortrait;
        public Texture2D femaleSurvivorPortrait;
        [Tooltip("Shared survivor controller, AC_Humanoid (1D Locomotion blend tree, Float Speed in m/s).")]
        public RuntimeAnimatorController humanoidController;
        [Header("Female survivor (3D)")]
        [Tooltip("Assign the imported Danni FBX or a visual prefab with a valid Humanoid Avatar.")]
        public GameObject femaleSurvivorModel;
        [Min(.01f)] public float femaleModelScale=1f;
        [Tooltip("Rotate the model if its forward axis does not match Unity +Z.")]
        public float femaleModelYawOffset;
        public float femaleFootHeightOffset=.002f;
        [Tooltip("Speed of the final motion in the blend tree. Above it, playback cadence increases.")]
        [Min(.1f)] public float femaleJogReferenceSpeed=2.15f;
        [Header("Male survivor (3D)")]
        [Tooltip("Assign the imported Luke FBX or a visual prefab with a valid Humanoid Avatar.")]
        public GameObject maleSurvivorModel;
        [Min(.01f)] public float maleModelScale=1f;
        [Tooltip("Rotate the model if its forward axis does not match Unity +Z.")]
        public float maleModelYawOffset;
        public float maleFootHeightOffset=.002f;
        [Tooltip("Speed of the final motion in the survivor blend tree.")]
        [Min(.1f)] public float maleJogReferenceSpeed=2.15f;
        [Header("Zombie (3D)")]
        [Tooltip("Assign the imported zombie FBX or a visual prefab with a valid Humanoid Avatar.")]
        public GameObject zombieModel;
        [Tooltip("Assign AC_Zombie (Float Speed in m/s). AC_Humanoid can be used for temporary locomotion tests.")]
        public RuntimeAnimatorController zombieController;
        [Min(.01f)] public float zombieModelScale=1f;
        [Tooltip("Rotate the model if its forward axis does not match Unity +Z.")]
        public float zombieModelYawOffset;
        public float zombieFootHeightOffset=.002f;
        [Tooltip("Speed of the final motion in the zombie blend tree; match its highest threshold.")]
        [Min(.1f)] public float zombieReferenceSpeed=2.15f;
        Town town;WorldSimulation sim;Navigation nav;LocalActors actors;PrototypeView view;SandboxSettings settings;
        Camera cam;AftermathCamera cameraRig;GameObject worldRoot;SurvivorActor selected;BuildingState selectedBuilding;
        Vector2 cameraTarget { get=>cameraRig.Target; set=>cameraRig.Focus(value); }

        float speed=1,minuteAccumulator,paintTimer;bool ready,showRegions,placingFire;bool showPaths=true;
        string status="",seedText="42017";Vector2 sidebarScroll,logScroll,survivorScroll;int lastWidth,lastHeight;
        Texture2D white,avatarFallback;GUIStyle header,small,button,barLabel,avatarName;Rect mapRect;
        bool showMenu=true,showColony=true,showSurvivors=true,showLog=true,showInspector,showSandbox,hideHud,colonyDropdown,allSurvivors=true,manualOrders;
        Vector2 menuPosition,menuDragOffset;bool menuPositioned,draggingMenu;
        Rect logRect;bool logPositioned,draggingLog,resizingLog;Vector2 logDragOffset;
        readonly List<GUIContent> hudLogEntries=new List<GUIContent>();
        IReadOnlyList<SimulationEvent> hudHistory;
        SimulationEvent hudHistoryFirst,hudHistoryLast;
        int hudHistoryCount=-1;
        bool logGeometryDirty=true;
        float logLayoutWidth=-1,logLayoutHeight=-1,logContentWidth,logContentHeight,olderButtonY,olderButtonHeight,statusMeasureWidth=-1,statusHeight;
        readonly List<float> logOffsets=new List<float>(),logHeights=new List<float>();
        readonly GUIContent logStatusContent=new GUIContent();
        static readonly GUIContent EmptyEvents=new GUIContent("No recorded events yet."),OlderEvents=new GUIContent("Show 100 older events");
        static readonly Unity.Profiling.ProfilerMarker HudLogMarker=new Unity.Profiling.ProfilerMarker("Aftermath.HUD.LogRefresh");
        static readonly Unity.Profiling.ProfilerMarker HudDrawMarker=new Unity.Profiling.ProfilerMarker("Aftermath.HUD.Draw");
        // Value-keyed labels: avoid interpolation/boxing for unchanged UI
        // state on Layout, Repaint and input events.
        sealed class HudLabel<T>{
            T value;string text;
            public string Get(T next,Func<T,string> format){
                if(text==null||!EqualityComparer<T>.Default.Equals(value,next)){value=next;text=format(next);}
                return text;
            }
        }
        readonly HudLabel<(int,string)> clockLabel=new();
        readonly HudLabel<(WeatherKind,int)> weatherLabel=new();
        readonly HudLabel<string> menuTitle=new(),colonyTitle=new(),colonyDropTitle=new(),logTitle=new();
        readonly HudLabel<(bool,int)> survivorTitle=new();
        readonly HudLabel<(int,int,int)> foodLabel=new();
        readonly HudLabel<(int,int)> materialsLabel=new(),infectedLabel=new();
        readonly HudLabel<(int,int,int,int)> populationLabel=new();
        int populationHudFrame=-1,hudLiving,hudZombies;
        readonly HudLabel<(string,Activity)> occupationLabel=new();
        readonly HudLabel<(int,int,int)> carryingLabel=new();
        readonly HudLabel<(float,float,int)> buildingConditionLabel=new();
        readonly HudLabel<(int,int,int,int,int)> stockLabel=new();
        readonly HudLabel<float> potentialLabel=new();
        readonly HudLabel<int> regionTitle=new(),seedLabel=new();
        readonly HudLabel<(int,int,int)> regionPopulation=new();
        readonly HudLabel<(float,float,float,float,float)> regionServices=new();
        sealed class FixedValueLabel{
            readonly string label,separator,format;
            float previous;string text;
            public FixedValueLabel(string label,string separator,string format){this.label=label;this.separator=separator;this.format=format;}
            public string Get(float v){if(text==null||previous!=v){previous=v;text=label+separator+v.ToString(format);}return text;}
        }
        readonly Dictionary<string,FixedValueLabel> sliderLabels=new(),barLabels=new();
        sealed class AvatarHud{
            public string name;public Activity activity;
            public readonly GUIContent content=new GUIContent("");
        }
        readonly Dictionary<int,AvatarHud> avatars=new();
        static readonly Module[] Modules=(Module[])Enum.GetValues(typeof(Module));
        static readonly string[] ModuleNames=Array.ConvertAll(Modules,m=>m.ToString());
        static readonly string[] SpeedNames={"1x","3x","8x"};
        static readonly GUILayoutOption[] FillWidth={GUILayout.ExpandWidth(true)};
        int historyLimit=100,historyCount,lastHistorySurvivor=-2;bool lastHistoryColony;
        float autosaveTimer;
        string AutosavePath=>SavePath+".autosave";
        CharacterPool Pool(SurvivorState s)=>s.gender==SurvivorGender.Female?CharacterPool.FemaleSurvivor:CharacterPool.MaleSurvivor;
        readonly HashSet<string> warnedAppearances=new HashSet<string>();
        CharacterPoolEntry Character(string id,CharacterPool pool){
            var result=characterLibrary?characterLibrary.Resolve(id,pool):null;
            if(result==null&&!string.IsNullOrEmpty(id)&&warnedAppearances.Add(id))Debug.LogWarning("Aftermath: saved character "+id+" is missing from its pool. Using the scene fallback without changing the saved ID.",this);
            return result;
        }
        string Pick(CharacterPool pool,int id)=>characterLibrary?characterLibrary.Pick(pool,town.seed,id):"";
        GameObject RecordedZombie(ZombieRecord z){
            var c=Character(z.appearanceId,CharacterPool.Zombie);
            return c!=null?view.ZombieHumanoidView(z.position,c.model,c.controller?c.controller:zombieController,c.scale,c.yaw,c.footOffset,c.nativeSpeed>0?c.nativeSpeed:zombieReferenceSpeed)
                :view.ZombieHumanoidView(z.position,zombieModel,zombieController,zombieModelScale,zombieModelYawOffset,zombieFootHeightOffset,zombieReferenceSpeed);
        }
        GameObject RecordedSurvivor(SurvivorState s){
            bool female=s.gender==SurvivorGender.Female;var c=Character(s.appearanceId,Pool(s));
            if(c!=null)return view.SurvivorHumanoidView(s,c.model,c.controller?c.controller:humanoidController,c.scale,c.yaw,c.footOffset,c.nativeSpeed>0?c.nativeSpeed:(female?femaleJogReferenceSpeed:maleJogReferenceSpeed));
            return female?view.SurvivorHumanoidView(s,femaleSurvivorModel,humanoidController,femaleModelScale,femaleModelYawOffset,femaleFootHeightOffset,femaleJogReferenceSpeed)
                :view.SurvivorHumanoidView(s,maleSurvivorModel,humanoidController,maleModelScale,maleModelYawOffset,maleFootHeightOffset,maleJogReferenceSpeed);
        }
        Action pendingHudAction;
        void DeferHud(Action action){pendingHudAction+=action;}
        int uiMouseCapture; // bit per mouse button; retained until release even outside a panel
        const float HudMargin=12f, TopHeight=124f;
        static readonly float[] Speeds={1f,3f,8f};
        static readonly Color PanelColor=new Color(.075f,.09f,.10f,.94f), TitleColor=new Color(.16f,.19f,.20f,.98f), Accent=new Color(.83f,.68f,.43f);
        float HudScale=>Mathf.Min(1f,Mathf.Min(Screen.width/960f,Screen.height/600f));
        float HudWidth=>Screen.width/Mathf.Max(.01f,HudScale);
        float HudHeight=>Screen.height/Mathf.Max(.01f,HudScale);
        string LegacySavePath=>Path.Combine(Application.persistentDataPath,"AftermathPrototype_urban_v154.json");
        string SavePath=>Path.Combine(Application.persistentDataPath,$"Aftermath_{town.seed}_{town.LayoutHash:X8}_0_0.json");
        public Town CurrentTown=>town; public WorldSimulation Simulation=>sim;
        public float AtmosphereSeconds {get;private set;}
        // Render-only fraction of the next minute; simulation continues to step in whole minutes.
        public float VisualMinute=>sim==null?0:sim.minute+Mathf.Clamp01(minuteAccumulator);
        // The supplied scene has no dependencies. If the component was removed, this is a fallback.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)] static void Bootstrap(){if(SceneManager.GetActiveScene().name=="AftermathDemo"&&FindFirstObjectByType<AftermathGame>()==null)new GameObject("Aftermath Game").AddComponent<AftermathGame>();}
        VisibilityDirector visibility;
        SurvivorPresentation presentation;
        bool tracking,selectedXray=true;
        void LateUpdate(){
            if(!ready||Loading)return;
            visibility ??= new VisibilityDirector(cam,town,actors,stream?stream.transform:editorPreview.transform);
            if(selected!=null&&!actors.survivors.Contains(selected))selected=null;
            if(selected!=null&&selected.state.health<=0)tracking=false;
            if(selected==null)tracking=false;
            if(tracking)cameraTarget=selected.state.position;
            visibility.Tick(selected!=null&&selected.state.health>0?selected:null,selectedXray);
            presentation ??= new SurvivorPresentation(cam,actors,worldRoot.transform);
            presentation.Tick(selected,showPaths,showSurvivorNames,hideHud);
        }
        void OnDisable(){if(workshopHUD)workshopHUD.gameObject.SetActive(false);visibility?.Dispose();visibility=null;presentation?.Dispose();presentation=null;}
        internal void OccupiedChunks(HashSet<int> result,int across)
        {
            result.Clear();
            if(!ready || actors==null) return;
            int Axis(float metres)=>Mathf.Clamp(Mathf.FloorToInt(metres/TownshipPlan.ChunkSize),0,across-1);
            foreach(var actor in actors.survivors)
            {
                var state=actor.state;
                if(state.health>0) result.Add(Axis(state.position.y)*across+Axis(state.position.x));
            }
        }
        TownshipStream stream;
        bool Loading=>stream && stream.Loading;
        void Start(){Application.targetFrameRate=60;Application.runInBackground=true;white=new Texture2D(1,1);white.SetPixel(0,0,Color.white);white.Apply();avatarFallback=CreateAvatarFallback();cameraRig=AftermathCamera.Resolve(gameObject,gameplayCamera,out _);cam=cameraRig.ViewCamera;gameplayCamera=cam;settings=preset!=null?Instantiate(preset):ScriptableObject.CreateInstance<SandboxSettings>();if(preset==null){var asset=Resources.Load<SandboxSettings>("AftermathDefault");if(asset!=null){Destroy(settings);settings=Instantiate(asset);}}stream=TownshipStream.Configured();
            if(stream)
            {
                if(editorPreview && !stream.transform.IsChildOf(editorPreview.transform) &&
                    !transform.IsChildOf(editorPreview.transform)) editorPreview.SetActive(false);
                return;
            }
            if(bakedChunk==null||editorPreview==null){Debug.LogError("Aftermath: no baked baseline. Generate it in World Builder before Play.",this);return;}try{settings.seed=bakedChunk.seed;seedText=settings.seed.ToString();NewWorld(settings.seed,null);}catch(Exception ex){Debug.LogException(ex,this);}}
        internal void BeginTownship(TownshipStream source)
        {
            stream=source;
            settings.seed=stream.seed;
            seedText=settings.seed.ToString();
            NewWorld(settings.seed,null);
        }
        void NewWorld(int seed,SavedTown saved){if(!stream && (bakedChunk==null||editorPreview==null||seed!=bakedChunk.seed))throw new InvalidDataException("Generate the requested baseline in World Builder first.");var nextTown=stream?new Town(stream,settings):Town.FromGeometry(settings,bakedChunk.Restore());visibility?.Dispose();visibility=null;presentation?.Dispose();presentation=null;tracking=false;selectedXray=true;ready=false;selected=null;selectedBuilding=null;placingFire=false;manualOrders=false;historyLimit=100;lastHistorySurvivor=-2;hudHistory=null;avatars.Clear();populationHudFrame=-1;autosaveTimer=0;colonyDropdown=false;logScroll=Vector2.zero;survivorScroll=Vector2.zero;if(view!=null)view.Dispose();if(worldRoot!=null){worldRoot.SetActive(false);Destroy(worldRoot);}worldRoot=new GameObject("Aftermath runtime actors");worldRoot.transform.SetParent(transform,false);settings.seed=seed;town=nextTown;sim=new WorldSimulation(town,settings);
            if(saved!=null){if(saved.buildings==null||saved.regions==null||saved.survivors==null||saved.buildings.Count!=town.buildings.Count||saved.regions.Count!=town.regions.Count)throw new InvalidDataException("Save map does not match generated town.");for(int i=0;i<town.buildings.Count;i++){saved.buildings[i].businessName=town.buildings[i].businessName;saved.buildings[i].streetAddress=town.buildings[i].streetAddress;saved.buildings[i].plotOutline=town.buildings[i].plotOutline;town.buildings[i]=saved.buildings[i];if(saved.buildings[i].colony)town.colonyId=i;}for(int i=0;i<town.regions.Count;i++)town.regions[i]=saved.regions[i];sim.minute=saved.minute;sim.weather=saved.weather;sim.temperature=saved.temperature;sim.rain=saved.rain;sim.wind=saved.wind;sim.surfaces=saved.surfaces;town.zombieKills=saved.zombieKills;town.initialZombies=Mathf.Max(saved.initialZombies,sim.ZombieTotal()+town.zombieKills);}
            var taken=new HashSet<string>();
            if(saved?.survivors!=null)foreach(var existing in saved.survivors)taken.Add(existing.appearanceId);
            if(saved?.zombies!=null)foreach(var existing in saved.zombies)taken.Add(existing.appearanceId);
            string Allocate(CharacterPool pool,int id){
                if(!characterLibrary)return "";
                var key=characterLibrary.Pick(pool,seed,id,taken);
                if(!string.IsNullOrEmpty(key))taken.Add(key);
                return key;
            }
            string AllocateSurvivor(SurvivorState state){
                var key=Allocate(Pool(state),state.id);
                if(string.IsNullOrEmpty(key)&&saved==null){
                    var other=state.gender==SurvivorGender.Male?CharacterPool.FemaleSurvivor:CharacterPool.MaleSurvivor;
                    key=Allocate(other,state.id);
                    if(!string.IsNullOrEmpty(key))state.gender=other==CharacterPool.FemaleSurvivor?SurvivorGender.Female:SurvivorGender.Male;
                }
                return key;
            }
            sim.EnablePersistentPopulation(saved?.zombies,id=>Allocate(CharacterPool.Zombie,id),saved!=null&&saved.version==3?saved.zombieKills:0);
            if(saved!=null){
                sim.RestoreHistory(saved.events);
                if(saved.version==3)sim.Note("Legacy save imported. Earlier individual zombie identities and event history were not stored.");
            }
            nav=new Navigation(town);
            if(stream) view=new PrototypeView(worldRoot.transform,stream.palette);
            else {editorPreview.SetActive(true);view=new PrototypeView(town,worldRoot.transform,bakedChunk.palette,bakedChunk.surfaceLibrary,editorPreview.transform);}
            if(string.IsNullOrEmpty(Pick(CharacterPool.FemaleSurvivor,0))&&(femaleSurvivorModel==null||humanoidController==null))Debug.LogWarning("Aftermath: assign Female Survivor Model and Humanoid Controller on Aftermath Game; female survivors will use markers until configured.",this);
            if(string.IsNullOrEmpty(Pick(CharacterPool.MaleSurvivor,0))&&(maleSurvivorModel==null||humanoidController==null))Debug.LogWarning("Aftermath: assign Male Survivor Model and Humanoid Controller on Aftermath Game; male survivors will use markers until configured.",this);
            if(string.IsNullOrEmpty(Pick(CharacterPool.Zombie,0))&&(zombieModel==null||zombieController==null))Debug.LogWarning("Aftermath: assign Zombie Model and Zombie Controller on Aftermath Game; zombies will use markers until configured.",this);
            actors=new LocalActors(town,sim,nav,view.Marker,g=>Destroy(g),null,RecordedSurvivor,RecordedZombie,
                AllocateSurvivor,characterLibrary);actors.SetZombieMarkers(showZombieMarkers);actors.Start(saved?.survivors);cameraRig.Begin(Town.Center(town.Colony.Interior),new Vector2(town.Side,town.Side));actors.Reconcile(cameraTarget);selected=null;minuteAccumulator=0;paintTimer=0;ready=true;sim.dirty=true;status=saved==null?"Town ready. Click a survivor or a building.":"Save loaded; active routes reconstructed.";Resize();}
        static readonly Unity.Profiling.ProfilerMarker profileResize=new Unity.Profiling.ProfilerMarker("Aftermath.Resize");
        static readonly Unity.Profiling.ProfilerMarker profileCamera=new Unity.Profiling.ProfilerMarker("Aftermath.Camera");
        static readonly Unity.Profiling.ProfilerMarker profileSimulationStep=new Unity.Profiling.ProfilerMarker("Aftermath.SimulationStep");
        static readonly Unity.Profiling.ProfilerMarker profileActorMinute=new Unity.Profiling.ProfilerMarker("Aftermath.ActorMinute");
        static readonly Unity.Profiling.ProfilerMarker profileActorUpdate=new Unity.Profiling.ProfilerMarker("Aftermath.ActorUpdate");
        static readonly Unity.Profiling.ProfilerMarker profileRequests=new Unity.Profiling.ProfilerMarker("Aftermath.Requests");
        static readonly Unity.Profiling.ProfilerMarker profilePlayback=new Unity.Profiling.ProfilerMarker("Aftermath.Playback");
        static readonly Unity.Profiling.ProfilerMarker profileAutosave=new Unity.Profiling.ProfilerMarker("Aftermath.Autosave");
        static readonly Unity.Profiling.ProfilerMarker profilePaint=new Unity.Profiling.ProfilerMarker("Aftermath.Paint");
        static readonly Unity.Profiling.ProfilerMarker profileSaveSnapshot=new Unity.Profiling.ProfilerMarker("Aftermath.SaveSnapshot");
        static readonly Unity.Profiling.ProfilerMarker profileSaveJson=new Unity.Profiling.ProfilerMarker("Aftermath.SaveJson");
        static readonly Unity.Profiling.ProfilerMarker profileSaveDisk=new Unity.Profiling.ProfilerMarker("Aftermath.SaveDisk");

        void Update()
        {
            if(workshopHUD&&!workshopHUD.gameObject.activeSelf)workshopHUD.gameObject.SetActive(true);
            SyncWorkshop();
            if(!ready||Loading) return;
            if(Screen.width!=lastWidth||Screen.height!=lastHeight)
                using(profileResize.Auto()) Resize();
            float real=Mathf.Min(Time.unscaledDeltaTime,.1f);
            Vector2 pointer=new Vector2(Input.mousePosition.x,Screen.height-Input.mousePosition.y)/HudScale;
            if(!Input.GetMouseButton(0)){
                draggingLog=false;resizingLog=false;
                if(draggingMenu&&!Input.GetMouseButtonUp(0))FinishMenuDrag();
            }
            for(int i=0;i<3;i++) if(!Input.GetMouseButton(i)) uiMouseCapture&=~(1<<i);
            using(profileCamera.Auto())
                cameraRig.Tick(real,(!workshopHUD||(!workshopHUD.Blocks&&!workshopHUD.Typing))&&GUIUtility.keyboardControl==0&&!PointerOverHud(pointer)&&!draggingMenu&&uiMouseCapture==0,mapRect);
            if(speed>0)
            {
                AtmosphereSeconds+=real*speed;
                minuteAccumulator+=real*speed*1440/(Mathf.Max(1,settings.realMinutesPerDay)*60);
                int budget=90;
                while(minuteAccumulator>=1&&budget-->0)
                {
                    using(profileSimulationStep.Auto()) sim.Step();
                    using(profileActorMinute.Auto()) actors.Minute();
                    minuteAccumulator-=1;
                }
                using(profileActorUpdate.Auto()) actors.Update(real*speed,cameraTarget);
                using(profileRequests.Auto()) sim.ProcessRequests();
            }
            // Match Mecanim playback to the same capped unscaled clock as LocalActors.
            using(profilePlayback.Auto())
                actors.SetHumanoidPlaybackRate(Time.unscaledDeltaTime>0f?speed*real/Time.unscaledDeltaTime:0f);
            if(speed>0&&autosaveSeconds>0)
            {
                autosaveTimer+=real;
                if(autosaveTimer>=autosaveSeconds)
                {
                    autosaveTimer=0;
                    using(profileAutosave.Auto()) SaveTo(AutosavePath,false);
                }
            }
            paintTimer-=real;
            if(sim.dirty&&paintTimer<=0)
            {
                using(profilePaint.Auto()) view.Paint();
                sim.dirty=false;
                paintTimer=.6f;
            }
        }
        void Resize(){
            lastWidth=Screen.width;lastHeight=Screen.height;
            mapRect=new Rect(0,0,Screen.width,Screen.height);
            cam.rect=new Rect(0,0,1,1);
            if(!menuPositioned&&PlayerPrefs.HasKey("Aftermath.HudMenuX")){menuPositioned=true;menuPosition=new Vector2(PlayerPrefs.GetFloat("Aftermath.HudMenuX"),PlayerPrefs.GetFloat("Aftermath.HudMenuY"));}
            if(!logPositioned){logRect=new Rect(180,HudHeight-260,400,248);logPositioned=true;}
            ClampLog();
            if(menuPositioned)menuPosition=ClampMenu(menuPosition);
        }
        Rect ColonyRect=>new Rect(HudMargin,HudMargin,188,58);
        Rect SurvivorRect=>new Rect(212,HudMargin,Mathf.Max(280,HudWidth-510),TopHeight);
        Rect ClockRect=>new Rect(HudWidth-286,HudMargin,274,76);
        Rect MenuRect{
            get{
                var p=menuPositioned?ClampMenu(menuPosition):ClampMenu(new Vector2(HudMargin,colonyDropdown&&showColony?156:116));
                return new Rect(p.x,p.y,156,showMenu?331:30);
            }
        }
        Vector2 ClampMenu(Vector2 p)=>new Vector2(Mathf.Clamp(p.x,0,Mathf.Max(0,HudWidth-156)),
            Mathf.Clamp(p.y,0,Mathf.Max(0,HudHeight-(showMenu?331:30))));
        void HandleMenuPointer(Event e,Vector2 pointer){
            var r=MenuRect;var dragHeader=new Rect(r.x,r.y,r.width-30,27);
            if(e.type==EventType.MouseDown&&e.button==0&&dragHeader.Contains(pointer)){
                draggingMenu=true;menuPositioned=true;menuDragOffset=pointer-r.position;menuPosition=r.position;e.Use();
            }else if(e.type==EventType.MouseDrag&&draggingMenu){
                menuPosition=ClampMenu(pointer-menuDragOffset);e.Use();
            }else if(e.type==EventType.MouseUp&&e.button==0&&draggingMenu){
                FinishMenuDrag();e.Use();
            }
        }
        void FinishMenuDrag(){
            draggingMenu=false;
            PlayerPrefs.SetFloat("Aftermath.HudMenuX",menuPosition.x);
            PlayerPrefs.SetFloat("Aftermath.HudMenuY",menuPosition.y);
        }
        Rect InspectorRect=>new Rect(HudWidth-312,showSurvivors?142:116,300,Mathf.Min(350,HudHeight-(showSurvivors?154:128)));
        Rect SandboxRect=>new Rect(HudWidth-342,showSurvivors?142:116,330,HudHeight-(showSurvivors?154:128));
        Rect DropdownRect=>new Rect(ColonyRect.x,ColonyRect.yMax+2,ColonyRect.width,72);
        void ClampLog(){
            logRect.width=Mathf.Clamp(logRect.width,280,Mathf.Max(280,HudWidth-24));
            logRect.height=Mathf.Clamp(logRect.height,140,Mathf.Max(140,HudHeight-24));
            logRect.x=Mathf.Clamp(logRect.x,0,Mathf.Max(0,HudWidth-logRect.width));
            logRect.y=Mathf.Clamp(logRect.y,0,Mathf.Max(0,HudHeight-logRect.height));
        }
        bool PointerOverHud(Vector2 p){
            if(hideHud)return false;
            return ClockRect.Contains(p)||MenuRect.Contains(p)
                ||(showColony&&(ColonyRect.Contains(p)||(colonyDropdown&&DropdownRect.Contains(p))))
                ||(showSurvivors&&SurvivorRect.Contains(p))
                ||(showLog&&logRect.Contains(p))
                ||(showSandbox&&SandboxRect.Contains(p))
                ||(showInspector&&(!workshopHUD||!workshopHUD.ReplacesInspector)&&!showSandbox&&InspectorRect.Contains(p));
        }
        static Texture2D CreateAvatarFallback(){
            var tex=new Texture2D(48,48,TextureFormat.RGBA32,false);
            tex.name="Aftermath HUD silhouette";tex.filterMode=FilterMode.Bilinear;tex.wrapMode=TextureWrapMode.Clamp;
            for(int y=0;y<48;y++)for(int x=0;x<48;x++){
                float dx=x-23.5f,dy=y-31f;
                bool head=dx*dx+dy*dy<=81f;
                bool shoulders=dx*dx/361f+(y-6f)*(y-6f)/169f<=1f;
                tex.SetPixel(x,y,head||shoulders?Color.white:Color.clear);
            }
            tex.Apply();return tex;
        }
        void Styles(){
            if(header!=null)return;
            header=new GUIStyle(GUI.skin.label){fontSize=14,fontStyle=FontStyle.Bold,normal={textColor=new Color(.92f,.91f,.85f)}};
            small=new GUIStyle(GUI.skin.label){fontSize=11,wordWrap=true,normal={textColor=new Color(.76f,.80f,.80f)}};
            button=new GUIStyle(GUI.skin.button){fontSize=12};
            barLabel=new GUIStyle(GUI.skin.label){fontSize=11,alignment=TextAnchor.MiddleCenter,normal={textColor=Color.white}};
            avatarName=new GUIStyle(small){alignment=TextAnchor.MiddleCenter,wordWrap=false,clipping=TextClipping.Clip};
        }
        void Fill(Rect r,Color c){Color old=GUI.color;GUI.color=c;GUI.DrawTexture(r,white);GUI.color=old;}
        void Panel(Rect r,string title){
            Fill(r,PanelColor);Outline(r,new Color(.36f,.40f,.40f,.85f));
            Fill(new Rect(r.x+1,r.y+1,r.width-2,25),TitleColor);
            GUI.Label(new Rect(r.x+8,r.y+2,r.width-40,23),title,header);
        }
        bool CloseButton(Rect r)=>GUI.Button(new Rect(r.xMax-26,r.y+3,23,20),"×",button);
        bool ToggleButton(Rect r,string label,bool selectedState){
            Color old=GUI.backgroundColor;if(selectedState)GUI.backgroundColor=Accent;
            bool clicked=GUI.Button(r,label,button);GUI.backgroundColor=old;return clicked;
        }
        void OnGUI(){
            if(!ready||Loading||white==null)return;Styles();var e=Event.current;
            using var hudSample=HudDrawMarker.Auto();
            if(stream&&e.type==EventType.Repaint)stream.DrawPlotLabels(cam);
            if(e.type==EventType.Layout){
                if(pendingHudAction!=null){var action=pendingHudAction;pendingHudAction=null;action();}
                if(!hideHud&&showLog){
                    int id=selected==null?-1:selected.state.id;bool colonyOnly=id<0&&!allSurvivors;
                    if(id!=lastHistorySurvivor||colonyOnly!=lastHistoryColony){historyLimit=100;logScroll=Vector2.zero;lastHistorySurvivor=id;lastHistoryColony=colonyOnly;}
                    RefreshHudHistory(sim.Events(id,colonyOnly));
                }
            }
            if(e.type==EventType.KeyDown&&e.keyCode==KeyCode.F10){DeferHud(()=>{hideHud=!hideHud;colonyDropdown=false;placingFire=false;draggingLog=resizingLog=draggingMenu=false;uiMouseCapture=0;GUIUtility.keyboardControl=0;});e.Use();}
            if(!hideHud&&e.type==EventType.Repaint)DrawMapOverlay();
            Vector2 screenPointer=e.mousePosition, pointer=screenPointer/HudScale;
            bool pointerEvent=e.isMouse||e.type==EventType.ScrollWheel;
            if(workshopHUD&&((pointerEvent&&workshopHUD.Blocks)||(e.isKey&&workshopHUD.Typing))){e.Use();return;}
            bool overHud=PointerOverHud(pointer);
            int bit=e.button>=0&&e.button<3?1<<e.button:0;
            bool captured=uiMouseCapture!=0;
            if(e.type==EventType.MouseDown&&overHud)uiMouseCapture|=bit;
            if(e.type==EventType.MouseUp)uiMouseCapture&=~bit;
            if(!hideHud){
                Matrix4x4 old=GUI.matrix;GUI.matrix=old*Matrix4x4.Scale(new Vector3(HudScale,HudScale,1));
                // The log is the topmost overlay; covered widgets must not receive pointer events.
                bool enabled=GUI.enabled;
                bool logOwnsPointer=pointerEvent&&!draggingMenu&&showLog&&(logRect.Contains(pointer)||draggingLog||resizingLog);
                bool menuOwnsPointer=pointerEvent&&!logOwnsPointer&&(MenuRect.Contains(pointer)||draggingMenu);
                if(logOwnsPointer)HandleLogPointer(e,pointer);
                else if(menuOwnsPointer)HandleMenuPointer(e,pointer);
                GUI.enabled=enabled&&!logOwnsPointer&&!menuOwnsPointer;
                DrawClock();
                if(showColony)DrawColonySelector();
                if(showSurvivors)DrawSurvivorBar();
                if(showSandbox)DrawInspectorWindow(true);
                else if(showInspector&&(!workshopHUD||!workshopHUD.ReplacesInspector))DrawInspectorWindow(false);
                if(showColony&&colonyDropdown)DrawColonyDropdown();
                GUI.enabled=enabled&&!logOwnsPointer;
                DrawMenu();
                GUI.enabled=enabled;
                if(showLog)DrawLogWindow();
                GUI.matrix=old;
                if(pointerEvent&&(overHud||captured||logOwnsPointer)&&e.type!=EventType.Used)e.Use();
            }
            HandleInput(e);
        }
        void DrawClock(){
            Rect r=ClockRect;Panel(r,clockLabel.Get((sim.minute,sim.Season),v=>$"Day {v.Item1/1440+1}  {v.Item1/60%24:00}:{v.Item1%60:00}  |  {v.Item2}"));
            GUI.Label(new Rect(r.x+8,r.y+27,r.width-16,17),weatherLabel.Get((sim.weather,Mathf.RoundToInt(sim.temperature)),v=>$"{v.Item1}  {v.Item2}°C"),small);
            float x=r.x+8,y=r.y+47;
            if(GUI.Button(new Rect(x,y,68,22),speed==0?"Resume":"Pause",button))speed=speed==0?1:0;
            x+=72;for(int i=0;i<Speeds.Length;i++){float v=Speeds[i];if(ToggleButton(new Rect(x,y,39,22),SpeedNames[i],speed==v))speed=v;x+=43;}
        }
        void DrawMenu(){
            Rect r=MenuRect;Panel(r,stream?menuTitle.Get(stream.DisplayName,v=>v.ToUpperInvariant()):"AFTERMATH");
            if(GUI.Button(new Rect(r.xMax-27,r.y+3,24,20),showMenu?"−":"+",button))DeferHud(()=>showMenu=!showMenu);
            if(!showMenu)return;
            float x=r.x+7,y=r.y+30,w=r.width-14;
            if(ToggleButton(new Rect(x,y,w,24),"Colony selector",showColony))DeferHud(()=>{showColony=!showColony;colonyDropdown=false;});y+=27;
            if(ToggleButton(new Rect(x,y,w,24),"Survivors",showSurvivors))DeferHud(()=>showSurvivors=!showSurvivors);y+=27;
            if(ToggleButton(new Rect(x,y,w,24),"Survivor names",showSurvivorNames))showSurvivorNames=!showSurvivorNames;y+=27;
            if(ToggleButton(new Rect(x,y,w,24),"Event log",showLog))DeferHud(()=>{showLog=!showLog;draggingLog=resizingLog=false;});y+=27;
            if(ToggleButton(new Rect(x,y,w,24),"Inspector",showInspector&&!showSandbox))DeferHud(()=>{showInspector=!showInspector||showSandbox;showSandbox=false;placingFire=false;});y+=27;
            if(ToggleButton(new Rect(x,y,w,24),"Sandbox / debug",showSandbox))DeferHud(()=>{showSandbox=!showSandbox;placingFire=false;sidebarScroll=Vector2.zero;});y+=27;
            if(ToggleButton(new Rect(x,y,w,24),"Selected wall X-ray",selectedXray))selectedXray=!selectedXray;y+=27;
            if(ToggleButton(new Rect(x,y,w,24),"Follow selected",tracking)&&selected!=null)tracking=!tracking;y+=27;
            if(GUI.Button(new Rect(x,y,w,24),"Focus colony",button))FocusHome();y+=27;
            if(GUI.Button(new Rect(x,y,(w-4)/2,24),"Save",button))Save();
            if(GUI.Button(new Rect(x+(w+4)/2,y,(w-4)/2,24) ,"Load",button))DeferHud(Load);y+=27;
            if(GUI.Button(new Rect(x,y,w,24),"Hide HUD  (F10)",button))DeferHud(()=>{hideHud=true;colonyDropdown=false;placingFire=false;GUIUtility.keyboardControl=0;});
        }
        void DrawColonySelector(){
            Rect r=ColonyRect;Panel(r,"Colony");
            if(CloseButton(r))DeferHud(()=>{showColony=false;colonyDropdown=false;});
            string label=allSurvivors?"All survivors   ▾":colonyDropTitle.Get(town.Colony.DisplayName,v=>"Colony — "+v+"   ▾");
            if(GUI.Button(new Rect(r.x+6,r.y+29,r.width-12,24),label,button))DeferHud(()=>colonyDropdown=!colonyDropdown);
        }
        void DrawColonyDropdown(){
            Rect r=DropdownRect;Fill(r,PanelColor);Outline(r,TitleColor);
            if(ToggleButton(new Rect(r.x+4,r.y+5,r.width-8,29),"All survivors",allSurvivors))DeferHud(()=>{allSurvivors=true;colonyDropdown=false;});
            if(ToggleButton(new Rect(r.x+4,r.y+37,r.width-8,29),colonyTitle.Get(town.Colony.DisplayName,v=>"Colony — "+v),!allSurvivors)){
                // LocalActors currently models only the home colony; no fabricated memberships.
                DeferHud(()=>{allSurvivors=false;colonyDropdown=false;selected=null;selectedBuilding=town.Colony;showInspector=true;showSandbox=false;placingFire=false;sidebarScroll=Vector2.zero;FocusHome();});
            }
        }
        void DrawSurvivorBar(){
            Rect r=SurvivorRect;Panel(r,survivorTitle.Get((allSurvivors,actors.survivors.Count),v=>(v.Item1?"Survivors":"Colony survivors")+"  •  "+v.Item2));
            if(CloseButton(r))DeferHud(()=>showSurvivors=false);
            Rect viewport=new Rect(r.x+5,r.y+27,r.width-10,r.height-30);
            const float tileWidth=104;
            float contentWidth=Mathf.Max(viewport.width-2,actors.survivors.Count*tileWidth);
            survivorScroll=GUI.BeginScrollView(viewport,survivorScroll,new Rect(0,0,contentWidth,74),false,false);
            for(int i=0;i<actors.survivors.Count;i++){
                var a=actors.survivors[i];var s=a.state;Rect tile=new Rect(i*tileWidth,0,tileWidth-5,72);
                Color oldBackground=GUI.backgroundColor;if(a==selected)GUI.backgroundColor=Accent;
                if(!avatars.TryGetValue(s.id,out var avatar))avatars.Add(s.id,avatar=new AvatarHud());
                if(avatar.name!=s.name||avatar.activity!=s.activity||string.IsNullOrEmpty(avatar.content.tooltip)){
                    avatar.name=s.name;avatar.activity=s.activity;avatar.content.tooltip=s.name+" — "+s.activity;
                }
                if(GUI.Button(tile,avatar.content,button))DeferHud(()=>SelectSurvivor(a,true));
                GUI.backgroundColor=oldBackground;
                var character=Character(s.appearanceId,Pool(s));
                var portrait=character!=null&&character.portrait?character.portrait:(s.gender==SurvivorGender.Female?femaleSurvivorPortrait:maleSurvivorPortrait);
                Color old=GUI.color;
                if(s.health<=0)GUI.color=new Color(.48f,.48f,.48f);
                else if(portrait==null)GUI.color=new Color(.70f,.75f,.74f);
                GUI.DrawTexture(new Rect(tile.center.x-19,tile.y+5,38,38),portrait!=null?portrait:avatarFallback,ScaleMode.ScaleToFit,true);
                GUI.color=old;
                GUI.Label(new Rect(tile.x+4,tile.y+44,tile.width-8,17),s.name,avatarName);
                Fill(new Rect(tile.x+5,tile.yMax-8,tile.width-10,3),new Color(.28f,.29f,.29f));
                Fill(new Rect(tile.x+5,tile.yMax-8,(tile.width-10)*Mathf.Clamp01(s.health/100f),3),s.health<35?new Color(.8f,.3f,.25f):new Color(.44f,.73f,.50f));
            }
            GUI.EndScrollView();
        }
        void SelectSurvivor(SurvivorActor a,bool focus){
            selected=a;showPaths=true;selectedBuilding=null;showInspector=true;showSandbox=false;placingFire=false;sidebarScroll=Vector2.zero;
            tracking=focus&&a.state.health>0;
            if(focus)cameraTarget=a.state.position;
        }
        void DrawInspectorWindow(bool sandbox){
            Rect r=sandbox?SandboxRect:InspectorRect;Panel(r,sandbox?"Sandbox manager":"Inspector");
            if(CloseButton(r))DeferHud(()=>{if(sandbox){showSandbox=false;placingFire=false;}else showInspector=false;});
            GUILayout.BeginArea(new Rect(r.x+8,r.y+29,r.width-16,r.height-36));sidebarScroll=GUILayout.BeginScrollView(sidebarScroll);
            if(sandbox)DrawSandbox();else DrawColony();
            GUILayout.EndScrollView();GUILayout.EndArea();
        }
        void DrawColony(){
            var b=town.Colony;
            GUILayout.Label(colonyTitle.Get(b.DisplayName,v=>"Colony — "+v),header);
            GUILayout.Label(foodLabel.Get((b.stock[0],b.stock[1],b.stock[2]),v=>$"Food {v.Item1}   Water {v.Item2}   Medicine {v.Item3}"));
            GUILayout.Label(materialsLabel.Get((b.stock[3],b.stock[4]),v=>$"Materials {v.Item1}   Fuel {v.Item2}"));
            if(populationHudFrame!=Time.frameCount){
                populationHudFrame=Time.frameCount;hudLiving=0;
                foreach(var a in actors.survivors)if(a.state.health>0)hudLiving++;
                hudZombies=sim.ZombieTotal();
            }
            GUILayout.Label(populationLabel.Get((hudLiving,actors.survivors.Count-hudLiving,hudZombies,town.zombieKills),v=>$"Survivors {v.Item1} alive / {v.Item2} dead | Zombies {v.Item3} alive / {v.Item4} killed"),small);
            if(selected!=null){
                var a=selected;var s=a.state;GUILayout.Space(7);GUILayout.Label(s.name,header);
                GUILayout.Label(occupationLabel.Get((s.profession,s.activity),v=>string.IsNullOrWhiteSpace(v.Item1)?v.Item2.ToString():v.Item1+" · "+v.Item2),small);
                if(s.motion!=null&&s.motion.capacity>0)Bar("Stamina",s.stamina*100/s.motion.capacity,new Color(.35f,.68f,.93f));
                Bar("Hunger",s.hunger,new Color(.88f,.55f,.23f));Bar("Thirst",s.thirst,new Color(.30f,.64f,.93f));Bar("Fatigue",s.fatigue,new Color(.62f,.48f,.8f));Bar("Health",s.health,new Color(.35f,.75f,.43f));
                GUILayout.Label(carryingLabel.Get((s.CarryTotal,s.carried[0],s.carried[1]),v=>$"Carrying: {v.Item1}/18  |  F {v.Item2}  W {v.Item3}"),small);
                if(manualOrders){
                    bool previousEnabled=GUI.enabled;GUI.enabled=previousEnabled&&s.health>0;
                    bool auto=GUILayout.Toggle(s.automatic,"Autonomous behavior");if(auto!=s.automatic){s.automatic=auto;if(!auto)actors.Cancel(a);}
                    GUILayout.BeginHorizontal();if(GUILayout.Button("Return home"))actors.Rally(a);if(GUILayout.Button("Stop")){actors.Cancel(a);s.automatic=false;}GUILayout.EndHorizontal();
                    GUILayout.Label("Debug: right-click to issue orders.",small);GUI.enabled=previousEnabled;
                }
            }
            if(selectedBuilding!=null){
                var p=selectedBuilding;GUILayout.Space(7);GUILayout.Label(p.colony?"Colony — "+p.DisplayName:p.DisplayName,header);
                GUILayout.Label(buildingConditionLabel.Get((p.condition,p.fire,p.region),v=>$"Condition {v.Item1:P0}   Fire {v.Item2:P0}   Region {v.Item3}"));
                GUILayout.Label(p.revealed?stockLabel.Get((p.stock[0],p.stock[1],p.stock[2],p.stock[3],p.stock[4]),v=>$"Remaining: F {v.Item1} W {v.Item2} M {v.Item3} Mat {v.Item4} Fuel {v.Item5}"):potentialLabel.Get(p.lootPotential,v=>$"Unsearched; loot potential {v:P0}"),small);
                if(GUILayout.Button("Inspect region"))DeferHud(()=>{showRegions=true;showSandbox=true;sidebarScroll=Vector2.zero;});
            }
        }
        void HandleLogPointer(Event e,Vector2 pointer){
            Rect grip=new Rect(logRect.xMax-15,logRect.yMax-15,15,15);
            Rect headerRect=new Rect(logRect.x,logRect.y,logRect.width-29,26);
            if(e.type==EventType.MouseDown&&e.button==0){
                if(grip.Contains(pointer)){resizingLog=true;logDragOffset=logRect.size-(pointer-logRect.position);e.Use();}
                else if(headerRect.Contains(pointer)){draggingLog=true;logDragOffset=pointer-logRect.position;e.Use();}
            }
            if(e.type==EventType.MouseDrag&&e.button==0&&(draggingLog||resizingLog)){
                if(draggingLog)logRect.position=pointer-logDragOffset;
                else logRect.size=pointer-logRect.position+logDragOffset;
                ClampLog();e.Use();
            }
            if(e.type==EventType.MouseUp&&e.button==0&&(draggingLog||resizingLog)){draggingLog=resizingLog=false;e.Use();}
            // Give the topmost log scroll priority even when it covers another scroll view.
            if(e.type==EventType.ScrollWheel&&logRect.Contains(pointer)){
                logScroll.y=Mathf.Max(0,logScroll.y+e.delta.y*22f);e.Use();
            }
        }
        void RefreshHudHistory(IReadOnlyList<SimulationEvent> events)
        {
            int total=events.Count,count=Mathf.Min(historyLimit,total);
            var first=count>0?events[total-count]:null;var last=count>0?events[total-1]:null;
            historyCount=total;
            if(ReferenceEquals(hudHistory,events)&&hudHistoryCount==total&&hudLogEntries.Count==count&&
                ReferenceEquals(hudHistoryFirst,first)&&ReferenceEquals(hudHistoryLast,last))return;
            using var sample=HudLogMarker.Auto();
            hudHistory=events;hudHistoryCount=total;hudHistoryFirst=first;hudHistoryLast=last;
            while(hudLogEntries.Count<count)hudLogEntries.Add(new GUIContent());
            if(hudLogEntries.Count>count)hudLogEntries.RemoveRange(count,hudLogEntries.Count-count);
            for(int i=0;i<count;i++)hudLogEntries[i].text=events[total-1-i].Display;
            logGeometryDirty=true;
        }
        void MeasureLog(float width)
        {
            logOffsets.Clear();logHeights.Clear();float y=small.margin.top;
            int count=Mathf.Max(1,hudLogEntries.Count);
            for(int i=0;i<count;i++){
                var content=hudLogEntries.Count==0?EmptyEvents:hudLogEntries[i];
                float height=small.CalcHeight(content,width);
                logOffsets.Add(y);logHeights.Add(height);y+=height+Mathf.Max(small.margin.top,small.margin.bottom);
            }
            olderButtonY=y;olderButtonHeight=Mathf.Max(20,GUI.skin.button.CalcHeight(OlderEvents,width));
            if(historyCount>hudLogEntries.Count)y+=olderButtonHeight+GUI.skin.button.margin.vertical;
            logContentHeight=y;logContentWidth=width;
        }
        void DrawLogWindow(){
            Rect r=logRect;Panel(r,selected!=null?logTitle.Get(selected.state.name,v=>"Event log — "+v):allSurvivors?"Event log — Global":"Event log — Colony");
            if(CloseButton(r))DeferHud(()=>{showLog=false;draggingLog=resizingLog=false;});
            var area=new Rect(r.x+8,r.y+29,r.width-16,r.height-44);
            if(selected==null){
                if(logStatusContent.text!=status||statusMeasureWidth!=area.width){
                    logStatusContent.text=status;statusMeasureWidth=area.width;
                    statusHeight=Mathf.Max(small.lineHeight,small.CalcHeight(logStatusContent,area.width));
                }
                float height=statusHeight;
                GUI.Label(new Rect(area.x,area.y,area.width,height),logStatusContent,small);
                float used=height+small.margin.vertical;area.y+=used;area.height=Mathf.Max(1,area.height-used);
            }
            if(logGeometryDirty||logLayoutWidth!=area.width||logLayoutHeight!=area.height){
                logLayoutWidth=area.width;logLayoutHeight=area.height;logGeometryDirty=false;
                MeasureLog(Mathf.Max(1,area.width-2));
                if(logContentHeight>area.height){
                    float scrollbar=GUI.skin.verticalScrollbar.fixedWidth+GUI.skin.verticalScrollbar.margin.horizontal;
                    MeasureLog(Mathf.Max(1,area.width-2-Mathf.Max(14,scrollbar)));
                }
            }
            // Identical scrollable, wrapped log; only submit labels inside the
            // viewport. Large histories no longer allocate a GUILayout entry
            // for every offscreen row on every GUI event.
            logScroll=GUI.BeginScrollView(area,logScroll,new Rect(0,0,logContentWidth,logContentHeight));
            float bottom=logScroll.y+area.height;
            if(Event.current.type==EventType.Repaint){
                int low=0,high=logOffsets.Count;
                while(low<high){int mid=(low+high)/2;if(logOffsets[mid]+logHeights[mid]<logScroll.y)low=mid+1;else high=mid;}
                for(int i=low;i<logOffsets.Count;i++){
                    float y=logOffsets[i],h=logHeights[i];
                    if(y>bottom)break;if(y+h<logScroll.y)continue;
                    GUI.Label(new Rect(0,y,logContentWidth,h),hudLogEntries.Count==0?EmptyEvents:hudLogEntries[i],small);
                }
            }
            if(historyCount>hudLogEntries.Count&&GUI.Button(new Rect(0,olderButtonY,logContentWidth,olderButtonHeight),OlderEvents))DeferHud(()=>historyLimit+=100);
            GUI.EndScrollView();
            Line(new Vector2(r.xMax-12,r.yMax-3),new Vector2(r.xMax-3,r.yMax-12),Accent);
            Line(new Vector2(r.xMax-7,r.yMax-3),new Vector2(r.xMax-3,r.yMax-7),Accent);
        }
        void Bar(string label,float value,Color color){
            Rect r=GUILayoutUtility.GetRect(10,19,FillWidth);Fill(r,new Color(.21f,.24f,.26f));Fill(new Rect(r.x,r.y,r.width*Mathf.Clamp01(value/100),r.height),color);
            if(!barLabels.TryGetValue(label,out var cache))barLabels.Add(label,cache=new FixedValueLabel(label,"  ","0"));
            // The cache belongs to the fixed label, and only formats on changes.
            GUI.Label(r,cache.Get(Mathf.Round(value)),barLabel);
        }
        void DrawSandbox(){GUILayout.Label("Sandbox Manager",header);GUILayout.Label("Live settings • world modules only",small);for(int i=0;i<Modules.Length;i++){var m=Modules[i];bool old=settings.IsEnabled(m),now=GUILayout.Toggle(old,ModuleNames[i]);if(old!=now)settings.SetEnabled(m,now);}
            GUILayout.Space(5);GUILayout.Label("Rates",header);settings.realMinutesPerDay=Slider("Real minutes / game day",settings.realMinutesPerDay,2,90);settings.rainChancePerHour=Slider("Rain chance / hour",settings.rainChancePerHour,0,1);settings.stormChancePerHour=Slider("Storm chance / hour",settings.stormChancePerHour,0,1);settings.lightningChancePerHour=Slider("Lightning chance / storm hour",settings.lightningChancePerHour,0,1);settings.lootLossPerDay=Slider("Loot loss / day",settings.lootLossPerDay,0,.25f);settings.foodSpoilagePerDay=Slider("Food spoilage / day",settings.foodSpoilagePerDay,0,.5f);settings.decayPerDay=Slider("Building decay / day",settings.decayPerDay,0,.08f);settings.growthPerDay=Slider("Vegetation / day",settings.growthPerDay,0,.15f);settings.powerFailurePerDay=Slider("Power failure / day",settings.powerFailurePerDay,0,.2f);settings.contaminationPerDay=Slider("Contamination / day",settings.contaminationPerDay,0,.2f);settings.migrationPerHour=Slider("Zombie migration / hour",settings.migrationPerHour,0,.5f);settings.fireSpreadPerTenMinutes=Slider("Fire spread / 10 min",settings.fireSpreadPerTenMinutes,0,1);settings.fireDamagePerTenMinutes=Slider("Fire damage / 10 min",settings.fireDamagePerTenMinutes,0,.4f);
            GUILayout.Space(5);GUILayout.Label("Local behaviour",header);settings.survivorCombat=GUILayout.Toggle(settings.survivorCombat,"Survivor combat");settings.threatAvoidance=GUILayout.Toggle(settings.threatAvoidance,"Threat avoidance");settings.zombieGrouping=GUILayout.Toggle(settings.zombieGrouping,"Zombie grouping");settings.survivorAttackDamage=Slider("Survivor damage",settings.survivorAttackDamage,0,100);settings.survivorAttackCooldown=Slider("Attack cooldown",settings.survivorAttackCooldown,.1f,4);settings.threatDetection=Slider("Threat detection",settings.threatDetection,1,20);settings.avoidanceRadius=Slider("Avoidance radius",settings.avoidanceRadius,.5f,6);settings.retreatHealth=Slider("Retreat health",settings.retreatHealth,0,100);settings.zombieGatherRadius=Slider("Horde gathering radius",settings.zombieGatherRadius,1,25);settings.zombieSeparationEnabled=GUILayout.Toggle(settings.zombieSeparationEnabled,"Zombie personal space");settings.zombieSeparation=Slider("Minimum spacing (m)",settings.zombieSeparation,.2f,2);settings.zombieSeparationStrength=Slider("Overlap recovery strength",settings.zombieSeparationStrength,0,2);settings.zombieNeighborRadius=Slider("Neighbour radius (m)",settings.zombieNeighborRadius,.2f,3);settings.zombieColonySpawnRadius=Slider("Colony spawn exclusion (m)",settings.zombieColonySpawnRadius,0,100);
            GUILayout.Space(5);showRegions=GUILayout.Toggle(showRegions,"Region population overlay");showPaths=GUILayout.Toggle(showPaths,"Selected path overlay");GUILayout.Label("Debug controls",header);
            if(stream){
                stream.SetStreamingFog(GUILayout.Toggle(stream.ShowStreamingFog,"Streaming Fog"));
                bool plots=GUILayout.Toggle(stream.ShowPlotBoundaries,"Final plots (yellow)");
                bool original=stream.ShowOriginalPlots,proposed=stream.ShowProposedPlots,ownership=stream.ShowPlotOwnership,expanded=stream.ShowExpandedPlots;
                bool enabled=GUI.enabled;GUI.enabled=enabled&&stream.HasPlotDiagnostics;
                original=GUILayout.Toggle(original,"Original plots (blue)");
                proposed=GUILayout.Toggle(proposed,"Proposed expansion (red)");
                ownership=GUILayout.Toggle(ownership,"Plot ownership (magenta = overlap)");
                GUI.enabled=enabled&&stream.HasExpandedPlotDiagnostics;
                expanded=GUILayout.Toggle(expanded&&stream.HasExpandedPlotDiagnostics,"Expanded plots (orange; mint = fill)");
                GUI.enabled=enabled;
                if(!stream.HasExpandedPlotDiagnostics)GUILayout.Label("Capture plot diagnostics in Township, then Update Mockup and Save and enable streaming.",small);
                bool fences=GUILayout.Toggle(stream.HideFences,"Hide Fences");
                bool vegetation=GUILayout.Toggle(stream.HideVegetation,"Hide Vegetation");
                stream.SetDiagnostics(plots,fences,vegetation,original,proposed,ownership,expanded);
            }
            if(GUILayout.Button("Load autosave"))DeferHud(()=>LoadFrom(AutosavePath));
            bool allowOrders=GUILayout.Toggle(manualOrders,"Enable manual survivor orders (debug)");
            if(manualOrders&&!allowOrders){foreach(var a in actors.survivors)if(!a.state.automatic){actors.Cancel(a);a.state.automatic=true;}}
            manualOrders=allowOrders;
            bool markers=GUILayout.Toggle(showZombieMarkers,"Zombie debug markers");if(markers!=showZombieMarkers){showZombieMarkers=markers;actors.SetZombieMarkers(markers);}if(GUILayout.Button(placingFire?"Cancel ignition tool":"Ignite a building (click map)"))placingFire=!placingFire;if(GUILayout.Button("Noise at colony")){sim.Submit(new WorldRequest(RequestKind.Noise,town.Colony.region,1));sim.ProcessRequests();}GUILayout.Label(infectedLabel.Get((town.initialZombies,town.zombieKills),v=>$"Initial infected {v.Item1} | Confirmed kills {v.Item2}"),small);if(GUILayout.Button("Give colony emergency supplies")){town.Colony.stock[0]+=20;town.Colony.stock[1]+=20;sim.dirty=true;}if(GUILayout.Button("Advance world 1 hour (world only)")){for(int i=0;i<60;i++)sim.Step();sim.dirty=true;status="World advanced; individual needs and movement not advanced.";}if(GUILayout.Button("Advance world 1 day (world only)")){for(int i=0;i<1440;i++)sim.Step();sim.dirty=true;status="World advanced; individual needs and movement not advanced.";}
            int region=selectedBuilding!=null?selectedBuilding.region:town.Region(cameraTarget);var r=town.regions[region];GUILayout.Label(regionTitle.Get(region,v=>"Region "+v),header);GUILayout.Label(regionPopulation.Get((r.zombies,r.survivors,r.wildlife),v=>$"Zombies {v.Item1} | other survivors {v.Item2} | wildlife {v.Item3}"),small);GUILayout.Label(regionServices.Get((r.power,r.water,r.vegetation,r.contamination,r.noise),v=>$"Power {v.Item1:P0} | water {v.Item2:P0} | vegetation {v.Item3:P0} | contamination {v.Item4:P0} | noise {v.Item5:P0}"),small);
            GUILayout.Label(seedLabel.Get(town.seed,v=>"Baked baseline seed: "+v+" — regenerate in World Builder."),small);GUILayout.Label("Loot tables and initial conditions: edit a Sandbox Preset asset before Play. Changes here affect this session.",small);}
        float Slider(string label,float value,float min,float max){
            if(!sliderLabels.TryGetValue(label,out var cache))sliderLabels.Add(label,cache=new FixedValueLabel(label,": ","0.###"));
            GUILayout.Label(cache.Get(value),small);return GUILayout.HorizontalSlider(value,min,max);
        }
        Vector2 ToGUI(Vector2 v){var p=cam.WorldToScreenPoint(WorldPlane.ToWorld(v));return new Vector2(p.x,Screen.height-p.y);}
        void DrawMapOverlay(){GUI.BeginGroup(mapRect);if(showRegions){foreach(var r in town.regions){int x=r.id%town.Columns*Town.RegionSize,y=r.id/town.Columns*Town.RegionSize;float x1=Mathf.Min(x+Town.RegionSize,town.Side),y1=Mathf.Min(y+Town.RegionSize,town.Side);var a=MapGUI(x,y);var b=MapGUI(x1,y);var c=MapGUI(x1,y1);var d=MapGUI(x,y1);FillQuad(a,b,d,new Color(.85f,.19f,.12f,Mathf.Min(.35f,r.zombies*.006f)));var center=(a+c)*.5f;GUI.Label(new Rect(center.x-20,center.y-10,90,20),"Z "+r.zombies,small);}}
            var home=ToGUI(Town.Center(town.Colony.Interior))-mapRect.position;GUI.Label(new Rect(home.x-20,home.y-26,100,20),"COLONY",header);
            if(selectedBuilding!=null){var b=selectedBuilding;var tint=new Color(1,.79f,.32f);
                if(b.plotOutline!=null&&b.plotOutline.Length>=3){
                    for(int i=0;i<b.plotOutline.Length;i++)Line(ToGUI(b.plotOutline[i])-mapRect.position,ToGUI(b.plotOutline[(i+1)%b.plotOutline.Length])-mapRect.position,tint);
                }else{var a=MapGUI(b.x,b.y);var p=MapGUI(b.x+b.w,b.y);var c=MapGUI(b.x+b.w,b.y+b.h);var d=MapGUI(b.x,b.y+b.h);Line(a,p,tint);Line(p,c,tint);Line(c,d,tint);Line(d,a,tint);}
            }GUI.EndGroup();}
        void Outline(Rect r,Color c){Fill(new Rect(r.x,r.y,r.width,2),c);Fill(new Rect(r.x,r.yMax-2,r.width,2),c);Fill(new Rect(r.x,r.y,2,r.height),c);Fill(new Rect(r.xMax-2,r.y,2,r.height),c);}
        void Line(Vector2 a,Vector2 b,Color c){Matrix4x4 old=GUI.matrix;float angle=Mathf.Atan2(b.y-a.y,b.x-a.x)*Mathf.Rad2Deg;GUIUtility.RotateAroundPivot(angle,a);Fill(new Rect(a.x,a.y,Vector2.Distance(a,b),1.5f),c);GUI.matrix=old;}
        Vector2 MapGUI(float x,float y)=>ToGUI(new Vector2(x,y))-mapRect.position;
        void FillQuad(Vector2 a,Vector2 b,Vector2 d,Color color){var old=GUI.matrix;var m=Matrix4x4.identity;m.m00=b.x-a.x;m.m10=b.y-a.y;m.m01=d.x-a.x;m.m11=d.y-a.y;m.m03=a.x;m.m13=a.y;GUI.matrix=old*m;Fill(new Rect(0,0,1,1),color);GUI.matrix=old;}

        void HandleInput(Event e){
            if(e.type==EventType.KeyDown&&GUIUtility.keyboardControl==0&&e.keyCode==KeyCode.Space){speed=speed==0?1:0;e.Use();return;}
            if(!mapRect.Contains(e.mousePosition))return;
            if(e.type==EventType.ScrollWheel){cameraRig.Scroll(e.delta.y);e.Use();return;}
            if(e.type==EventType.MouseDrag&&e.button==2){cameraRig.Drag(e.mousePosition-e.delta,e.mousePosition);e.Use();return;}
            if(e.type!=EventType.MouseDown)return;
            if(e.button==0&&!(placingFire&&!hideHud)){
                var picked=presentation?.Pick(e.mousePosition);
                if(picked!=null){GUIUtility.keyboardControl=0;DeferHud(()=>{colonyDropdown=false;SelectSurvivor(picked,false);});e.Use();return;}
            }
            if(!cameraRig.TryGroundPoint(e.mousePosition,out Vector2 pos))return;
            var p=Town.Cell(pos);if(!town.Contains(p.x,p.y))return;var b=town.BuildingAt(p);
            if(e.button==0){
                DeferHud(()=>colonyDropdown=false);
                GUIUtility.keyboardControl=0;
                if(placingFire&&!hideHud){if(b!=null){sim.Submit(new WorldRequest(RequestKind.Ignite,b.id,.45f));sim.ProcessRequests();placingFire=false;}e.Use();return;}
                DeferHud(()=>{selected=null;selectedBuilding=b;if(b!=null){showInspector=true;showSandbox=false;sidebarScroll=Vector2.zero;}});
                e.Use();
            }else if(e.button==1&&manualOrders&&!hideHud&&selected!=null&&selected.state.health>0){
                if(b!=null&&!b.colony)actors.ScavengeOrder(selected,b);else if(b!=null&&b.colony)actors.Rally(selected);else actors.MoveOrder(selected,p);e.Use();
            }
        }
        void FocusHome(){selected=null;tracking=false;cameraRig.Focus(Town.Center(town.Colony.Interior));}

        void Save()=>SaveTo(SavePath,true);
        void SaveTo(string path,bool manual){
            try{
                SavedTown s;
                using(profileSaveSnapshot.Auto()) s=new SavedTown{seed=town.seed,minute=sim.minute,layoutHash=town.LayoutHash,initialZombies=town.initialZombies,zombieKills=town.zombieKills,settingsJson=JsonUtility.ToJson(settings),weather=sim.weather,temperature=sim.temperature,rain=sim.rain,wind=sim.wind,surfaces=sim.surfaces,buildings=town.buildings,regions=town.regions,survivors=actors.Snapshot(),zombies=sim.PopulationRecords.records,events=sim.history};
                string json;
                using(profileSaveJson.Auto()) json=JsonUtility.ToJson(s,true);
                using(profileSaveDisk.Auto())
                {
                    string temp=path+".tmp";
                    File.WriteAllText(temp,json);
                    if(File.Exists(path))File.Replace(temp,path,path+".bak");else File.Move(temp,path);
                }
                if(manual)status="Saved to persistent data folder.";
            }catch(Exception ex){status="Save failed: "+ex.Message;Debug.LogException(ex);}
        }
        void Load()=>LoadFrom(stream||File.Exists(SavePath)?SavePath:LegacySavePath);
        void LoadFrom(string path){
            SandboxSettings next=null;
            try{
                if(!File.Exists(path)){status="No save found.";return;}
                var s=JsonUtility.FromJson<SavedTown>(File.ReadAllText(path));
                if(s==null||(s.version!=3&&s.version!=4))throw new InvalidDataException("Unsupported save version.");
                if(s.version==4&&(s.chunkX!=0||s.chunkY!=0||s.zombies==null||s.events==null))throw new InvalidDataException("Missing or unsupported chunk records.");
                next=Instantiate(settings);JsonUtility.FromJsonOverwrite(s.settingsJson,next);
                if(stream?s.seed!=stream.seed:bakedChunk==null||s.seed!=bakedChunk.seed)throw new InvalidDataException("Save belongs to another baked seed.");
                var check=stream?new Town(stream,next):Town.FromGeometry(next,bakedChunk.Restore());
                if(s.buildings==null||s.regions==null||s.survivors==null||s.buildings.Count!=check.buildings.Count||s.regions.Count!=check.regions.Count||s.layoutHash!=check.LayoutHash)throw new InvalidDataException("Saved map does not match this world profile or generator version.");
                var survivorIds=new HashSet<int>();
                foreach(var survivor in s.survivors)if(survivor==null||survivor.id<0||!survivorIds.Add(survivor.id)||survivor.carried==null||survivor.carried.Length!=5)throw new InvalidDataException("Invalid survivor record.");
                if(s.version==4){
                    var counts=new int[check.regions.Count];int dead=0;
                    foreach(var z in s.zombies){if(z==null||z.region<0||z.region>=counts.Length)throw new InvalidDataException("Invalid zombie region.");if(z.alive)counts[z.region]++;else dead++;}
                    if(dead!=s.zombieKills||s.zombies.Count!=s.initialZombies)throw new InvalidDataException("Zombie totals do not match saved records.");
                    for(int i=0;i<counts.Length;i++)if(s.regions[i]==null||s.regions[i].id!=i||s.regions[i].zombies!=counts[i])throw new InvalidDataException("Regional population does not match saved records.");
                    // Validate ids, health and positions against the baked map before replacing the running world.
                    new ZombiePopulation(check,next,s.zombies);
                }
                Destroy(settings);settings=next;next=null;seedText=s.seed.ToString();NewWorld(s.seed,s);
            }catch(Exception ex){if(next)Destroy(next);status="Load failed: "+ex.Message;Debug.LogException(ex);}
        }
        void OnApplicationQuit(){if(ready&&autosaveSeconds>0)SaveTo(AutosavePath,false);}
        void OnDestroy(){presentation?.Dispose();presentation=null;if(view!=null)view.Dispose();if(settings!=null)Destroy(settings);if(white!=null)Destroy(white);if(avatarFallback!=null)Destroy(avatarFallback);}
    }
}
