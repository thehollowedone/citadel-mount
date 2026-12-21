using System;

namespace Deadlock;

/// <summary>A host ledger scoped to this scene, published whole so every machine reads the same wallet.</summary>
public sealed class DeadlockSoulLedger : GameObjectSystem<DeadlockSoulLedger>
{
	// The host's answers, republished whole after every change: a client reads souls, the earned total the
	// level curve counts, owned slots and the round flag from these, never from the host-only maps below.
	[Sync( SyncFlags.FromHost )] public NetDictionary<Guid, int> Balances { get; private set; } = new();
	[Sync( SyncFlags.FromHost )] public NetDictionary<Guid, string> Owned { get; private set; } = new();
	// Souls a round has paid each account with its spending left in, which is what the level curve counts.
	[Sync( SyncFlags.FromHost )] public NetDictionary<Guid, int> Earnings { get; private set; } = new();
	[Sync( SyncFlags.FromHost )] public int Allowance { get; private set; }
	[Sync( SyncFlags.FromHost )] public bool InRound { get; private set; }

	// Missing accounts start with the map allowance. A stored zero is a spent balance.
	// Keep Midtown free play separate from both Hideout practice and the current round.
	private DeadlockEncounters midtown;
	internal DeadlockEncounters Midtown
	{
		get => midtown;
		set
		{
			if ( midtown == value ) return;
			midtown = value;
			Publish();
		}
	}
	// citadel_player_starting_gold: what a hero holds when the gates open (the one-on-one sandbox mode
	// has its own value, citadel_one_on_one_match_starting_gold).
	private const int StartingGold = 600;
	private int OpeningBalance => Midtown.IsValid() ? StartingGold : 0;
	private readonly Dictionary<Guid, int> balances = [], midtownBalances = [];
	private readonly Dictionary<Guid, int> round = [];
	// Souls spent on items, so net worth reads as souls on hand plus what they bought. Selling is
	// out-of-round only, so a round's spent total never has to give any back.
	private readonly Dictionary<Guid, int> spent = [];
	// Souls a round has paid an account, spending left in: the level curve counts earnings, not the wallet.
	private readonly Dictionary<Guid, int> earned = [];
	private bool firstBlood;
	// citadel_secure_gold_rate = 1 s, _percent = 0.00401, _fixed = 1.28, _fixed_growth = 0.08 a minute,
	// _behind_max_bonus = 0.75 over _behind_max_delta = 0.2 of the enemy team's average net worth.
	private const float SecurePeriod = 1f;
	private const float SecurePercent = .00401f;
	private const float SecureFixed = 1.28f;
	private const float SecureGrowth = .08f;
	private const float SecureBehindBonus = .75f;
	private const float SecureBehindDelta = .2f;
	// The game's death penalty pool (currency kind 3): an unsecured soul reaches the wallet and this
	// subtotal in the same credit, the secure tick lowers the subtotal, and death drops what is left. The
	// wallet is never fed from here, so a float holds the fraction a floor leaves for the next tick.
	private readonly Dictionary<Guid, float> carried = [];
	// One drop per knockout; respawning clears the mark.
	private readonly HashSet<Guid> fallen = [];
	private float secureClock;
	private readonly Dictionary<Guid, List<string>> practiceItems = [], midtownItems = [], matchItems = [];
	private Dictionary<Guid, List<string>> Inventory => InRound ? matchItems : Midtown.IsValid() ? midtownItems : practiceItems;
	internal event Action ChangedRound;

	internal IReadOnlyList<string> Slots( GameObject player ) =>
		player.IsValid() && player.Scene == Scene ? Held( Account( player ) ) : Array.Empty<string>();

	private IReadOnlyList<string> Held( Guid id ) => Networking.IsHost
		? Inventory.TryGetValue( id, out var items ) ? items : Array.Empty<string>()
		: Published( id );

	// A client's slots are the string the host published for the account, split once per published value.
	private readonly Dictionary<Guid, (string Raw, string[] Keys)> decoded = [];
	private string[] Published( Guid id )
	{
		if ( !Owned.TryGetValue( id, out var raw ) || string.IsNullOrWhiteSpace( raw ) ) return [];
		if ( decoded.TryGetValue( id, out var held ) && held.Raw == raw ) return held.Keys;
		decoded[id] = held = (raw, raw.Split( '\n', StringSplitOptions.RemoveEmptyEntries ));
		return held.Keys;
	}

	internal bool Purchase( GameObject player, string key, int price, string[] components = null )
	{
		if ( !Networking.IsHost || !player.IsValid() || player.Scene != Scene ) return false;
		bool dealer = key == DeadlockStore.DealerKey;
		if ( dealer ? !InRound || price != 0 : price <= 0 ) return false;
		var id = Account( player );
		if ( !dealer && !TryDebit( id, price ) ) return false;
		if ( AddSlot( FlexSlotsFor?.Invoke( player ) ?? FlexSlots, id, key, components ) )
		{
			if ( !dealer ) spent[id] = spent.GetValueOrDefault( id ) + price;
			Publish();
			return true;
		}
		// Nothing was granted, so the souls go back before the failed purchase is reported.
		if ( !dealer ) Refund( id, price );
		return false;
	}

	// Souls leave a wallet only here. The affordability check and the subtraction are one operation,
	// so no caller can debit an account past zero, and a purchase keeps the souls when no slot fits.
	// Spending also lowers the death penalty pool: the game clamps kind 3 to kind 0 on the same shelf.
	private bool TryDebit( Guid id, int amount )
	{
		int funds = Funds( id );
		if ( amount < 0 || funds < amount ) return false;
		Accounts[id] = funds - amount;
		if ( carried.TryGetValue( id, out float pool ) )
		{
			if ( pool > funds - amount ) carried[id] = Math.Max( 0, funds - amount );
			if ( !(carried[id] >= 1) ) carried.Remove( id );
		}
		return true;
	}

	internal bool Sell( GameObject player, string key, int refund )
	{
		if ( !Networking.IsHost || (!InRound && !Midtown.IsValid()) || !player.IsValid() ||
			player.Scene != Scene || key == DeadlockStore.DealerKey || refund <= 0 ) return false;
		var id = Account( player );
		if ( !Inventory.TryGetValue( id, out var slots ) || !slots.Remove( key ) ) return false;
		if ( slots.Count == 0 ) Inventory.Remove( id );
		Refund( id, refund );
		Publish();
		return true;
	}

	// Hideout borrows items. Never credit a sale or debit a player's practice souls.
	internal bool SetPracticeItem( GameObject player, string key, bool equip, string[] components = null )
	{
		if ( !Networking.IsHost || InRound || Midtown.IsValid() || !player.IsValid() || player.Scene != Scene ||
			string.IsNullOrEmpty( key ) || key == DeadlockStore.DealerKey ) return false;
		var id = Account( player );
		if ( equip )
		{
			if ( !AddSlot( FlexSlots, id, key, components ) ) return false;
			Publish();
			return true;
		}
		if ( !practiceItems.TryGetValue( id, out var slots ) || !slots.Remove( key ) ) return false;
		if ( slots.Count == 0 ) practiceItems.Remove( id );
		Publish();
		return true;
	}

	private bool AddSlot( int flex, Guid id, string key, string[] components )
	{
		if ( !Inventory.TryGetValue( id, out var slots ) ) Inventory[id] = slots = [];
		if ( DeadlockStore.Owned( slots, key ) ) return false;
		if ( components is { Length: > 0 } )
		{
			int slot = slots.FindIndex( part => components.Contains( part ) );
			if ( slot >= 0 )
			{
				slots[slot] = key;
				for ( int i = slots.Count - 1; i > slot; --i )
					if ( components.Contains( slots[i] ) ) slots.RemoveAt( i );
				return true;
			}
		}
		if ( !Fits( slots, key, flex ) ) return false;
		slots.Add( key );
		return true;
	}

