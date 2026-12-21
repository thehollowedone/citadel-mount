using System;

namespace Deadlock;

/// <summary>
/// Mo &amp; Krill's Combo (ability_ult_combo): a channel of AbilityChannelTime (2.4) on one enemy hero in the
/// targeting cone (120) within AbilityCastRange (4m) that is grabbed, held in front of Krill and hit for DPS (35,
/// spirit-scaled) through the channel, wearing the game's own target effect and struck with its own impact effect
/// every TickRate (0.5). The grab is a drag the package has no primitive for, so the victim is carried outright at
/// 1000 units a second and held TargetPosDistance (100) ahead. The health Krill gains for a kill in it rides a kill
/// hook this package doesn't raise.
/// </summary>
public sealed class DeadlockAbilityUltCombo : DeadlockAbilityChannel
{
	private readonly DeadlockBodyCarry carry = new();
	private GameObject victim;
	private float tick;

	public DeadlockAbilityUltCombo( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override float ChannelTime => Property( "AbilityChannelTime", 2.4f );

	protected override bool Begin( SceneTraceResult aim )
	{
		if ( Scaled( "DPS", Property( "DPS" ) ) <= 0f ) return false;

		victim = UnitTarget( aim, Property( "AbilityCastRange", 4f * DeadlockHeroData.UnitsPerMeter ),
			Slot.Data?.GetFloatProperty( "m_flTargetingConeAngle", 120f ) ?? 120f );
		if ( victim is null || !victim.GetComponentInParent<DeadlockHero>().IsValid() ) return false;

		tick = 0f;
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastSound" ) );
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

		var hold = Hero.WorldPosition + Rotation.FromYaw( Hero.EyeAngles.yaw ).Forward * Property( "TargetPosDistance", 100f );
		carry.Pull( victim, hold, 1000f );
		carry.Step( dt, 0f );

		tick -= dt;
		if ( tick > 0f ) return;
		tick = MathF.Max( Property( "TickRate", 0.5f ), 0.05f );

		DeadlockStatus.Apply( victim, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = TargetModifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
			Duration = tick * 1.5f,
			Stunned = true,
			DamagePerSecond = Scaled( "DPS", Property( "DPS" ) ),
			TickInterval = tick,
			Particle = TargetModifier?.GetStringProperty( "m_strParticleEffect" ),
		} );

		Play( Slot.Data?.GetStringProperty( "m_MeleeImpactParticle" ), victim.WorldPosition, Hero.WorldRotation, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strHitConfirmationSound" ), victim.WorldPosition );
	}

	public override void End()
	{
		carry.Clear();
		victim = null;
	}

	private KVObject TargetModifier => Slot.Data?.GetSubCollection( "m_TargetModifier" );
}
