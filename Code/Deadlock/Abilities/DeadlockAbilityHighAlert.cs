namespace Deadlock;

/// <summary>
/// Warden's High Alert (ability_warden_high_alert): the game's AbilityDuration (5) of MoveSpeedBonusPct (20) off the
/// hero's run speed and its CombatBarrier (125, spirit-scaled at 0.8) ahead of his health, both on the buff modifier
/// the entry's own m_vecAutoRegisterModifierValueFromAbilityPropertyName names, wearing that modifier's particle.
/// </summary>
public sealed class DeadlockAbilityHighAlert : DeadlockAbility
{
	private float left;
	private DeadlockParticleEffect buff;

	public DeadlockAbilityHighAlert( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "MoveSpeedBonusPct" ) <= 0f || Slot.Duration <= 0f ) return false;

		left = Slot.Duration;
		buff = Play( BuffModifier?.GetStringProperty( "m_BuffParticle" ), Hero.WorldPosition, Rotation.Identity, true );
		DeadlockStatus.Apply( Hero.GameObject, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = BuffModifier?.GetStringProperty( "_my_subclass_name" ) ?? Slot.Key,
			Duration = left,
			Barrier = Scaled( "CombatBarrier", Property( "CombatBarrier", 125f ) ),
		} );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		left -= dt;
		if ( left <= 0f ) Finish();
	}

	public override float MoveSpeedBonus => left > 0f ? Hero.Data.MaxMoveSpeed * Property( "MoveSpeedBonusPct" ) * 0.01f : 0f;

	public override void End()
	{
		DeadlockHero.StopEffect( ref buff );
		PlaySound( BuffModifier?.GetStringProperty( "m_sExpiredSound" ) );
		left = 0f;
	}

	private KVObject BuffModifier => Slot.Data?.GetSubCollection( "m_BuffModifier" );
}
