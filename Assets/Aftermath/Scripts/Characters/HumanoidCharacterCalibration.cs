using UnityEngine;
namespace Aftermath.Prototype
{
    public sealed class HumanoidCharacterCalibration : ScriptableObject
    {
        [HideInInspector] public string characterId;
        public CharacterPool pool;
        [Min(0)] public float spawnWeight=1;
        public Texture2D portrait;
        public float footOffset=.002f;
        public GameObject model;
        public RuntimeAnimatorController controller;
        public AnimationClip clip;
        [Min(.01f)] public float scale=1;
        public float yaw;
        [Min(0)] public float nativeSpeed;
    }
}
