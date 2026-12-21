namespace Deadlock;

/// <summary>
/// Synth's Pulse (synth_pulse): the game's AbilityChannelTime (1.5) of wind-up that ends in one shockwave -
/// Damage (65, spirit-scaled) to everything within Radius (12m) around the hero. The pulse's FallSpeedMax rides the
/// victim's own fall behaviour, which a status doesn't carry.
/// </summary>
public sealed class DeadlockAbilitySynthPulse : DeadlockAbilityChannel
{
	private float elapsed;
	private DeadlockParticleEffect ring;

	public DeadlockAbilitySynthPulse( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override float ChannelTime => Property( "AbilityChannelTime", 1.5f );

	protected override bool Begin( SceneTraceResult aim )
	{
		if ( Property( "Radius" ) <= 0f || Property( "Damage" ) <= 0f ) return false;

		elapsed = 0f;
		// The entry's own telegraph ring marks the radius through the wind-up (pocket_satchel_ring_telegraph), so
		// the 1.5s before the shockwave shows what it will reach.
		ring = Play( Slot.Data?.GetStringProperty( "m_RadiusParticle" ), Hero.WorldPosition, Rotation.Identity, true );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	protected override void ChannelTick( float dt )
	{
		elapsed += dt;

		// The shockwave is the end of the channel: the channel's own last tick is the one whose step reaches its
		// duration, since the base stops calling this once the time is up.
		if ( elapsed + dt < ChannelTime ) return;

		DeadlockHero.StopEffect( ref ring );
		Play( Slot.Data?.GetStringProperty( "m_AoEParticle" ), Hero.WorldPosition, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strExpireSound" ) );
		DamageArea( Hero.WorldPosition, Property( "Radius", 12f * DeadlockHeroData.UnitsPerMeter ),
			Scaled( "Damage", Property( "Damage" ) ) );
		Finish();
	}

	public override void End() => DeadlockHero.StopEffect( ref ring );
}
