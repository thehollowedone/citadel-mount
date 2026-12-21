var mount=await Sandbox.Mounting.Directory.Mount("citadel");
if(mount?.IsMounted!=true) return new{Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var map=new GameObject(true,"Portal check").Components.Create<Deadlock.DeadlockMap>();
    map.SpawnHero="";
    map.MapName="dl_hideout";
    await map.LoadMapAsync();
    void Tick(int frames){for(int i=0;i<frames;i++)scene.GameTick(1f/60);}
    // Scene time, yielding between frames so a trip's own awaits get to run.
    async Task<bool> Until(Func<bool> done,int frames)
    {
        for(int i=0;i<frames;i++){if(done())return true;Tick(1);await Task.Yield();}
        return done();
    }
    Deadlock.DeadlockTrainingPortal Portal()=>scene.GetAllComponents<Deadlock.DeadlockTrainingPortal>().SingleOrDefault();
    Tick(3);
    var start=Portal();
    bool linked=start.IsValid() && start.Map=="new_player_basics" && start.Arrival.IsValid() && start.Volume is {IsTrigger:true};
    if(!linked) return new{Ready=true,Passed=false,linked};
    var pawn=new GameObject(false,"Traveller");
    pawn.WorldPosition=Vector3.Up*24000;
    var hero=pawn.Components.Create<Deadlock.DeadlockHero>();
    pawn.Enabled=true;
    Tick(3);
    var homeStart=scene.GetAllComponents<SpawnPoint>().Single(p=>p.GetComponent<Deadlock.DeadlockEntity>()?.Get("teamnumber")=="2");
    bool spawned=pawn.WorldPosition.Distance(homeStart.WorldPosition)<8 &&
        Vector3.Dot(hero.EyeAngles.ToRotation().Forward,homeStart.WorldRotation.Forward)>.99f;
    bool far=!await start.TryTravel(hero);
    var ledger=scene.GetSystem<Deadlock.DeadlockSoulLedger>();
    var owner=scene.GetAllComponents<Deadlock.DeadlockEncounters>().Single();
    Tick(60);
    var before=ledger.Balance(pawn);
    bool granted=Deadlock.DeadlockSouls.Emit(owner.GameObject,pawn,11,pawn.WorldPosition);
    Tick(75);
    var after=ledger.Balance(pawn);
    bool paid=granted && ledger.Balance(pawn)==11;
    Vector3 Feet(Deadlock.DeadlockTrainingPortal p)=>p.Volume.WorldTransform.PointToWorld(p.Volume.Model.PhysicsBounds.Center)-Vector3.Up*32;
    // The game charges citadel_hideout_teleport_trigger_delay seconds in the booth, so two seconds is not enough.
    pawn.WorldPosition=Feet(start);
    Tick(120);
    bool waiting=Portal()==start && map.MapName=="dl_hideout";
    // Walking out ends the charge, as the modifier ends with the touch.
    pawn.WorldPosition=Vector3.Up*24000;
    Tick(10);
    pawn.WorldPosition=Feet(start);
    Tick(120);
    bool cancelled=waiting && Portal()==start && map.MapName=="dl_hideout";
    var first=start.TryTravel(hero);
    bool busy=!first.IsCompleted && !await start.TryTravel(hero);
    bool entered=await first;
    var back=Portal();
    bool arrival=entered && !start.IsValid() && back.IsValid() && back.Map=="dl_hideout" && map.MapName=="new_player_basics" &&
        pawn.WorldPosition.Distance(back.Arrival.WorldPosition)<.1f && hero.Controller.Velocity.Length<.1f &&
        Vector3.Dot(hero.EyeAngles.ToRotation().Forward,back.Arrival.WorldRotation.Forward)>.99f;
    if(!arrival)return new{Ready=true,Passed=false,linked,far,cancelled,busy,entered,arrival,map.MapName,at=pawn.WorldPosition.ToString()};
    var marker=back.Arrival.WorldPosition;
    var landing=scene.Trace.Ray(marker,marker+Vector3.Down*48).IgnoreGameObjectHierarchy(pawn)
        .WithoutTags("trigger",Deadlock.DeadlockHero.PassableTag).Run();
    Tick(30);
    bool landed=landing.Hit && !landing.StartedSolid && hero.Controller.IsOnGround &&
        pawn.WorldPosition.Distance(landing.EndPosition)<2;
    bool carried=paid && ledger.Balance(pawn)==11;
    bool stable=Portal()==back && map.MapName=="new_player_basics";
    ((Component.IDamageable)hero).OnDamage(new DamageInfo{Damage=hero.MaxHealth});
    bool down=hero.KnockedOut;
    for(int frame=0;frame<260 && hero.KnockedOut;frame++)Tick(1);
    Tick(30);
    var recoveryOffset=(pawn.WorldPosition-landing.EndPosition).ToString();
    var floorDrop=marker.z-landing.EndPosition.z;
    var recoveryHealth=hero.Health;
    var recoveryForward=Vector3.Dot(hero.EyeAngles.ToRotation().Forward,back.Arrival.WorldRotation.Forward);
    bool recovered=landed && down && hero.Health==hero.MaxHealth && hero.Controller.IsOnGround &&
        pawn.WorldPosition.Distance(landing.EndPosition)<2 && recoveryForward>.99f;
    pawn.Enabled=false;
    var player=GameObject.Clone(PrefabFile.Load("prefabs/engine/player.prefab"),
        new CloneConfig{StartEnabled=false,Transform=new Transform(Feet(back))});
    foreach(var part in player.GetComponentsInChildren<Component>(true))
        if(part is not PlayerController and not Rigidbody and not SkinnedModelRenderer and not Collider and not Sandbox.Movement.MoveModeWalk)
            part.Enabled=false;
    player.Enabled=true;
    Tick(4);
    var pc=player.GetComponent<PlayerController>();
    // The same booth carries a host player: the charge, then the map swap.
    player.WorldPosition=Feet(back);
    bool returned=await Until(()=>map.MapName=="dl_hideout",600);
    var home=Portal();
    bool restored=returned && !back.IsValid() && home.IsValid() && home.Map=="new_player_basics" && map.MapName=="dl_hideout" &&
        player.WorldPosition.Distance(home.Arrival.WorldPosition)<.1f && pc.Body.Velocity.Length<.1f &&
        Vector3.Dot(pc.EyeAngles.ToRotation().Forward,home.Arrival.WorldRotation.Forward)>.99f;
    Tick(3);
    bool single=scene.GetAllComponents<Deadlock.DeadlockHideoutClock>().Count()==1;
    map.Enabled=false;
    Tick(3);
    bool clean=Portal()==null && !scene.GetAllComponents<Deadlock.DeadlockMapLighting>().Any();
    return new{Ready=true,Passed=carried && spawned && linked && far && cancelled && busy && arrival && stable && recovered && restored && single && clean,
        before,after,granted,paid,carried,spawned,linked,far,waiting,cancelled,busy,entered,arrival,stable,landed,floorDrop,down,recovered,recoveryOffset,recoveryHealth,hero.MaxHealth,recoveryForward,returned,restored,single,clean};
}
finally{scene.Destroy();}
