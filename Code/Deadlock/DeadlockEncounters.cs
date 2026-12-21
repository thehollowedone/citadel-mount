using System;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;

namespace Deadlock;

/// <summary>One population budget per map, shared by all players on the host.</summary>
[Hide]
public sealed partial class DeadlockEncounters : Component
{
	public sealed class Spot
	{
		[Property] public GameObject Anchor { get; set; }
		[Property] public Rotation? PracticeFacing { get; set; }
		[Property] public GameObject Center { get; set; }
		[Property] public DeadlockCapturePoint Capture { get; set; }
		public bool Suspended => Capture.IsValid() && Capture.HoldsCamp;
		[Property] public DeadlockNeutralProfile Profile { get; set; }
		[Property] public float Respawn { get; set; } = 45;
		[Property] public float InitialDelay { get; set; }
		internal CampSlotState State { get; } = new();
		[Property] public string Camp { get; set; }
		[Property] public string Slug { get; set; }
		[Property] public string HeroTitle { get; set; }
		[Property] public string HeroModel { get; set; }
		[Property] public float HeroHealth { get; set; }
		[Property] public float Scale { get; set; } = 1;

		private float[] baseDamage;

		// Growth multiplies the numbers the profile was built with, never its own last result.
		internal void ScaleDamage( float scale )
		{
			if ( Profile is null ) return;
			baseDamage ??= [Profile.Damage, Profile.Power, Profile.Dps, Profile.MeleeDamage];
			Profile.Damage = baseDamage[0] * scale;
			Profile.Power = baseDamage[1] * scale;
			Profile.Dps = baseDamage[2] * scale;
			Profile.MeleeDamage = baseDamage[3] * scale;
		}
	}

	[Property] public List<Spot> Spots { get; set; } = [];
	[Property] public bool Training { get; set; }
	[Property] public bool UseCampStartTimes { get; set; }
	public int ActiveCount => active.Count;

	private readonly Dictionary<Spot, GameObject> active = [];
	private bool initialized;
	private readonly HashSet<string> missing = [];
	private float next;
	private DeadlockPracticeTarget[] defences;
	private readonly List<BaseCombatNpc> visitors = [];
	private readonly List<Vector3> observers = [];
	private readonly List<Spot> retired = [];
	private readonly List<(Spot Spot, float Distance, int Index)> candidates = [];

	// A broken prop can disappear in this tick. Keep any unpaid amount on the map
	// instead, with one entry per static drop position even across repeated respawns.
	private readonly Dictionary<Vector3, int> unpaid = [];
	private float retryDrop;

	// The powerup deck a container's winning roll deals from: the pickups the current band holds that are still in
	// the deck, and the band they were dealt from. One card is taken per won break and the deck is dealt again when
	// it runs out, which is what keeps a run of three from repeating a pickup.
	private readonly List<DeadlockPowerupLoot> deck = [];
	private int deckMinute = int.MinValue;
	private readonly HashSet<string> unnamedStats = [];
	internal event Action RemovingMap;
	private DeadlockSoulLedger midtownLedger;
	UnitBarPlates unitBars;

	// A map on its way out spawns nothing. Clear() re-arms the spawner (initialized false, next 0), so a tick
	// that still runs during the teardown would clone the practice pair into a scene that no longer owns it.
	private bool unloading;

	protected override void OnEnabled()
	{
		unloading = false;
		if ( Scene.IsEditor || !Networking.IsHost || Training || !GetComponent<DeadlockLaneRoutes>( true ).IsValid() ) return;
		midtownLedger = Scene.GetSystem<DeadlockSoulLedger>();
		midtownLedger.Midtown = this;
	}

	protected override void OnDestroy()
	{
		unloading = true;
		if ( ReferenceEquals( midtownLedger?.Midtown, this ) ) midtownLedger.Midtown = null;
		unitBars?.Destroy();
		RemovingMap?.Invoke();
		RemovingMap = null;
		// The actors are scene-root clones the map owns; the map can be destroyed without the disable that
		// would otherwise clear them.
		Clear();
	}

