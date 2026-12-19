using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;
using System;

namespace Deadlock;

/// <summary>Idle patrols follow the map lane. Sandbox still owns sensing, combat and faction decisions.</summary>
[Hide]
public sealed partial class MountedLaneTrooper : BaseCombatNpc, DeadlockDamageNumbers.IChannel
{
	[Property] public float CloseDistance { get; set; }
	[Property] public float ChargeRange { get; set; }
	[Property] public float RecoveryTime { get; set; }
	[Property] public float ContactDamage { get; set; }
	[Property] public float ContactTime { get; set; }
	private float nextContact;

	// The VPK's own matchup numbers (npc_units.vdata_c m_VSPlayer): base DPS, the range it
	// applies at, the victim's resist (-25 on players amplifies), the weapon's cycle and the
	// sight players are acquired at. Null when the mounted VData is missing.
	internal sealed record PlayerSpec( float Dps, float Range, float Resist, float Cycle, float Sight );
	private static readonly Dictionary<string, PlayerSpec> playerSpecs = [];

	private static PlayerSpec PlayerSpecFor( string entry )
	{
		if ( playerSpecs.TryGetValue( entry, out var cached ) ) return cached;
		PlayerSpec spec = null;
		var data = DeadlockVData.Find( "scripts/npc_units.vdata" )?.Get( entry );
		if ( data?.GetSubCollection( "m_VSPlayer" ) is { } matchup &&
			matchup.GetFloatProperty( "m_flBaseDPS", 0 ) is > 0 and <= 1000 &&
			matchup.GetFloatProperty( "m_flMaxRange", 0 ) is > 0 and <= 3000 )
		{
			var cycle = data.GetSubCollection( "m_mapWeaponInfos" )?.GetSubCollection( "primary" )?.GetFloatProperty( "m_flCycleTime", 1 );
			var sight = data.GetFloatProperty( "m_flSightRangePlayers", 1000 );
			spec = new PlayerSpec( matchup.GetFloatProperty( "m_flBaseDPS", 0 ), matchup.GetFloatProperty( "m_flMaxRange", 0 ),
				matchup.GetFloatProperty( "m_flDamageResist", 0 ),
				cycle is >= .1f and <= 5 ? cycle.Value : 1f, sight is > 0 and <= 5000 ? sight : 1000 );
		}
		playerSpecs[entry] = spec;
		return spec;
	}

	// Kinds mirror the prefab builder's reads: medics carry their support component, heavies
	// the melee charge range only they set.
	private PlayerSpec? VsPlayer => GetComponent<MountedTrooperMedic>( true ).IsValid() ? PlayerSpecFor( "trooper_medic" )
		: ChargeRange > 0 ? PlayerSpecFor( "trooper_melee" ) : PlayerSpecFor( "trooper_normal" );

	private DeadlockLaneRoutes routes;
	private int lane = -1;
	internal DeadlockCapturePoint EscortSource { get; private set; }
	public int LaneIndex => lane;
	public int LaneTeam { get; private set; }
	// Capture ownership can change while the previous escort is retiring.
	// Snapshot the deployment team before spawning, independently of AI relationships.
	[Sync( SyncFlags.FromHost )] public int MapTeam { get; private set; }
	internal int EffectiveTeam => MapTeam is 2 or 3 ? MapTeam :
		Faction == Factions.Ally ? 2 : Faction == Factions.Enemy ? 3 : 0;
	internal void AssignEscort( DeadlockCapturePoint source )
	{
		EscortSource = source;
		MapTeam = source.Team;
	}
	internal float RiftDamage { get; set; } = 1;
	internal void AssignLane( DeadlockLaneRoutes network, int index, int team )
	{
		MapTeam = LaneTeam = team;
		routes = network;
		lane = index;
	}
	internal bool FinalStretch => lane >= 0 && routes.IsValid() &&
		WorldPosition.Distance( routes.WorldTransform.PointToWorld( EffectiveTeam == 3 ?
			routes.Tracks[lane].Points[0] : routes.Tracks[lane].Points[^1] ) ) < 1200;
	public int BlockedPlans { get; internal set; }
	public int BlockedSteps { get; internal set; }
	private float retry;
	private float retryPatrol;

