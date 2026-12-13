using Sandbox.Movement;
using System;

namespace Deadlock;

/// <summary>Stock ladder attachment and detachment with the mounted vertical speed profile.</summary>
[Hide]
public sealed partial class DeadlockClimbRopes : Component
{
	[Property] public List<ModelCollider> Volumes { get; set; } = [];
	[Property] public float Up { get; set; }
	[Property] public float Down { get; set; }
	[Property] public float DownMax { get; set; }
	[Property] public float AccelerationTime { get; set; }

	private readonly List<LineRenderer> lines = [];
	private MoveModeLadder rider;
	private GameObject attached;
	private float descending;
	private bool started;

	protected override void OnStart()
	{
		started = true;
		DrawRopes();
	}

	protected override void OnEnabled()
	{
		if ( started ) DrawRopes();
	}

	private void DrawRopes()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer || lines.Count != 0 ) return;
		foreach ( var volume in Volumes )
		{
			if ( !volume.IsValid() || !volume.IsTrigger || volume.Model is not { IsError: false } model ) continue;
			// The trigger origin is not always halfway between the two floors.
			var box = model.PhysicsBounds;
			if ( box.Size.z is not (> 0 and <= 4096) ) continue;
			var path = new GameObject( volume.GameObject, true, "Climb rope" ) { NetworkMode = NetworkMode.Never };
			var line = path.Components.Create<LineRenderer>();
			lines.Add( line );
			line.UseVectorPoints = true;
			line.VectorPoints = [volume.WorldTransform.PointToWorld( box.Center.WithZ( box.Mins.z ) ),
				volume.WorldTransform.PointToWorld( box.Center.WithZ( box.Maxs.z ) )];
			line.Color = new Gradient( new Gradient.ColorFrame( 0, new Color( 1.4f, .45f, .06f ) ),
				new Gradient.ColorFrame( .5f, new Color( 1.7f, .87f, .18f ) ),
				new Gradient.ColorFrame( 1, new Color( 1.4f, .45f, .06f ) ) );
			line.Width = 2;
			line.Lighting = line.CastShadows = false;
		}
	}

	public float ClimbSpeed( float input, float seconds )
	{
		if ( !float.IsFinite( input ) || !float.IsFinite( seconds ) || !(AccelerationTime > 0) ) return 0;
		float speed = input >= 0 ? Up : Down + (DownMax - Down) * Math.Clamp( seconds / AccelerationTime, 0, 1 );
		return Math.Clamp( input, -1, 1 ) * speed;
	}

	protected override void OnFixedUpdate()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer || !(AccelerationTime > 0) ) return;
		foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
		{
			if ( !pc.Active || pc.IsProxy || !pc.IsClimbing || !pc.UseInputControls || !pc.Body.IsValid() ||
				!pc.Body.MotionEnabled || pc.Body.Tags.Has( "noclip" ) || !pc.GameObject.Tags.Has( "player" ) ||
				pc.GetComponent<MoveModeLadder>() is not { Active: true } ladder || !ladder.ClimbingObject.IsValid() ||
				ladder.ClimbingObject.GetComponent<ModelCollider>() is not { Active: true, IsTrigger: true } volume ||
				!Volumes.Contains( volume ) || !volume.GameObject.Tags.Has( "ladder" ) ) continue;
			var up = ladder.ClimbingRotation.Up;
			// Stock ladder movement produces 700 units of wish speed at full input.
			// Preserve its pitch reversal, analog input, crouch and speed multiplier.
			float input = pc.WishVelocity.Dot( up ) / 700f;
			if ( rider != ladder || attached != volume.GameObject || input >= 0 ) descending = 0;
			rider = ladder;
			attached = volume.GameObject;
			if ( Math.Abs( input ) < .001f ) { descending = 0; return; }
			var velocity = pc.Body.Velocity;
			pc.Body.Velocity = velocity + up * (ClimbSpeed( input, descending ) - velocity.Dot( up ));
			if ( input < 0 ) descending = Math.Min( AccelerationTime, descending + Time.Delta );
			return;
		}
		rider = null;
		attached = null;
		descending = 0;
	}

	protected override void OnDisabled()
	{
		foreach ( var line in lines )
			if ( line.IsValid() ) line.GameObject.Destroy();
		lines.Clear();
		rider = null;
		attached = null;
		descending = 0;
	}
}
