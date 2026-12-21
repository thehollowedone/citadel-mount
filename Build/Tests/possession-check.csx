var mount=await Sandbox.Mounting.Directory.Mount(Deadlock.DeadlockMounts.Ident);
if(mount?.IsMounted!=true)return new{Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var map=new GameObject(true,"Possession").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_midtown";
    map.SpawnHero="";
    map.LoadMap();
    void Tick(int n){for(int i=0;i<n;i++)scene.GameTick(1f/30);}
    Tick(6);
    // The session script host has no playing game, so spawn the hero prefab the spawn menu serves.
    var heroObj=GameObject.Clone(PrefabFile.Load("mount://citadel/entities/heroes/drifter.prefab"),
        new CloneConfig{Transform=new Transform(new Vector3(592,7288,724))});
    if(heroObj is null)return new{Ready=true,Passed=false,reason="hero prefab missing"};
    heroObj.NetworkSpawn(true,null);
    var hero=heroObj.GetComponent<Deadlock.DeadlockHero>(true);
    for(int i=0;i<150;i++)
    {
        Tick(1);
        if(hero is { IsValid:true }&&hero.Data is not null)break;
    }
    if(hero is not { IsValid:true }||hero.Data is null)return new{Ready=true,Passed=false,reason="hero data never loaded"};
    var possession=hero.GetComponent<Deadlock.HeroPossession>();
    if(possession is null)return new{Ready=true,Passed=false,reason="no possession component"};
    if(possession.IsPossessed)return new{Ready=true,Passed=false,reason="possessed before any press"};
    // A real press reaches RequestPossess over the network; a session has no remote caller, so drive
    // the synced possessor directly. The script harness's ticks do not run the possessed hero's own
    // OnUpdate either, so this drives the same watch the live update loop calls every frame.
    var pawn=new GameObject(true,"TestPawn");
    var controller=pawn.Components.Create<PlayerController>();
    pawn.NetworkSpawn(true,null);
    Tick(2);
    typeof(Deadlock.HeroPossession).GetProperty("Possessor")?.SetValue(possession,pawn);
    typeof(Deadlock.HeroPossession).GetMethod("ApplyWatch",
        System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)?.Invoke(possession,null);
    bool possessed=possession.IsPossessed&&possession.Possessor==pawn;
    var pawnController=pawn.GetComponent<PlayerController>();
    // The engine re-asserts input control between passes; the freeze component's PreInput hook
    // re-clears it every pass, so the applied flag and the freeze's presence are the durable state.
    bool frozen=!pawnController.UseInputControls&&!pawnController.EnablePressing;
    Tick(2);
    // The freeze applies only when the pawn answers to the local connection; this session's spawned
    // pawn answers to the host connection, so apply the freeze the way a live possessor's machine does.
    var freezeType=possession.GetType().Assembly.GetType("Deadlock.PawnFreeze");
    var appliedFreeze=freezeType?.GetMethod("Apply",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic)?
        .Invoke(null,new object[]{pawn,possession}) as Component;
    bool freezeGuarded=appliedFreeze is { IsValid:true }&&appliedFreeze.GameObject==pawn;
    // The hero's host input reads the possessor's eyes: aim the frozen pawn's eyes, expect the hero to aim too.
    pawnController.EyeAngles=new Angles(5f,25f,0f);
    Tick(3);
    var heroAim=hero.EyeAngles;
    bool aimFollows=MathF.Abs(heroAim.yaw-25f)<.5f&&MathF.Abs(heroAim.pitch-5f)<.5f;
    // Eject hands the pawn back: the release the hold-to-leave and eject binds reach.
    typeof(Deadlock.HeroPossession).GetMethod("Release",
        System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)?.Invoke(possession,null);
    typeof(Deadlock.HeroPossession).GetMethod("ApplyWatch",
        System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)?.Invoke(possession,null);
    Tick(2);
    bool restored=!possession.IsPossessed&&pawnController.UseInputControls&&pawnController.EnablePressing&&
        (pawnController.Body is null||pawnController.Body.Enabled);
    pawn.Destroy();
    Tick(1);
    return new{Ready=true,Passed=possessed&&frozen&&freezeGuarded&&aimFollows&&restored,
        possessed,frozen,freezeGuarded,aimFollows,restored,heroAim=heroAim.ToString()};
}
finally{scene.Destroy();}
