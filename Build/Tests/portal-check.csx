var mount=await Sandbox.Mounting.Directory.Mount("deadlock");
if (mount?.IsMounted!=true) return new{Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var map=new GameObject(true,"Portal check").Components.Create<Deadlock.DeadlockMap>();
    map.SpawnHero="";
    map.MapName="dl_hideout";
    await map.LoadMapAsync();
    void Tick(int frames){for(int i=0;i<frames;i++)scene.GameTick(1f/60);}
    Deadlock.DeadlockTrainingPortal Portal()=>scene.GetAllComponents<Deadlock.DeadlockTrainingPortal>().SingleOrDefault();
    Tick(3);
    var start=Portal();
    bool linked=start.IsValid() && start.ToTraining && start.Arrival.IsValid() && start.Volume is {IsTrigger:true};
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
    pawn.WorldPosition=Feet(start);
    var interrupted=start.TryTravel(hero);
    pawn.WorldPosition=Vector3.Up*24000;
    bool cancelled=!interrupted.IsCompleted && !await interrupted && Portal()==start && map.MapName=="dl_hideout";
    pawn.WorldPosition=Feet(start);
    var first=start.TryTravel(hero);
    bool busy=!first.IsCompleted && !await start.TryTravel(hero);
    bool entered=await first;
    var back=Portal();
    bool arrival=entered && !start.IsValid() && back.IsValid() && !back.ToTraining && map.MapName=="new_player_basics" &&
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
    var press=(Component.IPressable)back;
    var use=new Component.IPressable.Event(pc,null);
    bool canPress=press.CanPress(use) && press.GetTooltip(new Component.IPressable.Event(null,null))?.Title=="Return to Hideout";
    var view=new GameObject(true,"Travel view").Components.Create<CameraComponent>();
    view.IsMainCamera=true;
    Tick(1);
    var hover=typeof(PlayerController).GetMethod("SwitchHovered",System.Reflection.BindingFlags.NonPublic |
        System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
    var binding=pc.UseButton;
    pc.UseButton="Use";
    hover.Invoke(pc,new object[]{back});
    bool focused=pc.Hovered==back && press.GetTooltip(use)==null;
    pc.UseButton="";
    bool unbound=press.GetTooltip(use)?.Title=="Return to Hideout";
    pc.UseButton=binding;
    hover.Invoke(pc,new object[]{null});
    bool blurred=pc.Hovered==null && press.GetTooltip(use)?.Title=="Return to Hideout";
    view.GameObject.DestroyImmediate();
    if(!focused || !unbound || !blurred)return new{Ready=true,Passed=false,focused,unbound,blurred};
    bool returned=await back.TryTravel(pc);
    var home=Portal();
    canPress &= home.IsValid() && ((Component.IPressable)home).GetTooltip(new Component.IPressable.Event(null,null))?.Title=="Enter training";
    bool restored=returned && !back.IsValid() && home.IsValid() && home.ToTraining && map.MapName=="dl_hideout" &&
        player.WorldPosition.Distance(home.Arrival.WorldPosition)<.1f && pc.Body.Velocity.Length<.1f &&
        Vector3.Dot(pc.EyeAngles.ToRotation().Forward,home.Arrival.WorldRotation.Forward)>.99f;
    Tick(3);
    bool single=scene.GetAllComponents<Deadlock.DeadlockHideoutClock>().Count()==1;
    map.Enabled=false;
    Tick(3);
    bool clean=Portal()==null && !scene.GetAllComponents<Deadlock.DeadlockMapLighting>().Any();
    return new{Ready=true,Passed=carried && spawned && linked && far && cancelled && busy && arrival && stable && recovered && canPress && restored && single && clean,
        before,after,granted,paid,carried,spawned,linked,far,cancelled,busy,entered,arrival,stable,landed,floorDrop,down,recovered,recoveryOffset,recoveryHealth,hero.MaxHealth,recoveryForward,canPress,returned,restored,single,clean};
}
finally{scene.Destroy();}
