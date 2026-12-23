using System;
using System.Collections.Generic;
using UnityEngine;

namespace Aftermath.Prototype
{
    [Serializable] public sealed class ZombieRecord
    {
        public int id,region;
        public Vector2 position;
        public float health=100;
        public string appearanceId;
        public bool alive=true;
        [NonSerialized] public bool active;
    }
    // The present world has one baked chunk (0,0). Records never depend on a view.
    public sealed class ZombiePopulation
    {
        readonly Town town;
        readonly List<Vector2>[] cells;
        readonly List<ZombieRecord>[] byRegion;
        public readonly List<ZombieRecord> records;
        int nextId;
        public ZombiePopulation(Town town,SandboxSettings settings,List<ZombieRecord> saved=null,Func<int,string> appearance=null)
        {
            this.town=town;cells=new List<Vector2>[town.regions.Count];byRegion=new List<ZombieRecord>[cells.Length];
            for(int i=0;i<cells.Length;i++){cells[i]=new List<Vector2>();byRegion[i]=new List<ZombieRecord>();}
            for(int y=0;y<Town.Height;y++)for(int x=0;x<Town.Width;x++){
                if(!town.Walk(x,y))continue;
                var pos=Town.Center(new Vector2Int(x,y));
                if(ZombieSpacing.OutsideColony(pos,town.Colony,Mathf.Max(0,settings.zombieColonySpawnRadius)))cells[Town.RegionAt(pos)].Add(pos);
            }
            records=saved??new List<ZombieRecord>();
            if(saved==null){
                var rng=new System.Random(town.seed^43127);
                for(int region=0;region<cells.Length;region++){
                    int count=town.regions[region].zombies;var available=cells[region];
                    if(count>0&&available.Count==0){ // legacy migration could enter a fully excluded region
                        int dest=NearestEligible(region);if(dest<0)throw new InvalidOperationException("No valid zombie cells.");
                        for(int n=0;n<count;n++)Create(dest,cells[dest][rng.Next(cells[dest].Count)],appearance);
                    }else{
                        var shuffled=new List<Vector2>(available);
                        for(int n=0;n<count;n++){int k=n%shuffled.Count,j=rng.Next(k,shuffled.Count);var p=shuffled[j];shuffled[j]=shuffled[k];shuffled[k]=p;Create(region,p,appearance);}
                    }
                }
            }else{
                var ids=new HashSet<int>();
                foreach(var z in records){
                    if(z==null||z.id<0||!ids.Add(z.id)||z.region<0||z.region>=cells.Length||float.IsNaN(z.health)||float.IsInfinity(z.health)||float.IsNaN(z.position.x)||float.IsNaN(z.position.y)||float.IsInfinity(z.position.x)||float.IsInfinity(z.position.y))throw new InvalidOperationException("Invalid zombie record.");
                    var p=Town.Cell(z.position);
                    if(z.alive&&(!town.Walk(p.x,p.y)||Town.RegionAt(z.position)!=z.region||z.health<=0))throw new InvalidOperationException("Invalid living zombie position or health.");
                    z.active=false;nextId=Math.Max(nextId,z.id+1);if(z.alive)byRegion[z.region].Add(z);
                }
            }
            Recount();
        }
        int NearestEligible(int region){int best=-1,dist=int.MaxValue;for(int i=0;i<cells.Length;i++)if(cells[i].Count>0){int d=Math.Abs(i%Town.RegionCols-region%Town.RegionCols)+Math.Abs(i/Town.RegionCols-region/Town.RegionCols);if(d<dist){dist=d;best=i;}}return best;}
        void Create(int region,Vector2 position,Func<int,string> appearance){
            int id=nextId++;var z=new ZombieRecord{id=id,region=region,position=position,appearanceId=appearance?.Invoke(id)??""};records.Add(z);byRegion[region].Add(z);
        }
        void Recount(){foreach(var r in town.regions)r.zombies=byRegion[r.id].Count;town.zombieKills=records.FindAll(z=>!z.alive).Count;town.initialZombies=records.Count;}
        public List<ZombieRecord> InRegion(int region)=>byRegion[region];
        public int Count(int region)=>byRegion[region].Count;
        public void Move(ZombieRecord z,int region,Vector2 position){
            if(!z.alive)return;
            if(z.region!=region){byRegion[z.region].Remove(z);town.regions[z.region].zombies--;z.region=region;byRegion[region].Add(z);town.regions[region].zombies++;}
            z.position=position;
        }
        public void Kill(ZombieRecord z){
            if(!z.alive)return;z.alive=false;z.active=false;z.health=0;byRegion[z.region].Remove(z);town.regions[z.region].zombies--;town.zombieKills++;
        }
        public void MigrateRecord(ZombieRecord z,int to,System.Random rng){
            if(z.active||!z.alive||z.region==to||cells[to].Count==0)return;
            Move(z,to,cells[to][rng.Next(cells[to].Count)]);
        }
        public void AddLegacyDeaths(int count){for(int i=0;i<count;i++)records.Add(new ZombieRecord{id=nextId++,alive=false,health=0});Recount();}
    }
}
