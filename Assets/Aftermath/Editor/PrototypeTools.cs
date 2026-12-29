using System;
using Aftermath.BuildingWorkshop.Editor;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Aftermath.Prototype.Editor
{
    public sealed class PrototypeTools : ScriptableObject
    {
        const string ScenePath="Assets/Aftermath/Scenes/AftermathDemo.unity";
        const string PresetPath="Assets/Aftermath/Resources/AftermathDefault.asset";
        [SerializeField] SandboxSettings preset;
        [SerializeField] int section;
        Vector2 scroll;
        static readonly string[] Sections={"Overview","Time & Calendar","Weather","Survivors","Zombies","Needs","Loot","World Systems","Combat & Navigation","Diagnostics"};
        // Explicit groups retain the existing serialized settings and their property drawers.
        static readonly string[][] FieldsBySection={
            new[]{"seed","startDay","initialCondition","initialLoot","initialVegetation","initialPower","initialWater"},
            new[]{"startDay","startHour","realMinutesPerDay"},
            new[]{"weather","rainChancePerHour","stormChancePerHour","lightningChancePerHour"},
            new[]{"survivors","survivorSpeed","randomizeNamesEachRun","maleFirstNames","femaleFirstNames","surnames"},
            new[]{"visibleZombieCap","zombiesPerChunk","zombieSpeed","zombieGrouping","zombieDetection","zombieGatherRadius","zombieGroupSpacing","zombieSeparationEnabled","zombieSeparation","zombieSeparationStrength","zombieNeighborRadius","zombieColonySpawnRadius","population","migrationPerHour"},
            new[]{"hungerPerHour","thirstPerHour","fatiguePerHour"},
            new[]{"loot","initialLoot","lootLossPerDay","foodSpoilagePerDay","lootTables"},
            new[]{"decay","vegetation","infrastructure","fire","contamination","wildlife","factions","decayPerDay","growthPerDay","powerFailurePerDay","contaminationPerDay","fireSpreadPerTenMinutes","fireDamagePerTenMinutes"},
            new[]{"survivorCombat","threatAvoidance","survivorAttackDamage","zombieAttackDamage","survivorAttackCooldown","zombieAttackCooldown","meleeRange","threatDetection","avoidanceRadius","retreatHealth","threatCost","repathInterval","scavengeRadius","survivorRouteBudget","traceSurvivorRoutes"},
            new string[0]
        };
        public static void PlayDemo(){if(EditorApplication.isPlaying)return;if(!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;EnsurePreset();EditorSceneManager.OpenScene(ScenePath);EditorApplication.isPlaying=true;}
        public static void OpenDemo(){if(EditorApplication.isPlaying)return;if(!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;EnsurePreset();EditorSceneManager.OpenScene(ScenePath);}
        public static void Open(){WorkshopWindow.Navigate(WorkshopWindow.Page.Sandbox);}
        public static void SelectPreset(){Selection.activeObject=EnsurePreset();EditorGUIUtility.PingObject(Selection.activeObject);}
        static void FirstOpen(){EditorApplication.delayCall+=()=>{if(EditorApplication.isPlayingOrWillChangePlaymode||SessionState.GetBool("AftermathDemoOpened",false))return;SessionState.SetBool("AftermathDemoOpened",true);if(AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath)==null)return;EnsurePreset();Scene active=SceneManager.GetActiveScene();if(string.IsNullOrEmpty(active.path)&&!active.isDirty)EditorSceneManager.OpenScene(ScenePath);};}
        static SandboxSettings EnsurePreset(){var p=AssetDatabase.LoadAssetAtPath<SandboxSettings>(PresetPath);if(p!=null)return p;if(!AssetDatabase.IsValidFolder("Assets/Aftermath/Resources"))AssetDatabase.CreateFolder("Assets/Aftermath","Resources");p=CreateInstance<SandboxSettings>();AssetDatabase.CreateAsset(p,PresetPath);AssetDatabase.SaveAssets();return p;}
        void OnEnable(){if(!preset)preset=EnsurePreset();}
        internal void Draw(WorkshopWindow host){
            EditorGUILayout.LabelField("AFTERMATH / SANDBOX MANAGER",EditorStyles.boldLabel);
            using(new EditorGUILayout.HorizontalScope()){
                if(GUILayout.Button("Play Urban Demo",GUILayout.Height(28)))UrbanWorldBuilder.PlayWithPreset(preset);
                if(GUILayout.Button("Open Urban Demo",GUILayout.Height(28)))UrbanWorldBuilder.OpenDemo();
            }
            preset=(SandboxSettings)EditorGUILayout.ObjectField("Preset",preset,typeof(SandboxSettings),false);
            if(!preset)return;
            section=Mathf.Clamp(section,0,Sections.Length-1);
            using(new EditorGUILayout.HorizontalScope()){
                using(new EditorGUILayout.VerticalScope(GUILayout.Width(142))){
                    for(int i=0;i<Sections.Length;i++)
                        if(SuiteNavigation.Button(Sections[i],section==i,GUILayout.Height(28))){section=i;scroll=Vector2.zero;}
                }
                scroll=EditorGUILayout.BeginScrollView(scroll);
                try{
                    EditorGUILayout.LabelField(Sections[section],EditorStyles.boldLabel);
                    if(section==0){
                        EditorGUILayout.HelpBox("Defaults for the next run. Live settings remain in the in-game Sandbox tab.",MessageType.Info);
                        using(new EditorGUILayout.HorizontalScope()){
                            if(GUILayout.Button("Day Zero"))Apply(0,.98f,.98f,.02f,.99f,.99f);
                            if(GUILayout.Button("6 Months"))Apply(180,.68f,.48f,.3f,.4f,.55f);
                            if(GUILayout.Button("Years Later"))Apply(730,.35f,.18f,.85f,.04f,.12f);
                        }
                        if(GUILayout.Button("Use this preset as game default")){
                            var dest=EnsurePreset();
                            if(dest!=preset){Undo.RecordObject(dest,"Change sandbox defaults");EditorUtility.CopySerialized(preset,dest);EditorUtility.SetDirty(dest);AssetDatabase.SaveAssets();}
                            Selection.activeObject=dest;
                        }
                    }
                    if(section==3||section==4){
                        var sceneGame=FindFirstObjectByType<AftermathGame>(FindObjectsInactive.Include);
                        var roster=sceneGame?sceneGame.characterLibrary:null;
                        if(roster){
                            EditorGUILayout.LabelField("Character Lab",roster.name);
                            EditorGUILayout.LabelField("Profiles",roster.prefabs.Count.ToString());
                            if(section==3){
                                EditorGUILayout.LabelField("Professions",roster.professions.Count.ToString());
                                EditorGUILayout.LabelField("Walk / jog",$"{roster.defaults.walk:0.##} / {roster.defaults.jog:0.##} m/s");
                                EditorGUILayout.LabelField("Stamina capacity",roster.defaults.capacity.ToString("0.#"));
                            }
                            EditorGUILayout.HelpBox("Character profiles override the fallback speeds below. New survivors inherit the library defaults.",MessageType.None);
                        }else EditorGUILayout.HelpBox("Assign a Character Library to the scene in Character Lab to use character profiles.",MessageType.Info);
                        if(GUILayout.Button("Open Character Lab"))EditorApplication.ExecuteMenuItem("Window/Aftermath Utilities/Characters/Character Lab");
                    }
                    if(section==Sections.Length-1&&GUILayout.Button("Run simulation smoke tests")){Tests();V12Tests.RunActors();}
                    var so=new SerializedObject(preset);
                    so.Update();
                    foreach(string field in FieldsBySection[section]){
                        var property=so.FindProperty(field);
                        if(property!=null)EditorGUILayout.PropertyField(property,true);
                    }
                    so.ApplyModifiedProperties();
                }finally{EditorGUILayout.EndScrollView();}
            }
            if(EditorApplication.isPlaying){
                var game=FindFirstObjectByType<AftermathGame>();
                if(game&&game.Simulation!=null){
                    EditorGUILayout.LabelField("Live: "+game.Simulation.Clock+" | "+game.Simulation.weather+" | "+game.Simulation.ZombieTotal()+" zombies");
                    host.Repaint();
                }
            }
        }
        void Apply(int day,float condition,float loot,float vegetation,float power,float water){Undo.RecordObject(preset,"Apply scenario");preset.startDay=day;preset.initialCondition=condition;preset.initialLoot=loot;preset.initialVegetation=vegetation;preset.initialPower=power;preset.initialWater=water;EditorUtility.SetDirty(preset);AssetDatabase.SaveAssets();}
        public static void Tests(){var s=CreateInstance<SandboxSettings>();int n=0;try{Action<bool,string> check=(ok,name)=>{if(!ok)throw new Exception("FAILED: "+name);n++;Debug.Log("Aftermath PASS: "+name);};
                for(int seed=0;seed<20;seed++){var t=Town.Generate(s,seed);check(t.buildings.Count>=20,"Seed "+seed+" generates at least 20 buildings");check(t.Colony.colony,"Seed "+seed+" has a colony");var nav=new Navigation(t);var path=new List<Vector2>();foreach(var b in t.buildings){if(!nav.Find(Town.Center(t.Colony.Interior),b.Interior,path))throw new Exception("Unreachable building "+b.id+" seed "+seed);foreach(var p in path){var c=Town.Cell(p);if(!t.Walk(c.x,c.y))throw new Exception("Path enters a wall");}}}check(true,"All tested plots reachable; paths avoid walls");
                var town=Town.Generate(s,42017);var again=Town.Generate(s,42017);check(town.buildings.Count==again.buildings.Count&&town.colonyId==again.colonyId,"Deterministic town seed");var sim=new WorldSimulation(town,s);var bld=town.buildings.Find(b=>!b.colony);sim.Reveal(bld);int before=bld.Total;sim.Reveal(bld);check(before==bld.Total,"Loot is not rerolled");for(int i=0;i<5;i++)sim.Take(bld,(Resource)i,100000);sim.Reveal(bld);check(bld.Total==0,"Depleted loot remains depleted");int population=sim.ZombieTotal();float condition=bld.condition;for(int i=0;i<1440;i++)sim.Step();check(sim.ZombieTotal()==population,"Abstract migration conserves zombie population");check(bld.condition<=condition,"Decay affects condition");s.decay=false;s.fire=false;bld.fire=0;condition=bld.condition;for(int i=0;i<60;i++)sim.Step();check(Mathf.Approximately(bld.condition,condition),"Disabled decay does not tick");sim.Submit(new WorldRequest(RequestKind.Ignite,bld.id,.5f));sim.ProcessRequests();check(bld.fire==0,"Disabled fire rejects ignition");s.fire=true;sim.Submit(new WorldRequest(RequestKind.Ignite,bld.id,.5f));sim.ProcessRequests();check(bld.fire>0,"Generic ignition request works");
                var snapshot=new SavedTown{seed=town.seed,minute=sim.minute,buildings=town.buildings,regions=town.regions,survivors=new List<SurvivorState>(),settingsJson=JsonUtility.ToJson(s)};var loaded=JsonUtility.FromJson<SavedTown>(JsonUtility.ToJson(snapshot));check(loaded.buildings.Count==town.buildings.Count&&loaded.minute==sim.minute&&loaded.regions.Count==town.regions.Count,"Save data JSON round trip");
                EditorUtility.DisplayDialog("Aftermath smoke tests",n+" checks passed. Runtime visual and interaction tests still need Play Mode.","OK");
            }catch(Exception ex){Debug.LogException(ex);EditorUtility.DisplayDialog("Aftermath smoke tests",ex.Message,"OK");}finally{DestroyImmediate(s);}}
    }
}
