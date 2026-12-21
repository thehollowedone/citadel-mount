var mount=await Sandbox.Mounting.Directory.Mount(Deadlock.DeadlockMounts.Ident);
if(mount?.IsMounted!=true)return new{Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var map=new GameObject(true,"Hold stage").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_hideout";
    map.SpawnHero="";
    map.LoadMap();
    void Tick(int n){for(int i=0;i<n;i++)scene.GameTick(1f/60);}
    // The map stays parked below; the hero walks on this floor far above it.
    var floor=new GameObject(true,"Hold floor").Components.Create<BoxCollider>();
    floor.Static=true;
    floor.WorldPosition=new Vector3(80000,0,7984);
    floor.Scale=new Vector3(200000,4000,32);
    Tick(3);
    var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
    var heroGo=new GameObject(false,"Caster");
    heroGo.WorldPosition=new Vector3(0,0,8001);
    var hero=heroGo.Components.Create<Deadlock.DeadlockHero>();
    hero.StartAtSpawnPoint=false;

    // The channels whose entry says the caster cannot move at all (ChannelMoveSpeed 0). Which hero carries each is
    // the game's own binding, so the hero is picked by finding one of them in its signature slots.
    var standing=new[]{"citadel_ability_storm_cloud","citadel_ability_self_vacuum","ability_ult_combo",
        "citadel_ability_wrecker_garbage_suck"};
    int slot=-1;
    foreach(var name in new[]{"hero_gigawatt","hero_dynamo","hero_wraith","hero_krill","hero_wrecker","hero_chrono",
        "hero_atlas","hero_kali"})
    {
        hero.Hero=name;
        heroGo.Enabled=true;
        Tick(3);
        if(hero.Data==null)continue;
        var index=hero.Data.Signatures.ToList().FindIndex(s=>s!=null&&standing.Contains(s.Kind));
        if(index<0)continue;
        slot=index;
        break;
    }
    if(slot<0)return new{Ready=false,missing="a hero carrying a ChannelMoveSpeed 0 channel"};
    var kind=hero.Data.Signatures[slot].Kind;
    var type=hero.GetType();
    var abilities=type.GetField("abilities",flags).GetValue(hero);
    bool Held()=>(bool)abilities.GetType().GetProperty("CastStopsMovement").GetValue(abilities);
    float Speed()=>hero.Controller.Velocity.WithZ(0).Length;
    // The press, then the frames the channel takes to open (its own cast delay).
    void Press(int frames)
    {
        for(var i=0;i<frames;i++)
            hero.Simulate(new Deadlock.DeadlockHero.HeroInput{Move=new Vector2(0,0),Signature=i==0?slot+1:0},1f/60);
    }

    var errors=new List<string>();
    var rows=new List<object>();

    // A hero already running keeps its speed: friction is slow on the ground and nearly absent in the air, so a
    // hold that only took the keys would let him walk on through it.
    for(var i=0;i<40;i++)
        hero.Simulate(new Deadlock.DeadlockHero.HeroInput{Move=new Vector2(1,0)},1f/60);
    var running=Speed();
    Press(30);
    var open=Held();
    var before=Speed();
    for(var i=0;i<3;i++)
        hero.Simulate(new Deadlock.DeadlockHero.HeroInput{Move=new Vector2(1,0)},1f/60);
    var after=Speed();
    rows.Add(new{cast=kind,running,open,before,after});
    if(running<100)errors.Add($"the hero never built a run to hold: {running} units a second");
    else if(!open)errors.Add($"{kind} ran 30 frames and the hero was never held (CastStopsMovement false)");
    else if(after>5f)errors.Add($"the held hero still carried {after} units a second three frames into the hold");

    return new{Ready=true,Passed=errors.Count==0,hero=hero.Hero,slot=slot+1,rows,errors};
}
finally{scene.Destroy();}
