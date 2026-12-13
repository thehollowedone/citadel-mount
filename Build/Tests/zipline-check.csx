var mount = await Sandbox.Mounting.Directory.Mount( "deadlock" );
if ( mount?.IsMounted != true ) return new { Ready = false };
var errors = new List<string>();
var routes = new List<object>();
var straight = new Deadlock.DeadlockZiplines.Track();
foreach ( var x in new[] { -600, 0, 600 } )
{
    var p = new Vector3( x, 0, 180 );
    straight.Nodes.Add( new Deadlock.DeadlockZiplines.Node
    {
        Point = p, In = p - Vector3.Forward * 200, Out = p + Vector3.Forward * 200, AllowLatch = true
    } );
}
if ( !straight.Prepare() || Math.Abs( straight.Length - 1200 ) > 0.1f ||
    straight.Sample( 300 ).Distance( new Vector3( -300, 0, 180 ) ) > 0.1f ||
    straight.Sample( 900 ).Distance( new Vector3( 300, 0, 180 ) ) > 0.1f )
    errors.Add( "Cable distance or direction incorrect" );
straight.Nodes[1].AllowLatch = false;
if ( straight.Prepare() ) errors.Add( "Skipped disabled middle node" );
straight.Nodes[1].AllowLatch = true;
straight.Nodes[1].Out = new Vector3( float.NaN, 0, 0 );
if ( straight.Prepare() ) errors.Add( "Accepted nonfinite tangent" );
if ( straight.Length != 0 || straight.Sample( 100 ) != Vector3.Zero ) errors.Add( "Failed preparation retained a rideable span" );
straight.Nodes[1].Out = straight.Nodes[1].Point + Vector3.Forward * 200;
straight.Nodes[0].Team = straight.Nodes[1].Team = 2;
straight.Nodes[2].Team = 3;
straight.Nodes[1].FromBase = 1.5f;
straight.Nodes[1].ToBase = .5f;
if ( !straight.Prepare() || Math.Abs(straight.SpeedScale(300,1,2)-1.75f)>.001f ||
    Math.Abs(straight.SpeedScale(600,-1,2)-1.5f)>.001f || straight.SpeedScale(600,1,3)!=1 )
    errors.Add( "Incorrect directional speed or opposing base bonus" );

var scratch = new Scene();
try
{
    using var scope = scratch.Push();
    var cable = new GameObject( true, "Cable" ).Components.Create<Deadlock.DeadlockZiplines>();
    cable.Tracks.Add( straight );
    var pawn = GameObject.Clone( PrefabFile.Load( "prefabs/engine/player.prefab" ),
        new CloneConfig { StartEnabled = false, Transform = new Transform( Vector3.Up * 4 ) } );
    var pc = pawn.GetComponent<PlayerController>( true );
    foreach ( var c in pawn.GetComponentsInChildren<Component>( true ) )
        if ( c is not PlayerController and not Rigidbody and not Collider and not SkinnedModelRenderer and not Sandbox.Movement.MoveModeWalk ) c.Enabled = false;
    pawn.Enabled = true;
    for ( int i = 0; i < 4; ++i ) scratch.GameTick( 1f/60 );
    pc.UseInputControls = true;
    pc.EyeAngles = new Angles( -45, 0, 0 );
    var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    typeof(PlayerController).GetMethod( "UpdateEyeTransform", flags ).Invoke( pc, null );
    bool Catch() => (bool)cable.GetType().GetMethod( "TryCatch", flags ).Invoke( cable, new object[] { pc } );
    var wall = new GameObject( true, "Wall" ).Components.Create<BoxCollider>();
    wall.Static = true;
    wall.Center = new Vector3( 50, 0, 110 );
    wall.Scale = new Vector3( 10, 200, 300 );
    if ( Catch() ) errors.Add( "Latched through a wall" );
    wall.GameObject.DestroyImmediate();
    if ( !Catch() || !cable.Riding ) errors.Add( "Clear latch missed" );
    pc.Body.Velocity = new Vector3( 1000, 0, -900 );
    cable.Enabled = false;
    if ( cable.Riding || pc.Body.Velocity.Length > 380 || !pc.Body.MotionEnabled || !pc.UseInputControls )
        errors.Add( "Unsafe release or changed player control" );
}
finally { scratch.Destroy(); }

