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
                Debug.Log("Aftermath character visual checks passed: grid mapping, eight directions, hysteresis, walk/idle, pause, debug and pool reset.");
            }finally{for(int i=owned.Count-1;i>=0;i--)if(owned[i]!=null)Object.DestroyImmediate(owned[i]);}
        }
    }
}
