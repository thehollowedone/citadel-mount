var mount=await Sandbox.Mounting.Directory.Mount("citadel");
if(mount?.IsMounted!=true)return new{Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var map=new GameObject(true,"Unopposed march").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_midtown";
    map.SpawnHero="";
    map.LoadMap();
    void Tick(int n){for(int f=0;f<n;f++)scene.GameTick(1f/30);}
    Tick(3);
    var routes=scene.GetAllComponents<Deadlock.DeadlockLaneRoutes>().Single();
    var rows=new List<object>();
    foreach(int team in new[]{2,3})
    {
        foreach(var marker in routes.Departures)marker.Anchor.Enabled=marker.Team==team;
        var targets=scene.GetAllComponents<Deadlock.DeadlockPracticeTarget>().Where(t=>{
            var e=t.GetComponent<Deadlock.DeadlockEntity>();
            return e.Get("teamnumber")== (5-team).ToString() && e.Classname is "info_super_trooper_spawn" or "npc_boss_tier2" or "npc_barrack_boss" or "destroyable_building" or "npc_boss_tier3";
        }).ToArray();
        // Accelerate structure health only. No teleportation, damage injection or path overrides.
        foreach(var target in targets)
        {
            target.Capacity=40;
            if(target.PhaseTwoHealth>0)target.PhaseTwoHealth=40;
        }
        if(!routes.StartMatch())return new{Ready=true,Passed=false,rows};
        int ticks=0,peak=0;
        bool exposed=false;
        var patron=targets.Single(t=>t.PhaseTwoHealth>0);
        for(;ticks<5400 && routes.RoundLive;ticks+=6)
        {
            Tick(6);
            if(ticks%30==0)
            {
                var live=scene.GetAllComponents<Deadlock.MountedLaneTrooper>().Where(u=>u.MapTeam==team && u.Health>0).ToArray();
                peak=Math.Max(peak,live.Length);
                // citadel_trooper_max_per_lane defaults to 0, the cap off; the route carries the number the round honours.
                if(routes.MaxPerLane>0 && live.GroupBy(u=>u.LaneIndex).Any(g=>g.Count()>routes.MaxPerLane))
                    return new{Ready=true,Passed=false,team,ticks,peak,reason="wave limit"};
            }
            exposed |= patron.PhaseTwo && patron.DamageTaken<patron.TotalHealth;
        }
        var left=targets.Where(t=>t.DamageTaken<t.TotalHealth).Select(t=>new{name=t.GetComponent<Deadlock.DeadlockEntity>().Classname,at=t.WorldPosition.ToString(),t.DamageTaken}).ToArray();
        var actors=routes.Departures.Select(m=>routes.UnitAt(m)).Where(n=>n.IsValid()).Select(n=>new{n.LaneIndex,n.Health,n.BlockedPlans,n.BlockedSteps,position=n.WorldPosition.ToString()}).ToArray();
        rows.Add(new{team,ticks,peak,exposed,routes.Winner,routes.RoundStatus,left,actors});
        if(routes.Winner!=team || targets.Length!=15 || patron.DamageTaken!=80 || peak<=12)return new{Ready=true,Passed=false,rows};
        routes.EndMatch();
        Tick(5);
        if(routes.Wave!=0 || routes.Winner!=0 || scene.GetAllComponents<Deadlock.MountedLaneTrooper>().Any(u=>u.MapTeam==team))
            return new{Ready=true,Passed=false,team,reason="wave cleanup",rows};
    }
    return new{Ready=true,Passed=true,rows};
}
finally{scene.Destroy();}
