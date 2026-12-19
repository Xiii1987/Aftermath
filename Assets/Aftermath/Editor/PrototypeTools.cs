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
        SandboxSettings preset; UnityEditor.Editor presetEditor; Vector2 scroll;
        public static void PlayDemo(){if(EditorApplication.isPlaying)return;if(!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;EnsurePreset();EditorSceneManager.OpenScene(ScenePath);EditorApplication.isPlaying=true;}
        public static void OpenDemo(){if(EditorApplication.isPlaying)return;if(!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;EnsurePreset();EditorSceneManager.OpenScene(ScenePath);}
        [MenuItem("Aftermath/Sandbox Manager",false,2)] public static void Open(){WorkshopWindow.Navigate(WorkshopWindow.Page.Sandbox);}
        public static void SelectPreset(){Selection.activeObject=EnsurePreset();EditorGUIUtility.PingObject(Selection.activeObject);}
        static void FirstOpen(){EditorApplication.delayCall+=()=>{if(EditorApplication.isPlayingOrWillChangePlaymode||SessionState.GetBool("AftermathDemoOpened",false))return;SessionState.SetBool("AftermathDemoOpened",true);if(AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath)==null)return;EnsurePreset();Scene active=SceneManager.GetActiveScene();if(string.IsNullOrEmpty(active.path)&&!active.isDirty)EditorSceneManager.OpenScene(ScenePath);};}
        static SandboxSettings EnsurePreset(){var p=AssetDatabase.LoadAssetAtPath<SandboxSettings>(PresetPath);if(p!=null)return p;if(!AssetDatabase.IsValidFolder("Assets/Aftermath/Resources"))AssetDatabase.CreateFolder("Assets/Aftermath","Resources");p=CreateInstance<SandboxSettings>();AssetDatabase.CreateAsset(p,PresetPath);AssetDatabase.SaveAssets();return p;}
        void OnEnable(){preset=EnsurePreset();}
        void OnDisable(){if(presetEditor!=null)DestroyImmediate(presetEditor);}
        internal void Draw(WorkshopWindow host){EditorGUILayout.LabelField("AFTERMATH • Sandbox Manager",EditorStyles.boldLabel);EditorGUILayout.HelpBox("Press Play Demo to generate the visible town. The in-game Sandbox tab controls the live simulation. Values here are starting defaults for the next run.",MessageType.Info);
            EditorGUILayout.BeginHorizontal();if(GUILayout.Button("Play Urban Demo"))UrbanWorldBuilder.PlayWithPreset(preset);if(GUILayout.Button("Open Urban Demo"))UrbanWorldBuilder.OpenDemo();EditorGUILayout.EndHorizontal();
            if(GUILayout.Button("Run simulation smoke tests")){Tests();V12Tests.RunActors();}
            var next=(SandboxSettings)EditorGUILayout.ObjectField("Preset",preset,typeof(SandboxSettings),false);if(next!=preset){preset=next;if(presetEditor!=null)DestroyImmediate(presetEditor);presetEditor=null;}if(preset==null)return;
            EditorGUILayout.BeginHorizontal();if(GUILayout.Button("Day Zero"))Apply(0,.98f,.98f,.02f,.99f,.99f);if(GUILayout.Button("6 Months"))Apply(180,.68f,.48f,.3f,.4f,.55f);if(GUILayout.Button("Years Later"))Apply(730,.35f,.18f,.85f,.04f,.12f);EditorGUILayout.EndHorizontal();
            if(GUILayout.Button("Use this preset as game default")){var dest=EnsurePreset();if(dest!=preset){Undo.RecordObject(dest,"Change sandbox defaults");EditorUtility.CopySerialized(preset,dest);EditorUtility.SetDirty(dest);AssetDatabase.SaveAssets();}Selection.activeObject=dest;}
            scroll=EditorGUILayout.BeginScrollView(scroll);if(presetEditor==null)presetEditor=UnityEditor.Editor.CreateEditor(preset);if(presetEditor!=null)presetEditor.OnInspectorGUI();EditorGUILayout.EndScrollView();
            if(EditorApplication.isPlaying){var game=FindFirstObjectByType<AftermathGame>();if(game!=null&&game.Simulation!=null){EditorGUILayout.LabelField("Live: "+game.Simulation.Clock+" | "+game.Simulation.ZombieTotal()+" zombies");host.Repaint();}}}
        void Apply(int day,float condition,float loot,float vegetation,float power,float water){Undo.RecordObject(preset,"Apply scenario");preset.startDay=day;preset.initialCondition=condition;preset.initialLoot=loot;preset.initialVegetation=vegetation;preset.initialPower=power;preset.initialWater=water;EditorUtility.SetDirty(preset);AssetDatabase.SaveAssets();}
        public static void Tests(){var s=CreateInstance<SandboxSettings>();int n=0;try{Action<bool,string> check=(ok,name)=>{if(!ok)throw new Exception("FAILED: "+name);n++;Debug.Log("Aftermath PASS: "+name);};
                for(int seed=0;seed<20;seed++){var t=Town.Generate(s,seed);check(t.buildings.Count>=20,"Seed "+seed+" generates at least 20 buildings");check(t.Colony.colony,"Seed "+seed+" has a colony");var nav=new Navigation(t);var path=new List<Vector2>();foreach(var b in t.buildings){if(!nav.Find(Town.Center(t.Colony.Interior),b.Interior,path))throw new Exception("Unreachable building "+b.id+" seed "+seed);foreach(var p in path){var c=Town.Cell(p);if(!t.Walk(c.x,c.y))throw new Exception("Path enters a wall");}}}check(true,"All tested plots reachable; paths avoid walls");
                var town=Town.Generate(s,42017);var again=Town.Generate(s,42017);check(town.buildings.Count==again.buildings.Count&&town.colonyId==again.colonyId,"Deterministic town seed");var sim=new WorldSimulation(town,s);var bld=town.buildings.Find(b=>!b.colony);sim.Reveal(bld);int before=bld.Total;sim.Reveal(bld);check(before==bld.Total,"Loot is not rerolled");for(int i=0;i<5;i++)sim.Take(bld,(Resource)i,100000);sim.Reveal(bld);check(bld.Total==0,"Depleted loot remains depleted");int population=sim.ZombieTotal();float condition=bld.condition;for(int i=0;i<1440;i++)sim.Step();check(sim.ZombieTotal()==population,"Abstract migration conserves zombie population");check(bld.condition<=condition,"Decay affects condition");s.decay=false;s.fire=false;bld.fire=0;condition=bld.condition;for(int i=0;i<60;i++)sim.Step();check(Mathf.Approximately(bld.condition,condition),"Disabled decay does not tick");sim.Submit(new WorldRequest(RequestKind.Ignite,bld.id,.5f));sim.ProcessRequests();check(bld.fire==0,"Disabled fire rejects ignition");s.fire=true;sim.Submit(new WorldRequest(RequestKind.Ignite,bld.id,.5f));sim.ProcessRequests();check(bld.fire>0,"Generic ignition request works");
                var snapshot=new SavedTown{seed=town.seed,minute=sim.minute,buildings=town.buildings,regions=town.regions,survivors=new List<SurvivorState>(),settingsJson=JsonUtility.ToJson(s)};var loaded=JsonUtility.FromJson<SavedTown>(JsonUtility.ToJson(snapshot));check(loaded.buildings.Count==town.buildings.Count&&loaded.minute==sim.minute&&loaded.regions.Count==town.regions.Count,"Save data JSON round trip");
                EditorUtility.DisplayDialog("Aftermath smoke tests",n+" checks passed. Runtime visual and interaction tests still need Play Mode.","OK");
            }catch(Exception ex){Debug.LogException(ex);EditorUtility.DisplayDialog("Aftermath smoke tests",ex.Message,"OK");}finally{DestroyImmediate(s);}}
    }
}