	internal void RefreshCampRewards( DeadlockLaneRoutes routes, bool reset )
	{
		if ( !Networking.IsHost ) return;
		if ( reset )
		{
			unpaid.Clear();
			retryDrop = 0;
		}
		int minute = BountyMinute( routes );
		foreach ( var (spot, actor) in active )
		{
			if ( spot.Profile == null || !actor.IsValid() || actor.GetComponent<MountedPlantNpc>( true ) is not { } defender ) continue;
			int value = CampValue( spot.Profile, minute );
			if ( defender.CampBounty != value ) defender.CampBounty = value;
		}
	}

	/// <summary>Per-minute camp health growth, the game's own default.</summary>
	const float NeutralHealthGrowth = 2.1f;

	/// <summary>neutral_base.m_NeutralDamageGrowth.m_flDamageGrowthPctPerMin.</summary>
	const float NeutralDamageGrowth = 0.5f;

	// citadel_player_neutral_gold_drop_min = 50 grown by _increase_per_minute = 5: the floor a
	// neutral camp pays however small its own VData reward is.
	const int NeutralGoldDropMin = 50;
	const int NeutralGoldDropMinGrowth = 5;

	private DeadlockLaneRoutes lanes;
	private int growthMinute = -1;

	// A camp's shots, burst, beam and melee all climb 0.5% a minute while the round runs. The
	// profile is the live object every spawn of the spot reads, so scaling it reaches units
	// already standing in the camp as well as the next spawn.
	private void GrowCamps()
	{
		if ( !lanes.IsValid() ) lanes = GetComponent<DeadlockLaneRoutes>();
		int minute = BountyMinute( lanes );
		if ( minute == growthMinute ) return;
		growthMinute = minute;
		float scale = minute > 0 ? 1 + minute * NeutralDamageGrowth * .01f : 1;
		foreach ( var spot in Spots ) spot.ScaleDamage( scale );
	}

	static int BountyMinute( DeadlockLaneRoutes routes ) => routes is { Winner: > 0 } ? -1 :
		routes is { RoundLive: true } ? routes.RoundSeconds / 60 : 0;

	static int CampValue( DeadlockNeutralProfile profile, int minute )
	{
		if ( minute < 0 || profile is not { Reward: > 0 and <= 10000 } ) return 0;
		float growth = profile.RewardGrowth is > 0 and <= 100 ? profile.RewardGrowth : 0;
		float value = MathF.Round( profile.Reward * (1 + minute * growth * .01f) );
		return (int)Math.Clamp( MathF.Max( value, NeutralGoldDropMin + NeutralGoldDropMinGrowth * minute ), 1f, 10000f );
	}

	internal void RewardCamp( MountedPlantNpc npc, GameObject attacker )
	{
		if ( !Networking.IsHost || !Active || !attacker.IsValid() || attacker.Scene != Scene ||
			!attacker.GetComponentInParent<PlayerController>().IsValid() && !attacker.GetComponentInParent<DeadlockHero>().IsValid() ) return;
		var routes = GetComponent<DeadlockLaneRoutes>();
		if ( routes is { Winner: > 0 } ) return;
		foreach ( var (spot, actor) in active )
		{
			if ( actor != npc.GameObject || !spot.Anchor.IsValid() ) continue;
			int amount = CampValue( spot.Profile, BountyMinute( routes ) );
			if ( amount == 0 ) return;
			// Aggregate overflow by fixed spawn point, even when a defender dies away from home.
			DropReward( npc.WorldPosition, spot.Anchor.WorldPosition, amount );
			return;
		}
	}

