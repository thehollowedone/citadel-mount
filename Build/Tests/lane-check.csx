var mount = await Sandbox.Mounting.Directory.Mount( "deadlock" );
if ( mount?.IsMounted != true ) return new { Ready = false };
var scene = new Scene();
var walks = new List<float>();
var detours = new List<object>();
var errors = new List<string>();
// Isolate the patrol schedule from all contacts. A route query alone cannot prove that an NPC moves.
foreach (var reverse in new[] {false,true})
{
    var scratch=new Scene();
    try
    {
        using var test=scratch.Push();
        var floor=new GameObject(true,"Floor").Components.Create<BoxCollider>();
        floor.Static=true;
        floor.Center=new Vector3(0,0,-16);
        floor.Scale=new Vector3(3000,1000,32);
        var path=new GameObject(true,"Route").Components.Create<Deadlock.DeadlockLaneRoutes>();
        path.Tracks.Add(new Deadlock.DeadlockLaneRoutes.Track{Lane=1,Points=[new Vector3(-900,0,1),new Vector3(0,0,1),new Vector3(900,0,1)]});
        var slug=reverse?"trooper":"trooper_ally";
        var unit=GameObject.Clone(PrefabFile.Load("mount://citadel/entities/npcs/"+slug+".prefab"),new CloneConfig{Transform=new Transform(Vector3.Up),StartEnabled=false});
        unit.NetworkSpawn(true,null);
        for(int n=0;n<120;n++)scratch.GameTick(1f/60);
        walks.Add(unit.WorldPosition.x);
        int direction = reverse ? -1 : 1;
        int pin = 0;
        if (path.TryGuide(new Vector3(0, 0, 300), reverse, ref pin, out _))
            errors.Add("Pinned route selected through another floor");
        if (!path.TryGuide(new Vector3(0, 600, 1), reverse, ref pin, out var guide) ||
            guide.y >= 600 || guide.Distance(new Vector3(0,600,1)) > 221)
            errors.Add("Return step skipped the nearest lane segment");
        var block = new GameObject(true, "Narrow obstruction").Components.Create<BoxCollider>();
        block.Static = true;
        block.Center = new Vector3(direction * 640, 0, 80);
        block.Scale = new Vector3(32, 64, 160);
        float offset = 0;
        for (int f = 0; f < 360; f++)
        {
            scratch.GameTick(1f/60);
            var at = unit.WorldPosition;
            offset = Math.Max(offset, Math.Abs(at.y));
            if (Math.Abs(at.x - block.Center.x) < 16 && Math.Abs(at.y) < 32)
            {
                errors.Add("Patrol crossed solid obstacle");
                break;
            }
        }
        var end = unit.WorldPosition;
        var endpoint = new Vector3(direction * 900, 0, 1);
        if (offset < 33 || end.Distance(endpoint) > 25) errors.Add("Patrol failed to rejoin after obstruction");
        for (int f=0;f<120;f++) scratch.GameTick(1f/60);
        if (unit.WorldPosition.Distance(endpoint) > 25) errors.Add("Endpoint patrol wandered off");
        detours.Add(new {reverse,offset,finish=end.ToString(),held=unit.WorldPosition.ToString(),
            schedule=unit.GetComponent<Deadlock.MountedLaneTrooper>()?.ActiveSchedule?.GetType().Name??"none"});
    }
    finally {scratch.Destroy();}
}
try
{
    using var scope = scene.Push();
    var map = new GameObject( true, "Lane check" ).Components.Create<Deadlock.DeadlockMap>();
    map.MapName = "dl_midtown";
    map.SpawnHero = "";
    map.LoadMap();
    scene.GameTick( 1f / 60 );
    var routes = scene.GetAllComponents<Deadlock.DeadlockLaneRoutes>().SingleOrDefault();
    if ( !routes.IsValid() ) return new { Ready = true, Passed = false, Reason = "No lane routes" };
    if(walks[0]<50 || walks[1]>-50) errors.Add("No patrol movement");
    var tracks = routes.Tracks;
    var nodes = tracks.Sum( t => t.NodeCount );
    var samples = tracks.Sum( t => t.Points.Count );
    if ( tracks.Count != 12 || nodes != 517 || tracks.Select( t => (t.Lane, t.Slot) ).Distinct().Count() != 12 )
        errors.Add( "Expected four distinct tracks per lane and 517 authored nodes" );

    Vector3 World( Vector3 local ) => routes.WorldTransform.PointToWorld( local );
    for ( int i = 0; i < tracks.Count; i++ )
    {
        var track = tracks[i];
        var points = track.Points;
        var label = $"{track.Lane}/{track.Slot}";
        if ( track.Lane is not (1 or 4 or 6) || track.Slot is < 0 or > 3 ||
            points.Count < track.NodeCount || points.Any( p => !float.IsFinite( p.LengthSquared ) ) ||
            points[0].y > -7300 || points[^1].y < 7300 )
        {
            errors.Add( $"{label}: invalid samples or direction" );
            continue;
        }
        // Query a known point near the river in both directions, including independent slot acquisition.
        var index = Enumerable.Range( 1, points.Count - 2 ).OrderBy( x => MathF.Abs( points[x].y ) ).First();
        var here = World( points[index] );
        var ahead = World( points[index + 1] ) - World( points[index - 1] );
        int lane = -1;
        if ( !routes.TryGuide( here, false, ref lane, out var forward ) || lane != i ||
            !routes.TryGuide( here, true, ref lane, out var back ) || lane != i ||
            (forward - here).Dot( ahead ) <= 0 || (back - here).Dot( ahead ) >= 0 )
            errors.Add( $"{label}: wrong slot or direction" );
        if ( routes.TryGuide( World( points[^1] ), false, ref lane, out _ ) ||
            routes.TryGuide( World( points[0] ), true, ref lane, out _ ) )
            errors.Add( $"{label}: wrapped past endpoint" );
        int free = -1;
        if ( routes.TryGuide( here + Vector3.Up * 5000, false, ref free, out _ ) || free != -1 ||
            routes.TryGuide( here + Vector3.Up * 5000, false, ref lane, out _ ) || lane != i )
            errors.Add( $"{label}: remote guidance" );
    }
    // The first yellow slot at river level is well separated from all other lanes.
    int unbound = -1, pinned = tracks.FindIndex( t => t.Lane == 1 && t.Slot == 0 );
    var outside = World( new Vector3( -8600, 0, 128 ) );
    if ( pinned < 0 || routes.TryGuide( outside, false, ref unbound, out _ ) ||
        !routes.TryGuide( outside, false, ref pinned, out var rejoin ) || rejoin.x <= outside.x )
        errors.Add( "A detour should only allow rejoining a previously acquired lane" );
    var slots=scene.GetAllComponents<Deadlock.DeadlockEncounters>().Single().Spots;
    var hp=slots.GroupBy(s=>s.Profile.Health).Select(g=>new{hp=g.Key,n=g.Count()}).ToArray();
    var times=slots.Select(s=>s.Respawn).Distinct().OrderBy(x=>x).ToArray();
    var noMelee=slots.Count(s=>s.Profile.NoMelee);
    var onlyMelee=slots.Count(s=>s.Profile.OnlyMelee);
    var abilities=slots.Count(s=>!string.IsNullOrEmpty(s.Profile.Ability));
    if(slots.Count!=146 || slots.Any(s=>!s.Center.IsValid() || string.IsNullOrEmpty(s.Profile.Key) || s.Profile.Tether<=0 ||
        s.Profile.Health<=0 || s.Profile.Speed<=0 || s.Profile.MeleeDamage<=0 || s.Profile.Damage<=0)) errors.Add("camp profile");
    if(noMelee!=42 || onlyMelee!=7 || abilities!=97) errors.Add("camp variants");
    if(!times.SequenceEqual(new float[]{85,280,300,320})) errors.Add("spawn intervals");
    var overrides = slots.Where(s => s.Camp is "sw_bodega_upstairs_camp" or "ne_theater_upstairs_camp" or "plaza_rink_01_camp").ToArray();
    if (overrides.Length!=9 || overrides.Any(s=>s.InitialDelay!=120 || s.Respawn!=300)) errors.Add("camp overrides");
    var bugs = scene.GetAllComponents<Deadlock.DeadlockCritter>().ToArray();
    if (bugs.Length!=60 || bugs.Any(b=>b.Health!=1 || b.Data.Reward!=1 || b.Data.Respawn!=15 || b.Data.Delay!=120 ||
        b.Data.Alternate is not {IsError:false} || b.Data.Chance!=.1f || b.GetComponentInChildren<BoxCollider>() is not { Active:true } ||
        b.GetComponentInChildren<Sandbox.Npcs.BaseNpc>().IsValid())) errors.Add("ambient slots");
    if (bugs.Length==0) return new { Ready=true, Passed=false, errors };
    var bug=bugs.First(b=>!b.Replaced);
    var data=bug.Data;
    var altClips=data.Alternate?.TryGetData<Deadlock.DeadlockLegacySequences>(out var sequences)==true
        ? sequences.Clips.Select(c=>c.Name).Take(12).ToArray() : Array.Empty<string>();
    var scratchPoint=new Vector3(0,0,24000);
    var floor=new GameObject(true,"Test floor").Components.Create<BoxCollider>();
    floor.Static=true;
    floor.Scale=new Vector3(2600,2600,32);
    floor.WorldPosition=scratchPoint-Vector3.Up*16;
    var go=new GameObject(false,"Test visitor");
    go.WorldPosition=scratchPoint+Vector3.Up;
    var hero=go.Components.Create<Deadlock.DeadlockHero>();
    var starts=scene.GetAllComponents<SpawnPoint>().Where(p=>p.Active).ToArray();
    int groups=0;
    foreach(int team in new[]{2,3})
    foreach(int wanted in new[]{1,4,6})
    {
        hero.SpawnTeam=team;
        hero.SpawnLane=wanted;
        var pair=starts.Where(p=>p.GetComponent<Deadlock.DeadlockEntity>() is {} e &&
            e.Get("teamnumber")==team.ToString() && e.Get("LaneNum")==wanted.ToString()).ToArray();
        if(pair.Length!=2 || !pair.Contains(hero.FindSpawnPoint())){errors.Add("team lane mismatch");continue;}
        pair[0].Enabled=false;
        if(hero.FindSpawnPoint()!=pair[1])errors.Add("inactive spawn selected");
        pair[1].Enabled=false;
        var fallback=hero.FindSpawnPoint();
        if(!fallback.IsValid() || fallback.GetComponent<Deadlock.DeadlockEntity>().Get("teamnumber")!=team.ToString())
            errors.Add("spawn fallback crossed teams");
        foreach(var p in pair)p.Enabled=true;
        groups++;
    }
    hero.SpawnTeam=1;
    if(hero.FindSpawnPoint().IsValid())errors.Add("spectator marker selected");
    hero.SpawnTeam=2;
    hero.SpawnLane=0;
    hero.StartAtSpawnPoint=false;
    go.Enabled=true;
    bug.WorldPosition=scratchPoint+Vector3.Forward*58+Vector3.Up*5;
    void Tick(int n){for(int i=0;i<n;i++)scene.GameTick(1f/30);}
    Tick(3);
    var hull=bug.GetComponentInChildren<BoxCollider>();
    var at=hull.WorldTransform.PointToWorld(hull.Center);
    var ray=scene.Trace.Ray(at+Vector3.Up*100,at).Run();
    if(!ray.Hit || ray.GameObject.GetComponentInParent<Component.IDamageable>()!=bug)errors.Add("critter collision");
    var strike=new DamageInfo{Damage=1,Attacker=go};
    ((Component.IDamageable)bug).OnDamage(strike);
    ((Component.IDamageable)bug).OnDamage(strike);
    Tick(24);
    var balance=scene.GetSystem<Deadlock.DeadlockSoulLedger>().Balance(go);
    bool down=bug.Health==0 && !bug.GetComponentInChildren<BoxCollider>().IsValid();
    // citadel_player_starting_gold is 600, so the critter's one-soul reward lands the wallet on 601.
    if(!down || balance!=601)errors.Add("single claim");
    bug.Data=new Deadlock.DeadlockCritter.Settings{Health=1,Model=data.Model,Alternate=data.Alternate,Chance=1,Scale=data.Scale,
        Runs=data.Runs,SpeedMin=data.SpeedMin,SpeedMax=data.SpeedMax,Wait=data.Wait,Radius=data.Radius,Swarm=data.Swarm,Respawn=15};
    Tick(435);
    bool respawned=bug.Health==1 && bug.Replaced && bug.GetComponentInChildren<BoxCollider>() is {Active:true} &&
        bug.GetComponentInChildren<ModelRenderer>()?.Model==data.Alternate;
    if(!respawned)errors.Add("critter respawn");
    var run=bug.GetComponentInChildren<SkinnedModelRenderer>()?.Sequence.Name;
    float travel=0;
    for(int i=0;i<36;i++){
        var previous=bug.Offset;
        Tick(1);
        travel+=previous.Distance(bug.Offset);
        if(bug.Offset.WithZ(0).Length>30.1f || previous.Distance(bug.Offset)>8.1f)errors.Add("critter motion");
    }
    if(travel<25 || !data.Runs.Contains(run) || data.Sound?.Tracks?.Length!=6)errors.Add("critter presentation");
    bool armed=true;
    using var hook=scene.AddHook(GameObjectSystem.Stage.StartUpdate,-100,()=>{
        if(!armed)return;
        armed=false;
        ((Component.IDamageable)bug).OnDamage(strike);
    },"Critter test","Timed hit");
    float startHp=hero.Health;
    Tick(2);
    var pack=scene.GetAllComponents<Deadlock.DeadlockChaser>().Where(m=>m.Active).ToArray();
    var cues=new[]{data.Swarm?.Attach?.Tracks?.Length,data.Swarm?.Loop?.Tracks?.Length,data.Swarm?.Release?.Tracks?.Length};
    if(pack.Length!=5 || !cues.SequenceEqual(new int?[]{3,1,6})) errors.Add("chase config");
    var divider=new GameObject(true,"Contact barrier").Components.Create<BoxCollider>();
    divider.Static=true;
    divider.Scale=new Vector3(4,100,120);
    divider.WorldPosition=go.WorldPosition+Vector3.Forward*32+Vector3.Up*40;
    if(pack.Length>0)pack[0].WorldPosition=go.WorldPosition+Vector3.Forward*58;
    Tick(8);
    bool blocked=bug.Attached==0 && pack.Length>0 && pack[0].Active;
    if(!blocked)errors.Add("contact through wall");
    if(pack.Length>0)((Component.IDamageable)pack[0]).OnDamage(strike);
    divider.GameObject.Destroy();
    Tick(72);
    if(hero.Health!=startHp || bug.Attached!=0)errors.Add("early contact");
    Tick(130);
    int attached=bug.Attached;
    float lost=startHp-hero.Health;
    if(attached!=4 || lost<=0 || lost>32)errors.Add("timed contact");
    hero.Simulate(new Deadlock.DeadlockHero.HeroInput{Dash=true},1f/30);
    Tick(3);
    int afterDash=bug.Attached;
    if(afterDash!=2)errors.Add("dash");
    Tick(180);
    if(bug.Attached!=0 || scene.GetAllComponents<Deadlock.DeadlockChaser>().Any() ||
        scene.GetSystem<Deadlock.DeadlockSoulLedger>().Balance(go)!=balance)errors.Add("chase cleanup");
    Tick(70);
    armed=true;
    Tick(3);
    if(!scene.GetAllComponents<Deadlock.DeadlockChaser>().Any())errors.Add("second chase");
    bug.Enabled=false;
    Tick(2);
    bool interrupted=!scene.GetAllComponents<Deadlock.DeadlockChaser>().Any() && bug.Attached==0;
    if(!interrupted)errors.Add("interrupted chase");
    int launched=0,landed=0,marching=0;
    var deployments=new List<object>();
    if(routes.Departures.Count!=24 || routes.TryDeployTrooper(1,1,0) || routes.TryDeployTrooper(2,2,0))
        errors.Add("Invalid departure table or accepted unknown team/lane");
    foreach(var departure in routes.Departures)
    {
        var route=tracks[departure.TrackIndex];
        if(departure.Level!=4 || departure.GroundOnly ||
           !routes.TryDeployTrooper(departure.Team,route.Lane,route.Slot,route.Slot==3) ||
           routes.TryDeployTrooper(departure.Team,route.Lane,route.Slot))
        { errors.Add($"dispatch {departure.Team}/{route.Lane}/{route.Slot}"); continue; }
        var actor=routes.UnitAt(departure);
        // A rider is suspended on its cable, not disabled: the ride state is the launch, not Active.
        if(actor.IsValid() && routes.RiderSuspended(departure) && actor.WorldPosition.Distance(departure.Anchor.WorldPosition)<1) launched++;
    }
    Tick(30);
    foreach(var d in routes.Departures)
    {
        var actor=routes.UnitAt(d);
        if(routes.RiderSuspended(d))continue;
        if(!actor.IsValid() || actor.Active || !actor.GameObject.GetComponentsInChildren<SkinnedModelRenderer>().Any(r=>r.Active) ||
           actor.WorldPosition.Distance(d.Anchor.WorldPosition)<400 ||
           (actor.WorldPosition.y-d.Anchor.WorldPosition.y)*(d.Team==2?1:-1)<200 ||
           routes.Departures.Any(other=>other!=d && routes.UnitAt(other) is { } peer && peer.WorldPosition.Distance(actor.WorldPosition)<45))
            errors.Add($"transit {d.Team}/{d.TrackIndex} {actor?.Active} {actor?.WorldPosition} {d.Anchor.WorldPosition} {Time.Now}");
    }
    var positions=new Dictionary<int,Vector3>();
    for(int frame=0;frame<210;frame++)
    {
        Tick(1);
        foreach(var d in routes.Departures)
            if(routes.UnitAt(d) is { Active:true } unit) positions.TryAdd(d.Team*100+d.TrackIndex,unit.WorldPosition);
    }
    foreach(var d in routes.Departures)
    {
        var actor=routes.UnitAt(d);
        if(actor.IsValid() && actor.Active && actor.LaneIndex==d.TrackIndex && Math.Abs(actor.WorldPosition.y)<9000 &&
           (actor.GetComponent<Deadlock.MountedTrooperMedic>().IsValid()==(tracks[d.TrackIndex].Slot==3)))
        { landed++; }
        else errors.Add($"landing {d.Team}/{d.TrackIndex}");
        deployments.Add(new {d.Team,d.TrackIndex,position=actor?.WorldPosition.ToString(),active=actor?.Active,index=actor?.LaneIndex});
    }
    Tick(60);
    var schedules=new List<string>();
    foreach(var d in routes.Departures)
    {
        var actor=routes.UnitAt(d);
        if(actor.IsValid() && positions.TryGetValue(d.Team*100+d.TrackIndex,out var landedAt) && actor.WorldPosition.Distance(landedAt)>10) marching++;
        if(actor.IsValid())schedules.Add(actor.ActiveSchedule?.GetType().Name??"none");
    }
    var units=routes.Departures.Select(d=>routes.UnitAt(d)).ToArray();
    routes.Enabled=false;
    Tick(2);
    bool released=units.All(u=>!u.IsValid()) && !routes.TryDeployTrooper(2,1,0);
    routes.Enabled=true;
    var firstDeparture=routes.Departures.First();
    bool again=routes.TryDeployTrooper(firstDeparture.Team,tracks[firstDeparture.TrackIndex].Lane,tracks[firstDeparture.TrackIndex].Slot);
    Tick(8);
    var riding=routes.UnitAt(firstDeparture);
    bool cancelled=again && riding.IsValid() && routes.RiderSuspended(firstDeparture);
    routes.Enabled=false;
    Tick(2);
    cancelled &= !riding.IsValid();
    if(launched!=24 || landed!=24 || marching!=24 || !released || !cancelled)errors.Add("Deployment lifecycle");
    return new { Ready = true, Passed = errors.Count == 0, groups, Tracks = tracks.Count, nodes, samples, errors, hp, times, noMelee, onlyMelee, abilities, walks, detours,
        launched,landed,marching,released,cancelled,deployments,schedules,blocked,interrupted,pack=pack.Length,cues,attached,lost,afterDash,overrides=overrides.Length, bugs=bugs.Length, balance, down, respawned, altClips, run, travel, cue=data.Sound?.Tracks?.Length, data.Effect };
}
finally { scene.Destroy(); }
