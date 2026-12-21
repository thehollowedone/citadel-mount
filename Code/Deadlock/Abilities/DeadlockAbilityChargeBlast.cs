using System;

namespace Deadlock;

/// <summary>
/// Deadpack's Salvo (ability_deadpack_chargeblast): a missile thrown at the game's own speed (3000, up 400, gravity
/// 0.75) that bursts for Damage (27, spirit-scaled) in ExplosionRadius (3.5m) and coats what survives the blast:
/// CoatedDamage (45, spirit-scaled) over CoatedDuration (10s) and a CoatedSlowPercent (40) for CoatedSlowDuration
/// (1.5). The game fires the salvo as MarksTotal (3) missiles into a marked field, each of them arming as a mine
/// (MineArmTime) where it sticks; nothing here launches a second missile from one cast, and no mine waits on the
/// ground its MissileGroundDuration (6) before it goes off.
/// </summary>
public sealed class DeadlockAbilityChargeBlast : DeadlockAbilityProjectile
{
	public DeadlockAbilityChargeBlast( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Salvo Missile";

	protected override bool HasPayload => true;

	protected override float LifeTime => 3f;

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		Play( Slot.Data?.GetStringProperty( "m_MarkedExplosionParticle" ), at, Rotation.Identity, false );
		PlaySound( Slot.ImpactSound, at );

		var radius = Property( "ExplosionRadius", 3.5f * DeadlockHeroData.UnitsPerMeter );
		DamageArea( at, radius, Scaled( "Damage", Slot.Damage ) );
		StatusArea( at, radius, Coated );
		Finish();
	}

	/// <summary>What the blast leaves behind: the game's coated burn and the slow that comes with it.</summary>
	private DeadlockStatusSpec Coated
	{
		get
		{
			var total = Scaled( "CoatedDamage", Property( "CoatedDamage" ) );
			var over = MathF.Max( Property( "CoatedDuration", 10f ), 0.1f );
			return new DeadlockStatusSpec
			{
				Attacker = Hero.GameObject,
				Name = CoatedModifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
				Duration = over,
				DamagePerSecond = total / over,
				TickInterval = 0.5f,
				SlowPercent = Property( "CoatedSlowPercent", 40f ),
				Particle = CoatedModifier?.GetStringProperty( "m_strParticleEffect" ),
			};
		}
	}

	private KVObject CoatedModifier => Slot.Data?.GetSubCollection( "m_CoatedModifier" );
}
