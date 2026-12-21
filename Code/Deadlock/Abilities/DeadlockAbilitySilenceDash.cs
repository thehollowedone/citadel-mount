using System;

namespace Deadlock;

/// <summary>
/// Cadence's second ability (cadence_ability_silencecontraptions): a dash of DashDistance (8m) along the look that
/// silences the first enemy it reaches for DebuffDuration (2), which is what the entry's MeleeEMP (1) pays: the
/// melee it triggers (m_AbilityToTrigger) strikes with the EMP. The dash runs at the hero's own ground-dash speed
/// (the game's dash distance over its dash duration) and its trail wears the entry's cast cue.
/// <para>
/// The game's dash is the melee that carries the EMP, so the silence lands on what the dash itself passes; a cast
/// that drove the hero's melee is an entry point this package does not have. BonusMoveSpeed, SlowPercent and
/// BonusStamina are all zero on the entry.
/// </para>
/// </summary>
public sealed class DeadlockAbilitySilenceDash : DeadlockAbility
{
	private Vector3 direction;
	private float left;
	private float speed;
	private bool struck;
	private DeadlockParticleEffect trail;

	public DeadlockAbilitySilenceDash( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool ClaimsMovement => left > 0f;

	public override bool Cast( SceneTraceResult aim )
	{
		var distance = Property( "DashDistance", 8f * DeadlockHeroData.UnitsPerMeter );
		if ( distance <= 0f || Property( "DebuffDuration" ) <= 0f || Property( "MeleeEMP" ) <= 0f ) return false;

		direction = Rotation.FromYaw( Hero.EyeAngles.yaw ).Forward;
		left = distance;
		speed = MathF.Max( Hero.Data.GroundDashDistance / MathF.Max( Hero.Data.GroundDashDuration, 0.01f ), 1f );
		struck = false;
		// m_bUseCurveToDefineSpeed is false on the entry: the speed it holds is the hero's dash, not the curve it ships.
		trail = Play( Slot.Data?.GetStringProperty( "m_BeamParticle" ), Hero.WorldPosition, Rotation.LookAt( direction ), true );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Move( float dt )
	{
		if ( left <= 0f ) return;

		var controller = Hero.Controller;
		var step = MathF.Min( speed * dt, left );
		left -= step;

		// A held stun ends the dash where it is.
		if ( DeadlockStatus.IsHeld( Hero.GameObject ) )
			left = 0f;

		var velocity = direction * speed;
		velocity = velocity.WithZ( controller.IsOnGround ? 0f : controller.Velocity.z - Hero.EffectiveGravity * dt );
		controller.Velocity = velocity;
		controller.Move();

		Silence();
	}

	public override void Tick( float dt )
	{
		if ( left <= 0f )
			Finish();
	}

	public override void End() => DeadlockHero.StopEffect( ref trail );

	// The first enemy the dash reaches takes the EMP once; the dash carries on through it.
	private void Silence()
	{
		if ( struck ) return;

		var reach = 64f + Hero.Radius;
		var center = Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.5f);
		foreach ( var target in Hero.Scene.FindInPhysics( new Sphere( center, reach ) ) )
		{
			if ( !target.IsValid() || target == Hero.GameObject || Hero.GameObject.IsDescendant( target ) ) continue;
			if ( target.GetComponentInParent<Component.IDamageable>() is null || !IsEnemy( target ) ) continue;

			struck = true;
			DeadlockStatus.Apply( target, new DeadlockStatusSpec
			{
				Attacker = Hero.GameObject,
				Name = Slot.Key,
				Duration = Property( "DebuffDuration", 2f ),
				Silenced = true,
			} );
			Play( Slot.ImpactParticle, target.WorldPosition, Rotation.LookAt( direction ), false );
			return;
		}
	}
}
