using System;

namespace Deadlock;

/// <summary>
/// Bomber's Charged Bomb (ability_charged_bomb): the press charges a bomb in hand, the same key throws it, and the
/// charge throws it by itself at MaxChargeTime (2.0). Damage ramps from m_flMinDamagePercent (0.25) of MaxDamage (100,
/// spirit-scaled) at no charge to all of it at m_flChargeForMaxDamage (1.5), so the last half second of the hold buys
/// nothing. The throw is the entry's own projectile: 1200 units a second, its arc raised by m_flVerticalAimBias (10),
/// bursting on the first unit or wall it touches for Radius (7m). The blast never hurts the thrower - the game's area
/// hits skip the caster - and launches them instead by stance (BlastJumpVelocityGround 20m/s standing,
/// BlastJumpVelocity 25m/s airborne, BlastJumpVelocityCrouch 30m/s crouched), which is all the entry says the blast
/// does to them.
/// </summary>
public sealed class DeadlockAbilityChargedBomb : DeadlockAbilityProjectile
{
	private float charge;
	private float charged;
	private bool thrown;
	private SceneTraceResult aimAtCharge;
	private DeadlockSoundVoice beep;

	public DeadlockAbilityChargedBomb( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Charged Bomb";

	// The entry's damage is MaxDamage, which the slot's Damage (read from a "Damage" property) does not see, so the
	// base class cannot tell there is a payload to throw.
	protected override bool HasPayload => true;

	// Taken while the bomb is held, no longer once it is in the air.
	internal override bool TakesRepeat => !thrown;

	// The charge is what the player waits through, so it is the bar: its own modifier draws a HUD bar the mount has no
	// surface for, and the cast bar counts the same two seconds.
	internal override (string Name, float Elapsed, float Total, bool Channeling)? CastProgress
		=> thrown ? null : (CastName, MathF.Min( charge, MaxChargeTime ), MaxChargeTime, false);

	public override bool Cast( SceneTraceResult aim )
	{
		aimAtCharge = aim;
		charge = 0f;
		Hero.Trigger( Slot.CastAction );
		// The charge modifier's own beep, held for as long as the bomb is in hand.
		beep = Loop( ChargeModifier?.GetStringProperty( "m_strBeepSound" ), Hero.GameObject, Hero.WorldPosition + Vector3.Up * 48 );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( thrown )
		{
			base.Tick( dt );
			return;
		}

		// m_bitsInterruptingStates names MODIFIER_STATE_STUNNED, the state a windup is already dropped on.
		if ( Hero.KnockedOut || DeadlockStatus.IsStunned( Hero.GameObject ) )
		{
			Finish();
			return;
		}

		charge += dt;
		if ( charge >= MaxChargeTime )
			Throw( aimAtCharge );
	}

	internal override bool Repeat( SceneTraceResult aim )
	{
		if ( thrown ) return false;
		Throw( aim );
		return true;
	}

	public override void End()
	{
		beep?.Stop();
		beep = null;
		base.End();
	}

	private void Throw( SceneTraceResult aim )
	{
		thrown = true;
		charged = MathF.Min( charge, MaxChargeTime );
		beep?.Stop();
		beep = null;
		// The base refuses an aim shorter than the throw can leave at; the charge is spent either way.
		if ( !base.Cast( aim ) )
			Finish();
	}

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		var radius = Property( "Radius", 7f * DeadlockHeroData.UnitsPerMeter );
		var full = Scaled( "MaxDamage", Property( "MaxDamage", 100f ) );
		var ramp = Math.Clamp( charged / MathF.Max( ChargeForFullDamage, 0.01f ), 0f, 1f );
		var damage = full * MathX.Lerp( MinDamagePercent, 1f, ramp );

		Play( Slot.ImpactParticle, at, Rotation.Identity, false );
		DamageArea( at, radius, damage );
		BlastJump( at, radius );
		Finish();
	}

	// Metres a second the blast lifts the thrower by their stance. It is a launch and not a toss: the entry names no
	// direction, so up is the one the three fields can mean on their own.
	private void BlastJump( Vector3 at, float radius )
	{
		if ( !Hero.IsValid() || (Hero.WorldPosition - at).Length > radius + Hero.Radius ) return;

		var speed = Hero.IsCrouching ? Property( "BlastJumpVelocityCrouch", 30f * DeadlockHeroData.UnitsPerMeter )
			: Hero.Controller.IsValid() && !Hero.Controller.IsOnGround ? Property( "BlastJumpVelocity", 25f * DeadlockHeroData.UnitsPerMeter )
			: Property( "BlastJumpVelocityGround", 20f * DeadlockHeroData.UnitsPerMeter );
		if ( speed <= 0f ) return;
		Toss( Hero.GameObject, Vector3.Up * speed );
	}

	private float MaxChargeTime => MathF.Max( Property( "MaxChargeTime", 2f ), 0.01f );

	// Both of the charge's numbers sit at the entry's top level under their own names, not with the other ability
	// properties: the hold that reaches full damage, and the share of the blast a throw with no hold deals.
	private float ChargeForFullDamage => Slot.Data?.GetFloatProperty( "m_flChargeForMaxDamage", 1.5f ) ?? 1.5f;

	private float MinDamagePercent => Math.Clamp( Slot.Data?.GetFloatProperty( "m_flMinDamagePercent", 0.25f ) ?? 0.25f, 0f, 1f );

	private KVObject ChargeModifier => Slot.Data?.GetSubCollection( "m_ChargeBombModifier" );
}
