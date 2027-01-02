using System;
using System.Collections.Generic;
using UnityEngine;

namespace Aftermath.Prototype
{
    public enum CharacterPool { Zombie, MaleSurvivor, FemaleSurvivor }

    [Serializable] public class LabStats {
        public int strength,dexterity,constitution,intelligence,wisdom,charisma;
        public int[] Values()=>new[]{strength,dexterity,constitution,intelligence,wisdom,charisma};
    }
    [Serializable] public class LabProfession {
        public string id=Guid.NewGuid().ToString("N"),name="New profession";
        public LabStats bonuses=new LabStats();
        public List<LabSkill> skills=new List<LabSkill>();
    }
    [Serializable] public class LabSkill { public string skill; public int bonus; }
    [Serializable] public class LabMovement {
        [Min(.1f)] public float walk=1.45f,jog=2.6f;
        [Tooltip("Zero uses Sandbox survivor speed.")] [Min(0)] public float sprint;
        [Min(1)] public float capacity=100;
        [Min(0)] public float drain=100f/60f,recovery=100f/20f;
        [SerializeField,HideInInspector] int timingVersion;
        // Only migrate the untouched old shared defaults; individual overrides stay authored.
        internal void UpgradeLegacyTiming(){
            if(timingVersion!=0)return;
            if(Mathf.Approximately(capacity,100)&&Mathf.Approximately(drain,12)&&Mathf.Approximately(recovery,8)){
                drain=capacity/60;recovery=capacity/20;
            }
            timingVersion=1;
        }
        [Range(.1f,1)] public float resume=.65f;
        public LabMovement Copy()=>(LabMovement)MemberwiseClone();
    }
    [Serializable]
    public sealed class CharacterPoolEntry
    {
        public string characterId;
        public string displayName,professionId;
        public bool fixedName,unique,disabled,overrideMovement;
        [Range(18,100)] public int age=35;
        public LabStats modifiers=new LabStats();
        public LabMovement movement=new LabMovement();
        public AnimationClip idleClip;
        [Min(0)] public float zombieWalk,zombieRun,sight,damage,cooldown;
        public Vector2 portraitOffset;
        [Range(.4f,2.5f)] public float portraitZoom=1;
        public float portraitYaw;
        public Color portraitBackground=new Color(.16f,.18f,.2f);
        public string Label=>!string.IsNullOrWhiteSpace(displayName)?displayName.Trim():model?model.name:characterId;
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
        public LabMovement defaults=new LabMovement();
        public const float MaxCurveDistance=12f;
        const float ShallowDefault=6, GentleDefault=4, MediumDefault=2, SharpDefault=0;
        [Range(0,MaxCurveDistance)] public float curveDistance0To15=ShallowDefault;
        [Range(0,MaxCurveDistance)] public float curveDistance15To30=GentleDefault;
        [Range(0,MaxCurveDistance)] public float curveDistance30To45=MediumDefault;
        [Range(0,MaxCurveDistance)] public float curveDistance45To180=SharpDefault;
        internal static float CurveDistance(CharacterLibrary library,float angle){
            float distance=angle<=15?(library?library.curveDistance0To15:ShallowDefault):
                angle<=30?(library?library.curveDistance15To30:GentleDefault):
                angle<=45?(library?library.curveDistance30To45:MediumDefault):
                (library?library.curveDistance45To180:SharpDefault);
            return Mathf.Clamp(distance,0,MaxCurveDistance);
        }
        [Range(0,.45f)] public float pathClearance=.18f;
        public const float DefaultObstacleClearance=.6f, MinimumBodyClearance=.3f, MaximumObstacleClearance=1f;
        [Range(MinimumBodyClearance,MaximumObstacleClearance)] public float preferredObstacleClearance=DefaultObstacleClearance;
        internal static float BodyClearance(CharacterLibrary library)=>
            Mathf.Max(MinimumBodyClearance,library?Mathf.Clamp(library.pathClearance,0,.45f):.18f);
        internal static float ObstacleClearance(CharacterLibrary library)=>
            Mathf.Max(BodyClearance(library),library?Mathf.Clamp(library.preferredObstacleClearance,MinimumBodyClearance,MaximumObstacleClearance):DefaultObstacleClearance);
        void OnEnable(){defaults?.UpgradeLegacyTiming();}
        public LabStats baseStats=new LabStats{strength=10,dexterity=10,constitution=10,intelligence=10,wisdom=10,charisma=10};
        public int minimum=1,maximum=20;
        [Range(0,10)] public int variation;
        public List<LabProfession> professions=new List<LabProfession>();
        public LabProfession Profession(string id)=>string.IsNullOrEmpty(id)?null:professions?.Find(p=>p!=null&&p.id==id);
        public void Initialise(SurvivorState state,CharacterPoolEntry entry,int seed){
            if(state.attributes?.Length==6){
                if(entry==null||!entry.overrideMovement)state.motion?.UpgradeLegacyTiming();
                return;
            }
            if(entry==null)return;
            var job=Profession(entry.professionId);
            state.age=entry.age;state.profession=job?.name??"";
            state.skills=job?.skills?.ConvertAll(s=>new LabSkill{skill=s.skill,bonus=s.bonus})??new List<LabSkill>();
            var stats=baseStats.Values();var bonus=job?.bonuses?.Values();var personal=entry.modifiers?.Values();
            var random=new System.Random(unchecked(seed*397^state.id*131));
            for(int i=0;i<6;i++)stats[i]=Mathf.Clamp(stats[i]+(bonus?[i]??0)+(personal?[i]??0)+random.Next(-variation,variation+1),minimum,Mathf.Max(minimum,maximum));
            state.attributes=stats;
            var motion=entry.overrideMovement?entry.movement:defaults;
            state.motion=motion?.Copy()??new LabMovement();
            state.stamina=state.motion.capacity;
        }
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
        public string Pick(CharacterPool pool,int seed,int actorId,HashSet<string> taken=null)
        {
            var eligible=new List<CharacterPoolEntry>();
            foreach(var e in Entries(pool))
                if(!e.disabled&&(!e.unique||taken==null||!taken.Contains(e.characterId))&&e.spawnWeight>0&&!float.IsInfinity(e.spawnWeight))eligible.Add(e);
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
