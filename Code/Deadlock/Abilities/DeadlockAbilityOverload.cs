using System;

namespace Deadlock;

/// <summary>
/// Wrecker's Overload (citadel_ability_wrecker_garbage_suck): a channel of AbilityChannelTime (3) around the caster
/// that slows every enemy inside GarbageRadius (12m) by SlowPercent (40), and pays their damage when it ends -
/// BaseDamage (75, spirit-scaled at 0.93) plus DamagePerSecond (100, spirit-scaled at 2.604) for every second held -
/// so a press that stops the channel early pays for the time it ran. The channel cannot move the caster
/// (ChannelMoveSpeed 0), and the field holds the aura's own particle while the entry's ambient loop runs. The
/// entry's Speed, TossSpeed, TossAngle, CameraDistance and its air numbers belong to the flying-copy version its
/// AnimGraph parameter and cast sound still name (b_WreckerTeleport, Wrecker.Teleport.Cast); the shipped description
/// is the area, and it names no pull and no flight.
/// </summary>
public sealed class DeadlockAbilityOverload : DeadlockAbilityChannel
{
	private float held;
	private float carry;
	private DeadlockParticleEffect field;
	private DeadlockSoundVoice hum;

	public DeadlockAbilityOverload( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override float ChannelTime => Property( "AbilityChannelTime", 3f );

	// The entry does not set CANNOT_CANCEL_DURING_CHANNEL: its key stops the channel where it stands.
	internal override bool TakesRepeat => !Finished;

	protected override bool Begin( SceneTraceResult aim )
	{
		if ( Property( "GarbageRadius" ) <= 0f ) return false;

		held = 0f;
		carry = 0f;
		field = Play( Aura?.GetStringProperty( "m_AlliedParticle" ), Hero.WorldPosition, Rotation.Identity, true );
		hum = Loop( Aura?.GetStringProperty( "m_sAmbientLoopingSound" ) );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	protected override void ChannelTick( float dt )
	{
		held += dt;

		carry -= dt;
		if ( carry <= 0f )
		{
			carry = 0.25f;
			Slow();
		}

		// The channel's own last step is the one the base stops before: pay here rather than at the press that ends it.
		if ( held + dt >= ChannelTime )
			Burst();
	}

	internal override bool Repeat( SceneTraceResult aim )
	{
		Burst();
		return true;
	}

	private void Slow()
	{
		StatusArea( Hero.WorldPosition, Property( "GarbageRadius", 12f * DeadlockHeroData.UnitsPerMeter ), new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Aura?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
			Duration = 0.4f,
			SlowPercent = Property( "SlowPercent" ),
			Particle = Aura?.GetSubCollection( "m_modifierProvidedByAura" )?.GetStringProperty( "m_strParticleStatusEffect" ),
		} );
	}

	private void Burst()
	{
		if ( Finished ) return;

		var damage = Scaled( "BaseDamage", Property( "BaseDamage" ) ) +
			Scaled( "DamagePerSecond", Property( "DamagePerSecond" ) ) * MathF.Max( 0f, MathF.Min( held, ChannelTime ) );
		Play( Aura?.GetStringProperty( "m_FinishParticle" ), Hero.WorldPosition, Rotation.Identity, false );
		PlaySound( Aura?.GetStringProperty( "m_sExpiredSound" ) );
		DamageArea( Hero.WorldPosition, Property( "GarbageRadius", 12f * DeadlockHeroData.UnitsPerMeter ), damage );
		Finish();
	}

	public override void End()
	{
		DeadlockHero.StopEffect( ref field );
		hum?.Stop();
		hum = null;
	}

	private KVObject Aura => Slot.Data?.GetSubCollection( "m_GarbageAuraModifier" );
}
