using System;
using UnityEngine;

namespace Aftermath.Prototype
{
    public enum BuildingKind { House, Shop, Pharmacy, Workshop, Warehouse, Allotment }
    public enum Resource { Food, Water, Medicine, Materials, Fuel }
    public enum Module { Weather, Loot, Decay, Vegetation, Population, Infrastructure, Fire, Contamination, Wildlife, Factions }
    [Serializable] public class LootEntry { public Resource resource; [Range(0,1)] public float probability = 0.8f; [Min(0)] public int minimum = 1, maximum = 8; }
    [Serializable] public class LootTable { public BuildingKind kind; public LootEntry[] entries; }
    [CreateAssetMenu(menuName="Aftermath/Sandbox Preset", fileName="SandboxPreset")]
    public sealed class SandboxSettings : ScriptableObject
    {
        public int seed = 11388;
        [Range(6,12)] public int survivors = 6;
        [Range(12,100)] public int visibleZombieCap = 42;
        [HideInInspector] public int zombiesPerRegion = 24; // legacy preset field
        [Min(0)] public int zombiesPerChunk=100;
        [Range(0,3650)] public int startDay = 0;
        [Range(0,23)] public int startHour = 8;
        [Min(1)] public float realMinutesPerDay = 18;
        [Header("Enabled world systems")]
        public bool weather = true, loot = true, decay = true, vegetation = true, population = true,
            infrastructure = true, fire = true, contamination = true, wildlife = true, factions = true;
        [Header("Initial state (0–1)")]
        [Range(0,1)] public float initialCondition = .95f, initialLoot = .9f, initialVegetation = .06f,
            initialPower = .85f, initialWater = .9f;
        [Header("Rates (per game day unless stated)")]
        [Range(0,1)] public float rainChancePerHour = .35f, stormChancePerHour = .025f;
        [Range(0,1)] public float lightningChancePerHour = .08f;
        [Range(0,1)] public float lootLossPerDay = .015f, foodSpoilagePerDay = .035f, decayPerDay = .002f,
            growthPerDay = .012f, powerFailurePerDay = .012f, contaminationPerDay = .018f,
            fireSpreadPerTenMinutes = .08f, fireDamagePerTenMinutes = .035f, migrationPerHour = .10f;
        [Header("Local NPC tuning (not processed by world simulation)")]
        [Min(0)] public float hungerPerHour = 5, thirstPerHour = 9, fatiguePerHour = 4;
        [Min(.1f)] public float survivorSpeed = 3.8f, zombieSpeed = 1.5f;
        [Header("Local combat and navigation (prototype values)")]
        public bool survivorCombat=true, threatAvoidance=true, zombieGrouping=true;
        [Min(0)] public float survivorAttackDamage=20, zombieAttackDamage=5;
        [Min(.1f)] public float survivorAttackCooldown=.8f, zombieAttackCooldown=1;
        [Min(.2f)] public float meleeRange=1.05f;
        [Min(1)] public float threatDetection=8, zombieDetection=9, zombieGatherRadius=12;
        [Min(.2f)] public float avoidanceRadius=2.4f, zombieGroupSpacing=1.5f;
        [Header("Zombie spacing and spawning")]
        public bool zombieSeparationEnabled=true;
        [Range(.2f,2f)] public float zombieSeparation=.45f;
        [Range(0,2)] public float zombieSeparationStrength=1f;
        [Range(.2f,3f)] public float zombieNeighborRadius=.8f;
        [Tooltip("Minimum distance from the colony building bounds for newly activated zombies. Does not restrict movement.")]
        [Range(0,100)] public float zombieColonySpawnRadius=30f;
        [Range(0,100)] public float retreatHealth=35;
        [Min(0)] public int threatCost=65;
        [Range(10,300)] public float scavengeRadius=100;
        [Range(64,2048)] public int survivorRouteBudget=512;
        public bool traceSurvivorRoutes;
        [Min(.2f)] public float repathInterval=.75f;
        public bool randomizeNamesEachRun=true;
        [HideInInspector] public string[] firstNames={"Oliver","George","Harry","Jack","Noah","Thomas","Charlie","Alfie","Arthur","Daniel","Adam","Ben","Liam","Samuel","Molly","Emily","Amelia","Grace","Ellie","Chloe","Hannah","Sophie","Jessica","Megan","Lucy","Sarah","Beth","Holly","Aisha","Priya","Niamh","Jamie"};
        public string[] maleFirstNames={"Oliver","George","Harry","Jack","Noah","Thomas","Charlie","Alfie","Arthur","Daniel","Adam","Ben","Liam","Samuel","Jamie"};
        public string[] femaleFirstNames={"Molly","Emily","Amelia","Grace","Ellie","Chloe","Hannah","Sophie","Jessica","Megan","Lucy","Sarah","Beth","Holly","Aisha","Priya","Niamh"};
        public string[] FirstNamesFor(SurvivorGender gender)=>gender==SurvivorGender.Female?femaleFirstNames:maleFirstNames;
        public SurvivorGender InferLegacyGender(string name,int id){
            // Old saves did not store gender. Retain their names and infer where possible.
            string first=(name??"").Trim().Split(' ')[0];
            bool male=maleFirstNames!=null&&Array.Exists(maleFirstNames,n=>string.Equals(n,first,StringComparison.OrdinalIgnoreCase));
            bool female=femaleFirstNames!=null&&Array.Exists(femaleFirstNames,n=>string.Equals(n,first,StringComparison.OrdinalIgnoreCase));
            if(male!=female)return female?SurvivorGender.Female:SurvivorGender.Male;
            return (id&1)==0?SurvivorGender.Male:SurvivorGender.Female;
        }
        public string[] surnames={"Smith","Jones","Taylor","Brown","Williams","Evans","Wilson","Clarke","Whitehouse","Palmer","Turner","Hughes","Walker","Green","Davies","Patel","Khan","Shaw","Price","Bennett","Harris","Morris","Cooper","Wright","Wood","Hall","Roberts","Reed"};
        [Header("Per-building loot tables")]
        public LootTable[] lootTables = DefaultTables();
        public bool IsEnabled(Module m) { switch(m) {
            case Module.Weather:return weather; case Module.Loot:return loot; case Module.Decay:return decay;
            case Module.Vegetation:return vegetation; case Module.Population:return population;
            case Module.Infrastructure:return infrastructure; case Module.Fire:return fire;
            case Module.Contamination:return contamination; case Module.Wildlife:return wildlife; case Module.Factions:return factions; default:return false;
        }}
        public void SetEnabled(Module m,bool value) { switch(m) {
            case Module.Weather:weather=value;break; case Module.Loot:loot=value;break; case Module.Decay:decay=value;break;
            case Module.Vegetation:vegetation=value;break; case Module.Population:population=value;break;
            case Module.Infrastructure:infrastructure=value;break; case Module.Fire:fire=value;break;
            case Module.Contamination:contamination=value;break; case Module.Wildlife:wildlife=value;break; case Module.Factions:factions=value;break;
        }}
        static LootEntry E(Resource r,float p,int a,int b) { return new LootEntry{resource=r,probability=p,minimum=a,maximum=b}; }
        static LootTable T(BuildingKind k,params LootEntry[] e) { return new LootTable{kind=k,entries=e}; }
        public static LootTable[] DefaultTables() { return new[]{
            T(BuildingKind.House,E(Resource.Food,.9f,4,12),E(Resource.Water,.95f,4,14),E(Resource.Medicine,.35f,1,3),E(Resource.Materials,.65f,1,5)),
            T(BuildingKind.Shop,E(Resource.Food,1,16,36),E(Resource.Water,1,12,28),E(Resource.Medicine,.35f,1,4)),
            T(BuildingKind.Pharmacy,E(Resource.Medicine,1,12,26),E(Resource.Water,.75f,3,10),E(Resource.Food,.35f,2,6)),
            T(BuildingKind.Workshop,E(Resource.Materials,1,12,30),E(Resource.Fuel,.85f,4,12),E(Resource.Water,.45f,3,8)),
            T(BuildingKind.Warehouse,E(Resource.Materials,.95f,15,40),E(Resource.Food,.75f,10,28),E(Resource.Water,.8f,8,24),E(Resource.Fuel,.7f,5,16)),
            T(BuildingKind.Allotment,E(Resource.Food,1,5,16),E(Resource.Water,.65f,3,12),E(Resource.Materials,.5f,1,5))}; }
        public LootTable Table(BuildingKind k) { if(lootTables!=null) foreach(var t in lootTables) if(t!=null&&t.kind==k)return t; return null; }
    }
}
