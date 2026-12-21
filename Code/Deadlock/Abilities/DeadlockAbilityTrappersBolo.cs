using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// Kali's Trapper's Bolo (ability_kali_trappers_bolo): a bolo thrown at the enemy hero under the reticle inside
/// AbilityCastRange (25m) and the game's 60 degree targeting cone, flying at the projectile infos' m_flSpeed (1600).
/// It lands for BoloHitDamage (25) and hangs the bolo modifier on the victim; DebuffDelay (2) later it snaps tight
/// for BoloProcDamage (75) and holds the victim - the game's root, or a stun once the third tier's StunsTargets is
/// bought - for ImmobilizeDuration (2), slowed MaxSlow (100) and cut to MaxGroundDashReduction (-45) of its dash.
/// From there it leaps on, up to BoloBounceCount (6) more victims inside BoloContractRadius (5m) of the last, at
/// BoloBounceSpeed (800), and every one of them takes the same binding. The first tier's ReverseLifeLeech (30) heals
/// the caster that share of the damage the bolos dealt, over ReverseLifeLeechDuration (8).
/// </summary>
public sealed class DeadlockAbilityTrappersBolo : DeadlockAbility
{
	private enum Stage { Flying, Waiting, Leaping, Done }

	private GameObject bolo;
	private GameObject victim;
	private readonly List<GameObject> caught = [];
	private Stage stage;
	private float flightSpeed;
	private float carry;
	private int leapsLeft;
	private Vector3 leapFrom;
	private Vector3 leapTo;
	private float leapLeft;
	private float dealt;

	public DeadlockAbilityTrappersBolo( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	private KVObject Infos => Slot.Data?.GetSubCollection( "m_mapProjectileInfos" )?.GetSubCollection( "primary" );

	public override bool Cast( SceneTraceResult aim )
	{
		var range = Property( "AbilityCastRange", 25f * DeadlockHeroData.UnitsPerMeter );
		var cone = Slot.Data?.GetFloatProperty( "m_flTargetingConeAngle", 60f ) ?? 60f;
		if ( UnitTarget( aim, range, cone ) is not { } target ) return false;

		victim = target;
		flightSpeed = MathF.Max( Infos?.GetFloatProperty( "m_flSpeed", 1600f ) ?? 1600f, 100f );
		stage = Stage.Flying;
		carry = 0f;
		dealt = 0f;
		caught.Clear();

		var from = Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.7f);
		bolo = new GameObject( true, "Trapper's Bolo" );
		bolo.WorldPosition = from;
		Play( Infos?.GetStringProperty( "m_particle" ), from, Rotation.Identity, false, parent: bolo );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastSound" ) );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( stage == Stage.Done )
		{
			Finish();
			return;
		}
		if ( !bolo.IsValid() )
		{
			Finish();
			return;
		}

		switch ( stage )
		{
			case Stage.Flying: Fly( dt ); break;
			case Stage.Waiting: Wait( dt ); break;
			case Stage.Leaping: Leap( dt ); break;
		}
	}

	// Out to the chosen hero at the bolo's own speed; a hero that walks out of the line is still reached, the
	// game's throw tracking them.
	private void Fly( float dt )
	{
		if ( !victim.IsValid() )
		{
			Done();
			return;
		}

		var at = victim.WorldPosition + Vector3.Up * 32f;
		var to = at - bolo.WorldPosition;
		var step = flightSpeed * dt;
		if ( to.Length > step )
		{
			bolo.WorldPosition += to.Normal * step;
			return;
		}

		bolo.WorldPosition = at;
		Hit( victim, Property( "BoloHitDamage", 25f ) );
		Bind( victim );
	}

	// The bolo's own delay before it snaps tight.
	private void Wait( float dt )
	{
		carry -= dt;
		if ( carry > 0f ) return;
		Snap( victim );
	}

	// One leap of the chain: the bolo crosses to the next victim and binds it as tight as the first.
	private void Leap( float dt )
	{
		carry -= dt;
		if ( carry > 0f ) return;

		leapLeft -= dt;
		var to = leapTo - bolo.WorldPosition;
		var step = MathF.Max( flightSpeed, Property( "BoloBounceSpeed", 800f ) ) * dt;
		if ( to.Length > step )
		{
			bolo.WorldPosition += to.Normal * step;
			return;
		}

		bolo.WorldPosition = leapTo;
		Snap( victim );
	}