	internal void PatrolBlocked() => retryPatrol = Time.Now + .6f;

	// Floating damage number feed, consumed by DeadlockDamageNumbers on every machine.
	[Sync( SyncFlags.FromHost )] public int NumberDamageSeq { get; private set; }
	[Sync( SyncFlags.FromHost )] public int NumberHealSeq { get; private set; }
	[Sync( SyncFlags.FromHost )] public int NumberLethalSeq { get; private set; }
	[Sync( SyncFlags.FromHost )] public float NumberDamageAmount { get; private set; }
	[Sync( SyncFlags.FromHost )] public float NumberHealAmount { get; private set; }
	[Sync( SyncFlags.FromHost )] public DeadlockDamageNumbers.DamageKind NumberKind { get; private set; }
	[Sync( SyncFlags.FromHost )] public GameObject NumberKiller { get; private set; }

	// The killer's machine plays the death bark, like the lethal confirm it sits beside;
	// AI-vs-AI deaths push no sequence at all.
	[Sync( SyncFlags.FromHost )] public int DeathBarkSeq { get; private set; }
	[Sync( SyncFlags.FromHost )] public GameObject DeathBarkKiller { get; private set; }

	GameObject DeadlockDamageNumbers.IChannel.Anchor => GameObject;
	int DeadlockDamageNumbers.IChannel.DamageSeq => NumberDamageSeq;
	int DeadlockDamageNumbers.IChannel.HealSeq => NumberHealSeq;
	int DeadlockDamageNumbers.IChannel.LethalSeq => NumberLethalSeq;
	float DeadlockDamageNumbers.IChannel.DamageAmount => NumberDamageAmount;
	float DeadlockDamageNumbers.IChannel.HealAmount => NumberHealAmount;
	DeadlockDamageNumbers.DamageKind DeadlockDamageNumbers.IChannel.Kind => NumberKind;
	GameObject DeadlockDamageNumbers.IChannel.LethalKiller => NumberKiller;

	void DeadlockDamageNumbers.IChannel.PushNumber( DeadlockDamageNumbers.DamageKind kind, float amount )
	{
		NumberKind = kind;
		NumberDamageAmount = amount;
		NumberDamageSeq++;
	}

	void DeadlockDamageNumbers.IChannel.PushHeal( float amount )
	{
		NumberHealAmount = amount;
		NumberHealSeq++;
	}

	void DeadlockDamageNumbers.IChannel.PushLethal( GameObject killer )
	{
		NumberKiller = killer;
		NumberLethalSeq++;
	}

	protected override void OnStart()
	{
		base.OnStart();
		DeadlockDamageNumbers.Track( this );
	}

	private int lastBark;