	private const int BaseRowSlots = 4;
	private const int RowCeiling = 6;
	private const int FlexSlots = 4;
	// The round owns the team's unlock mask and hands the count down; practice keeps the flat allowance.
	internal Func<GameObject, int> FlexSlotsFor { get; set; }

	// hero_base.m_mapItemSlotInfo gives the three shop rows m_arMaxPurchasesForTier = [6, 6, 6], and the four flex
	// slots EFlexSlot_Slot01..Slot04 each open one more purchase in the row they are assigned to. The mount assigns a
	// free flex slot to whichever row is being bought from, so every row stays at the same floor until one is spent.
	// The game unlocks them on tier-2 kills, not on a clock: the tier2_destroyed handler sets the team's bit from the
	// victim team's remaining live objectives (DeadlockLaneRoutes.Match.cs:FlexSlotDown).
	/// <summary>
	/// Whether a purchase of the key would find a slot, by the test <see cref="Purchase"/> makes: the shop's own
	/// row limits and the team's flex slots. The store's card and its counter ask this rather than counting slots
	/// against a flat capacity, which is not the rule the debit plays by.
	/// </summary>
	internal bool FitsIn( GameObject player, string key, string[] components = null )
	{
		if ( !player.IsValid() || player.Scene != Scene || string.IsNullOrEmpty( key ) ) return false;
		var slots = Slots( player );
		if ( DeadlockStore.Owned( slots, key ) ) return false;
		if ( components is { Length: > 0 } )
			foreach ( var part in components )
				if ( slots.Contains( part ) ) return true;
		return Fits( slots, key, FlexSlotsFor?.Invoke( player ) ?? FlexSlots );
	}

	private bool Fits( IReadOnlyList<string> slots, string key, int flex )
	{
		string row = Row( key );
		// The hideout's equip-for-value browsing is not a match, and a key the shop gives no row keeps
		// the flat allowance it had before the rows existed.
		if ( row is null || (!InRound && !Midtown.IsValid()) ) return slots.Count < DeadlockStore.Capacity;
		var rows = new Dictionary<string, int>();
		foreach ( var held in slots )
			if ( Row( held ) is { } heldRow ) rows[heldRow] = rows.GetValueOrDefault( heldRow ) + 1;
		int flexed = 0;
		foreach ( int count in rows.Values ) flexed += Math.Max( 0, count - BaseRowSlots );
		return rows.GetValueOrDefault( row ) < Math.Min( RowCeiling, BaseRowSlots + Math.Clamp( flex, 0, FlexSlots ) - flexed );
	}

	private sealed record ShopEntry( string Row, int Price );
	private Dictionary<string, ShopEntry> shopItems;

	// An item's row and price only exist in the shop the loader filled, so one scan of it serves both
	// the slot rows and the round's net worth.
	private ShopEntry Shop( string key )
	{
		if ( shopItems is not { Count: > 0 } )
		{
			shopItems = new( StringComparer.Ordinal );
			void Add( string entryKey, string row, int price )
			{
				if ( !string.IsNullOrEmpty( entryKey ) && !string.IsNullOrEmpty( row ) )
					shopItems.TryAdd( entryKey, new( row, Math.Max( 0, price ) ) );
			}
			foreach ( var store in Scene.GetAllComponents<DeadlockStore>() )
			{
				foreach ( var item in store.Catalog ) Add( item.Key, item.Category, item.Price );
				foreach ( var listing in store.ShopItems ) Add( listing.Key, listing.Category, listing.Price );
				if ( store.DealerOffer is { } offer ) Add( offer.Key, offer.Category, offer.Price );
			}
		}
		return shopItems.GetValueOrDefault( key );
	}
	private string Row( string key ) => Shop( key )?.Row;
	private readonly HashSet<DeadlockSouls> live = [];
	public Func<GameObject, int> TeamOf { get; set; }
	private Dictionary<Guid, int> Accounts => InRound ? round : Midtown.IsValid() ? midtownBalances : balances;
	private int Funds( Guid id ) => Networking.IsHost
		? Accounts.GetValueOrDefault( id, OpeningBalance )
		: Balances.TryGetValue( id, out var held ) ? held : Allowance;

	// Deltas are how the containers travel; their contents are the host's whole answer, so a client never
	// has to apply a change it missed.
	private void Publish()
	{
		if ( !Networking.IsHost ) return;
		Balances.Clear();
		foreach ( var (id, funds) in Accounts ) Balances[id] = funds;
		Earnings.Clear();
		foreach ( var (id, paid) in earned ) Earnings[id] = paid;
		Owned.Clear();
		foreach ( var (id, slots) in Inventory )
			if ( slots.Count > 0 ) Owned[id] = string.Join( '\n', slots );
		Allowance = OpeningBalance;
	}

	private void Credit( Guid id, int amount )
	{
		Accounts[id] = (int)Math.Min( int.MaxValue, (long)Funds( id ) + amount );
		earned[id] = (int)Math.Min( int.MaxValue, (long)earned.GetValueOrDefault( id ) + Math.Max( 0, amount ) );
	}

	// A sale returns souls the account already earned: the wallet moves and the level curve does not.
	private void Refund( Guid id, int amount ) =>
		Accounts[id] = (int)Math.Min( int.MaxValue, (long)Funds( id ) + amount );

	internal int Earned( GameObject player )
	{
		if ( !InRound || !player.IsValid() || player.Scene != Scene ) return 0;
		var id = Account( player );
		if ( Networking.IsHost ) return earned.GetValueOrDefault( id );
		return Earnings.TryGetValue( id, out var paid ) ? paid : 0;
	}

	public DeadlockSoulLedger( Scene scene ) : base( scene )
	{
		Listen( GameObjectSystem.Stage.FinishUpdate, 0, AdvanceSecure, "Secure souls" );
	}

	internal static Guid Account( GameObject player ) => player.Network.Owner?.Id ?? player.Id;
	internal bool HasRoom => live.Count < 64;

	public int Balance( GameObject player ) =>
		player.IsValid() && player.Scene == Scene ? Funds( Account( player ) ) : 0;

	public void BeginRound() => SetRound( true );
	public void EndRound() => SetRound( false );

	private void SetRound( bool active )
	{
		if ( !Networking.IsHost || InRound == active ) return;
		// Never let an outstanding grant cross between practice and a match.
		foreach ( var pickup in live.ToArray() )
			if ( pickup.IsValid() ) pickup.GameObject.Destroy();
		live.Clear();
		round.Clear();
		carried.Clear();
		fallen.Clear();
		secureClock = 0;
		matchItems.Clear();
		comebackPulses = 0;
		spent.Clear();
		earned.Clear();
		firstBlood = false;
		InRound = active;
		Publish();
		ChangedRound?.Invoke();
	}

	/// <summary>True for the first hero kill of a round, and for no kill after it.</summary>
	internal bool ClaimFirstBlood()
	{
		if ( !InRound || firstBlood ) return false;
		firstBlood = true;
		return true;
	}

