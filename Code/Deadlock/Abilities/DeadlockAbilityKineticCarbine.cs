using System;

namespace Deadlock;

/// <summary>
/// Chrono's Kinetic Carbine (citadel_ability_chrono_kinetic_carbine): a shot down the crosshair that runs the victim's
/// clock slow - TimeScaleDebuff (90) off its movement for MaxSlowDuration (0.4), wearing the carbine slow modifier's
/// own particle - and turns the hero's own run up SpeedChange (25, spirit-scaled) for SpeedBoostDuration (3.5).
/// Nothing here reads the charge the game holds the shot for (MaxChargeDuration 2.5), so every shot is the charged
/// one, and the mount's cast doesn't fire the hero's weapon: the shot carries the ability's own bonus damage
/// (MaxBonusBulletDamage 5) and not the bullet it rides in the game.
/// </summary>
public sealed class DeadlockAbilityKineticCarbine : DeadlockAbilityProjectile
{
	private float boost;

	public DeadlockAbilityKineticCarbine( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Kinetic Carbine";

	// The shot's payload is its slow and its own bonus damage; the ability's VData carries no Damage property.
	protected override bool HasPayload => true;

	protected override float LifeTime => 2f;

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		Play( Slot.Data?.GetSubCollection( "m_ChargingModifier" )?.GetStringProperty( "m_TracerParticle" ), at, Rotation.Identity, false );

		if ( trace.GameObject.IsValid() && trace.GameObject.GetComponentInParent<Component.IDamageable>() is { } victim )
		{
			var damage = Scaled( "MaxBonusBulletDamage", Property( "MaxBonusBulletDamage", 5f ) );
			if ( damage > 0f )
			{
				var hit = new DamageInfo { Attacker = Hero.GameObject, Position = at, Damage = damage };
				hit.Tags.Add( "ability" );
				DeadlockStatus.ScaleIncoming( trace.GameObject, hit );
				victim.OnDamage( hit );
			}
			DeadlockStatus.Apply( trace.GameObject, SlowSpec );
		}

		PlaySound( Slot.Data?.GetStringProperty( "m_strHitConfirmationSound" ), at );
		boost = Property( "SpeedBoostDuration", 3.5f );
		Finish();
	}

	public override void Tick( float dt )
	{
		base.Tick( dt );
		boost = MathF.Max( 0f, boost - dt );
	}

	public override float MoveSpeedBonus
		=> boost > 0f ? (Hero.Data.MaxMoveSpeed + Hero.GearMoveSpeed) * Scaled( "SpeedChange", Property( "SpeedChange" ) ) * 0.01f : 0f;

	private DeadlockStatusSpec SlowSpec => new()
	{
		Attacker = Hero.GameObject,
		Name = DebuffModifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
		Duration = Property( "MaxSlowDuration", 0.4f ),
		SlowPercent = Property( "TimeScaleDebuff" ),
		Particle = DebuffModifier?.GetStringProperty( "m_strParticleEffect" ),
	};

	private KVObject DebuffModifier => Slot.Data?.GetSubCollection( "m_DebuffModifier" );
}
