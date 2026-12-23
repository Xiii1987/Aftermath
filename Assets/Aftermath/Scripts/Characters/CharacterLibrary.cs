using System;
using System.Collections.Generic;
using UnityEngine;

namespace Aftermath.Prototype
{
    public enum CharacterPool { Zombie, MaleSurvivor, FemaleSurvivor }

    [CreateAssetMenu(menuName="Aftermath/Character Library",fileName="CharacterLibrary")]
    public sealed class CharacterLibrary : ScriptableObject
    {
        public List<HumanoidCharacterCalibration> characters=new List<HumanoidCharacterCalibration>();
        public HumanoidCharacterCalibration Find(string id,CharacterPool pool)
        {
            if(string.IsNullOrEmpty(id)||characters==null)return null;
            foreach(var c in characters)if(c&&c.pool==pool&&c.characterId==id&&c.model)return c;
            return null;
        }
        public string Pick(CharacterPool pool,int seed,int actorId)
        {
            if(characters==null)return "";
            var eligible=new List<HumanoidCharacterCalibration>();
            var ids=new HashSet<string>();
            foreach(var c in characters)
                if(c&&c.pool==pool&&c.model&&!string.IsNullOrEmpty(c.characterId)&&c.spawnWeight>0&&!float.IsInfinity(c.spawnWeight)&&ids.Add(c.characterId))eligible.Add(c);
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
