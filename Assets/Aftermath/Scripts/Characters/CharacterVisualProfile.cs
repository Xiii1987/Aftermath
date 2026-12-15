using System;
using UnityEngine;

namespace Aftermath.Prototype
{
    // Visual data only. A future Character Workshop can author the same profiles.
    // Direction order is camera-relative: S, SE, E, NE, N, NW, W, SW.
    [CreateAssetMenu(menuName="Aftermath/Character Visual Profile",fileName="Character Visual Profile")]
    public sealed class CharacterVisualProfile : ScriptableObject
    {
        [Serializable] public sealed class DirectionFrames
        {
            public Sprite idle;
            public Sprite[] walk = new Sprite[0];
        }
        public string displayName = "Zombie 01";
        [Min(.1f)] public float spriteHeight = 1.65f; // height of the reference sprite rectangle in world units
        [Min(.1f)] public float walkFramesPerSecond = 6f;
        [Tooltip("Advance the walk cycle by actual ground distance instead of time. Off by default for legacy profiles.")]
        public bool distanceDrivenWalk;
        [Tooltip("Metres travelled during one complete left/right stride cycle.")]
        [Min(.1f)] public float walkCycleDistance=1.5f;
        [Min(0f)] public float movementThreshold = .025f;
        [Tooltip("Use the foot pivots authored in Unity's Sprite Editor. Disable for a shared normalized anchor.")]
        public bool useSpritePivots = true;
        [Tooltip("Normalized foot anchor used only when sprite pivots are disabled.")]
        public Vector2 footAnchor = new Vector2(.5f,.06f);
        public float footHeightOffset = .012f;
        public Material spriteMaterial; // optional; default SpriteRenderer material otherwise
        public DirectionFrames[] directions = new DirectionFrames[8];
        public bool IsComplete
        {
            get
            {
                if(directions==null||directions.Length!=8)return false;
                foreach(var d in directions){
                    if(d==null||d.idle==null||d.walk==null||d.walk.Length==0)return false;
                    foreach(var s in d.walk)if(s==null)return false;
                }
                return true;
            }
        }
        public int FrameCount(int direction)=>directions[direction].walk.Length;
        public Sprite Frame(int direction,bool moving,int frame)
        {
            var d=directions[direction];
            return moving?d.walk[frame%d.walk.Length]:d.idle;
        }
        public float Scale
        {
            get
            {
                var s=directions[0].idle;
                return Mathf.Max(.1f,spriteHeight)*s.pixelsPerUnit/Mathf.Max(1,s.rect.height);
            }
        }
    }
}
