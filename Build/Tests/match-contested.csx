var mount=await Sandbox.Mounting.Directory.Mount("deadlock");
if(mount?.IsMounted!=true)return new{Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var map=new GameObject(true,"Contested lanes").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_midtown";
    map.SpawnHero="";
    map.LoadMap();
    void Tick(int n){for(int i=0;i<n;i++)scene.GameTick(1f/30);}
    Tick(3);
    var routes=scene.GetAllComponents<Deadlock.DeadlockLaneRoutes>().Single();
    if(!routes.StartMatch())return new{Ready=true,Passed=false,reason="start"};
    var seen=new HashSet<Guid>();
    var hurt=new HashSet<int>();
    var contacts=new HashSet<int>();
    var teams=new HashSet<int>();
    var rows=new List<object>();
    int peak=0;
    var guardians=scene.GetAllComponents<Deadlock.DeadlockPracticeTarget>()
        .Where(t=>t.GetComponent<Deadlock.DeadlockEntity>().Classname=="info_super_trooper_spawn").ToArray();
    for(int second=1;second<=120 && routes.RoundLive;second++)
    {
        Tick(30);
        var live=scene.GetAllComponents<Deadlock.MountedLaneTrooper>()
            .Where(u=>u.Active && u.Health>0 && u.MapTeam is 2 or 3 && u.LaneIndex>=0).ToArray();
        peak=Math.Max(peak,live.Length);
        foreach(var unit in live)
        {
            seen.Add(unit.GameObject.Id);
            teams.Add(unit.MapTeam);
            int lane=routes.Tracks[unit.LaneIndex].Lane;
            if(unit.Health<unit.MaxHealth)hurt.Add(lane);
            if(!contacts.Contains(lane) && live.Any(other=>other.MapTeam!=unit.MapTeam &&
                routes.Tracks[other.LaneIndex].Lane==lane && other.WorldPosition.Distance(unit.WorldPosition)<700))
                contacts.Add(lane);
        }
        if(second%30==0)rows.Add(new{second,routes.Wave,amber=live.Count(u=>u.MapTeam==2),
            sapphire=live.Count(u=>u.MapTeam==3),spawned=seen.Count,damage=guardians.Select(t=>t.DamageTaken).ToArray()});
    }
    int waves=routes.Wave,seconds=routes.RoundSeconds;
    routes.EndMatch();
    Tick(5);
    bool cleared=!scene.GetAllComponents<Deadlock.MountedLaneTrooper>().Any(u=>u.MapTeam is 2 or 3);
    var bridges=scene.GetAllComponents<Deadlock.DeadlockBridge>().ToArray();
    foreach(var bridge in bridges)bridge.Delay=1;
    bool restarted=routes.StartMatch();
    Tick(10);
    var restart=new{started=restarted,routes.Wave,routes.RoundSeconds,routes.Winner,
        damaged=guardians.Count(t=>t.DamageTaken!=0),
        absent=routes.Departures.Where(d=>!routes.UnitAt(d).IsValid()).Select(d=>new{d.Team,d.TrackIndex}).ToArray()};
    restarted &= routes.Wave==1 && routes.RoundSeconds==0 && routes.Winner==0 &&
        guardians.All(t=>t.DamageTaken==0) && routes.Departures.All(d=>routes.UnitAt(d).IsValid());
    bool bridgeClock=bridges.Length==2 && bridges.All(b=>b.Current==null);
    Tick(25);
    bridgeClock &= bridges.All(b=>b.Current!=null);
    routes.EndMatch();
    Tick(3);
    return new{Ready=true,Passed=teams.Count==2 && contacts.Count==3 && hurt.Count==3 && waves==1+seconds/30 && seconds>=119 &&
        seen.Count>48 && peak<=72 && guardians.Length==6 && cleared && restarted && bridgeClock,
        teams,contacts,hurt,waves,seconds,peak,cleared,restarted,restart,bridgeClock,rows};
}
finally{scene.Destroy();}
