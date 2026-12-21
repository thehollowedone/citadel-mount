namespace Deadlock;

/// <summary>
/// Nano's Shadow Pulse (ability_nano_shadow_pulse): the game's AbilityChannelTime (3) in the air that ends in one
/// pulse for Damage (150, spirit-scaled) to everything within Radius (7.5m). The channel's own air drag and its
/// airborne movement (ZAcceleration 800, AirDrag 4) belong to the hero's movement, which this cast doesn't claim.
/// </summary>
public sealed class DeadlockAbilityShadowPulse : DeadlockAbilityChannel
{
	private float elapsed;
	private DeadlockParticleEffect channel;

	public DeadlockAbilityShadowPulse( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override float ChannelTime => Property( "AbilityChannelTime", 3f );

	protected override bool Begin( SceneTraceResult aim )
	{
		if ( Property( "Radius" ) <= 0f || Property( "Damage" ) <= 0f ) return false;

		elapsed = 0f;
		channel = Play( Slot.Data?.GetStringProperty( "m_ChannelParticle" ), Hero.WorldPosition, Rotation.Identity, true );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	protected override void ChannelTick( float dt )
	{
		elapsed += dt;

		// The pulse is the end of the channel: the channel's own last tick is the one whose step reaches its
		// duration, since the base stops calling this once the time is up.
		if ( elapsed + dt < ChannelTime ) return;

		Play( Slot.Data?.GetStringProperty( "m_AoEParticle" ), Hero.WorldPosition, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strExpireSound" ) );
		DamageArea( Hero.WorldPosition, Property( "Radius", 7.5f * DeadlockHeroData.UnitsPerMeter ),
			Scaled( "Damage", Property( "Damage" ) ) );
		Finish();
	}

	public override void End() => DeadlockHero.StopEffect( ref channel );
}
