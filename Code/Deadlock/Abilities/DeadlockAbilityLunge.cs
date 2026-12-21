using System;

namespace Deadlock;

/// <summary>
/// The Fencer's Lunge (ability_fencer_lunge), held from the press to the release: a stab that carries the hero
/// DashRange (5m) at DashSpeed (1100) and cuts the line SlashLength (13m) ahead along SlashRadius (1.6m). The hold
/// pays the damage: BaseDamage (25) climbing to MaxDamageBeforePerfect (40) from HoldDurationMin (0.25) to
/// PerfectHoldTimeStart (0.525), and PerfectDamage (65) for a release inside the next PerfectWindowDuration (0.25),
/// which lands m_PerfectImpactParticle and m_strPerfectDamageHitSound in place of m_DashImpactEffect and
/// m_strSlashImpactSound. A hold run out to HoldDurationMax (1.1) releases itself and is not perfect. This mount has
/// no verb for a held slot, so the slot's own second press is the release (a press on a running cast already goes
/// back to it). The charge plays m_strChargeSound's loop and m_SwordChargeEffect, and m_GlintParticle with
/// m_strChargeGlintSound marks the window opening.
/// <para>
/// The series is MaxStabs (3) lunges. A press after a stab opens the next hold and pays no cooldown, and the press
/// that opens each stab after the first has to come inside RecastTime (5) of the first cast: the server class keeps
/// one m_RecastEndTime beside a remaining-cast count, so the five seconds is one span from that cast and not five
/// seconds per stab. A parry the hero lands inside the span takes ParryCooldownReduction (5) off what is left of
/// the slot's cooldown.
/// </para>
/// </summary>
public sealed class DeadlockAbilityLunge : DeadlockAbility
{
	private Vector3 direction;
	private float held;
	private float left;
	private float damage;
	private float recastLeft;
	private int stabs;
	private bool holding;
	private bool glinted;
	private bool cut;
	private bool perfect;
	private DeadlockParticleEffect trail;
	private DeadlockParticleEffect charge;
	private DeadlockParticleEffect glint;
	private DeadlockSoundVoice hum;

	public override bool ClaimsMovement => left > 0f;