foreach ( var level in new[] { "dl_hideout", "dl_midtown" } )
{
    var scene = new Scene();
    try
    {
        using var scope = scene.Push();
        var map = new GameObject( true, "Map" ).Components.Create<Deadlock.DeadlockMap>();
        map.SpawnHero = "";
        map.MapName = level;
        map.LoadMap();
        for ( int i = 0; i < 4; ++i ) scene.GameTick( 1f/60 );
        var tracks = scene.GetAllComponents<Deadlock.DeadlockZiplines>().SelectMany( z => z.Tracks ).OrderBy( t => t.Lane ).ToArray();
        if ( level == "dl_hideout" && tracks.Length != 0 ) errors.Add( "Empty Hideout paths turned into cables" );
        if ( level == "dl_midtown" && (!tracks.Select( x => x.Lane ).SequenceEqual( new[] { 1, 4, 6 } ) ||
            !tracks.Select( x => x.Nodes.Count ).SequenceEqual( new[] { 46, 37, 46 } )) ) errors.Add( "Incorrect Midtown grouping" );
        foreach ( var t in tracks )
        {
            routes.Add( new { level, t.Lane, t.Nodes.Count, t.Length } );
            if ( t.Length is not (> 23000 and < 40000) || t.Sample( 0 ) != t.Nodes[0].Point ||
                t.Sample( t.Length ) != t.Nodes[^1].Point ) errors.Add( "Invalid cable geometry" );
        }
        if ( level == "dl_midtown" )
        {
            var rails = scene.GetAllComponents<Deadlock.DeadlockZiplines>().Single();
            var match = scene.GetAllComponents<Deadlock.DeadlockLaneRoutes>().Single();
            var amber = new GameObject(false,"Amber rider");
            amber.WorldPosition = Vector3.Up * 16000;
            amber.Components.Create<Deadlock.DeadlockHero>().StartAtSpawnPoint = false;
            amber.Enabled = true;
            var blue = tracks.Single(t=>t.Lane==4);
            if ( blue.Nodes[2].FromBase!=1.5f || blue.Nodes[1].ToBase!=.5f ||
                blue.Nodes[18].Secondary!="boss_rebel_t1_blue" || blue.Nodes[18].Tertiary!="boss_combine_t1_blue" )
                errors.Add("Blue node metadata");
            if ( !match.StartMatch() ) errors.Add("Cannot start lane control");
            else
            {
                if ( rails.Yellow!=new Vector2(19,25) || rails.Blue!=new Vector2(14,22) || rails.Purple!=new Vector2(18,24) )
                    errors.Add("Incorrect initial control");
                foreach ( var t in tracks )
                {
                    int start = t.Lane==1 ? 3 : 2;
                    if ( !rails.CanRide(t,start,0) || rails.CanRide(t,5-start,0) ||
                        rails.CanRide(t,start,t.Length) || !rails.CanRide(t,5-start,t.Length) )
                        errors.Add("Incorrect base direction "+t.Lane);
                }
                var targets = scene.GetAllComponents<Deadlock.DeadlockPracticeTarget>().ToArray();
                void Hit( string kind, int lane, int index=0 )
                {
                    var target=targets.Where(t=>{
                        var e=t.GetComponent<Deadlock.DeadlockEntity>();
                        return e.Classname==kind && e.Get("teamnumber")=="3" && e.Get("LaneNum")==lane.ToString();
                    }).ElementAt(index);
                    ((Component.IDamageable)target).OnDamage(new DamageInfo{Attacker=amber,Damage=1000000,Position=target.WorldPosition});
                }
                Hit("npc_boss_tier2",1);
                if ( rails.Yellow!=new Vector2(19,25) ) errors.Add("Protected walker moved cable");
                Hit("info_super_trooper_spawn",1);
                if ( rails.Yellow!=new Vector2(13,14) || rails.Blue!=new Vector2(14,22) ) errors.Add("Guardian boundary");
                Hit("npc_boss_tier2",1);
                Hit("npc_barrack_boss",1);
                if ( rails.Yellow!=new Vector2(8,9) ) errors.Add("First watcher released gate");
                Hit("npc_barrack_boss",1,1);
                if ( rails.Yellow!=new Vector2(7,8) || rails.CanRide(tracks[0],2,0) ) errors.Add("Protected backline");
                Hit("info_super_trooper_spawn",4);
                Hit("npc_boss_tier2",4);
                if ( rails.Blue!=new Vector2(29,30) ) errors.Add("Blue boundary without watcher anchor");
                match.EndMatch();
                if ( rails.Yellow!=Vector2.Zero || rails.Blue!=Vector2.Zero || rails.Purple!=Vector2.Zero ||
                    !rails.CanRide(blue,2,blue.Length) ) errors.Add("Practice cable restoration");
            }
        }
    }
    finally { scene.Destroy(); }
}
return new { Ready = true, Passed = errors.Count == 0, errors, routes };