	/// <summary>How far a player's team trails the enemy's net worth, as a fraction of the leader's.</summary>
	internal float BehindNetWorth( GameObject player )
	{
		if ( !Networking.IsHost || !InRound || TeamOf is null || !player.IsValid() || player.Scene != Scene ) return 0;
		int team = Team( player );
		if ( team is not (2 or 3) ) return 0;
		// One entry per account: both bodies a player may own count once.
		var sides = new Dictionary<Guid, int>();
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
			if ( hero.Active && hero.Scene == Scene ) sides[Account( hero.GameObject )] = Team( hero.GameObject );
		long mine = 0, theirs = 0;
		foreach ( var (id, side) in sides )
		{
			if ( side == team ) mine += Funds( id ) + spent.GetValueOrDefault( id );
			else if ( side == 5 - team ) theirs += Funds( id ) + spent.GetValueOrDefault( id );
		}
		return theirs > mine ? (float)(theirs - mine) / theirs : 0;
	}

	// citadel_golden_idol_balance_threshold_first_spawn = 0.85 and citadel_golden_idol_balance_threshold = 0.9:
	// the golden idol's spawn test divides the two teams' net worth and opens only while the trailing side holds
	// less than that share of the leader's. The worth is the one this ledger already keeps for the comeback pay -
	// souls held plus what they bought - so the gate and the payout read one board. A board with one side on it,
	// or with no souls on either, has no gap to read, and the gate stands aside so a practice match gets its urn.
	internal bool IdolGapUnder( float threshold )
	{
		if ( !Networking.IsHost || !InRound || TeamOf is null ) return true;
		var standings = Standings();
		int amber = standings[2].Worth, sapphire = standings[3].Worth;
		if ( amber <= 0 || sapphire <= 0 ) return true;
		return MathF.Min( amber, sapphire ) / (float)Math.Max( amber, sapphire ) < threshold;
	}

	internal int Team( GameObject player ) => TeamOf?.Invoke( player ) ?? 2;

	// citadel_bounty_aoe_radius = 2165.35, "The radius in which teammates gain a portion of bounties".
	// citadel_bounty_aoe_radius_troopers and citadel_bounty_aoe_deny_radius hold the same float in this
	// build, so one circle serves trooper orbs, hero bounties and objectives alike. The other two radii
	// in that family, citadel_bounty_aoe_radius_neutrals = 800 and
	// citadel_bounty_aoe_radius_non_troopers_non_hero = 1378, describe bounties this file pays whole to
	// one collector (camp, breakable, urn and critter drops), so they have no share site to sit at.
	internal const float BountyRadius = 2165.35f;