	// A breakable pays what its own entry rolls, not a flat amount: the entry's percent chance, then one draw
	// from its pickup weights. Gold pays the pickup's value - small_gold_pickup 18 and 2 a minute,
	// big_gold_pickup 36 and 4 - and a lost roll plays the entry's fail cue so the player sees it lose. An
	// entry with no chance (the bell, the troll, the base) never rolls and never cues.
	internal void RewardBreakable( Vector3 position, MountedBreakableProp rules )
	{
		var routes = GetComponent<DeadlockLaneRoutes>();
		if ( routes is { Winner: > 0 } ) return;
		int minute = Math.Max( 0, BountyMinute( routes ) );

		// The mount's fallback for a breakable model the data does not describe, such as the crystal crate: no
		// entry means no roll to govern it, so it pays the small gold figure rather than silence. This is the
		// mount's own figure, not recovered behaviour.
		if ( rules is null )
		{
			DropReward( position, position, 18 + 2 * minute );
			return;
		}

		if ( !(rules.DropChance > 0) ) return;

		if ( Random.Shared.NextSingle() * 100 >= rules.DropChance )
		{
			rules.PlayRollFail();
			return;
		}

		// citadel_breakable_item_container carries the powerup deck instead of a pickup table: its win hands the
		// breaker one permanent stat from the band the match minute has reached.
		if ( rules.PowerupDecks.Length > 0 )
		{
			PayPowerup( rules, minute );
			return;
		}

		if ( rules.LootPickups.Length == 0 ) return;

		switch ( rules.Draw() )
		{
			case "small_gold_pickup": DropReward( position, position, 18 + 2 * minute ); return;
			case "big_gold_pickup": DropReward( position, position, 36 + 4 * minute ); return;
			// The turkey is a pickup to eat where it lands; the mount spawns no parade float to drop one, so
			// the breaker is credited its regen, 90 and 4 a minute, at once.
			case "turkey_pickup": Feed( rules.Breaker, 90 + 4 * minute ); return;
		}

		// A table whose pickups all weigh zero draws nothing, which is the candy cauldron: a roll that lost,
		// cued as one.
		rules.PlayRollFail();
	}

	// The same break with no rules to read, which is the entry-less case.
	internal void RewardBreakable( Vector3 position ) => RewardBreakable( position, null );

	// One card a winning break hands the breaker. The deck is dealt without replacement, so three draws never
	// repeat a pickup, and each card's share of a deck is its weight's share of the band.
	private void PayPowerup( MountedBreakableProp rules, int minute )
	{
		// Only a hero carries permanent stats, so a trooper's break leaves the deck as it was.
		var hero = rules.Breaker.IsValid() ? rules.Breaker.GetComponentInParent<DeadlockHero>() : null;
		if ( !hero.IsValid() || hero.KnockedOut ) return;

		var band = rules.PowerupDeckAt( minute );
		if ( band is null )
		{
			rules.PlayRollFail();
			return;
		}
		if ( deck.Count == 0 || deckMinute != band.Minute ) Deal( rules, band );
		if ( deck.Count == 0 )
		{
			rules.PlayRollFail();
			return;
		}

		var card = deck[0];
		deck.RemoveAt( 0 );
		Pay( card, hero );
	}

	/// <summary>A new match deals its own deck rather than paying the cards the last one left.</summary>
	internal void ForgetPowerupDeck()
	{
		deck.Clear();
		deckMinute = int.MinValue;
	}

	private void Deal( MountedBreakableProp rules, DeadlockPowerupDeck band )
	{
		deck.Clear();
		deckMinute = band.Minute;
		var pool = band.Pickups.Where( card => card is { Weight: > 0 } ).ToList();
		if ( pool.Count == 0 ) return;

		int size = Math.Clamp( rules.PowerupDeckSize, 1, pool.Count );
		while ( deck.Count < size )
		{
			float total = 0;
			foreach ( var card in pool ) total += card.Weight;
			float roll = Random.Shared.NextSingle() * total;
			int taken = pool.Count - 1;
			for ( var i = 0; i < pool.Count; i++ )
				if ( (roll -= pool[i].Weight) < 0 )
				{
					taken = i;
					break;
				}
			deck.Add( pool[taken] );
			pool.RemoveAt( taken );
		}
		Log.Info( $"The powerup deck from {band.Minute} minutes deals {string.Join( ", ", deck.Select( card => card.Pickup ) )}." );
	}

