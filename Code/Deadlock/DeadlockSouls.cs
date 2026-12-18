using System;

namespace Deadlock;

/// <summary>A host ledger scoped to this scene. Network players keep their balance across respawns.</summary>
public sealed class DeadlockSoulLedger : GameObjectSystem<DeadlockSoulLedger>
{
	// Missing accounts start with the map allowance. A stored zero is a spent balance.
	// Keep Midtown free play separate from both Hideout practice and the current round.
	internal DeadlockEncounters Midtown { get; set; }
	private int OpeningBalance => Midtown.IsValid() ? 800 : 0;
	private readonly Dictionary<Guid, int> balances = [], midtownBalances = [];
	private readonly Dictionary<Guid, int> round = [];
	private readonly Dictionary<Guid, List<string>> practiceItems = [], midtownItems = [], matchItems = [];
	private Dictionary<Guid, List<string>> Inventory => InRound ? matchItems : Midtown.IsValid() ? midtownItems : practiceItems;
	internal event Action ChangedRound;

	internal IReadOnlyList<string> Slots( GameObject player ) =>
		Networking.IsHost && player.IsValid() && player.Scene == Scene && Inventory.TryGetValue( Account( player ), out var items )
			? items : Array.Empty<string>();

	internal bool Purchase( GameObject player, string key, int price, string[] components = null )
	{
		if ( !Networking.IsHost || !player.IsValid() || player.Scene != Scene ) return false;
		bool dealer = key == DeadlockStore.DealerKey;
		if ( dealer ? !InRound || price != 0 : price <= 0 || Balance( player ) < price ) return false;
		var id = Account( player );
		if ( !AddSlot( id, key, components ) ) return false;
		if ( !dealer ) Accounts[id] = Funds( id ) - price;
		return true;
	}

	internal bool Sell( GameObject player, string key, int refund )
	{
		if ( !Networking.IsHost || (!InRound && !Midtown.IsValid()) || !player.IsValid() ||
			player.Scene != Scene || key == DeadlockStore.DealerKey || refund <= 0 ) return false;
		var id = Account( player );
		if ( !Inventory.TryGetValue( id, out var slots ) || !slots.Remove( key ) ) return false;
		if ( slots.Count == 0 ) Inventory.Remove( id );
		Credit( id, refund );
		return true;
	}

	// Hideout borrows items. Never credit a sale or debit a player's practice souls.
	internal bool SetPracticeItem( GameObject player, string key, bool equip, string[] components = null )
	{
		if ( !Networking.IsHost || InRound || Midtown.IsValid() || !player.IsValid() || player.Scene != Scene ||
			string.IsNullOrEmpty( key ) || key == DeadlockStore.DealerKey ) return false;
		var id = Account( player );
		if ( equip ) return AddSlot( id, key, components );
		if ( !practiceItems.TryGetValue( id, out var slots ) || !slots.Remove( key ) ) return false;
		if ( slots.Count == 0 ) practiceItems.Remove( id );
		return true;
	}

