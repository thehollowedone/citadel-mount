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
	internal event Action RemovingMap;
	private DeadlockSoulLedger midtownLedger;
	UnitBarPlates unitBars;

	protected override void OnEnabled()
	{
		if ( Scene.IsEditor || !Networking.IsHost || Training || !GetComponent<DeadlockLaneRoutes>( true ).IsValid() ) return;
		midtownLedger = Scene.GetSystem<DeadlockSoulLedger>();
		midtownLedger.Midtown = this;
	}

	protected override void OnDestroy()
	{
		if ( ReferenceEquals( midtownLedger?.Midtown, this ) ) midtownLedger.Midtown = null;
		unitBars?.Destroy();
		RemovingMap?.Invoke();
		RemovingMap = null;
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

	static int BountyMinute( DeadlockLaneRoutes routes ) => routes is { Winner: > 0 } ? -1 :
		routes is { RoundLive: true } ? routes.RoundSeconds / 60 : 0;

	static int CampValue( DeadlockNeutralProfile profile, int minute )
	{
		if ( minute < 0 || profile is not { Reward: > 0 and <= 10000 } ) return 0;
		float growth = profile.RewardGrowth is > 0 and <= 100 ? profile.RewardGrowth : 0;
		return (int)Math.Clamp( MathF.Round( profile.Reward * (1 + minute * growth * .01f) ), 1f, 10000f );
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

	internal void RewardBreakable( Vector3 position )
	{
		if ( GetComponent<DeadlockLaneRoutes>() is not { Winner: > 0 } ) DropReward( position, position, 1 );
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
		if ( Scene.IsEditor ) return;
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

		if ( !Training )
		{
			foreach ( var npc in Scene.GetAllComponents<BaseCombatNpc>() )
				if ( npc.Active && (npc.Faction == Factions.Enemy || npc is MountedLaneTrooper { EscortSource: not null } or MountedLaneTrooper { LaneTeam: 2 or 3 }) ) visitors.Add( npc );
			if ( visitors.Count > 0 )
			{
				defences ??= GetComponentsInChildren<DeadlockPracticeTarget>( true ).Where( x => x.DefendsArea ).ToArray();
				foreach ( var target in defences )
					if ( target.IsValid() ) target.Defend( visitors );
				visitors.Clear();
			}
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
				creature.CampBounty = CampValue( spot.Profile, BountyMinute( GetComponent<DeadlockLaneRoutes>() ) );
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

	protected override void OnDamaged( IDamageable.DamageEvent damage )
	{
		// The combat implementation remembers the attacker as a hostile target.
	}
}