	private void Pay( DeadlockPowerupLoot card, DeadlockHero hero )
	{
		bool paid = false;
		for ( var i = 0; i < card.Stats.Length; i++ )
		{
			var stat = card.Stats[i];
			if ( hero.GrantPickup( stat, i < card.Amounts.Length ? card.Amounts[i] : 0f ) )
			{
				paid = true;
				continue;
			}
			if ( unnamedStats.Add( stat ) )
				Log.Info( $"{card.Pickup} pays {stat}, which the hero has no stat for: the pickup pays nothing." );
		}
		if ( !paid ) return;

		// The shop is where a hero's stats are summed, so one recipient there reaches the weapon, the cooldowns and
		// the ability scales with the new totals.
		Scene.GetAllComponents<DeadlockStore>().FirstOrDefault( store => store.Active )?.RecalculateGear( hero.GameObject, true );
		if ( !string.IsNullOrWhiteSpace( card.GainedSound ) )
			DeadlockMapAudio.PlayEvent( card.GainedSound, hero.WorldPosition );
	}

	private static void Feed( GameObject pawn, int health )
	{
		if ( !pawn.IsValid() || health <= 0 ) return;
		if ( pawn.GetComponentInParent<DeadlockHero>() is { } hero && hero.Health > 0 ) hero.Heal( health );
	}

	private void DropReward( Vector3 position, Vector3 retryAt, int amount )
	{
		if ( !Networking.IsHost || Scene.IsEditor || !float.IsFinite( position.LengthSquared ) || !float.IsFinite( retryAt.LengthSquared ) ) return;
		if ( unpaid.Count == 0 && DeadlockSouls.Emit( GameObject, null, amount, position ) ) return;
		unpaid[retryAt] = (int)Math.Min( int.MaxValue, (long)unpaid.GetValueOrDefault( retryAt ) + amount );
	}

	private void FlushBreakables()
	{
		if ( unpaid.Count == 0 || !Networking.IsHost || (retryDrop -= Time.Delta) > 0 ) return;
		retryDrop = .1f;
		for ( int i = 0; i < 4 && unpaid.Count > 0; i++ )
		{
			var drop = unpaid.First();
			int amount = Math.Min( drop.Value, 10000 );
			if ( !DeadlockSouls.Emit( GameObject, null, amount, drop.Key ) ) return;
			if ( drop.Value == amount ) unpaid.Remove( drop.Key );
			else unpaid[drop.Key] -= amount;
		}
	}

	private float NearestSquared( Spot spot )
	{
		if ( Training ) return 0;
		var position = spot.Anchor.WorldPosition;
		var nearest = float.PositiveInfinity;
		foreach ( var observer in observers ) nearest = Math.Min( nearest, observer.DistanceSquared( position ) );
		return nearest;
	}

