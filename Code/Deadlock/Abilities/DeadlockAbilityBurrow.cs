using System;

namespace Deadlock;

/// <summary>
/// Mo &amp; Krill's Burrow (ability_burrow): the hero stays under for AbilityChannelTime (5s), running BonusMoveSpeed
/// (5 m/s) faster and wearing the burrow modifier's TechResist (30) and BulletResist (60), and grinds everything in
/// Radius (5.5m) for DPS (65, spirit-scaled) every TickRate (0.1). The spin it comes up with (SpinSlowPercent 8)
/// rides a modifier this package's statuses don't carry.
/// </summary>
public sealed class DeadlockAbilityBurrow : DeadlockAbilityChannel
{
	private float tickCarry;
	private DeadlockParticleEffect dust;
	private DeadlockParticleEffect ground;

	public DeadlockAbilityBurrow( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override float ChannelTime => Property( "AbilityChannelTime", 5f );

	public override float MoveSpeedBonus => base.MoveSpeedBonus + Property( "BonusMoveSpeed" );

	protected override bool Begin( SceneTraceResult aim )
	{
		if ( Property( "DPS" ) <= 0f || Property( "Radius" ) <= 0f ) return false;

		tickCarry = 0f;
		dust = Play( Slot.Data?.GetSubCollection( "m_BurrowModifier" )?.GetStringProperty( "m_BurrowPlayerParticle" ),
			Hero.WorldPosition, Rotation.Identity, true );
		// The dirt it goes under wears the entry's own start art at the point it dived, and the in-ground art where
		// the ground was broken for the length of the channel (digger_burrow_start, digger_burrow_channel).
		Play( Slot.Data?.GetStringProperty( "m_BurrowStartParticle" ), Hero.WorldPosition, Rotation.Identity, false );
		ground = Play( Slot.Data?.GetStringProperty( "m_BurrowInGroundParticle" ), Hero.WorldPosition, Rotation.Identity, true );
		PlaySound( Slot.Data?.GetSubCollection( "m_BurrowModifier" )?.GetStringProperty( "m_sStartSound" ) );
		DeadlockStatus.Apply( Hero.GameObject, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Data?.GetSubCollection( "m_BurrowModifier" )?.GetStringProperty( "_my_subclass_name" ) ?? Slot.Key,
			Duration = ChannelTime,
			TechResistPercent = Property( "TechResist", 30f ),
			BulletDamageTakenPercent = -Property( "BulletResist", 60f ),
		} );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	protected override void ChannelTick( float dt )
	{
		tickCarry -= dt;
		if ( tickCarry > 0f ) return;
		tickCarry = MathF.Max( Property( "TickRate", 0.1f ), 0.05f );

		DamageArea( Hero.WorldPosition, Property( "Radius", 5.5f * DeadlockHeroData.UnitsPerMeter ),
			Scaled( "DPS", Property( "DPS" ) ) * tickCarry );
	}

	public override void End()
	{
		DeadlockHero.StopEffect( ref dust );
		DeadlockHero.StopEffect( ref ground );
		// It comes up where it went down, wearing the entry's own end art.
		Play( Slot.Data?.GetStringProperty( "m_BurrowEndParticle" ), Hero.WorldPosition, Rotation.Identity, false );
	}
}
