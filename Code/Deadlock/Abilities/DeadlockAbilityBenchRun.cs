namespace Deadlock;

/// <summary>
/// Baba's Bench Run (ability_baba_bench_run): the game's AbilityDuration (10) of BonusMoveSpeed (5m) added to the
/// hero's run, wearing its bench modifier's particle and carrying the resist the modifier registers
/// (StatusResistancePercent 25 on the hero for the run). A melee strike thrown during the run pays the kick's own
/// rider from m_HeavyKickSlowModifier: a heavy kick slows HeavyMeleeSlowPercent (50) for HeavyMeleeSlowDuration (2)
/// and cuts the victim's dash by HeavyMeleeDashSlowPercent (25), and the strike is heard as the kick the entry names
/// (m_strLightKickSound, m_strHeavyKickSound). The run holds MeleeResist (25) on the hero, and a strike thrown during
/// it reaches BonusMeleeRange (2m) further, pays the entry's spirit melee damage (MeleeSpiritDamage 26,
/// HeavyMeleeSpiritDamage 75) and heals MeleeLifestealNonHeroPct (60) of what it dealt a body that is not a hero.
/// </summary>
public sealed class DeadlockAbilityBenchRun : DeadlockAbility
{
	private float left;
	private DeadlockParticleEffect buff;

	public DeadlockAbilityBenchRun( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "BonusMoveSpeed" ) <= 0f || Slot.Duration <= 0f ) return false;

		left = Slot.Duration;
		buff = Play( BuffModifier?.GetStringProperty( "m_strParticleEffect" ), Hero.WorldPosition, Rotation.Identity, true );
		DeadlockStatus.Apply( Hero.GameObject, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = BuffModifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
			Duration = Slot.Duration,
			StatusResistPercent = Property( "StatusResistancePercent" ),
			MeleeResistPercent = Property( "MeleeResist" ),
		} );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		left -= dt;
		if ( left <= 0f ) Finish();
	}

	public override float MoveSpeedBonus => left > 0f ? Property( "BonusMoveSpeed" ) : 0f;

	internal override float MeleeSpiritDamage( bool heavy )
	{
		if ( left <= 0f ) return 0f;
		var property = heavy ? "HeavyMeleeSpiritDamage" : "MeleeSpiritDamage";
		return Scaled( property, Property( property ) );
	}

	internal override float MeleeReachBonus => left > 0f ? Property( "BonusMeleeRange" ) : 0f;

	internal override float MeleeLifestealNonHeroPercent => left > 0f ? Property( "MeleeLifestealNonHeroPct" ) : 0f;

	// The kick's rider, from the slow modifier the bench run's own entry registers the two properties in.
	internal override void OnMeleeHit( GameObject victim, bool heavy )
	{
		if ( left <= 0f || !victim.IsValid() || !IsEnemy( victim ) ) return;

		PlaySound( heavy ? BuffModifier?.GetStringProperty( "m_strHeavyKickSound" )
			: BuffModifier?.GetStringProperty( "m_strLightKickSound" ), victim.WorldPosition );
		if ( !heavy ) return;

		var slow = Property( "HeavyMeleeSlowPercent" );
		var duration = Property( "HeavyMeleeSlowDuration" );
		if ( slow <= 0f || duration <= 0f ) return;

		DeadlockStatus.Apply( victim, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = KickModifier?.GetStringProperty( "_my_subclass_name", Slot.Key + ".kick" ) ?? Slot.Key + ".kick",
			Duration = duration,
			SlowPercent = slow,
			DashScalePercent = Property( "HeavyMeleeDashSlowPercent" ),
		} );
	}

	public override void End()
	{
		DeadlockHero.StopEffect( ref buff );
		PlaySound( BuffModifier?.GetStringProperty( "m_sExpiredSound" ) );
		left = 0f;
	}

	private KVObject BuffModifier => Slot.Data?.GetSubCollection( "m_BenchRunModifier" );

	private KVObject KickModifier => BuffModifier?.GetSubCollection( "m_HeavyKickSlowModifier" );
}
