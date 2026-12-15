using UnityEngine;

namespace Aftermath.Prototype
{
    // Manually ticked by the local actor simulation, not by a separate Update.
    // No root motion, collider, Animator controller or gameplay authority.
    [DisallowMultipleComponent]
    public sealed class CharacterSpriteAnimator : MonoBehaviour
    {
        CharacterVisualProfile profile;
        SpriteRenderer sprite,marker;
        Camera camera;
        bool usable,debug,moving;
        int direction,frame;
        float phase,scale,surfaceY;
        public int Facing=>direction;
        public int FrameIndex=>frame;
        public bool Moving=>moving;
        public bool HasArtwork=>usable;

        public void Configure(CharacterVisualProfile visualProfile,Camera view,SpriteRenderer artwork,SpriteRenderer debugMarker)
        {
            profile=visualProfile;camera=view;sprite=artwork;marker=debugMarker;
            usable=profile!=null&&profile.IsComplete&&sprite!=null&&camera!=null;
            if(usable){
                scale=profile.Scale;
                if(profile.spriteMaterial!=null)sprite.sharedMaterial=profile.spriteMaterial;
                sprite.color=Color.white;
            }
            ResetForSpawn(0,0);
        }
        public void ResetForSpawn(int id,float groundHeight)
        {
            // No simulation RNG: cosmetic variation must not change seeded behaviour.
            direction=(id&int.MaxValue)%8;frame=0;phase=0;moving=false;surfaceY=groundHeight;
            if(usable)RefreshSprite();
            SetDebugMode(debug);
        }
        public void SetDebugMode(bool show)
        {
            debug=show;
            if(marker!=null)marker.enabled=debug||!usable;
            if(sprite!=null)sprite.enabled=usable&&!debug;
        }
        // Quantize horizontal movement relative to camera azimuth, not the
        // foreshortened screen projection. A small boundary margin reduces flicker.
        public static int DirectionIndex(Vector2 delta,float yaw,int previous=-1)
        {
            if(delta.sqrMagnitude<1e-12f)return previous>=0&&previous<8?previous:0;
            var forward=WorldPlane.Forward(yaw);
            var right=new Vector2(forward.y,-forward.x);
            float angle=Mathf.Repeat(Mathf.Atan2(Vector2.Dot(delta,right),-Vector2.Dot(delta,forward))*Mathf.Rad2Deg,360f);
            if(previous>=0&&previous<8&&Mathf.Abs(Mathf.DeltaAngle(previous*45f,angle))<=27.5f)return previous;
            return Mathf.FloorToInt((angle+22.5f)/45f)%8;
        }
        public void Tick(Vector2 displacement,float dt,float groundHeight)
        {
            if(!usable||dt<=0)return;
            surfaceY=groundHeight;
            float threshold=Mathf.Max(0,profile.movementThreshold)*dt;
            bool walk=displacement.sqrMagnitude>1e-12f&&displacement.sqrMagnitude>=threshold*threshold;
            int facing=walk?DirectionIndex(displacement,camera.transform.eulerAngles.y,direction):direction;
            if(walk!=moving){moving=walk;phase=0;frame=0;}
            direction=facing;
            if(moving){
                int count=profile.FrameCount(direction);
                float advance=profile.distanceDrivenWalk?displacement.magnitude*count/Mathf.Max(.1f,profile.walkCycleDistance):dt*Mathf.Max(.1f,profile.walkFramesPerSecond);
                phase=Mathf.Repeat(phase+advance,count);
                frame=Mathf.FloorToInt(phase);
            }else frame=0;
            RefreshSprite();
        }
        void RefreshSprite()
        {
            var next=profile.Frame(direction,moving,frame);
            if(sprite.sprite!=next)sprite.sprite=next;
            var t=sprite.transform;
            var anchor=new Vector2(Mathf.Clamp01(profile.footAnchor.x)*next.rect.width,Mathf.Clamp01(profile.footAnchor.y)*next.rect.height);
            var offset=profile.useSpritePivots?Vector2.zero:(next.pivot-anchor)*(scale/next.pixelsPerUnit);
            // Keep the quad vertical, so its head does not lean into nearby walls.
            // Compensate the orthographic projection, keeping the original on-screen height.
            var rotation=Quaternion.Euler(0,camera.transform.eulerAngles.y,0);
            float compensation=1f/Mathf.Max(.15f,Mathf.Abs(Vector3.Dot(camera.transform.up,Vector3.up)));
            var foot=new Vector3(transform.position.x,surfaceY+profile.footHeightOffset,transform.position.z);
            t.SetPositionAndRotation(foot+rotation*new Vector3(offset.x,offset.y*compensation,0),rotation);
            t.localScale=new Vector3(scale,scale*compensation,scale);
        }
    }
}
