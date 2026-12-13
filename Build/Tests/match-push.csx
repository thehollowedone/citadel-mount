var mount=await Sandbox.Mounting.Directory.Mount("deadlock");
if(mount?.IsMounted!=true)return new{Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var map=new GameObject(true,"Advancing wave").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_midtown";
    map.SpawnHero="";
    map.LoadMap();
    void Tick(int n){for(int f=0;f<n;f++)scene.GameTick(1f/30);}
    Tick(3);
    var routes=scene.GetAllComponents<Deadlock.DeadlockLaneRoutes>().Single();
    if(!routes.StartMatch())return new{Ready=true,Passed=false};
    var amber=routes.Departures.Where(d=>d.Team==2).ToArray();
    var blue=routes.Departures.Where(d=>d.Team==3).ToArray();
    var targets=scene.GetAllComponents<Deadlock.DeadlockPracticeTarget>().Where(t=>{
        var e=t.GetComponent<Deadlock.DeadlockEntity>();
        return e.Classname=="info_super_trooper_spawn" && e.Get("teamnumber")=="3";
    }).ToArray();
    Tick(210);
    foreach(var marker in blue)routes.UnitAt(marker).GameObject.Destroy();
    Tick(2);
    bool cleared=blue.All(m=>!routes.UnitAt(m).IsValid());
    Tick(910);
    bool refilled=routes.Wave==2 && blue.All(m=>routes.UnitAt(m).IsValid());
    for(int i=0;i<110 && targets.Any(t=>t.DamageTaken==0);i++)Tick(12);
    var health=targets.Select(t=>new{t.DamageTaken,at=t.WorldPosition.ToString()}).ToArray();
    var actors=amber.Select(m=>routes.UnitAt(m)).Where(n=>n.IsValid()).Select(n=>new{n.LaneIndex,n.Health,n.BlockedPlans,n.BlockedSteps,position=n.WorldPosition.ToString()}).ToArray();
    var result=new{Ready=true,Passed=cleared && refilled && health.Length==3 && health.All(t=>t.DamageTaken>0),cleared,refilled,routes.Wave,health,actors};
    routes.EndMatch();
    return result;
}
finally{scene.Destroy();}
