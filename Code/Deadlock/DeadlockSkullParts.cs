using System;

namespace Deadlock;

/// <summary>
/// The parts the Jar of the Dead runs on. ability_necro_hauntingskull carries its own resource pool instead of a
/// cooldown (m_AutoIntrinsicModifiers' modifier_ability_resource_pool, m_strMaxResourceProperty = ResourceCost),
/// and the pickups a nearby death leaves are what fill it: ResourcePerPickup (10) a part up to ResourceCost (120).
/// A cast costs the whole pool, so a full jar is the price and the readiness both. Parts are the caster's alone
/// and empty on a knockout.
/// </summary>
[Hide]
public sealed partial class DeadlockSkullParts : Component
{
	/// <summary>The slot this pool pays for, by the key scripts/abilities.vdata gives it.</summary>
	public const string JarKey = "ability_necro_hauntingskull";

	[Sync( SyncFlags.FromHost )] public float Parts { get; private set; }

	/// <summary>The pool's size: the entry's ResourceCost at the rank the slot is trained to.</summary>
	[Sync( SyncFlags.FromHost )] public float Cap { get; private set; }

	public DeadlockHero Owner { get; set; }

	/// <summary>Whether the jar holds a cast: ResourceCost is all of it, so a part short is a cast refused.</summary>
	public bool Full => Cap > 0f && Parts >= Cap - .001f;

	/// <summary>The pool a hero already carries, or null. This is the HUD's read: a client creates none.</summary>
	public static DeadlockSkullParts Of( DeadlockHero hero )
		=> hero.IsValid() && hero.GameObject.IsValid() ? hero.GameObject.GetComponent<DeadlockSkullParts>() : null;

	/// <summary>The pool this hero carries, made on the first part collected. Null off the host: the pool is paid there.</summary>
	public static DeadlockSkullParts On( DeadlockHero hero )
	{
		if ( !hero.IsValid() || !hero.GameObject.IsValid() ) return null;
		if ( Of( hero ) is { } existing ) return existing;
		if ( !Networking.IsHost ) return null;

		var pool = hero.GameObject.Components.Create<DeadlockSkullParts>();
		pool.Owner = hero;
		return pool;
	}

	/// <summary>Pays parts into the pool. A part that arrives past the top is lost: the entry states no store above it.</summary>
	internal void Gain( float parts, float cap )
	{
		if ( !Networking.IsHost || !Owner.IsValid() || !float.IsFinite( parts ) || parts <= 0f ) return;

		Cap = cap > 0f ? cap : Cap;
		if ( Cap <= 0f ) return;

		Parts = Math.Clamp( Parts + parts, 0f, Cap );
	}

	/// <summary>
	/// Takes the whole pool for a cast: ResourceCost is the cost of one, which is the reading the mount already
	/// gives an ability whose charges are built from its pool (DeadlockHero.ResourceCostOf).
	/// </summary>
	internal static void Spend( DeadlockHero hero )
	{
		if ( !Networking.IsHost || !hero.IsValid() ) return;
		if ( hero.GameObject.GetComponent<DeadlockSkullParts>() is { } pool )
			pool.Parts = 0f;
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || Parts <= 0f || !Owner.IsValid() || !Owner.KnockedOut ) return;
		Parts = 0f;
	}
}
