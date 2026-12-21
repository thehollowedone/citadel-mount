using System;
using System.Collections.Generic;
using Sandbox.Npcs;

namespace Deadlock;

/// <summary>
/// The Nurse's Lurking Terror (ability_nurse_fear): a channel of AbilityChannelTime (7s) that lets the hero keep
/// walking (ChannelMoveSpeed 3.5 m/s) while every TickRate (0.15) it hits the ConeAngle (180) in front, out to
/// AbilityCastRange (35m), for DPS (60, spirit-scaled), a SlowPercent (30) and a FireRateSlow (30) over
/// DebuffDuration (2.2). A body in that gaze builds terror for BuildupTime (1.75) while it looks at the hero, at
/// LookBuildupScalePercent (35) once it has looked away past GazeLingerDuration (0.3), and cools over
/// BuildupDecayTime (10) when it leaves. Full terror makes it flee the hero for DebuffDuration (2.2, the key the
/// ability names FearDuration) plus FearDurationPerLeechStack (0.1) a leech stack, its travel turning at the fear
/// modifier's m_flSteerTurnRate (50) and lifts it to LaunchHeight (7.8m) under FallSpeedMax (1m/s) and AirDrag (3),
/// at AirControlAccelPercent (-50) of its air control. A body the gaze or the fear holds turns its camera no faster
/// than CameraTurnRateMax (15). A body facing away takes FacingAwayDamagePercent (50) of the damage unless it is
/// feared. The gaze modifier's mask (MODIFIER_STATE_DASH_DISABLED_DEBUFF, MODIFIER_STATE_SILENCE_MOVEMENT_ABILITES)
/// also stops a body in the cone from starting a dash or casting an ability that moves it; any other cast still
/// goes through.
/// </summary>
public sealed class DeadlockAbilityFear : DeadlockAbilityChannel
{
	private sealed class Terror
	{
		public GameObject Body;
		public float Buildup;
		public float Linger;
		public float DecayHold;
	}

	private float tickCarry;
	private float buildupCarry;
	private readonly List<Terror> terrors = [];
	private DeadlockParticleEffect aura;

