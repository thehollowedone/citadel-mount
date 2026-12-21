using System;

namespace Deadlock;

/// <summary>
/// Wraith's Psychic Lift (citadel_ability_psychic_lift): a tracked throw at the game's own projectile speed (675) on
/// a 15 unit trigger that lifts the enemy it strikes - held in place for LiftDuration (2), wearing the lift modifier's
/// own particle - hurts it for Damage (100, spirit-scaled), and tosses it TossDistance (13m) away on TossUpStrength
/// (220), a trooper flying on the carry where a hero flies on its controller.
/// </summary>
public sealed class DeadlockAbilityPsychicLift : DeadlockAbilityProjectile
{
	public DeadlockAbilityPsychicLift( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Psychic Lift";

	protected override float LifeTime => 3f;

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		var victim = trace.GameObject.IsValid() ? trace.GameObject.GetComponentInParent<Component.IDamageable>() : null;
		if ( victim is null )
		{
			Finish();
			return;
		}

		var target = trace.GameObject;
		Play( Slot.Data?.GetStringProperty( "m_TargetParticle" ), at, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_HitConfirmSound" ), at );

		var hit = new DamageInfo { Attacker = Hero.GameObject, Position = at, Damage = Scaled( "Damage", Slot.Damage ) };
		hit.Tags.Add( "ability" );
		DeadlockStatus.ScaleIncoming( target, hit );
		victim.OnDamage( hit );
		DeadlockStatus.Apply( target, Lift );

		// The toss: up on the game's own strength and out to TossDistance over the hold.
		var away = (target.WorldPosition - Hero.WorldPosition).WithZ( 0f );
		var outSpeed = TossDistance / MathF.Max( LiftDuration, 0.1f );
		Toss( target, (away.Length > 1f ? away.Normal : Vector3.Zero) * outSpeed + Vector3.Up * Property( "TossUpStrength", 220f ) );
		Finish();
	}

	private DeadlockStatusSpec Lift => new()
	{
		Attacker = Hero.GameObject,
		Name = LiftModifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
		Duration = Property( "LiftDuration", 2f ),
		Stunned = true,
		SlowPercent = Property( "SlowPercent" ),
		Particle = LiftModifier?.GetStringProperty( "m_LiftParticle" ),
	};

	private float TossDistance => Property( "TossDistance", 13f * DeadlockHeroData.UnitsPerMeter );

	private float LiftDuration => Property( "LiftDuration", 2f );

	private KVObject LiftModifier => Slot.Data?.GetSubCollection( "m_LiftModifier" );
}
