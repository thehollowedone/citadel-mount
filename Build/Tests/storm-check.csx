var mount = await Sandbox.Mounting.Directory.Mount( "deadlock" );
if ( mount?.IsMounted != true ) return new { Ready = false, Error = "Mount unavailable" };
var scene = new Scene();
try
{
    using var scope = scene.Push();
    var eye = new GameObject( true, "Storm observer" );
    eye.Components.Create<CameraComponent>();
    eye.Components.Create<AudioListener>();
    var map = new GameObject( true, "Storm check" ).Components.Create<Deadlock.DeadlockMap>();
    map.MapName = "dl_midtown";
    map.SpawnHero = "";
    map.LoadMap();
    var storms = scene.GetAllComponents<Deadlock.DeadlockStorm>().ToArray();
    var lighting = scene.GetAllComponents<Deadlock.DeadlockMapLighting>().SingleOrDefault();
    if ( storms.Length != 2 || !lighting.IsValid() ) return new { Ready = false, storms = storms.Length };
    eye.WorldPosition = storms[0].WorldPosition;
    for ( int i = 0; i < 4; i++ ) scene.GameTick( 1f / 60 );
    var results = new List<object>();
    bool passed = lighting.LightDimmers.Count( d => d.HoldLast ) == 2;
    foreach ( var storm in storms )
    {
        string name = storm.GameObject.GetComponent<Deadlock.DeadlockEntity>().TargetName;
        var dimmer = lighting.LightDimmers.SingleOrDefault( d => d.HoldLast && d.LightObject.IsValid() &&
            d.LightObject.GetComponent<Deadlock.DeadlockEntity>()?.TargetName == name.Replace( "_train", "_light_01" ) );
        if ( storm.Track.Count != 3 || !storm.Glow.IsValid() || !storm.CaptureCloud.IsValid() || dimmer == null )
            return new { Ready = false, name, nodes = storm.Track.Count, glow = storm.Glow.IsValid(),
                capture = storm.CaptureCloud.IsValid(), light = dimmer != null };

        var initial = storm.LocalPosition;
        bool start = MathF.Abs( storm.Track[0].Position.z - 19560 ) < .1f &&
            MathF.Abs( storm.Track[1].Position.z - 10338 ) < .1f &&
            MathF.Abs( storm.Track[2].Position.z - 8802 ) < .1f &&
            initial.Distance( storm.Track[0].Position ) < 100 && storm.CaptureCloud.Enabled;
        var glow = storm.Glow;
        bool fx = glow.IsPlaying && glow.GameObject.Parent == storm.GameObject &&
            glow.ControlPoints.Count > 0 && glow.ControlPoints[0].IsValid() && glow.ControlPoints[0].Parent == storm.GameObject;
        var before = glow.WorldPosition;
        bool fade = dimmer.Sample( 0 ) == 0 && MathF.Abs( dimmer.Sample( 5 ) - .5f ) < .001f &&
            dimmer.Sample( 10 ) == 1 && dimmer.Sample( 61 ) == 1;

        // Advance this mover only. Avoid simulating thousands of full Midtown frames.
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var method = storm.GetType().GetMethod( "Advance", flags );
        void Step( float seconds ) => method.Invoke( storm, new object[] { seconds } );
        Step( 4 );
        var travel = initial.z - storm.LocalPosition.z;
        bool follow = MathF.Abs( travel - 1600 ) < .1f && MathF.Abs( before.z - glow.WorldPosition.z - travel ) < .1f &&
            storm.CaptureCloud.Enabled;
        Step( 2 );
        bool hide = storm.CaptureDelay == 5 && !storm.CaptureCloud.Enabled;
        Step( 60 );
        var terminal = storm.LocalPosition;
        Step( 60 );
        bool endpoint = terminal.Distance( storm.Track[^1].Position ) < .1f && terminal.Distance( storm.LocalPosition ) < .1f;
        passed &= start && fx && fade && follow && hide && endpoint;
        results.Add( new { name, start, fx, fade, follow, hide, endpoint, travel, initial = initial.z, end = terminal.z } );
    }
    return new { Ready = true, Passed = passed, results };
}
finally { scene.Destroy(); }
