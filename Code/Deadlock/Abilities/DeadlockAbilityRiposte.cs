using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// The Fencer's Riposte (ability_fencer_riposte): a parry held for AbilityChannelTime (0.8), its window ParryWindow
/// (0.3) from the cast. A hit that lands on the Fencer inside the window turns the parry into the counterattack: the
/// Fencer dashes to the nearest enemy in front and slashes it for Damage (100, spirit-scaled), slowed SlowPercent (50)
/// for SlowDuration (2), wearing the riposte's dash and parried particles and its own parry, dash and impact cues. The
/// game reflects the bullet that was parried; nothing here reports what hit the hero, so the counter goes to the
/// nearest enemy in the aim instead.
/// </summary>
public sealed class DeadlockAbilityRiposte : DeadlockAbility
{
	private float time;
	private float health;
	private bool countered;
	private DeadlockParticleEffect stance;

	public DeadlockAbilityRiposte( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "Damage" ) <= 0f ) return false;

		time = 0f;
		health = Hero.Health;
		countered = false;
		stance = Play( Slot.Data?.GetSubCollection( "m_AutoChannelModifier" )?.GetStringProperty( "m_strParticleEffect" ),
			Hero.WorldPosition, Rotation.FromYaw( Hero.EyeAngles.yaw ), true );
		PlaySound( Slot.Data?.GetStringProperty( "m_strChannelSound" ) );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		time += dt;

		// A hit inside the parry window turns the stance into the counterattack.
		if ( !countered && time <= Property( "ParryWindow", 0.3f ) && Hero.Health < health )
		{
			countered = true;
			Counter();
		}

		if ( countered || time >= Property( "AbilityChannelTime", 0.8f ) )
			Finish();
	}

	private void Counter()
	{
		PlaySound( Slot.Data?.GetStringProperty( "m_strStartParry" ) );

		var facing = Hero.EyeAngles.yaw;
		var caught = ConeTargets( facing, 180f, Property( "AbilityCastRange", 35f * DeadlockHeroData.UnitsPerMeter ), 1 );
		if ( caught.Count == 0 )
		{
			// Nothing in front to answer: the parry still turns, the counter lands on nothing.
			Play( Slot.Data?.GetStringProperty( "m_RiposteParriedParticle" ), Hero.WorldPosition, Rotation.FromYaw( facing ), false );
			return;
		}

		var victim = caught[0];
		var at = victim.WorldPosition;
		Play( Slot.Data?.GetStringProperty( "m_RiposteDashParticle" ), Hero.WorldPosition, Rotation.FromYaw( facing ), false );
		Play( Slot.Data?.GetStringProperty( "m_RiposteParriedParticle" ), at, Rotation.FromYaw( facing ), false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strDashStart" ) );
		PlaySound( Slot.Data?.GetStringProperty( "m_strStunImpactSound" ), at );

		var status = new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Key,
			Duration = Property( "SlowDuration", 2f ),
			SlowPercent = Property( "SlowPercent", 50f ),
		};
		DamageArea( at, Property( "SlashRadius", 6f * DeadlockHeroData.UnitsPerMeter ) * 0.5f,
			Scaled( "Damage", Property( "Damage" ) ), 0f, status );
	}

	public override void End()
	{
		DeadlockHero.StopEffect( ref stance );
		time = 0f;
		countered = false;
	}
}
