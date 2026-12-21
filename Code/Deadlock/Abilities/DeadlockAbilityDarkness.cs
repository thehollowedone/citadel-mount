using System;

namespace Deadlock;

/// <summary>
/// Drifter's Terror (drifter_darkness): a tracked bolt loosed at the enemy hero under the aim at the projectile
/// infos' 3500 speed, turning hard enough to hold that hero, marking whatever hero it reaches for AbilityDuration
/// (6.5) with the game's own victim effect, while the Drifter runs at BonusSprintSpeed (2m) more for as long. The game
/// takes up to MaxTargets (2) heroes and blacks out what the victim sees; a screen effect has no shape in this
/// package, and one bolt is what the cast carries, so the mark and the sprint are the cast.
/// </summary>
public sealed class DeadlockAbilityDarkness : DeadlockAbilityProjectile
{
	private float buffLeft;

	public DeadlockAbilityDarkness( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Terror";

	protected override bool HasPayload => true;

	protected override float HomingTurnRate => 720f;

	protected override float LifeTime => 5f;

	/// <summary>The game's own sprint while Terror stands: BonusSprintSpeed a second on top of the hero's run.</summary>
	public override float SprintSpeedBonus => buffLeft > 0f ? Property( "BonusSprintSpeed" ) : 0f;

	public override bool Cast( SceneTraceResult aim )
	{
		if ( !aim.GameObject.IsValid() || aim.GameObject.GetComponentInParent<DeadlockHero>() is not { } target ||
			target == Hero || !IsEnemy( target.GameObject ) )
			return false;

		buffLeft = Slot.Duration;
		if ( !base.Cast( aim ) )
		{
			buffLeft = 0f;
			return false;
		}

		Play( Slot.Data?.GetStringProperty( "m_CastParticle" ) ?? Slot.CastParticle, Hero.WorldPosition,
			Hero.WorldRotation, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastDelaySound" ) );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		buffLeft -= dt;
		base.Tick( dt );
	}

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		Play( Slot.ImpactParticle, at, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_HitConfirmSound" ), at );

		if ( trace.GameObject.IsValid() && IsEnemy( trace.GameObject ) &&
			trace.GameObject.GetComponentInParent<DeadlockHero>().IsValid() && Slot.Duration > 0f )
		{
			DeadlockStatus.Apply( trace.GameObject, new DeadlockStatusSpec
			{
				Attacker = Hero.GameObject,
				Name = TargetModifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
				Duration = Slot.Duration,
				Particle = TargetModifier?.GetStringProperty( "m_VictimParticleEffect" ),
			} );
		}

		Finish();
	}

	public override void End() => buffLeft = 0f;

	private KVObject TargetModifier => Slot.Data?.GetSubCollection( "m_TargetModifier" );
}
