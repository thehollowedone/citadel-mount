using System;
using System.Linq;

namespace Deadlock;

/// <summary>
/// One of the leeches a jar of Leech Therapy leaves on the ground. A hunting leech lives LeechHuntLifetime (9s): it
/// crawls at LeechHuntCrawlSpeed (3m) after the nearest enemy within LeechHuntSearchRadiusPercent (150) of its
/// LeechCrawlRadius, taking LeechHuntMaxDrop (3m) of ledge on the way, and lunges at one it can reach inside
/// LeechLungeSpeed (15m) x LeechLeapDuration (0.4) over a LeechLeapArcHeight (0.5m) arc. Latched, it eats for
/// AbilityDuration (5): DPS (23, spirit-scaled) every LeechEatTickRate (0.38), and LeechEatDurationPerSecond (0.65)
/// of every buff the victim carries a second. A fed leech crawls back at LeechMoveSpeed (2m) and is picked up for the
/// health it drained; she keeps a stack of it. Only a leech that fed on a hero can be picked up. Fed, it lives
/// LeechGroundLifetime (120s) plus LeechGroundLifetimePerMinute (3) a minute of match time.
/// <para>
/// Its body is npc_units.vdata's npc_nurse_leech: the model and m_flModelScale (0.4) it names, the
/// m_flCollectRadius (86.6) Harrow takes one from and its m_strCollectSound (Nurse.Leeches.Pickup).
/// </para>
/// </summary>
[Hide]
public sealed partial class DeadlockLeechPickup : Component
{
	private enum Stage
	{
		Hunt,
		Leap,
		Eat,
		Fed,
	}

	public DeadlockHero Owner { get; set; }

	/// <summary>How far it looks for an enemy (LeechHuntSearchRadiusPercent of LeechCrawlRadius).</summary>
	public float HuntRadius { get; set; } = 12f * DeadlockHeroData.UnitsPerMeter;

	/// <summary>How often it looks again (LeechHuntSearchInterval).</summary>
	public float HuntInterval { get; set; } = .2f;

	/// <summary>Its crawl speed while hunting (LeechHuntCrawlSpeed).</summary>
	public float HuntSpeed { get; set; } = 3f * DeadlockHeroData.UnitsPerMeter;

	/// <summary>Its crawl speed back to her (LeechMoveSpeed).</summary>
	public float MoveSpeed { get; set; } = 2f * DeadlockHeroData.UnitsPerMeter;

	/// <summary>How long it hunts before it gives out (LeechHuntLifetime).</summary>
	public float HuntLifetime { get; set; } = 9f;

	/// <summary>The deepest ledge it will step off while hunting (LeechHuntMaxDrop).</summary>
	public float MaxDrop { get; set; } = 3f * DeadlockHeroData.UnitsPerMeter;

	/// <summary>The speed of its lunge (LeechLungeSpeed), which with LeechLeapDuration caps how far it reaches.</summary>
	public float LungeSpeed { get; set; } = 15f * DeadlockHeroData.UnitsPerMeter;

	/// <summary>How long the lunge takes (LeechLeapDuration).</summary>
	public float LeapDuration { get; set; } = .4f;

	/// <summary>How high the lunge arcs (LeechLeapArcHeight).</summary>
	public float LeapArc { get; set; } = .5f * DeadlockHeroData.UnitsPerMeter;

	/// <summary>What it takes off a latched victim a second (DPS, spirit-scaled by the cast).</summary>
	public float Dps { get; set; }

	/// <summary>How often a latched leech bites (LeechEatTickRate).</summary>
	public float EatTickRate { get; set; } = .38f;

	/// <summary>Seconds of each buff it eats a second (LeechEatDurationPerSecond).</summary>
	public float EatDrainPerSecond { get; set; } = .65f;

	/// <summary>How long it stays latched (AbilityDuration).</summary>
	public float EatDuration { get; set; } = 5f;

	/// <summary>The share of what it drained that the pickup pays back (HealPercentOfLeechDamage).</summary>
	public float HealPercent { get; set; } = 100f;

	/// <summary>The victim's own debuff particle (the target modifier's m_strParticleEffect).</summary>
	public string EatParticle { get; set; }

	/// <summary>How long a fed leech lies there (LeechGroundLifetime).</summary>
	public float GroundLifetime { get; set; } = 120f;

	/// <summary>Seconds its life grows a minute of match time (LeechGroundLifetimePerMinute).</summary>
	public float LifetimePerMinute { get; set; } = 3f;

	/// <summary>How close she must come to take it (npc_nurse_leech's m_flCollectRadius).</summary>
	public float CollectRadius { get; set; } = 2.2f * DeadlockHeroData.UnitsPerMeter;

	/// <summary>What taking one plays (npc_nurse_leech's m_strCollectSound).</summary>
	public string CollectSound { get; set; }