	// base.OnUpdate is the engine brain itself: schedules, grounding and sensing only
	// tick from there, so the death bark rides behind it instead of replacing it.
	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( DeathBarkSeq == lastBark || Application.IsDedicatedServer ) return;
		lastBark = DeathBarkSeq;
		if ( !LocalKiller( DeathBarkKiller ) ) return;
		DeadlockMapAudio.PlayEvent( "Trooper.Death", WorldPosition );
	}

	// The lethal confirm's own test: the dead trooper's killer is this machine's pawn.
	private static bool LocalKiller( GameObject pawn )
	{
		if ( !pawn.IsValid() ) return false;
		if ( pawn.GetComponentInParent<DeadlockHero>() is { IsProxy: false } hero &&
			hero.Camera.IsValid() && hero.Camera == hero.Scene.Camera ) return true;
		return pawn.GetComponentInParent<PlayerController>() is { IsProxy: false, Active: true };
	}

	protected override void OnDestroy()
	{
		DeadlockDamageNumbers.Untrack( this );
		base.OnDestroy();
	}

	// A single hit of 30% of the trooper's health reads as the game's big red-bar number;
	// a hero's Annotate call overrides it with the true crit flag.
	protected override void OnDamaged( Component.IDamageable.DamageEvent damage )
	{
		base.OnDamaged( damage );
		DeadlockDamageNumbers.Report( GameObject, damage.AcceptedDamage,
			damage.AcceptedDamage >= MaxHealth * .3f ? DeadlockDamageNumbers.DamageKind.Crit : DeadlockDamageNumbers.DamageKind.Normal,
			damage.Instigator );
	}

	protected override void OnDeath( IDamageable.DeathEvent death )
	{
		var attacker = death.DamageInfo.Attacker;
		DeadlockDamageNumbers.ReportLethal( GameObject, attacker );
		if ( Networking.IsHost && attacker.IsValid() &&
			(attacker.GetComponentInParent<PlayerController>().IsValid() || attacker.GetComponentInParent<DeadlockHero>().IsValid()) )
		{
			DeathBarkKiller = attacker;
			DeathBarkSeq++;
			DeadlockHudFeed.TrooperDeath( GameObject, attacker, Time.Now );
		}
		if ( Networking.IsHost && LaneTeam != 0 && routes.IsValid() && routes.RoundLive )
			routes.DropWaveSoul( this, attacker );
		// The free-play orb stops once a round has a winner. Postgame kills must not
		// credit individual balances while the round wallet is still open.
		else if ( Networking.IsHost && Faction == Factions.Enemy && !(routes.IsValid() && routes.Winner > 0) && attacker.IsValid() &&
			(attacker.GetComponentInParent<PlayerController>().IsValid() || attacker.GetComponentInParent<DeadlockHero>().IsValid()) &&
			Scene.GetAllComponents<DeadlockOrbStation>().FirstOrDefault( s => s.Active ) is { } profile )
			DeadlockSouls.Launch( profile, WorldPosition, WorldRotation.Right );
		base.OnDeath( death );
	}

	protected override BaseSchedule SelectSchedule()
	{
		var selected = base.SelectSchedule();
		if ( !Networking.IsHost || !Movement.IsValid() ) return selected;

		MaintainPawnStances();

		// A sighting beyond effective range must not hand movement to the
		// navmesh-only engagement schedule on a mounted lane.
		bool opposingWave = LaneTeam != 0 && LaneInterval > 0 && selected is CombatEngageSchedule pursuit &&
			pursuit.Target.IsValid() && Opponent( pursuit.Target.GetComponentInParent<MountedLaneTrooper>() );
		if ( (opposingWave || IsIdle( selected )) && LaneOpponent() is { } opponent )
		{
			if ( Time.Now >= nextContact && ContactDamage > 0 &&
				opponent.WorldPosition.DistanceSquared( WorldPosition ) <= CloseDistance * CloseDistance )
			{
				nextContact = nextPulse = Time.Now + RecoveryTime;
				var swing = GetSchedule<TrooperContact>();
				swing.Victim = opponent.GameObject;
				return swing;
			}
			var volley = GetSchedule<LaneVolley>();
			volley.Target = opponent;
			return volley;
		}

		if ( !opposingWave && selected is CombatEngageSchedule engage && engage.Target.IsValid() )
		{
			if ( DeadlockVents.HiddenFrom( engage.Target, GameObject ) )
			{
				var other = Senses.VisibleHostiles.Where( x => x.IsValid() && x.Active && !DeadlockVents.HiddenFrom( x, GameObject ) )
					.MinBy( x => x.WorldPosition.DistanceSquared( WorldPosition ) );
				if ( !other.IsValid() ) return GetSchedule<IdleSchedule>();
				engage.Target = other;
			}
			var to = engage.Target.WorldPosition - WorldPosition;
			var distance = to.WithZ( 0 ).Length;
			if ( to.Length <= CloseDistance && Time.Now >= nextContact && ContactDamage > 0 )
			{
				nextContact = Time.Now + RecoveryTime;
				var swing = GetSchedule<TrooperContact>();
				swing.Victim = engage.Target;
				return swing;
			}
			// Vs-player fire from the VPK's own matchup: the swing stays the close
			// answer, the volley covers the rifle range the lane fight doesn't.
			if ( VsPlayer is { } spec )
			{
				var pawn = engage.Target.GetComponentInParent<DeadlockHero>().IsValid() ||
					engage.Target.GetComponentInParent<PlayerController>().IsValid() ? engage.Target : AcquirePawn( spec.Range );
				if ( pawn.IsValid() && ClearShot( pawn, spec.Range ) )
				{
					var volley = GetSchedule<PlayerVolley>();
					volley.Target = pawn;
					return volley;
				}
			}
			if ( Time.Now < retry ) return selected;
			if ( distance > CloseDistance && distance <= ChargeRange && MathF.Abs( to.z ) < 96 )
			{
				// A single rush toward the last sighting. Resume the normal combat schedule
				// on reaching it or getting blocked, without overriding the menu's chosen item.
				retry = Time.Now + RecoveryTime + (distance - CloseDistance) / Math.Max( 1, Movement.RunSpeed );
				return March( engage.Target.WorldPosition, CloseDistance * .8f, Movement.RunSpeed );
			}
			// Line troops make space once on close contact. Medics need more room
			// to work behind their allies. The next schedule can engage normally.
			var spacing = CloseDistance * (GetComponent<MountedTrooperMedic>().IsValid() ? 2 : 1);
			if ( ChargeRange == 0 && distance > 1 && distance < spacing && MathF.Abs( to.z ) < 96 )
			{
				retry = Time.Now + RecoveryTime;
				return March( WorldPosition - to.WithZ( 0 ).Normal * (spacing - distance + 48), 16, Movement.WalkSpeed );
			}
		}

		if ( !opposingWave && !IsIdle( selected ) ) return selected;
		if ( Time.Now < retryPatrol ) return GetSchedule<IdleSchedule>();
		if ( !routes.IsValid() || !routes.Active )
		{
			routes = Scene.GetAllComponents<DeadlockLaneRoutes>().FirstOrDefault( x => x.Active );
			lane = -1;
		}
		if ( !routes.IsValid() ) return selected;
		var reverse = EffectiveTeam == 3;
		bool escort = EscortSource.IsValid();
		if ( escort && EscortSource.Holding ) return GetSchedule<IdleSchedule>();
		if ( !escort && LaneTeam != 0 && routes.RoundLive && routes.RoundGoal( this ) is { } objective )
			return ApproachShrine( objective );
		if ( !escort && LaneTeam != 0 && !routes.RoundLive && routes.FindShrine( this ) is { } shrine )
			return ApproachShrine( shrine );
		bool planned = escort || LaneTeam != 0;
		if ( routes.TryGuide( WorldPosition, reverse, ref lane, out var destination, out var arrived, planned, BlockedPlans ) )
			return March( destination, 16, escort ? EscortSource.Pace : Movement.WalkSpeed, true );
		if ( planned ) return GetSchedule<IdleSchedule>();
		if ( arrived ) return GetSchedule<IdleSchedule>();
		// A carry or teleport can take us outside even the rejoin radius.
		// Only replace the pin when we're actually on another track.
		int candidate = -1;
		if ( lane >= 0 && routes.TryGuide( WorldPosition, reverse, ref candidate, out destination ) )
		{
			lane = candidate;
			return March( destination, 16, Movement.WalkSpeed, true );
		}
		return selected;
	}

	// The engine owns the idle handout (IdleBehaviour, post-kill checks, relaxed searches); any
	// idle-class schedule it offers is lane-patrol time, not just its own wander slot.
	private static bool IsIdle( BaseSchedule schedule ) => schedule is CombatPatrolSchedule or CombatIdleSchedule;

	private BaseSchedule March( Vector3 destination, float stop, float pace, bool patrol = false )
	{
		var march = GetSchedule<TrooperMarch>();
		march.Destination = destination;
		march.StopDistance = stop;
		march.Pace = pace;
		march.Patrol = patrol;
		return march;
	}

	private float nextPawnStance;

	// The engine factions only know players as one side, so a sapphire hero reads
	// friendly to an amber trooper. Refresh the pawn stances by map team, within
	// the game's own player sight, so sensing and combat schedules can use them.
	private void MaintainPawnStances()
	{
		if ( Time.Now < nextPawnStance ) return;
		nextPawnStance = Time.Now + .5f;
		if ( LaneTeam is not (2 or 3) && !EscortSource.IsValid() ) return;
		var sight = VsPlayer?.Sight ?? 1000;
		float sightSquared = sight * sight;
		void Visit( GameObject pawn )
		{
			if ( !pawn.IsValid() ) return;
			int team = DeadlockLaneRoutes.TeamFor( pawn );
			var stance = team is 2 or 3 ? (team == EffectiveTeam ? Disposition.Friendly : Disposition.Hostile) : Disposition.Neutral;
			if ( GetDisposition( pawn ) == stance ) return;
			if ( WorldPosition.DistanceSquared( pawn.WorldPosition ) > sightSquared ) return;
			SetRelationship( pawn, stance, 10 );
		}
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
			if ( hero.Active && !hero.KnockedOut ) Visit( hero.GameObject );
		foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
			if ( DeadlockSouls.Eligible( pc ) && pc.GetComponent<DeadlockHero>() is null ) Visit( pc.GameObject );
	}

	// The nearest hostile pawn in range. The engine's engage target may be a
	// trooper while a hero shoots from the sidewalk; the volley answers that.
	private GameObject AcquirePawn( float range )
	{
		GameObject best = null;
		float nearest = range * range;
		void Visit( GameObject pawn )
		{
			if ( !pawn.IsValid() || pawn == best ) return;
			int team = DeadlockLaneRoutes.TeamFor( pawn );
			if ( team is not (2 or 3) || team == EffectiveTeam ) return;
			float distance = WorldPosition.DistanceSquared( pawn.WorldPosition );
			if ( distance >= nearest ) return;
			best = pawn;
			nearest = distance;
		}
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
			if ( hero.Active && !hero.KnockedOut ) Visit( hero.GameObject );
		foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
			if ( DeadlockSouls.Eligible( pc ) && pc.GetComponent<DeadlockHero>() is null ) Visit( pc.GameObject );
		return best;
	}

	private bool ClearShot( GameObject pawn, float range )
	{
		if ( !pawn.IsValid() || !pawn.Active || GetDisposition( pawn ) == Disposition.Friendly ||
			DeadlockVents.HiddenFrom( pawn, GameObject ) ) return false;
		if ( WorldPosition.DistanceSquared( pawn.WorldPosition ) > range * range ) return false;
		var end = DeadlockMidboss.Aim( pawn );
		var sight = Scene.Trace.Ray( EyePosition, end ).IgnoreGameObjectHierarchy( GameObject )
			.IgnoreGameObjectHierarchy( pawn ).WithoutTags( "trigger", "playerclip", "npcclip" ).Run();
		return !sight.Hit && !sight.StartedSolid;
	}

	// One weapon cycle's matchup damage. The victim's own resist answers bullets;
	// the -25 here is the player-side amp the data carries.
	internal bool PlayerShot( GameObject target )
	{
		if ( VsPlayer is not { } spec ) return false;
		if ( Time.Now < nextPlayerShot ) return true;
		if ( !ClearShot( target, spec.Range ) || target.GetComponentInParent<Component.IDamageable>() is not { } receiver )
			return false;
		nextPlayerShot = Time.Now + spec.Cycle;
		var end = DeadlockMidboss.Aim( target );
		GetComponent<MountedTrooperAnimator>()?.ShowContact( EyePosition, end, LaneTeam );
		receiver.OnDamage( new DamageInfo { Attacker = GameObject, Position = end,
			Damage = spec.Dps * VsDamageScale * spec.Cycle * (1 - Math.Clamp( spec.Resist, -100, 100 ) * .01f) } );
		return true;
	}

	// The round's wave scaling, applied to the lane pulse at deployment; the vs-player
	// volley rides the same factor.
	public float VsDamageScale { get; set; } = 1f;

	private float nextPlayerShot;
}

