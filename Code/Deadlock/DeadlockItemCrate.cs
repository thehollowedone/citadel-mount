using System;
using System.Linq;

namespace Deadlock;

/// <summary>
/// One item crate the map marks with an item_crate_spawn entity: a breakable crate that opens on the
/// game's clock and pays whoever broke it. The clock is the game's own convars: citadel_crate_spawn_enabled
/// 1, citadel_crate_spawn_initial_delay 600, citadel_crate_respawn_interval 300, citadel_crate_reward_base
/// 250 and citadel_crate_reward_time_multiplier 70. The crates themselves are Midtown's six
/// item_crate_spawn entities (objective_position 0,1,4,5,6,7, loot_type 0).
/// </summary>
[Hide]
public sealed partial class DeadlockItemCrate : Component
{
	// The values the game ships for citadel_crate_spawn_initial_delay and citadel_crate_respawn_interval.
	// A map whose item_crate_spawn authors its own schedule sets the two below instead.
	internal const int ShippedInitialDelay = 600;
	internal const int ShippedRespawnInterval = 300;

	/// <summary>Round seconds before this crate opens (citadel_crate_spawn_initial_delay).</summary>
	[Property] public int InitialDelay { get; set; } = ShippedInitialDelay;

	/// <summary>Round seconds between one crate breaking and the next opening (citadel_crate_respawn_interval).</summary>
	[Property] public int RespawnInterval { get; set; } = ShippedRespawnInterval;

	private const int RewardBase = 250;
	private const int RewardPerMinute = 70;
	private const string CrateModel = "models/items/item_crate.vmdl";

	/// <summary>The entity's objective_position: which of the map's crate points this is.</summary>
	[Property] public int Slot { get; set; }
	[Property] public int LootType { get; set; }

	private static Model crate;
	private Prop prop;
	private GameObject brokenBy;
	private int nextSpawn = -1;

	/// <summary>True while a crate stands here and can be broken.</summary>
	internal bool Spawned => prop.IsValid() && prop.Health > 0;

	protected override void OnStart()
	{
		if ( Scene.IsEditor || (Networking.IsActive && !Networking.IsHost) ) return;
		Arm( Round()?.RoundSeconds ?? 0 );
	}

	private DeadlockLaneRoutes Round()
	{
		foreach ( var round in Scene.GetAllComponents<DeadlockLaneRoutes>() )
			if ( round.Active ) return round;
		return null;
	}

	private void Arm( int seconds ) => nextSpawn = seconds + InitialDelay;

	protected override void OnUpdate()
	{
		if ( Scene.IsEditor || !Networking.IsHost || Spawned ) return;
		var round = Round();
		if ( !round.IsValid() || !round.RoundLive ) return;
		if ( nextSpawn < 0 )
		{
			Arm( round.RoundSeconds );
			return;
		}
		if ( round.RoundSeconds < nextSpawn ) return;
		Spawn();
	}

	private void Spawn()
	{
		crate ??= Model.Load( DeadlockMounts.Path( CrateModel ) );
		if ( crate is not { IsValid: true, IsError: false } ) return;

		var go = new GameObject( false, "Item Crate" ) { NetworkMode = NetworkMode.Object };
		go.SetParent( GameObject, false );
		// A crate stands where its spawn entity was placed; nothing about it moves.
		go.WorldPosition = WorldPosition;
		go.Network.SetOwnerTransfer( OwnerTransfer.Fixed );
		prop = go.Components.Create<Prop>();
		prop.Model = crate;
		prop.Health = 1;
		prop.StartAsleep = true;
		prop.OnPropTakeDamage += Taken;
		prop.OnPropBreak += Broken;
		if ( Networking.IsActive && !go.NetworkSpawn( true, null ) )
		{
			prop = null;
			go.Destroy();
			nextSpawn = -1;
			return;
		}
		brokenBy = null;
		go.Enabled = true;
	}

	// Prop publishes the hit, with its attacker, before it subtracts the health: the breaker is recorded in
	// the same call stack that breaks this crate.
	private void Taken( DamageInfo hit )
	{
		if ( !Networking.IsHost || !prop.IsValid() || hit.Attacker is not { } attacker || !attacker.IsValid() ) return;
		brokenBy = attacker;
	}

	private void Broken()
	{
		if ( prop.IsValid() )
		{
			prop.OnPropBreak -= Broken;
			prop.OnPropTakeDamage -= Taken;
		}
		prop = null;
		if ( !Networking.IsHost ) return;
		int seconds = Round()?.RoundSeconds ?? 0;
		nextSpawn = seconds + RespawnInterval;
		if ( brokenBy.IsValid() ) Claim( brokenBy, seconds );
		brokenBy = null;
	}

	// The reward rides the clock: citadel_crate_reward_time_multiplier adds to the base each game
	// minute, and the loot is an item, so the crate pays the breaker the souls and then buys them one
	// random shop item they can carry.
	private void Claim( GameObject pawn, int seconds )
	{
		if ( DeadlockLaneRoutes.TeamFor( pawn ) is not (2 or 3) ) return;
		var ledger = Scene.GetSystem<DeadlockSoulLedger>();
		if ( ledger is null ) return;
		int team = DeadlockLaneRoutes.TeamFor( pawn );
		int reward = RewardBase + RewardPerMinute * (seconds / 60);
		ledger.Award( pawn, team, reward, unsecured: true );

		var store = Scene.GetAllComponents<DeadlockStore>().FirstOrDefault( s => s.Active );
		if ( !store.IsValid() || !TryLoot( ledger, store, pawn, team ) )
			return;
	}

	private bool TryLoot( DeadlockSoulLedger ledger, DeadlockStore store, GameObject pawn, int team )
	{
		var owned = store.Items( pawn );
		var candidates = store.ShopItems.Where( l => l.Active && l.Price > 0 && !DeadlockStore.Owned( owned, l.Key ) ).ToArray();
		if ( candidates.Length == 0 ) return false;
		var listing = candidates[Random.Shared.Next( candidates.Length )];
		// The crate pays for the item, so the wallet is credited its price first; a full inventory
		// keeps the souls instead.
		ledger.Award( pawn, team, listing.Price );
		return ledger.Purchase( pawn, listing.Key, listing.Price );
	}
}
