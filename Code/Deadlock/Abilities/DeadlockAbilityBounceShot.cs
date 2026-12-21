using System;

namespace Deadlock;

/// <summary>
/// Thumper's first ability (thumper_ability_1): a shell thrown at the weapon's own speed (m_flBulletSpeed 8000) and
/// gravity (m_flBulletGravityScale 0.3) that ricochets off whatever it strikes while it stays inside BounceRange
/// (20m) of the cast. A bounce leaves the mirror within BounceRadians (0.5) and never further off than PlaneSpread
/// (30), which are the two keys the entry carries for the ricochet. It bursts on the first enemy it touches, or where
/// the range runs out, for Damage (120, spirit-scaled) in the shell's own reach (m_flBulletRadius 64), knocking what
/// it catches away at PushSpeedMax (1000) at the cast point, PushSpeedMid (600) at half the range and PushSpeedMin
/// (100) at the range's end.
/// <para>
/// The weapon infos throw three pellets (three m_vecScatterOffsets) and name MaxPlaneDistance (1m) for the surface it
/// bounces off; one disc carries the shell's damage here, and any surface is a surface to it. Charges and their
/// recharge are the slot's own (AbilityCharges 1, AbilityCooldownBetweenCharge 4).
/// </para>
/// </summary>
public sealed class DeadlockAbilityBounceShot : DeadlockAbilityProjectile
{
	private Vector3 castFrom;

	public DeadlockAbilityBounceShot( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Bounce Shot";

	// The range is the flight's budget; the count only bounds a shell that ricochets in place.
	protected override int MaxBounces => 64;

	protected override float LifeTime => MathF.Max( Reach, 1f ) / MathF.Max( ThrowSpeed, 1f );

	private float Reach => Property( "BounceRange", 20f * DeadlockHeroData.UnitsPerMeter );

	public override bool Cast( SceneTraceResult aim )
	{
		if ( !base.Cast( aim ) ) return false;
		castFrom = projectile.WorldPosition;
		return true;
	}

	protected override Vector3 Scattered( Vector3 reflected, Vector3 normal )
	{
		var mirror = reflected.Normal;
		var tangent = Vector3.Cross( mirror, normal );
		if ( tangent.Length < 0.01f ) return reflected;

		// The tighter of the entry's two limits: BounceRadians is the scatter, PlaneSpread the widest it may be.
		var scatter = MathF.Min( Property( "BounceRadians", 0.5f ) * (180f / MathF.PI), Property( "PlaneSpread", 30f ) );
		var turned = (Rotation.FromAxis( tangent.Normal, Game.Random.Float( -scatter, scatter ) ) * mirror).Normal;

		// A scatter that turns the shell back at the surface it struck is no bounce at all; the mirror stands.
		if ( Vector3.Dot( turned, normal ) <= 0.01f ) return reflected;
		return turned * reflected.Length;
	}

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		var radius = ThrowRadius;
		Play( Slot.ImpactParticle, at, Rotation.Identity, false );
		DamageArea( at, radius, Scaled( "Damage", Property( "Damage" ) ) );
		PushAway( at, radius );
		Finish();
	}

	private void PushAway( Vector3 at, float radius )
	{
		foreach ( var target in Hero.Scene.FindInPhysics( new Sphere( at, radius ) ) )
		{
			if ( !target.IsValid() || target == Hero.GameObject || Hero.GameObject.IsDescendant( target ) ) continue;
			if ( target.GetComponentInParent<Component.IDamageable>() is null || !IsEnemy( target ) ) continue;

			var away = (target.WorldPosition - at).WithZ( 0f );
			if ( away.Length < 1f ) away = (target.WorldPosition - castFrom).WithZ( 0f );
			if ( away.Length < 1f ) continue;

			Toss( target, away.Normal * PushSpeed( (target.WorldPosition - castFrom).Length ) );
		}
	}

	// The push falls off along the throw: strongest at the cast point, mid at half the range, weakest at its end.
	private float PushSpeed( float distance )
	{
		var max = Property( "PushSpeedMax", 1000f );
		var mid = Property( "PushSpeedMid", 600f );
		var min = Property( "PushSpeedMin", 100f );
		var half = Reach * 0.5f;
		if ( half <= 0f ) return max;

		return distance <= half
			? MathX.Lerp( max, mid, distance / half )
			: MathX.Lerp( mid, min, Math.Clamp( (distance - half) / half, 0f, 1f ) );
	}
}