/// <summary>One visible, injured teammate per support pulse, selected and healed by the host.</summary>
[Hide]
public sealed partial class MountedTrooperMedic : Component
{
	[Property] public MountedLaneTrooper Caster { get; set; }
	[Property] public float Range { get; set; }
	[Property] public float Amount { get; set; }
	[Property] public float Cooldown { get; set; }

	private float next;
	private GameObject beam;
	private float hideAt;

	protected override void OnDisabled()
	{
		if ( beam.IsValid() ) beam.Destroy();
		beam = null;
	}

	protected override void OnUpdate()
	{
		if ( beam.IsValid() && Time.Now >= hideAt )
		{
			beam.Destroy();
			beam = null;
		}
		if ( Scene.IsEditor || !Networking.IsHost || Time.Now < next || !Caster.IsValid() ||
			!Caster.Active || Caster.Health <= 0 || DeadlockStatus.IsStunned( Caster.GameObject ) ||
			(Caster.Faction != Factions.Ally && Caster.Faction != Factions.Enemy) )
			return;

		next = Time.Now + .25f;
		var origin = Caster.EyePosition;
		BaseCombatNpc best = null;
		var bestFraction = 1f;
		foreach ( var npc in Scene.GetAllComponents<BaseCombatNpc>() )
		{
			if ( !npc.IsValid() || npc == Caster || !npc.Active || npc.Faction != Caster.Faction ||
				npc.Health <= 0 || npc.Health >= npc.MaxHealth || origin.DistanceSquared( npc.EyePosition ) > Range * Range )
				continue;
			float fraction = npc.Health / npc.MaxHealth;
			if ( fraction >= bestFraction ) continue;
			var sight = Scene.Trace.Ray( origin, npc.EyePosition ).IgnoreGameObjectHierarchy( Caster.GameObject )
				.IgnoreGameObjectHierarchy( npc.GameObject ).WithoutTags( "trigger" ).Run();
			if ( sight.Hit || sight.StartedSolid ) continue;
			best = npc;
			bestFraction = fraction;
		}
		if ( !best.IsValid() ) return;
		next = Time.Now + Math.Max( .25f, Cooldown );
		best.Health = Math.Min( best.MaxHealth, best.Health + Amount );
		ShowPulse( origin, best.EyePosition );
		DeadlockDamageNumbers.Report( best.GameObject, Amount, DeadlockDamageNumbers.DamageKind.Heal );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void ShowPulse( Vector3 from, Vector3 to )
	{
		if ( Application.IsDedicatedServer || !Active ) return;
		if ( beam.IsValid() ) beam.Destroy();
		beam = new GameObject( true, "Medic pulse" );
		var line = beam.Components.Create<LineRenderer>();
		line.UseVectorPoints = true;
		line.VectorPoints = [from, (from + to) * .5f + Vector3.Up * 12, to];
		line.Width = 2;
		line.Color = new Gradient( new Gradient.ColorFrame( 0, new Color( .15f, .85f, .45f ) ),
			new Gradient.ColorFrame( 1, new Color( .65f, 1, .75f ) ) );
		line.Lighting = false;
		line.CastShadows = false;
		hideAt = Time.Now + .22f;
	}
}

internal sealed class TrooperContact : BaseSchedule
{
	public GameObject Victim { get; set; }
	protected override void OnStart() => AddTask( new ContactTask( Victim ) );
}

internal sealed class ContactTask( GameObject victim ) : BaseTask
{
	private float start;
	private bool resolved;

