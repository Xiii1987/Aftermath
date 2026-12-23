using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Aftermath.Buildings;
namespace Aftermath.Prototype.Editor
{
    internal static class V12Tests
    {
        static void Check(bool value,string label){if(!value)throw new InvalidOperationException(label);}
        public static void Run(UrbanWorldProfile profile){var settings=ScriptableObject.CreateInstance<SandboxSettings>();try{
            Check(profile!=null&&profile.templates!=null&&profile.templates.Length>0,"Generate the demo or refresh the designer library first.");
            int count=0;var widths=new HashSet<int>();var names=new HashSet<string>();
            for(int seed=0;seed<12;seed++){var t=Town.Generate(settings,seed,profile);var again=Town.Generate(settings,seed,profile);Check(t.LayoutHash==again.LayoutHash,"Non-deterministic generation at seed "+seed);var nav=new Navigation(t);var path=new List<Vector2>();foreach(var p in t.Geometry.plots){count++;widths.Add(p.width);names.Add(p.definitionName);Check(t.Geometry.IsRoad(p.roadAccess),"Plot without road access");Check(t.Geometry.IsPavement(p.roadAccess+p.away),"Plot without pavement access");Check(nav.Find(Town.Center(t.Colony.Interior),p.interior,path),"Unreachable interior");foreach(var cell in path){var q=Town.Cell(cell);Check(t.Walk(q.x,q.y),"Path crosses obstacle");}for(int y=0;y<p.depth;y++)for(int x=0;x<p.width;x++){var q=p.At(x,y);Check(UrbanChunk.In(q)&&t.Geometry.plotIds[UrbanChunk.I(q)]==p.id,"Overlapping plot");int i=UrbanChunk.I(q);Check(!t.Geometry.roadOverlap[i]||y==0,"Road overlap beyond open frontage");Check(!t.Geometry.roadOverlap[i]||(!t.Geometry.floor[i]&&t.Geometry.wall[i]==UrbanWall.None&&t.Geometry.propPieces[i]==null),"Road covers solid structure");}}}
            string msg=$"Designer library: 12 seeds, {count} plots, {widths.Count} allocated widths, {names.Count} template names. Road access, no overlap, deterministic layout and reachable interiors passed.";Debug.Log(msg);EditorUtility.DisplayDialog("V1.2 designer checks",msg,"OK");
        }catch(Exception ex){Debug.LogException(ex);EditorUtility.DisplayDialog("V1.2 designer checks",ex.Message,"OK");}finally{UnityEngine.Object.DestroyImmediate(settings);}}
        public static void RunActors(){var s=ScriptableObject.CreateInstance<SandboxSettings>();var root=new GameObject("Temporary V1.2 tests");try{
            s.zombiesPerChunk=137;
            var finite=Town.Generate(s,1234);var same=Town.Generate(s,1234);
            var finiteSim=new WorldSimulation(finite,s);
            Check(finiteSim.ZombieTotal()==137&&finite.initialZombies==137,"Initial chunk population was not exact");
            Check(finite.colonyId==same.colonyId,"Colony selection was not seeded");
            var addresses=new HashSet<string>();foreach(var b in finite.buildings)Check(!string.IsNullOrEmpty(b.streetAddress)&&addresses.Add(b.streetAddress)&&b.streetAddress==same.buildings[b.id].streetAddress,"Street address missing, duplicate or non-deterministic");
            for(int minute=0;minute<240;minute++)finiteSim.Step();
            Check(finiteSim.ZombieTotal()==137,"Background migration created or deleted zombies");
            s.zombiesPerChunk=0;s.visibleZombieCap=1;s.survivorAttackDamage=100;s.survivorCombat=true;s.retreatHealth=0;s.randomizeNamesEachRun=false;
            var t=Town.Generate(s,1234);var sim=new WorldSimulation(t,s);var nav=new Navigation(t);
            GameObject Make(string label,Vector2 pos,Color col,float size){var go=new GameObject(label);go.transform.SetParent(root.transform);go.transform.position=WorldPlane.ToWorld(pos,WorldPlane.MarkerHeight);return go;}
            var actors=new LocalActors(t,sim,nav,Make,g=>UnityEngine.Object.DestroyImmediate(g));actors.Start();var unique=new HashSet<string>();foreach(var a in actors.survivors){
                Check(unique.Add(a.state.name),"Duplicate names");
                Check(a.state.gender==SurvivorGender.Male||a.state.gender==SurvivorGender.Female,"Missing survivor gender");
                Check(System.Array.IndexOf(s.FirstNamesFor(a.state.gender),a.state.name.Split(' ')[0])>=0,"Name does not match survivor gender");
            }
            Check(s.InferLegacyGender("Molly Smith",0)==SurvivorGender.Female&&s.InferLegacyGender("George Smith",1)==SurvivorGender.Male,"Legacy name migration failed");
            var fighter=actors.survivors[0];fighter.state.position=Town.Center(t.Colony.Interior);foreach(var a in actors.survivors){a.state.automatic=false;if(a!=fighter){a.state.health=0;a.view.SetActive(false);}}
            int region=Town.RegionAt(fighter.state.position);t.regions[region].zombies=1;var z=new ZombieActor{position=fighter.state.position,region=region,id=99,view=Make("Test zombie",fighter.state.position,Color.red,1)};actors.zombies.Add(z);
            actors.Update(.05f,fighter.state.position);Check(sim.ZombieTotal()==0&&actors.zombies.Count==0&&t.zombieKills==1,"Combat kill did not deduct population and increment kills");actors.Reconcile(fighter.state.position);Check(actors.zombies.Count==0,"Dead zombie respawned from empty population");
            var roundTrip=JsonUtility.FromJson<SurvivorState>(JsonUtility.ToJson(fighter.state));Check(roundTrip.name==fighter.state.name&&roundTrip.gender==fighter.state.gender,"Name/gender save round trip");
            // With all population instantiated, background migration cannot move it twice.
            t.regions[region].zombies=1;actors.zombies.Add(new ZombieActor{region=region,position=fighter.state.position,view=Make("Reserved zombie",fighter.state.position,Color.red,1)});s.migrationPerHour=1;s.population=true;for(int i=0;i<60;i++)sim.Step();Check(t.regions[region].zombies==1&&sim.ZombieTotal()==1,"Abstract migration moved reserved active population");
            PersistenceChecks();
            MovementChecks();
            Debug.Log("Aftermath V1.2.1 actor checks passed: names, saves, combat, population, forward path, corner escape, pursuit and gathering.");EditorUtility.DisplayDialog("V1.2.1 actor checks","Actor and movement regression checks passed. Observe complex crowds in Play Mode as well.","OK");
        }catch(Exception ex){Debug.LogException(ex);EditorUtility.DisplayDialog("V1.2 actor checks",ex.Message,"OK");}finally{UnityEngine.Object.DestroyImmediate(root);UnityEngine.Object.DestroyImmediate(s);}}
        static void PersistenceChecks(){
            var settings=ScriptableObject.CreateInstance<SandboxSettings>();
            var library=ScriptableObject.CreateInstance<CharacterLibrary>();
            var first=ScriptableObject.CreateInstance<HumanoidCharacterCalibration>();
            var second=ScriptableObject.CreateInstance<HumanoidCharacterCalibration>();
            var root=new GameObject("Temporary persistence checks");
            try{
                settings.zombiesPerChunk=137;settings.randomizeNamesEachRun=false;settings.visibleZombieCap=1;
                first.model=root;first.characterId="z1";first.pool=CharacterPool.Zombie;first.spawnWeight=1;
                second.model=root;second.characterId="z2";second.pool=CharacterPool.Zombie;second.spawnWeight=0;
                library.characters.Add(first);library.characters.Add(second);
                Check(library.Pick(CharacterPool.Zombie,123,4)=="z1","Zero-weight character selected");
                Check(library.Find("z2",CharacterPool.Zombie)==second,"Retired appearance could not resolve");
                Check(library.Pick(CharacterPool.FemaleSurvivor,123,4)=="","Wrong pool selected");
                second.spawnWeight=1;
                // Legacy appearances and direct prefabs participate in the same deterministic pool.
                var direct=new CharacterPoolEntry{characterId="direct",pool=CharacterPool.Zombie,model=root,spawnWeight=3};
                library.prefabs.Add(direct);
                Check(library.Resolve("z2",CharacterPool.Zombie).model==root,"Legacy appearance not resolved");
                Check(library.Resolve("direct",CharacterPool.Zombie)==direct,"Direct prefab not resolved");
                var picks=new HashSet<string>();
                for(int i=0;i<100;i++){string pick=library.Pick(CharacterPool.Zombie,123,i);picks.Add(pick);Check(pick==library.Pick(CharacterPool.Zombie,123,i),"Prefab selection not deterministic");}
                Check(picks.Contains("direct"),"Direct prefab excluded from weighted selection");
                direct.spawnWeight=0;
                for(int i=0;i<100;i++)Check(library.Pick(CharacterPool.Zombie,123,i)!="direct","Retired prefab spawned");
                Check(library.Resolve("direct",CharacterPool.Zombie)==direct,"Retired prefab lost saved identity");
                var town=Town.Generate(settings,1234);var sim=new WorldSimulation(town,settings);
                sim.EnablePersistentPopulation(null,id=>library.Pick(CharacterPool.Zombie,town.seed,id));
                var population=sim.PopulationRecords;
                Check(population.records.Count==137&&sim.ZombieTotal()==137,"Individual population count differs");
                var ids=new HashSet<int>();var appearances=new HashSet<string>();
                foreach(var z in population.records){Check(ids.Add(z.id)&&z.alive,"Duplicate or dead initial record");appearances.Add(z.appearanceId);}
                Check(appearances.Count==2,"Weighted pool did not generate variety");
                GameObject Make(string label,Vector2 pos,Color color,float size){var o=new GameObject(label);o.transform.SetParent(root.transform);return o;}
                var actors=new LocalActors(town,sim,new Navigation(town),Make,g=>UnityEngine.Object.DestroyImmediate(g),null,null,null,s=>"survivor-model");
                actors.Start();var actor=actors.survivors[0];Check(actor.state.appearanceId=="survivor-model","Survivor appearance missing");
                var focus=population.records[0].position;actors.Reconcile(focus);
                Check(actors.zombies.Count==1,"Persistent zombie did not activate");
                var active=actors.zombies[0];var record=active.record;var position=record.position;int idBefore=record.id;string appearance=record.appearanceId;
                active.health=37;settings.visibleZombieCap=0;actors.Reconcile(focus);
                Check(!record.active&&record.health==37&&record.position==position&&actors.zombies.Count==0,"Retirement lost state");
                settings.visibleZombieCap=100;actors.Reconcile(position);
                Check(actors.zombies.Exists(z=>z.record==record&&z.id==idBefore&&z.health==37&&z.appearanceId==appearance),"Reactivation changed persistent identity");
                settings.visibleZombieCap=0;actors.Reconcile(position);
                population.Kill(record);Check(sim.ZombieTotal()==136&&town.zombieKills==1&&!record.alive,"Death did not update records");
                for(int i=0;i<240;i++)sim.Step();
                Check(sim.ZombieTotal()==136&&population.records.Count==137&&!record.alive,"Migration replaced a dead zombie");
                int eventsBefore=sim.Events(actor.state.id).Count;
                sim.Note("Shared event",new[]{actor.state.id,9999,actor.state.id},"test","Test street",true);
                Check(sim.Events(actor.state.id).Count==eventsBefore+1&&sim.Events(9999).Count==1,"Incorrect personal event indexing");
                var saved=new SavedTown{zombies=population.records,events=sim.history,survivors=actors.Snapshot(),initialZombies=town.initialZombies,zombieKills=town.zombieKills};
                var restored=JsonUtility.FromJson<SavedTown>(JsonUtility.ToJson(saved));
                var again=Town.Generate(settings,1234);var next=new WorldSimulation(again,settings);
                next.EnablePersistentPopulation(restored.zombies,null);next.RestoreHistory(restored.events);
                Check(next.ZombieTotal()==136&&again.zombieKills==1&&restored.survivors[0].appearanceId=="survivor-model","Population save round trip");
                Check(next.PopulationRecords.records.Find(z=>z.id==idBefore).alive==false&&next.Events(9999).Count==1&&next.history.Count==sim.history.Count,"Death or event history lost on load");
            }finally{
                UnityEngine.Object.DestroyImmediate(root);UnityEngine.Object.DestroyImmediate(first);UnityEngine.Object.DestroyImmediate(second);UnityEngine.Object.DestroyImmediate(library);UnityEngine.Object.DestroyImmediate(settings);
            }
        }
        static void MovementChecks(){
            var s=ScriptableObject.CreateInstance<SandboxSettings>();var root=new GameObject("Temporary movement regression tests");
            try{
                s.zombiesPerChunk=0;s.visibleZombieCap=1;s.survivorCombat=false;s.threatAvoidance=true;
                s.zombieGrouping=true;s.zombieSpeed=.1f;s.survivorSpeed=3.8f;s.retreatHealth=35;
                var t=Town.Generate(s,1234);var sim=new WorldSimulation(t,s);var nav=new Navigation(t);
                GameObject Make(string label,Vector2 pos,Color col,float size){var go=new GameObject(label);go.transform.SetParent(root.transform);go.transform.position=WorldPlane.ToWorld(pos,WorldPlane.MarkerHeight);return go;}
                var actors=new LocalActors(t,sim,nav,Make,g=>UnityEngine.Object.DestroyImmediate(g));
                actors.Start();var a=actors.survivors[0];foreach(var other in actors.survivors){other.state.automatic=false;if(other!=a){other.state.health=0;other.view.SetActive(false);}}
                void ClearTerrain(Tile tile){for(int i=0;i<t.tiles.Length;i++){t.tiles[i]=tile;t.buildingIds[i]=-1;}}
                void PlaceSurvivor(Vector2 pos,float hp){actors.Cancel(a);a.state.position=pos;a.state.health=hp;a.state.automatic=false;a.view.SetActive(true);a.repath=0;}
                void RemoveZombies(){foreach(var z in actors.zombies)UnityEngine.Object.DestroyImmediate(z.view);actors.zombies.Clear();foreach(var r in t.regions)r.zombies=0;}
                ZombieActor Zombie(Vector2 pos,int id){int region=Town.RegionAt(pos);t.regions[region].zombies++;var z=new ZombieActor{position=pos,region=region,id=id,view=Make("Test zombie",pos,Color.red,1)};actors.zombies.Add(z);return z;}
                void Advance(float seconds,Vector2 focus){int n=Mathf.RoundToInt(seconds/.05f);for(int i=0;i<n;i++)actors.Update(.05f,focus);}
                // Replanning from the far side of a cell should not send the actor back to its center.
                ClearTerrain(Tile.Grass);var path=new List<Vector2>();
                // Find a clear patch without existing boundary edges.
                Vector2Int corner=new Vector2Int(-1,-1);
                for(int y=3;y<Town.Height-3&&corner.x<0;y++)for(int x=3;x<Town.Width-3&&corner.x<0;x++){
                    bool clear=true;
                    for(int dy=-2;dy<=1;dy++)for(int dx=-2;dx<=1;dx++){
                        var cell=new Vector2Int(x+dx,y+dy);
                        clear&=t.CanTraverse(cell,cell+Vector2Int.right)&&t.CanTraverse(cell,cell+Vector2Int.up);
                    }
                    if(clear)corner=new Vector2Int(x,y);
                }
                Check(corner.x>=0,"No unobstructed test patch");
                Vector2 turn=Town.Center(corner),start=turn-Vector2.right,end=turn+Vector2.up;
                var rounded=new List<Vector2>{turn,end};
                ActorPathSmoothing.Polish(t,start,rounded);
                Check(rounded.Count>2&&rounded[rounded.Count-1]==end,"Open corner was not rounded");
                Vector2 last=start;foreach(var point in rounded){Check(ActorPathSmoothing.Clear(t,last,point),"Rounded path crossed obstacle");last=point;}
                t.tiles[Town.Index(corner.x,corner.y)]=Tile.Door;
                var doorway=new List<Vector2>{turn,end};ActorPathSmoothing.Polish(t,start,doorway);
                Check(doorway.Count==2&&doorway[0]==turn,"Doorway centerline was rounded");
                t.tiles[Town.Index(corner.x,corner.y)]=Tile.Grass;

                Check(nav.Find(new Vector2(20.85f,20.5f),new Vector2Int(25,20),path),"Forward route missing");
                Check(path.Count>0&&path[0].x>20.85f,"Repath sent the actor back to its current tile center");
                PlaceSurvivor(new Vector2(20.85f,20.5f),100);actors.MoveOrder(a,new Vector2Int(25,20));Advance(2,new Vector2(25,20));
                Check(Vector2.Distance(a.state.position,new Vector2(25.5f,20.5f))<.15f,"Unobstructed movement did not finish");
                // A stationary zombie in an open street: route around it rather than oscillate or walk into melee.
                s.zombieSpeed=0;s.zombieAttackDamage=0;PlaceSurvivor(new Vector2(20.5f,20.5f),100);
                var obstacle=Zombie(new Vector2(23.5f,20.5f),100);actors.MoveOrder(a,new Vector2Int(27,20));
                float closest=99;for(int i=0;i<100;i++){actors.Update(.05f,new Vector2(24,20));closest=Mathf.Min(closest,Vector2.Distance(a.state.position,obstacle.position));}
                Check(Vector2.Distance(a.state.position,new Vector2(27.5f,20.5f))<.15f,"Threat-aware route did not finish");
                Check(closest>s.meleeRange,"Survivor walked into melee despite an open detour");
                RemoveZombies();s.zombieSpeed=.1f;s.zombieAttackDamage=5;
                // L-shaped corridor: the survivor loses line of sight at the corner but must keep fleeing.
                ClearTerrain(Tile.Wall);for(int x=18;x<=24;x++)t.tiles[Town.Index(x,20)]=Tile.Floor;
                for(int y=20;y<=25;y++)t.tiles[Town.Index(24,y)]=Tile.Floor;
                PlaceSurvivor(new Vector2(20.5f,20.5f),20);Zombie(new Vector2(18.5f,20.5f),101);
                Advance(2.5f,new Vector2(22,21));
                Check(Town.Cell(a.state.position).x==24&&a.state.position.y>21.5f,"Flee route was interrupted or stalled at the corner");
                Check(t.Walk(Town.Cell(a.state.position).x,Town.Cell(a.state.position).y),"Flee moved into a wall");
                // Pursuit must use the actual survivor position, even between cell centers.
                RemoveZombies();ClearTerrain(Tile.Grass);PlaceSurvivor(new Vector2(27.85f,24.15f),100);s.zombieSpeed=1.5f;
                var hunter=Zombie(new Vector2(23.1f,24.85f),102);Advance(4,new Vector2(25,24));
                Check(Vector2.Distance(hunter.position,a.state.position)<=s.meleeRange+.05f&&a.state.health<100,"Zombie failed to pursue or attack an off-center survivor");
                // Idle grouping must not prevent the follower from moving towards its leader.
                RemoveZombies();a.state.health=0;a.view.SetActive(false);s.visibleZombieCap=2;
                var leader=Zombie(new Vector2(25.5f,25.5f),103);var follower=Zombie(new Vector2(31.5f,25.5f),104);
                Advance(3,new Vector2(28,25));
                Check(Vector2.Distance(leader.position,follower.position)<3,"Idle zombie failed to gather towards its group");
            }finally{UnityEngine.Object.DestroyImmediate(root);UnityEngine.Object.DestroyImmediate(s);}
        }
    }
}
