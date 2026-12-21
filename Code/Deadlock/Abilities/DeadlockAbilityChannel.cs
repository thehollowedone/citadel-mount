using System;

namespace Deadlock;

/// <summary>
/// A channeled cast: it runs for the ability's duration (the game keeps a channel's length in AbilityDuration) while
/// the hero moves at the game's channel movement, and the game's interrupting states
/// (<c>m_bitsInterruptingStates</c>, read as far as this package's states reach - a stun, a hold) end it early. The
/// game's cooldown rules for a broken channel ride along as <see cref="CooldownRefundScale"/> (its REFUND_FULL and
/// REFUND_HALF_COOLDOWN_ON_CHANNEL_INTERRUPT bits): the hero hands the interrupted slot its refund.
/// HOLDS_AT_MAX_CHANNEL rides as <see cref="HoldsAtMax"/>; with no verb to release a held channel, the base still
/// ends one at its duration.
/// </summary>
public abstract class DeadlockAbilityChannel : DeadlockAbility
{
	private float time;
	private float stateCarry;
	private DeadlockSoundVoice hum;
	private readonly bool interruptOnStun, interruptOnHold;
	private readonly bool holdsCaster;

	protected DeadlockAbilityChannel( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot )
	{
		// The game's state masks are pipe-joined words: "MODIFIER_STATE_STUNNED | MODIFIER_STATE_IS_ASLEEP".
		var states = slot?.Data?.GetStringProperty( "m_bitsInterruptingStates" ) ?? "";
		interruptOnStun = states.Contains( "MODIFIER_STATE_STUNNED" );
		interruptOnHold = states.Contains( "MODIFIER_STATE_IMMOBILIZED" );
		var behaviors = slot?.Data?.GetStringProperty( "m_AbilityBehaviorsBits" ) ?? "";
		HoldsAtMax = behaviors.Contains( "CITADEL_ABILITY_BEHAVIOR_HOLDS_AT_MAX_CHANNEL" );
		CooldownRefundScale =
			behaviors.Contains( "CITADEL_ABILITY_BEHAVIOR_REFUND_FULL_COOLDOWN_ON_CHANNEL_INTERRUPT" ) ? 1f :
			behaviors.Contains( "CITADEL_ABILITY_BEHAVIOR_REFUND_HALF_COOLDOWN_ON_CHANNEL_INTERRUPT" ) ? 0.5f : 0f;
		// ChannelMoveSpeed is a cap on the caster's own movement through the channel, in metres a second, and -1 is
		// the entries that name none. Zero is the ones that cannot move at all: citadel_ability_storm_cloud's 7 s
		// rain, ability_ult_combo's 2.4 s grab, citadel_ability_self_vacuum, citadel_ability_wrecker_garbage_suck.
		holdsCaster = Property( "ChannelMoveSpeed", -1f ) == 0f;
	}

	/// <summary>Whether an interrupt, a knockout or the hero's own work ended the channel before its duration.</summary>
	public bool Interrupted { get; private set; }

	/// <summary>How much of the slot's cooldown a broken channel hands back, the game's refund flags: 1 full, 0.5 half, 0 none.</summary>
	public float CooldownRefundScale { get; }

	/// <summary>The game's HOLDS_AT_MAX_CHANNEL: the channel would hold at full length instead of ending there.</summary>
	protected bool HoldsAtMax { get; }

	/// <summary>Seconds the channel lasts: the game keeps an ice beam's length in AbilityDuration, a storm cloud's
	/// in AbilityChannelTime.</summary>
	protected virtual float ChannelTime => Slot.Duration;

	/// <summary>How far the channel has got, for the HUD's cast bar: its length and whether it is past half.</summary>
	internal override (string Name, float Elapsed, float Total, bool Channeling)? CastProgress =>
		ChannelTime > 0 ? (Slot?.Data?.GetStringProperty( "m_strName" ) ?? Slot?.Key ?? "Channel", time, ChannelTime, true) : null;

	public override bool Cast( SceneTraceResult aim )
	{
		// The cast's own animation is the consumer's to trigger: the game splits a channel's cast and
		// channeling actions per ability.
		if ( ChannelTime <= 0f || !Begin( aim ) ) return false;
		// The game holds a channel's own hum (m_strChannelLoopSound) for the length of the channel.
		hum = Loop( Slot?.Data?.GetStringProperty( "m_strChannelLoopSound" ) );
		return true;
	}

	public override void Tick( float dt )
	{
		time += dt;

		// The channel's own state mask rides it, refreshed a little past its cadence so a channel a stun breaks
		// early takes the states with it instead of holding them for a length it never ran.
		stateCarry -= dt;
		if ( stateCarry <= 0f )
		{
			stateCarry = 0.25f;
			HoldCastStates( "m_bitsChannelEnabledStateMask", 0.3f );
		}
		if ( Hero.KnockedOut || Interrupts() )
		{
			Interrupted = true;
			if ( CooldownRefundScale > 0f )
				Hero.RefundChannelCooldown( Slot, CooldownRefundScale );
			Finish();
			return;
		}
		if ( time >= ChannelTime )
		{
			Finish();
			return;
		}
		ChannelTick( dt );
	}

	/// <summary>
	/// Whether the channel pins the caster where it cast: ChannelMoveSpeed 0 for the channel's whole length, keys
	/// and carried speed alike. The other channels cap the run instead (<see cref="MoveSpeedBonus"/>).
	/// </summary>
	public override bool HoldsCaster => holdsCaster && !Finished;

	public override float MoveSpeedBonus
	{
		get
		{
			// The game's channel movement, two shapes: a percent off the run (the ice beam's
			// ChannelSlowPercent), or a cap on it (the charged melee's ChannelMoveSpeed, minus one for unset).
			var run = Hero.Data.MaxMoveSpeed + Hero.GearMoveSpeed;
			var slowPercent = Property( "ChannelSlowPercent" );
			if ( slowPercent > 0f )
				return -run * slowPercent * 0.01f;
			var cap = Property( "ChannelMoveSpeed", -1f );
			if ( cap >= 0f )
				return MathF.Min( 0f, cap - run );
			return 0f;
		}
	}

	/// <summary>The channel's own start at the aimed point. False refuses the cast and leaves the slot untouched.</summary>
	protected abstract bool Begin( SceneTraceResult aim );

	/// <summary>The channel's own work, once per update while it lasts.</summary>
	protected abstract void ChannelTick( float dt );

	private bool Interrupts()
		=> interruptOnStun && DeadlockStatus.IsStunned( Hero.GameObject ) ||
			interruptOnHold && DeadlockStatus.IsHeld( Hero.GameObject );
}