	private bool AddSlot( Guid id, string key, string[] components )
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
		if ( slots.Count >= DeadlockStore.Capacity ) return false;
		slots.Add( key );
		return true;
	}
	private readonly HashSet<DeadlockSouls> live = [];
	public bool InRound { get; private set; }
	public Func<GameObject, int> TeamOf { get; set; }
	private Dictionary<Guid, int> Accounts => InRound ? round : Midtown.IsValid() ? midtownBalances : balances;
	private int Funds( Guid id ) => Accounts.GetValueOrDefault( id, OpeningBalance );
	private void Credit( Guid id, int amount ) =>
		Accounts[id] = (int)Math.Min( int.MaxValue, (long)Funds( id ) + amount );

	public DeadlockSoulLedger( Scene scene ) : base( scene ) { }

	internal static Guid Account( GameObject player ) => player.Network.Owner?.Id ?? player.Id;
	internal bool HasRoom => live.Count < 64;

	public int Balance( GameObject player ) =>
		Networking.IsHost && player.IsValid() && player.Scene == Scene ? Funds( Account( player ) ) : 0;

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
		matchItems.Clear();
		InRound = active;
		ChangedRound?.Invoke();
	}

	internal int Team( GameObject player ) => TeamOf?.Invoke( player ) ?? 2;

	internal void AwardObjective( int team, int amount, Vector3 position, int nearPercent )
	{
		if ( !Networking.IsHost || !InRound || team is not (2 or 3) || amount is <= 0 or > 1000000 ) return;
		// Use the mount's lane engagement radius until the mode supplies one.
		// Multiple bodies with the same network owner share a single allocation.
		var members = new Dictionary<Guid, bool>();
		void Include( GameObject pawn )
		{
			if ( Team( pawn ) != team ) return;
			var id = Account( pawn );
			members[id] = members.GetValueOrDefault( id ) || pawn.WorldPosition.DistanceSquared( position ) <= 1250 * 1250;
		}
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() ) if ( hero.Active ) Include( hero.GameObject );
		foreach ( var pc in Scene.GetAllComponents<PlayerController>() ) if ( pc.Active ) Include( pc.GameObject );
		if ( members.Count == 0 ) return;
		var all = members.Keys.OrderBy( id => id ).ToArray();
		var near = all.Where( id => members[id] ).ToArray();
		int local = near.Length == 0 ? 0 : amount * Math.Clamp( nearPercent, 0, 100 ) / 100;
		Share( all, amount - local );
		if ( local > 0 ) Share( near, local );

		void Share( Guid[] group, int pool )
		{
			for ( int i = 0; i < group.Length; i++ )
			{
				var id = group[i];
				int credit = pool / group.Length + (i < pool % group.Length ? 1 : 0);
				Credit( id, credit );
			}
		}
	}

	internal bool Register( DeadlockSouls pickup ) => Networking.IsHost && HasRoom && live.Add( pickup );
	internal void Forget( DeadlockSouls pickup ) => live.Remove( pickup );

	internal int Collect( DeadlockSouls pickup, GameObject player, float[] shares )
	{
		// A copied or client-spawned component has no entry. Consume the grant before showing any feedback.
		if ( !Networking.IsHost || !live.Remove( pickup ) ) return 0;
		var account = Account( player );
		if ( InRound && pickup.OwnerTeam is 2 or 3 && shares is { Length: > 1 and <= 12 } && Team( player ) == pickup.OwnerTeam )
		{
			var nearby = new HashSet<Guid> { account };
			void Include( Component pawn )
			{
				if ( !DeadlockSouls.Eligible( pawn ) || Team( pawn.GameObject ) != pickup.OwnerTeam ||
					!(pawn.WorldPosition.DistanceSquared( pickup.WorldPosition ) < 2000 * 2000) ) return;
				nearby.Add( Account( pawn.GameObject ) );
			}
			foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() ) Include( hero );
			foreach ( var pc in Scene.GetAllComponents<PlayerController>() ) Include( pc );
			if ( nearby.Count > 1 )
			{
				float fraction = nearby.Count <= shares.Length ? shares[nearby.Count - 1] : 1f / nearby.Count;
				if ( fraction is not (> 0 and <= 1) ) fraction = 1f / nearby.Count;
				int value = Math.Max( 1, (int)MathF.Round( pickup.Amount * fraction ) );
				foreach ( var id in nearby ) Credit( id, value );
				return Accounts[account];
			}
		}
		Credit( account, pickup.Amount );
		return Accounts[account];
	}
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
	private GameObject processing;
	private SoundHandle confirmSound;
	private float immunity;
	public bool Claimable => Flying && Total == 0 && (trainer ? Stage == PracticeStage.Ready : age >= immunity && age < Lifetime);

	public static DeadlockSouls LaunchLane( DeadlockOrbStation station, Vector3 position, Vector3 direction,
		int ownerTeam, int amount, GameObject beneficiary = null, bool heroKill = false )
	{
		if ( !Networking.IsHost || !station.IsValid() || ownerTeam is not (2 or 3) || amount is < 1 or > 10000 ||
			station.Scene.GetSystem<DeadlockSoulLedger>() is not { InRound: true } ||
			(beneficiary is not null && (!beneficiary.IsValid() || beneficiary.Scene != station.Scene)) ) return null;
		return LaunchOrb( station, position, direction, ownerTeam, amount, beneficiary, heroKill: heroKill );
	}

	private static DeadlockSouls LaunchOrb( DeadlockOrbStation station, Vector3 position, Vector3 direction,
		int ownerTeam, int amount, GameObject beneficiary, bool practice = false, bool heroKill = false )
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
		if ( practice ) pickup.Stage = PracticeStage.Rising;
		pickup.RiseDelay = practice ? Game.Random.Float( station.PracticeDelayMin, station.PracticeDelayMax ) : 0;
		pickup.Lifetime = practice ? station.PracticeCycle( pickup.RiseDelay ) : station.Lifetime;
		pickup.immunity = pickup.RiseDelay + (practice ? station.PracticeImmunity : station.Immunity);
		if ( beneficiary.IsValid() ) pickup.preferred = PlayerOf( beneficiary );
		return Register( go, pickup, null, amount ) ? pickup : null;
	}

	public static bool Emit( GameObject source, GameObject player, int amount, Vector3? dropOrigin = null )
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
		if ( shown == Total )
		{
			if ( Total > 0 ) FlyToRecipient();
			return;
		}
		shown = Total;
		orb.Enabled = Total == 0;
		if ( Total > 0 && GetComponent<SphereCollider>() is { } collider ) collider.Enabled = false;
		if ( !trainer && Flying && Total > 0 && !Application.IsDedicatedServer &&
			Scene.GetAllComponents<DeadlockOrbStation>().FirstOrDefault( s => s.Active )?.Hit is { Tracks.Length: > 0 } hit )
		{
			var clips = hit.Tracks.Select( SoundFile.Load ).Where( f => f is { IsValid: true } ).ToList();
			if ( clips.Count > 0 )
			{
				hitSound = DeadlockMapAudio.Play( hit, clips, WorldPosition, hit.Volume, 0 );
				if ( hitSound is not null ) hitSound.DistanceAttenuation = true;
			}
		}
		if ( Total > 0 )
		{
			claimOrigin = WorldPosition;
			if ( trainer && Recipient.IsValid() && !Recipient.IsProxy )
				hitSound = DeadlockMapAudio.PlayAt( Denied ? practiceFx?.Deny : practiceFx?.Claim, Recipient.WorldPosition );
			var impact = new GameObject( GameObject, true, "Soul impact" );
			impact.NetworkMode = NetworkMode.Never;
			var burst = !Flying ? "particles/environment/spirit_orb_dropped_claim.vpcf" :
				trainer ? (enemyOrb ? practiceFx?.EnemyHit : practiceFx?.FriendlyHit) :
				enemyOrb ? "particles/generic/spirit_orb_ambient_hit_enemy.vpcf" : "particles/generic/spirit_orb_ambient_hit.vpcf";
			Show( impact, burst );
			reward = new GameObject( GameObject, true, "Soul received" );
			reward.NetworkMode = NetworkMode.Never;
			Show( reward, !Flying ? "particles/environment/spirit_orb_dropped_gained.vpcf" :
				trainer ? (Denied ? (enemyOrb ? practiceFx?.EnemyDenied : practiceFx?.FriendlyDenied) :
					(enemyOrb ? practiceFx?.EnemyEarned : practiceFx?.FriendlyEarned)) :
				Denied ? "particles/generic/spirit_xp_denied.vpcf" : "particles/generic/spirit_xp_earned.vpcf" );
		}
		if ( Total == 0 ) return;
		var text = Denied ? $"Deny +{Credited}" : $"+{Credited}   {Total} souls";
		label.TextScope = new TextRendering.Scope( text, enemyOrb ? new Color( 1f, .68f, .24f ) : new Color( .4f, 1f, .85f ), 32 );
		label.Enabled = !Networking.IsActive || (Recipient.IsValid() && !Recipient.IsProxy);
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

	private void Claim( GameObject player, bool denied )
	{
		int before = ledger.Balance( player );
		var shares = HeroKill && profile.IsValid() && profile.HeroShares is { Length: > 0 } ? profile.HeroShares
			: !denied && profile.IsValid() ? profile.TrooperShares : null;
		var balance = ledger.Collect( this, player, shares );
		if ( balance == 0 ) return;
		Credited = balance - before;
		if ( GetComponent<SphereCollider>() is { } collider ) collider.Enabled = false;
		Recipient = player;
		Denied = denied;
		if ( trainer ) Stage = PracticeStage.Paid;
		Total = balance;
		age = 0;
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
