using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Aftermath.Prototype
{
    internal static class CharacterVisualTests
    {
        static void Check(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}

        static void CheckSpacing()
        {
            var colony=new BuildingState{x=10,y=20,w=5,h=8};
            Check(!ZombieSpacing.OutsideColony(new Vector2(12,24),colony,30),"Colony interior spawn allowed");
            Check(!ZombieSpacing.OutsideColony(new Vector2(44.99f,24),colony,30),"Spawn inside 30m buffer");
            Check(ZombieSpacing.OutsideColony(new Vector2(45,24),colony,30),"Exact buffer boundary rejected");
            Check(ZombieSpacing.OutsideColony(new Vector2(45.01f,24),colony,30),"Valid exterior spawn rejected");
            Check(!ZombieSpacing.OutsideColony(new Vector2(35,48),colony,30),"Diagonal spawn within buffer accepted");
            Check(ZombieSpacing.OutsideColony(new Vector2(12,24),colony,0),"Zero-radius option not disabled");

            var a=new ZombieActor{id=0,position=new Vector2(.8f,0)};
            var b=new ZombieActor{id=1,position=new Vector2(1.4f,0)};
            var actors=new List<ZombieActor>{a,b};
            var spacing=new ZombieSpacing((from,to)=>true);
            spacing.Rebuild(actors);
            Check(!ZombieSpacing.SpawnClear(new Vector2(1.1f,0),actors,.45f),"Overlapping spawn accepted");
            Check(ZombieSpacing.SpawnClear(new Vector2(2,0),actors,.45f),"Clear spawn rejected");
            spacing.Move(a,new Vector2(2,0),1.2f,.45f,1,.8f);
            Check(Vector2.Distance(a.position,b.position)>=.4499f,"Movement penetrated another zombie");
            Check(a.position!=new Vector2(2,0),"Movement tunneled through another zombie");
            for(int i=0;i<30;i++){
                spacing.Move(a,new Vector2(4,0),.12f,.45f,1,.8f);
                spacing.Move(b,new Vector2(4,0),.12f,.45f,1,.8f);
                Check(Vector2.Distance(a.position,b.position)>=.4499f,"Crowd movement created overlap");
            }
            Check(Mathf.Max(a.position.x,b.position.x)>2,"Crowd could not advance");

            a.position=new Vector2(.8f,0);b.position=new Vector2(.8f,0);
            spacing.Rebuild(actors);
            spacing.Move(a,a.position,.12f,.45f,1,.8f);
            Check(Vector2.Distance(a.position,b.position)>.1f,"Idle overlap was not relieved");

            // Recovery and normal steering must respect the same wall check.
            a.position=new Vector2(.9f,0);b.position=new Vector2(.85f,0);
            var wallSpacing=new ZombieSpacing((from,to)=>to.x<=1f);
            wallSpacing.Rebuild(actors);
            wallSpacing.Move(a,a.position,.2f,.45f,1,.8f);
            Check(a.position.x<=1f,"Overlap recovery crossed a wall");
            wallSpacing.Move(a,new Vector2(1.2f,0),.3f,.45f,1,.8f);
            Check(a.position.x<=1f,"Steering crossed a wall");
        }

        static void CheckHumanoid()
        {
            Check(Mathf.Abs(CharacterHumanoidAnimator.MeasuredSpeed(new Vector2(.21f,0f),.2f)-1.05f)<.0001f,"Humanoid speed is not measured in m/s");
            Check(CharacterHumanoidAnimator.MeasuredSpeed(new Vector2(.001f,0f),.2f)==0f,"Humanoid idle dead zone failed");
            Check(CharacterHumanoidAnimator.MeasuredSpeed(Vector2.one,0f)==0f,"Humanoid zero-dt speed failed");
            Check(Mathf.Abs(CharacterHumanoidAnimator.FacingYaw(Vector2.right)-90f)<.0001f,"Humanoid +X facing failed");
            Check(Mathf.Abs(CharacterHumanoidAnimator.FacingYaw(Vector2.up))<.0001f,"Humanoid +Z facing failed");
            var smooth=CharacterHumanoidAnimator.SmoothSpeed(0f,2.15f,.1f);
            Check(smooth>0f&&smooth<2.15f,"Humanoid speed did not blend");
            Check(CharacterHumanoidAnimator.SmoothSpeed(.01f,0f,.1f)==0f,"Humanoid idle did not settle");
            Check(CharacterHumanoidAnimator.SmoothSpeed(1.05f,0f,0f)==1.05f,"Humanoid pause changed speed");
            Check(CharacterHumanoidAnimator.PlaybackRate(0f,3.8f,2.15f)==0f,"Paused humanoid still animates");
            Check(CharacterHumanoidAnimator.PlaybackRate(3f,1.05f,2.15f)==3f,"Humanoid fast forward mismatch");
            Check(Mathf.Abs(CharacterHumanoidAnimator.PlaybackRate(1f,3.8f,2.15f)-3.8f/2.15f)<.0001f,"Humanoid jog cadence mismatch");
            var actor=new GameObject("Humanoid fallback test");
            try{
                var marker=actor.AddComponent<SpriteRenderer>();
                var humanoid=actor.AddComponent<CharacterHumanoidAnimator>();
                Check(!humanoid.Configure(null,null,marker,1f,0f,0f,2.15f),"Missing humanoid assets accepted");
                Check(!humanoid.HasArtwork&&marker.enabled,"Missing humanoid assets hid the marker");
                humanoid.SetDebugMode(true);
                Check(marker.enabled,"Humanoid debug mode hid fallback marker");
                humanoid.SetDebugMode(false);
                Check(marker.enabled,"Disabling humanoid debug mode hid fallback marker");
                humanoid.ResetForSpawn(1,0f,true);
                humanoid.Tick(Vector2.one,.1f,0f);
                humanoid.SetPlaybackRate(0f);
            }finally{Object.DestroyImmediate(actor);}
        }

        [MenuItem("Window/Aftermath Utilities/Characters/Run Visual Checks",false,21)]
        static void Run()
        {
            var owned=new List<Object>();
            try{
                // Direction order is screen S, SE, E, NE, N, NW, W, SW.
                foreach(float yaw in new[]{0f,30f,-90f,180f}){
                    var forward=WorldPlane.Forward(yaw);var right=new Vector2(forward.y,-forward.x);
                    for(int i=0;i<8;i++){
                        float a=i*45*Mathf.Deg2Rad;
                        var delta=-forward*Mathf.Cos(a)+right*Mathf.Sin(a);
                        Check(CharacterSpriteAnimator.DirectionIndex(delta,yaw)==i,"Wrong facing "+i+" at yaw "+yaw);
                    }
                }
                Check(CharacterSpriteAnimator.DirectionIndex(Vector2.zero,30,6)==6,"Idle lost last facing");
                // Cross the nominal 22.5 degree boundary but stay in the
                // hysteresis margin for the previous facing.
                float near=24*Mathf.Deg2Rad;
                Check(CharacterSpriteAnimator.DirectionIndex(new Vector2(Mathf.Sin(near),-Mathf.Cos(near)),0,0)==0,"Facing flicker margin failed");

                var texture=new Texture2D(80,40);owned.Add(texture);
                var sprites=new Sprite[32];
                for(int row=0;row<4;row++)for(int col=0;col<8;col++){
                    var sprite=Sprite.Create(texture,new Rect(col*10,(3-row)*10,10,10),new Vector2(.5f,0),10,0,SpriteMeshType.FullRect);
                    sprites[row*8+col]=sprite;owned.Add(sprite);
                }
                var shuffled=(Sprite[])sprites.Clone();Array.Reverse(shuffled);
                Check(CharacterProfileBuilder.TryMap(shuffled,out var directions,out var error),error);
                Check(!CharacterProfileBuilder.TryMap(new Sprite[31],out _,out _),"Invalid grid accepted");
                for(int col=0;col<8;col++){
                    Check(directions[col].idle==sprites[col],"Idle mapped incorrectly");
                    for(int row=0;row<3;row++)Check(directions[col].walk[row]==sprites[(row+1)*8+col],"Walk mapped incorrectly");
                }
                var profile=ScriptableObject.CreateInstance<CharacterVisualProfile>();owned.Add(profile);profile.directions=directions;
                Check(profile.IsComplete,"Valid profile rejected");

                var cameraObject=new GameObject("Character visual test camera");owned.Add(cameraObject);
                var camera=cameraObject.AddComponent<Camera>();camera.enabled=false;camera.transform.rotation=Quaternion.Euler(30,30,0);
                var agent=new GameObject("Character visual test agent");owned.Add(agent);
                var debug=new GameObject("Debug");debug.transform.SetParent(agent.transform);var marker=debug.AddComponent<SpriteRenderer>();
                var visual=new GameObject("Artwork");visual.transform.SetParent(agent.transform);var renderer=visual.AddComponent<SpriteRenderer>();
                var animator=agent.AddComponent<CharacterSpriteAnimator>();
                animator.Configure(profile,camera,renderer,marker);
                animator.ResetForSpawn(4,-.2f);
                Check(animator.Facing==4&&!animator.Moving&&renderer.sprite==sprites[4],"Spawn idle incorrect");
                Check(renderer.enabled&&!marker.enabled,"Artwork not enabled");
                Check(Vector3.Dot(visual.transform.up,Vector3.up)>.9999f,"Sprite is not upright");
                Check(Mathf.Abs(visual.transform.localScale.y*Mathf.Cos(30*Mathf.Deg2Rad)-profile.Scale)<.0001f,"Projected height changed");
                Check(Mathf.Abs(visual.transform.position.y-(-.2f+profile.footHeightOffset))<.0001f,"Foot anchor moved");
                var roster=ScriptableObject.CreateInstance<CharacterLibrary>();owned.Add(roster);
                var job=new LabProfession{name="Mechanic"};job.bonuses.strength=2;
                job.skills.Add(new LabSkill{skill="Repair",bonus=3});roster.professions.Add(job);
                var entry=new CharacterPoolEntry{characterId="lab-test",pool=CharacterPool.FemaleSurvivor,
                    model=agent,professionId=job.id,unique=true,displayName="Test"};
                entry.modifiers.strength=1;roster.prefabs.Add(entry);
                Check(roster.Pick(entry.pool,17,1)==entry.characterId,"Weighted character missing");
                Check(roster.Pick(entry.pool,17,2,new HashSet<string>{entry.characterId})=="","Unique character repeated");
                entry.disabled=true;
                Check(roster.Pick(entry.pool,17,3)==""&&roster.Resolve(entry.characterId,entry.pool)==entry,"Disabled profile broke an existing appearance");
                var state=new SurvivorState{id=3};roster.Initialise(state,entry,17);
                Check(state.attributes[0]==13&&state.profession=="Mechanic"&&state.skills[0].bonus==3,"Profile bonuses missing");
                state.skills[0].bonus=0;state.motion.walk=1;state.stamina=12;
                var restored=JsonUtility.FromJson<SurvivorState>(JsonUtility.ToJson(state));
                roster.Initialise(restored,entry,17);
                Check(restored.stamina==12&&job.skills[0].bonus==3&&roster.defaults.walk!=1,"Save or profile isolation failed");
                CheckSpacing();
                CheckHumanoid();
                var forward30=WorldPlane.Forward(30);
                animator.Tick(-forward30*.5f,.2f,-.2f);
                Check(animator.Moving&&animator.Facing==0&&animator.FrameIndex==1&&renderer.sprite==sprites[16],"Walking frame incorrect");
                animator.Tick(Vector2.zero,0,-.2f);
                Check(animator.Moving&&animator.FrameIndex==1,"Paused animation changed");
                animator.Tick(Vector2.zero,.1f,-.2f);
                Check(!animator.Moving&&animator.Facing==0&&renderer.sprite==sprites[0],"Idle transition failed");
                animator.SetDebugMode(true);Check(marker.enabled&&!renderer.enabled,"Debug toggle failed");
                animator.SetDebugMode(false);Check(!marker.enabled&&renderer.enabled,"Artwork toggle failed");
                agent.SetActive(false);agent.SetActive(true);animator.ResetForSpawn(7,0);
                Check(animator.Facing==7&&!animator.Moving&&animator.FrameIndex==0&&renderer.sprite==sprites[7],"Pooled visual retained previous state");
                animator.Configure(null,camera,renderer,marker);
                Check(!animator.HasArtwork&&marker.enabled&&!renderer.enabled,"Missing profile fallback failed");
                Debug.Log("Aftermath character visual checks passed: grid mapping, eight directions, hysteresis, walk/idle, pause, debug, pool reset, upright billboard, spacing, colony spawn buffer, humanoid speed, facing, pause, cadence and missing-model fallback.");
            }finally{for(int i=owned.Count-1;i>=0;i--)if(owned[i]!=null)Object.DestroyImmediate(owned[i]);}
        }
    }
}
