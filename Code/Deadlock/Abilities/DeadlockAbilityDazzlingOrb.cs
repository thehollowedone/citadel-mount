using System;

namespace Deadlock;

/// <summary>
/// The Unicorn's Dazzling Orb (ability_unicorn_dazzlingorb): after AbilityCastDelay (0.75) of charge, the orb leaves
/// the caster and bounces between enemies, up to MaxBounces (8) of them, each within BounceRadius (15m) of the last,
/// for Damage (125, spirit-scaled) and SlowPercent (28) for SlowDuration (1.5). The game holds the caster while the orb
/// is out; that hold rides a channel this package doesn't model for a thrown orb, so the cast ends with the orb's last
/// bounce, and a cast with no enemy in the orb's reach is refused.
/// </summary>
public sealed class DeadlockAbilityDazzlingOrb : DeadlockAbility
{
	private GameObject orb;
	private GameObject target;
	private float charge;
	private int bounces;
	private DeadlockParticleEffect chargeEffect;
	private DeadlockParticleEffect trail;

	public DeadlockAbilityDazzlingOrb( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "Damage" ) <= 0f ) return false;

		target = Next( Hero.WorldPosition );
		if ( target is null ) return false;

		orb = new GameObject( true, "Dazzling Orb" );
		orb.WorldPosition = Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.6f);
		charge = Property( "AbilityCastDelay", 0.75f );
		bounces = 0;

		chargeEffect = Play( Slot.Data?.GetStringProperty( "m_ChargeParticle" ), Hero.WorldPosition, Rotation.Identity, true );
		trail = Play( ThrowTracer, orb.WorldPosition, Rotation.Identity, false, parent: orb );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( !orb.IsValid() )
		{
			Finish();
			return;
		}

		if ( charge > 0f )
		{
			charge -= dt;
			return;
		}

		if ( !target.IsValid() || !target.Active )
		{
			target = Next( orb.WorldPosition );
			if ( target is null )
			{
				Finish();
				return;
			}
		}

		var toward = target.WorldPosition + Vector3.Up * 32f;
		var step = ThrowSpeed * dt;
		var gap = (toward - orb.WorldPosition).Length;
		if ( gap > step )
		{
			orb.WorldPosition += (toward - orb.WorldPosition).Normal * step;
			return;
		}

		orb.WorldPosition = toward;
		Strike( target );
		bounces++;
		if ( bounces >= Math.Max( 1, (int)Property( "MaxBounces", 8f ) ) )
		{
			Finish();
			return;
		}

		// The next bounce leaves from where this one landed, never back onto the one it just struck.
		var struck = target;
		target = null;
		var next = Next( orb.WorldPosition );
		if ( next is null || next == struck )
		{
			Finish();
			return;
		}

		target = next;
	}

	private void Strike( GameObject unit )
	{
		var hit = new DamageInfo { Attacker = Hero.GameObject, Position = unit.WorldPosition, Damage = Scaled( "Damage", Property( "Damage" ) ) };
		hit.Tags.Add( "ability" );
		DeadlockStatus.ScaleIncoming( unit, hit );
		unit.GetComponentInParent<Component.IDamageable>()?.OnDamage( hit );
		DeadlockStatus.Apply( unit, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Key,
			Duration = Property( "SlowDuration", 1.5f ),
			SlowPercent = Property( "SlowPercent", 28f ),
		} );
		Play( Slot.ImpactParticle, unit.WorldPosition, Rotation.Identity, false );
	}

	/// <summary>The next enemy the orb can reach, nearest to where it is now, never the one it just struck.</summary>
	private GameObject Next( Vector3 from )
	{
		GameObject best = null;
		var closest = Property( "BounceRadius", 15f * DeadlockHeroData.UnitsPerMeter );
		foreach ( var unit in Hero.Scene.FindInPhysics( new Sphere( from, closest ) ) )
		{
			if ( !unit.IsValid() || unit == Hero.GameObject || Hero.GameObject.IsDescendant( unit ) ) continue;
			if ( unit.GetComponentInParent<Component.IDamageable>() is null ) continue;
			if ( !IsEnemy( unit ) || unit == target ) continue;

			var distance = (unit.WorldPosition - from).Length;
			if ( distance >= closest ) continue;
			closest = distance;
			best = unit;
		}
		return best;
	}

	private float ThrowSpeed
		=> Slot.Data?.GetSubCollection( "m_mapWeaponInfos" )?.GetSubCollection( "primary" )?.GetFloatProperty( "m_flBulletSpeed", 2000f ) ?? 2000f;

	private string ThrowTracer
		=> Slot.Data?.GetSubCollection( "m_mapWeaponInfos" )?.GetSubCollection( "primary" )?.GetStringProperty( "m_szBulletTravelTracerParticle" );

	public override void End()
	{
		DeadlockHero.StopEffect( ref chargeEffect );
		DeadlockHero.StopEffect( ref trail );
		if ( orb.IsValid() ) orb.Destroy();
		orb = null;
		target = null;
		bounces = 0;
	}
}
