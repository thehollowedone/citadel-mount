using System;

namespace Deadlock;

/// <summary>
/// Abrams' Seismic Impact (citadel_ability_bull_leap): the launch in the game's own states, in order - a startup
/// of m_flStartupTime (0.2) with the hero held, a boost up m_flUpBoostSpeed (850) and forward
/// m_flForwardBoostSpeed (625) over m_flBoostTime (1.5) whose heading turns at m_flBoostTurnRate (300) a second,
/// a hover of m_flHoverTime (3) steered on the move keys at m_flHoverInputSpeedMax (200) and
/// m_flHoverInputAcceleration (20) while the speed it carries bleeds at m_flHoverSpeedDecay (0.9) a second, a
/// crash down at m_flCrashSpeed (6000), and a landing of m_flLandingTime (0.7) after the touch that pays Damage
/// (100) and StunDuration (1.6) in ImpactRadius (9m) under ImpactHeight (6m). m_flMinAimAngle (30) refuses a
/// press aimed at the hero's own feet.
/// <para>
/// The boost's climb is driven against the hero's own gravity, so it tops out at m_flUpBoostSpeed squared over
/// twice that gravity (451 units at the default 800) and the window bounds the phase rather than holding the
/// climb for its whole 1.5 s; the hover then holds the altitude the climb reached. The boost punches the hero off
/// the ground, because a velocity alone leaves the controller attached to it and the flight never rises. The dive
/// is straight down: the entry keeps its heading in m_vecCrashDirection and scales it along
/// m_CrashSpeedScaleCurve, which has no typed field, so the shape of the dive is not stated by any number here.
/// None of the six embedded modifiers the entry carries is modelled, m_ImmunityModifier's among them, so a stun
/// ends the flight here instead of being shrugged off.
/// </para>
/// </summary>
public sealed class DeadlockAbilityLeap : DeadlockAbility
{
	private enum Step { None, Startup, Boost, Hover, Crash, Land }

	private Step step;
	private float stepTime;
	private float boostYaw;
	private Vector3 hoverSpeed;
	private DeadlockParticleEffect hover;

