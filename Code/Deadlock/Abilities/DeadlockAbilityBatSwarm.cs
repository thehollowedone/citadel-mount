using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// The Vampirebat's Nox Nostra (ability_vampirebat_batswarm): after the game's AbilityCastDelay (0.5) of channelling,
/// BatCount (75) bats burst at everything in the targeting cone (20) out to AbilityCastRange (40m), up to
/// AbilityUnitTargetLimit (12) of them. Each target meets its share of the bats for Damage (4.6, spirit-scaled) a
/// bat and wears the game's own victim effect while GroundAccelerationPercentage (-80) is taken off its movement
/// for DebuffDuration (1.25). The silence the game's bats also leave is a modifier state the status host doesn't
/// carry; the slow is what they leave here.
/// </summary>
public sealed class DeadlockAbilityBatSwarm : DeadlockAbility
{
	private float windup;
	private bool released;
	private DeadlockParticleEffect channel;

	public DeadlockAbilityBatSwarm( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	// The entry names a unit with an assist cone, but the swarm is centred on the caster: no body to require.
	internal override bool TargetsUnit => false;

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "BatCount", 75f ) <= 0f || Scaled( "Damage", Property( "Damage" ) ) <= 0f ) return false;

		windup = Property( "AbilityCastDelay", 0.5f );
		released = false;
		channel = Play( Slot.Data?.GetStringProperty( "m_BatSwarmChannelParticle" ), Hero.WorldPosition,
			Hero.WorldRotation, true );
		Loop( Slot.Data?.GetStringProperty( "m_strChannelLoopSound" ), Hero.WorldPosition );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastDelaySound" ) );
		// The entry's channel mask (SHOOTING_DISABLED, DASH_DISABLED, AIR_JUMPS_DISABLED) rides the wind-up.
		HoldCastStates( "m_bitsChannelEnabledStateMask", windup );
		Hero.Trigger( Slot.CastAction );

		if ( windup <= 0f ) Release();
		return true;
	}

	public override void Tick( float dt )
	{
		if ( released || Hero.KnockedOut )
		{
			Finish();
			return;
		}

		windup -= dt;
		if ( windup > 0f ) return;
		Release();
	}

	public override void End()
	{
		DeadlockHero.StopEffect( ref channel );
		PlaySound( Slot.Data?.GetStringProperty( "m_strChannelEndSound" ) );
	}

	/// <summary>The swarm lets go: the cone's targets each take their bats.</summary>
	private void Release()
	{
		released = true;

		var caught = ConeTargets( Hero.EyeAngles.yaw, Slot.Data?.GetFloatProperty( "m_flTargetingConeAngle", 20f ) ?? 20f,
			Property( "AbilityCastRange", 40f * DeadlockHeroData.UnitsPerMeter ), (int)Property( "AbilityUnitTargetLimit", 12f ) );
		if ( caught.Count > 0 )
		{
			var bats = MathF.Max( 1f, Property( "BatCount", 75f ) );
			var each = Scaled( "Damage", Property( "Damage" ) ) * MathF.Max( 1f, MathF.Floor( bats / caught.Count ) );
			var status = Debuff;

			foreach ( var target in caught )
			{
				var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = each };
				hit.Tags.Add( "ability" );
				DeadlockStatus.ScaleIncoming( target, hit );
				target.GetComponentInParent<Component.IDamageable>().OnDamage( hit );
				DeadlockStatus.Apply( target, status );

				Play( Slot.Data?.GetStringProperty( "m_ExplodeParticle" ) ?? Slot.ImpactParticle, target.WorldPosition,
					Rotation.Identity, false );
				PlaySound( Slot.Data?.GetStringProperty( "m_strBulletImpactSound" ), target.WorldPosition );
			}
		}

		Finish();
	}

	private DeadlockStatusSpec Debuff => new()
	{
		Attacker = Hero.GameObject,
		Name = DebuffModifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
		Duration = Property( "DebuffDuration", 1.25f ),
		SlowPercent = -Property( "GroundAccelerationPercentage", -80f ),
		Particle = DebuffModifier?.GetStringProperty( "m_ExplodeParticle" ),
	};

	private KVObject DebuffModifier => Slot.Data?.GetSubCollection( "m_DebuffModifier" );
}
