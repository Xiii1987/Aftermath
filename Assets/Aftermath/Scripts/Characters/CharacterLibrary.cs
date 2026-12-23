using System;
using System.Collections.Generic;
using UnityEngine;

namespace Aftermath.Prototype
{
    public enum CharacterPool { Zombie, MaleSurvivor, FemaleSurvivor }

    [Serializable]
    public sealed class CharacterPoolEntry
    {
        public string characterId;
        public CharacterPool pool;
        public GameObject model;
        [Min(0)] public float spawnWeight=1;
        // Imported prefabs use the shared scene controllers and reference speeds.
        // These optional overrides preserve settings from older calibration assets.
        public RuntimeAnimatorController controller;
        public Texture2D portrait;
        public float scale=1, yaw, footOffset=.002f, nativeSpeed;
        public static CharacterPoolEntry FromCalibration(HumanoidCharacterCalibration c)
            =>new CharacterPoolEntry{characterId=c.characterId,pool=c.pool,model=c.model,spawnWeight=c.spawnWeight,
                controller=c.controller,portrait=c.portrait,scale=c.scale,yaw=c.yaw,footOffset=c.footOffset,nativeSpeed=c.nativeSpeed};
    }

    [CreateAssetMenu(menuName="Aftermath/Character Library",fileName="CharacterLibrary")]
    public sealed class CharacterLibrary : ScriptableObject
    {
        public List<CharacterPoolEntry> prefabs=new List<CharacterPoolEntry>();
        [HideInInspector] public List<HumanoidCharacterCalibration> characters=new List<HumanoidCharacterCalibration>();
        public HumanoidCharacterCalibration Find(string id,CharacterPool pool)
        {
            if(string.IsNullOrEmpty(id)||characters==null)return null;
            foreach(var c in characters)if(c&&c.pool==pool&&c.characterId==id&&c.model)return c;
            return null;
        }
        public IEnumerable<CharacterPoolEntry> Entries(CharacterPool pool)
        {
            var ids=new HashSet<string>();
            if(prefabs!=null)foreach(var e in prefabs)
                if(e!=null&&e.pool==pool&&e.model&&!string.IsNullOrEmpty(e.characterId)&&ids.Add(e.characterId))yield return e;
            if(characters!=null)foreach(var c in characters)
                if(c&&c.pool==pool&&c.model&&!string.IsNullOrEmpty(c.characterId)&&ids.Add(c.characterId))yield return CharacterPoolEntry.FromCalibration(c);
        }
        public CharacterPoolEntry Resolve(string id,CharacterPool pool)
        {
            if(string.IsNullOrEmpty(id))return null;
            foreach(var e in Entries(pool))if(e.characterId==id)return e;
            return null;
        }
        public string Pick(CharacterPool pool,int seed,int actorId)
        {
            var eligible=new List<CharacterPoolEntry>();
            foreach(var e in Entries(pool))
                if(e.spawnWeight>0&&!float.IsInfinity(e.spawnWeight))eligible.Add(e);
            eligible.Sort((a,b)=>string.CompareOrdinal(a.characterId,b.characterId));
            double total=0;foreach(var c in eligible)total+=c.spawnWeight;
            if(total<=0)return "";
            var rng=new System.Random(unchecked(seed*397^actorId*7919^(int)pool*104729));
            double roll=rng.NextDouble()*total;
            foreach(var c in eligible){roll-=c.spawnWeight;if(roll<0)return c.characterId;}
            return eligible[eligible.Count-1].characterId;
        }
    }
}
