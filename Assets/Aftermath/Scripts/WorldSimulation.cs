using System;
using System.Collections.Generic;
using UnityEngine;

namespace Aftermath.Prototype
{
    public enum WeatherKind { Clear, Cloudy, Rain, Storm, Fog, Snow }
    public enum RequestKind { Ignite, Noise, Damage, Extinguish }
    public struct WorldRequest { public RequestKind kind; public int target; public float amount; public WorldRequest(RequestKind k,int t,float a){kind=k;target=t;amount=a;} }
    [Serializable] public sealed class SimulationEvent
    {
        public int minute;
        public string message,kind,location;
        public int[] survivorIds;
        public bool colony;
        [NonSerialized] string displayCache,displayMessage;
        [NonSerialized] int displayMinute;
        public string Display{
            get{
                if(displayCache==null||displayMinute!=minute||displayMessage!=message){
                    displayMinute=minute;displayMessage=message;
                    displayCache=$"Day {minute/1440+1}  {minute/60%24:00}:{minute%60:00}  {message}";
                }
                return displayCache;
            }
        }
    }
    // No NPC references. Each scheduled module reads world state, or submits a generic request.
    public sealed class WorldSimulation
    {
        sealed class Job { public Module module; public int interval; public Action run; }
        readonly List<Job> jobs=new List<Job>(); readonly Queue<WorldRequest> requests=new Queue<WorldRequest>();
        public readonly Town town; public readonly SandboxSettings settings;
        public SurfaceWeather surfaces;
        public SurfaceRates surfaceRates = new SurfaceRates();
        public int minute; public WeatherKind weather=WeatherKind.Cloudy; public float temperature=12, rain, wind=.2f;
        public Func<int,int> ActiveZombieCount;
        public readonly List<string> log=new List<string>(); public bool dirty=true;
        public ZombiePopulation PopulationRecords {get;private set;}
        public readonly List<SimulationEvent> history=new List<SimulationEvent>();
        readonly Dictionary<int,List<SimulationEvent>> personalHistory=new Dictionary<int,List<SimulationEvent>>();
        readonly List<SimulationEvent> colonyHistory=new List<SimulationEvent>();
        public IReadOnlyList<SimulationEvent> Events(int survivorId=-1,bool colonyOnly=false){
            if(survivorId>=0)return personalHistory.TryGetValue(survivorId,out var entries)?entries:(IReadOnlyList<SimulationEvent>)Array.Empty<SimulationEvent>();
            return colonyOnly?colonyHistory:history;
        }
        public void RestoreHistory(List<SimulationEvent> events){
            history.Clear();personalHistory.Clear();colonyHistory.Clear();log.Clear();
            if(events!=null)foreach(var e in events)if(e!=null)Append(e);
        }
        public void EnablePersistentPopulation(List<ZombieRecord> saved,Func<int,string> appearance,int legacyDeaths=0){
            PopulationRecords=new ZombiePopulation(town,settings,saved,appearance);
            if(saved==null&&legacyDeaths>0)PopulationRecords.AddLegacyDeaths(legacyDeaths);
        }
        void Append(SimulationEvent e){
            history.Add(e);if(e.colony)colonyHistory.Add(e);
            if(e.survivorIds!=null)foreach(int id in new HashSet<int>(e.survivorIds)){
                if(!personalHistory.TryGetValue(id,out var list)){list=new List<SimulationEvent>();personalHistory[id]=list;}list.Add(e);
            }
            log.Add(e.Display);if(log.Count>80)log.RemoveAt(0);
        }
        public int Day=>minute/1440; public int Hour=>minute/60%24; public int MinuteOfHour=>minute%60;
        static readonly string[] Seasons={"Winter","Spring","Summer","Autumn"};
        public string Season=>Seasons[(Day%360+30)/90%4];
        public string Clock=>$"Day {Day+1}  {Hour:00}:{MinuteOfHour:00}";
        public WorldSimulation(Town town,SandboxSettings s){this.town=town;settings=s;minute=Mathf.Max(0,s.startDay)*1440+Mathf.Clamp(s.startHour,0,23)*60;
            Register(Module.Weather,60,Weather);Register(Module.Infrastructure,60,Infrastructure);Register(Module.Fire,10,Fire);
            Register(Module.Decay,60,Decay);Register(Module.Vegetation,60,Vegetation);Register(Module.Contamination,60,Contamination);
            Register(Module.Population,60,Population);Register(Module.Loot,1440,Loot);Register(Module.Wildlife,1440,Wildlife);Register(Module.Factions,1440,Factions);
            Note("Town generated. The world simulation is running.");Note("Colony established at "+town.Colony.DisplayName+".",null,"colony",town.Colony.DisplayName,true);}
        public void Register(Module m,int interval,Action callback){if(interval<1||callback==null)throw new ArgumentException("Invalid simulation job");jobs.Add(new Job{module=m,interval=interval,run=callback});}
        System.Random R(int salt)=>new System.Random(unchecked(town.seed*397+minute*7919+salt*104729));
        static float Roll(System.Random r)=>(float)r.NextDouble();
        public void Note(string s)=>Note(s,null);
        public void Note(string s,int[] survivorIds,string kind="world",string location=null,bool colony=false){
            Append(new SimulationEvent{minute=minute,message=s,survivorIds=survivorIds,kind=kind,location=location,colony=colony});
        }
        public void Submit(WorldRequest request)=>requests.Enqueue(request);
        public void Step(){
            if(settings.IsEnabled(Module.Weather)) surfaces.Advance(surfaceRates, weather, rain, temperature, 1f/60);
            minute++;ProcessRequests();foreach(var j in jobs)if(settings.IsEnabled(j.module)&&minute%j.interval==0){j.run();ProcessRequests();} }
        public void ProcessRequests(){while(requests.Count>0){var q=requests.Dequeue();if(q.kind==RequestKind.Noise){if(q.target>=0&&q.target<town.regions.Count)town.regions[q.target].noise=Mathf.Clamp01(town.regions[q.target].noise+q.amount);continue;}
            if(q.target<0||q.target>=town.buildings.Count)continue;var b=town.buildings[q.target];switch(q.kind){case RequestKind.Ignite:if(settings.fire&&b.condition>.04f&&b.fire<=0){b.fire=Mathf.Clamp(q.amount,.05f,1);Note($"Fire started at {b.DisplayName}.",null,"fire",b.DisplayName,b.colony);dirty=true;}break;case RequestKind.Extinguish:if(b.fire>0){b.fire=0;dirty=true;Note($"Fire extinguished at {b.DisplayName}.");}break;case RequestKind.Damage:b.condition=Mathf.Clamp01(b.condition-q.amount);dirty=true;break;}}}
        void Weather(){var r=R(1);float season= Mathf.Cos((Day%360-180)*Mathf.PI*2/360);temperature=10+season*9+(Roll(r)-.5f)*5+Mathf.Sin((Hour-7)*Mathf.PI/12)*3;wind=Roll(r)*.8f;
            float p=Roll(r);WeatherKind old=weather;if(p<settings.stormChancePerHour){weather=WeatherKind.Storm;rain=.95f;wind=.95f;}else if(p<settings.stormChancePerHour+settings.rainChancePerHour){weather=temperature<1?WeatherKind.Snow:WeatherKind.Rain;rain=.6f;}else{weather=Roll(r)<.1f?WeatherKind.Fog:Roll(r)<.5f?WeatherKind.Cloudy:WeatherKind.Clear;rain=0;}
            if(old!=weather)Note("Weather: "+weather);if(weather==WeatherKind.Storm&&Roll(r)<settings.lightningChancePerHour){int id=r.Next(town.buildings.Count);Submit(new WorldRequest(RequestKind.Ignite,id,.3f));Submit(new WorldRequest(RequestKind.Noise,town.buildings[id].region,.35f));Note("Lightning struck "+town.buildings[id].DisplayName);} }
        void Infrastructure(){var r=R(2);foreach(var a in town.regions){a.power=Mathf.Clamp01(a.power-settings.powerFailurePerDay/24*(weather==WeatherKind.Storm?2:1));a.water=Mathf.Clamp01(a.water-settings.powerFailurePerDay/48*(2-a.power));if(a.power>.1f&&Roll(r)<settings.powerFailurePerDay/24){a.power*=.5f;Note("Grid fault in region "+a.id);}}}
        void Decay(){foreach(var b in town.buildings)b.condition=Mathf.Clamp01(b.condition-settings.decayPerDay/24*(1+rain*.8f));dirty=true;}
        void Vegetation(){foreach(var a in town.regions)a.vegetation=Mathf.Clamp01(a.vegetation+settings.growthPerDay/24*(.25f+rain)*(temperature>5?1:.2f));dirty=true;}
        void Contamination(){foreach(var a in town.regions)a.contamination=Mathf.Clamp01(a.contamination+settings.contaminationPerDay/24*(1-a.water+.2f)-rain*.001f);}
        void Fire(){var r=R(3);foreach(var b in town.buildings){if(b.fire<=0)continue;float power=b.fire;Submit(new WorldRequest(RequestKind.Damage,b.id,settings.fireDamagePerTenMinutes*power));b.lootPotential=Mathf.Clamp01(b.lootPotential-power*.04f);if(b.revealed)for(int k=0;k<b.stock.Length;k++)if(b.stock[k]>0&&Roll(r)<power*.35f)b.stock[k]--;
                if(b.condition<.05f||power<.02f){Submit(new WorldRequest(RequestKind.Extinguish,b.id,0));continue;} b.fire=Mathf.Clamp01(power+.06f-rain*.12f);if(b.fire<.02f)Submit(new WorldRequest(RequestKind.Extinguish,b.id,0));
                if(Roll(r)<settings.fireSpreadPerTenMinutes*power*(1-rain*.7f)){foreach(var other in town.buildings)if(other.id!=b.id&&other.fire==0&&Mathf.Abs(other.x-b.x)+Mathf.Abs(other.y-b.y)<13){Submit(new WorldRequest(RequestKind.Ignite,other.id,.15f));break;}}dirty=true;}}
        void Population(){var r=R(4);var delta=new int[town.regions.Count];var transfers=new List<(int from,int to,int count)>();foreach(var a in town.regions){a.noise=Mathf.Max(0,a.noise-.12f);int best=-1;float bestScore=-1;foreach(int id in town.Neighbors(a.id)){var b=town.regions[id];float score=b.noise*4+(float)Roll(r)*.25f;if(score>bestScore){bestScore=score;best=id;}}if(best>=0&&a.zombies>0){float incentive=town.regions[best].noise>a.noise?1:.18f;int available=Mathf.Max(0,a.zombies-(PopulationRecords!=null?PopulationRecords.InRegion(a.id).FindAll(z=>z.active).Count:ActiveZombieCount==null?0:ActiveZombieCount(a.id)));int n=Mathf.Min(available,Mathf.FloorToInt(available*settings.migrationPerHour*incentive+(float)Roll(r)));delta[a.id]-=n;delta[best]+=n;if(n>0)transfers.Add((a.id,best,n));}}
            if(PopulationRecords==null){foreach(var a in town.regions)a.zombies+=delta[a.id];}
            else {
                // Select all migrants from the original regions before moving any records.
                var moves=new List<(ZombieRecord record,int destination)>();
                foreach(var t in transfers){
                    var candidates=PopulationRecords.InRegion(t.from).FindAll(z=>!z.active);
                    for(int i=0;i<Math.Min(t.count,candidates.Count);i++){
                        int j=r.Next(i,candidates.Count);var z=candidates[j];candidates[j]=candidates[i];candidates[i]=z;moves.Add((z,t.to));
                    }
                }
                foreach(var move in moves)PopulationRecords.MigrateRecord(move.record,move.destination,r);
            }
        }
        void Loot(){var r=R(5);foreach(var b in town.buildings){if(b.colony){float loss=b.stock[0]*settings.foodSpoilagePerDay*(1.4f-town.regions[b.region].power*.6f);int spoiled=Mathf.FloorToInt(loss)+(Roll(r)<loss%1?1:0);b.stock[0]=Mathf.Max(0,b.stock[0]-spoiled);continue;}b.lootPotential=Mathf.Clamp01(b.lootPotential-settings.lootLossPerDay);if(!b.revealed)continue;for(int i=0;i<b.stock.Length;i++){float loss=settings.lootLossPerDay+(i==(int)Resource.Food?settings.foodSpoilagePerDay*(1.4f-town.regions[b.region].power*.6f):0);float exact=b.stock[i]*loss;int n=Mathf.FloorToInt(exact)+(Roll(r)<exact%1?1:0);b.stock[i]=Mathf.Max(0,b.stock[i]-n);}}}
        void Wildlife(){var r=R(6);foreach(var a in town.regions){if(Roll(r)<a.vegetation*.25f+.1f)a.wildlife++;if(a.zombies>40&&Roll(r)<.4f)a.wildlife=Mathf.Max(0,a.wildlife-1);a.wildlife=Mathf.Min(80,a.wildlife);}}
        void Factions(){var r=R(7);foreach(var a in town.regions){if(a.survivors<=0)continue;a.factionStock=Mathf.Max(0,a.factionStock-a.survivors);if(a.factionStock<a.survivors){var candidates=town.buildings.FindAll(b=>b.region==a.id&&!b.colony&&b.fire<=0&&(b.revealed?b.Total>0:b.lootPotential>.05f));if(candidates.Count>0){var b=candidates[r.Next(candidates.Count)];if(b.revealed){int i=(int)Resource.Food;int n=Mathf.Min(b.stock[i],a.survivors*2);b.stock[i]-=n;a.factionStock+=n;}else{float take=Mathf.Min(.12f,b.lootPotential);b.lootPotential-=take;a.factionStock+=Mathf.RoundToInt(take*70);}}else if(Roll(r)<.2f)a.survivors--;}}}
        public void Reveal(BuildingState b){if(b==null||b.revealed)return;b.revealed=true;var r=new System.Random(unchecked(town.seed*397+b.id*7919+15));var table=settings.Table(b.kind);if(table!=null&&table.entries!=null)foreach(var e in table.entries){if(e==null)continue;int k=(int)e.resource;if(k<0||k>=b.stock.Length)continue;int min=Mathf.Clamp(e.minimum,0,10000),max=Mathf.Clamp(e.maximum,min,10000);if(Roll(r)<Mathf.Clamp01(e.probability*b.lootPotential)){int n=Mathf.RoundToInt(r.Next(min,max+1)*b.lootPotential);b.stock[k]+=n;}}b.lastLootDay=Day;dirty=true;Note($"Discovered {b.DisplayName}: {b.Total} supplies.");}
        public int Take(BuildingState b,Resource resource,int amount){if(b==null||amount<=0)return 0;Reveal(b);int k=(int)resource,n=Mathf.Min(b.stock[k],amount);b.stock[k]-=n;if(n>0){b.lastLootDay=Day;dirty=true;}return n;}
        public int ZombieTotal(){int n=0;foreach(var a in town.regions)n+=a.zombies;return n;}
    }
}
