using System;

namespace Deadlock;

/// <summary>One host-simulated ball for the two authored Midtown hoops.</summary>
[Hide]
public sealed partial class DeadlockCourtBall : Component, Component.IDamageable, Component.IPressable
{
	public sealed class Basket
	{
		[Property] public ModelCollider Goal { get; set; }
		[Property] public ModelCollider[] Boards { get; set; } = [];
		[Property] public DeadlockParticleEffect Effect { get; set; }
		[Property] public GameObject Template { get; set; }
		[Property] public Vector3 Offset { get; set; }
	}

	[Property] public GameObject Home { get; set; }
	[Property] public GameObject CollisionRoot { get; set; }
	[Property] public BBox PlayBounds { get; set; }
	[Property] public GameObject Visual { get; set; }
	[Property] public Rigidbody Body { get; set; }
	[Property] public SphereCollider Shape { get; set; }
	[Property] public List<Basket> Baskets { get; set; } = [];
	[Property] public DeadlockMapAudioSource Bounce { get; set; }
	[Property] public DeadlockMapAudioSource Heavy { get; set; }
	[Property] public DeadlockMapAudioSource Bank { get; set; }
	[Property] public DeadlockMapAudioSource Score { get; set; }
	[Property] public float ChipAngle { get; set; }
	[Property] public float LightForce { get; set; }
	[Property] public float HeavyForce { get; set; }
	[Property] public float InheritSpeed { get; set; }
	[Property] public float HitScale { get; set; }
	public int Goals { get; private set; }
	public int Banks { get; private set; }
	private Basket occupied;
	private Basket celebrating;
	private readonly List<Collider> contacts = [];
	private float effectTime, bankWait, bounceWait, touchWait, previousZ;
	private bool onBoard;
	private SoundHandle impact, goalSound;