	internal void AwardObjective( int team, int amount, Vector3 position, int nearPercent )
	{
		if ( !Networking.IsHost || !InRound || team is not (2 or 3) || amount is <= 0 or > 1000000 ) return;
		// Multiple bodies with the same network owner share a single allocation.
		var members = new Dictionary<Guid, bool>();
		void Include( GameObject pawn )
		{
			if ( Team( pawn ) != team ) return;
			var id = Account( pawn );
			members[id] = members.GetValueOrDefault( id ) || pawn.WorldPosition.DistanceSquared( position ) <= BountyRadius * BountyRadius;
		}
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() ) if ( hero.Active ) Include( hero.GameObject );
		foreach ( var pc in Scene.GetAllComponents<PlayerController>() ) if ( pc.Active ) Include( pc.GameObject );
		if ( members.Count == 0 ) return;
		var all = members.Keys.OrderBy( id => id ).ToArray();
		var near = all.Where( id => members[id] ).ToArray();
		int local = near.Length == 0 ? 0 : amount * Math.Clamp( nearPercent, 0, 100 ) / 100;
		Split( all, amount - local );
		if ( local > 0 ) Split( near, local );
		Publish();
	}

	private void Split( Guid[] group, int pool )
	{
		for ( int i = 0; i < group.Length; i++ )
		{
			var id = group[i];
			Credit( id, pool / group.Length + (i < pool % group.Length ? 1 : 0) );
		}
	}

	/// <summary>The share of a kill the game pays at the moment of the kill rather than through an orb.</summary>
	internal void Award( GameObject player, int team, int amount, bool unsecured = false )
	{
		if ( !Networking.IsHost || !InRound || team is not (2 or 3) || amount is <= 0 or > 10000 ||
			!player.IsValid() || player.Scene != Scene || Team( player ) != team ) return;
		var id = Account( player );
		Credit( id, amount );
		if ( unsecured ) Carry( id, amount );
		Publish();
	}

	// An unsecured soul joins the pool the wallet already holds it in.
	private void Carry( Guid id, int amount )
	{
		if ( amount > 0 ) carried[id] = carried.GetValueOrDefault( id ) + amount;
	}

	// citadel_secure_souls_only_at_soul_dealer is 0 in this build: souls secure over time wherever the
	// player stands. The game skips the whole tick when the cvar is set, and no mounted map places a
	// citadel_trigger_secure_souls volume to convert the pool instead.
	private void AdvanceSecure()
	{
		if ( !Networking.IsHost || !InRound ) return;
		DropFallen();
		// An empty pool does not bank time: the first unsecured soul waits one period for its first tick.
		if ( carried.Count == 0 )
		{
			secureClock = 0;
			return;
		}
		secureClock += Time.Delta;
		if ( secureClock < SecurePeriod ) return;
		secureClock = MathF.Min( secureClock - SecurePeriod, SecurePeriod );
		SecureCarried();
	}

	// The knockout edge is the drop moment: the victim's body still stands where it fell.
	private void DropFallen()
	{
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
		{
			if ( !hero.Active || !hero.GameObject.IsValid() ) continue;
			var id = Account( hero.GameObject );
			if ( hero.KnockedOut )
			{
				if ( fallen.Add( id ) ) DropCarried( hero.GameObject );
			}
			else fallen.Remove( id );
		}
	}

	// The tick only lowers the subtotal a death would drop; the souls themselves reached the wallet when
	// they were earned (the game decrements kind 3 and credits nothing).
	private void SecureCarried()
	{
		int minute = Scene.GetAllComponents<DeadlockLaneRoutes>().FirstOrDefault( r => r.Active ) is { RoundLive: true } routes
			? routes.RoundSeconds / 60 : 0;
		var sides = Sides();
		var standings = Standings( sides );
		bool quiet = false;
		foreach ( var id in carried.Keys.ToArray() )
		{
			float pool = carried[id];
			if ( !(pool >= 1) ) continue;
			float behind = 0;
			if ( sides.TryGetValue( id, out int team ) )
			{
				var enemy = standings[5 - team];
				float average = enemy.Members.Length > 0 ? enemy.Worth / (float)enemy.Members.Length : 0;
				if ( average > 0 ) behind = Math.Clamp( (average - NetWorth( id )) / average / SecureBehindDelta, 0, 1 );
			}
			int souls = (int)MathF.Floor( (SecurePercent * pool + SecureFixed + SecureGrowth * minute) * (1 + SecureBehindBonus * behind) );
			souls = Math.Min( souls, (int)MathF.Floor( pool ) );
			if ( souls <= 0 ) continue;
			pool -= souls;
			if ( pool < 1 ) carried.Remove( id );
			else carried[id] = pool;
			quiet = true;
		}
		if ( quiet ) Publish();
	}

	/// <summary>What a death costs: the pool leaves the wallet with the body and lands as a pickup.</summary>
	internal void DropCarried( GameObject player )
	{
		if ( !Networking.IsHost || !player.IsValid() || player.Scene != Scene ) return;
		var id = Account( player );
		if ( !carried.TryGetValue( id, out var pool ) ) return;
		// The game's death penalty is min(gold, pool), so spending shrinks what a death can cost even before
		// the pool catches up.
		int souls = Math.Min( (int)MathF.Floor( pool ), Math.Max( 0, Funds( id ) ) );
		// A pickup that cannot spawn keeps the souls: the drop never destroys what it failed to hand over.
		if ( souls > 0 && DeadlockSouls.Emit( player, null, souls, null, false ) )
		{
			pool -= souls;
			if ( pool < 1 ) carried.Remove( id );
			else carried[id] = pool;
			Accounts[id] = Funds( id ) - souls;
		}
		Publish();
	}

	// The comeback window from 8:00: citadel_tick_gold_periods = 10 periods of
	// citadel_tick_gold_period_duration_s = 2 s, each paid in citadel_tick_gold_pulse_per_period = 2
	// pulses, with the lowest-net-worth team paid citadel_tick_gold_payout_for_lowest = 2.5 % of its
	// net worth per period and the second-lowest citadel_tick_gold_payout_for_second_lowest = 1.5 %.
	// The second-lowest team's share is redirected at
	// citadel_tick_gold_comeback_redirect_payout = 1.0, so it reaches the trailing team whole, and the
	// deficit term scales a pulse up to citadel_tick_gold_deficit_max_multiplier = 1.3 once the enemy
	// team holds citadel_tick_gold_deficit_max_ratio = 1.2 times the trailing team's net worth. The
	// redirect cannot lift the trailing team's income past citadel_comeback_redirect_max_ratio = 1.2
	// times its own share.
	// The doc records no repeat interval for the window, so none is invented: it runs once at 8:00.
	// Reading citadel_tick_gold_periods in the game, or one match log, settles it.
	private const int ComebackStartSeconds = 480;
	private const int ComebackPeriodSeconds = 2;
	private const int ComebackPeriods = 10;
	private const int ComebackPulsesPerPeriod = 2;
	private const float ComebackLowestPayout = .025f;
	private const float ComebackSecondLowestPayout = .015f;
	private const float ComebackRedirect = 1f;
	private const float ComebackRedirectMaxRatio = 1.2f;
	private const float ComebackDeficitMaxMultiplier = 1.3f;
	private const float ComebackDeficitMaxRatio = 1.2f;
	private int comebackPulses;

	/// <summary>
	/// Pays the comeback pulses the round clock has passed. The cursor lives on the ledger, so every
	/// caller reading the same clock still pays each pulse once, and only the host pays at all.
	/// </summary>
	internal void AdvanceComeback( int roundSeconds )
	{
		if ( !Networking.IsHost || !InRound || TeamOf is null ) return;
		int pulses = Math.Clamp( roundSeconds - ComebackStartSeconds, 0, ComebackPeriods * ComebackPeriodSeconds ) *
			ComebackPulsesPerPeriod / ComebackPeriodSeconds;
		if ( pulses <= comebackPulses ) return;
		var standings = Standings();
		int trailing = standings[2].Worth <= standings[3].Worth ? 2 : 3;
		int leading = 5 - trailing;
		float worth = Math.Max( 1, standings[trailing].Worth );
		float owed = worth * ComebackLowestPayout / ComebackPulsesPerPeriod;
		float deficit = 1 + Math.Clamp( standings[leading].Worth / worth - 1, 0, ComebackDeficitMaxRatio - 1 ) /
			(ComebackDeficitMaxRatio - 1) * (ComebackDeficitMaxMultiplier - 1);
		float redirected = MathF.Min( standings[leading].Worth * ComebackSecondLowestPayout / ComebackPulsesPerPeriod * ComebackRedirect,
			owed * (ComebackRedirectMaxRatio - 1) );
		int share = (int)MathF.Round( owed * deficit + redirected );
		for ( ; comebackPulses < pulses; comebackPulses++ ) Split( standings[trailing].Members, share );
		Publish();
	}

	// The kill-bounty comeback, as the paid-kill path computes it. The multiplier is
	// citadel_player_gold_comeback_multiplier (0.92) over the enemy-on-killer net worth ratio once the gap
	// clears 1200 souls, times citadel_player_gold_difficulty_multiplier (1.0) over the victim's own worth
	// against the killer team's average once that average clears 1200, and a flat 0.06 while a multiplier
	// above 1 meets a team that is not ahead. The total caps at 2.6 until the 8-minute mark of
	// citadel_trooper_laning_gold_rules_end_time = 8 and at 3.4 after it. The bonus over the base bounty
	// splits citadel_player_gold_comeback_killer_fraction (0.3) to the killer and the rest over the team at
	// citadel_player_gold_comeback_assister_ratio (1.5) per assister, plain for the team mates who did not
	// assist.
	// Inferred: the game sums its two teams' worth off the entity list on every kill and pays the
	// non-assisters in the same pass; this ledger's Standings() is that board. The game also runs each
	// share through a redirect gate that pays 80% direct to a player 1.2 times above their team average
	// (citadel_comeback_redirect_fraction) and turns the rest into tick gold; this ledger pays the share
	// whole, so the souls reach the team and only their route differs.
	private const int ComebackKillGap = 1200;
	private const int ComebackKillLaningSeconds = 480;
	private const float ComebackKillMultiplier = .92f;
	private const float ComebackKillDifficulty = 1f;
	private const float ComebackKillTrailing = .06f;
	private const float ComebackKillEarlyCap = 2.6f;
	private const float ComebackKillCap = 3.4f;
	private const float ComebackKillKillerFraction = .3f;
	private const float ComebackKillAssisterRatio = 1.5f;

	/// <summary>
	/// The comeback gold a kill adds over its bounty for the killer and for each assister, or zeros when
	/// the board shows no trailing team. Every share is truncated, as the game truncates.
	/// </summary>
	internal (int Killer, int Assister) KillComeback( GameObject killer, GameObject victim, int assisters, int bounty, float roundSeconds )
	{
		if ( !Networking.IsHost || !InRound || TeamOf is null || !killer.IsValid() || killer.Scene != Scene ||
			!victim.IsValid() ) return (0, 0);
		int team = Team( killer );
		if ( team is not (2 or 3) ) return (0, 0);
		var standings = Standings();
		int mine = standings[team].Worth, theirs = standings[5 - team].Worth;
		if ( mine <= 0 || theirs <= 0 || assisters < 0 ) return (0, 0);
		float total = 1;
		if ( theirs > mine && theirs - mine > ComebackKillGap )
			total = 1 + ComebackKillMultiplier * (theirs / (float)mine - 1);
		float average = mine / (float)Math.Max( 1, standings[team].Members.Length );
		float victimWorth = NetWorth( Account( victim ) );
		// The game arms its "killer team ahead" guard only where the difficulty term runs, and the flat
		// 0.06 below is withheld on that guard alone.
		bool ahead = false;
		if ( victimWorth > average && average > ComebackKillGap )
		{
			total *= 1 + ComebackKillDifficulty * (victimWorth / average - 1);
			ahead = theirs < mine;
		}
		if ( total > 1 && !ahead ) total += ComebackKillTrailing;
		total = MathF.Min( total, roundSeconds < ComebackKillLaningSeconds ? ComebackKillEarlyCap : ComebackKillCap );
		if ( !(total > 1) ) return (0, 0);
		int bonus = (int)(bounty * total) - bounty;
		if ( bonus <= 0 ) return (0, 0);
		int killerShare = (int)(ComebackKillKillerFraction * bonus);
		if ( assisters == 0 ) return (killerShare, 0);
		// The remainder covers the whole team: what each helper is owed is fixed by the team mates who
		// took no part, even though only the helpers are paid here.
		int plain = Math.Max( 0, standings[team].Members.Length - assisters - 1 );
		float shares = assisters * ComebackKillAssisterRatio + plain;
		return shares > 0 ? (killerShare, (int)((bonus - killerShare) * ComebackKillAssisterRatio / shares)) : (killerShare, 0);
	}

	private sealed record Standing( int Worth, Guid[] Members );

	/// <summary>Souls held and what they bought: the worth a team reads off a board. The unsecured pool is
	/// already inside the wallet, so it is not a second time (the game sums the soul and item ledgers).</summary>
	private int NetWorth( Guid id )
	{
		int items = 0;
		if ( matchItems.TryGetValue( id, out var slots ) )
			foreach ( var key in slots ) items += Shop( key )?.Price ?? 0;
		return round.GetValueOrDefault( id ) + items;
	}

	// The accounts on the map and their side. Heroes first: a controller's account takes the hero's side
	// when both bodies are present.
	private Dictionary<Guid, int> Sides()
	{
		var sides = new Dictionary<Guid, int>();
		void Consider( GameObject pawn )
		{
			if ( !pawn.IsValid() || pawn.Scene != Scene ) return;
			int team = Team( pawn );
			if ( team is 2 or 3 ) sides.TryAdd( Account( pawn ), team );
		}
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() ) Consider( hero.GameObject );
		foreach ( var pc in Scene.GetAllComponents<PlayerController>() ) Consider( pc.GameObject );
		return sides;
	}

	// Net worth is souls held plus what they bought. The accounts are the pawns on the map, the prices
	// the shop's; a team is worth only what its own accounts hold.
	private Dictionary<int, Standing> Standings() => Standings( Sides() );

	private Dictionary<int, Standing> Standings( Dictionary<Guid, int> sides )
	{
		var worth = new Dictionary<int, int> { [2] = 0, [3] = 0 };
		foreach ( var id in round.Keys.Union( carried.Keys ) )
		{
			if ( !sides.TryGetValue( id, out int team ) ) continue;
			worth[team] += NetWorth( id );
		}
		var standings = new Dictionary<int, Standing>();
		foreach ( int team in new[] { 2, 3 } )
			standings[team] = new( worth[team], sides.Where( held => held.Value == team ).Select( held => held.Key ).OrderBy( id => id ).ToArray() );
		return standings;
	}

	internal bool Register( DeadlockSouls pickup ) => Networking.IsHost && HasRoom && live.Add( pickup );
	internal void Forget( DeadlockSouls pickup ) => live.Remove( pickup );

	// A carried claim adds to the recipient's death penalty pool as well as their wallet, and reports
	// back the recipient's whole holding.
	internal (int Held, int Credited) Collect( DeadlockSouls pickup, GameObject player, float[] shares )
	{
		// A copied or client-spawned component has no entry. Consume the grant before showing any feedback.
		if ( !Networking.IsHost || !live.Remove( pickup ) ) return (0, 0);
		var account = Account( player );
		int team = Team( player );
		// Only the neutral-world souls are the game's death penalty (it mirrors them into currency kind 3):
		// a camp kill's bounty and orb, a broken breakable. A lane or hero orb, a deny and a tower orb are
		// credited whole and stay off that pool.
		void Grant( Guid id, int amount )
		{
			Credit( id, amount );
			if ( InRound && pickup.Unsecured ) Carry( id, amount );
		}
		if ( InRound && pickup.OwnerTeam is 2 or 3 && shares is { Length: > 1 and <= 12 } && team == pickup.OwnerTeam )
		{
			var nearby = new HashSet<Guid> { account };
			void Include( Component pawn )
			{
				if ( !DeadlockSouls.Eligible( pawn ) || Team( pawn.GameObject ) != team ||
					!(pawn.WorldPosition.DistanceSquared( pickup.WorldPosition ) < BountyRadius * BountyRadius) ) return;
				nearby.Add( Account( pawn.GameObject ) );
			}
			foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() ) Include( hero );
			foreach ( var pc in Scene.GetAllComponents<PlayerController>() ) Include( pc );
			if ( nearby.Count > 1 )
			{
				float fraction = nearby.Count <= shares.Length ? shares[nearby.Count - 1] : 1f / nearby.Count;
				if ( fraction is not (> 0 and <= 1) ) fraction = 1f / nearby.Count;
				int value = Math.Max( 1, (int)MathF.Round( pickup.Amount * fraction ) );
				foreach ( var id in nearby ) Grant( id, value );
				Publish();
				return (Hold( account ), value);
			}
		}
		Grant( account, pickup.Amount );
		Publish();
		return (Hold( account ), pickup.Amount);
	}

	private int Hold( Guid id ) => Funds( id );
}

