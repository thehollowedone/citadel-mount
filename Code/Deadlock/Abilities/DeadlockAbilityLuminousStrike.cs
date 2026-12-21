using System;

namespace Deadlock;

/// <summary>
/// The Unicorn's Luminous Strike (ability_unicorn_luminousstrike): the cast marks a point within AbilityCastRange
/// (25m), warns there for PreExplosionDuration (1.4) with the game's tell particle and warning sound, and then strikes
/// it every ExplosionInterval (0.7) for PostExplosionDuration (0.8) for ImpactDamage (55, spirit-scaled) out to
/// ExplosionRadius (8m), wearing the game's burst and hero-hit particles and its impact and hit cues.
/// </summary>
public sealed class DeadlockAbilityLuminousStrike : DeadlockAbility
{
	private Vector3 at;
	private float warn;
	private float left;
	private float carry;

	public DeadlockAbilityLuminousStrike( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "ImpactDamage" ) <= 0f || Property( "ExplosionRadius" ) <= 0f ) return false;

		var across = (aim.EndPosition - Hero.WorldPosition).WithZ( 0f );
		var reach = Property( "AbilityCastRange", 25f * DeadlockHeroData.UnitsPerMeter );
		at = across.Length > reach && across.Length > 1f ? Hero.WorldPosition + across.Normal * reach : aim.EndPosition;

		warn = Property( "PreExplosionDuration", 1.4f );
		left = Property( "PostExplosionDuration", 0.8f );
		carry = 0f;

		Play( Slot.Data?.GetStringProperty( "m_TellParticle" ), at, Rotation.Identity, false );
		Play( Slot.Data?.GetStringProperty( "m_FluxStrikeCast" ), Hero.WorldPosition, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strTellSound" ), at );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastDelaySound" ) );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( warn > 0f )
		{
			warn -= dt;
			return;
		}

		left -= dt;
		carry -= dt;
		if ( carry <= 0f )
		{
			carry = MathF.Max( Property( "ExplosionInterval", 0.7f ), 0.05f );
			Strike();
		}

		if ( left <= 0f ) Finish();
	}

	private void Strike()
	{
		Play( Slot.Data?.GetStringProperty( "m_ExplodeParticle" ), at, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strExplodeSound" ), at );
		DamageArea( at, Property( "ExplosionRadius", 8f * DeadlockHeroData.UnitsPerMeter ),
			Scaled( "ImpactDamage", Property( "ImpactDamage" ) ) );
		PlaySound( Slot.Data?.GetStringProperty( "m_strHitSound" ), at );
	}
}
