// The urn waits for a net-worth gap, and says so on the plate.
//
// citadel_golden_idol_balance_threshold_first_spawn 0.85 (and citadel_golden_idol_balance_threshold 0.9 once the
// crate spawner's deadline is behind the round) holds the drop back while the two teams are close: the urn is not
// skipped, it waits, and DeadlockUrn.HeldGate publishes the gap it is waiting for so the round's status line can
// name it instead of a clock that never runs out. This case stages the board with souls - the real predicate on the
// ledger's own standings - and reads the urn back: held with the gap named, then dropping once the trailing side
// falls far enough behind. Nothing here fakes the gate.
//
// A round's first urn only spawns at DeadlockUrn.Next, seeded from FirstSpawn (480 s of round time), so the case
// sets FirstSpawn to 0 before the round starts: that is the mode's own property, and the clock is not what is
// under test.
//
// The 0.85 -> 0.9 switch is read on the crate spawner's own schedule, so the case drives the round clock (the
// field the round counts from and the synced second it publishes) and reads the gate at clocks fifteen minutes of
// simulation would otherwise have to reach: inside the deadline, past it, on a spawner that schedules its crates
// differently, and on a map with none at all.
var mount=await Sandbox.Mounting.Directory.Mount(Deadlock.DeadlockMounts.Ident);
if(mount?.IsMounted!=true)return new{Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var map=new GameObject(true,"Urn round").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_midtown";
    map.SpawnHero="";
    map.LoadMap();
    void Tick(int n){for(var i=0;i<n;i++)scene.GameTick(1f/30);}
    Tick(3);
    var inst=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
    var errors=new List<string>();
    var routes=scene.GetAllComponents<Deadlock.DeadlockLaneRoutes>().SingleOrDefault();
    var ledger=scene.GetSystem<Deadlock.DeadlockSoulLedger>();
    if(routes is null||!routes.IsValid())return new{Ready=false,reason="no DeadlockLaneRoutes on dl_midtown"};
    if(ledger is null)return new{Ready=false,reason="no soul ledger"};
    // The drop needs somewhere to fall to: the two citadel_trigger_idol_return volumes are the only anchors the
    // map authors, and a map without them cannot drop an urn at all.
    var regions=scene.GetAllComponents<Deadlock.DeadlockRegions>().FirstOrDefault();
    var anchors=regions is null?0:regions.Volumes.Count(v=>v.Type==Deadlock.DeadlockRegions.Kind.IdolReturn&&v.Volume.IsValid()&&v.Volume.Active);
    if(anchors==0)
        return new{Ready=true,Passed=false,reason="dl_midtown authors no enabled idol-return volume, so the urn has no anchor to drop between - check DeadlockUrn.TryAnchor against the map's regions"};

    // One hero a side: the ledger's standings read the accounts of the pawns on the map, so a side with no pawn on
    // it has no worth and the gate stands aside.
    Deadlock.DeadlockHero Side(int team,string label)
    {
        var go=new GameObject(false,label){WorldPosition=new Vector3(0,0,8101+team)};
        var hero=go.Components.Create<Deadlock.DeadlockHero>();
        hero.StartAtSpawnPoint=false;
        hero.SpawnTeam=team;
        hero.Hero="hero_kelvin";
        go.Enabled=true;
        return hero;
    }
    var amber=Side(2,"Urn amber");
    var sapphire=Side(3,"Urn sapphire");
    for(var i=0;i<80&&(amber.Data is null||sapphire.Data is null);i++)Tick(1);
    if(amber.Data is null||sapphire.Data is null)return new{Ready=false,reason="the two heroes never loaded"};

    if(!routes.StartMatch())return new{Ready=true,Passed=false,reason="the round refused to start, so the urn never got a clock"};
    for(var i=0;i<20&&!routes.RoundLive;i++)Tick(1);
    if(!routes.RoundLive)return new{Ready=true,Passed=false,reason="the round never went live"};

    var urn=scene.GetAllComponents<Deadlock.DeadlockUrn>().SingleOrDefault();
    if(urn is null||!urn.IsValid())
        return new{Ready=true,Passed=false,reason="the live round has no DeadlockUrn in the scene - ResetTimers(true) creates one when the host has none"};

    // Souls are the staging: Award takes the team's own credit, so the standings move the way a won fight moves them.
    var award=typeof(Deadlock.DeadlockSoulLedger).GetMethod("Award",inst);
    void Pay(Deadlock.DeadlockHero hero,int team,int amount)
    {
        // Award(GameObject player, int team, int amount, bool unsecured): reflection cannot leave a default out.
        award?.Invoke(ledger,new object[]{hero.GameObject,team,amount,false});
        if(award is null)errors.Add("the ledger has no Award to stage souls with");
    }
    Pay(amber,2,1000);
    Pay(sapphire,3,900);
    // The urn exists only once the round has armed its timers, and its spawn clock is read at that same restart:
    // re-arm it after the board has worth on it, or the gate stands aside for a board it cannot read and drops.
    urn.FirstSpawn=0;
    typeof(Deadlock.DeadlockUrn).GetMethod("Restart",inst)?.Invoke(urn,new object[]{routes,true});
    Tick(3);

    // 1. A near-level board holds the first urn, and the plate names the gap: min/max 900/1000 = 0.9, over 0.85.
    var heldState=urn.State;
    var heldGate=urn.HeldGate;
    var heldStatus=urn.Status;
    if(heldState!=Deadlock.DeadlockUrn.Stage.Waiting)
        errors.Add($"a level board (1000 to 900) left the urn in {heldState} instead of Waiting: the net-worth gate is not holding it - look at DeadlockUrn.Advance's Waiting case and DeadlockSoulLedger.IdolGapUnder");
    if(heldGate!=15)
        errors.Add($"the held urn publishes a {heldGate}% gap instead of 15% (citadel_golden_idol_balance_threshold_first_spawn 0.85)");
    if(!heldStatus.Contains("15%",StringComparison.Ordinal)||!heldStatus.Contains("net worth gap",StringComparison.Ordinal))
        errors.Add($"the held urn's status line is \"{heldStatus}\": it has to name the gap the drop waits for, or a level round shows no urn for eight minutes with nothing said");

    // 2. The trailing side falls under the threshold and the drop opens: 900/1300 = 0.69. A held urn re-asks on
    //    its own ten-second think, so the clock has to reach the next think for the new standing to be read.
    Pay(amber,2,300);
    Tick(330);
    var openState=urn.State;
    var openGate=urn.HeldGate;
    var openStatus=urn.Status;
    if(openState!=Deadlock.DeadlockUrn.Stage.Dropping)
        errors.Add($"a 0.69 net-worth gap still left the urn in {openState} with a {openGate}% gate: the drop never opened - look at DeadlockUrn.GapOpen and Begin (an enabled orb station and an idol-return anchor are both needed)");
    if(openGate!=0)errors.Add($"the dropped urn still publishes a {openGate}% gate");
    var opened=openStatus=="Urn incoming";
    if(!opened)errors.Add($"the dropped urn's status line is \"{openStatus}\" instead of \"Urn incoming\"");

    // 3. Which urn this is does not move the gate: an urn created mid-round reads the same round clock the first one
    //    does, so on the same 0.93 board it waits for the same 0.85. The wider 0.9 the idol uses once the round's
    //    first drop is behind it is the crate spawner's deadline, not a latch on the idol, and section 4 reads it
    //    there.
    var laterGo=new GameObject(true,"Later urn");
    var later=laterGo.Components.Create<Deadlock.DeadlockUrn>();
    later.FirstSpawn=0;
    typeof(Deadlock.DeadlockUrn).GetMethod("Restart",inst)?.Invoke(later,new object[]{routes,true});
    Pay(sapphire,3,500);
    Tick(3);
    var laterGate=later.HeldGate;
    var laterStatus=later.Status;
    // 1300 to 1400 is 0.93: over the 0.85 a round this young reads, so the gate holds this urn like the first.
    if(later.State!=Deadlock.DeadlockUrn.Stage.Waiting)
        errors.Add($"a second urn dropped on a 0.93 board: the gate is the round clock's, not the urn's own number - look at DeadlockUrn.GateFor");
    if(laterGate!=15)
        errors.Add($"a second urn at the round's own clock publishes a {laterGate}% gap instead of 15% (citadel_golden_idol_balance_threshold_first_spawn 0.85)");
    if(!laterStatus.Contains("15%",StringComparison.Ordinal))
        errors.Add($"the second held urn's status line is \"{laterStatus}\": it has to name the 15% gap it waits for");

    // 4. The 0.85 -> 0.9 switch rides the crate spawner's own schedule. The deadline is the placed spawner's first
    //    delay plus its respawn interval, and a map that places none reads the first delay alone; the case sets the
    //    round clock rather than simulating fifteen minutes of it. First the plate, which is how a player sees the
    //    switch: the same held board inside and past the deadline publishes 15% and then 10%.
    var clock=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Public;
    var setClock=typeof(Deadlock.DeadlockLaneRoutes).GetProperty("RoundSeconds",clock)?.GetSetMethod(true);
    var setElapsed=typeof(Deadlock.DeadlockLaneRoutes).GetField("elapsedRound",inst);
    var gateOf=typeof(Deadlock.DeadlockUrn).GetMethod("GateFor",inst);
    var restart=typeof(Deadlock.DeadlockUrn).GetMethod("Restart",inst);
    if(setClock is null||setElapsed is null||gateOf is null||restart is null)
        return new{Ready=false,reason="the round clock, the urn's gate or its restart is not reachable for the case"};
    void Clock(int seconds)
    {
        // Both the field the round counts from and the synced property, so the round's own tick recomputes the
        // same clock the case set instead of overwriting it.
        setClock.Invoke(routes,new object[]{seconds});
        setElapsed.SetValue(routes,(double)seconds);
    }
    // A jump in the round clock pays the comeback the round owed for every pulse of it at once
    // (DeadlockSoulLedger.AdvanceComeback), which lifts the trailing side by 420 souls on this board and opens the
    // gate the plate is asking about: the board is re-staged after that payout, at 0.97 of the leader, which both
    // thresholds hold.
    float board=0;
    void Board()
    {
        int amberWorth=ledger.Balance(amber.GameObject),sapphireWorth=ledger.Balance(sapphire.GameObject);
        if(amberWorth<=0||sapphireWorth<=0)return;
        int owed=amberWorth<sapphireWorth?(int)MathF.Ceiling(sapphireWorth*.97f)-amberWorth:(int)MathF.Ceiling(amberWorth*.97f)-sapphireWorth;
        if(owed>0)
        {
            if(amberWorth<sapphireWorth)Pay(amber,2,owed);
            else Pay(sapphire,3,owed);
        }
        amberWorth=ledger.Balance(amber.GameObject);
        sapphireWorth=ledger.Balance(sapphire.GameObject);
        board=MathF.Min(amberWorth,sapphireWorth)/(float)MathF.Max(amberWorth,sapphireWorth);
    }
    void Settle(int seconds)
    {
        Clock(seconds);
        Tick(2);
        Board();
        Tick(1);
    }
    int Plate(int seconds)
    {
        Settle(seconds);
        restart.Invoke(later,new object[]{routes,true});
        Tick(2);
        return later.HeldGate;
    }
    var plateInside=Plate(700);
    if(plateInside!=15)
        errors.Add($"the urn on a {board:0.000} board at 700 s publishes a {plateInside}% gap, and the crate spawner's 900 s deadline is still ahead: it has to be 15% - look at DeadlockUrn.CrateDeadline");
    var platePast=Plate(950);
    if(platePast!=10)
        errors.Add($"the urn on a {board:0.000} board at 950 s publishes a {platePast}% gap past the crate spawner's 900 s deadline: it has to be 10%");

    // The gate itself, at clocks the plate cannot reach in one scene: 700 s is inside the spawner's 900 s and
    // outside the 600 s a bare first delay would give, so it is the arm a constant fails.
    var crates=scene.GetAllComponents<Deadlock.DeadlockItemCrate>().ToArray();
    if(crates.Length==0)
        return new{Ready=true,Passed=false,reason="dl_midtown placed no DeadlockItemCrate, so the crate half of the gate has no schedule to read"};
    var shipped=crates.Select(c=>(c.InitialDelay,c.RespawnInterval)).ToArray();
    var gateRows=new List<object>();
    void Want(string label,int seconds,float want)
    {
        Clock(seconds);
        var got=(float)gateOf.Invoke(later,null);
        gateRows.Add(new{label,seconds,got,want});
        if(MathF.Abs(got-want)>.001f)
            errors.Add($"{label}: the gate at {seconds} s is {got}, not {want} - the deadline is not the placed crate spawner's own schedule");
    }
    Want("a crate map inside its 900 s deadline",700,.85f);
    Want("a crate map past its 900 s deadline",950,.9f);
    // The same spawners on another schedule move the switch with them: 700 + 100 is 800 s, so 850 is past it
    // while the shipped 900 would still be holding.
    foreach(var crate in crates){crate.InitialDelay=700;crate.RespawnInterval=100;}
    Want("a crate map whose spawner says 800 s, inside it",750,.85f);
    Want("a crate map whose spawner says 800 s, past it",850,.9f);
    for(var i=0;i<crates.Length;i++){crates[i].InitialDelay=shipped[i].InitialDelay;crates[i].RespawnInterval=shipped[i].RespawnInterval;}
    // No spawner at all: citadel_crate_spawn_initial_delay alone, 600 s.
    foreach(var crate in crates) crate.GameObject.DestroyImmediate();
    Want("a map with no crate spawner inside 600 s",500,.85f);
    Want("a map with no crate spawner past 600 s",650,.9f);
    // And a spawner the scene gains is read the same way, so the schedule is the component's own data.
    var spawnerGo=new GameObject(false,"Urn crate spawner");
    var spawner=spawnerGo.Components.Create<Deadlock.DeadlockItemCrate>();
    spawner.InitialDelay=700;
    spawner.RespawnInterval=100;
    spawnerGo.Enabled=true;
    Want("a scene whose only spawner says 800 s, inside it",750,.85f);
    Want("a scene whose only spawner says 800 s, past it",850,.9f);
    spawnerGo.DestroyImmediate();

    laterGo.Destroy();

    amber.GameObject.Destroy();
    sapphire.GameObject.Destroy();
    return new{Ready=true,Passed=errors.Count==0,errors,anchors,roundLive=routes.RoundLive,
        heldState=heldState.ToString(),heldGate,heldStatus,
        openState=openState.ToString(),openGate,openStatus,laterGate,laterStatus,
        plateInside,platePast,board,crates=crates.Length,gate=gateRows};
}
finally{scene.Destroy();}
