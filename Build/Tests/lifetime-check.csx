var mount = await Sandbox.Mounting.Directory.Mount( "deadlock" );
if ( mount?.IsMounted != true ) return new { Ready = false, Error = "Mount unavailable" };
var scene = new Scene();
try
{
    using var scope = scene.Push();
    var eye = new GameObject( true, "Lifetime check" );
    var camera = eye.Components.Create<CameraComponent>();
    eye.WorldPosition = new Vector3( 11318, -5396, -286 );
    eye.WorldRotation = Rotation.LookAt( new Vector3( 11250, -5318, -310 ) - eye.WorldPosition );
    var root = new GameObject( true, "Disposable map" );
    var map = root.Components.Create<Deadlock.DeadlockMap>( false );
    map.SpawnHero = "";
    map.MapName = "dl_hideout";
    using var image = new Sandbox.Bitmap( 320, 180 );
    void Tick()
    {
        for ( int i = 0; i < 4; ++i ) scene.GameTick( 1f / 60 );
        camera.RenderToBitmap( image, false );
    }
    int Visible() => scene.SceneWorld.SceneObjects.Count( x => x.IsValid() && x.RenderingEnabled );
    var fields = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    object Field( object obj, string name ) => obj.GetType().GetField( name, fields ).GetValue( obj );
    var slots = new[] { "_volumes", "_probes", "_lights", "_grid" };
    Tick();
    int baseline = Visible(), objects = scene.GetAllObjects( true ).Count();
    var baselineIds = new HashSet<Guid>( scene.GetAllObjects( true ).Select( x => x.Id ) );
    var cycles = new List<object>();
    bool passed = true;
    for ( int pass = 0; pass < 3; ++pass )
    {
        map.Enabled = true;
        map.LoadMap();
        Tick();
        var lighting = scene.GetAllComponents<Deadlock.DeadlockMapLighting>().Single();
        var effects = scene.GetAllComponents<Deadlock.DeadlockParticleEffect>().ToArray();
        var audio = scene.GetAllComponents<Deadlock.DeadlockMapAudio>().Single();
        var voices = (Dictionary<Deadlock.DeadlockMapAudioSource, SoundHandle>)Field( audio, "_playing" );
        var playing = voices.Values.ToArray();
        var buffers = slots.Count( key => Field( lighting, key ) != null );
        int live = effects.Count( x => x.IsPlaying ), visible = Visible();
        // Disable first so OnUpdate cannot immediately load the map again.
        map.Enabled = false;
        Tick();
        int left = scene.GetAllObjects( true ).Count() - objects;
        int extraVisible = Visible() - baseline;
        int pooledLights = scene.SceneWorld.SceneObjects.OfType<SceneLight>().Count( x => x.IsValid() && !x.RenderingEnabled );
        int retained = effects.Count( x => x.IsValid() || Field( x, "sceneObject" ) != null || Field( x, "renderer" ) != null );
        int buffersLeft = slots.Count( key => Field( lighting, key ) != null );
        // Stop is queued to the mixer. Allow it to drain before judging a handle.
        int PlayingLeft() => playing.Count( h => h.IsPlaying && !h.IsStopped );
        for ( int attempt = 0; attempt < 20 && PlayingLeft() > 0; ++attempt )
            await System.Threading.Tasks.Task.Delay( 100 );
        int playingLeft = PlayingLeft();
        var clean = visible > baseline && buffers > 0 && live > 0 && left == 0 && extraVisible == 0
            && retained == 0 && buffersLeft == 0 && voices.Count == 0 && playingLeft == 0;
        passed &= clean;
        // A leaked object is named, so the next failure says what survived instead of only how many.
        var leftovers = scene.GetAllObjects( true ).Where( x => x.IsValid() && !baselineIds.Contains( x.Id ) )
            .Select( x => $"{x.Name}@{x.WorldPosition}" ).ToArray();
        cycles.Add( new { pass, clean, live, visible, buffers, sounds = playing.Length, left, extraVisible,
            retained, buffersLeft, playingLeft, pooledLights, leftovers, models = ResourceLibrary.GetAll<Model>().Count(),
            materials = ResourceLibrary.GetAll<Material>().Count(), textures = ResourceLibrary.GetAll<Texture>().Count() } );
    }
    return new { Ready = true, Passed = passed, baseline, objects, cycles };
}
finally { scene.Destroy(); }