	protected override void OnUpdate()
	{
		if ( Scene.IsEditor || unloading ) return;
		if ( !Application.IsDedicatedServer && Scene.Camera is { } cameraView )
			DrawNpcHealth( cameraView, new Vector2( Screen.Width, Screen.Height ) );
		FlushBreakables();
		FitPlayers();
		UpdateFlashlightShadows();
		if ( !Networking.IsHost || Time.Now < next )
			return;
		next = Time.Now + 0.5f;
		if ( LaneTestRunning && (Time.Now >= drillEnds || drillSpots.All( s => !active.TryGetValue( s, out var actor ) || !actor.IsValid() )) )
			EndLaneTest();
		if ( !initialized )
		{
			foreach ( var spot in Spots )
				spot.State.Reset( Time.Now, UseCampStartTimes && !Training ? spot.InitialDelay : 0 );
			initialized = true;
		}
		GrowCamps();
		AttachPatrons();

		if ( !Training )
		{
			foreach ( var npc in Scene.GetAllComponents<BaseCombatNpc>() )
				if ( npc.Active && (npc.Faction == Factions.Enemy || npc is MountedLaneTrooper { EscortSource: not null } or MountedLaneTrooper { LaneTeam: 2 or 3 }) ) visitors.Add( npc );
			// Objectives answer players on this cadence whether or not a wave is in the lane; a
			// tower that woke only for troopers never fired at anyone in free play.
			defences ??= GetComponentsInChildren<DeadlockPracticeTarget>( true ).Where( x => x.DefendsArea ).ToArray();
			foreach ( var target in defences )
				if ( target.IsValid() ) target.Defend( visitors );
			visitors.Clear();
		}

		observers.Clear();
		if ( !Training )
		{
			foreach ( var player in Scene.GetAllComponents<PlayerController>() )
				if ( player.Active ) observers.Add( player.WorldPosition );
			foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
				if ( hero.Active && !hero.KnockedOut ) observers.Add( hero.WorldPosition );
			if ( observers.Count == 0 && Scene.Camera is { } camera ) observers.Add( camera.WorldPosition );
		}
		foreach ( var (spot, actor) in active )
		{
			if ( !actor.IsValid() )
				spot.State.Died( Time.Now, Training ? 5 : spot.Respawn );
			else if ( Training && spot.Camp == "practice" &&
				actor.GetComponent<DeadlockTrainee>( true ) is not { Health: > 0 } )
			{
				// Sandbox may remove the NPC component while retaining its collision root.
				// A dead practice target must neither absorb traces nor occupy its spawn slot.
				actor.Destroy();
				spot.State.Died( Time.Now, 5 );
			}
			else if ( spot.Suspended || !spot.Anchor.IsValid() || !spot.Anchor.Active || NearestSquared( spot ) > 2200f * 2200f )
			{
				if ( !Training && actor.GetComponent<MountedPlantNpc>( true ) is { } creature )
					spot.State.Suspend( Time.Now, creature.Health, spot.Respawn );
				actor.Destroy();
			}
			else
				continue;
			retired.Add( spot );
		}
		foreach ( var spot in retired ) active.Remove( spot );
		retired.Clear();

		// Limit work on arrival and avoid spawning hundreds of NPCs when loading Midtown.
		int budget = Math.Min( 4, 24 - active.Count );
		if ( budget <= 0 ) return;
		for ( int index = 0; index < Spots.Count; index++ )
		{
			var spot = Spots[index];
			if ( spot.Suspended || !spot.Anchor.IsValid() || !spot.Anchor.Active || active.ContainsKey( spot )
				|| missing.Contains( spot.Slug ) || !spot.State.IsReady( Time.Now ) ) continue;
			var distance = NearestSquared( spot );
			if ( distance < 1600f * 1600f ) candidates.Add( (spot, distance, index) );
		}
		// Preserve authored order for ties, including the stationary practice pair.
		candidates.Sort( static (a,b) => a.Distance == b.Distance ? a.Index.CompareTo( b.Index ) : a.Distance.CompareTo( b.Distance ) );
		foreach ( var (spot, _, _) in candidates )
		{
			var count = 0;
			foreach ( var other in active.Keys )
				if ( other.Camp == spot.Camp && ++count == 6 ) break;
			if ( count >= 6 ) continue;
			if ( !Spawn( spot ) )
				continue;
			if ( --budget == 0 )
				break;
		}
		candidates.Clear();
	}

