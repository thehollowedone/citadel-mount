using System;

namespace Deadlock;

/// <summary>
/// The urn (the game calls it the golden idol): a single carried object that drops on the comeback
/// clock, decays in the carrier's hands and cashes in at that team's return volume. Host-owned; clients
/// resolve their own effects from the replicated state.
/// </summary>
[Hide]
public sealed partial class DeadlockUrn : Component
{
	public enum Stage { Waiting, Dropping, Idle, Carried, Delivered, Expired }

	[Sync( SyncFlags.FromHost )] public Stage State { get; private set; }
	[Sync( SyncFlags.FromHost )] public int Next { get; private set; }
	[Sync( SyncFlags.FromHost )] public GameObject Carrier { get; private set; }
	[Sync( SyncFlags.FromHost )] public int CarrierTeam { get; private set; }
	[Sync( SyncFlags.FromHost )] public float Fresh { get; private set; }
	[Sync( SyncFlags.FromHost )] public int Delivered { get; private set; }
	[Sync( SyncFlags.FromHost )] public int AmberStacks { get; private set; }
	[Sync( SyncFlags.FromHost )] public int SapphireStacks { get; private set; }
	// The share of the leader's net worth, in percent, a side has to fall under before the drop's gate
	// opens — 0 while the gate is not what holds the urn. Synced because the plate that says why the urn
	// is not dropping is drawn on every machine and the thresholds are the host's.
	[Sync( SyncFlags.FromHost )] public int HeldGate { get; private set; }

	// m_IdolParams: the urn falls from this height over this many seconds, summoned by
	// soul_jar_summon and dropping on soul_jar_drop.
	private const float DropHeight = 1400;
	private const float DropSeconds = 12.5f;
	// citadel_item_pickup_idol.m_PickUpAura.m_flAuraRadius.
	private const float Reach = 70;
	// modifier_citadel_idol_walkback.m_flWaitTimeLimit: how long an untouched urn waits before it walks back.
	private const float IdleWait = 180;
	// citadel_idol_duration_until_decay / citadel_idol_decay_duration: the urn is worth its full value
	// for the first count, then spends the second one decaying to nothing.
	private const float UntilDecay = 45;
	private const float DecaySeconds = 45;
	// citadel_idol_orbs_to_spawn / citadel_idol_cashin_buff_count.
	private const int CashInOrbs = 10;
	private const int CashInStacks = 4;

	// Recovered: the drop is gated on the net-worth gap, re-read on the idol's own think. The think reads
	// citadel_golden_idol_balance_threshold_first_spawn = 0.85 while citadel_crate_spawn_initial_delay
	// (600 s, plus citadel_crate_respawn_interval when its flag is set) is still ahead of the clock it
	// reads, and citadel_golden_idol_balance_threshold = 0.9 once it is behind, re-reading every
	// citadel_idol_think_bias_interval = 10 s. A gated drop is not cancelled, it waits: FirstSpawn decides
	// when the gate is first asked, and the gate itself switches on the round clock.
	private const float FirstGate = .85f;
	private const float LaterGate = .9f;
	private const int ThinkInterval = 10;

	// The mount's numbers: the game schedules no drop. The idol's think publishes a net-worth tier,
	// re-read every citadel_idol_think_bias_interval (10 s), and its only clock is the item crate
	// spawner's: citadel_crate_spawn_initial_delay (600 s) plus citadel_crate_respawn_interval (300 s)
	// while the crate spawner's respawn flag is set. The think spends that clock on 0.85 against 0.9, not
	// on a drop time, and no citadel_idol or golden_idol convar holds a first-drop time or a repeat. 480
	// is citadel_tick_gold_start_time's default with nothing tying the idol to it, and 90 is the urn's
	// 45 s fresh window plus its 45 s decay.
	[Property] public int FirstSpawn { get; set; } = 480;
	[Property] public int Respawn { get; set; } = 90;

	// Unrecovered: the pot behind citadel_idol_orbs_to_spawn's ten orbs. No convar, VData field or literal states a
	// per-orb soul value; at runtime the pot exists only as integers on the golden idol's ability and holding
	// modifier, and the orbs pay through a spawner taking {goldToGive, numOrbs}, so the amount is computed at spawn
	// with a net-worth trailing bonus beside it - the shape the hero-kill orb pays in here. citadel_koth_reward_base
	// (1260), citadel_koth_reward_time_multiplier (222) and citadel_koth_reward_buff_count (0) are candidates, but no
	// shipped code was shown to read them, so they are not a recovered source. A mode sets the pot instead; at 0 the
	// cash-in pays nothing and only the buff stacks land.
	[Property] public int CashInSouls { get; set; }