	protected override void OnStart()
	{
		start = Time.Now;
		if ( victim.IsValid() ) Npc.Animation.SetLookTarget( victim );
	}

	protected override TaskResult OnUpdate()
	{
		if ( !Networking.IsHost || Npc is not MountedLaneTrooper unit || !victim.IsValid() || !victim.Active ||
			unit.GetDisposition( victim ) != Disposition.Hostile || DeadlockVents.HiddenFrom( victim, unit.GameObject ) ) return TaskResult.Failed;
		var elapsed = Time.Now - start;
		// A stun while still winding up (a parried swing) eats the swing; the schedule picks a fresh one after.
		if ( !resolved && DeadlockStatus.IsStunned( unit.GameObject ) ) return TaskResult.Failed;
		if ( !resolved && elapsed >= unit.ContactTime )
		{
			resolved = true;
			var end = victim.GetComponent<BaseNpc>()?.EyePosition ?? victim.WorldPosition + Vector3.Up * 36;
			if ( victim.WorldPosition.Distance( unit.WorldPosition ) <= unit.CloseDistance &&
				!unit.Scene.Trace.Ray( unit.EyePosition, end ).IgnoreGameObjectHierarchy( unit.GameObject )
					.IgnoreGameObjectHierarchy( victim ).WithoutTags( "trigger" ).Run().Hit )
			{
				var hit = new DamageInfo { Attacker = unit.GameObject, Position = end, Damage = unit.ContactDamage };
				// The swing is melee: heroes can parry it, and the victim's damage-taken statuses answer it.
				hit.Tags.Add( "melee" );
				DeadlockStatus.ScaleIncoming( victim, hit );
				victim.GetComponent<Component.IDamageable>()?.OnDamage( hit );
			}
		}
		return elapsed >= unit.RecoveryTime ? TaskResult.Success : TaskResult.Running;
	}
}

internal sealed class TrooperMarch : BaseSchedule
{
	public Vector3 Destination { get; set; }
	public float StopDistance { get; set; }
	public float Pace { get; set; }
	public bool Patrol { get; set; }

