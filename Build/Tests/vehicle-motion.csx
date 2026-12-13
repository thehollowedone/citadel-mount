// For sbox-cli run_csharp in the Sandbox project. The test owns a short-lived scene only.
var mount = await Sandbox.Mounting.Directory.Mount( "deadlock" );
if ( mount?.IsMounted != true ) return new { Ready = false, Reason = "Mount unavailable" };
var drive = Game.TypeLibrary.GetType<Component>( "FourWheelVehicle" );
var audio = Game.TypeLibrary.GetType<Component>( "VehicleSounds" );
var camera = Game.TypeLibrary.GetType<Component>( "VehicleCamera" );
if ( drive is null ) return new { Ready = false, Reason = "Sandbox vehicle classes unavailable" };
const string control = "vehicles/buggy/buggy.prefab";
var paths = mount.GetAll( Sandbox.Mounting.ResourceType.PrefabFile )
    .Where( l => l.Tags.Contains( "item" ) && l.Path.Contains( "/vehicles/car_" ) )
    .Select( l => l.Path ).OrderBy( p => p ).ToArray();
var results = new System.Collections.Generic.List<object>();
foreach ( var path in paths.Prepend( control ) )
{
    var scene = new Scene();
    try
    {
        using var scope = scene.Push();
        var floor = new GameObject( false, "Test surface" ).Components.Create<BoxCollider>();
        global::INpcDrivable vehicle = null;
        int inputTicks = 0;
        float inputTime = 0;
        bool driving = false;
        float steering = 0;
        floor.OnComponentFixedUpdate = () =>
        {
            if ( !driving ) return;
            inputTime = Time.Now;
            inputTicks++;
            vehicle.SetDriverInput( 1f, 0f, steering );
        };
        floor.Static = true;
        floor.Scale = new Vector3( 6000, 3000, 32 );
        floor.Center = new Vector3( 0, 0, -16 );
        floor.GameObject.Enabled = true;
        var prefab = PrefabFile.Load( path );
        if ( prefab is null ) { results.Add( new { path, Error = "Missing prefab" } ); continue; }
        var car = GameObject.Clone( prefab, new CloneConfig { Transform = new Transform( Vector3.Up * 6, Rotation.Identity ), StartEnabled = false } );
        car.Enabled = true;
        var seat = car.Components.Get<BaseChair>();
        var engine = car.Components.Get( drive.TargetType );
        if ( !seat.IsValid() || !engine.IsValid() ) { results.Add( new { path, Error = "Seat or engine missing" } ); continue; }
        vehicle = (global::INpcDrivable)engine;
        object Read( string property ) => drive.GetProperty( property )?.GetValue( engine );
        var renderer = car.Components.Get<SkinnedModelRenderer>();
        var visual = path == control ? renderer : car.GetComponentsInChildren<ModelRenderer>().FirstOrDefault( r => r is not SkinnedModelRenderer );
        var sounds = audio is null ? null : car.Components.Get( audio.TargetType );
        for ( var tick = 0; tick < 90; tick++ ) scene.GameTick( 1f / 60 );
        var rest = car.WorldPosition;
        var driverObject = new GameObject( true, "Test driver" );
        driverObject.WorldPosition = new Vector3( 0, 90, 8 );
        var driver = driverObject.Components.Create<Sandbox.Npcs.BaseCombatNpc>();
        driver.EnterSeat( seat );
        for ( var tick = 0; tick < 5; tick++ ) scene.GameTick( 1f / 60 );
        var occupied = seat.GetOccupant<Sandbox.Npcs.BaseNpc>() == driver;
        var playerDetected = seat.GetOccupant().IsValid();
        // Compare setting input in the editor's clock with the same input in the scene's fixed tick.
        for ( var tick = 0; tick < 12; tick++ )
        {
            vehicle.SetDriverInput( 1f, 0f, 0f );
            scene.GameTick( 1f / 60 );
        }
        var betweenTicks = new { time = Time.Now, speed = vehicle.ForwardSpeed,
            throttle = Read( "ThrottleDown" ), brake = Read( "WheelsLocked" ) };
        driving = true;
        for ( var tick = 0; tick < 72; tick++ )
        {
            steering = tick > 55 ? 0.3f : 0f;
            scene.GameTick( 1f / 60 );
        }
        driving = false;
        var fixedTicks = new { inputTicks, inputTime, throttle = Read( "ThrottleDown" ),
            brake = Read( "WheelsLocked" ), rpm = Read( "SoundRpm" ), wheels = Read( "WheelAngularVelocity" )?.ToString() };
        var running = Read( "IsEngineOn" );
        var speed = Read( "Speed" );
        var steer = Read( "SteerAngle" );
        var delta = car.WorldPosition - rest;
        driver.ExitSeat();
        for ( var tick = 0; tick < 5; tick++ ) scene.GameTick( 1f / 60 );
        results.Add( new {
            path, title = prefab.GetMetadata( "Title" ), preview = prefab.GetMetadata( "PreviewModel" ),
            body = visual?.Model is { IsError: false }, colliders = car.GetComponents<BoxCollider>().Count(),
            exits = seat.ExitPoints.Count(), seatLinked = object.ReferenceEquals( Read( "Seat" ), seat ),
            chase = camera is not null && car.Components.Get( camera.TargetType ).IsValid(),
            horn = sounds.IsValid() && audio.GetProperty( "HornSound" )?.GetValue( sounds ) is not null,
            rigBones = renderer?.Model?.BoneCount, wheel = renderer?.Model?.Bones.GetBone( "wheel_fl_spin" )?.LocalTransform.Position.ToString(),
            suspension = Read( "HasSuspensionState" ), rest = rest.ToString(), occupied, running,
            baseline = path == control, playerDetected, betweenTicks, fixedTicks, speed, steer, movement = delta.ToString(),
            released = !seat.IsOccupied && Read( "IsEngineOn" ) is false,
            drove = occupied && running is true && delta.x > 12 && System.Math.Abs( delta.z ) < 12
        } );
    }
    catch ( System.Exception error ) { results.Add( new { path, Error = error.ToString() } ); }
    finally { scene.Destroy(); }
}
return new { Ready = true, Host = Networking.IsHost, Count = paths.Length, Results = results };