/// <summary>Host-owned pickup. Clients resolve effects from their local mount.</summary>
[Hide]
public sealed partial class DeadlockSouls : Component, Component.IDamageable
{
	[Sync( SyncFlags.FromHost )] public int Amount { get; private set; }
	[Sync( SyncFlags.FromHost )] public int Total { get; private set; }
	[Sync( SyncFlags.FromHost )] public int Credited { get; private set; }
	[Sync( SyncFlags.FromHost )] public int OwnerTeam { get; private set; }
	[Sync( SyncFlags.FromHost )] public float Lifetime { get; private set; }
	[Sync( SyncFlags.FromHost )] public bool Denied { get; private set; }
	[Sync( SyncFlags.FromHost )] public bool HeroKill { get; private set; }
	// True for the souls the game banks as death penalty gold: a camp kill, a broken breakable.
	[Sync( SyncFlags.FromHost )] public bool Unsecured { get; private set; }
	[Sync( SyncFlags.FromHost )] public GameObject Recipient { get; private set; }
	private Component preferred;
	private DeadlockSoulLedger ledger;
	private Guid? reserved;
	private GameObject orb;
	private DeadlockEncounters map;
	private TextRenderer label;
	private Vector3 origin;
	private float age, nextCheck;
	[Sync( SyncFlags.FromHost )] public float RiseDelay { get; private set; }
	private int shown = -1;
	[Sync( SyncFlags.FromHost )] public bool Flying { get; private set; }
	private DeadlockOrbStation profile;
	private Vector3 sideways;
	private SoundHandle hitSound;
	private GameObject reward;
	private float flight;
	private Vector3 claimOrigin;
	private bool enemyOrb;

	internal static int ViewerTeam( Scene scene, DeadlockSoulLedger ledger )
	{
		int Side( Component actor ) => ledger?.TeamOf?.Invoke( actor.GameObject ) ?? DeadlockLaneRoutes.TeamFor( actor.GameObject );
		int fallback = 0;
		foreach ( var hero in scene.GetAllComponents<DeadlockHero>() )
		{
			if ( !hero.Active || hero.IsProxy ) continue;
			int side = Side( hero );
			if ( hero.Camera.IsValid() && hero.Camera == scene.Camera ) return side;
			if ( fallback == 0 ) fallback = side;
		}
		foreach ( var pc in scene.GetAllComponents<PlayerController>() )
			if ( pc.Active && !pc.IsProxy ) return Side( pc );
		return fallback;
	}

	internal static DeadlockSouls Launch( DeadlockOrbStation station, Vector3 position, Vector3 direction ) =>
		LaunchOrb( station, position, direction, 0, 1, null );

	internal static DeadlockSouls LaunchPractice( DeadlockOrbStation station, Vector3 direction, int owner ) =>
		LaunchOrb( station, station.WorldPosition, direction, owner, station.PracticeValue, null, true );

