using System;

namespace Deadlock;

/// <summary>
/// Viscous' Puddle Punch (viscous_telepunch): a portal opens at the aimed point, within AbilityCastRange (40m), and
/// the hero comes out of it, punching everything within Radius (4m) for Damage (20, spirit-scaled) and slowing it
/// SlowPercent (24) for ImpactDuration (3), wearing the portal, cast and punch effects with the game's own sounds. The
/// game telegraphs the portal for m_flWindupTime (0.2) before the punch lands and knocks its victims off their feet
/// (TossSpeed); the cast punches as it arrives, and the knockback is not applied.
/// </summary>
public sealed class DeadlockAbilityTelepunch : DeadlockAbility
{
	private Vector3 at;

	public DeadlockAbilityTelepunch( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		var range = Property( "AbilityCastRange", 40f * DeadlockHeroData.UnitsPerMeter );
		var across = aim.EndPosition - Hero.WorldPosition;
		if ( across.Length < 1f ) return false;

		at = across.Length > range ? Hero.WorldPosition + across.Normal * range : aim.EndPosition;
		var facing = Rotation.FromYaw( Hero.EyeAngles.yaw );

		Play( Slot.Data?.GetStringProperty( "m_PortalParticle" ), at, facing, false );
		Play( Slot.Data?.GetStringProperty( "m_CastParticle" ), Hero.WorldPosition, facing, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_EnemyPortalSound" ), at );

		Hero.WorldPosition = at;
		Hero.Controller.Velocity = Vector3.Zero;
		Hero.Transform.ClearInterpolation();

		Play( Slot.Data?.GetStringProperty( "m_PunchParticle" ), at, facing, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_PunchSound" ), at );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastSound" ), at );

		DamageArea( at, Property( "Radius", 4f * DeadlockHeroData.UnitsPerMeter ), Scaled( "Damage", Property( "Damage", 20f ) ),
			status: new DeadlockStatusSpec
			{
				Attacker = Hero.GameObject,
				Name = Slot.Data?.GetSubCollection( "m_PunchRollSlowModifier" )?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
				Duration = Property( "ImpactDuration", 3f ),
				SlowPercent = Property( "SlowPercent" ),
				Particle = Slot.Data?.GetSubCollection( "m_PunchRollSlowModifier" )?.GetStringProperty( "m_strParticleEffect" ),
			} );

		Hero.Trigger( Slot.CastAction );
		Finish();
		return true;
	}
}
