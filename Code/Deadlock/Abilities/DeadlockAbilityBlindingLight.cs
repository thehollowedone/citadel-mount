namespace Deadlock;

/// <summary>
/// Bookworm's Blinding Light (ability_bookworm_aoemagic): a light set down at the aim, within AbilityCastRange
/// (30m), that goes off after DetonationDelay (1.25) for Damage (90, spirit-scaled) in its Radius (7.5m), slowing
/// what it catches by SlowPercent (36) for SlowDuration (0.5) and rooting it for ImmobilizeDuration (1). The game's
/// tech-armor shred on the victims rides modifier stats this package's statuses don't reach.
/// </summary>
public sealed class DeadlockAbilityBlindingLight : DeadlockAbility
{
	private Vector3 center;
	private float pending;

	public DeadlockAbilityBlindingLight( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		var radius = Property( "Radius" );
		if ( radius <= 0f || Property( "Damage" ) <= 0f ) return false;

		// The game sets the light down within the cast's own reach of the hero.
		var across = (aim.EndPosition - Hero.WorldPosition).WithZ( 0f );
		var range = Property( "AbilityCastRange", radius );
		center = across.Length > range && across.Length > 1f ? Hero.WorldPosition + across.Normal * range : aim.EndPosition;
		pending = Property( "DetonationDelay", 1.25f );
		PlaySound( Area?.GetStringProperty( "m_sStartSound" ), center );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		pending -= dt;
		if ( pending > 0f ) return;

		var radius = Property( "Radius" );
		var height = Property( "Height" );
		DamageArea( center, radius, Scaled( "Damage", Property( "Damage" ) ), height, Root );
		StatusArea( center, radius, Slow, height );
		Finish();
	}

	private KVObject Area => Slot.Data?.GetSubCollection( "m_AreaModifier" );

	private DeadlockStatusSpec Root => new()
	{
		Attacker = Hero.GameObject,
		Name = Area?.GetSubCollection( "m_RootModifier" )?.GetStringProperty( "_my_subclass_name", Slot.Key + ".root" ) ?? Slot.Key + ".root",
		Duration = Property( "ImmobilizeDuration" ),
		Root = true,
		Particle = Area?.GetSubCollection( "m_RootModifier" )?.GetStringProperty( "m_strParticleEffect" ),
	};

	private DeadlockStatusSpec Slow => new()
	{
		Attacker = Hero.GameObject,
		Name = Area?.GetSubCollection( "m_SlowModifier" )?.GetStringProperty( "_my_subclass_name", Slot.Key + ".slow" ) ?? Slot.Key + ".slow",
		Duration = Property( "SlowDuration" ),
		SlowPercent = Property( "SlowPercent" ),
		Particle = Area?.GetSubCollection( "m_SlowModifier" )?.GetStringProperty( "m_strParticleEffect" ),
	};
}