	private bool Spawn( Spot spot )
	{
		var slug = spot.Slug;
		if ( string.IsNullOrEmpty( slug ) || slug.Length > 72 || slug.Any( c => !char.IsAsciiLetterOrDigit( c ) && c != '_' ) )
			return false;
		var path = DeadlockMounts.Path( $"entities/npcs/{slug}.prefab" );
		if ( Sandbox.Mounting.Directory.Get( DeadlockMounts.Ident )?.GetByPath( path )?.Tags.Contains( "npc" ) != true
			|| PrefabFile.Load( path ) is not { } prefab )
		{
			if ( missing.Add( slug ) )
				Log.Warning( $"Deadlock: missing encounter prefab {path}." );
			return false;
		}
		var transform = spot.Anchor.WorldTransform;
		if ( Training && spot.Camp == "practice" )
		{
			if ( spot.PracticeFacing is { } facing ) transform.Rotation = facing;
			// Bot anchors can sit above the floor. Ignore props and players on respawn.
			var floor = Scene.Trace.Ray( transform.Position + Vector3.Up * 2, transform.Position - Vector3.Up * 64 )
				.WithTag( "dlterrain" ).WithoutTags( "trigger" ).Run();
			if ( floor.Hit && floor.Normal.z > 0.7f )
				transform.Position = floor.EndPosition;
		}
		transform.Scale *= Math.Clamp( spot.Scale, 0.25f, 4f );
		var actor = GameObject.Clone( prefab, new CloneConfig { Transform = transform, StartEnabled = false } );
		if ( actor.IsValid() && actor.GetComponent<MountedPlantNpc>( true ) is { } creature )
		{
			if ( spot.Profile != null )
			{
				creature.Configure( spot.Profile, spot.Center, this );
				int minute = BountyMinute( GetComponent<DeadlockLaneRoutes>() );
				creature.CampBounty = CampValue( spot.Profile, minute );
				// The game's citadel_neutral_health_growth_pct_per_min grows camp health as a round
				// runs; the default is 2.1 percent a minute, and camps respawn at the current minute.
				if ( minute > 0 ) creature.Health = creature.MaxHealth *= 1 + minute * NeutralHealthGrowth * .01f;
			}
			creature.Health = spot.State.HealthForSpawn( creature.Health );
		}
		if ( actor.IsValid() && Training && spot.Camp == "practice" &&
			actor.GetComponent<BaseCombatNpc>( true ) is { } combat )
		{
			// Configure only this disabled instance before network spawn. The menu prefab keeps
			// its senses, equipment, ability and normal combat behavior.
			actor.GetComponent<PracticeChampion>( true )?.Destroy();
			actor.GetComponent<Sandbox.Npcs.Layers.SensesLayer>( true )?.Destroy();
			var trainee = actor.Components.Create<DeadlockTrainee>();
			trainee.Faction = combat.Faction;
			trainee.Renderer = combat.Renderer;
			trainee.DisplayName = combat.DisplayName;
			trainee.MaxHealth = combat.MaxHealth;
			trainee.Health = combat.Health;
			if ( spot.HeroHealth is > 0 and <= 10000 &&
				DeadlockTraineePose.TryBind( trainee.Renderer, spot.HeroModel, null ) )
			{
				actor.GetComponent<MountedTrooperAnimator>( true )?.Destroy();
				trainee.Renderer.Tint = Color.White;
				trainee.DisplayName = actor.Name = spot.HeroTitle;
				trainee.Health = trainee.MaxHealth = spot.HeroHealth;
				// Report the NPC root for skeletal traces, even though the animated
				// renderer lives on its child. Physics queries still use the capsule.
				if ( trainee.Renderer.Model.HitboxSet?.All is { Count: > 0 } )
				{
					var boxes = actor.GetComponent<ModelHitboxes>( true ) ?? actor.Components.Create<ModelHitboxes>();
					boxes.Renderer = trainee.Renderer;
					boxes.Target = actor;
				}
				// Use the mounted hero's standing capsule instead of the trooper's mesh bounds.
				if ( actor.GetComponent<CapsuleCollider>( true ) is { } hull )
				{
					hull.Radius = 16;
					hull.Start = Vector3.Up * 16;
					hull.End = Vector3.Up * 56;
				}
			}
			combat.Destroy();
		}
		if ( !actor.IsValid() || !actor.NetworkSpawn( true, null ) )
		{
			if ( actor.IsValid() ) actor.Destroy();
			spot.State.Retry( Time.Now );
			return false;
		}
		active[spot] = actor;
		if ( Training && actor.GetComponent<BaseCombatNpc>( true ) is { } npc )
			foreach ( var player in switched.Values )
				if ( player.IsValid() ) SetSide( npc, player, true );
		return true;
	}

	// Overrides belong to the practice actors, never the global Sandbox factions.
	private readonly Dictionary<Guid, GameObject> switched = [];