	public DeadlockAbilityLunge( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	// The second press comes back to the hold and to the wait between two stabs of the series; the dash takes
	// neither.
	internal override bool TakesRepeat => holding || Recasting;

	// The stabs the series has left after the one in flight, under the context the entry's hint names, so the
	// count falls by one each time a hold opens; the last stab's hold has none left and shows no hint.
	internal override (string Context, int Left)? RepeatHint
		=> TakesRepeat && MaxStabs - stabs > 0 ? ("attacks_left", MaxStabs - stabs) : null;

	/// <summary>The charge bar the entry's own HUD panel draws (a PROGRESS element over the hold).</summary>
	internal override (string Name, float Elapsed, float Total, bool Channeling)? CastProgress
		=> holding ? (Slot.Data?.GetStringProperty( "m_strName" ) ?? Slot.Key, held, HoldDurationMax, false) : null;

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "DashRange" ) <= 0f || Property( "DashSpeed" ) <= 0f || Property( "SlashLength" ) <= 0f ) return false;

		stabs = 0;
		recastLeft = RecastTime;
		Begin();
		return true;
	}

	internal override bool Repeat( SceneTraceResult aim )
	{
		if ( holding )
		{
			Release();
			return true;
		}
		if ( !Recasting ) return false;

		Begin();
		return true;
	}

	// Between two stabs: the dash has landed, the series is short of MaxStabs and the window is still open.
	private bool Recasting => !holding && cut && left <= 0f && stabs < MaxStabs && recastLeft > 0f;

	public override void Tick( float dt )
	{
		// The window runs from the first cast whatever the cast is doing, the way m_RecastEndTime is one stamp.
		recastLeft = MathF.Max( 0f, recastLeft - dt );

		if ( holding )
		{
			held += dt;
			// A stun interrupts the charge (m_bitsInterruptingStates: MODIFIER_STATE_STUNNED).
			if ( Hero.KnockedOut || DeadlockStatus.IsStunned( Hero.GameObject ) )
			{
				holding = false;
				Finish();
				return;
			}
			if ( !glinted && held >= PerfectStart )
			{
				glinted = true;
				glint = Play( Slot.Data?.GetStringProperty( "m_GlintParticle" ), Hero.WorldPosition, Rotation.LookAt( direction ), true );
				PlaySound( Slot.Data?.GetStringProperty( "m_strChargeGlintSound" ) );
			}
			// A hold no release comes for is the game's own max hold, not a perfect one.
			if ( held >= HoldDurationMax )
			{
				PlaySound( Slot.Data?.GetStringProperty( "m_strMaxHoldSweetener" ) );
				Release();
			}
			return;
		}

		if ( left > 0f || Recasting ) return;
		if ( cut ) Finish();
	}

	public override void Move( float dt )
	{
		if ( left <= 0f ) return;

		var speed = Property( "DashSpeed", 1100f );
		var step = MathF.Min( speed * dt, left );
		left -= step;

		var controller = Hero.Controller;
		var velocity = direction * speed;
		velocity = velocity.WithZ( controller.IsOnGround ? 0f : controller.Velocity.z - Hero.EffectiveGravity * dt );
		controller.Velocity = velocity;
		controller.Move();

		if ( left <= 0f )
			Cut();
	}

	public override void End()
	{
		DeadlockHero.StopEffect( ref trail );
		DeadlockHero.StopEffect( ref charge );
		DeadlockHero.StopEffect( ref glint );
		hum?.Stop();
		hum = null;
		holding = false;
		left = 0f;
		cut = false;
		recastLeft = 0f;
		stabs = 0;
	}

	// A successful parry shortens the slot's cooldown by ParryCooldownReduction, which is stated in seconds, so the
	// share the refund takes is that over what is left of the timer.
	internal override void OnParry()
	{
		if ( recastLeft <= 0f ) return;

		var reduction = Property( "ParryCooldownReduction" );
		var bound = Hero.SlotIndexOf( Slot );
		if ( reduction <= 0f || bound < 0 ) return;

		var remaining = Hero.SignatureCooldownRemaining( bound );
		if ( remaining <= 0f ) return;

		Hero.RefundChannelCooldown( Slot, reduction / remaining );
	}

	// One lunge of the series: the press that starts it opens the hold.
	private void Begin()
	{
		stabs++;
		direction = Rotation.FromYaw( Hero.EyeAngles.yaw ).Forward;
		held = 0f;
		left = 0f;
		cut = false;
		glinted = false;
		perfect = false;
		holding = true;
		charge = Play( Slot.Data?.GetStringProperty( "m_SwordChargeEffect" ), Hero.WorldPosition, Rotation.LookAt( direction ), true );
		hum = Loop( Slot.Data?.GetStringProperty( "m_strChargeSound" ) );
		Hero.Trigger( Slot.CastAction );
	}

	// The release: which band the hold paid, then the dash that carries the stab.
	private void Release()
	{
		holding = false;
		hum?.Stop();
		hum = null;
		DeadlockHero.StopEffect( ref charge );
		DeadlockHero.StopEffect( ref glint );

		var hold = Math.Clamp( held, HoldDurationMin, HoldDurationMax );
		perfect = hold >= PerfectStart && hold <= PerfectStart + Property( "PerfectWindowDuration", 0.25f );
		damage = Damage( hold, perfect );

		direction = Rotation.FromYaw( Hero.EyeAngles.yaw ).Forward;
		left = MathF.Max( Property( "DashRange", 5f * DeadlockHeroData.UnitsPerMeter ), 1f );
		cut = false;
		trail = Play( Slot.Data?.GetStringProperty( "m_DashTrailEffect" ), Hero.WorldPosition, Rotation.LookAt( direction ), true );
		PlaySound( Slot.Data?.GetStringProperty( "m_strDashStart" ) );
	}

	// The charge's damage as the hold leaves it: PerfectDamage inside the window, and from BaseDamage to
	// MaxDamageBeforePerfect across the hold before it.
	private float Damage( float hold, bool perfect )
	{
		if ( perfect ) return Scaled( "PerfectDamage", Property( "PerfectDamage", 65f ) );

		var low = Scaled( "BaseDamage", Property( "BaseDamage", 25f ) );
		var high = Scaled( "MaxDamageBeforePerfect", Property( "MaxDamageBeforePerfect", 40f ) );
		var ramp = MathF.Max( PerfectStart - HoldDurationMin, 0.01f );
		return MathX.Lerp( low, high, Math.Clamp( (hold - HoldDurationMin) / ramp, 0f, 1f ) );
	}

	/// <summary>The stab itself: the line ahead, the damage the hold paid, and the swing's own effects.</summary>
	private void Cut()
	{
		cut = true;
		var from = Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.6f);
		var end = from + direction * Property( "SlashLength", 13f * DeadlockHeroData.UnitsPerMeter );
		var reach = Property( "SlashRadius", 1.6f * DeadlockHeroData.UnitsPerMeter ) + Hero.Radius;
		var facing = Rotation.LookAt( direction );
		var impact = perfect ? Slot.Data?.GetStringProperty( "m_PerfectImpactParticle" ) : Slot.Data?.GetStringProperty( "m_DashImpactEffect" );
		var sound = perfect ? Slot.Data?.GetStringProperty( "m_strPerfectDamageHitSound" ) : Slot.Data?.GetStringProperty( "m_strSlashImpactSound" );

		Play( Slot.Data?.GetStringProperty( "m_SlashSwingEffect" ), Hero.WorldPosition, facing, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strSlashStart" ) );

		var hit = false;
		foreach ( var target in LineTargets( from, end, reach ) )
		{
			var victim = target.GetComponentInParent<Component.IDamageable>();
			var strike = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = damage };
			strike.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( target, strike );
			victim.OnDamage( strike );
			Play( impact, target.WorldPosition, facing, false );
			hit = true;
		}

		if ( hit )
			PlaySound( sound);
	}

	private float HoldDurationMin => Property( "HoldDurationMin", 0.25f );

	private float HoldDurationMax => Property( "HoldDurationMax", 1.1f );

	private float PerfectStart => Property( "PerfectHoldTimeStart", 0.525f );

	private float RecastTime => Property( "RecastTime", 5f );

	private int MaxStabs => Math.Max( 1, (int)Property( "MaxStabs", 3f ) );
}
