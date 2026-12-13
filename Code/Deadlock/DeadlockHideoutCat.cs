using System;

namespace Deadlock;

/// <summary>Local Hideout companion. Follows the ornament without pushing it or blocking players.</summary>
[Hide]
public sealed partial class DeadlockHideoutCat : Component
{
	[Property] public DeadlockPracticeBall Ball { get; set; }
	[Property] public SkinnedModelRenderer Skin { get; set; }
	[Property] public Vector2 Lifetime { get; set; }
	[Property] public Vector2 Hits { get; set; }
	[Property] public Vector2 Pause { get; set; }
	[Property] public Vector2 Roam { get; set; }
	[Property] public float Respawn { get; set; }
	[Property] public float StartDistance { get; set; }
	[Property] public float EndDistance { get; set; }
	[Property] public float StopDistance { get; set; }
	[Property] public float MinimumSpeed { get; set; }
	[Property] public float RunSpeed { get; set; }
	[Property] public float WalkSpeed { get; set; }
	[Property] public string SpawnFx { get; set; }
	[Property] public string LeaveFx { get; set; }
	public bool Chasing { get; private set; }
	private float life, wait, fxTime, retry;
	private int touches;
	private bool close;
	private Vector3? destination;
	private GameObject burst;

	private static float Sample( Vector2 range ) => range.x + Random.Shared.NextSingle() * (range.y - range.x);

	private bool Floor( Vector3 point, out Vector3 floor )
	{
		var ground = Scene.Trace.Ray( point + Vector3.Up * 16, point + Vector3.Down * 42 )
			.IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( Ball.GameObject ).WithoutTags( "trigger", "player" ).Run();
		floor = ground.EndPosition;
		return ground.Hit && !ground.StartedSolid && ground.Normal.z >= .65f;
	}

	private bool Clear( Vector3 from, Vector3 to )
	{
		var offset = Vector3.Up * 14;
		var trace = Scene.Trace.Sphere( 9, from + offset, to + offset )
			.IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( Ball.GameObject ).WithoutTags( "trigger" ).Run();
		return !trace.Hit && !trace.StartedSolid;
	}

	private void Animate( string name, float rate = 1 )
	{
		if ( Skin.Sequence.Name != name )
		{
			Skin.Sequence.Name = name;
			Skin.Sequence.Looping = true;
		}
		Skin.PlaybackRate = rate;
	}

	private void Burst( string path )
	{
		if ( burst.IsValid() ) burst.Destroy();
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( path ) || DeadlockParticleSystem.Load( path ) is not { } particle ) return;
		burst = new GameObject( GameObject, false, "Companion sparkle" );
		burst.WorldPosition = Skin.WorldPosition;
		burst.Components.Create<DeadlockParticleEffect>().Particle = particle;
		burst.Enabled = true;
		fxTime = 2;
	}

	private void Appear()
	{
		retry = 1;
		for ( int i = 0; i < 8; i++ )
		{
			var offset = Rotation.FromYaw( i * 45 ) * Vector3.Forward * 135;
			var rest = Ball.Home.WorldPosition;
			if ( !Floor( rest + offset, out var floor ) || !Clear( rest, floor ) ) continue;
			Skin.WorldPosition = floor;
			Skin.WorldRotation = Rotation.LookAt( -offset.Normal );
			Skin.Transform.ClearInterpolation();
			Skin.GameObject.Enabled = true;
			Animate( "sitting_pose" );
			life = Sample( Lifetime );
			touches = Random.Shared.Next( (int)Hits.x, (int)Hits.y + 1 );
			close = false;
			wait = Sample( Pause );
			Burst( SpawnFx );
			return;
		}
	}

	protected override void OnUpdate()
	{
		if ( Scene.IsEditor || !Skin.IsValid() || !Ball.IsValid() || !Ball.Home.IsValid() ) return;
		var dt = Math.Clamp( Time.Delta, 0, .1f );
		if ( burst.IsValid() && (fxTime -= dt) <= 0 ) burst.Destroy();
		if ( !Skin.GameObject.Enabled )
		{
			if ( (retry -= dt) <= 0 ) Appear();
			return;
		}

		var here = Skin.WorldPosition;
		var distance = here.Distance( Ball.WorldPosition );
		bool nearby = distance < StopDistance;
		if ( nearby && !close && Ball.Speed.Length >= MinimumSpeed ) touches--;
		close = nearby;
		if ( (life -= dt) <= 0 || touches <= 0 )
		{
			Burst( LeaveFx );
			retry = Respawn;
			Chasing = false;
			destination = null;
			Skin.GameObject.Enabled = false;
			return;
		}
		Chasing = distance < (Chasing ? EndDistance : StartDistance) && Ball.Speed.Length >= MinimumSpeed;
		if ( Chasing )
		{
			destination = Ball.WorldPosition;
			wait = Sample( Pause );
		}
		else if ( destination is null && (wait -= dt) <= 0 )
		{
			var dir = Rotation.FromYaw( Random.Shared.NextSingle() * 360 ) * Vector3.Forward;
			destination = Ball.Home.WorldPosition + dir * Sample( Roam );
			wait = Sample( Pause );
		}
		if ( destination is not { } target ) return;
		var delta = (target - here).WithZ( 0 );
		var speed = Chasing ? RunSpeed : WalkSpeed;
		var step = here + delta.Normal * MathF.Min( speed * dt, MathF.Max( 0, delta.Length - StopDistance ) );
		if ( delta.Length <= StopDistance + .01f || !Floor( step, out var next ) ||
			MathF.Abs( next.z - here.z ) > 12 || !Clear( here, next ) )
		{
			destination = null;
			Animate( Chasing ? "sitting_pose" : "cat_groom_01" );
			return;
		}
		Skin.WorldRotation = Rotation.LookAt( delta.Normal );
		Skin.WorldPosition = next;
		Animate( Chasing ? "cat_run_n_faster" : "nano_cat_run_n", Chasing ? 1 : .65f );
	}

	protected override void OnDisabled()
	{
		if ( burst.IsValid() ) burst.Destroy();
		if ( Skin.IsValid() ) Skin.GameObject.Enabled = false;
		retry = 0;
		destination = null;
		Chasing = false;
	}
}