	private DeadlockLaneRoutes routes;
	private Vector3 dropAt;
	private float dropElapsed, idleElapsed;
	private GameObject visual;
	// Where the carrier last held it: the urn's own transform stays at the anchor while carried, so the
	// expiry cue would otherwise land on a point the player who lost it never stood near.
	private Vector3 heldAt;
	private Stage shown = Stage.Waiting;
	private SoundHandle cue;
	// The reason the last drop could not start, so a map that cannot field an urn is named once, not counted down.
	private string missing;

	public string Status => State switch
	{
		// A held urn is not counting down to anything — the clock is re-armed every think — so the line
		// names the gap the drop is waiting for instead of a number that never runs out.
		Stage.Waiting when HeldGate > 0 => $"Urn held   needs a {HeldGate}% net worth gap",
		Stage.Waiting => $"Urn in {Math.Max( 0, Next - (routes.IsValid() ? routes.RoundSeconds : 0) )}s",
		Stage.Dropping => "Urn incoming",
		Stage.Idle => Fresh > 0 ? $"Urn waiting   {MathF.Ceiling( Fresh )}s" : "Urn decaying",
		// The fresh and decay windows run in the carrier's hands, so the line carries the clock the
		// carrier is on: without it the urn would look safe to hold until it vanished.
		Stage.Carried => $"Urn carried   {(CarrierTeam == 2 ? "Amber" : "Sapphire")}   {MathF.Ceiling( Fresh )}s",
		Stage.Delivered => "Urn cashed in",
		_ => "Urn returned",
	};

	internal void Restart( DeadlockLaneRoutes round, bool match )
	{
		routes = round;
		ClearVisual();
		cue?.Stop();
		cue = null;
		shown = Stage.Waiting;
		if ( !Networking.IsHost ) return;
		State = Stage.Waiting;
		Next = match ? Math.Max( 0, FirstSpawn ) : 0;
		HeldGate = 0;
		missing = null;
		Carrier = null;
		CarrierTeam = 0;
		Fresh = UntilDecay + DecaySeconds;
		Delivered = AmberStacks = SapphireStacks = 0;
		dropElapsed = idleElapsed = 0;
	}

	protected override void OnUpdate()
	{
		if ( Scene.IsEditor ) return;
		if ( Networking.IsHost && routes.IsValid() && routes.RoundLive ) Advance();
		if ( Application.IsDedicatedServer ) return;
		if ( shown != State )
		{
			var was = shown;
			shown = State;
			if ( State == Stage.Dropping )
				cue = DeadlockMapAudio.PlayEvent( "Soul.Urn.Spawn", Emitter, WorldPosition );
			if ( State == Stage.Delivered ) Expire();
			// An urn that ran out of window in someone's hands is the one expiry the carrier has no other
			// sign of: the drop is cued where it was last held, not at the anchor it never left.
			if ( State == Stage.Expired && was == Stage.Carried )
				cue = DeadlockMapAudio.PlayEvent( "Soul.Urn.Drop", Emitter, heldAt );
		}
		FollowVisual();
	}

	protected override void OnDisabled() => ClearVisual();

