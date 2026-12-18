namespace Deadlock;

/// <summary>
/// The mounted car has a single rigid mesh. Sandbox reads its suspension points from a separate
/// skeleton, rebuilt locally on each spawn so no transient model is saved in a prefab or dupe.
/// </summary>
[Hide]
public sealed class MountedVehicleRig : Component
{
	[Property] public ModelRenderer Body { get; set; }
	[Property] public int CarNumber { get; set; }
	[Property] public float HalfWheelbase { get; set; }
	[Property] public float HalfTrack { get; set; }

	// Resolve the game's components only where available. The standalone editor has BaseChair
	// and physics, but does not load the Sandbox game's drivetrain or camera assembly.
	public void AttachControls( BaseChair seat )
	{
		var drive = Game.TypeLibrary.GetType<Component>( "FourWheelVehicle" );
		if ( drive?.GetProperty( "Seat" ) is not { } driver || !seat.IsValid() )
			return;

		var car = Components.Get( drive.TargetType ) ?? Components.Create( drive );
		driver.SetValue( car, seat );
		AttachAudio( car );
		var camera = Game.TypeLibrary.GetType<Component>( "VehicleCamera" );
		if ( camera is null || Components.Get( camera.TargetType ).IsValid() )
			return;

		var chase = Components.Create( camera );
		camera.GetProperty( "Height" )?.SetValue( chase, 110f );
		camera.GetProperty( "LookHeight" )?.SetValue( chase, 50f );
		camera.GetProperty( "Distance" )?.SetValue( chase, 265f );
	}

	private void AttachAudio( Component car )
	{
		const string stock = "vehicles/buggy/buggy.prefab";
		var audio = Game.TypeLibrary.GetType<Component>( "VehicleSounds" );
		if ( audio?.GetProperty( "Vehicle" ) is not { } vehicle || Components.Get( audio.TargetType ).IsValid() )
			return;
		if ( !FileSystem.Mounted.FileExists( stock ) && !FileSystem.Mounted.FileExists( stock + "_c" ) )
			return;

		// Reference the installed game's sound events. No audio or vehicle assets ship in the mount.
		var source = GameObject.GetPrefab( stock )?.Components.Get( audio.TargetType );
		if ( !source.IsValid() )
			return;

		var sounds = Components.Create( audio, false );
		vehicle.SetValue( sounds, car );
		foreach ( var name in new[] { "States", "CrashSounds", "SkidSound", "SuspensionSound", "HornSound" } )
		{
			var property = audio.GetProperty( name );
			if ( property?.GetValue( source ) is { } value )
				property.SetValue( sounds, value );
		}
		sounds.Enabled = true;
	}

	protected override void OnEnabled()
	{
		if ( !Body.IsValid() || CarNumber is < 1 or > 5 )
			return;

		Body.Model = Model.Load( DeadlockMounts.Path( $"models/props_vehicles/car_{CarNumber:00}.vmdl" ) );
		var renderer = Components.Get<SkinnedModelRenderer>();
		if ( !renderer.IsValid() )
		{
			renderer = Components.Create<SkinnedModelRenderer>();
			renderer.Flags |= ComponentFlags.NotSaved | ComponentFlags.NotNetworked | ComponentFlags.NotCloned;
			renderer.UseAnimGraph = false;
			renderer.CreateBoneObjects = true;
			renderer.Model = BuildRig();
		}

		// An editor-cached prefab may have been built before the game assembly was loaded.
		if ( Networking.IsHost )
			AttachControls( Components.Get<BaseChair>() );
	}

	private Model BuildRig()
	{
		var builder = Model.Builder.WithName( $"deadlock_car_{CarNumber:00}_axles" );
		builder.AddBone( "root", Vector3.Zero, Rotation.Identity, null );
		void Wheel( string name, float x, float y, float z )
		{
			builder.AddBone( name, new Vector3( x, y, z ), Rotation.Identity, "root" );
			builder.AddBone( name + "_spin", Vector3.Zero, Rotation.Identity, name );
		}

		// The default 18/22 inch wheels settle about two inches below their mounts.
		Wheel( "wheel_fl", HalfWheelbase, HalfTrack, 20 );
		Wheel( "wheel_fr", HalfWheelbase, -HalfTrack, 20 );
		Wheel( "wheel_rl", -HalfWheelbase, HalfTrack, 24 );
		Wheel( "wheel_rr", -HalfWheelbase, -HalfTrack, 24 );
		builder.WithViewBounds( new BBox( new Vector3( -100, -45, 0 ), new Vector3( 100, 45, 80 ) ) );
		return builder.Create();
	}
}
