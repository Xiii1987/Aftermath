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

        [MenuItem("Aftermath/Characters/Run Visual Checks",false,21)]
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
                var second=new Sprite[32];
                for(int row=0;row<4;row++)for(int col=0;col<8;col++){
                    second[row*8+col]=Sprite.Create(texture,new Rect(col*10,(3-row)*10,10,10),new Vector2(.5f,0),10,0,SpriteMeshType.FullRect);
                    owned.Add(second[row*8+col]);
                }
                Check(CharacterProfileBuilder.TryCombine(shuffled,second,directions,out var eight,out error),error);
                for(int col=0;col<8;col++){
                    Check(eight[col].idle==sprites[col]&&eight[col].walk.Length==8,"Combined profile lost idle or walk count");
                    for(int row=0;row<4;row++){
                        Check(eight[col].walk[row]==sprites[row*8+col],"Sheet A phase order incorrect");
                        Check(eight[col].walk[row+4]==second[row*8+col],"Sheet B phase order incorrect");
                    }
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
                CheckSpacing();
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
                profile.directions=eight;profile.distanceDrivenWalk=true;profile.walkCycleDistance=2f;
                animator.Configure(profile,camera,renderer,marker);
                animator.ResetForSpawn(0,0);
                for(int k=1;k<=8;k++){
                    animator.Tick(-forward30*.25f,.1f,0);
                    Check(animator.FrameIndex==k%8,"Eight-frame distance cycle failed at phase "+k);
                    Check(renderer.sprite==eight[0].walk[k%8],"Eight-frame sprite selection failed");
                }
                animator.Tick(Vector2.zero,.1f,0);Check(renderer.sprite==eight[0].idle,"Eight-frame idle lost");
                animator.Configure(null,camera,renderer,marker);
                Check(!animator.HasArtwork&&marker.enabled&&!renderer.enabled,"Missing profile fallback failed");
                Debug.Log("Aftermath character visual checks passed: grid mapping, eight directions, hysteresis, walk/idle, pause, debug, pool reset, upright billboard, spacing and colony spawn buffer.");
            }finally{for(int i=owned.Count-1;i>=0;i--)if(owned[i]!=null)Object.DestroyImmediate(owned[i]);}
        }
    }
}