	private void Advance()
	{
		int now = routes.RoundSeconds;
		if ( State is Stage.Delivered or Stage.Expired )
		{
			if ( now < Next ) return;
			State = Stage.Waiting;
		}
		switch ( State )
		{
			case Stage.Waiting:
				if ( now < Next ) return;
				// The gate runs before the drop: an urn the gap does not call for is held back, not
				// skipped, and the clock re-asks on the idol's own think interval. Nothing bounds how
				// many thinks a round whose sides stay level spends here, so the gate that holds it is
				// published for the round's own status line to name.
				if ( !GapOpen() )
				{
					float gate = GateFor();
					HeldGate = (int)MathF.Round( (1 - gate) * 100 );
					Next = now + ThinkInterval;
					return;
				}
				HeldGate = 0;
				// A drop with nowhere to fall is re-asked on the think interval, the way the gate re-arms, and
				// named once: retrying every frame would hold the state with an elapsed clock and count the
				// status line down to zero for the rest of the round.
				if ( !Begin( out string reason ) )
				{
					Next = now + ThinkInterval;
					if ( reason != missing )
					{
						missing = reason;
						Log.Warning( $"Urn cannot drop: {reason}." );
					}
					return;
				}
				missing = null;
				return;

			case Stage.Dropping:
				dropElapsed += Time.Delta;
				float t = Math.Clamp( dropElapsed / DropSeconds, 0, 1 );
				WorldPosition = dropAt + Vector3.Up * (DropHeight * (1 - t));
				if ( t < 1 ) return;
				State = Stage.Idle;
				Fresh = UntilDecay + DecaySeconds;
				idleElapsed = 0;
				if ( !Application.IsDedicatedServer )
					cue = DeadlockMapAudio.PlayEvent( "Soul.Urn.Spawn.Complete", Emitter, WorldPosition );
				return;

			case Stage.Idle:
			case Stage.Carried:
				Fresh = Math.Max( 0, Fresh - Time.Delta );
				if ( State == Stage.Carried )
				{
					if ( !Holding() ) { Drop(); return; }
					if ( CashIn() ) return;
					// The same window that returns an untouched urn empties a carried one: holding it
					// pauses nothing, and at zero there is no value left to leave at the carrier's feet.
					if ( Fresh <= 0 ) Resolve( Stage.Expired );
					return;
				}
				idleElapsed += Time.Delta;
				if ( PickUp() ) return;
				// An untouched urn walks back once modifier_citadel_idol_walkback's wait limit runs out,
				// and its stored value is gone after the decay window.
				if ( idleElapsed >= IdleWait || Fresh <= 0 ) Resolve( Stage.Expired );
				return;
		}
	}

	// The game switches the threshold on the round clock, not on which urn this is: 0.85 while the item
	// crate spawner's first delay plus its respawn interval is still ahead, 0.9 behind it. Both numbers are
	// the placed spawner's own, so a map that schedules its crates differently moves the switch with them.
	private float GateFor() => routes.RoundSeconds < CrateDeadline ? FirstGate : LaterGate;

	// The last crate schedule in the scene to finish: every spawner the map placed has opened and re-armed
	// by then. A map that places none leaves only citadel_crate_spawn_initial_delay to read.
	private int CrateDeadline
	{
		get
		{
			int deadline = 0;
			foreach ( var crate in Scene.GetAllComponents<DeadlockItemCrate>() )
				if ( crate.IsValid() )
					deadline = Math.Max( deadline, crate.InitialDelay + crate.RespawnInterval );
			return deadline > 0 ? deadline : DeadlockItemCrate.ShippedInitialDelay;
		}
	}

	// The ledger needs two teams' worth to measure a gap, and stands the gate aside where it has none.
	private bool GapOpen()
	{
		// The ledger is a GameObjectSystem: the component query answers empty every frame.
		var ledger = Scene.GetSystem<DeadlockSoulLedger>();
		return ledger is null || ledger.IdolGapUnder( GateFor() );
	}

	// False with a reason when the map cannot field an urn at all: the cash-in has no station to pay through, or
	// there is no idol-return volume to drop between.
	private bool Begin( out string reason )
	{
		reason = null;
		if ( Scene.GetAllComponents<DeadlockOrbStation>().FirstOrDefault( s => s.Active ) is null )
		{
			reason = "the scene has no live orb station for the cash-in";
			return false;
		}
		if ( !TryAnchor( out dropAt ) )
		{
			reason = "the map holds no enabled idol-return volume";
			return false;
		}
		WorldPosition = dropAt + Vector3.Up * DropHeight;
		dropElapsed = 0;
		State = Stage.Dropping;
		Fresh = UntilDecay + DecaySeconds;
		if ( !Application.IsDedicatedServer ) Show( "particles/environment/soul_jar_summon.vpcf" );
		return true;
	}

