var mount=await Sandbox.Mounting.Directory.Mount("deadlock");
if(mount?.IsMounted!=true)return new{Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var map=new GameObject(true,"Opposing waves").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_midtown";
    map.SpawnHero="";
    map.LoadMap();
    void Tick(int n){for(int f=0;f<n;f++)scene.GameTick(1f/30);}
    Tick(3);
    var routes=scene.GetAllComponents<Deadlock.DeadlockLaneRoutes>().Single();
    var markers=routes.Departures.ToArray();
    bool Send(Deadlock.DeadlockLaneRoutes.Departure d)
    {
        var track=routes.Tracks[d.TrackIndex];
        return routes.TryDeployTrooper(d.Team,track.Lane,track.Slot,track.Slot==3);
    }
    int launched=markers.Count(Send);
    Tick(240);
    var actors=markers.Select(d=>routes.UnitAt(d)).ToArray();
    int landed=actors.Count(u=>u.IsValid() && u.Active);
    var hp=actors.Select(u=>u.Health).ToArray();
    var hurt=new int[markers.Length];
    var pulses=new int[markers.Length];
    var healed=new int[markers.Length];
    var deaths=new int[markers.Length];
    var last=actors.Select(u=>u.WorldPosition).ToArray();
    var contact=new HashSet<int>();
    for(int f=240;f<3000;f+=3)
    {
        Tick(3);
        for(int i=0;i<actors.Length;i++)
        {
            if(deaths[i]!=0)continue;
            var unit=actors[i];
            if(!unit.IsValid() || unit.Health<=0){deaths[i]=f+3;continue;}
            last[i]=unit.WorldPosition;
            pulses[i]=unit.LanePulses;
            if(unit.Health<hp[i])hurt[i]++;
            if(unit.Health>hp[i])healed[i]++;
            hp[i]=unit.Health;
            if(Math.Abs(last[i].y)<1500 && actors.Any(a=>a.IsValid() && a.Active && a.LaneTeam!=unit.LaneTeam &&
                a.Health>0 && a.WorldPosition.Distance(last[i])<700))contact.Add(routes.Tracks[markers[i].TrackIndex].Lane);
        }
    }
    Tick(120);
    var rows=new List<object>();
    var reinforcements=new List<Deadlock.MountedLaneTrooper>();
    var defeated=new List<Deadlock.MountedLaneTrooper>();
    int replaced=0,dead=0,duplicates=0;
    for(int i=0;i<markers.Length;i++)
    {
        var d=markers[i];
        bool live=actors[i].IsValid() && actors[i].Health>0;
        if(!live){dead++;defeated.Add(actors[i]);}
        bool sent=Send(d);
        if(sent && !live){replaced++;reinforcements.Add(routes.UnitAt(d));}
        if((sent && live) || Send(d))duplicates++;
        rows.Add(new{d.Team,d.TrackIndex,live,sent,death=deaths[i],pulses=pulses[i],hurt=hurt[i],healed=healed[i],hp=hp[i],pos=last[i].ToString()});
    }
    Tick(240);
    int active=markers.Count(d=>routes.UnitAt(d) is {Active:true,Health:>0});
    int arrived=reinforcements.Distinct().Count(u=>u.IsValid() && u.Active && u.Health>0 && !actors.Contains(u));
    int survivors=actors.Count(u=>u.IsValid() && u.Active && u.Health>0);
    bool retired=defeated.All(u=>!u.IsValid());
    map.Enabled=false;
    Tick(3);
    bool released=!scene.GetAllComponents<Deadlock.MountedLaneTrooper>().Any(u=>u.LaneTeam!=0)
        && !scene.GetAllComponents<LineRenderer>().Any(x=>x.GameObject.Name=="Lane pulse");
    return new{Ready=true,Passed=launched==24 && landed==24 && contact.Count==3 && dead>0 && replaced==dead && duplicates==0
        && arrived==replaced && survivors+arrived==active && retired && released,
        launched,landed,contact,dead,replaced,duplicates,active,arrived,survivors,retired,released,rows};
}
finally{scene.Destroy();}
