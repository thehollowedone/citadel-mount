var mount=await Sandbox.Mounting.Directory.Mount(Deadlock.DeadlockMounts.Ident);
if(mount?.IsMounted!=true)return new{Ready=false};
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
    // The unmounted prefab's own numbers are what wave one must deploy with.
    var pristine=GameObject.Clone(PrefabFile.Load(Deadlock.DeadlockMounts.Path("entities/npcs/trooper.prefab")),
        new CloneConfig{Transform=new Transform(Vector3.Up*16000),StartEnabled=false});
    pristine.NetworkSpawn(true,null);
    Tick(2);
    var baseUnit=pristine.GetComponent<Deadlock.MountedLaneTrooper>(true);
    float baseHealth=baseUnit.MaxHealth;
    float baseDps=baseUnit.LaneDps;
    pristine.Destroy();
    if(baseHealth<=0||baseDps<=0)return new{Ready=true,Passed=false,baseHealth,baseDps};
    Tick(3);
    var first=routes.Departures.Select(d=>(departure:d,unit:routes.UnitAt(d))).ToArray();
    if(first.Any(x=>x.unit==null||!x.unit.IsValid()))
        return new{Ready=true,Passed=false,deployed=first.Count(x=>x.unit.IsValid())};
    // Slot 3 of each lane fields a medic with its own numbers; the trooper slots carry the prefab's.
    bool Medic(Deadlock.DeadlockLaneRoutes.Departure d)=>routes.Tracks[d.TrackIndex].Slot==3;
    bool opening=first.Where(x=>!Medic(x.departure))
        .All(x=>MathF.Abs(x.unit.MaxHealth-baseHealth)<.001f&&MathF.Abs(x.unit.LaneDps-baseDps)<.001f);
    // Clear the first wave so the second deploys into empty lanes and nothing dies on its own.
    foreach(var x in first)x.unit.GameObject.Destroy();
    Tick(3);
    int wave=routes.Wave;
    int waited=0;
    for(;waited<1100&&routes.Wave<2;waited++)Tick(1);
    int waveTwo=routes.Wave;
    var second=scene.GetAllComponents<Deadlock.MountedLaneTrooper>().Where(u=>u.IsValid()&&u.Health>0).ToArray();
    // Wave two deploys at the round's current minute: health and damage carry the documented growth.
    int seconds=routes.RoundSeconds;
    float healthFactor=1+MathF.Min(100,seconds/60f*routes.TrooperHealthGrowth)*.01f;
    float damageFactor=1+MathF.Min(100,seconds/60f*routes.TrooperDamageGrowth)*.01f;
    var grown=second.Where(u=>u.LaneIndex>=0&&routes.Tracks[u.LaneIndex].Slot!=3).ToArray();
    bool tougher=grown.Length>0&&grown.All(u=>MathF.Abs(u.MaxHealth-baseHealth*healthFactor)<.05f);
    bool stronger=grown.All(u=>MathF.Abs(u.LaneDps-baseDps*damageFactor)<.05f)&&damageFactor>1;
    routes.EndMatch();
    Tick(3);
    bool cleared=routes.Winner==0&&!routes.RoundLive&&routes.RoundSeconds==0&&
        !scene.GetAllComponents<Deadlock.MountedLaneTrooper>().Any(u=>u.IsValid());
    return new{Ready=true,Passed=opening&&wave==1&&waveTwo==2&&waited<1100&&second.Length==24&&
        grown.Length==18&&tougher&&stronger&&cleared,
        opening,wave,waveTwo,waited,deployed=second.Length,grown=grown.Length,seconds,
        healthFactor,damageFactor,baseHealth,baseDps,tougher,stronger,cleared};
}
finally{scene.Destroy();}
