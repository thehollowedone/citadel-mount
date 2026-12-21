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
	// sight players are acquired at. The weapon block adds the falloff and crit curves of the
	// projectile the shot really is: 12000 u/s out to 1000, falling to 0.3 scale at the end of
	// the falloff, crit 1.15 at 500 rising to 1.35 at 1500, and 0.25 more crit against NPCs.
	// Null when the mounted VData is missing.
	internal sealed record PlayerSpec( float Dps, float Range, float Resist, float Cycle, float Sight,
		float FalloffStart, float FalloffEnd, float FalloffEndScale,
		float CritStart, float CritEnd, float CritStartRange, float CritEndRange, float CritNpc, float Speed )
	{
		internal float Falloff( float distance ) => distance <= FalloffStart ? 1 : MathX.Lerp( 1, FalloffEndScale,
			Math.Clamp( (distance - FalloffStart) / MathF.Max( 1, FalloffEnd - FalloffStart ), 0, 1 ) );

		internal float Crit( float distance ) => MathX.Lerp( CritStart, CritEnd,
			Math.Clamp( (distance - CritStartRange) / MathF.Max( 1, CritEndRange - CritStartRange ), 0, 1 ) );
	}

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
			var primary = data.GetSubCollection( "m_mapWeaponInfos" )?.GetSubCollection( "primary" );
			float Read( string key, float fallback, float min, float max )
			{
				var value = primary?.GetFloatProperty( key, fallback ) ?? fallback;
				return float.IsFinite( value ) && value >= min && value <= max ? value : fallback;
			}
			var cycle = primary?.GetFloatProperty( "m_flCycleTime", 1 );
			var sight = data.GetFloatProperty( "m_flSightRangePlayers", 1000 );
			spec = new PlayerSpec( matchup.GetFloatProperty( "m_flBaseDPS", 0 ), matchup.GetFloatProperty( "m_flMaxRange", 0 ),
				matchup.GetFloatProperty( "m_flDamageResist", 0 ),
				cycle is >= .1f and <= 5 ? cycle.Value : 1f, sight is > 0 and <= 5000 ? sight : 1000,
				Read( "m_flDamageFalloffStartRange", 600, 0, 5000 ), Read( "m_flDamageFalloffEndRange", 1000, 0, 5000 ),
				Read( "m_flDamageFalloffEndScale", .3f, 0, 1 ),
				Read( "m_flCritBonusStart", 1.15f, 1, 4 ), Read( "m_flCritBonusEnd", 1.35f, 1, 4 ),
				Read( "m_flCritBonusStartRange", 500, 0, 5000 ), Read( "m_flCritBonusEndRange", 1500, 0, 5000 ),
				Read( "m_flCritBonusAgainstNPCs", .25f, 0, 4 ), Read( "m_flBulletSpeed", 12000, 100, 100000 ) );
		}
		playerSpecs[entry] = spec;
		return spec;
	}

	// The unit entry this body was built from, named by the prefab builder. The derived fallback covers a
	// prefab built before the property existed.
	[Property] public string UnitEntryName { get; set; }

	private string UnitEntry => UnitEntryName is { Length: > 0 } entry ? entry
		: GetComponent<MountedTrooperMedic>( true ).IsValid() ? "trooper_medic"
		: ChargeRange > 0 ? "trooper_melee" : "trooper_normal";

	// m_TrooperType on the entry itself: TROOPER_MEDIC, TROOPER_MELEE and TROOPER_ZIPLINE_CONTAINER are
	// declared, and the entries that declare none (trooper_base, trooper_normal) are the plain trooper.
	internal enum TrooperKind { Normal, Medic, Melee, ZipLineContainer }

	private static readonly Dictionary<string, TrooperKind> trooperKinds = [];

	internal TrooperKind Kind => KindOf( UnitEntry );

	private static TrooperKind KindOf( string entry )
	{
		if ( trooperKinds.TryGetValue( entry, out var cached ) ) return cached;
		var kind = DeadlockVData.Find( "scripts/npc_units.vdata" )?.Get( entry )
			?.GetStringProperty( "m_TrooperType" ) switch
		{
			"TROOPER_MEDIC" => TrooperKind.Medic,
			"TROOPER_MELEE" => TrooperKind.Melee,
			"TROOPER_ZIPLINE_CONTAINER" => TrooperKind.ZipLineContainer,
			_ => TrooperKind.Normal,
		};
		trooperKinds[entry] = kind;
		return kind;
	}

	private PlayerSpec? VsPlayer => PlayerSpecFor( UnitEntry );

	// The effects the unit entry names for its own body: the death puff, the lethal sound and the
	// head-health particle of either team's body.
	private sealed record UnitEffects( string DeathParticle, string AmberHead, string SapphireHead,
		string SwingSound, string SwingHitSound, string SwingParticle );
	private static readonly Dictionary<string, UnitEffects> unitEffects = [];

	private static UnitEffects EffectsFor( string entry )
	{
		if ( unitEffects.TryGetValue( entry, out var cached ) ) return cached;
		var data = DeadlockVData.Find( "scripts/npc_units.vdata" )?.Get( entry );
		var effects = new UnitEffects( data?.GetStringProperty( "m_DeathParticle" ),
			data?.GetStringProperty( "m_HeadHealthChangeAmberParticle" ),
			data?.GetStringProperty( "m_HeadHealthChangeSapphireParticle" ),
			data?.GetStringProperty( "m_strMeleeAttackSound" ),
			data?.GetStringProperty( "m_MeleeHitSound" ),
			data?.GetStringProperty( "m_MeleeSwingParticle" ) );
		unitEffects[entry] = effects;
		return effects;
	}

	// m_strMeleeAttackSound and m_MeleeSwingParticle: the swing starts with a cue and, on the melee
	// trooper, a swing effect; m_MeleeHitSound lands with the blow.
	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal void MeleeSwing( Vector3 at )
	{
		GetComponent<MountedTrooperAnimator>()?.TriggerAttack();
		var effects = EffectsFor( UnitEntry );
		if ( !string.IsNullOrEmpty( effects.SwingSound ) ) DeadlockMapAudio.PlayEvent( effects.SwingSound, GameObject, at );
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( effects.SwingParticle ) ||
			DeadlockParticleSystem.Load( effects.SwingParticle ) is not { Definition: not null } particle ) return;
		Deadlock.Animation.DeadlockAnimationEffect.Play( particle, new Transform( at ), GameObject );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal void SwingHit( Vector3 at )
	{
		var effects = EffectsFor( UnitEntry );
		if ( !string.IsNullOrEmpty( effects.SwingHitSound ) ) DeadlockMapAudio.PlayEvent( effects.SwingHitSound, GameObject, at );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void DeathEffect( Vector3 at )
	{
		// Trooper.Death is authored position_force_static: a death cry at the corpse every nearby
		// machine hears. m_DeathSound on the entry is the killer's own hit indicator
		// (Damage.Receive.Lethal.NPC), which the mount's damage-number channel already carries.
		DeadlockMapAudio.PlayEvent( "Trooper.Death", at );
		var effects = EffectsFor( UnitEntry );
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( effects.DeathParticle ) ||
			DeadlockParticleSystem.Load( effects.DeathParticle ) is not { Definition: not null } particle ) return;
		Deadlock.Animation.DeadlockAnimationEffect.Play( particle, new Transform( at + Vector3.Up * 24 ), null );
	}

	// m_HeadHealthChangeAmberParticle / m_HeadHealthChangeSapphireParticle: the burst a head takes,
	// on the body of the team it belongs to.
	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void HeadHitEffect( Vector3 at, int team )
	{
		if ( Application.IsDedicatedServer ) return;
		var effects = EffectsFor( UnitEntry );
		var path = team == 3 ? effects.SapphireHead : effects.AmberHead;
		if ( string.IsNullOrEmpty( path ) || DeadlockParticleSystem.Load( path ) is not { Definition: not null } particle ) return;
		Deadlock.Animation.DeadlockAnimationEffect.Play( particle, new Transform( at ), null );
	}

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
	// This trooper's siege damage factor: the rift's rank sets it, and the shrine-down buff
	// scales it on top.
	internal float RiftDamage { get; set; } = 1;
	internal void AssignLane( DeadlockLaneRoutes network, int index, int team )
	{
		MapTeam = LaneTeam = team;
		routes = network;
		lane = index;
	}
	// Lane and track come from the assignment the loader made, which a route rebuild or an escort can leave
	// past the end of the current table: index only after both are in range.
	internal bool FinalStretch => routes.IsValid() && lane >= 0 && lane < routes.Tracks.Count &&
		routes.Tracks[lane].Points is { Count: > 0 } points &&
		WorldPosition.Distance( routes.WorldTransform.PointToWorld(
			EffectiveTeam == 3 ? points[0] : points[^1] ) ) < 1200;
	// A cable ride or the match intro's muster carries this trooper to its landing. The body is in
	// the world and carries its team, name and health from the tick its wave departs; only the
	// brain waits for ground under it.
	[Sync( SyncFlags.FromHost )] public bool Riding { get; private set; }
	// The ride is driven by the deployment on the machine that moves the body, and its end has to wake
	// the brain on that same tick: the gate below reads what the ride last set here, not the replicated
	// copy, which only reaches a machine on a network tick.
	private bool riding;
	internal void SetRiding( bool riding )
	{
		this.riding = riding;
		Riding = riding;
	}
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

	// base.OnUpdate is the engine brain itself: schedules, grounding and sensing only tick from there.
	protected override void OnUpdate()
	{
		// The ride moves the body; the brain starts where the landing puts it.
		if ( riding || Riding ) return;
		// A fear walks the body from its status host; the brain waits until the status ends.
		if ( DeadlockStatus.IsFeared( GameObject ) ) return;
		base.OnUpdate();
		SizeSuperTrooper();
		if ( Networking.IsHost )
		{
			GrowDamage();
			ResolveShots();
			RegenerateOutOfCombat();
		}
	}

	// m_flDPSPctGrowthPerMinute, 3 on trooper_medic and 0 on every other trooper entry: the unit's damage
	// rises with the round clock at that percent a minute, to the same 100% cap the deployment applies.
	// The deployment states the factor a body spawns with, so the tick multiplies in only what the clock
	// has added since; the factor only ever rises, and a body outside a round stays at 1.
	private float grownDamage;

	internal float GrowthPerMinute => KindGrowth( UnitEntry );

	private static readonly Dictionary<string, float> growthRates = [];

	private static float KindGrowth( string entry )
	{
		if ( growthRates.TryGetValue( entry, out var cached ) ) return cached;
		float rate = 0;
		if ( DeadlockVData.Find( "scripts/npc_units.vdata" )?.Get( entry )
			?.GetFloatProperty( "m_flDPSPctGrowthPerMinute", 0 ) is > 0 and <= 100 and var listed )
			rate = listed;
		growthRates[entry] = rate;
		return rate;
	}

	private float ClockDamageFactor()
	{
		if ( GrowthPerMinute <= 0 || !routes.IsValid() || !routes.RoundLive || routes.Winner > 0 ) return 1;
		return 1 + MathF.Min( 100, routes.RoundSeconds / 60f * GrowthPerMinute ) * .01f;
	}

	private void GrowDamage()
	{
		float factor = ClockDamageFactor();
		if ( factor <= grownDamage ) return;
		// The first tick after spawn records the factor the deployment already applied.
		float scale = grownDamage > 0 ? factor / grownDamage : 1;
		grownDamage = factor;
		LaneDps *= scale;
		ContactDamage *= scale;
		VsDamageScale *= scale;
	}

	protected override void OnDestroy()
	{
		DeadlockDamageNumbers.Untrack( this );
		base.OnDestroy();
	}

	protected override void OnDamaged( Component.IDamageable.DamageEvent damage )
	{
		base.OnDamaged( damage );
		DeadlockDamageNumbers.Report( GameObject, damage.AcceptedDamage, DeadlockDamageNumbers.DamageKind.Normal,
			damage.Instigator );
	}

	protected override void OnDeath( IDamageable.DeathEvent death )
	{
		var attacker = death.DamageInfo.Attacker;
		DeadlockDamageNumbers.ReportLethal( GameObject, attacker );
		// What killed it hears the kill: the Jar of the Dead's parts drop here (DeadlockHero.ReportKill).
		DeadlockHero.ReportKill( GameObject, attacker );
		if ( Networking.IsHost && attacker.IsValid() &&
			(attacker.GetComponentInParent<PlayerController>().IsValid() || attacker.GetComponentInParent<DeadlockHero>().IsValid()) )
		{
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
		if ( Networking.IsHost ) DeathEffect( WorldPosition );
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

		// The swing is the unit's own melee (m_flMeleeAttemptRange, m_flMeleeHitTime, m_flMeleeDuration
		// and m_flMeleeDamage), so it hangs off a hostile standing in reach, not off the engine's
		// engagement: that only exists while a weapon is active, and a trooper's swing carries none.
		if ( !opposingWave && ContactDamage > 0 && Time.Now >= nextContact && MeleeVictim() is { } inReach )
		{
			nextContact = Time.Now + RecoveryTime;
			var swing = GetSchedule<TrooperContact>();
			swing.Victim = inReach;
			return swing;
		}

		if ( !opposingWave && selected is CombatEngageSchedule engage && engage.Target.IsValid() )
		{
			if ( DeadlockHero.HiddenFrom( engage.Target, GameObject ) )
			{
				var other = Senses.VisibleHostiles.Where( x => x.IsValid() && x.Active && !DeadlockHero.HiddenFrom( x, GameObject ) )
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
			var spacing = CloseDistance * (Kind == TrooperKind.Medic ? 2 : 1);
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
		// A carry, a landing or a teleport can take us outside even the rejoin radius.
		// Only replace the pin when we're actually on another track.
		int candidate = -1;
		if ( lane >= 0 && routes.TryGuide( WorldPosition, reverse, ref candidate, out destination ) )
		{
			lane = candidate;
			return March( destination, 16, Movement.WalkSpeed, true );
		}
		// A lane trooper has somewhere to be: when neither the pinned slot nor the nearest one is within
		// reach, head back to the closest point of its own lane rather than stand where the ride put it
		// down. Guidance takes over again from wherever this walk ends up.
		if ( !escort && LaneTeam != 0 && lane >= 0 && lane < routes.Tracks.Count && routes.Tracks[lane].Points.Count > 0 )
		{
			var here = routes.WorldTransform.PointToLocal( WorldPosition );
			var nearest = WorldPosition;
			float best = float.MaxValue;
			foreach ( var point in routes.Tracks[lane].Points )
			{
				float distance = point.DistanceSquared( here );
				if ( distance >= best ) continue;
				best = distance;
				nearest = routes.WorldTransform.PointToWorld( point );
			}
			if ( nearest.Distance( WorldPosition ) > 24 ) return March( nearest, 16, Movement.WalkSpeed, true );
		}
		if ( planned || arrived ) return GetSchedule<IdleSchedule>();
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

	// The nearest visible hostile inside m_flMeleeAttemptRange. Senses know other NPCs, while a hero
	// standing alone is not in the engine's snapshot until a PlayerController drives it, so the scene's
	// own pawns are scanned too; disposition is the one answer for both.
	private GameObject MeleeVictim()
	{
		if ( CloseDistance <= 0 ) return null;
		GameObject best = null;
		float nearest = CloseDistance * CloseDistance;
		void Consider( GameObject victim )
		{
			if ( !victim.IsValid() || !victim.Active || victim == GameObject ||
				GetDisposition( victim ) != Disposition.Hostile || DeadlockHero.HiddenFrom( victim, GameObject ) ) return;
			float distance = WorldPosition.DistanceSquared( victim.WorldPosition );
			if ( distance > nearest ) return;
			best = victim;
			nearest = distance;
		}
		if ( Senses.IsValid() )
			foreach ( var seen in Senses.VisibleHostiles ) Consider( seen );
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
			if ( hero.Active && !hero.KnockedOut ) Consider( hero.GameObject );
		foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
			if ( DeadlockSouls.Eligible( pc ) && pc.GetComponent<DeadlockHero>() is null ) Consider( pc.GameObject );
		if ( LaneOpponent() is { } opponent ) Consider( opponent.GameObject );
		return best;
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
			DeadlockHero.HiddenFrom( pawn, GameObject ) ) return false;
		if ( WorldPosition.DistanceSquared( pawn.WorldPosition ) > range * range ) return false;
		var end = DeadlockMidboss.Aim( pawn );
		var sight = Scene.Trace.Ray( EyePosition, end ).IgnoreGameObjectHierarchy( GameObject )
			.IgnoreGameObjectHierarchy( pawn ).WithoutTags( "trigger", "playerclip", "npcclip" ).Run();
		return !sight.Hit && !sight.StartedSolid;
	}

	// What a hold takes from this trooper's fire: a stun stops it acting, and a disarm takes the weapon without
	// touching its senses or its swing.
	internal bool CanFire => !DeadlockStatus.IsStunned( GameObject ) && !DeadlockStatus.IsDisarmed( GameObject );

	// What a status does to the damage this trooper's fire carries out: its own outgoing penalty, and the weapon
	// damage an ally's barrier granted it, since a pawn has no weapon-buff list to hold one.
	private float OutgoingDamage => DeadlockStatus.DamageDealtScale( GameObject ) * DeadlockStatus.WeaponDamageScale( GameObject );

	// One weapon cycle's matchup damage, fired as the projectile the data describes: the shot
	// lands distance / m_flBulletSpeed later, and carries the falloff at that distance and the
	// crit curve when it strikes a head. The victim's own resist answers bullets; the -25 here
	// is the player-side amp the data carries.
	internal bool PlayerShot( GameObject target )
	{
		if ( VsPlayer is not { } spec ) return false;
		if ( !CanFire ) return false;
		if ( Time.Now < nextPlayerShot ) return true;
		if ( !ClearShot( target, spec.Range ) || target.GetComponentInParent<Component.IDamageable>() is null )
			return false;
		nextPlayerShot = Time.Now + spec.Cycle / DeadlockStatus.FireRateScale( GameObject );
		NoteCombat();
		var end = DeadlockMidboss.Aim( target );
		GetComponent<MountedTrooperAnimator>()?.ShowContact( EyePosition, end, LaneTeam );
		float distance = EyePosition.Distance( end );
		bool head = Headshot( target, end );
		if ( head ) HeadHitEffect( end, EffectiveTeam );
		// m_flCritBonusAgainstNPCs adds to the crit when the victim is one.
		float crit = head ? spec.Crit( distance ) * (target.GetComponent<BaseNpc>().IsValid() ? 1 + spec.CritNpc : 1) : 1;
		if ( shots.Count >= 16 ) shots.RemoveAt( 0 );
		shots.Add( new LaneShot
		{
			At = Time.Now + MathF.Max( .02f, distance / spec.Speed ),
			Victim = target,
			Aim = end,
			Crit = head,
			Damage = spec.Dps * VsDamageScale * spec.Cycle * (1 - Math.Clamp( spec.Resist, -100, 100 ) * .01f) *
				(IsObjective( target ) ? ObjectiveDamageScale : 1f) * spec.Falloff( distance ) * crit * OutgoingDamage,
		} );
		return true;
	}

	private struct LaneShot
	{
		public float At;
		public GameObject Victim;
		public Vector3 Aim;
		public float Damage;
		public bool Crit;
	}

	private readonly List<LaneShot> shots = [];

	// The shot's own hitbox: a head box earns the crit curve, which is what m_flCritBonus* is.
	private bool Headshot( GameObject target, Vector3 aim )
	{
		var trace = Scene.Trace.Ray( EyePosition, aim ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "playerclip", "npcclip", DeadlockHero.HurtboxTag ).UseHitboxes().Run();
		return trace.Hit && trace.Hitbox?.Bone?.Name is { } bone &&
			bone.Contains( "head", StringComparison.OrdinalIgnoreCase );
	}

	private void ResolveShots()
	{
		for ( int i = shots.Count - 1; i >= 0; i-- )
		{
			var shot = shots[i];
			if ( Time.Now < shot.At ) continue;
			shots.RemoveAt( i );
			if ( !shot.Victim.IsValid() || !shot.Victim.Active || DeadlockHero.HiddenFrom( shot.Victim, GameObject ) ) continue;
			if ( shot.Victim.GetComponentInParent<Component.IDamageable>() is not { } receiver ) continue;
			var hit = new DamageInfo { Attacker = GameObject, Position = shot.Aim, Damage = shot.Damage };
			if ( shot.Crit ) hit.Tags.Add( "crit" );
			receiver.OnDamage( hit );
		}
	}

	// The weapon cycle's own combat state: every shot starts the clock again.
	internal void NoteCombat() => lastCombat = Time.Now;

	private float lastCombat;

	// citadel_match_data_incombat_duration: five seconds without dealing or taking damage is
	// what the game calls out of combat, and trooper_base's modifier_npc_ooc then regenerates
	// m_flOOCRegen a second.
	private const float OutOfCombatDelay = 5f;

	private static readonly Dictionary<string, float> oocRegens = [];

	private static float KindRegen( string entry )
	{
		if ( oocRegens.TryGetValue( entry, out var cached ) ) return cached;
		float rate = 0;
		if ( DeadlockVData.Find( "scripts/npc_units.vdata" )?.Get( entry )?.GetSubCollection( "m_NpcOutOfCombatModifier" )
			?.GetFloatProperty( "m_flOOCRegen", 0 ) is { } value && value is > 0 and <= 500 )
			rate = value;
		oocRegens[entry] = rate;
		return rate;
	}

	private void RegenerateOutOfCombat()
	{
		// A trooper that has not fought has not left combat: the clock starts on its first hit, either way.
		if ( !Networking.IsHost || lastCombat <= 0 || Health <= 0 || Health >= MaxHealth || Time.Now - lastCombat < OutOfCombatDelay ) return;
		float rate = KindRegen( UnitEntry );
		if ( rate <= 0 ) return;
		Health = Math.Min( MaxHealth, Health + rate * Time.Delta );
	}

	// The round's wave scaling, applied to the lane pulse at deployment; the vs-player
	// volley rides the same factor.
	public float VsDamageScale { get; set; } = 1f;

	// m_flTrooperObjectiveDamageBonusMaxPct, ramped over its start and end times in the round:
	// troopers hit structures harder the later it gets. Set at deployment.
	public float ObjectiveDamageScale { get; set; } = 1f;

	internal static bool IsObjective( GameObject victim ) =>
		victim.GetComponentInParent<DeadlockPracticeTarget>() is { DefendsArea: true } or { Vault: true };

	// trooper_base.m_ShrinesDownBuffModifier: once this trooper's team has lost a shrine it is
	// 1.4x as tough, hits 60% harder and draws 1.1x its size.
	[Sync( SyncFlags.FromHost )] public bool SuperTrooper { get; private set; }
	private bool sizedSuper;

	internal void BecomeSuperTrooper()
	{
		if ( SuperTrooper ) return;
		SuperTrooper = true;
		Health = MaxHealth *= 1.4f;
		LaneDps *= 1.6f;
		ContactDamage *= 1.6f;
		VsDamageScale *= 1.6f;
		RiftDamage *= 1.6f;
	}

	// The model is the part of the buff every machine draws itself, so the scale follows the
	// replicated flag rather than riding the host's spawn.
	private void SizeSuperTrooper()
	{
		if ( sizedSuper || !SuperTrooper || !Renderer.IsValid() ) return;
		sizedSuper = true;
		Renderer.WorldScale *= 1.1f;
	}

	// modifier_citadel_trooper_in_enemy_base_resist: 35% of a hit is wasted while the trooper
	// stands inside the enemy team's base volume.
	protected override void OnDamaging( IDamageable.DamageEvent damage )
	{
		base.OnDamaging( damage );
		if ( !damage.Cancelled && InEnemyBase ) damage.AcceptedDamage *= .65f;
		if ( !damage.Cancelled ) NoteCombat();
	}

	private DeadlockRegions regions;

	private bool InEnemyBase
	{
		get
		{
			if ( EffectiveTeam is not (2 or 3) ) return false;
			if ( !regions.IsValid() ) regions = Scene.GetAllComponents<DeadlockRegions>().FirstOrDefault();
			return regions.IsValid() && regions.Contains( DeadlockRegions.Kind.Base, WorldPosition, 5 - EffectiveTeam );
		}
	}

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
		if ( !best.IsValid() )
		{
			// No trooper needs the pulse: the ability's hero half answers instead.
			if ( InjuredHero( origin ) is { } ally && HeroHeal > 0 )
			{
				next = Time.Now + Math.Max( .25f, Cooldown );
				Heal( ally, HeroHeal );
				ShowPulse( origin, DeadlockMidboss.Aim( ally ) );
			}
			return;
		}
		next = Time.Now + Math.Max( .25f, Cooldown );
		best.Health = Math.Min( best.MaxHealth, best.Health + Amount );
		ShowPulse( origin, best.EyePosition );
		DeadlockDamageNumbers.Report( best.GameObject, Amount, DeadlockDamageNumbers.DamageKind.Heal );
	}

	// The same pulse answers a hero when no trooper needs it: the ability's Heal_Players inside
	// SecondaryHealHeroRange, which is what makes that range "secondary" in the data.
	private GameObject InjuredHero( Vector3 origin )
	{
		GameObject best = null;
		var bestFraction = 1f;
		void Consider( GameObject pawn )
		{
			if ( !pawn.IsValid() || !pawn.Active || !TryHealth( pawn, out var health, out var max ) ||
				health <= 0 || health >= max || DeadlockLaneRoutes.TeamFor( pawn ) != Caster.EffectiveTeam ||
				origin.DistanceSquared( pawn.WorldPosition ) > HeroRange * HeroRange ) return;
			float fraction = health / max;
			if ( fraction >= bestFraction ) return;
			var sight = Scene.Trace.Ray( origin, DeadlockMidboss.Aim( pawn ) )
				.IgnoreGameObjectHierarchy( Caster.GameObject ).IgnoreGameObjectHierarchy( pawn )
				.WithoutTags( "trigger" ).Run();
			if ( sight.Hit || sight.StartedSolid ) return;
			best = pawn;
			bestFraction = fraction;
		}
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
			if ( !hero.KnockedOut && DeadlockSouls.Eligible( hero ) ) Consider( hero.GameObject );
		foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
			if ( pc.GetComponent<DeadlockHero>() is null && DeadlockSouls.Eligible( pc ) ) Consider( pc.GameObject );
		return best;
	}

	private static bool TryHealth( GameObject pawn, out float health, out float max )
	{
		health = max = 0;
		if ( pawn.GetComponentInParent<DeadlockHero>() is { } hero )
		{
			health = hero.Health;
			max = hero.MaxHealth;
			return max > 0;
		}
		if ( pawn.GetComponentInParent<PlayerController>() is not { } pc ||
			Game.TypeLibrary.GetType<Component>( "Player" ) is not { } type ) return false;
		var player = pc.Components.Get( type.TargetType, FindMode.Enabled | FindMode.InSelf );
		if ( !player.IsValid() ) return false;
		health = type.GetProperty( "Health" )?.GetValue( player ) as float? ?? 0;
		max = type.GetProperty( "MaxHealth" )?.GetValue( player ) as float? ?? 0;
		return max > 0;
	}

	private void Heal( GameObject pawn, float amount )
	{
		if ( pawn.GetComponentInParent<DeadlockHero>() is { } hero ) hero.Heal( amount );
		else if ( pawn.GetComponentInParent<PlayerController>() is { } pc &&
			Game.TypeLibrary.GetType<Component>( "Player" ) is { } type &&
			pc.Components.Get( type.TargetType, FindMode.Enabled | FindMode.InSelf ) is { } player &&
			TryHealth( pawn, out var health, out var max ) )
			type.GetProperty( "Health" ).SetValue( player, Math.Min( max, health + amount ) );
		DeadlockDamageNumbers.Report( pawn, amount, DeadlockDamageNumbers.DamageKind.Heal );
	}

	private static float? heroHeal, heroRange;

	private static KVObject MedicAbility => DeadlockVData.Find( "scripts/abilities.vdata" )?.Get( "ability_medic_trooper_heal" );

	private static float HeroHeal => heroHeal ??= DeadlockHeroData.AbilityProperty( MedicAbility, "Heal_Players", 0 );

	private static float HeroRange => heroRange ??= DeadlockHeroData.AbilityProperty( MedicAbility, "SecondaryHealHeroRange", 0 );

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
		if ( Networking.IsHost && Npc is MountedLaneTrooper unit )
			unit.MeleeSwing( victim.IsValid() ? victim.WorldPosition : Npc.WorldPosition );
	}

	protected override TaskResult OnUpdate()
	{
		if ( !Networking.IsHost || Npc is not MountedLaneTrooper unit || !victim.IsValid() || !victim.Active ||
			unit.GetDisposition( victim ) != Disposition.Hostile || DeadlockHero.HiddenFrom( victim, unit.GameObject ) ) return TaskResult.Failed;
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
				var hit = new DamageInfo { Attacker = unit.GameObject, Position = end,
					Damage = unit.ContactDamage * (MountedLaneTrooper.IsObjective( victim ) ? unit.ObjectiveDamageScale : 1f) *
						DeadlockStatus.DamageDealtScale( unit.GameObject ) };
				// The swing is melee: heroes can parry it, and the victim's damage-taken statuses answer it.
				hit.Tags.Add( "melee" );
				unit.NoteCombat();
				DeadlockStatus.ScaleIncoming( victim, hit );
				victim.GetComponent<Component.IDamageable>()?.OnDamage( hit );
				unit.SwingHit( end );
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
		// A held unit stands and the task waits. A slow rides the movement layer's own speeds, which is where the
		// pace was read from, so scaling it again here would slow the march twice.
		if ( DeadlockStatus.IsHeld( Npc.GameObject ) ) return TaskResult.Running;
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
		// A rider is tagged "unit" so the deployment's landing probe passes through bodies; the march's
		// sweeps have to do the same or one trooper in a column blocks the one behind it.
		SceneTraceResult Sweep( Vector3 a, Vector3 b ) => (planned ?
			npc.Scene.Trace.Capsule( capsule, a + center, b + center ) : npc.Scene.Trace.Box( size, a + center, b + center ))
			.IgnoreGameObjectHierarchy( npc.GameObject ).WithoutTags( "trigger", "unit", "player" ).Run();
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
		// The hull must stand free of solid where it lands: a drop or hop
		// beside a jutting lip overlaps it, and the next step's sweep then
		// starts solid with no swept way back out.
		if ( Sweep( landing, landing + Vector3.Up * .1f ).StartedSolid ) return false;
		return true;
	}
}