	public float Regen { get; set; }
	public float FireRate { get; set; }
	public int Cap { get; set; } = 10;

	/// <summary>The share of her stacks a death costs (StacksLostOnDeathPercent).</summary>
	public float LostOnDeath { get; set; } = 25f;

	private const float AttachRadius = 40f;

	private Stage stage;
	private float stageAge;
	private float searchLeft;
	private GameObject prey;
	private Vector3 leapFrom;
	private Vector3 leapTo;
	private float leapLeft;
	private float eatLeft;
	private float eatCarry;
	private float drained;
	private bool fedOnHero;

	/// <summary>Puts one leech on the ground where the jar left it, in the body its own NPC entry names.</summary>
	internal static DeadlockLeechPickup Spawn( DeadlockHero owner, Vector3 at, Rotation facing, string model, float scale )
	{
		var body = new GameObject( true, "Leech" );
		body.WorldPosition = at;
		body.WorldRotation = facing;

		var path = string.IsNullOrWhiteSpace( model ) ? "models/particle/nurse_leech_model.vmdl" : model;
		var renderer = body.Components.Create<ModelRenderer>();
		renderer.Model = Model.Load( DeadlockMounts.Path( path ) );
		if ( scale > 0f ) renderer.WorldScale = Vector3.One * scale;

		var leech = body.Components.Create<DeadlockLeechPickup>();
		leech.Owner = owner;
		return leech;
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost ) return;

		var dt = Time.Delta;
		stageAge += dt;

