namespace Deadlock;

/// <summary>
/// The mounted vehicle has a single rigid mesh. Sandbox reads its suspension points from a separate
/// skeleton, rebuilt locally on each spawn so no transient model is saved in a prefab or dupe.
/// </summary>
[Hide]
public sealed class MountedVehicleRig : Component
{
	[Property] public ModelRenderer Body { get; set; }
	[Property] public string BodyPath { get; set; }
	[Property] public float HalfWheelbase { get; set; }
	[Property] public float HalfTrack { get; set; }
	[Property] public float FrontMountHeight { get; set; } = 20f;
	[Property] public float RearMountHeight { get; set; } = 24f;
	[Property] public float FrontWheelRadius { get; set; } = 18f;
	[Property] public float RearWheelRadius { get; set; } = 22f;

	// Resolve the game's components only where available. The standalone editor has BaseChair
	// and physics, but does not load the Sandbox game's drivetrain or camera assembly.
	public void AttachControls( BaseChair seat )
	{
		var drive = Game.TypeLibrary.GetType<Component>( "FourWheelVehicle" );
		if ( drive?.GetProperty( "Seat" ) is not { } driver || !seat.IsValid() )
			return;

		var car = Components.Get( drive.TargetType ) ?? Components.Create( drive );
		driver.SetValue( car, seat );
		// The stock wheels are eighteen and twenty-two inches; these bodies carry their own sizes.
		if ( drive.GetProperty( "FrontAxle" ) is { } frontAxle && frontAxle.GetValue( car ) is { } front &&
			front.GetType().GetProperty( "WheelRadius" ) is { } frontRadius )
			frontRadius.SetValue( front, FrontWheelRadius );
		if ( drive.GetProperty( "RearAxle" ) is { } rearAxle && rearAxle.GetValue( car ) is { } rear &&
			rear.GetType().GetProperty( "WheelRadius" ) is { } rearRadius )
			rearRadius.SetValue( rear, RearWheelRadius );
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
		if ( !Body.IsValid() || string.IsNullOrEmpty( BodyPath ) )
			return;

		Body.Model = Model.Load( BodyPath );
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
		var name = BodyPath[(BodyPath.LastIndexOf( '/' ) + 1)..];
		name = name[..name.LastIndexOf( '.' )];
		var builder = Model.Builder.WithName( $"deadlock_{name}_axles" );
		builder.AddBone( "root", Vector3.Zero, Rotation.Identity, null );
		void Wheel( string corner, float x, float y, float mount )
		{
			builder.AddBone( $"wheel_{corner}", new Vector3( x, y, mount ), Rotation.Identity, "root" );
			builder.AddBone( $"wheel_{corner}_spin", Vector3.Zero, Rotation.Identity, $"wheel_{corner}" );
		}

		Wheel( "fl", HalfWheelbase, HalfTrack, FrontMountHeight );
		Wheel( "fr", HalfWheelbase, -HalfTrack, FrontMountHeight );
		Wheel( "rl", -HalfWheelbase, HalfTrack, RearMountHeight );
		Wheel( "rr", -HalfWheelbase, -HalfTrack, RearMountHeight );
		builder.WithViewBounds( new BBox( new Vector3( -100, -45, 0 ), new Vector3( 100, 45, 80 ) ) );
		return builder.Create();
	}
}