	protected override void OnStart()
	{
		if ( Patrol && Npc is MountedLaneTrooper unit && (unit.EscortSource.IsValid() || unit.LaneTeam != 0) )
			AddTask( new EscortMarchTask( Destination, Pace ) );
		else if ( Npc.Scene.NavMesh.IsEnabled && Npc.Movement.ProjectPoint( Destination ) is { } projected &&
			projected.Distance( Destination ) < 128 )
			AddTask( new MoveToTask( projected, StopDistance ) { Speed = Pace } );
		else
			AddTask( new GroundMarchTask( Destination, StopDistance, Pace, Patrol ) );
	}
}

/// <summary>The vs-player volley: stand and fire one cycle at the acquired pawn, then reselect.</summary>
internal sealed class PlayerVolley : BaseSchedule
{
	public GameObject Target { get; set; }
	protected override void OnStart() => AddTask( new PlayerPulse( Target ) );
}

internal sealed class PlayerPulse( GameObject target ) : BaseTask
{
	private float elapsed;

	protected override void OnStart()
	{
		if ( target.IsValid() ) Npc.Animation.SetLookTarget( target );
	}

	protected override TaskResult OnUpdate()
	{
		if ( !Networking.IsHost || Npc is not MountedLaneTrooper unit || !target.IsValid() || !target.Active )
			return TaskResult.Failed;
		elapsed += Time.Delta;
		if ( elapsed < .12f ) return TaskResult.Running;
		return unit.PlayerShot( target ) ? TaskResult.Success : TaskResult.Failed;
	}
}

/// <summary>Mounted worlds can lack a navigation mesh. Sweep the body, then require walkable ground.</summary>
internal sealed class GroundMarchTask( Vector3 goal, float stop, float pace, bool patrol ) : BaseTask
{
	private float last;
	private Vector3? detour, bypassExit;