		switch ( stage )
		{
			case Stage.Hunt:
				Hunt( dt );
				break;
			case Stage.Leap:
				Leap( dt );
				break;
			case Stage.Eat:
				Eat( dt );
				break;
			case Stage.Fed:
				Return( dt );
				break;
		}
	}

	private void Hunt( float dt )
	{
		if ( stageAge >= HuntLifetime )
		{
			GameObject.Destroy();
			return;
		}

		searchLeft -= dt;
		if ( searchLeft <= 0f || (prey.IsValid() && !IsPrey( prey )) )
		{
			searchLeft = MathF.Max( .05f, HuntInterval );
			prey = FindPrey();
		}
		if ( !prey.IsValid() ) return;

		var to = (prey.WorldPosition - WorldPosition).WithZ( 0f );
		var distance = to.Length;
		if ( distance <= AttachRadius )
		{
			Attach( prey );
			return;
		}

		if ( LungeSpeed > 0f && LeapDuration > 0f && distance <= LungeSpeed * LeapDuration )
		{
			stage = Stage.Leap;
			leapFrom = WorldPosition;
			leapTo = prey.WorldPosition;
			leapLeft = LeapDuration;
			return;
		}

		Step( to.Normal * HuntSpeed * dt );
		Face( to );
	}

	private void Leap( float dt )
	{
		leapLeft -= dt;
		var t = Math.Clamp( 1f - leapLeft / MathF.Max( .01f, LeapDuration ), 0f, 1f );
		var at = Vector3.Lerp( leapFrom, leapTo, t );
		at.z += LeapArc * 4f * t * (1f - t);
		WorldPosition = at;

		if ( leapLeft > 0f ) return;
		stage = Stage.Hunt;
		if ( prey.IsValid() && IsPrey( prey ) && (prey.WorldPosition - WorldPosition).Length <= AttachRadius * 2f )
			Attach( prey );
	}

	// Latched on: it rides the victim and eats DPS (spirit-scaled) on LeechEatTickRate, banking what it drains for
	// the pickup, and takes LeechEatDurationPerSecond off each buff the victim carries.
	private void Eat( float dt )
	{
		if ( !prey.IsValid() || (prey.GetComponentInParent<DeadlockHero>() is { KnockedOut: true }) )
		{
			FinishFeeding();
			return;
		}

		WorldPosition = prey.WorldPosition + Vector3.Up * 40f;

		eatLeft -= dt;
		eatCarry -= dt;
		if ( eatCarry <= 0f )
		{
			eatCarry = MathF.Max( .05f, EatTickRate );
			Bite();
		}
		if ( eatLeft <= 0f ) FinishFeeding();
	}

	private void Bite()
	{
		var damage = Dps * MathF.Max( .05f, EatTickRate );
		if ( damage > 0f && prey.GetComponentInParent<Component.IDamageable>() is { } victim )
		{
			var hit = new DamageInfo { Attacker = Owner.IsValid() ? Owner.GameObject : GameObject, Position = prey.WorldPosition, Damage = damage };
			hit.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( prey, hit );
			victim.OnDamage( hit );
			drained += hit.Damage * Math.Clamp( HealPercent, 0f, 1000f ) * .01f;
			if ( Owner.IsValid() ) Owner.NotifyAbilityHit( prey, hit.Damage );
		}

		if ( !string.IsNullOrWhiteSpace( EatParticle ) && Owner.IsValid() )
			Owner.PlayEffect( EatParticle, prey.WorldPosition, Rotation.Identity, false );

		EatBuffs( prey, MathF.Max( .05f, EatTickRate ) * MathF.Max( 0f, EatDrainPerSecond ) );
	}

	// LeechEatDurationPerSecond of the duration comes off every buff the victim carries: the same status refreshed
	// with what it has left minus the bite, which is what shortens the buff it granted.
	private void EatBuffs( GameObject victim, float seconds )
	{
		if ( seconds <= 0f || victim.GetComponentInParent<DeadlockStatusHost>() is not { } host ) return;

		foreach ( var (spec, left) in host.Snapshot().ToArray() )
		{
			if ( !IsBuff( spec ) ) continue;
			var shorter = spec.Copy();
			shorter.Duration = MathF.Max( .01f, left - seconds );
			DeadlockStatus.Apply( victim, shorter );
		}
	}

	private static bool IsBuff( DeadlockStatusSpec spec )
		=> spec is { DamagePerSecond: <= 0f, SlowPercent: <= 0f, Stunned: false, Root: false, Silenced: false, Disarmed: false }
			&& spec.DamageTakenPercent <= 0f && spec.BulletDamageTakenPercent <= 0f && spec.HealAmpReceivePercent >= 0f
			&& spec.HealAmpRegenPercent >= 0f
			&& spec.DamageDealtPercent >= 0f && spec.TechPowerPercent >= 0f && spec.DashScalePercent >= 0f
			&& spec.DamageCapPerHit <= 0f;

	private void FinishFeeding()
	{
		stage = Stage.Fed;
		stageAge = 0f;
		prey = null;
	}

	private void Return( float dt )
	{
		if ( stageAge >= GroundLifetime + LifetimePerMinute * (Time.Now / 60f) )
		{
			GameObject.Destroy();
			return;
		}

		// A leech that fed off a trooper stays where it fed: only a hero's leech can be taken.
		if ( !fedOnHero || !Owner.IsValid() || !Owner.Active || Owner.KnockedOut ) return;

		var to = Owner.WorldPosition - WorldPosition;
		if ( to.WithZ( 0f ).Length <= CollectRadius )
		{
			Collect();
			return;
		}

		Step( to.WithZ( 0f ).Normal * MoveSpeed * dt );
		Face( to.WithZ( 0f ) );
	}

	private void Collect()
	{
		if ( drained > 0f ) Owner.Heal( drained );
		if ( DeadlockLeechStacks.On( Owner, Regen, FireRate, Cap, LostOnDeath ) is { } stacks )
			stacks.Gain( 1 );
		if ( !string.IsNullOrWhiteSpace( CollectSound ) )
			DeadlockMapAudio.PlayEvent( CollectSound, WorldPosition );
		GameObject.Destroy();
	}

	private void Attach( GameObject victim )
	{
		stage = Stage.Eat;
		stageAge = 0f;
		prey = victim;
		eatLeft = EatDuration;
		eatCarry = 0f;
		drained = 0f;
		fedOnHero = victim.GetComponentInParent<DeadlockHero>() is not null;
	}

	// One crawl step along the ground, refused where the floor is further down than LeechHuntMaxDrop.
	private void Step( Vector3 move )
	{
		if ( move.LengthSquared < .001f ) return;

		var next = WorldPosition + move;
		var floor = Scene.Trace.Ray( next + Vector3.Up * 8f, next + Vector3.Down * (MaxDrop + 8f) )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
		if ( !floor.Hit || floor.StartedSolid ) return;
		WorldPosition = floor.EndPosition + Vector3.Up * 4f;
	}

	private void Face( Vector3 direction )
	{
		if ( direction.LengthSquared < .001f ) return;
		WorldRotation = Rotation.Lerp( WorldRotation, Rotation.FromYaw( DeadlockHero.YawOf( direction ) ), MathF.Min( 1f, Time.Delta * 8f ) );
	}

	private GameObject FindPrey()
	{
		GameObject best = null;
		var nearest = HuntRadius;
		foreach ( var unit in Scene.FindInPhysics( new Sphere( WorldPosition, HuntRadius ) ) )
		{
			if ( !IsPrey( unit ) ) continue;
			var distance = (unit.WorldPosition - WorldPosition).WithZ( 0f ).Length;
			if ( distance >= nearest ) continue;
			nearest = distance;
			best = unit;
		}
		return best;
	}

	private bool IsPrey( GameObject unit )
	{
		if ( !unit.IsValid() || unit == GameObject || GameObject.IsDescendant( unit ) ) return false;
		if ( unit.GetComponentInParent<Component.IDamageable>() is null ) return false;
		if ( unit.GetComponentInParent<DeadlockHero>() is { KnockedOut: true } ) return false;
		if ( !Owner.IsValid() ) return false;

		return DeadlockLaneRoutes.Hostile( Owner.GameObject, unit );
	}
}
