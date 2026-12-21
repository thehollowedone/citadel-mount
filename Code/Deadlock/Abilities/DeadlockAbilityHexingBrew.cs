namespace Deadlock;

/// <summary>
/// Baba's Hexing Brew (ability_baba_hexing_brew): the game's AbilityChannelTime (1) of brewing and then the hex
/// lands where the cast aimed, within its AbilityCastRange (12m): everything within Radius (6m) burns for
/// DamagePerSecond (12, spirit-scaled) over BurnDuration (8) on the brew's own half-second tick, and every hero of
/// the caster's side standing there gains the brew's barrier (CombatBarrier 90, spirit-scaled at 0.7) for
/// BarrierDuration (8). The silence its enemies take for SilenceDuration (2.75) rides a modifier state this
/// package's statuses don't carry.
/// </summary>
public sealed class DeadlockAbilityHexingBrew : DeadlockAbilityChannel
{
	private Vector3 center;
	private float elapsed;
	private DeadlockParticleEffect fuse;

	public DeadlockAbilityHexingBrew( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override float ChannelTime => Property( "AbilityChannelTime", 1f );

	protected override bool Begin( SceneTraceResult aim )
	{
		if ( Property( "Radius" ) <= 0f || Property( "DamagePerSecond" ) <= 0f ) return false;

		var across = (aim.EndPosition - Hero.WorldPosition).WithZ( 0f );
		var range = Property( "AbilityCastRange", 12f * DeadlockHeroData.UnitsPerMeter );
		center = across.Length > range && across.Length > 1f ? Hero.WorldPosition + across.Normal * range : aim.EndPosition;
		elapsed = 0f;
		fuse = Play( Slot.Data?.GetStringProperty( "m_FuseParticle" ), Hero.WorldPosition, Rotation.Identity, true );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	protected override void ChannelTick( float dt )
	{
		elapsed += dt;

		// The hex lands as the brew finishes: the channel's own last tick is the one whose step reaches its
		// duration, since the base stops calling this once the time is up.
		if ( elapsed + dt < ChannelTime ) return;

		Play( Slot.Data?.GetStringProperty( "m_DetonateFireParticle" ), center, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_DetonateSound" ), center );
		StatusArea( center, Property( "Radius", 6f * DeadlockHeroData.UnitsPerMeter ), Burn );
		GrantBarrier();
		Finish();
	}

	// The brew's allies' half: the barrier its own modifier carries, on every friendly hero standing in the radius,
	// the caster included.
	private void GrantBarrier()
	{
		var radius = Property( "Radius", 6f * DeadlockHeroData.UnitsPerMeter );
		var barrier = Scaled( "CombatBarrier", Property( "CombatBarrier", 90f ) );
		var duration = Property( "BarrierDuration", 8f );
		if ( radius <= 0f || barrier <= 0f || duration <= 0f ) return;

		var modifier = Slot.Data?.GetSubCollection( "m_BarrierModifier" );
		foreach ( var target in Hero.Scene.FindInPhysics( new Sphere( center, radius ) ) )
		{
			if ( target.GetComponentInParent<DeadlockHero>() is not { Active: true, KnockedOut: false } ally ) continue;
			if ( ally.SpawnTeam != Hero.SpawnTeam ) continue;

			DeadlockStatus.Apply( ally.GameObject, new DeadlockStatusSpec
			{
				Attacker = Hero.GameObject,
				Name = modifier?.GetStringProperty( "_my_subclass_name" ) ?? Slot.Key,
				Duration = duration,
				Barrier = barrier,
			} );
		}
	}

	public override void End() => DeadlockHero.StopEffect( ref fuse );

	private DeadlockStatusSpec Burn => new()
	{
		Attacker = Hero.GameObject,
		Name = Fire?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
		Duration = Property( "BurnDuration", 8f ),
		DamagePerSecond = Scaled( "DamagePerSecond", Property( "DamagePerSecond" ) ),
		TickInterval = Fire?.GetFloatProperty( "m_flTickInterval", 0.5f ) ?? 0.5f,
		Particle = Fire?.GetStringProperty( "m_FireParticle" ),
	};

	private KVObject Fire => Slot.Data?.GetSubCollection( "m_FireModifier" );
}
