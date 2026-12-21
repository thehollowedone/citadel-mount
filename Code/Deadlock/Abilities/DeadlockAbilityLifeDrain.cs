using System;

namespace Deadlock;

/// <summary>
/// Ghost's Life Drain (ability_life_drain): a channel of AbilityDuration (2.5) on one enemy in AbilityCastRange
/// (18m) that takes LifeDrainPerSecond (24, spirit-scaled) off them, slowed by MoveSpeedReduction (32), and gives
/// the caster LifeDrainHealthMult (100%) of what it drains. The drain re-applies on TickRate (0.1) so a broken
/// channel stops it at once; the game's silence on the victim rides a modifier state this package doesn't carry.
/// </summary>
public sealed class DeadlockAbilityLifeDrain : DeadlockAbilityChannel
{
	private GameObject victim;
	private float carry;
	private DeadlockParticleEffect beam;

	public DeadlockAbilityLifeDrain( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override float ChannelTime => Property( "AbilityDuration", 2.5f );

	protected override bool Begin( SceneTraceResult aim )
	{
		if ( Property( "LifeDrainPerSecond" ) <= 0f ) return false;
		if ( !aim.Hit || !aim.GameObject.IsValid() || aim.GameObject.GetComponentInParent<Component.IDamageable>() is null ) return false;
		if ( !IsEnemy( aim.GameObject ) ) return false;
		if ( aim.EndPosition.Distance( Hero.WorldPosition ) > Property( "AbilityCastRange", 18f * DeadlockHeroData.UnitsPerMeter ) ) return false;

		victim = aim.GameObject;
		carry = 0f;
		beam = Play( Modifier?.GetStringProperty( "m_DrainParticle" ), victim.WorldPosition, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastDelaySound" ) );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	protected override void ChannelTick( float dt )
	{
		if ( !victim.IsValid() || !victim.Active )
		{
			Finish();
			return;
		}

		carry -= dt;
		if ( carry > 0f ) return;
		carry = MathF.Max( Property( "TickRate", 0.1f ), 0.05f );

		var drained = Scaled( "LifeDrainPerSecond", Property( "LifeDrainPerSecond" ) ) * carry;
		DeadlockStatus.Apply( victim, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Modifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
			Duration = carry * 1.5f,
			DamagePerSecond = Scaled( "LifeDrainPerSecond", Property( "LifeDrainPerSecond" ) ),
			SlowPercent = Property( "MoveSpeedReduction" ),
			TickInterval = carry,
			Particle = Modifier?.GetStringProperty( "m_strParticleStatusEffect" ),
		} );
		Hero.Heal( drained * Property( "LifeDrainHealthMult", 100f ) * 0.01f );
	}

	public override void End() => DeadlockHero.StopEffect( ref beam );

	private KVObject Modifier => Slot.Data?.GetSubCollection( "m_LifeDrainTargetModifier" );
}