	// The map authors no urn spawn point: the two citadel_trigger_idol_return volumes are the only idol
	// anchors it carries, so the urn drops between them and either team runs it home.
	private bool TryAnchor( out Vector3 point )
	{
		point = Vector3.Zero;
		var regions = Scene.GetAllComponents<DeadlockRegions>().FirstOrDefault();
		if ( !regions.IsValid() ) return false;
		Vector3 sum = default;
		int count = 0;
		foreach ( var region in regions.Volumes )
		{
			if ( region.Type != DeadlockRegions.Kind.IdolReturn || !region.Enabled ) continue;
			var at = region.Volume.WorldPosition;
			if ( !float.IsFinite( at.LengthSquared ) ) continue;
			sum += at;
			count++;
		}
		if ( count == 0 ) return false;
		point = sum / count;
		return true;
	}

	private bool PickUp()
	{
		if ( Scene.GetSystem<DeadlockSoulLedger>() is not { InRound: true } ) return false;
		if ( !TryCarrier( out var carrier ) ) return false;
		Attach( carrier, DeadlockLaneRoutes.TeamFor( carrier ) );
		return true;
	}

	// The urn is carried by whatever a player drives on this map: a DeadlockHero, or the pawn a plain
	// PlayerController holds when no hero is mounted on it. A hero-only scan let a sandbox pawn stand
	// on the urn and pick up nothing, so both are carriers and the round's own team resolver names
	// their side.
	private bool TryCarrier( out GameObject carrier )
	{
		carrier = null;
		GameObject found = null;
		float nearest = Reach * Reach;
		void Visit( GameObject pawn, float distance )
		{
			if ( !pawn.IsValid() || distance >= nearest ) return;
			nearest = distance;
			found = pawn;
		}
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
		{
			if ( !hero.Active || hero.KnockedOut || hero.IsProxy ) continue;
			Visit( hero.GameObject, hero.WorldPosition.DistanceSquared( WorldPosition ) );
		}
		foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
		{
			if ( pc.GetComponent<DeadlockHero>() is not null || !DeadlockSouls.Eligible( pc ) ) continue;
			Visit( pc.GameObject, pc.WorldPosition.DistanceSquared( WorldPosition ) );
		}
		if ( !found.IsValid() || DeadlockLaneRoutes.TeamFor( found ) is not (2 or 3) ) return false;
		carrier = found;
		return true;
	}

	private void Attach( GameObject carrier, int team )
	{
		Carrier = carrier;
		CarrierTeam = team;
		State = Stage.Carried;
	}

	private bool Holding()
	{
		if ( !Carrier.IsValid() || !Carrier.Active ) return false;
		var hero = Carrier.GetComponent<DeadlockHero>();
		if ( hero.IsValid() ) return !hero.KnockedOut;
		// A sandbox pawn holds the urn while the ledger would still pay it, which is the same test
		// every other carrier-aware system here uses.
		var pc = Carrier.GetComponent<PlayerController>();
		return pc.IsValid() && DeadlockSouls.Eligible( pc );
	}

	private bool CashIn()
	{
		if ( CarrierTeam is not (2 or 3) ) return false;
		var regions = Scene.GetAllComponents<DeadlockRegions>().FirstOrDefault();
		if ( !regions.IsValid() ) return false;
		bool home = false;
		foreach ( var region in regions.Volumes )
		{
			if ( region.Type != DeadlockRegions.Kind.IdolReturn || !region.Enabled ) continue;
			if ( !Holds( region.Volume, Carrier ) ) continue;
			// The map's return volumes carry no team number, so the side is whichever base the volume sits in.
			if ( Owner( regions, region ) != CarrierTeam ) continue;
			home = true;
			break;
		}
		if ( !home ) return false;
		Pay();
		return true;
	}

	private static bool Holds( ModelCollider brush, GameObject pawn )
	{
		var at = pawn.WorldPosition + Vector3.Up * 36;
		return brush.IsValid() && brush.FindClosestPoint( at ).DistanceSquared( at ) < .0001f;
	}

