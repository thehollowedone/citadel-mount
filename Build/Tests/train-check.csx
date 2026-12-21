var mount = await Sandbox.Mounting.Directory.Mount( "deadlock" );
if ( mount?.IsMounted != true ) return new { Ready = false, Error = "Mount unavailable" };
var scene = new Scene();
try
{
    using var scope = scene.Push();
    var root = new GameObject( true, "Train check" );
    var map = root.Components.Create<Deadlock.DeadlockMap>();
    map.MapName = "dl_hideout";
    map.SpawnHero = "";
    map.LoadMap();
    var train = scene.GetAllComponents<Deadlock.DeadlockTrain>().SingleOrDefault();
    if ( !train.IsValid() || !train.Engine.IsValid() ) return new { Ready = false, Error = "Missing train" };
    var observer = new GameObject( true, "Observer" );
    observer.WorldPosition = train.Engine.WorldPosition + Vector3.Up * 70;
    observer.Components.Create<CameraComponent>();
    observer.Components.Create<AudioListener>();
    void Tick( int n ) { for ( int i = 0; i < n; i++ ) scene.GameTick( 1f / 60 ); }
    Tick( 5 );
    var initial = train.Engine.WorldPosition;
    var moving = train.Moving;
    var lightOffset = train.Headlight?.LocalPosition;
    var ready = train.Cars.Count == 4 && train.Track.Count == 10 && train.Length > 1000;
    var trigger = train.Crossing is { IsTrigger: true, Static: false };
    if ( !ready || !trigger ) return new { Ready = false, train.Length, cars = train.Cars.Count, nodes = train.Track.Count, trigger };
    // The speed profile the engine mover names in scripts/mover.vdata_c: entry func_mover_linear, whose start curve
    // is the identity and whose stop curve is its complement. The shipped curves are linear, so this is not a
    // visible ease - the ramps move within 7.6e-6 of the plain interpolation - but a mover that fell back to no
    // profile, or a curve read from the wrong entry, changes these two numbers.
    var startEntry = train.StartCurve?.Entry;
    var stopEntry = train.StopCurve?.Entry;
    var startAt = train.StartCurve?.Evaluate( .25f ) ?? -1f;
    var stopAt = train.StopCurve?.Evaluate( .25f ) ?? -1f;
    var curves = startEntry == "func_mover_linear" && stopEntry == "func_mover_linear" &&
        MathF.Abs( startAt - .25f ) < .001f && MathF.Abs( stopAt - .75f ) < .001f;
    var beamAtStart = train.Beam?.IsPlaying;
    if ( train.Beam.IsValid() ) train.Beam.PlayInEditor = true;
    for ( int i = 0; i < 35; ++i ) train.Step( 1f / 30 );
    Tick( 4 );
    var headlight = train.Headlight?.Enabled == true && train.Headlight.GameObject.Parent == train.Engine
        && train.Headlight.LocalPosition == lightOffset && train.Beam?.IsPlaying == true;
    var startMoved = train.Engine.WorldPosition.Distance( initial );
    var obstacle = new GameObject( false, "Test player contact" );
    obstacle.Tags.Add( "player" );
    obstacle.WorldPosition = train.Crossing.WorldPosition;
    var hull = obstacle.Components.Create<BoxCollider>();
    hull.Scale = new Vector3( 18, 18, 36 );
    var body = obstacle.Components.Create<Rigidbody>();
    body.Gravity = false;
    obstacle.Enabled = true;
    Tick( 5 );
    var touched = train.Blocked;
    for ( int i = 0; i < 40; ++i ) train.Step( 1f / 30 );
    Tick( 3 );
    var stopped = train.Blocked && !train.Moving;
    obstacle.DestroyImmediate();
    Tick( 6 );
    var delayed = !train.Blocked && !train.Moving;
    for ( int i = 0; i < 75; ++i ) train.Step( 1f / 30 );
    Tick( 3 );
    var restarted = train.Moving && !train.Blocked;

    var limits = new List<float> { train.InitialSpeed };
    var flags = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    object Field(object obj,string key) => obj?.GetType().GetField(key,flags)?.GetValue(obj);
    var lighting = scene.GetAllComponents<Deadlock.DeadlockMapLighting>().Single();
    var driver = lighting.MovingBarnLights.Single(x => x.Source == train.Headlight);
    IEnumerable<SceneModel> BeamModels() => ((System.Collections.IEnumerable)Field(Field(train.Beam,"renderer"),"renderers")).Cast<object>()
        .Where(r => r.GetType().Name == "RenderSceneModels")
        .SelectMany(r => ((System.Collections.IEnumerable)Field(r,"_instances")).Cast<List<SceneModel>>()).SelectMany(pool=>pool);
    var aimChecks = 0;
    var firstDirection = train.Engine.WorldRotation.Forward;
    float minAim = 1, maxLightError = 0, turn = 1;
    float minGap = float.MaxValue, maxGap = 0, maxStep = 0;
    int loops = 0;
    for ( int tick = 0; tick < 1200; ++tick )
    {
        if ( tick % 60 == 0 )
        {
            Tick( 2 );
            var forward = train.Engine.WorldRotation.Forward;
            turn = MathF.Min(turn,forward.Dot(firstDirection));
            // The mounted beam spans 0..128 along model +Y in both render passes.
            foreach ( var model in BeamModels() )
            {
                minAim = MathF.Min(minAim,forward.Dot(model.Transform.Rotation.Left));
                aimChecks++;
            }
            var face = ((List<Deadlock.DeadlockBarnLight>)Field(lighting,"_lightRows"))[driver.Face];
            var center = train.Headlight.WorldPosition + forward * 60;
            var p = lighting.WorldTransform.PointToLocal(center);
            float Row(Vector4 r) => r.x*p.x+r.y*p.y+r.z*p.z+r.w;
            float depth = Row(face.Frustum3);
            if ( depth < 60 || depth > 84 || Math.Abs(Row(face.Frustum0)) > depth * .2f ||
                Math.Abs(Row(face.Frustum1)) > depth * .5f || Math.Abs(Row(face.Illumination0)) > 1 ||
                Math.Abs(Row(face.Illumination1)) > 1 || Math.Abs(Row(face.Illumination2)) > 1 )
                maxLightError = float.MaxValue;
            maxLightError = MathF.Max(maxLightError, Math.Abs(depth - (60 + 1f/.046066f)));
        }
        var previous = train.Engine.WorldPosition;
        var distance = train.Distance;
        train.Step( 1f / 30 );
        if ( train.Distance < distance ) loops++;
        if ( !limits.Contains( train.SpeedLimit ) ) limits.Add( train.SpeedLimit );
        maxStep = MathF.Max( maxStep, train.Engine.WorldPosition.Distance( previous ) );
        for ( int i = 1; i < train.Cars.Count; i++ )
        {
            var gap = train.Cars[i].WorldPosition.Distance( train.Cars[i - 1].WorldPosition );
            minGap = MathF.Min( minGap, gap );
            maxGap = MathF.Max( maxGap, gap );
        }
    }
    var length = train.Length;
    var beamRenderer = Field(train.Beam,"renderer");
    var passes = ((System.Collections.IEnumerable)Field(beamRenderer,"renderers"))?.Cast<object>()
        .Where(r => r.GetType().Name == "RenderSceneModels")
        .SelectMany(r => ((System.Collections.IEnumerable)Field(r, "_instances")).Cast<List<Sandbox.SceneModel>>()).SelectMany(pool=>pool)
        .Select(m => new {m.Flags.ExcludeGameLayer,m.RenderingEnabled, color=m.ColorTint.ToString()}).ToArray();
    bool bothPasses = passes?.Length == 2 && passes.Count(p => p.ExcludeGameLayer) == 1;
    var linked = train.Cars.All( x => x.GetComponentInChildren<ModelRenderer>().IsValid() );
    var kinematic = train.Cars.All( x => !x.GetComponentsInChildren<Collider>().Any( c => c.Static ) );
    var actor = new GameObject(false,"Controller crossing");
    var rider = actor.Components.Create<Deadlock.DeadlockHero>();
    rider.StartAtSpawnPoint = false;
    actor.WorldPosition = train.Crossing.WorldPosition + Vector3.Up*120;
    actor.Enabled = true;
    Tick(3);
    actor.WorldPosition = train.Crossing.WorldTransform.PointToWorld(train.Crossing.Model.PhysicsBounds.Center) - Vector3.Up*32;
    train.Step(1f/30);
    bool heroBlocked = train.Blocked;
    actor.WorldPosition += Vector3.Up*500;
    train.Step(1f/30);
    bool heroClear = !train.Blocked;
    actor.DestroyImmediate();
    root.DestroyImmediate();
    Tick( 2 );
    var removed = !scene.GetAllComponents<Deadlock.DeadlockTrain>().Any();
    var passed = moving && startMoved > 10 && headlight && !beamAtStart.GetValueOrDefault() && touched && stopped && delayed && restarted
        && loops > 0 && maxStep < 5.1f && minGap > 25 && maxGap < 55 && limits.OrderBy( x => x ).SequenceEqual( new float[] { 70, 100, 120, 150 } )
        && linked && kinematic && removed && bothPasses && curves && aimChecks == 40 && minAim > .98f && turn < -.5f && maxLightError < 3f;
    return new { Ready = true, Passed = passed && heroBlocked && heroClear, heroBlocked, heroClear, passes, curves,
        startEntry, stopEntry, startAt, stopAt, length, moving, startMoved, trigger, touched, stopped, delayed, restarted,
        beamAtStart, headlight, loops, maxStep, minGap, maxGap, limits, linked, kinematic, removed, aimChecks, minAim, turn, maxLightError };
}
finally { scene.Destroy(); }
