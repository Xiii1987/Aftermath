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
        public int version=3,seed,minute,layoutHash;public string settingsJson;public WeatherKind weather;public float temperature,rain,wind;
        public List<BuildingState> buildings;public List<RegionState> regions;public List<SurvivorState> survivors;
    }
    [DisallowMultipleComponent]
    public sealed class AftermathGame : MonoBehaviour
    {
        public SandboxSettings preset;
        public UrbanWorldProfile urbanProfile;
        public GameObject editorPreview; // persistent baked scene geometry
        public UrbanBakedChunk bakedChunk;
        public Camera gameplayCamera;
        [Header("Character visuals (3D)")]
        public bool showZombieMarkers;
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

        float speed=1,minuteAccumulator,paintTimer;bool ready,showRegions,showPaths=true,sandboxTab,placingFire,showRoofs,showPlots,showLogical;
        string status="",seedText="42017";Vector2 sidebarScroll,logScroll;int lastWidth,lastHeight;
        Texture2D white;GUIStyle header,small,box,button,barLabel;Rect mapRect;
        string SavePath=>Path.Combine(Application.persistentDataPath,"AftermathPrototype_urban_v154.json");
        public Town CurrentTown=>town; public WorldSimulation Simulation=>sim;
        public float AtmosphereSeconds {get;private set;}
        // The supplied scene has no dependencies. If the component was removed, this is a fallback.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)] static void Bootstrap(){if(SceneManager.GetActiveScene().name=="AftermathDemo"&&FindFirstObjectByType<AftermathGame>()==null)new GameObject("Aftermath Game").AddComponent<AftermathGame>();}
        void Start(){Application.targetFrameRate=60;Application.runInBackground=true;white=new Texture2D(1,1);white.SetPixel(0,0,Color.white);white.Apply();cameraRig=AftermathCamera.Resolve(gameObject,gameplayCamera,out _);cam=cameraRig.ViewCamera;gameplayCamera=cam;settings=preset!=null?Instantiate(preset):ScriptableObject.CreateInstance<SandboxSettings>();if(preset==null){var asset=Resources.Load<SandboxSettings>("AftermathDefault");if(asset!=null){Destroy(settings);settings=Instantiate(asset);}}if(bakedChunk==null||editorPreview==null){Debug.LogError("Aftermath: no baked baseline. Generate it in World Builder before Play.",this);return;}try{settings.seed=bakedChunk.seed;seedText=settings.seed.ToString();NewWorld(settings.seed,null);}catch(Exception ex){Debug.LogException(ex,this);}}
        void NewWorld(int seed,SavedTown saved){if(bakedChunk==null||editorPreview==null||seed!=bakedChunk.seed)throw new InvalidDataException("Generate the requested baseline in World Builder first.");var nextTown=Town.FromGeometry(settings,bakedChunk.Restore());ready=false;selected=null;selectedBuilding=null;if(view!=null)view.Dispose();if(worldRoot!=null){worldRoot.SetActive(false);Destroy(worldRoot);}worldRoot=new GameObject("Aftermath runtime actors");worldRoot.transform.SetParent(transform,false);settings.seed=seed;town=nextTown;sim=new WorldSimulation(town,settings);
            if(saved!=null){if(saved.buildings==null||saved.regions==null||saved.survivors==null||saved.buildings.Count!=town.buildings.Count||saved.regions.Count!=town.regions.Count)throw new InvalidDataException("Save map does not match generated town.");for(int i=0;i<town.buildings.Count;i++)town.buildings[i]=saved.buildings[i];for(int i=0;i<town.regions.Count;i++)town.regions[i]=saved.regions[i];sim.minute=saved.minute;sim.weather=saved.weather;sim.temperature=saved.temperature;sim.rain=saved.rain;sim.wind=saved.wind;sim.surfaces=saved.surfaces;}
            nav=new Navigation(town);editorPreview.SetActive(true);view=new PrototypeView(town,worldRoot.transform,bakedChunk.palette,bakedChunk.surfaceLibrary,editorPreview.transform);
            if(femaleSurvivorModel==null||humanoidController==null)Debug.LogWarning("Aftermath: assign Female Survivor Model and Humanoid Controller on Aftermath Game; female survivors will use markers until configured.",this);
            if(maleSurvivorModel==null||humanoidController==null)Debug.LogWarning("Aftermath: assign Male Survivor Model and Humanoid Controller on Aftermath Game; male survivors will use markers until configured.",this);
            if(zombieModel==null||zombieController==null)Debug.LogWarning("Aftermath: assign Zombie Model and Zombie Controller on Aftermath Game; zombies will use markers until configured.",this);
            actors=new LocalActors(town,sim,nav,view.Marker,g=>Destroy(g),
                p=>view.ZombieHumanoidView(p,zombieModel,zombieController,zombieModelScale,zombieModelYawOffset,zombieFootHeightOffset,zombieReferenceSpeed),
                s=>s.gender==SurvivorGender.Female
                    ?view.SurvivorHumanoidView(s,femaleSurvivorModel,humanoidController,femaleModelScale,femaleModelYawOffset,femaleFootHeightOffset,femaleJogReferenceSpeed)
                    :view.SurvivorHumanoidView(s,maleSurvivorModel,humanoidController,maleModelScale,maleModelYawOffset,maleFootHeightOffset,maleJogReferenceSpeed));actors.SetZombieMarkers(showZombieMarkers);actors.Start(saved?.survivors);cameraRig.Begin(Town.Center(town.Colony.Interior),new Vector2(Town.Width,Town.Height));actors.Reconcile(cameraTarget);selected=actors.survivors.Count>0?actors.survivors[0]:null;minuteAccumulator=0;paintTimer=0;ready=true;sim.dirty=true;status=saved==null?"Town ready. Click a survivor or a building.":"Save loaded; active routes reconstructed.";Resize();}
        void Update(){if(!ready)return;if(Screen.width!=lastWidth||Screen.height!=lastHeight)Resize();float real=Mathf.Min(Time.unscaledDeltaTime,.1f);cameraRig.Tick(real,!sandboxTab&&GUIUtility.keyboardControl==0,mapRect);if(speed>0){AtmosphereSeconds+=real*speed;minuteAccumulator+=real*speed*1440/(Mathf.Max(1,settings.realMinutesPerDay)*60);int budget=90;while(minuteAccumulator>=1&&budget-->0){sim.Step();actors.Minute();minuteAccumulator-=1;}actors.Update(real*speed,cameraTarget);sim.ProcessRequests();}
            // Match Mecanim playback to the same capped unscaled clock as LocalActors.
            actors.SetHumanoidPlaybackRate(Time.unscaledDeltaTime>0f?speed*real/Time.unscaledDeltaTime:0f);
            paintTimer-=real;if(sim.dirty&&paintTimer<=0){view.Paint();sim.dirty=false;paintTimer=.6f;} }
        void Resize(){lastWidth=Screen.width;lastHeight=Screen.height;float side=SidebarWidth;float bottom=BottomHeight;mapRect=new Rect(0,46,Mathf.Max(1,Screen.width-side),Mathf.Max(1,Screen.height-46-bottom));cam.rect=new Rect(0,bottom/Screen.height,mapRect.width/Screen.width,mapRect.height/Screen.height);}
        float SidebarWidth=>Mathf.Clamp(Screen.width*.29f,260,355);float BottomHeight=>Mathf.Clamp(Screen.height*.19f,90,140);
        void Styles(){if(header!=null)return;header=new GUIStyle(GUI.skin.label){fontSize=17,fontStyle=FontStyle.Bold,normal={textColor=new Color(.8f,.94f,.95f)}};small=new GUIStyle(GUI.skin.label){fontSize=11,wordWrap=true,normal={textColor=new Color(.72f,.77f,.78f)}};box=new GUIStyle(GUI.skin.box){padding=new RectOffset(8,8,6,6)};button=new GUIStyle(GUI.skin.button){fontSize=12};barLabel=new GUIStyle(GUI.skin.label){fontSize=11,alignment=TextAnchor.MiddleCenter,normal={textColor=Color.white}};}
        void Fill(Rect r,Color c){Color old=GUI.color;GUI.color=c;GUI.DrawTexture(r,white);GUI.color=old;}
        void OnGUI(){if(!ready||white==null)return;Styles();DrawMapOverlay();TopBar();Sidebar();Bottom();HandleInput(Event.current);}
        void TopBar(){Fill(new Rect(0,0,Screen.width,46),new Color(.10f,.13f,.15f));GUILayout.BeginArea(new Rect(9,5,Screen.width-18,38));GUILayout.BeginHorizontal();GUILayout.Label("AFTERMATH",header,GUILayout.Width(126));GUILayout.Label(sim.Clock+"  |  "+sim.Season,GUILayout.Width(158));GUILayout.Label($"{sim.weather}  {sim.temperature:0}°C",GUILayout.Width(115));if(GUILayout.Button(speed==0?"Resume":"Pause",button,GUILayout.Width(66)))speed=speed==0?1:0;foreach(float v in new[]{1f,3f,8f}){Color old=GUI.backgroundColor;if(speed==v)GUI.backgroundColor=new Color(.34f,.77f,.75f);if(GUILayout.Button(v+"x",button,GUILayout.Width(36)))speed=v;GUI.backgroundColor=old;}GUILayout.FlexibleSpace();if(GUILayout.Button("Home",button,GUILayout.Width(56)))FocusHome();if(GUILayout.Button("Save",button,GUILayout.Width(52)))Save();if(GUILayout.Button("Load",button,GUILayout.Width(52)))Load();GUILayout.EndHorizontal();GUILayout.EndArea();}
        void Sidebar(){float x=Screen.width-SidebarWidth;Fill(new Rect(x,46,SidebarWidth,Screen.height-46),new Color(.11f,.14f,.16f));GUILayout.BeginArea(new Rect(x+9,54,SidebarWidth-18,Screen.height-63));GUILayout.BeginHorizontal();if(GUILayout.Button("Colony",button))sandboxTab=false;if(GUILayout.Button("Sandbox",button))sandboxTab=true;GUILayout.EndHorizontal();sidebarScroll=GUILayout.BeginScrollView(sidebarScroll);if(sandboxTab)DrawSandbox();else DrawColony();GUILayout.EndScrollView();GUILayout.EndArea();}
        void DrawColony(){GUILayout.Label("Colony supplies",header);var b=town.Colony;GUILayout.Label($"Food {b.stock[0]}   Water {b.stock[1]}   Medicine {b.stock[2]}");GUILayout.Label($"Materials {b.stock[3]}   Fuel {b.stock[4]}");GUILayout.Label($"Survivors {actors.survivors.FindAll(a=>a.state.health>0).Count}/{actors.survivors.Count} | Zombies {sim.ZombieTotal()} ({actors.zombies.Count} active)",small);
            GUILayout.Space(7);GUILayout.Label("Survivors",header);foreach(var a in actors.survivors){var s=a.state;GUI.backgroundColor=a==selected?new Color(.35f,.75f,.82f):Color.white;if(GUILayout.Button($"{s.name}  |  {s.activity}  |  HP {s.health:0}",button)){selected=a;selectedBuilding=null;cameraTarget=s.position;}GUI.backgroundColor=Color.white;}
            if(selected!=null){var a=selected;var s=a.state;GUILayout.Space(5);GUILayout.Label(s.name+" — individual needs",header);Bar("Hunger",s.hunger,new Color(.88f,.55f,.23f));Bar("Thirst",s.thirst,new Color(.30f,.64f,.93f));Bar("Fatigue",s.fatigue,new Color(.62f,.48f,.8f));Bar("Health",s.health,new Color(.35f,.75f,.43f));GUILayout.Label($"Carrying: {s.CarryTotal}/18  |  F {s.carried[0]}  W {s.carried[1]}",small);bool auto=GUILayout.Toggle(s.automatic,"Autonomous behavior");if(auto!=s.automatic){s.automatic=auto;if(!auto)actors.Cancel(a);}GUILayout.BeginHorizontal();if(GUILayout.Button("Return home"))actors.Rally(a);if(GUILayout.Button("Stop")){actors.Cancel(a);s.automatic=false;}GUILayout.EndHorizontal();GUILayout.Label("Right-click terrain to move; right-click a building to scavenge. Auto resumes after manual orders if enabled.",small);}
            if(selectedBuilding!=null){var p=selectedBuilding;GUILayout.Space(7);GUILayout.Label((p.colony?"Colony":p.kind.ToString())+" #"+p.id,header);GUILayout.Label($"Condition {p.condition:P0}   Fire {p.fire:P0}   Region {p.region}");GUILayout.Label(p.revealed?$"Remaining: F {p.stock[0]} W {p.stock[1]} M {p.stock[2]} Mat {p.stock[3]} Fuel {p.stock[4]}":$"Unsearched; loot potential {p.lootPotential:P0}",small);if(selected!=null&&!p.colony&&GUILayout.Button("Order selected survivor to scavenge"))actors.ScavengeOrder(selected,p);if(GUILayout.Button("Inspect region")){showRegions=true;sandboxTab=true;}}
            GUILayout.Space(8);GUILayout.Label("Controls",header);GUILayout.Label("Left-click selects • Right-click orders • Middle-drag pans • Mouse wheel zooms • WASD / arrows pan • Space pauses",small);}
        void Bar(string label,float value,Color color){Rect r=GUILayoutUtility.GetRect(10,19,GUILayout.ExpandWidth(true));Fill(r,new Color(.21f,.24f,.26f));Fill(new Rect(r.x,r.y,r.width*Mathf.Clamp01(value/100),r.height),color);GUI.Label(r,label+"  "+value.ToString("0"),barLabel);}
        void DrawSandbox(){GUILayout.Label("Sandbox Manager",header);GUILayout.Label("Live settings • world modules only",small);foreach(Module m in Enum.GetValues(typeof(Module))){bool old=settings.IsEnabled(m),now=GUILayout.Toggle(old,m.ToString());if(old!=now)settings.SetEnabled(m,now);}
            GUILayout.Space(5);GUILayout.Label("Rates",header);settings.realMinutesPerDay=Slider("Real minutes / game day",settings.realMinutesPerDay,2,90);settings.rainChancePerHour=Slider("Rain chance / hour",settings.rainChancePerHour,0,1);settings.stormChancePerHour=Slider("Storm chance / hour",settings.stormChancePerHour,0,1);settings.lightningChancePerHour=Slider("Lightning chance / storm hour",settings.lightningChancePerHour,0,1);settings.lootLossPerDay=Slider("Loot loss / day",settings.lootLossPerDay,0,.25f);settings.foodSpoilagePerDay=Slider("Food spoilage / day",settings.foodSpoilagePerDay,0,.5f);settings.decayPerDay=Slider("Building decay / day",settings.decayPerDay,0,.08f);settings.growthPerDay=Slider("Vegetation / day",settings.growthPerDay,0,.15f);settings.powerFailurePerDay=Slider("Power failure / day",settings.powerFailurePerDay,0,.2f);settings.contaminationPerDay=Slider("Contamination / day",settings.contaminationPerDay,0,.2f);settings.migrationPerHour=Slider("Zombie migration / hour",settings.migrationPerHour,0,.5f);settings.fireSpreadPerTenMinutes=Slider("Fire spread / 10 min",settings.fireSpreadPerTenMinutes,0,1);settings.fireDamagePerTenMinutes=Slider("Fire damage / 10 min",settings.fireDamagePerTenMinutes,0,.4f);
            GUILayout.Space(5);GUILayout.Label("Local behaviour",header);settings.survivorCombat=GUILayout.Toggle(settings.survivorCombat,"Survivor combat");settings.threatAvoidance=GUILayout.Toggle(settings.threatAvoidance,"Threat avoidance");settings.zombieGrouping=GUILayout.Toggle(settings.zombieGrouping,"Zombie grouping");settings.survivorAttackDamage=Slider("Survivor damage",settings.survivorAttackDamage,0,100);settings.survivorAttackCooldown=Slider("Attack cooldown",settings.survivorAttackCooldown,.1f,4);settings.threatDetection=Slider("Threat detection",settings.threatDetection,1,20);settings.avoidanceRadius=Slider("Avoidance radius",settings.avoidanceRadius,.5f,6);settings.retreatHealth=Slider("Retreat health",settings.retreatHealth,0,100);settings.zombieGatherRadius=Slider("Horde gathering radius",settings.zombieGatherRadius,1,25);settings.zombieSeparationEnabled=GUILayout.Toggle(settings.zombieSeparationEnabled,"Zombie personal space");settings.zombieSeparation=Slider("Minimum spacing (m)",settings.zombieSeparation,.2f,2);settings.zombieSeparationStrength=Slider("Overlap recovery strength",settings.zombieSeparationStrength,0,2);settings.zombieNeighborRadius=Slider("Neighbour radius (m)",settings.zombieNeighborRadius,.2f,3);settings.zombieColonySpawnRadius=Slider("Colony spawn exclusion (m)",settings.zombieColonySpawnRadius,0,100);
            GUILayout.Space(5);showRegions=GUILayout.Toggle(showRegions,"Region population overlay");showPaths=GUILayout.Toggle(showPaths,"Selected path overlay");GUILayout.Label("Debug controls",header);bool markers=GUILayout.Toggle(showZombieMarkers,"Zombie debug markers");if(markers!=showZombieMarkers){showZombieMarkers=markers;actors.SetZombieMarkers(markers);}if(GUILayout.Button(placingFire?"Cancel ignition tool":"Ignite a building (click map)"))placingFire=!placingFire;if(GUILayout.Button("Noise at colony")){sim.Submit(new WorldRequest(RequestKind.Noise,town.Colony.region,1));sim.ProcessRequests();}if(GUILayout.Button("Add 20 zombies outside colony buffer")){actors.AddZombiePopulationNearColony(20);actors.Reconcile(cameraTarget);}if(GUILayout.Button("Give colony emergency supplies")){town.Colony.stock[0]+=20;town.Colony.stock[1]+=20;sim.dirty=true;}if(GUILayout.Button("Advance world 1 hour (world only)")){for(int i=0;i<60;i++)sim.Step();sim.dirty=true;status="World advanced; individual needs and movement not advanced.";}if(GUILayout.Button("Advance world 1 day (world only)")){for(int i=0;i<1440;i++)sim.Step();sim.dirty=true;status="World advanced; individual needs and movement not advanced.";}
            int region=selectedBuilding!=null?selectedBuilding.region:Town.RegionAt(cameraTarget);var r=town.regions[region];GUILayout.Label("Region "+region,header);GUILayout.Label($"Zombies {r.zombies} | other survivors {r.survivors} | wildlife {r.wildlife}",small);GUILayout.Label($"Power {r.power:P0} | water {r.water:P0} | vegetation {r.vegetation:P0} | contamination {r.contamination:P0} | noise {r.noise:P0}",small);
            GUILayout.Label("Baked baseline seed: "+town.seed+" — regenerate in World Builder.",small);GUILayout.Label("Loot tables and initial conditions: edit a Sandbox Preset asset before Play. Changes here affect this session.",small);}
        float Slider(string label,float value,float min,float max){GUILayout.Label(label+": "+value.ToString("0.###"),small);return GUILayout.HorizontalSlider(value,min,max);}
        void Bottom(){float y=Screen.height-BottomHeight;Fill(new Rect(0,y,mapRect.width,BottomHeight),new Color(.09f,.12f,.13f));GUILayout.BeginArea(new Rect(9,y+4,mapRect.width-18,BottomHeight-7));GUILayout.Label(status,small);GUILayout.BeginHorizontal();GUILayout.Label("■ Survivors",new GUIStyle(small){normal={textColor=new Color(.24f,.79f,.97f)}});GUILayout.Label("■ Zombies",new GUIStyle(small){normal={textColor=new Color(.83f,.24f,.22f)}});GUILayout.Label("■ Doors / loot",small);GUILayout.Label("■ Orange: fire",small);GUILayout.EndHorizontal();logScroll=GUILayout.BeginScrollView(logScroll);for(int i=sim.log.Count-1;i>=Mathf.Max(0,sim.log.Count-15);i--)GUILayout.Label(sim.log[i],small);GUILayout.EndScrollView();GUILayout.EndArea();}
        Vector2 ToGUI(Vector2 v){var p=cam.WorldToScreenPoint(WorldPlane.ToWorld(v));return new Vector2(p.x,Screen.height-p.y);}
        void DrawMapOverlay(){GUI.BeginGroup(mapRect);if(showRegions){foreach(var r in town.regions){int x=r.id%Town.RegionCols*Town.RegionSize,y=r.id/Town.RegionCols*Town.RegionSize;float x1=Mathf.Min(x+Town.RegionSize,Town.Width),y1=Mathf.Min(y+Town.RegionSize,Town.Height);var a=MapGUI(x,y);var b=MapGUI(x1,y);var c=MapGUI(x1,y1);var d=MapGUI(x,y1);FillQuad(a,b,d,new Color(.85f,.19f,.12f,Mathf.Min(.35f,r.zombies*.006f)));var center=(a+c)*.5f;GUI.Label(new Rect(center.x-20,center.y-10,90,20),"Z "+r.zombies,small);}}
            var home=ToGUI(Town.Center(town.Colony.Interior))-mapRect.position;GUI.Label(new Rect(home.x-20,home.y-26,100,20),"COLONY",header);
            if(selected!=null&&selected.state.health>0){Vector2 p=ToGUI(selected.state.position)-mapRect.position;Outline(new Rect(p.x-9,p.y-9,18,18),Color.cyan);if(showPaths){Vector2 previous=p;for(int i=selected.next;i<selected.path.Count;i++){Vector2 next=ToGUI(selected.path[i])-mapRect.position;Line(previous,next,new Color(.36f,.95f,.96f,.7f));previous=next;}}GUI.Label(new Rect(p.x+10,p.y-13,100,20),selected.state.name,small);}
            if(selectedBuilding!=null){var b=selectedBuilding;var a=MapGUI(b.x,b.y);var p=MapGUI(b.x+b.w,b.y);var c=MapGUI(b.x+b.w,b.y+b.h);var d=MapGUI(b.x,b.y+b.h);var tint=new Color(1,.79f,.32f);Line(a,p,tint);Line(p,c,tint);Line(c,d,tint);Line(d,a,tint);}GUI.EndGroup();}
        void Outline(Rect r,Color c){Fill(new Rect(r.x,r.y,r.width,2),c);Fill(new Rect(r.x,r.yMax-2,r.width,2),c);Fill(new Rect(r.x,r.y,2,r.height),c);Fill(new Rect(r.xMax-2,r.y,2,r.height),c);}
        void Line(Vector2 a,Vector2 b,Color c){Matrix4x4 old=GUI.matrix;float angle=Mathf.Atan2(b.y-a.y,b.x-a.x)*Mathf.Rad2Deg;GUIUtility.RotateAroundPivot(angle,a);Fill(new Rect(a.x,a.y,Vector2.Distance(a,b),1.5f),c);GUI.matrix=old;}
        Vector2 MapGUI(float x,float y)=>ToGUI(new Vector2(x,y))-mapRect.position;
        void FillQuad(Vector2 a,Vector2 b,Vector2 d,Color color){var old=GUI.matrix;var m=Matrix4x4.identity;m.m00=b.x-a.x;m.m10=b.y-a.y;m.m01=d.x-a.x;m.m11=d.y-a.y;m.m03=a.x;m.m13=a.y;GUI.matrix=old*m;Fill(new Rect(0,0,1,1),color);GUI.matrix=old;}

        void HandleInput(Event e){if(e.type==EventType.KeyDown&&GUIUtility.keyboardControl==0&&!sandboxTab&&e.keyCode==KeyCode.Space){speed=speed==0?1:0;e.Use();return;}if(!mapRect.Contains(e.mousePosition))return;
            if(e.type==EventType.ScrollWheel){cameraRig.Scroll(e.delta.y);e.Use();return;}
            if(e.type==EventType.MouseDrag&&e.button==2){cameraRig.Drag(e.mousePosition-e.delta,e.mousePosition);e.Use();return;}
            if(e.type!=EventType.MouseDown||!cameraRig.TryGroundPoint(e.mousePosition,out Vector2 pos))return;
            var p=Town.Cell(pos);if(!Town.In(p.x,p.y))return;var b=town.BuildingAt(p);
            if(e.button==0){if(placingFire){if(b!=null){sim.Submit(new WorldRequest(RequestKind.Ignite,b.id,.45f));sim.ProcessRequests();placingFire=false;}e.Use();return;}SurvivorActor near=null;float d=12f;foreach(var a in actors.survivors){if(a.state.health<=0)continue;float n=Vector2.Distance(ToGUI(a.state.position),e.mousePosition);if(n<d){d=n;near=a;}}if(near!=null){selected=near;selectedBuilding=null;}else selectedBuilding=b;sandboxTab=false;e.Use();}else if(e.button==1&&selected!=null){if(b!=null&&!b.colony)actors.ScavengeOrder(selected,b);else if(b!=null&&b.colony)actors.Rally(selected);else actors.MoveOrder(selected,p);e.Use();}}
        void FocusHome(){cameraRig.Focus(Town.Center(town.Colony.Interior));}

        void Save(){try{var s=new SavedTown{seed=town.seed,minute=sim.minute,layoutHash=town.LayoutHash,settingsJson=JsonUtility.ToJson(settings),weather=sim.weather,temperature=sim.temperature,rain=sim.rain,wind=sim.wind,surfaces=sim.surfaces,buildings=town.buildings,regions=town.regions,survivors=actors.Snapshot()};File.WriteAllText(SavePath,JsonUtility.ToJson(s,true));status="Saved to persistent data folder.";}catch(Exception ex){status="Save failed: "+ex.Message;Debug.LogException(ex);}}
        void Load(){try{if(!File.Exists(SavePath)){status="No save found.";return;}var s=JsonUtility.FromJson<SavedTown>(File.ReadAllText(SavePath));if(s==null||s.version!=3)throw new InvalidDataException("Unsupported save version.");var next=Instantiate(settings);JsonUtility.FromJsonOverwrite(s.settingsJson,next);if(bakedChunk==null||s.seed!=bakedChunk.seed){Destroy(next);throw new InvalidDataException("Save belongs to another baked seed.");}var check=Town.FromGeometry(next,bakedChunk.Restore());if(s.buildings==null||s.regions==null||s.survivors==null||s.buildings.Count!=check.buildings.Count||s.regions.Count!=check.regions.Count||s.layoutHash!=check.LayoutHash)throw new InvalidDataException("Saved map does not match this world profile or generator version.");Destroy(settings);settings=next;seedText=s.seed.ToString();NewWorld(s.seed,s);}catch(Exception ex){status="Load failed: "+ex.Message;Debug.LogException(ex);}}
        void OnDestroy(){if(view!=null)view.Dispose();if(settings!=null)Destroy(settings);if(white!=null)Destroy(white);}
    }
}