	// Midtown's idol-return volumes carry teamnumber 0, so a volume belongs to whichever team's base
	// sits nearest it; a map that does tag the volume keeps its own team.
	private static int Owner( DeadlockRegions regions, DeadlockRegions.Region region )
	{
		if ( region.Team is 2 or 3 ) return region.Team;
		var at = region.Volume.WorldPosition;
		if ( regions.Contains( DeadlockRegions.Kind.Base, at, team: 3 ) ) return 3;
		if ( regions.Contains( DeadlockRegions.Kind.Base, at, team: 2 ) ) return 2;
		float amber = float.MaxValue, sapphire = float.MaxValue;
		foreach ( var other in regions.Volumes )
		{
			if ( other.Type != DeadlockRegions.Kind.Base || !other.Enabled ) continue;
			float distance = other.Volume.WorldPosition.DistanceSquared( at );
			if ( other.Team == 2 ) amber = MathF.Min( amber, distance );
			else if ( other.Team == 3 ) sapphire = MathF.Min( sapphire, distance );
		}
		return amber == float.MaxValue || sapphire == float.MaxValue || amber == sapphire ? 0 : amber < sapphire ? 2 : 3;
	}

	private void Pay()
	{
		int team = CarrierTeam;
		State = Stage.Delivered;
		Delivered++;
		if ( team == 2 ) AmberStacks += CashInStacks;
		else SapphireStacks += CashInStacks;
		if ( Scene.GetAllComponents<DeadlockOrbStation>().FirstOrDefault( s => s.Active ) is { } station && CashInSouls > 0 )
		{
			// The pot is the whole of what the spawner's {goldToGive, numOrbs} divides, so the remainder rides the
			// first orbs rather than falling off a truncating divide, and a pot under ten souls fills what it can.
			int orbs = Math.Min( CashInOrbs, CashInSouls );
			int each = CashInSouls / orbs, extra = CashInSouls % orbs;
			var direction = WorldRotation.Right;
			for ( int i = 0; i < orbs; i++ )
				DeadlockSouls.LaunchLane( station, WorldPosition, direction, team, each + (i < extra ? 1 : 0), Carrier );
		}
		if ( !Application.IsDedicatedServer )
		{
			cue = DeadlockMapAudio.PlayEvent( "Soul.Urn.Spawn.Complete", Emitter, WorldPosition );
			Show( "particles/environment/soul_jar_return_location.vpcf" );
		}
		Carrier = null;
		CarrierTeam = 0;
		Next = routes.IsValid() ? routes.RoundSeconds + Math.Max( 1, Respawn ) : Next;
	}

	private void Drop()
	{
		Carrier = null;
		CarrierTeam = 0;
		State = Stage.Idle;
		idleElapsed = 0;
		if ( TryAnchor( out var point ) ) WorldPosition = point;
	}

	private void Resolve( Stage stage )
	{
		State = stage;
		Carrier = null;
		CarrierTeam = 0;
		Next = routes.IsValid() ? routes.RoundSeconds + Math.Max( 1, Respawn ) : Next;
	}

	private void Expire()
	{
		ClearVisual();
		cue?.Stop();
		cue = null;
	}

	// The body a cue belongs to: the carrier while it holds the urn, the urn's own place otherwise.
	private GameObject Emitter => Carrier.IsValid() ? Carrier : GameObject;

	private void FollowVisual()
	{
		if ( State is Stage.Delivered or Stage.Expired )
		{
			ClearVisual();
			return;
		}
		bool carried = State == Stage.Carried && Carrier.IsValid();
		if ( carried ) heldAt = Carrier.WorldPosition + Vector3.Up * 90;
		if ( !Application.IsDedicatedServer && !visual.IsValid() ) CreateVisual();
		if ( !visual.IsValid() ) return;
		visual.WorldPosition = carried ? heldAt : WorldPosition;
	}

	private void CreateVisual()
	{
		if ( DeadlockMounts.Path( "models/props_gameplay/idol_urn/idol_urn.vmdl" ) is not { Length: > 0 } path ) return;
		var model = Model.Load( path );
		if ( model is null || !model.IsValid() ) return;
		visual = new GameObject( GameObject, false, "Urn" ) { NetworkMode = NetworkMode.Never };
		visual.Components.Create<ModelRenderer>().Model = model;
		visual.Enabled = true;
	}

	private void Show( string particle )
	{
		if ( string.IsNullOrEmpty( particle ) || DeadlockParticleSystem.Load( particle ) is not { Definition: not null } fx ) return;
		var go = new GameObject( GameObject, false, "Urn effect" ) { NetworkMode = NetworkMode.Never };
		go.Components.Create<DeadlockParticleEffect>().Particle = fx;
		go.Enabled = true;
	}

	private void ClearVisual()
	{
		if ( visual.IsValid() ) visual.Destroy();
		visual = null;
	}
}