	public enum PracticeStage { None, Rising, Ready, Processing, Paid }
	[Sync( SyncFlags.FromHost )] public PracticeStage Stage { get; private set; }
	private bool trainer => Stage != PracticeStage.None;
	private PracticeStage displayedStage;
	private DeadlockOrbStation.PracticeProfile practiceFx;
	private Component pendingPlayer;
	private bool pendingDeny;
	private float claimAt;
	private bool claiming;
	private int labelKey = int.MinValue;
	private GameObject processing;
	private SoundHandle confirmSound;
	private float immunity;
	public bool Claimable => Flying && Total == 0 && (trainer ? Stage == PracticeStage.Ready : age >= immunity && age < Lifetime);

	public static DeadlockSouls LaunchLane( DeadlockOrbStation station, Vector3 position, Vector3 direction,
		int ownerTeam, int amount, GameObject beneficiary = null, bool heroKill = false, bool unsecured = false )
	{
		if ( !Networking.IsHost || !station.IsValid() || ownerTeam is not (2 or 3) || amount is < 1 or > 10000 ||
			station.Scene.GetSystem<DeadlockSoulLedger>() is not { InRound: true } ||
			(beneficiary is not null && (!beneficiary.IsValid() || beneficiary.Scene != station.Scene)) ) return null;
		return LaunchOrb( station, position, direction, ownerTeam, amount, beneficiary, false, heroKill, unsecured );
	}

	private static DeadlockSouls LaunchOrb( DeadlockOrbStation station, Vector3 position, Vector3 direction,
		int ownerTeam, int amount, GameObject beneficiary, bool practice = false, bool heroKill = false,
		bool unsecured = false )
	{
		if ( !Networking.IsHost || !station.IsValid() || !station.Active || station.Scene.IsEditor ||
			!float.IsFinite( position.LengthSquared ) || !float.IsFinite( direction.LengthSquared ) ||
			(!practice && !(station.Radius > 0 && station.Radius <= 32 && station.Lifetime > 0 && station.Lifetime <= 5)) ) return null;
		if ( practice && !(station.Practice is { Valid: true } && amount is > 0 and <= 10000 && station.PracticeLifetime is > 0 and <= 5 && station.PracticeImmunity >= 0 &&
			station.PracticeImmunity < station.PracticeLifetime && station.PracticeDelayMin >= 0 &&
			station.PracticeDelayMax >= station.PracticeDelayMin && station.PracticeDelayMax <= 5) ) return null;
		if ( station.Scene.GetSystem<DeadlockSoulLedger>() is not { HasRoom: true } ) return null;
		using var scope = station.Scene.Push();
		var go = new GameObject( false, "Airborne soul" );
		go.WorldPosition = position + Vector3.Up * (practice ? station.Practice.Radius : station.Offset);
		var shape = go.Components.Create<SphereCollider>();
		shape.Radius = practice ? station.Practice.Radius : station.Radius;
		shape.Enabled = !practice;
		go.Components.Create<Rigidbody>().MotionEnabled = false;
		var pickup = go.Components.Create<DeadlockSouls>();
		pickup.Flying = true;
		pickup.profile = station;
		pickup.map = station.GetComponentInParent<DeadlockEncounters>();
		pickup.sideways = direction.WithZ( 0 ).Normal;
		pickup.OwnerTeam = ownerTeam;
		pickup.HeroKill = heroKill;
		pickup.Unsecured = unsecured && !practice;
		if ( practice ) pickup.Stage = PracticeStage.Rising;
		pickup.RiseDelay = practice ? Game.Random.Float( station.PracticeDelayMin, station.PracticeDelayMax ) : 0;
		pickup.Lifetime = practice ? station.PracticeCycle( pickup.RiseDelay ) : station.Lifetime;
		pickup.immunity = pickup.RiseDelay + (practice ? station.PracticeImmunity : station.Immunity);
		if ( beneficiary.IsValid() ) pickup.preferred = PlayerOf( beneficiary );
		return Register( go, pickup, null, amount ) ? pickup : null;
	}

	// A ground drop is a neutral-world soul unless the caller says otherwise: the game's death penalty
	// covers camp, breakable and urn pickup, not a boss bounty.
	public static bool Emit( GameObject source, GameObject player, int amount, Vector3? dropOrigin = null,
		bool unsecured = true )
	{
		if ( !Networking.IsHost || !source.IsValid() || source.Scene.IsEditor || amount is < 1 or > 10000 ||
			(player is not null && (!player.IsValid() || player.Scene != source.Scene)) )
			return false;

		var position = dropOrigin ?? source.WorldPosition;
		if ( !float.IsFinite( position.LengthSquared ) || source.Scene.GetSystem<DeadlockSoulLedger>() is not { HasRoom: true } ) return false;
		using var scope = source.Scene.Push();
		var go = new GameObject( false, "Soul pickup" );
		go.WorldPosition = position + Vector3.Up * 16;
		var pickup = go.Components.Create<DeadlockSouls>();
		pickup.map = source.GetComponent<DeadlockEncounters>() ?? source.GetComponentInParent<DeadlockEncounters>();
		pickup.Unsecured = unsecured;
		return Register( go, pickup, player, amount );
	}

	private static bool Register( GameObject go, DeadlockSouls pickup, GameObject player, int amount )
	{
		var ledger = go.Scene.GetSystem<DeadlockSoulLedger>();
		if ( ledger is null ) { go.Destroy(); return false; }
		go.NetworkMode = NetworkMode.Object;
		go.Network.SetOwnerTransfer( OwnerTransfer.Fixed );
		pickup.origin = go.WorldPosition;
		if ( player.IsValid() )
		{
			var pawn = player.GetComponentInParent<PlayerController>()?.GameObject ??
				player.GetComponentInParent<DeadlockHero>()?.GameObject ?? player;
			pickup.reserved = DeadlockSoulLedger.Account( pawn );
		}
		pickup.Amount = amount;
		pickup.ledger = ledger;
		if ( !ledger.Register( pickup ) || (Networking.IsActive && !go.NetworkSpawn( true, null )) )
		{
			ledger.Forget( pickup );
			go.Destroy();
			return false;
		}
		if ( pickup.map.IsValid() ) pickup.map.RemovingMap += pickup.ReleaseFromMap;
		go.Enabled = true;
		return true;
	}

	protected override void OnStart()
	{
		if ( Scene.IsEditor ) return;
		// Keep gameplay traces enabled without creating a moving platform under players.
		if ( Flying && GetComponent<Rigidbody>()?.PhysicsBody is { } body )
			body.EnableSolidCollisions = false;
		if ( Application.IsDedicatedServer ) return;
		orb = new GameObject( GameObject, true, "Soul" );
		orb.NetworkMode = NetworkMode.Never;
		// Resolve once per local effect so the burst and the trail agree.
		enemyOrb = Flying && OwnerTeam is 2 or 3 && ViewerTeam( Scene, ledger ) == 5 - OwnerTeam;
		if ( trainer )
		{
			// Proxy orbs do not hold the host's station component. Both map stations use the same mounted record.
			practiceFx = profile.IsValid() ? profile.Practice : Scene.GetAllComponents<DeadlockOrbStation>().FirstOrDefault( s => s.Active )?.Practice;
			RefreshPractice();
		}
		var glow = !Flying ? "particles/environment/spirit_orb_dropped_ambient.vpcf" :
			trainer ? (enemyOrb ? practiceFx?.EnemyGlow : practiceFx?.FriendlyGlow) :
			enemyOrb ? "particles/generic/spirit_orb_ambient_enemy.vpcf" : "particles/generic/spirit_orb_ambient.vpcf";
		if ( !Show( orb, glow, Lifetime, practiceFx?.VisualRadius ?? 1f ) && !trainer )
		{
			var renderer = orb.Components.Create<ModelRenderer>();
			renderer.Model = Model.Sphere;
			renderer.Tint = enemyOrb ? new Color( 1.8f, .55f, .1f ) : new Color( .12f, 1.8f, 1.4f );
			orb.LocalScale = Vector3.One * (10f / MathF.Max( 1f, renderer.Model.Bounds.Size.z ));
		}
		var caption = new GameObject( GameObject, true, "Reward" );
		caption.NetworkMode = NetworkMode.Never;
		caption.LocalPosition = Vector3.Up * 12f;
		caption.LocalScale = Vector3.One * 0.22f;
		label = caption.Components.Create<TextRenderer>( false );
		label.Billboard = TextRenderer.BillboardMode.Always;
	}