	protected override void OnStart() => last = Time.Now;

	protected override TaskResult OnUpdate()
	{
		if ( !Networking.IsHost ) return TaskResult.Failed;
		var from = Npc.WorldPosition;
		var gap = ((detour ?? goal) - from).WithZ( 0 );
		var remaining = gap.Length - (detour.HasValue ? 0 : stop);
		if ( detour.HasValue && remaining <= .1f )
		{
			if ( !bypassExit.HasValue ) return TaskResult.Success;
			detour = bypassExit;
			bypassExit = null;
			return TaskResult.Running;
		}
		if ( remaining <= .1f ) return TaskResult.Success;
		float dt = Math.Clamp( Time.Now - last, 0, .05f );
		last = Time.Now;
		if ( dt <= 0 ) return TaskResult.Running;
		// A held unit stands and the task waits; a slowed one marches at what's left of its pace.
		if ( DeadlockStatus.IsHeld( Npc.GameObject ) ) return TaskResult.Running;
		pace *= DeadlockStatus.MovementScale( Npc.GameObject );
		var direction = gap.Normal;
		var to = from + direction * Math.Min( remaining, pace * dt );
		if ( !TryStep( Npc, to ) )
		{
			if ( patrol && Npc is MountedLaneTrooper actor )
			{
				// Once per goal, check both sides of a narrow prop. Never sidestep
				// blindly along a wall, teleport, or change the assigned lane.
				if ( !detour.HasValue )
				{
					var lateral = Vector3.Cross( direction, Vector3.Up ) * 80;
					foreach ( var sign in new[] { 1, -1 } )
					{
						if ( !TryLand( actor, from, from + lateral * sign, out var side ) ||
							!TryLand( actor, side, side + direction * 100, out var beyond ) ) continue;
						detour = side;
						bypassExit = beyond;
						return TaskResult.Running;
					}
				}
				actor.PatrolBlocked();
			}
			return TaskResult.Failed;
		}
		Npc.WorldRotation = Rotation.LookAt( direction );
		return TaskResult.Running;
	}