	public DeadlockAbilityLeap( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	// The press holds the hero to the landing, so the cast owns the move for its whole length.
	public override bool ClaimsMovement => step != Step.None;

	public override bool Cast( SceneTraceResult aim )
	{
		// m_flUpBoostSpeed is the launch's own climb; TossSpeed is the entry's older launch speed, kept as the
		// fallback for an entry that states none.
		var climb = Field( "m_flUpBoostSpeed", Property( "TossSpeed", 450f ) );
		if ( climb <= 0f ) return Hero.NoteCastRefusal( "leap-toss" );
		if ( !Hero.Controller.IsOnGround ) return Hero.NoteCastRefusal( "leap-airborne" );

		// m_flMinAimAngle is how far off the hero's feet the aim must stay. A floor the other way round - an aim
		// at least this far below the horizon - would leave a flat-ground press only 149 units (3.8m) of reach
		// against the 937 units the forward boost travels, so the angle is read from straight down.
		var ray = aim.EndPosition - Hero.EyePoint;
		if ( MathF.Atan2( -ray.z, MathF.Max( ray.WithZ( 0f ).Length, 1f ) ).RadianToDegree() > 90f - Field( "m_flMinAimAngle" ) )
			return Hero.NoteCastRefusal( "leap-aim" );

		var across = (aim.EndPosition - Hero.WorldPosition).WithZ( 0f );
		boostYaw = across.Length > 1f ? DeadlockHero.YawOf( across ) : Hero.EyeAngles.yaw;

		Enter( Step.Startup );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		// A stun or a knockout mid-flight ends the leap: the entry's own m_ImmunityModifier is not modelled, so
		// the hero would otherwise be held in the air, and every other ability refused, until the flight ran out.
		if ( step != Step.None && (Hero.KnockedOut || DeadlockStatus.IsStunned( Hero.GameObject )) )
		{
			Release();
			return;
		}

		stepTime += dt;

		switch ( step )
		{
			case Step.Startup when stepTime >= Field( "m_flStartupTime", 0.2f ):
				Enter( Step.Boost );
				break;
			case Step.Boost when stepTime >= Field( "m_flBoostTime", 1.5f ):
				Enter( Step.Hover );
				break;
			case Step.Hover when stepTime >= Field( "m_flHoverTime", 3f ):
				Enter( Step.Crash );
				break;
			case Step.Land when stepTime >= Field( "m_flLandingTime", 0.7f ):
				Release();
				break;
		}
	}

	public override void Move( float dt )
	{
		var controller = Hero.Controller;

		switch ( step )
		{
			case Step.Startup:
			case Step.Land:
				controller.Velocity = Vector3.Zero;
				controller.Move();
				break;

			case Step.Boost:
			{
				var turn = Field( "m_flBoostTurnRate", 300f ) * dt;
				boostYaw += Math.Clamp( MathX.DeltaDegrees( Hero.EyeAngles.yaw, boostYaw ), -turn, turn );
				var climb = Field( "m_flUpBoostSpeed", 850f ) - Hero.EffectiveGravity * stepTime;
				controller.Velocity = Rotation.FromYaw( boostYaw ).Forward * Field( "m_flForwardBoostSpeed", 625f ) + Vector3.Up * climb;
				controller.Move();
				break;
			}

			case Step.Hover:
			{
				var wish = WishDirection();
				if ( wish.Length > 0f )
					hoverSpeed += wish * MathF.Min( Field( "m_flHoverInputAcceleration", 20f ) * dt,
						MathF.Max( 0f, Field( "m_flHoverInputSpeedMax", 200f ) - hoverSpeed.Dot( wish ) ) );
				hoverSpeed *= MathF.Exp( -Field( "m_flHoverSpeedDecay", 0.9f ) * dt );
				controller.Velocity = hoverSpeed;
				controller.Move();

				// A hover that is on the floor - a leap under a ceiling, or one that has fallen back - has already
				// landed, so it pays its impact here rather than standing the hero still for the rest of the window.
				if ( controller.IsOnGround )
					Touch();
				break;
			}

			case Step.Crash:
				controller.Velocity = Vector3.Down * Field( "m_flCrashSpeed", 6000f );
				controller.Move();
				if ( controller.IsOnGround )
					Touch();
				else if ( stepTime > CrashCeiling )
					Release();
				break;
		}
	}

	// On a knockout, a hero switch or a cleared cast: the step is the movement claim, and a flight can be let go in
	// any phase, so it goes first.
	public override void End()
	{
		step = Step.None;
		DeadlockHero.StopEffect( ref hover );
	}

	// A crash that finds no floor in this long (a leap out over a pit) stops holding the hero rather than
	// leaving the controller claimed forever. Not a number the entry states.
	private const float CrashCeiling = 10f;

	private void Enter( Step next )
	{
		step = next;
		stepTime = 0f;

		switch ( next )
		{
			case Step.Boost:
				// The controller stays attached to the ground until it is punched off it, and a velocity set on an
				// attached controller leaves the hero standing there: this is the launch a jump uses.
				Hero.Launch( Rotation.FromYaw( boostYaw ).Forward * Field( "m_flForwardBoostSpeed", 625f ),
					Field( "m_flUpBoostSpeed", 850f ) );
				Play( Slot.CastParticle, Hero.WorldPosition, Rotation.FromYaw( boostYaw ), false );
				break;

			case Step.Hover:
				hoverSpeed = Hero.Controller.Velocity.WithZ( 0f );
				hover = Play( Slot.Data?.GetStringProperty( "m_HoverParticle" ), Hero.WorldPosition, Hero.WorldRotation, true );
				break;

			case Step.Crash:
				DeadlockHero.StopEffect( ref hover );
				PlaySound( Slot.Data?.GetStringProperty( "m_strCrashingSound" ) );
				break;
		}
	}

	// The ground touch: the impact lands here and the landing window starts.
	private void Touch()
	{
		Enter( Step.Land );

		var at = Hero.WorldPosition;
		Play( Slot.ImpactParticle, at, Rotation.Identity, false );
		DamageArea( at, Property( "ImpactRadius", 9f * DeadlockHeroData.UnitsPerMeter ), Scaled( "Damage", Slot.Damage ),
			Property( "ImpactHeight", 6f * DeadlockHeroData.UnitsPerMeter ), StunAtRank() );
	}

	// Every way the flight ends goes through here, and the step is the movement claim: clearing it hands the hero
	// back to the framework on the landing, on a crash that finds no floor, on a stun and on a knockout, so no
	// later press is refused for a flight that is over.
	private void Release()
	{
		step = Step.None;
		DeadlockHero.StopEffect( ref hover );
		Finish();
	}

	// The move keys as the hero reads them, relative to where the camera looks.
	private Vector3 WishDirection()
	{
		var move = Hero.LastMoveInput;
		var wish = Rotation.FromYaw( Hero.EyeAngles.yaw ) * new Vector3( move.x, move.y, 0f );
		return wish.Length > 0.01f ? wish.Normal : Vector3.Zero;
	}

	// One of the entry's own top-level fields; the launch's tuning sits there rather than in the ability property
	// table the rest of the cast reads through Property.
	private float Field( string name, float fallback = 0f )
		=> Slot.Data is null ? fallback : Slot.Data.GetFloatProperty( name, fallback );
}