	private static bool Show( GameObject anchor, string path, float lifetime = 0, float visualRadius = 1 )
	{
		if ( string.IsNullOrEmpty( path ) || DeadlockParticleSystem.Load( path ) is not { Definition: not null } particle ) return false;
		var fx = anchor.Components.Create<DeadlockParticleEffect>( false );
		// The airborne parent and its model both read CP1.x as a duration.
		// The model initializer reads CP1.y independently for its radius.
		if ( lifetime > 0 )
			fx.ControlPointValues.Add( new DeadlockControlPointValue { ControlPoint = 1, Value = new Vector3( lifetime, visualRadius, 1 ) } );
		fx.Particle = particle;
		fx.Enabled = true;
		return true;
	}

	private void ReleaseFromMap()
	{
		// Free the grant before the next map starts, even if destruction is deferred.
		ledger?.Forget( this );
		ledger = null;
		if ( GameObject.IsValid() ) GameObject.Destroy();
	}

	protected override void OnDestroy()
	{
		if ( map.IsValid() ) map.RemovingMap -= ReleaseFromMap;
		ledger?.Forget( this );
		hitSound?.Stop();
		confirmSound?.Stop();
	}

	private void RefreshPractice()
	{
		if ( displayedStage == Stage ) return;
		displayedStage = Stage;
		if ( GetComponent<SphereCollider>( true ) is { } shape )
		{
			shape.Enabled = Claimable;
			if ( GetComponent<Rigidbody>()?.PhysicsBody is { } body ) body.EnableSolidCollisions = false;
		}
		if ( Application.IsDedicatedServer ) return;
		if ( processing.IsValid() ) processing.Destroy();
		if ( Stage != PracticeStage.Processing ) return;
		processing = new GameObject( GameObject, true, "Pending orb claim" ) { NetworkMode = NetworkMode.Never };
		Show( processing, practiceFx?.Processing );
		confirmSound = DeadlockMapAudio.PlayAt( practiceFx?.Hit, WorldPosition );
	}

	protected override void OnUpdate()
	{
		if ( Networking.IsHost && ledger is not null ) Advance();
		if ( trainer && IsValid ) RefreshPractice();
		if ( !label.IsValid() || Amount < 1 ) return;
		if ( Recipient.IsValid() != claiming )
		{
			claiming = Recipient.IsValid();
			if ( claiming ) ClaimFx();
		}
		if ( shown == Total )
		{
			if ( Total > 0 ) FlyToRecipient();
			return;
		}
		shown = Total;
		orb.Enabled = Total == 0;
		if ( Total > 0 && GetComponent<SphereCollider>() is { } collider ) collider.Enabled = false;
		if ( Total > 0 )
		{
			claimOrigin = WorldPosition;
			reward = new GameObject( GameObject, true, "Soul received" );
			reward.NetworkMode = NetworkMode.Never;
			Show( reward, !Flying ? "particles/environment/spirit_orb_dropped_gained.vpcf" :
				trainer ? (Denied ? (enemyOrb ? practiceFx?.EnemyDenied : practiceFx?.FriendlyDenied) :
					(enemyOrb ? practiceFx?.EnemyEarned : practiceFx?.FriendlyEarned)) :
				Denied ? "particles/generic/spirit_xp_denied.vpcf" : "particles/generic/spirit_xp_earned.vpcf" );
		}
		if ( Total == 0 ) return;
		labelKey = 2 ^ (Credited * 397) ^ (Total * 7919) ^ (Denied ? 104729 : 0);
		var text = Denied ? $"Deny +{Credited}" : $"+{Credited}   {Total} souls";
		label.TextScope = new TextRendering.Scope( text, enemyOrb ? new Color( 1f, .68f, .24f ) : new Color( .4f, 1f, .85f ), 32 );
		label.Enabled = !Networking.IsActive || (Recipient.IsValid() && !Recipient.IsProxy);
	}

	// The orb meeting a player is the claim; the payout is a separate beat so the hold can be interrupted.
	private void ClaimFx()
	{
		if ( trainer && Recipient.IsValid() && !Recipient.IsProxy )
			hitSound = DeadlockMapAudio.PlayAt( Denied ? practiceFx?.Deny : practiceFx?.Claim, Recipient.WorldPosition );
		else if ( !trainer && Flying && !Application.IsDedicatedServer &&
			Scene.GetAllComponents<DeadlockOrbStation>().FirstOrDefault( s => s.Active )?.Hit is { Tracks.Length: > 0 } hit )
		{
			var clips = hit.Tracks.Select( SoundFile.Load ).Where( f => f is { IsValid: true } ).ToList();
			if ( clips.Count > 0 )
			{
				hitSound = DeadlockMapAudio.Play( hit, clips, WorldPosition, hit.Volume, 0 );
				if ( hitSound is not null ) hitSound.DistanceAttenuation = true;
			}
		}
		var impact = new GameObject( GameObject, true, "Soul impact" );
		impact.NetworkMode = NetworkMode.Never;
		Show( impact, !Flying ? "particles/environment/spirit_orb_dropped_claim.vpcf" :
			trainer ? (enemyOrb ? practiceFx?.EnemyHit : practiceFx?.FriendlyHit) :
			enemyOrb ? "particles/generic/spirit_orb_ambient_hit_enemy.vpcf" : "particles/generic/spirit_orb_ambient_hit.vpcf" );
	}

