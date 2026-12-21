var mount = await Sandbox.Mounting.Directory.Mount( "deadlock" );
if ( mount?.IsMounted != true ) return new { Ready = false };
var scene = new Scene();
try
{
    using var scope = scene.Push();
    var map = new GameObject( true, "Cooldown test" ).Components.Create<Deadlock.DeadlockMap>();
    map.MapName = "dl_hideout";
    map.SpawnHero = "";
    map.LoadMap();
    scene.GameTick( 1f / 60 );
    var control = scene.GetAllComponents<Deadlock.DeadlockHideoutButton>().Single( b => b.ToggleFastCooldowns );
    bool wired = control.Active && control.Practice.Training && control.Distance == 120;
    // Move the authored control above the map so the wall test has a known sole obstruction.
    var origin = new Vector3( 0, 0, 8000 );
    control.WorldPosition = origin + Vector3.Forward * 80;
    var floor = new GameObject( true, "Floor" ).Components.Create<BoxCollider>();
    floor.Static = true;
    floor.Scale = new Vector3( 512, 512, 16 );
    floor.WorldPosition = origin + Vector3.Down * 8;
    var go = new GameObject( false, "Practice hero" );
    go.WorldPosition = origin + Vector3.Up;
    var hero = go.Components.Create<Deadlock.DeadlockHero>();
    hero.StartAtSpawnPoint = false;
    go.Enabled = true;
    scene.GameTick( 1f / 60 );
    if ( hero.Data == null || !hero.Controller.IsValid() ) return new { Ready = false, wired, hero.Hero };
    void Step( bool use = false, bool hit = false ) =>
        hero.Simulate( new Deadlock.DeadlockHero.HeroInput { Use = use, MeleePressed = hit }, 1f / 60 );
    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
    string Hint()
    {
        var target=hero.GetType().GetMethod("PracticeTarget",flags).Invoke(hero,new object[]{true});
        return (string)hero.GetType().GetMethod("PracticeLabel",flags).Invoke(hero,new object[]{target});
    }
    bool CheckRecovery( float rate )
    {
        var type = hero.GetType();
        var timers = new[] { "meleeCooldown", "slideCooldown", "timeSinceWallJump", "combatTime" }
            .Select( name => type.GetField( name, flags ) ).ToArray();
        foreach ( var timer in timers ) timer.SetValue( hero, 1f );
        Step();
        float Change( int i ) => ((float)timers[i].GetValue( hero ) - 1f) * 60;
        return Math.Abs( Change(0) + rate ) < .001f && Math.Abs( Change(1) + rate ) < .001f
            && Math.Abs( Change(2) - rate ) < .001f && Math.Abs( Change(3) + 1 ) < .001f;
    }
    bool normal = !hero.FastCooldowns && CheckRecovery( 1 );
    hero.EyeAngles = new Angles( 0, 180, 0 );
    Step( true );
    bool behind = !hero.FastCooldowns && Hint()==null;
    hero.EyeAngles = new Angles( 0, 0, 0 );
    var wall = new GameObject( true, "Wall" ).Components.Create<BoxCollider>();
    wall.Static = true;
    wall.Scale = new Vector3( 4, 200, 120 );
    wall.WorldPosition = origin + new Vector3( 40, 0, 60 );
    scene.GameTick( 1f / 60 );
    Step( true );
    bool blocked = !hero.FastCooldowns && Hint()==null;
    wall.GameObject.DestroyImmediate();
    bool hints=Hint()=="Enable fast cooldowns";
    Step( true );
    Step( true );
    bool accelerated = hero.FastCooldowns && CheckRecovery( 4 );
    hints &= Hint()=="Restore normal cooldowns";
    for ( int i = 0; i < 32; ++i ) Step();
    Step( true );
    bool restored = !hero.FastCooldowns && CheckRecovery( 1 );
    void Drill() => hero.Simulate( new Deadlock.DeadlockHero.HeroInput { Use = true, DuckHeld = true }, 1f / 60 );
    for ( int i = 0; i < 33; i++ ) Step();
    Drill();
    Drill();
    bool running = control.Practice.LaneTestRunning && !hero.FastCooldowns;
    hints &= Hint()=="Stop lane drill";
    for ( int i = 0; i < 33; i++ ) Step();
    Drill();
    bool stopped = !control.Practice.LaneTestRunning && !hero.FastCooldowns;
    hints &= Hint()=="Start lane drill";
    var gift = scene.GetAllComponents<Deadlock.DeadlockHideoutButton>().First( b => b.Present.IsValid() );
    // Align the gift with the normal shoulder reticle. Keep the actual camera offset.
    var look = Rotation.LookAt( Vector3.Right );
    gift.WorldPosition = origin + Vector3.Right * 65 + look.Right * hero.CameraShoulder -
        (gift.WorldTransform.PointToWorld( gift.Present.Body.Model.Bounds.Center ) - gift.WorldPosition).WithZ( 0 );
    for ( int i = 0; i < 36; i++ ) scene.GameTick( 1f / 60 );
    var target = gift.WorldTransform.PointToWorld( gift.Present.Body.Model.Bounds.Center );
    hero.EyeAngles = Rotation.LookAt( target - hero.WorldPosition - Vector3.Up * hero.CameraHeight - look.Right * hero.CameraShoulder ).Angles();
    var barrier = new GameObject( true, "Gift obstruction" ).Components.Create<BoxCollider>();
    barrier.Static = true;
    barrier.Scale = new Vector3( 120, 4, 150 );
    barrier.WorldPosition = origin + Vector3.Right * 35 + Vector3.Up * 65;
    scene.GameTick( 1f / 60 );
    Step( true );
    bool protectedGift = gift.Present.DamageTaken == 0;
    barrier.GameObject.DestroyImmediate();
    hints &= Hint()=="Open present";
    Step( true );
    for ( int i = 0; i < 40; i++ ) scene.GameTick( 1f / 60 );
    bool opened = gift.Present.DamageTaken == gift.Present.Capacity && !gift.Present.Hull.Enabled;
    int souls = scene.GetSystem<Deadlock.DeadlockSoulLedger>().Balance( go );
    hero.EyeAngles = new Angles( 0, 0, 0 );
    for ( int i = 0; i < 65; ++i ) Step();
    Step( hit: true );
    Step();
    bool punched = hero.FastCooldowns;
    map.Enabled = false;
    bool reset = !hero.FastCooldowns;
    return new { Ready = true, Passed = hints && souls == 1 && running && stopped && protectedGift && opened && wired && normal && behind && blocked && accelerated && restored && punched && reset, hints,
        running, stopped, protectedGift, opened, souls, hero.CameraShoulder,
        wired, normal, behind, blocked, accelerated, restored, punched, reset };
}
finally { scene.Destroy(); }
