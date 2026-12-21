// A lane squad advances abreast, and the opening wave rides at its own speed.
//
// trooper_base's m_flSquadDistance is the gap between the four troopers of one lane squad: DeadlockLaneRoutes
// spaces each track's slot either side of its lane's line, centred on it, so four guides from one point come back
// four abreast and level with each other - not stacked on the guide, and not trailing off to one side with the
// march order broken. The load side carries the same number, plus the cable speeds: the opening wave rides
// citadel_zipline_speed's first-wave share (1050 x 33.3333% = 350) while reinforcements keep 1050, so a wave that
// is meant to take longer is not delivered at the reinforcement speed.
//
// The spacing half runs on a scratch floor and four straight tracks on one lane, so it measures the guide itself
// rather than a map's authored geometry; the numbers half runs on a loaded dl_midtown, where they come from the
// map's own data.
var mount=await Sandbox.Mounting.Directory.Mount(Deadlock.DeadlockMounts.Ident);
if(mount?.IsMounted!=true)return new{Ready=false};
var errors=new List<string>();
var rows=new List<object>();

// 1. Four slots of one lane, on a flat floor: the guide's own spacing.
{
    var scene=new Scene();
    try
    {
        using var scope=scene.Push();
        var floor=new GameObject(true,"Spacing floor").Components.Create<BoxCollider>();
        floor.Static=true;
        floor.WorldPosition=new Vector3(0,0,-32);
        floor.Scale=new Vector3(4000,4000,64);
        var routesGo=new GameObject(true,"Spacing routes");
        var routes=routesGo.Components.Create<Deadlock.DeadlockLaneRoutes>();
        for(var slot=0;slot<4;slot++)
            routes.Tracks.Add(new Deadlock.DeadlockLaneRoutes.Track
            {
                Lane=1,
                Slot=slot,
                NodeCount=2,
                Points=new List<Vector3>{new(0,0,0),new(2000,0,0)},
            });
        routes.SquadDistance=50;
        for(var i=0;i<4;i++)scene.GameTick(1f/60);
        // One guide per slot, asked from the same place: the slots are the tracks, and the point is 300 units up
        // the lane so the guide has a leg to walk.
        List<Vector3> Guides()
        {
            var points=new List<Vector3>();
            for(var slot=0;slot<4;slot++)
            {
                var lane=slot;
                if(!routes.TryGuide(new Vector3(300,0,32),false,ref lane,out var destination))
                {
                    errors.Add("slot "+slot+" returned no guide at all: the lane's tracks are not walkable from the probe point - look at DeadlockLaneRoutes.TryGuide's distance and Standable probes");
                    return points;
                }
                points.Add(destination);
            }
            return points;
        }
        var spread=Guides();
        if(spread.Count==4)
        {
            var right=Vector3.Right;
            var lateral=spread.Select(p=>p.Dot(right)).ToArray();
            var lead=spread.Select(p=>p.x).ToArray();
            var gaps=Enumerable.Range(1,3).Select(i=>MathF.Abs(lateral[i]-lateral[i-1])).ToArray();
            var centred=MathF.Abs(lateral.Average())<.5f;
            var level=lead.Max()-lead.Min()<.5f;
            rows.Add(new{spacing=50,lateral,lead,gaps,centred,level});
            if(gaps.Any(g=>MathF.Abs(g-50)>.5f))
                errors.Add("a 50-unit squad spacing produced gaps of "+string.Join(", ",gaps.Select(g=>g.ToString("0.##")))+
                    " instead of 50: the four slots are not one gap apart - look at DeadlockLaneRoutes.SlotLine's slot offset");
            if(!centred)
                errors.Add("the four slots sit "+lateral.Average().ToString("0.##")+" off the lane's centre instead of across it: a squad that trails off one side walks the same side of the lane all march");
            if(!level)
                errors.Add("the slots are "+(lead.Max()-lead.Min()).ToString("0.##")+" units apart along the lane instead of level: spacing must not change the lead the guide gives every trooper");
        }
        // No spacing leaves every slot on the track, where the guide is the track's own point.
        routes.SquadDistance=0;
        var stacked=Guides();
        var onTrack=stacked.Count==4&&stacked.All(p=>p.Distance(stacked[0])<.01f);
        rows.Add(new{spacing=0,stacked=stacked.Select(p=>p.ToString()).ToArray()});
        if(!onTrack)
            errors.Add("with no squad spacing the four slots did not land on one point: a lane with m_flSquadDistance 0 has no squad line to spread over - look at DeadlockLaneRoutes.SlotLine's early return");
    }
    finally{scene.Destroy();}
}

// 2. The same numbers as the map loads them: dl_midtown's own lane data.
{
    var scene=new Scene();
    try
    {
        using var scope=scene.Push();
        var map=new GameObject(true,"Spacing map").Components.Create<Deadlock.DeadlockMap>();
        map.MapName="dl_midtown";
        map.SpawnHero="";
        map.LoadMap();
        for(var i=0;i<10;i++)scene.GameTick(1f/60);
        var routes=scene.GetAllComponents<Deadlock.DeadlockLaneRoutes>().FirstOrDefault();
        if(routes is null||!routes.IsValid())
        {
            errors.Add("dl_midtown produced no lane routes to read the squad and cable numbers from");
        }
        else
        {
            rows.Add(new{squadDistance=routes.SquadDistance,ziplineSpeed=routes.ZiplineSpeed,firstWave=routes.ZiplineFirstWaveSpeed});
            if(MathF.Abs(routes.SquadDistance-50)>.01f)
                errors.Add("the loaded map's squad distance is "+routes.SquadDistance+" instead of 50: the lane entity's m_flSquadDistance is not reaching DeadlockLaneRoutes.SquadDistance - look at the lane loader");
            if(MathF.Abs(routes.ZiplineSpeed-1050)>.01f)
                errors.Add("the loaded map's zipline speed is "+routes.ZiplineSpeed+" instead of 1050 (citadel_zipline_speed)");
            // 1050 x 33.3333%: the opening wave, before reinforcements take over at the full cable speed.
            if(MathF.Abs(routes.ZiplineFirstWaveSpeed-350)>.01f)
                errors.Add("the loaded map's first-wave zipline speed is "+routes.ZiplineFirstWaveSpeed+" instead of 350: an opening wave rode at the reinforcement speed, which is the wave the squash is measured against");
        }
    }
    finally{scene.Destroy();}
}

return new{Ready=true,Passed=errors.Count==0,errors,rows};