	private static void SetSide( BaseCombatNpc npc, GameObject player, bool reverse )
	{
		if ( npc.Faction != Factions.Ally && npc.Faction != Factions.Enemy ) return;
		if ( reverse ) npc.SetRelationship( player, npc.Faction == Factions.Ally ? Disposition.Hostile : Disposition.Friendly, 10 );
		else npc.ClearRelationship( player );
	}

	internal void RefreshSide( Guid id, GameObject player )
	{
		if ( !switched.TryGetValue( id, out var previous ) || previous != player ) ChangeSide( id, player, true );
	}

	internal void ChangeSide( Guid id, GameObject player, bool reverse )
	{
		if ( !Networking.IsHost || !Training ) return;
		switched.Remove( id, out var old );
		if ( reverse ) switched[id] = player;
		foreach ( var actor in active.Values )
		{
			if ( !actor.IsValid() || actor.GetComponent<BaseCombatNpc>() is not { } npc ) continue;
			if ( old.IsValid() && old != player ) SetSide( npc, old, false );
			if ( player.IsValid() ) SetSide( npc, player, reverse );
		}
	}

	private bool patronsAttached;

	// The patron's weapon brain rides the patron itself. The map loader builds the target after
	// this component exists, so the latch closes on the tick a boss takes a brain, not on the first tick
	// that looks for one: closing early spends the only pass on a map that has no body yet.
	private void AttachPatrons()
	{
		if ( patronsAttached ) return;
		foreach ( var target in Scene.GetAllComponents<DeadlockPracticeTarget>() )
			if ( target.GetComponent<DeadlockEntity>() is { Classname: "npc_boss_tier3" } )
			{
				target.GameObject.Components.GetOrCreate<DeadlockPatron>().Target = target;
				patronsAttached = true;
			}
	}

	internal void AlertCamp( GameObject center, GameObject attacker )
	{
		foreach ( var (spot, actor) in active )
			if ( spot.Center == center && actor.IsValid() )
				actor.GetComponent<MountedPlantNpc>()?.Provoke( attacker );
	}

	internal bool CanAttack( GameObject center, MountedPlantNpc self, GameObject victim, int limit )
	{
		if ( limit <= 0 ) return true;
		int count = 0;
		foreach ( var (spot, actor) in active )
		{
			if ( spot.Center != center || !actor.IsValid() || actor.GetComponent<MountedPlantNpc>() is not { } npc ) continue;
			if ( npc == self ) return true;
			if ( npc.Focus == victim && ++count >= limit ) return false;
		}
		return true;
	}

	public void ResetPractice()
	{
		if ( !Training || !Networking.IsHost )
			return;
		Clear();
		next = Time.Now + 0.25f;
	}

	protected override void OnDisabled()
	{
		unloading = true;
		RestoreFlashlightShadows();
		RestorePlayers();
		switched.Clear();
		Clear();
		unitBars?.Destroy();
	}

	private void Clear()
	{
		EndLaneTest();
		if ( Networking.IsHost )
			foreach ( var actor in active.Values )
				if ( actor.IsValid() ) actor.Destroy();
		active.Clear();
		observers.Clear();
		visitors.Clear();
		retired.Clear();
		candidates.Clear();
		initialized = false;
		next = 0;
		missing.Clear();
		defences = null;
	}
}

/// <summary>A stationary, damageable practice actor. Taking damage must never start a pursuit.</summary>
[Hide]
public sealed class DeadlockTrainee : BaseCombatNpc
{
	protected override void SetupRelationships()
	{
		base.SetupRelationships();
		SetRelationship( Factions.Player, Faction == Factions.Ally ? Disposition.Friendly : Disposition.Hostile );
	}

	protected override BaseSchedule SelectSchedule() => GetSchedule<IdleSchedule>();

	protected override void OnDeath( IDamageable.DeathEvent death )
	{
		DeadlockHero.ReportKill( GameObject, death.DamageInfo.Attacker );
		base.OnDeath( death );
	}

	protected override void OnDamaged( IDamageable.DamageEvent damage )
	{
		// The combat implementation remembers the attacker as a hostile target.
	}
}
