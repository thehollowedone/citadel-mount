// Genuine Sandbox NPC task in disposable scenes with identical controls, floor, start and target.
var mount = await Sandbox.Mounting.Directory.Mount( "deadlock" );
if ( mount?.IsMounted != true ) return new { Ready = false, Reason = "Mount unavailable" };
const string baseline = "vehicles/buggy/buggy.prefab";
var paths = mount.GetAll( Sandbox.Mounting.ResourceType.PrefabFile )
    .Where( l => l.Tags.Contains( "item" ) && l.Path.Contains( "/vehicles/car_" ) )
    .Select( l => l.Path ).OrderBy( p => p ).Prepend( baseline ).ToArray();
var results = new System.Collections.Generic.List<object>();
foreach ( var path in paths )
{
    var scene = new Scene();
    try
    {
        using var scope = scene.Push();
        var floor = new GameObject( true, "Test surface" ).Components.Create<BoxCollider>();
        floor.Static = true;
        floor.Scale = new Vector3( 6000, 3000, 32 );
        floor.Center = new Vector3( 0, 0, -16 );
        var prefab = PrefabFile.Load( path );
        if ( prefab is null ) { results.Add( new { path, Error = "Missing prefab" } ); continue; }
        var car = GameObject.Clone( prefab, new CloneConfig { Transform = new Transform( Vector3.Up * 6, Rotation.Identity ), StartEnabled = true } );
        var vehicle = car.GetComponent<global::INpcDrivable>();
        var seat = vehicle.DriverSeat;
        for ( var tick = 0; tick < 90; tick++ ) scene.GameTick( 1f / 60 );
        var start = car.WorldPosition;
        var driverObject = new GameObject( true, "Test driver" );
        driverObject.WorldPosition = new Vector3( 0, 90, 8 );
        var driver = driverObject.Components.Create<global::Sandbox.Npcs.Driver.DriverNpc>();
        driver.Roams = false;
        driver.AvoidsObstacles = false;
        var entered = driver.GetIn( vehicle );
        for ( var tick = 0; tick < 6; tick++ ) scene.GameTick( 1f / 60 );
        var destination = start + new Vector3( 1450, 450, 0 );
        driver.DriveTo( destination, 400f );
        float peakSpeed = 0;
        for ( var tick = 0; tick < 144; tick++ )
        {
            scene.GameTick( 1f / 60 );
            peakSpeed = System.Math.Max( peakSpeed, vehicle.ForwardSpeed );
        }
        var seated = driver.IsSeated && driver.Vehicle == vehicle && seat.GetOccupant<global::Sandbox.Npcs.BaseNpc>() == driver;
        var delta = car.WorldPosition - start;
        var movedCloser = destination.Distance( start ) - destination.Distance( car.WorldPosition );
        driver.ExitSeat();
        for ( var tick = 0; tick < 6; tick++ ) scene.GameTick( 1f / 60 );
        results.Add( new { path, control = path == baseline, entered, seated, peakSpeed, movedCloser,
            delta = delta.ToString(), released = !seat.IsOccupied,
            drove = seated && peakSpeed > 10 && movedCloser > 20 && delta.x > 12 && System.Math.Abs( delta.z ) < 12 } );
    }
    catch ( System.Exception ex ) { results.Add( new { path, Error = ex.ToString() } ); }
    finally { scene.Destroy(); }
}
return new { Ready = true, Host = Networking.IsHost, Results = results };
