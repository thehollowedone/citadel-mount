using System;

namespace Deadlock;

/// <summary>
/// Kali's Disruptive Charge (citadel_ability_kali_disruptive_charge): for AbilityDuration (4) the caster and every
/// ally within Radius (10m) of the cast run faster, from MoveSpeedBonusPercentStart (120) of their own run down to
/// MoveSpeedBonusPercentEnd (0) over the buff, and the entry's BonusFireRate and LifestealPercent ride the same
/// window (both 0 until the second and third tiers buy 40 and 30). The entry's ReadyParticle and buff particle mark
/// the holder. Its m_InvisCastParticle belongs to an invisibility this package's statuses don't carry.
/// </summary>
public sealed class DeadlockAbilityDisruptiveCharge : DeadlockAbility
{
	private const float AllyCadence = 0.25f;

	private float left;
	private float carry;
	private DeadlockParticleEffect rush;

	public DeadlockAbilityDisruptiveCharge( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		var duration = Property( "AbilityDuration" );
		if ( duration <= 0f || Property( "MoveSpeedBonusPercentStart" ) <= 0f ) return false;

		left = duration;
		carry = 0f;
		rush = Play( Slot.Data?.GetStringProperty( "m_Particle" ), Hero.WorldPosition, Rotation.Identity, true );

		var buff = Slot.Data?.GetSubCollection( "m_BuffModifier" );
		var name = buff?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key;
		Hero.AddWeaponBuff( name, duration, Property( "BonusFireRate" ), 0f, Property( "LifestealPercent" ) );
		DeadlockStatus.Apply( Hero.GameObject, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = name,
			Duration = duration,
			Particle = buff?.GetStringProperty( "m_strParticleEffect" ),
		} );

		PlaySound( Slot.Data?.GetStringProperty( "m_strCastSound" ) );
		Hero.Trigger( Slot.CastAction );
		Share();
		return true;
	}

	public override void Tick( float dt )
	{
		left -= dt;
		if ( left <= 0f )
		{
			Finish();
			return;
		}

		// The allies' share is refreshed on a cadence, so the speed they hold follows the same decay the caster's
		// own run does and the buff falls off with them the moment the charge ends.
		carry -= dt;
		if ( carry > 0f ) return;
		carry = AllyCadence;
		Share();
	}

	// Every ally inside the radius takes the charge for as long as the caster holds it.
	private void Share()
	{
		var radius = Property( "Radius" );
		if ( radius <= 0f ) return;

		var buff = Slot.Data?.GetSubCollection( "m_BuffModifier" );
		var particle = buff?.GetStringProperty( "m_strParticleEffect" );
		var name = buff?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key;

		foreach ( var unit in Hero.Scene.FindInPhysics( new Sphere( Hero.WorldPosition, radius ) ) )
		{
			if ( !IsAlly( unit ) || unit.GetComponentInParent<DeadlockHero>() is not { } ally ) continue;

			DeadlockStatus.Apply( unit, new DeadlockStatusSpec
			{
				Attacker = Hero.GameObject,
				Name = name,
				Duration = AllyCadence * 2f,
				MoveSpeed = (ally.Data.MaxMoveSpeed + ally.GearMoveSpeed) * Percent * 0.01f,
				FireRatePercent = Property( "BonusFireRate" ),
				LifestealPercent = Property( "LifestealPercent" ),
				Particle = particle,
			} );
		}
	}

	// Where the charge has got to between its two ends: 120% of the run at the press, nothing at its last moment.
	private float Percent
		=> MathX.Lerp( Property( "MoveSpeedBonusPercentStart" ), Property( "MoveSpeedBonusPercentEnd" ),
			Math.Clamp( 1f - left / MathF.Max( Property( "AbilityDuration" ), 0.01f ), 0f, 1f ) );

	public override float MoveSpeedBonus
		=> left > 0f ? (Hero.Data.MaxMoveSpeed + Hero.GearMoveSpeed) * Percent * 0.01f : 0f;

	public override void End() => DeadlockHero.StopEffect( ref rush );
}