	internal static bool TryStep( BaseNpc npc, Vector3 to )
	{
		if ( !npc.IsValid() || !TryLand( npc, npc.WorldPosition, to, out var landing ) ) return false;
		npc.WorldPosition = landing;
		return true;
	}

	internal static bool TryLand( BaseNpc npc, Vector3 from, Vector3 to, out Vector3 landing )
	{
		landing = from;
		if ( !Networking.IsHost || !npc.IsValid() || npc.GetComponent<CapsuleCollider>() is not { } hull ) return false;
		to = to.WithZ( from.z );
		var scale = npc.WorldScale;
		var size = new Vector3( hull.Radius * 2 * scale.x, hull.Radius * 2 * scale.y,
			Math.Max( 1, (hull.End.z + hull.Radius) * scale.z - 2 ) );
		var center = Vector3.Up * (size.z * .5f + 1);
		bool planned = npc is MountedLaneTrooper { EscortSource: not null } or MountedLaneTrooper { LaneTeam: 2 or 3 };
		var step = Vector3.Up * (planned ? 24 : 16);
		var capsule = new Capsule( hull.Start * scale - center, hull.End * scale - center, Math.Max( 1, size.x * .5f - 1 ) );
		SceneTraceResult Sweep( Vector3 a, Vector3 b ) => (planned ?
			npc.Scene.Trace.Capsule( capsule, a + center, b + center ) : npc.Scene.Trace.Box( size, a + center, b + center ))
			.IgnoreGameObjectHierarchy( npc.GameObject ).WithoutTags( "trigger" ).Run();
		var up = Sweep( from, from + step );
		// A fall onto a bevel can leave the capsule touching the floor on
		// the next tick. Recover only a shallow, walkable contact. The return
		// sweep must find the same surface from a clear position above it.
		if ( planned && up.StartedSolid )
		{
			// Initial-overlap normals depend on sweep direction. Only the
			// contact measured from clear space describes the real slope.
			var raised = from + Vector3.Up * 6;
			var contact = Sweep( raised, from - Vector3.Up );
			if ( contact.StartedSolid || !contact.Hit || contact.Normal.z < .7f ||
				contact.GameObject != up.GameObject || contact.EndPosition.z - center.z > from.z + 5 ) return false;
			from = contact.EndPosition - center + Vector3.Up;
			to = to.WithZ( from.z );
			up = Sweep( from, from + step );
		}
		if ( up.StartedSolid ) return false;
		var rise = up.Hit ? Vector3.Zero : step;
		var across = Sweep( from + rise, to + rise );
		if ( across.StartedSolid || across.Hit ) return false;
		var down = Sweep( to + rise, to - Vector3.Up * (planned ? 192 : 32) );
		if ( down.StartedSolid || !down.Hit || down.Normal.z < .7f )
			return false;
		landing = down.EndPosition - center + Vector3.Up;
		return true;
	}
}
