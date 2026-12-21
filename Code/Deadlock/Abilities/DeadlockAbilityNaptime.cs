using System;

namespace Deadlock;

/// <summary>
/// The Familiar's Naptime (ability_familiar_ability01): a cone (TargetingConeAngle 35) out to AbilityCastRange (24m)
/// is held for AbilityChannelTime (1.9) under the game's own cone and channel cues, and everything caught in it falls
/// asleep for SleepDuration (4) - asleep is held here, the game's own state - then wakes slowed MoveSpeedAndDashSlowPct
/// (20). The game wakes its sleepers early on SleepDamageThreshold (100, spirit-scaled) worth of hits and pays
/// AwakeDamage (120) to whatever wakes them; nothing here reports what hits a sleeping body, so sleep runs its length.
/// </summary>
public sealed class DeadlockAbilityNaptime : DeadlockAbilityChannel
{
	private DeadlockParticleEffect cone;
	private float elapsed;

	public DeadlockAbilityNaptime( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override float ChannelTime => Property( "AbilityChannelTime", 1.9f );

	protected override bool Begin( SceneTraceResult aim )
	{
		if ( Slot.Range <= 0f && Property( "AbilityCastRange" ) <= 0f ) return false;

		elapsed = 0f;
		cone = Play( Slot.Data?.GetStringProperty( "m_BeamParticle" ), Hero.WorldPosition, Rotation.FromYaw( Hero.EyeAngles.yaw ), true );
		PlaySound( Slot.Data?.GetStringProperty( "m_strChannelSound" ) );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastDelaySound" ) );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	protected override void ChannelTick( float dt )
	{
		elapsed += dt;
		if ( elapsed + dt < ChannelTime ) return;

		var facing = Hero.EyeAngles.yaw;
		var caught = ConeTargets( facing, DataFloat( "m_flTargetingConeAngle", 35f ),
			Property( "AbilityCastRange", 24f * DeadlockHeroData.UnitsPerMeter ) );

		var sleep = new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Key,
			Duration = MathF.Max( Property( "SleepDuration", 4f ), Property( "MinSleepTime", 0.5f ) ),
			Stunned = true,
			SlowPercent = Property( "MoveSpeedAndDashSlowPct", 20f ),
			Particle = Slot.Data?.GetStringProperty( "m_TargetDebuffParticle" ),
		};

		foreach ( var target in caught )
		{
			DeadlockStatus.Apply( target, sleep );
			Play( Slot.Data?.GetStringProperty( "m_TargetDebuffParticle" ), target.WorldPosition, Rotation.Identity, false );
		}

		Play( Slot.Data?.GetStringProperty( "m_ExplosionParticle" ), Hero.WorldPosition, Rotation.FromYaw( facing ), false );
		PlaySound( Slot.Data?.GetStringProperty( "m_SleepHitSound" ) );
		Finish();
	}

	public override void End() => DeadlockHero.StopEffect( ref cone );

	/// <summary>A number the ability keeps outside its properties, as the game writes it on the ability itself.</summary>
	private float DataFloat( string name, float fallback ) => Slot.Data?.GetFloatProperty( name, fallback ) ?? fallback;

}
