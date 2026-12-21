var mount=await Sandbox.Mounting.Directory.Mount(Deadlock.DeadlockMounts.Ident);
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var map=new GameObject(true,"Wave clock").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_midtown";
    map.SpawnHero="";
    map.LoadMap();
    void Tick(int n){for(int i=0;i<n;i++)scene.GameTick(1f/30);}
    Tick(3);
    var routes=scene.GetAllComponents<Deadlock.DeadlockLaneRoutes>().Single();
    if(!routes.StartMatch())return new{Ready=true,Passed=false,reason="cannot start"};
    var pristine=GameObject.Clone(PrefabFile.Load(Deadlock.DeadlockMounts.Path("entities/npcs/trooper.prefab")),
        new CloneConfig{Transform=new Transform(Vector3.Up*16000),StartEnabled=false});
    pristine.NetworkSpawn(true,null);
    Tick(2);
    var baseUnit=pristine.GetComponent<Deadlock.MountedLaneTrooper>(true);
    float baseHealth=baseUnit.MaxHealth;
    float baseDps=baseUnit.LaneDps;
    pristine.Destroy();
    Tick(3);
    // Wave one is the game's 16 s spawn_initial and the interval is 30 s, so wave two lands at 46 s (~1380 ticks).
    // Wave one's troopers stay alive and are counted with the second muster.
    int waited=0;
    for(;waited<1450&&routes.Wave<2;waited++)Tick(1);
    // Each departure's rider answers three separate questions - does its actor exist, is it still held out of the
    // lane, and what does UnitAt say - sampled at the flip and again once every rider has landed, so a run that
    // ends with no live troopers names which of the three disagrees.
    object[] Riders() => routes.Departures.Select(d => (object)new
    {
        lane = routes.Tracks[d.TrackIndex].Lane, slot = routes.Tracks[d.TrackIndex].Slot, team = d.Team,
        actor = routes.RiderExists(d), suspended = routes.RiderSuspended(d), assigned = routes.UnitAt(d) != null,
        health = routes.UnitAt(d)?.Health ?? 0,
    }).ToArray();
    var afterFlip = Riders();
    // After the flip the wave-2 trips ride the zips suspended; wait until every rider has landed.
    int settling=0;
    for(;settling<150&&routes.Departures.Any(d=>routes.RiderSuspended(d));settling++)Tick(1);
    var afterSettle = Riders();
    int seconds=routes.RoundSeconds;
    float healthFactor=1+MathF.Min(100,seconds/60f*routes.TrooperHealthGrowth)*.01f;
    // npc_units gives trooper DPS growth to the medic alone (3% a minute); these lanes field the rest.
    float damageFactor=1f;
    var second=scene.GetAllComponents<Deadlock.MountedLaneTrooper>().Where(u=>u.IsValid()&&u.Health>0).ToArray();
    var grown=second.Where(u=>u.LaneIndex>=0&&routes.Tracks[u.LaneIndex].Slot!=3).ToArray();
    bool tougher=grown.Length>0&&grown.All(u=>MathF.Abs(u.MaxHealth-baseHealth*healthFactor)<.05f);
    bool stronger=grown.All(u=>MathF.Abs(u.LaneDps-baseDps*damageFactor)<.05f);
    routes.EndMatch();
    Tick(3);
    bool cleared=routes.Winner==0&&!routes.RoundLive&&routes.RoundSeconds==0&&
        !scene.GetAllComponents<Deadlock.MountedLaneTrooper>().Any(u=>u.IsValid());
    // Wave one's 24 troopers stay alive under wave two's 24, and 36 of the 48 are the non-medic kinds
    // (18 per wave, slot 3 of each of the six lanes being the medic).
    return new{Ready=true,Passed=second.Length==48&&grown.Length==36&&tougher&&stronger&&cleared,
        waited,settling,deployed=second.Length,grown=grown.Length,seconds,healthFactor,damageFactor,
        tougher,stronger,cleared,afterFlip,afterSettle};
}
finally{scene.Destroy();}
