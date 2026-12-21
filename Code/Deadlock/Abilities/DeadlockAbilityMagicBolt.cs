using System;

namespace Deadlock;

/// <summary>
/// The Magician's Vexing Bolt (ability_magician_magicbolt): a bolt thrown at InitialProjectileVelocity (800) that
/// does no gravity and lives ProjectileLifetime (4s), landing for the damage its flight has charged - MinDamage
/// (60, spirit-scaled) the moment it leaves the hand, growing to MaxDamage (120, spirit-scaled) after MaxDamageTime
/// (2s) - in its Radius (3.25m), and wearing the target debuff's own particle on what it catches. The game lets the
/// bolt be redirected once in flight (ProjectileRedirectCount 1, RedirectVelocity 1500); nothing here reads an aim
/// mid-flight, so the bolt flies the one throw. Its fire-rate slow is a weapon stat this project's statuses don't
/// carry.
/// </summary>
public sealed class DeadlockAbilityMagicBolt : DeadlockAbilityProjectile
{
	private float age;

	public DeadlockAbilityMagicBolt( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Vexing Bolt";

	protected override bool HasPayload => true;

	protected override float ThrowSpeed => Property( "InitialProjectileVelocity", base.ThrowSpeed );

	protected override float LifeTime => Property( "ProjectileLifetime", 4f );

	protected override float ThrowGravityScale => 0f;

	public override void Tick( float dt )
	{
		age += dt;
		base.Tick( dt );
	}

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		Play( Slot.ImpactParticle, at, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetSubCollection( "m_mapProjectileInfos" )?.GetSubCollection( "primary" )?.GetStringProperty( "m_HitSound" ), at );

		var ramp = Math.Clamp( age / MathF.Max( Property( "MaxDamageTime", 2f ), 0.01f ), 0f, 1f );
		var damage = MathX.Lerp( Scaled( "MinDamage", Property( "MinDamage", 60f ) ), Scaled( "MaxDamage", Property( "MinDamage", 60f ) ), ramp );
		DamageArea( at, Property( "Radius", 3.25f * DeadlockHeroData.UnitsPerMeter ), damage, status: Debuff );
		Finish();
	}

	private DeadlockStatusSpec Debuff => new()
	{
		Attacker = Hero.GameObject,
		Name = TargetModifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
		Duration = Property( "DebuffDuration", 0f ),
		Particle = TargetModifier?.GetStringProperty( "m_strParticleEffect" ),
	};

	private KVObject TargetModifier => Slot.Data?.GetSubCollection( "m_TargetDebuffModifier" );
}
