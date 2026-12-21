using System;

namespace Deadlock;

/// <summary>
/// The number feed for a body that does not carry one of its own. DeadlockDamageNumbers adds this on the first hit
/// a body takes and refreshes the object so every machine holds the same channel, the way DeadlockStatus.Apply
/// leaves its host: the sequence numbers are what a machine reads to build its column, so the numbers a camp, a
/// shrine or a dummy shows are built, placed and pooled by the same code as a lane trooper's.
/// </summary>
[Hide]
public sealed partial class DeadlockDamageFeed : Component, DeadlockDamageNumbers.IChannel
{
	[Sync( SyncFlags.FromHost )] public int NumberDamageSeq { get; private set; }
	[Sync( SyncFlags.FromHost )] public float NumberDamageAmount { get; private set; }
	[Sync( SyncFlags.FromHost )] public DeadlockDamageNumbers.DamageKind NumberKind { get; private set; }

	GameObject DeadlockDamageNumbers.IChannel.Anchor => GameObject;
	int DeadlockDamageNumbers.IChannel.DamageSeq => NumberDamageSeq;
	float DeadlockDamageNumbers.IChannel.DamageAmount => NumberDamageAmount;
	DeadlockDamageNumbers.DamageKind DeadlockDamageNumbers.IChannel.Kind => NumberKind;

	// Recovery and the lethal confirm are the trooper's and the hero's own feedback; a body this feed was made
	// for reports neither.
	int DeadlockDamageNumbers.IChannel.HealSeq => 0;
	float DeadlockDamageNumbers.IChannel.HealAmount => 0;
	int DeadlockDamageNumbers.IChannel.LethalSeq => 0;
	GameObject DeadlockDamageNumbers.IChannel.LethalKiller => null;

	void DeadlockDamageNumbers.IChannel.PushNumber( DeadlockDamageNumbers.DamageKind kind, float amount )
	{
		NumberKind = kind;
		NumberDamageAmount = amount;
		NumberDamageSeq++;
	}

	void DeadlockDamageNumbers.IChannel.PushHeal( float amount ) { }

	void DeadlockDamageNumbers.IChannel.PushLethal( GameObject killer ) { }

	protected override void OnStart() => DeadlockDamageNumbers.Track( this );

	protected override void OnDestroy() => DeadlockDamageNumbers.Untrack( this );
}