	public DeadlockAbilityFear( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	// The modifier a body in the cone wears while it is watched, where m_SlowModifier is the one that lingers: this
	// one's mask names the states the gaze takes away.
	private KVObject Gaze => Slot.Data?.GetSubCollection( "m_GazeModifier" );

	protected override float ChannelTime => Property( "AbilityChannelTime", 7f );

	protected override bool Begin( SceneTraceResult aim )
	{
		if ( Property( "DPS" ) <= 0f || Property( "ConeAngle" ) <= 0f ) return false;

		tickCarry = 0f;
		buildupCarry = 0f;
		terrors.Clear();
		Play( Slot.Data?.GetStringProperty( "m_CastDelayParticle" ), Hero.WorldPosition, Rotation.FromYaw( Hero.EyeAngles.yaw ), false );
		aura = Play( Slot.Data?.GetStringProperty( "m_ChannelParticle" ), Hero.WorldPosition, Rotation.Identity, true );
		PlaySound( Slot.Data?.GetStringProperty( "m_strChannelSound" ) );
		Hero.Trigger( Slot.Data?.GetStringProperty( "m_strAG2ChannelingAction" ) ?? Slot.CastAction );
		return true;
	}

	protected override void ChannelTick( float dt )
	{
		TickDamage( dt );
		TickBuildup( dt );
	}

	private void TickDamage( float dt )
	{
		tickCarry -= dt;
		if ( tickCarry > 0f ) return;
		var tick = MathF.Max( Property( "TickRate", 0.15f ), 0.05f );
		tickCarry = tick;

		var states = Gaze?.GetStringProperty( "m_nEnabledStateMask" ) ?? "";

		// The slow outlasts the gaze by SlowLingerDuration, not by the fear's own DebuffDuration: every tick
		// refreshes it, so it ends half a second after the last one.
		var slow = new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Key,
			Duration = Property( "SlowLingerDuration", 0.5f ),
			SlowPercent = Property( "SlowPercent", 30f ),
			FireRatePercent = -Property( "FireRateSlow", 30f ),
			CameraTurnRateMax = Property( "CameraTurnRateMax", 15f ),
			// The gaze modifier's own mask holds the dash and silences the casts that move a body; both ride the
			// status the gaze applies, so neither outlives the slow the same tick leaves behind.
			MovementSilenced = states.Contains( "MODIFIER_STATE_SILENCE_MOVEMENT_ABILITES", StringComparison.Ordinal ),
			DashDisabled = states.Contains( "MODIFIER_STATE_DASH_DISABLED", StringComparison.Ordinal ),
			Particle = Slot.Data?.GetSubCollection( "m_SlowModifier" )?.GetStringProperty( "m_strParticleEffect" ),
		};

		var damage = Scaled( "DPS", Property( "DPS" ) ) * tick * Hero.ResourceDamageScale;
		var awayShare = Property( "FacingAwayDamagePercent", 100f ) * .01f;
		foreach ( var target in CaughtTargets() )
		{
			var share = FacingAway( target ) && !DeadlockStatus.IsFeared( target ) ? awayShare : 1f;
			if ( damage > 0f )
			{
				var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = damage * share };
				hit.Tags.Add( "ability" );
				DeadlockStatus.ScaleIncoming( target, hit );
				target.GetComponentInParent<Component.IDamageable>().OnDamage( hit );
				Hero.NotifyAbilityHit( target, damage * share );
			}
			DeadlockStatus.Apply( target, slow );
		}
	}

	private void TickBuildup( float dt )
	{
		buildupCarry -= dt;
		if ( buildupCarry > 0f ) return;
		var tick = MathF.Max( Property( "BuildupTickRate", 0.075f ), 0.025f );
		buildupCarry = tick;

		var caught = CaughtTargets();
		var decayHold = Slot.Data?.GetSubCollection( "m_BuildupModifier" )?.GetFloatProperty( "m_flBuildUpDecayDelay", 0.6f ) ?? 0.6f;
		foreach ( var target in caught )
		{
			var terror = Find( target );
			if ( terror is null )
			{
				terror = new Terror { Body = target };
				terrors.Add( terror );
			}

			terror.DecayHold = decayHold;
			var looked = LookingAt( target, terror.Buildup );
			if ( looked )
				terror.Linger = Property( "GazeLingerDuration", 0.3f );
			else if ( terror.Linger > 0f )
				terror.Linger = MathF.Max( 0f, terror.Linger - tick );

			// A look that just broke keeps the full rate for GazeLingerDuration, then builds at
			// LookBuildupScalePercent until it looks again.
			var rate = 1f / MathF.Max( .05f, Property( "BuildupTime", 1.75f ) );
			if ( !looked && terror.Linger <= 0f )
				rate *= Property( "LookBuildupScalePercent", 35f ) * .01f;

			terror.Buildup += rate * tick;
			if ( terror.Buildup < 1f ) continue;
			terror.Buildup = 0f;
			if ( DeadlockStatus.Apply( target, Fear() ) && DeadlockStatus.IsFeared( target ) )
				Throw( target );
		}

		for ( var i = terrors.Count - 1; i >= 0; i-- )
		{
			var terror = terrors[i];
			if ( !terror.Body.IsValid() || caught.Contains( terror.Body ) ) continue;
			// Out of the gaze the meter holds for the buildup modifier's decay delay, then cools by a full meter
			// over BuildupDecayTime.
			if ( terror.DecayHold > 0f )
			{
				terror.DecayHold = MathF.Max( 0f, terror.DecayHold - tick );
				continue;
			}
			terror.Buildup -= tick / MathF.Max( 1f, Property( "BuildupDecayTime", 10f ) );
			if ( terror.Buildup <= 0f ) terrors.RemoveAt( i );
		}
	}

	/// <summary>
	/// The enemies the gaze catches: the damage cone and the narrow sweep behind the caster that
	/// ExtraSweepConeAngle, ExtraSweepOffsetBehindCaster and ExtraSweepRange put there.
	/// </summary>
	private List<GameObject> CaughtTargets()
	{
		var caught = ConeTargets( Hero.EyeAngles.yaw, Property( "ConeAngle", 180f ),
			Property( "AbilityCastRange", 35f * DeadlockHeroData.UnitsPerMeter ) );

		var angle = Property( "ExtraSweepConeAngle", 0f );
		var range = Property( "ExtraSweepRange", 0f ) * DeadlockHeroData.UnitsPerMeter;
		if ( angle <= 0f || range <= 0f ) return caught;

		var forward = Rotation.FromYaw( Hero.EyeAngles.yaw ).Forward.WithZ( 0f ).Normal;
		var behind = Hero.WorldPosition - forward * Property( "ExtraSweepOffsetBehindCaster", 0f );
		foreach ( var target in ConeTargets( behind, Hero.EyeAngles.yaw + 180f, angle, range ) )
			if ( !caught.Contains( target ) )
				caught.Add( target );
		return caught;
	}

	/// <summary>
	/// Whether a body has the hero within its view: BuildupLookAngle across, narrowing to BuildupLookAngleFull as
	/// its terror fills, and BuildupLookAngleVertical off where it looks.
	/// </summary>
	private bool LookingAt( GameObject target, float buildup )
	{
		var view = ViewDirection( target );
		var eye = target.WorldPosition + Vector3.Up * 32f;
		var toHero = (Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * .6f)) - eye;

		var flatView = view.WithZ( 0f );
		var flatTo = toHero.WithZ( 0f );
		if ( flatView.Length < .01f || flatTo.Length < .01f ) return false;

		var across = MathX.Lerp( Property( "BuildupLookAngle", 80f ), Property( "BuildupLookAngleFull", 55f ),
			Math.Clamp( buildup, 0f, 1f ) );
		if ( MathF.Abs( MathX.DeltaDegrees( DeadlockHero.YawOf( flatView ), DeadlockHero.YawOf( flatTo ) ) ) > across )
			return false;

		var viewPitch = MathF.Asin( Math.Clamp( view.Normal.z, -1f, 1f ) ) * (180f / MathF.PI);
		var heroPitch = MathF.Asin( Math.Clamp( toHero.Normal.z, -1f, 1f ) ) * (180f / MathF.PI);
		return MathF.Abs( heroPitch - viewPitch ) <= Property( "BuildupLookAngleVertical", 65f );
	}

	/// <summary>Whether a body's own facing points away from the hero: the caster is behind it.</summary>
	private bool FacingAway( GameObject target )
	{
		var view = ViewDirection( target ).WithZ( 0f );
		var toHero = (Hero.WorldPosition - target.WorldPosition).WithZ( 0f );
		return view.Length > .01f && toHero.Length > .01f && view.Dot( toHero ) < 0f;
	}

	/// <summary>Where a body looks: a hero's camera angles, a pawn's own facing.</summary>
	private static Vector3 ViewDirection( GameObject target )
		=> target.GetComponentInParent<DeadlockHero>() is { } hero
			? Rotation.From( hero.EyeAngles ).Forward
			: target.WorldRotation.Forward;

	private Terror Find( GameObject body )
	{
		foreach ( var terror in terrors )
			if ( terror.Body == body )
				return terror;
		return null;
	}

	/// <summary>
	/// The fear a full gaze leaves: DebuffDuration is the fear's own length and every leech stack adds
	/// FearDurationPerLeechStack, the travel turning at the fear modifier's m_flSteerTurnRate.
	/// </summary>
	private DeadlockStatusSpec Fear()
	{
		var debuff = Slot.Data?.GetSubCollection( "m_DebuffModifier" );
		return new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = debuff?.GetStringProperty( "_class" ) ?? Slot.Key,
			Duration = Property( "DebuffDuration", 2.2f ) +
				Property( "FearDurationPerLeechStack", .1f ) * DeadlockLeechStacks.Count( Hero ),
			Flee = true,
			FleeFrom = Hero.WorldPosition,
			SteerTurnRate = debuff?.GetFloatProperty( "m_flSteerTurnRate", 0f ) ?? 0f,
			CameraTurnRateMax = Property( "CameraTurnRateMax", 15f ),
			AirControlPercent = Property( "AirControlAccelPercent", -50f ),
			Particle = debuff?.GetStringProperty( "m_DebuffParticle" ),
		};
	}

	/// <summary>
	/// Throws a body the fear just took: up to LaunchHeight (7.8m) and forward away from the hero at its own run
	/// speed, under the fall speed and the drag of the entry's own air physics. m_LaunchHeightCurve names no
	/// input the entry fixes, so the toss takes its profile at the fall's own end (0.8 of the height).
	/// </summary>
	private void Throw( GameObject body )
	{
		var away = (body.WorldPosition - Hero.WorldPosition).WithZ( 0f );
		var forward = away.Length > 4f ? away.Normal : Rotation.FromYaw( Hero.EyeAngles.yaw ).Forward.WithZ( 0f ).Normal;
		var gravity = body.GetComponentInParent<DeadlockHero>() is { } hero ? hero.EffectiveGravity : Hero.EffectiveGravity;
		var lift = MathF.Sqrt( 2f * gravity * LaunchHeight() );
		Toss( body, forward * RunSpeed( body ) + Vector3.Up * lift );
	}

	/// <summary>The height the fear lifts a body to: LaunchHeight (7.8m) times the top of the launch curve (0.8).</summary>
	private float LaunchHeight()
	{
		var curve = Slot.Data?.GetSubCollection( "m_LaunchHeightCurve" );
		var top = curve?.GetArray( "m_spline" ) is { Count: > 0 } points ? points[points.Count - 1].GetFloatProperty( "y" ) : 1f;
		return MathF.Max( 0f, Property( "LaunchHeight" ) * top );
	}

	// The speed a body carries into the throw: a hero's walk, a pawn's own run.
	private static float RunSpeed( GameObject body )
		=> body.GetComponentInParent<DeadlockHero>() is { Data: { } data } ? data.MaxMoveSpeed
			: body.GetComponentInParent<BaseNpc>()?.Movement is { } movement ? movement.RunSpeed : 0f;

	public override void End()
	{
		terrors.Clear();
		buildupCarry = 0f;
		DeadlockHero.StopEffect( ref aura );
		PlaySound( Slot.Data?.GetStringProperty( "m_strChannelEndSound" ) );
	}
}
