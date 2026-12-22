using UnityEngine;
namespace Aftermath.Prototype
{
    public sealed class HumanoidCharacterCalibration : ScriptableObject
    {
        public GameObject model;
        public RuntimeAnimatorController controller;
        public AnimationClip clip;
        [Min(.01f)] public float scale=1;
        public float yaw;
        [Min(0)] public float nativeSpeed;
    }
}