	// The bolo hangs on the victim until the game's delay is up, then binds them and leaps on from where they stand.
	private void Bind( GameObject target )
	{
		carry = MathF.Max( Property( "DebuffDelay", 2f ), 0.05f );
		stage = Stage.Waiting;
		DeadlockStatus.Apply( target, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = BoloName,
			Duration = carry,
			Particle = Slot.Data?.GetSubCollection( "m_DebuffModifier" )?.GetStringProperty( "m_strParticleEffect" ),
		} );
	}

	private void Snap( GameObject target )
	{
		if ( !target.IsValid() )
		{
			Done();
			return;
		}

		var at = target.WorldPosition + Vector3.Up * 32f;
		Play( Slot.ImpactParticle, at, Rotation.Identity, false );
		caught.Add( target );
		Hit( target, Property( "BoloProcDamage", 75f ) );
		DeadlockStatus.Apply( target, Trap );

		// On to the next one inside the contract radius of the victim the bolo just tied up.
		if ( leapsLeft <= 0 ) leapsLeft = Math.Max( 0, (int)Property( "BoloBounceCount", 6f ) );
		if ( leapsLeft <= 0 || Next( at ) is not { } next )
		{
			Done();
			return;
		}

		leapsLeft--;
		victim = next;
		leapFrom = at;
		leapTo = next.WorldPosition + Vector3.Up * 32f;
		carry = 0f;
		leapLeft = MathF.Max( (leapTo - leapFrom).Length / MathF.Max( Property( "BoloBounceSpeed", 800f ), 100f ), 0.05f );
		stage = Stage.Leaping;
	}

	// The binding the trap modifier names: the game's root, and a stun on the tier that buys StunsTargets.
	private DeadlockStatusSpec Trap
	{
		get
		{
			var trap = Slot.Data?.GetSubCollection( "m_DebuffModifier" )?.GetSubCollection( "m_TrapModifier" );
			var stuns = Property( "StunsTargets" ) > 0f;
			return new DeadlockStatusSpec
			{
				Attacker = Hero.GameObject,
				Name = trap?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
				Duration = Property( "ImmobilizeDuration", 2f ),
				Root = !stuns,
				Stunned = stuns,
				SlowPercent = Property( "MaxSlow" ),
				DashScalePercent = Property( "MaxGroundDashReduction" ),
				Particle = trap?.GetStringProperty( "m_strParticleEffect" ),
			};
		}
	}

	private string BoloName
		=> Slot.Data?.GetSubCollection( "m_DebuffModifier" )?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key;

	// The nearest enemy hero the bolo has not caught yet, inside the contract radius.
	private GameObject Next( Vector3 from )
	{
		var radius = Property( "BoloContractRadius", 5f * DeadlockHeroData.UnitsPerMeter );
		if ( radius <= 0f ) return null;

		GameObject best = null;
		var closest = radius;
		foreach ( var unit in Hero.Scene.FindInPhysics( new Sphere( from, radius ) ) )
		{
			if ( !unit.IsValid() || unit == Hero.GameObject || Hero.GameObject.IsDescendant( unit ) ) continue;
			if ( unit.GetComponentInParent<Component.IDamageable>() is null || !IsEnemy( unit ) ) continue;
			if ( caught.Contains( unit ) ) continue;

			var distance = (unit.WorldPosition - from).Length;
			if ( distance >= closest ) continue;
			closest = distance;
			best = unit;
		}
		return best;
	}

	private void Hit( GameObject target, float damage )
	{
		if ( damage <= 0f || target.GetComponentInParent<Component.IDamageable>() is not { } receiver ) return;

		damage *= Hero.ResourceDamageScale;
		var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = damage };
		hit.Tags.Add( "ability" );
		DeadlockStatus.ScaleIncoming( target, hit );
		receiver.OnDamage( hit );
		Hero.NotifyAbilityHit( target, damage );
		dealt += damage;
	}

	// The chain is spent: the caster takes back the share the first tier leeches off what the bolos dealt.
	private void Done()
	{
		stage = Stage.Done;
		if ( bolo.IsValid() )
			bolo.Destroy();
		bolo = null;

		var percent = Property( "ReverseLifeLeech" );
		var duration = Property( "ReverseLifeLeechDuration" );
		if ( percent <= 0f || duration <= 0f || dealt <= 0f ) return;

		DeadlockStatus.Apply( Hero.GameObject, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Key + ".leech",
			Duration = duration,
			HealPerSecond = dealt * percent * 0.01f / duration,
			Particle = Slot.Data?.GetSubCollection( "m_DebuffModifier" )?.GetSubCollection( "m_ReverseLeechModifier" )
				?.GetStringProperty( "m_strParticleEffect" ),
		} );
	}

	public override void End()
	{
		if ( bolo.IsValid() )
			bolo.Destroy();
		bolo = null;
		stage = Stage.Done;
		caught.Clear();
	}
}
