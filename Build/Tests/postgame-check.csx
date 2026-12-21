var mount=await Sandbox.Mounting.Directory.Mount(Deadlock.DeadlockMounts.Ident);
if(mount?.IsMounted!=true)return new{Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var map=new GameObject(true,"Postgame").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_midtown";
    map.SpawnHero="";
    map.LoadMap();
    void Tick(int n){for(int i=0;i<n;i++)scene.GameTick(1f/30);}
    Tick(3);
    var routes=scene.GetAllComponents<Deadlock.DeadlockLaneRoutes>().Single();
    var encounters=routes.GetComponent<Deadlock.DeadlockEncounters>();
    var instance=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
    var pending=(System.Collections.Generic.Dictionary<Vector3,int>)encounters.GetType().GetField("unpaid",instance).GetValue(encounters);
    var active=(System.Collections.Generic.Dictionary<Deadlock.DeadlockEncounters.Spot,GameObject>)encounters.GetType().GetField("active",instance).GetValue(encounters);
    var spawn=encounters.GetType().GetMethod("Spawn",instance);
    var player=new GameObject(false,"Amber attacker");
    player.WorldPosition=Vector3.Up*16000;
    player.Components.Create<Deadlock.DeadlockHero>().StartAtSpawnPoint=false;
    player.Enabled=true;
    if(!routes.StartMatch())return new{Ready=true,Passed=false,reason="cannot start"};
    Tick(30);
    // Empty the lanes so nothing can die and mint a soul on its own.
    foreach(var d in routes.Departures)routes.UnitAt(d)?.GameObject.Destroy();
    Tick(3);
    var spots=encounters.Spots.Where(s=>s.Profile is {Reward:>0}&&s.Anchor.Active&&!s.Suspended&&!active.ContainsKey(s)).Take(2).ToArray();
    if(spots.Length<2)return new{Ready=true,Passed=false,camps=spots.Length};
    int Souls()=>scene.GetAllComponents<Deadlock.DeadlockSouls>().Count();
    // Before victory a camp kill pays its bounty as a soul orb.
    var camp=spots[0];
    if(!(bool)spawn.Invoke(encounters,new object[]{camp}))return new{Ready=true,Passed=false,reason="camp spawn failed"};
    var defender=active[camp].GetComponent<Deadlock.MountedPlantNpc>(true);
    int bounty=Math.Max(1,(int)MathF.Round(camp.Profile.Reward));
    bool paid=defender.CampBounty==bounty;
    int before=Souls();
    ((Component.IDamageable)defender).OnDamage(new DamageInfo{Attacker=player,Damage=100000,Position=defender.WorldPosition});
    Tick(2);
    var orb=scene.GetAllComponents<Deadlock.DeadlockSouls>().FirstOrDefault(o=>o.Amount==bounty);
    paid&=Souls()==before+1&&orb.IsValid();
    orb?.GameObject.DestroyImmediate();
    Tick(1);
    bool restored=Souls()==before;
    // Take the patron down: the shield holds until the attacker stands inside it.
    var targets=scene.GetAllComponents<Deadlock.DeadlockPracticeTarget>().ToArray();
    Deadlock.DeadlockPracticeTarget[] Group(string kind,int lane,int side=0)=>targets.Where(t=>{
        var e=t.GetComponent<Deadlock.DeadlockEntity>();
        return e.Classname==kind&&e.Get("teamnumber")==(side==0?3:side).ToString()&&e.Get("LaneNum")==lane.ToString();
    }).ToArray();
    // An objective is shot from inside its reach, the way a player stands to attack it. Past 2000 units the walker's
    // ranged armor is 100% bullet resist and backdoor protection takes 65% off, so the same 1,000,000 shot from the
    // 16,000-unit hold was worth ~3,500 and left the walker standing (the same treatment match-check.csx uses).
    void Hit(Deadlock.DeadlockPracticeTarget t,Vector3? from=null)
    {
        player.WorldPosition=from??t.WorldPosition+Vector3.Up*64;
        ((Component.IDamageable)t).OnDamage(new DamageInfo{Attacker=player,Damage=1000000,Position=t.WorldPosition});
    }
    var own=Group("info_super_trooper_spawn",4,2).Single();
    var walker=Group("npc_boss_tier2",4).Single();
    var patron=Group("npc_boss_tier3",3).Single();
    var shrines=new[]{Group("destroyable_building",1).Single(),Group("destroyable_building",6).Single()};
    Hit(own);Hit(walker);Hit(patron);Hit(shrines[0]);
    bool bypass=own.DamageTaken+walker.DamageTaken+patron.DamageTaken+shrines[0].DamageTaken==0;
    Hit(Group("info_super_trooper_spawn",4).Single());
    Hit(walker);
    var watchers=Group("npc_barrack_boss",4);
    Hit(watchers[0]);Hit(shrines[0]);
    bool watcherGate=shrines[0].DamageTaken==0;
    Hit(watchers[1]);Hit(shrines[0]);Hit(patron);
    bool shrineGate=patron.DamageTaken==0;
    Hit(shrines[1]);Hit(patron);Tick(2);
    // The pooled patron re-forms around its shield. The tier-3 phase-two shield volume encloses the base
    // the target stands on, so a shot from the holding point is a legal in-shield hit that takes the second
    // pool and ends the round. The hold has to be taken from outside the shield, as match-check does.
    Hit(patron,Vector3.Up*16000);
    bool held=patron.PhaseTwo&&!patron.BlockingBrush.Enabled&&routes.Winner==0;
    player.WorldPosition=patron.Shield.WorldTransform.PointToWorld(patron.Shield.Model.PhysicsBounds.Center)-Vector3.Up*30;
    Hit(patron);
    bool won=routes.Winner==2&&!routes.RoundLive;
    // After victory the camp pays nothing: the bounty zeroes and a kill mints no orb.
    var late=spots[1];
    if(!(bool)spawn.Invoke(encounters,new object[]{late}))return new{Ready=true,Passed=false,reason="postgame camp spawn failed",paid,restored,held,won};
    var survivor=active[late].GetComponent<Deadlock.MountedPlantNpc>(true);
    bool bountyZero=survivor.CampBounty==0;
    int after=Souls();
    ((Component.IDamageable)survivor).OnDamage(new DamageInfo{Attacker=player,Damage=100000,Position=survivor.WorldPosition});
    Tick(2);
    bool silent=Souls()==after&&pending.Count==0;
    routes.EndMatch();
    Tick(3);
    bool reset=routes.Winner==0&&!routes.RoundLive;
    return new{Ready=true,Passed=paid&&restored&&bypass&&watcherGate&&shrineGate&&held&&won&&bountyZero&&silent&&reset,
        paid,restored,bounty,before,orbs=Souls(),bypass,watcherGate,shrineGate,held,won,bountyZero,silent,reset,
        phaseTwo=patron.PhaseTwo,status=routes.RoundStatus};
}
finally{scene.Destroy();}
