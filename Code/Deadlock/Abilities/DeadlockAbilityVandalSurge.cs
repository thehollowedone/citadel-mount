using System;

namespace Deadlock;

/// <summary>
/// Vandal's Surge and Overflow (citadel_ability_vandal_surge, citadel_ability_vandal_overflow): the entry's tracked throw
/// runs the aim's line at the weapon's own bullet speed (10000) on the projectile's trigger radius (1.5), and the body it
/// reaches takes Damage (100, spirit-scaled) and is thrown off its feet - held for AbilityDuration (1.25) and lifted
/// LiftHeight (120) under the entry's DampingFactor (0.5), which is the share of the victim's own ground speed the lift
/// keeps. Both signature slots carry the same class and the same numbers, so they share this cast. The entry's
/// m_flTrackingEndTime (1) is how long the game's projectile homes; the throw here flies straight, as its own
/// m_flSpeed is unset and the mount has no turn rate for it.
/// </summary>
public sealed class DeadlockAbilityVandalSurge : DeadlockAbilityProjectile
{
	public DeadlockAbilityVandalSurge( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Vandal Surge";

	protected override float LifeTime => 3f;

	private KVObject Projectile => Slot.Data?.GetSubCollection( "m_mapProjectileInfos" )?.GetSubCollection( "primary" );

	// The entry's m_flTriggerRadius is how wide the tracked throw reaches for a body.
	protected override float ThrowRadius
		=> MathF.Max( Projectile?.GetFloatProperty( "m_flTriggerRadius", 1.5f ) ?? 1.5f, 1.5f );

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		var victim = trace.GameObject.IsValid() ? trace.GameObject : null;
		if ( victim is null || victim.GetComponentInParent<Component.IDamageable>() is not { } hurt || !IsEnemy( victim ) )
		{
			Finish();
			return;
		}

		Play( Slot.ImpactParticle ?? Slot.Data?.GetStringProperty( "m_ExplodeParticle" ), at, Rotation.Identity, false );
		PlaySound( Slot.ImpactSound, at );

		var hit = new DamageInfo { Attacker = Hero.GameObject, Position = at, Damage = Scaled( "Damage", Slot.Damage ) };
		hit.Tags.Add( "ability" );
		DeadlockStatus.ScaleIncoming( victim, hit );
		hurt.OnDamage( hit );
		Hero.NotifyAbilityHit( victim, hit.Damage );
		DeadlockStatus.Apply( victim, Lift );

		// The lift throws the victim up to LiftHeight, keeping DampingFactor of the ground speed it had.
		var height = MathF.Max( Property( "LiftHeight", 120f ), 0f );
		var climb = MathF.Sqrt( MathF.Max( 2f * Hero.EffectiveGravity * height, 0f ) );
		var carry = (victim.GetComponentInParent<CharacterController>()?.Velocity ?? Vector3.Zero).WithZ( 0f ) *
			Math.Clamp( Property( "DampingFactor", 0.5f ), 0f, 1f );
		Toss( victim, carry + Vector3.Up * climb );
		Finish();
	}

	private DeadlockStatusSpec Lift => new()
	{
		Attacker = Hero.GameObject,
		Name = Slot.Key + ".lift",
		Duration = Property( "AbilityDuration", 1.25f ),
		Stunned = true,
	};
}