	private void FlyToRecipient()
	{
		flight += Time.Delta;
		label.LocalPosition = Vector3.Up * (12f + 18f * flight);
		if ( !reward.IsValid() || !Recipient.IsValid() ) return;
		var t = Math.Clamp( flight / .32f, 0, 1 );
		var target = Recipient.WorldPosition + Vector3.Up * (36 * Recipient.WorldScale.z);
		reward.WorldPosition = Vector3.Lerp( claimOrigin, target, t * t ) + Vector3.Up * (112 * t * (1 - t));
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || !Active || !Flying || Total != 0 || ledger is null || !profile.IsValid() || !profile.Active ||
			!Claimable || !float.IsFinite( damage.Damage ) || damage.Damage <= 0 ||
			!damage.Attacker.IsValid() || damage.Attacker.Scene != Scene ) return;
		var player = PlayerOf( damage.Attacker );
		if ( !player.IsValid() || !Eligible( player ) ) return;
		var team = OwnerTeam == 0 ? 0 : trainer && ledger.TeamOf == null ? DeadlockLaneRoutes.TeamFor( player.GameObject ) : ledger.Team( player.GameObject );
		if ( OwnerTeam != 0 && team is not (2 or 3) ) return;
		var eye = player is PlayerController pc ? pc.EyePosition : player.WorldPosition + Vector3.Up * 60;
		if ( eye.DistanceSquared( WorldPosition ) > 2000 * 2000 ) return;
		var ray = Scene.Trace.Ray( eye, WorldPosition ).IgnoreGameObjectHierarchy( player.GameObject )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
		if ( ray.Hit || ray.StartedSolid ) return;
		if ( trainer )
		{
			// Reserve the first validated hit. Duplicate damage cannot move the deadline or pay twice.
			pendingPlayer = player;
			pendingDeny = team != OwnerTeam;
			claimAt = age + profile.Practice.ClaimWindow;
			Stage = PracticeStage.Processing;
			RefreshPractice();
			return;
		}
		Claim( player.GameObject, team != OwnerTeam );
	}

	private static Component PlayerOf( GameObject source ) =>
		(Component)source.GetComponentInParent<PlayerController>() ?? source.GetComponentInParent<DeadlockHero>();

	private float[] Shares( bool denied ) =>
		HeroKill && profile.IsValid() && profile.HeroShares is { Length: > 0 } ? profile.HeroShares
		: !denied && profile.IsValid() ? profile.TrooperShares : null;

	// The orb meeting a player is the claim, and the claim pays the same frame: the souls a secure earns
	// are carried in the ledger's bucket from here, not held on the orb.
	// citadel_deny_denier_percentage = 1 and citadel_deny_denied_percentage = 0 with
	// citadel_deny_orb_scale = 1: the denier takes the orb whole and the holder's team keeps nothing,
	// which leaves the citadel_bounty_aoe_deny_radius sharing circle no gold to divide.
	private void Claim( GameObject player, bool denied )
	{
		Recipient = player;
		Denied = denied;
		Pay();
	}

	private void Pay()
	{
		if ( !Recipient.IsValid() || Recipient.Scene != Scene )
		{
			// The recipient left; nothing on the field can pay a removed body, so the orb expires.
			GameObject.Destroy();
			return;
		}
		if ( GetComponent<SphereCollider>() is { } collider ) collider.Enabled = false;
		var (held, credited) = ledger.Collect( this, Recipient, Shares( Denied ) );
		if ( credited <= 0 )
		{
			GameObject.Destroy();
			return;
		}
		Credited = credited;
		if ( trainer ) Stage = PracticeStage.Paid;
		Total = held;
		age = 0;
		// The neutral-world souls are the game's neutral_gold pickup, the one the hero says its pickup line for. The
		// mount's out-of-match souls (the practice range, the altar) are its own, so the line stays in a round.
		if ( ledger is { InRound: true } && Unsecured && Recipient.GetComponentInParent<DeadlockHero>() is { } hero )
			DeadlockVoice.CollectedGold( hero );
	}

	private void ResolveUncontested()
	{
		// Practice orbs must be hit. Lane orbs can mature for a nearby
		// teammate, preferring the original last hitter if still eligible.
		if ( trainer || OwnerTeam == 0 || !ledger.InRound ) return;
		var range = 2000f * 2000f;
		GameObject nearest = null;
		void Consider( Component pawn )
		{
			if ( !pawn.IsValid() || pawn.Scene != Scene || !Eligible( pawn ) || ledger.Team( pawn.GameObject ) != OwnerTeam ) return;
			var distance = pawn.WorldPosition.DistanceSquared( WorldPosition );
			if ( !(distance < range) ) return;
			range = distance;
			nearest = pawn.GameObject;
		}
		Consider( preferred );
		if ( !nearest.IsValid() )
		{
			foreach ( var pc in Scene.GetAllComponents<PlayerController>() ) Consider( pc );
			foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() ) Consider( hero );
		}
		if ( nearest.IsValid() ) Claim( nearest, false );
	}

	internal static bool Eligible( Component player )
	{
		if ( !player.Active ) return false;
		if ( player is DeadlockHero hero ) return !hero.KnockedOut;
		if ( player is not PlayerController pc || !pc.Body.IsValid() || pc.Body.Tags.Has( "noclip" ) ) return false;
		var type = Game.TypeLibrary.GetType<Component>( "Player" );
		if ( type != null && pc.GameObject.Components.Get( type.TargetType, FindMode.Enabled | FindMode.InSelf ) is { } pawn &&
			type.GetProperty( "Health" )?.GetValue( pawn ) is float hp ) return float.IsFinite( hp ) && hp > 0;
		return true;
	}

	private void Advance()
	{
		if ( map is not null && !map.IsValid() )
		{
			GameObject.Destroy();
			return;
		}
		age += Time.Delta;
		if ( Flying && Total == 0 )
		{
			if ( !profile.IsValid() || !profile.Active )
			{
				GameObject.Destroy();
				return;
			}
			if ( Stage == PracticeStage.Processing )
			{
				if ( age < claimAt ) return;
				if ( pendingPlayer.IsValid() && pendingPlayer.Active && !ledger.InRound )
					Claim( pendingPlayer.GameObject, pendingDeny );
				pendingPlayer = null;
				if ( Total == 0 ) GameObject.Destroy();
				return;
			}
			if ( age >= Lifetime )
			{
				ResolveUncontested();
				if ( Total == 0 ) GameObject.Destroy();
				return;
			}
			// Integrate the initial burst analytically across both time limits.
			var spec = trainer ? profile.Practice : null;
			float Travel( float t ) => t + Math.Min( t, spec?.BurstDuration ?? profile.BurstDuration ) *
				((spec?.BurstMultiplier ?? profile.BurstMultiplier) - 1);
			float flight = Math.Max( age - RiseDelay, 0 );
			float lift = 0;
			if ( trainer )
			{
				if ( age >= immunity ) Stage = PracticeStage.Ready;
				float rise = RiseDelay > 0 ? Math.Min( age / RiseDelay, 1 ) : 1;
				lift = (spec.Offset - spec.Radius) * rise * rise * (3 - 2 * rise);
			}
			WorldPosition = origin + Vector3.Up * (lift + (spec?.LaunchSpeed ?? profile.Speed) * Travel( flight )) +
				sideways * ((spec?.SideSpeed ?? profile.SideSpeed) * Travel( Math.Min( flight, spec?.SideDuration ?? profile.SideDuration ) ));
			return;
		}
		if ( age >= (Total > 0 ? 1.1f : 12f) )
		{
			GameObject.Destroy();
			return;
		}
		if ( Total > 0 ) return;
		var t = MathF.Min( age / 0.45f, 1f );
		WorldPosition = origin + Vector3.Up * (24f * t * (2f - t) + 3f * MathF.Sin( age * 4f ));
		if ( age < 0.45f || age < nextCheck ) return;
		nextCheck = age + 0.1f;

		GameObject nearest = null;
		var range = 96f * 96f;
		void Consider( Component player )
		{
			if ( !player.Active || (age < 2f && reserved.HasValue && reserved.Value != DeadlockSoulLedger.Account( player.GameObject )) ) return;
			var center = player.WorldPosition + Vector3.Up * 36f;
			var distance = WorldPosition.DistanceSquared( center );
			if ( !(distance < range) || !Eligible( player ) ) return;
			var ray = Scene.Trace.Ray( WorldPosition, center ).IgnoreGameObjectHierarchy( player.GameObject ).WithoutTags( "trigger" ).Run();
			if ( ray.Hit || ray.StartedSolid ) return;
			range = distance;
			nearest = player.GameObject;
		}
		foreach ( var pc in Scene.GetAllComponents<PlayerController>() ) Consider( pc );
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() ) Consider( hero );
		if ( !nearest.IsValid() ) return;
		Claim( nearest, false );
		if ( Total == 0 ) GameObject.Destroy();
	}
}