	private bool CanToss => Active && !Scene.IsEditor && Networking.IsHost && touchWait <= 0 &&
		Body.IsValid() && Body.MotionEnabled && !Body.IsProxy && !DeadlockPracticeBall.IsHeld( GameObject );
	private const string ActionLabel = "Toss basketball";
	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) =>
		DeadlockHud.Tooltip( this, e, new IPressable.Tooltip( ActionLabel, "sports_basketball", null ) );
	void IPressable.Look( IPressable.Event e ) => DeadlockHud.Look( this, e, ActionLabel );
	bool IPressable.CanPress( IPressable.Event e ) => CanToss && e.Source.IsValid() && e.Source.WorldPosition.Distance( WorldPosition ) < 145;
	bool IPressable.Press( IPressable.Event e ) =>
		((IPressable)this).CanPress( e ) && Toss( e.Source.GameObject, false );

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !hit.Attacker.IsValid() || hit.Attacker.Scene != Scene || !float.IsFinite( hit.Damage ) ||
			hit.Damage <= 0 || hit.Tags.Has( "crush" ) || hit.Tags.Has( "fall" ) || !CanToss ) return;
		if ( hit.Tags.Has( "melee" ) )
		{
			Toss( hit.Attacker, hit.Tags.Has( "heavy" ) );
			return;
		}
		// A ranged tap adds momentum rather than replacing the current flight with a toss.
		var delta = WorldPosition - hit.Attacker.WorldPosition;
		if ( !float.IsFinite( delta.LengthSquared ) || delta.LengthSquared < .001f ) return;
		var speed = Math.Clamp( hit.Damage * HitScale, 90f, 420f );
		// A hit on a falling ball needs to clear its downward speed before it can bounce.
		var velocity = Body.Velocity + delta.Normal * speed;
		velocity = velocity.WithZ( MathF.Max( 0, velocity.z ) + MathF.Max( 90f, speed * .45f ) );
		if ( !float.IsFinite( velocity.LengthSquared ) ) return;
		Body.Sleeping = false;
		Body.Velocity = velocity.ClampLength( 1600 );
		touchWait = .08f;
		bounceWait = .25f;
		Cue( Bounce, ref impact );
	}

	private bool Toss( GameObject source, bool heavy )
	{
		var delta = (WorldPosition - source.WorldPosition).WithZ( 0 );
		if ( !float.IsFinite( delta.LengthSquared ) || delta.LengthSquared < 0.001f ) return false;
		var direction = delta.Normal;
		var inherited = source.GetComponentInParent<PlayerController>()?.Velocity ??
			source.GetComponentInParent<DeadlockHero>()?.Controller?.Velocity ?? Vector3.Zero;
		// Convert the mounted force to a bounded Sandbox speed so a heavy chip stays playable.
		var speed = Math.Clamp( heavy ? HeavyForce : LightForce, 1, 1200 );
		var radians = ChipAngle * (MathF.PI / 180);
		var velocity = (direction * MathF.Cos( radians ) + Vector3.Up * MathF.Sin( radians )) * speed
			+ inherited.WithZ( 0 ) * InheritSpeed;
		if ( !float.IsFinite( velocity.LengthSquared ) ) return false;
		Body.Sleeping = false;
		Body.Velocity = velocity.ClampLength( 1600 );
		Body.AngularVelocity = Vector3.Cross( direction, Vector3.Up ) * 8;
		touchWait = 0.15f;
		bounceWait = 0.5f;
		Cue( heavy ? Heavy : Bounce, ref impact );
		return true;
	}

	private void Cue( DeadlockMapAudioSource source, ref SoundHandle voice )
	{
		if ( Application.IsDedicatedServer || source is null ) return;
		var tracks = source.Tracks.Select( SoundFile.Load ).Where( x => x is { IsValid: true } ).ToList();
		if ( tracks.Count == 0 ) return;
		voice?.Stop();
		voice = DeadlockMapAudio.Play( source, tracks, WorldPosition, source.Volume, 0 );
		if ( voice is not null ) voice.DistanceAttenuation = true;
	}

	private bool Touches( ModelCollider brush )
	{
		if ( !brush.IsValid() || !brush.Active || !brush.IsTrigger ) return false;
		contacts.Clear();
		brush.GetTouching( contacts );
		return contacts.Contains( Shape );
	}

	protected override void OnUpdate()
	{
		if ( Scene.IsEditor || !Networking.IsHost || !Home.IsValid() || !Body.IsValid() || !Shape.IsValid() ) return;
		var dt = Time.Delta;
		touchWait -= dt;
		bounceWait -= dt;
		bankWait -= dt;
		if ( celebrating is not null && (effectTime -= dt) <= 0 ) StopCelebration();
		if ( Body.MotionEnabled && !Body.IsProxy &&
			DeadlockPracticeBall.OutsideWorld( CollisionRoot, PlayBounds, WorldPosition, Shape.Radius ) &&
			!DeadlockPracticeBall.IsHeld( GameObject ) )
		{
			ResetAt( Home.WorldPosition );
			return;
		}

		var touchingBoard = false;
		Basket inside = null;
		foreach ( var hoop in Baskets )
		{
			if ( Touches( hoop.Goal ) ) inside = hoop;
			if ( hoop.Boards.Any( Touches ) ) touchingBoard = true;
		}
		// Scoring observes entry. It never takes the ball away from physics or the physgun.
		if ( inside is not null && inside != occupied )
		{
			StopCelebration();
			Goals++;
			celebrating = inside;
			effectTime = 1;
			Cue( Score, ref goalSound );
			if ( inside.Effect.IsValid() ) inside.Effect.Play();
		}
		occupied = inside;
		if ( touchingBoard && !onBoard && bankWait <= 0 )
		{
			Banks++;
			bankWait = 0.25f;
			Cue( Bank, ref impact );
		}
		else if ( previousZ < -100 && Body.Velocity.z > 40 && bounceWait <= 0 )
		{
			bounceWait = 0.5f;
			Cue( Bounce, ref impact );
		}
		previousZ = Body.Velocity.z;
		onBoard = touchingBoard;
	}

	private void StopCelebration()
	{
		if ( celebrating?.Effect.IsValid() == true ) celebrating.Effect.Stop();
		celebrating = null;
	}

	private void ResetAt( Vector3 position )
	{
		StopCelebration();
		occupied = null;
		WorldPosition = position;
		Transform.ClearInterpolation();
		Body.Velocity = Body.AngularVelocity = Vector3.Zero;
		previousZ = 0;
		onBoard = false;
	}

	protected override void OnDisabled()
	{
		impact?.Stop();
		goalSound?.Stop();
		contacts.Clear();
		StopCelebration();
		occupied = null;
		onBoard = false;
		previousZ = 0;
	}
}
