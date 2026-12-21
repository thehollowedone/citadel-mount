using System;
using Sandbox.Npcs;

namespace Deadlock;

/// <summary>A reusable Sandbox target. Only the host can knock it down or restore it.</summary>
[Hide]
public sealed partial class DeadlockPracticeTarget : Component, Component.IDamageable
{
	[Property] public ModelRenderer Body { get; set; }
	[Property] public DeadlockMidboss Midboss { get; set; }
	internal void ResetMidboss( float health )
	{
		Capacity = health;
		DamageTaken = flash = 0;
		displayed = -1;
	}

	internal void RegenerateMidboss( float amount )
	{
		if ( DamageTaken < TotalHealth ) DamageTaken = Math.Max( 0, DamageTaken - amount );
	}
	[Property] public GameObject ObjectiveAmbient { get; set; }
	[Property] public Collider Hull { get; set; }
	[Property] public GameObject BlockingBrush { get; set; }
	[Property] public ModelCollider Shield { get; set; }
	[Property] public ModelCollider Detector { get; set; }
	[Property] public int DefendingTeam { get; set; }
	[Property] public float ProtectionRange { get; set; }
	[Property] public float Mitigation { get; set; }
	[Property] public float ProtectedRegen { get; set; }
	[Property] public float ProtectionDelay { get; set; }
	[Property] public float RestRegen { get; set; }
	[Property] public float RestDelay { get; set; }
	// The unit data's objective resist modifiers, applied to every hit the target takes.
	[Property] public float BulletResist { get; set; }
	[Property] public float BulletResistPerHero { get; set; }
	[Property] public float[] NearbyEnemyResist { get; set; }
	[Property] public float NearbyEnemyRange { get; set; }
	[Property] public float RangedBulletResist { get; set; }
	[Property] public float RangedResistMin { get; set; }
	[Property] public float RangedResistMax { get; set; }
	// The midboss's modifier_damage_resistance ramp, written by its own component each tick.
	[Sync( SyncFlags.FromHost )] public float MidbossResist { get; internal set; }
	private float protectionRemaining, restRemaining, healElapsed, presenceRemaining;

	// Named base detectors cover several structures. Outer defenses use their own radius.
	public bool Protected() => CheckProtection( false );

	private bool CheckProtection( bool observe )
	{
		if ( !Active || DamageTaken >= TotalHealth || DefendingTeam is not (2 or 3) ||
			(ProtectionRange <= 0 && (!Detector.IsValid() || !Detector.Active || !Detector.IsTrigger)) ) return false;
		foreach ( var unit in Scene.GetAllComponents<MountedLaneTrooper>() )
		{
			if ( !unit.Active || unit.Health <= 0 ) continue;
			int team = unit.EffectiveTeam;
			if ( team == 0 || team == DefendingTeam ) continue;
			if ( ProtectionRange > 0 ? WorldPosition.DistanceSquared( unit.WorldPosition ) <= ProtectionRange * ProtectionRange
				: DeadlockRegions.Detects( Detector, unit ) )
			{
				if ( observe ) protectionRemaining = ProtectionDelay;
				return false;
			}
		}
		return protectionRemaining <= 0;
	}

	// Heroes of the attacking team with the objective in reach: inside the radius when one
	// is given, otherwise inside the objective's own protection zone.
	private int CountHeroes( float radius )
	{
		int count = 0;
		void Consider( Component candidate )
		{
			if ( candidate is not { Active: true } || !DeadlockSouls.Eligible( candidate ) ) return;
			int team = DeadlockLaneRoutes.TeamFor( candidate.GameObject );
			if ( team is not (2 or 3) || team == DefendingTeam ) return;
			if ( !InReach( candidate.GameObject, radius ) ) return;
			count++;
		}
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
			if ( !hero.KnockedOut ) Consider( hero );
		foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
			if ( pc.GetComponent<DeadlockHero>() is null ) Consider( pc );
		return count;
	}

	private int ProtectionZoneHeroes() => CountHeroes( 0 );

	private bool InReach( GameObject actor, float radius )
	{
		if ( radius > 0 ) return WorldPosition.DistanceSquared( actor.WorldPosition ) <= radius * radius;
		if ( ProtectionRange > 0 ) return WorldPosition.DistanceSquared( actor.WorldPosition ) <= ProtectionRange * ProtectionRange;
		return Detector.IsValid() && Detector.Active && Detector.IsTrigger &&
			Detector.FindClosestPoint( actor.WorldPosition ).DistanceSquared( actor.WorldPosition ) < .0001f;
	}

	/// <summary>
	/// Damage multiplier from the objective resist modifiers in the unit data: the two per-class fields on the
	/// unit's own stat block, then the round's armour.
	/// </summary>
	internal float IncomingScale( GameObject attacker, bool tech = false )
	{
		if ( !attacker.IsValid() || attacker == GameObject ) return 1;
		float scale = 1;
		if ( MidbossResist > 0 ) scale *= ResistScale( MidbossResist );
		// m_flPlayerDamageResistPct and m_flTrooperDamageResistPct are the structure's incoming resistance by
		// attacker class, not a modifier on its own attacks: the guardian and watcher take 25% more from a hero
		// and 42.5% less from a trooper. A stat block, so it holds outside a round too.
		if ( !tech ) scale *= SignedResistScale( ClassResist( attacker ) );
		// The unit entry's objective armour is a match modifier: the loader reads it off the entry,
		// but an objective no round has claimed is a practice body and takes the hit as scripted. Only
		// the pit boss's own ramp rides outside a round, since the boss writes it as it is engaged.
		if ( Match is not { RoundLive: true } ) return Math.Clamp( scale, .01f, 4f );
		if ( BulletResist > 0 )
			scale *= ResistScale( BulletResist - BulletResistPerHero * ProtectionZoneHeroes() );
		if ( NearbyEnemyResist is { Length: > 0 } ladder )
			scale *= ResistScale( ladder[Math.Clamp( CountHeroes( NearbyEnemyRange ), 0, ladder.Length - 1 )] );
		// Ranged armor answers players shooting past its reach; the toggle on the shrine variant
		// marks the whole modifier family as player-facing.
		if ( RangedBulletResist > 0 && RangedResistMax > RangedResistMin &&
			(attacker.GetComponentInParent<DeadlockHero>().IsValid() || attacker.GetComponentInParent<PlayerController>().IsValid()) )
			scale *= ResistScale( RangedBulletResist * Math.Clamp(
				(WorldPosition.Distance( attacker.WorldPosition ) - RangedResistMin) / (RangedResistMax - RangedResistMin), 0, 1 ) );
		// The unit entry's own intrinsic armour (guardian 10, walker 35, watcher and shrine 20).
		if ( IntrinsicResist( tech ) is > 0 and var intrinsic ) scale *= ResistScale( intrinsic );
		// Resist stacks multiplicatively and never removes the hit outright; the per-class term can raise the
		// product past 1 when a structure is fragile to the body in front of it.
		return Math.Clamp( scale, .01f, 4f );
	}

	private static float ResistScale( float percent ) => 1 - Math.Clamp( percent, 0, 99 ) * .01f;

	// The same proportion where the field may amplify: m_flPlayerDamageResistPct -25 is a 25% gain.
	private static float SignedResistScale( float percent ) => 1 - Math.Clamp( percent, -100, 100 ) * .01f;

	// Which of the unit's two class resists the attacker falls under. A body of any other kind keeps the
	// plain hit: the field's own default.
	private float ClassResist( GameObject attacker )
	{
		LoadStage();
		if ( stage is null ) return 0;
		if ( attacker.GetComponentInParent<DeadlockHero>().IsValid() || attacker.GetComponentInParent<PlayerController>().IsValid() )
			return stage.PlayerResist;
		if ( attacker.GetComponentInParent<BaseCombatNpc>().IsValid() ) return stage.TrooperResist;
		return 0;
	}

	private void Recover()
	{
		// Read-only queries can run outside the scene tick. Keep the timers on the host's simulation clock.
		protectionRemaining = Math.Max( 0, protectionRemaining - Time.Delta );
		restRemaining = Math.Max( 0, restRemaining - Time.Delta );
		presenceRemaining = Math.Max( 0, presenceRemaining - Time.Delta );
		// Never undo a phase transition or resurrect a defeated objective.
		float floor = PhaseTwoReached ? Capacity : 0;
		if ( DamageTaken >= TotalHealth || DamageTaken <= floor || (ProtectedRegen <= 0 && RestRegen <= 0) )
		{
			// An undamaged tower can still have a delay after an enemy wave passes.
			if ( ProtectionDelay > 0 && DamageTaken < TotalHealth && presenceRemaining <= 0 )
			{
				presenceRemaining = .2f;
				CheckProtection( true );
			}
			healElapsed = 0;
			return;
		}
		healElapsed += Time.Delta;
		if ( healElapsed < .2f ) return;
		float rate = CheckProtection( true ) ? ProtectedRegen : 0;
		if ( restRemaining <= 0 ) rate = Math.Max( rate, RestRegen );
		if ( rate > 0 ) DamageTaken = Math.Max( floor, DamageTaken - rate * healElapsed );
		healElapsed = 0;
	}

	// The mid objective uses its volume throughout. Base objectives expose
	// their protected core only after the first health pool is depleted.
	public bool ShieldActive => Active && DamageTaken < TotalHealth && (PhaseTwoHealth <= 0 || PhaseTwo) &&
		Shield.IsValid() && Shield.Active && Shield.IsTrigger;

	public bool InsideShield( GameObject source )
	{
		if ( !source.IsValid() || source.Scene != Scene || !source.Active ) return false;
		if ( !ShieldActive ) return true;
		if ( source.GetComponentInParent<DeadlockHero>() is { } hero ) return hero.TouchesVolume( Shield );
		var origin = source.GetComponentInParent<PlayerController>()?.WorldPosition ?? source.WorldPosition;
		return float.IsFinite( origin.LengthSquared ) && Shield.FindClosestPoint( origin ).DistanceSquared( origin ) < .01f;
	}
	[Property] public float Capacity { get; set; }
	[Property] public bool Vault { get; set; }
	[Property] public DeadlockSacrifice Sacrifice { get; set; }
	[Property] public bool DefendsArea { get; set; }	[Property] public float Sight { get; set; } = 400;
	[Property] public float TrooperDps { get; set; } = 10;
	[Property] public float PhaseTwoHealth { get; set; }
	[Property] public float GrowthPerMinute { get; set; }
	[Property] public int GrowthStartMinute { get; set; }
	[Property] public float PhaseTwoGrowthPerMinute { get; set; }
	[Property] public int PhaseTwoGrowthStartMinute { get; set; }
	[Property] public float PhaseTwoSight { get; set; }
	[Property] public string PhaseTwoEffect { get; set; }
	public bool PhaseTwo => PhaseTwoHealth > 0 && PhaseTwoReached;
	// The first pool's death runs the unit's dying stages; until they end the patron refuses hits
	// the way its dying modifier does (invulnerable, untargetable, unkillable).
	public bool Transforming => PhaseTwoReached && PhaseTwoHealth > 0 && Time.Now < PhaseTwoBegins;
	public float TotalHealth => Capacity + PhaseTwoHealth;
	// The first pool is spent once and never comes back: growth, regeneration and a phase-two hit all move
	// DamageTaken, and reading the phase off that comparison alone let the core fall back into the
	// phase-one patron the moment anything healed it.
	[Sync( SyncFlags.FromHost )] public bool PhaseTwoReached { get; private set; }
	private void EnterPhaseTwo()
	{
		if ( PhaseTwoReached || PhaseTwoHealth <= 0 || DamageTaken < Capacity ) return;
		PhaseTwoReached = true;
		// The first pool emptying is the moment the authored brush opens. Write it here, on the hit, so
		// the gate does not stay up for the frames the display update may skip behind its early returns.
		if ( BlockingBrush.IsValid() ) BlockingBrush.Enabled = false;
		LoadStage();
		PhaseTwoBegins = Time.Now + DyingSeconds;
	}
	private GameObject core;
	[Property] public float ResetDelay { get; set; } = 60;
	[Sync( SyncFlags.FromHost )] public float DamageTaken { get; private set; }
	private Color normal;
	private float remaining;
	private float displayed = -1;
	private GameObject gift;
	private bool pendingSoul;
	private GameObject opener;
	private float nextPayment;
	private float nextPulse;
	private float flash;

	protected override void OnStart()
	{
		if ( Body.IsValid() ) normal = Body.Tint;
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( Sacrifice.IsValid() )
		{
			// The vault's health is its seven hit levels: the bar empties on the seventh, not the eighth.
			if ( Sacrifice.Strike( this, damage ) )
			{
				DamageTaken = Capacity * Math.Min( Sacrifice.Hits, 7 ) / 7f;
				EnterPhaseTwo();
			}
			return;
		}
		if ( !Networking.IsHost || !Active || !float.IsFinite( damage.Damage ) || damage.Damage <= 0 ||
			Capacity <= 0 || DamageTaken >= TotalHealth )
			return;
		// A refused hit still reaches listeners, cancelled, the way a player's blocked hit does: the shield and the
		// reform answer the attacker, the pit's own intake and a body already past its shield take it silently.
		bool shielded = (Match.IsValid() && !Match.AllowsHit( this, damage.Attacker )) ||
			(Transforming && damage.Attacker != GameObject);
		bool refused = shielded ||
			(Midboss.IsValid() && !Midboss.AcceptsHits) ||
			// Ownerless scripted changes still work, including practice reset.
			(damage.Attacker is not null && damage.Attacker != GameObject && ShieldActive && !InsideShield( damage.Attacker ));
		var announced = DeadlockDamage.Damaging( GameObject, damage, damage.Damage, refused );
		if ( shielded ) RaiseShield( damage.Attacker );
		if ( announced.Cancelled ) return;
		var attacker = announced.Instigator;
		var reported = MathF.Max( 0f, announced.AcceptedDamage );
		// Crossing the first threshold opens the authored brush. A single hit
		// cannot consume the health of a phase that has not yet begun.
		if ( !Vault && attacker != GameObject ) DeadlockVents.Reveal( attacker );
		float amount = reported;
		if ( Mitigation > 0 && attacker.IsValid() &&
			(attacker.GetComponentInParent<DeadlockHero>().IsValid() ||
			 attacker.GetComponentInParent<PlayerController>().IsValid()) && CheckProtection( true ) )
		{
			amount *= 1 - Mitigation * .01f;
			if ( !string.IsNullOrEmpty( ImpactPath ) && impactCooldown <= 0 )
			{
				impactCooldown = .08f;
				var center = Body.IsValid() ? Body.WorldTransform.PointToWorld( Body.Model.Bounds.Center ) : WorldPosition;
				var at = damage.Position;
				if ( !float.IsFinite( at.LengthSquared ) || at.DistanceSquared( center ) > 1024 * 1024 ) at = center;
				var direction = attacker.WorldPosition - at;
				ShowProtectionImpact( at, float.IsFinite( direction.LengthSquared ) && direction.LengthSquared > .001f
					? direction.Normal : Vector3.Up );
			}
		}
		restRemaining = RestDelay;
		bool tech = damage.Tags.Has( "spirit" ) || damage.Tags.Has( "ability" ) || damage.Tags.Has( "status" );
		// The game scales a hero's ability damage against a boss: m_flBossDamageScale is 0.5 on ten entries, 0.2 on
		// ability_stacking_damage and 0.75 on ability_necro_gravestone. The loader builds a DeadlockMidboss only on
		// npc_super_neutral, so a guardian, walker, shrine or neutral takes the hit whole.
		if ( tech && Midboss.IsValid() && attacker.GetComponentInParent<DeadlockHero>() is { } caster )
			amount *= caster.BossDamageScale;
		amount *= IncomingScale( attacker, tech );
		amount = Math.Max( amount, Math.Min( reported, 1 ) );
		// The pit boss shield takes the hit before the pool does; a shielded boss takes nothing.
		if ( Midboss.IsValid() ) amount = Midboss.Absorb( amount );
		DamageTaken = Math.Min( PhaseTwo ? TotalHealth : Capacity, DamageTaken + amount );
		EnterPhaseTwo();
		// The settled hit, so the scene's reticle sees the shot that landed here too.
		DeadlockDamage.Damaged( GameObject, damage, attacker, amount );
		bool pitDown = Midboss.IsValid() && Midboss.Hit( attacker );
		if ( DamageTaken < TotalHealth ) return;
		// A structure's death is the pool reaching its total; it is announced before the objective reports it down,
		// so a listener can keep it standing or take its corpse out of the death.
		var dying = DeadlockDamage.Dying( GameObject, damage, attacker );
		if ( dying.Cancelled )
		{
			DamageTaken = MathF.Min( DamageTaken, TotalHealth - 1f );
			return;
		}

		if ( !pitDown ) DeadlockHero.ReportKill( GameObject, attacker );
		if ( Match.IsValid() ) Match.ObjectiveDown( this );
		DeadlockDamage.Died( GameObject, damage, attacker, null );
		remaining = Math.Clamp( ResetDelay, 1, 120 );
		if ( Vault )
		{
			DropGift();
			if ( GetComponent<DeadlockHideoutButton>() is { ClaimParticle.Length: > 0 } button && button.Present == this )
			{
				opener = attacker;
				pendingSoul = true;
				TryPay();
			}
		}
	}

	private void TryPay()
	{
		nextPayment = Time.Now + .25f;
		if ( !DeadlockSouls.Emit( GameObject, opener.IsValid() ? opener : null, 1 ) ) return;
		pendingSoul = false;
		opener = null;
	}

	private void DropGift()
	{
		const string path = DeadlockMounts.PathPrefix + "entities/breakables/giftbox.prefab";
		if ( PrefabFile.Load( path ) is not { } prefab )
			return;
		var drop = GameObject.Clone( prefab, new CloneConfig
		{
			StartEnabled = false,
			Transform = new Transform( WorldPosition + Vector3.Up * 48 ),
		} );
		if ( !drop.IsValid() ) return;
		if ( drop.NetworkSpawn( true, null ) )
			gift = drop;
		else
			drop.Destroy();
	}

	protected override void OnDisabled()
	{
		SetShrineLights( false );
		protectionRemaining = restRemaining = healElapsed = presenceRemaining = 0;
		ClearProtectionEffects();
		StopPawnAttack();
		if ( Networking.IsHost && gift.IsValid() ) gift.Destroy();
		if ( core.IsValid() ) core.Destroy();
		displayed = -1;
	}

	// Captured escorts and deployed troops retain their map teams.
	internal bool HostileTo( BaseCombatNpc npc )
	{
		if ( npc is MountedLaneTrooper unit )
		{
			int team = unit.MapTeam;
			if ( team is 2 or 3 ) return GetComponent<DeadlockEntity>()?.Get( "teamnumber" ) == (team == 2 ? "3" : "2");
		}
		return npc.Faction == Factions.Enemy;
	}

	internal void Defend( List<BaseCombatNpc> visitors )
	{
		if ( !DefendsArea || !Active || !Networking.IsHost || DamageTaken >= TotalHealth )
			return;
		// Player-facing attacks run on the scan cadence; the visitor pulse keeps its own 1.5s gate.
		AttackPawns();
		if ( Time.Now < nextPulse )
			return;
		var start = WorldPosition + Vector3.Up * 72;
		var range = PhaseTwo ? PhaseTwoSight : Sight;
		foreach ( var npc in visitors )
		{
			if ( !npc.IsValid() || !npc.Active || npc.Health <= 0 ||
				start.DistanceSquared( npc.EyePosition ) > range * range || !HostileTo( npc ) )
				continue;
			var sight = Scene.Trace.Ray( start, npc.EyePosition ).IgnoreGameObjectHierarchy( GameObject )
				.IgnoreGameObjectHierarchy( npc.GameObject ).WithoutTags( "trigger" ).Run();
			if ( sight.Hit ) continue;
			nextPulse = Time.Now + 1.5f;
			flash = 0.16f;
			// m_flTrooperDamageResistPct is the structure's own intake against troopers, so it lands on this
			// impulse's way in (IncomingScale) and not on the damage the pulse deals out.
			((IDamageable)npc).OnDamage( new DamageInfo { Attacker = GameObject, Position = npc.EyePosition,
				Damage = TrooperDps * 1.5f } );
			break;
		}
	}

	// The lane objectives' own attacks on player pawns, straight from the VPK: the
	// guardian and watcher beams (m_flPlayerDPS with the player resist), the walker's
	// stomp and laser channel (its tier2 abilities), and the patron's laser with its
	// per-phase duration and cooldown. The base sentries carry no extractable attack
	// numbers, so they keep shooting nothing.
	internal sealed class ObjectiveSpec
	{
		public float Dps, Range, MaxHpDps, Windup, Channel, Cooldown;
		public float PhaseTwoChannel, PhaseTwoCooldown;
		public string Beam, Charge, StompWarning, StompImpact;
		public bool Stomps;
		public float StompRange, StompRadius, StompDamage, StompMaxHealthPct, StompStun, StompWindup, StompCooldown;
	}

	private static readonly Dictionary<string, ObjectiveSpec> ObjectiveSpecs = [];
	private bool attackLoaded;
	private ObjectiveSpec attackSpec;
	private Component pawnFocus;
	private float phaseUntil, channelEnd, pawnTick, stompReadyAt, beamReadyAt;
	private float beamMaxHealth;
	private GameObject chargeFx, beamFx, beamEnd;

	/// <summary>
	/// The player dps a lane objective's own attack reads, and the share of the victim's maximum health it adds a
	/// second: the guardian's and watcher's m_flPlayerDPS on the unit entry, and the laser abilities the walker's
	/// and patron's entries leave to the ability (125 a second plus 2% of the bar, 440 plus 5%). Both numbers come
	/// from the same read the structures fire with, so a sweep holding them to the ability's own values checks
	/// what the mount actually uses.
	/// </summary>
	public static (float Dps, float MaxHpDps) PlayerDps( string entry )
	{
		if ( string.IsNullOrEmpty( entry ) ) return (0f, 0f);
		var abilities = DeadlockVData.Find( "scripts/abilities.vdata" );
		float dps = 0, maxHpDps = 0;
		if ( entry == "npc_boss_tier2" && abilities?.Get( "citadel_ability_tier2boss_laser_beam" ) is { } walker )
		{
			dps = DeadlockHeroData.AbilityProperty( walker, "DPS", 0 );
			maxHpDps = DeadlockHeroData.AbilityProperty( walker, "MaxHPDPS", 0 );
		}
		else if ( entry == "npc_boss_tier3" &&
			abilities?.Get( "citadel_ability_tier3boss_laser_beam" )?.GetSubCollection( "m_BeamModifier" ) is { } beam )
		{
			dps = beam.GetFloatProperty( "m_flLaserDPSToPlayers", 0 );
			maxHpDps = beam.GetFloatProperty( "m_flLaserDPSMaxHealth", 0 );
		}
		if ( dps is not (> 0 and <= 1000) )
		{
			dps = DeadlockVData.Find( "scripts/npc_units.vdata" )?.Get( entry )?.GetFloatProperty( "m_flPlayerDPS", 0 ) ?? 0;
			maxHpDps = 0;
		}
		if ( dps is not (> 0 and <= 1000) ) return (0f, 0f);
		return (dps, maxHpDps is > 0 and <= 100 ? maxHpDps : 0f);
	}

	private ObjectiveSpec LoadAttackSpec()
	{
		if ( DefendingTeam is not (2 or 3) ) return null;
		var key = GetComponent<DeadlockEntity>()?.Classname switch
		{
			"info_super_trooper_spawn" => "npc_boss_tier1",
			"npc_boss_tier2" => "npc_boss_tier2",
			"npc_barrack_boss" => "npc_barrack_boss",
			"npc_boss_tier3" => "npc_boss_tier3",
			_ => null
		};
		if ( key is null ) return null;
		var cacheKey = $"{key}:{DefendingTeam}";
		if ( ObjectiveSpecs.TryGetValue( cacheKey, out var cached ) ) return cached;

		var unit = DeadlockVData.Find( "scripts/npc_units.vdata" )?.Get( key );
		var abilities = DeadlockVData.Find( "scripts/abilities.vdata" );
		var (playerDps, playerMaxHpDps) = PlayerDps( key );
		ObjectiveSpec spec = null;
		if ( playerDps is > 0 and <= 1000 )
		{
			var weapon = unit.GetSubCollection( "m_mapWeaponInfos" )?.GetSubCollection( "primary" );
			var range = unit.GetFloatProperty( "m_flPlayerAutoAttackRange", 0 );
			if ( range is not (> 0 and <= 5000) )
				range = weapon?.GetFloatProperty( "m_flRange", 0 ) ?? 0;
			if ( range is > 0 and <= 5000 )
				spec = new ObjectiveSpec
				{
					Dps = playerDps,
					MaxHpDps = playerMaxHpDps,
					Range = range,
					Beam = unit.GetStringProperty( "m_BeamWeaponParticle" ),
				};
		}
		if ( key == "npc_boss_tier2" && abilities?.Get( "citadel_ability_tier2boss_stomp" ) is { } stomp &&
			abilities.Get( "citadel_ability_tier2boss_laser_beam" ) is { } laser )
		{
			spec ??= new ObjectiveSpec();
			// The unit entry keeps raw-unit radii; the ability's own numbers are raw units
			// despite their meters label, so everything reads off the unit entry where it can.
			float windup = DeadlockHeroData.AbilityProperty( stomp, "AbilityCastDelay", 0 );
			float cooldown = DeadlockHeroData.AbilityProperty( stomp, "AbilityCooldown", 0 );
			spec.Stomps = true;
			spec.StompWindup = windup is > 0 and <= 5 ? windup : 1.43f;
			spec.StompCooldown = cooldown is >= 0 and <= 60 ? cooldown : 6;
			spec.StompRange = Bounded( unit.GetFloatProperty( "m_flStompAttemptRadius", 0 ), 3000 );
			spec.StompRadius = Bounded( unit.GetFloatProperty( "m_flStompImpactRadius", 0 ), 3000 );
			spec.StompDamage = Bounded( unit.GetFloatProperty( "m_flStompDamage", 0 ), 5000 );
			spec.StompMaxHealthPct = Bounded( unit.GetFloatProperty( "m_flStompDamageMaxHealthPercent", 0 ), 100 );
			spec.StompStun = Bounded( unit.GetFloatProperty( "m_flStunDuration", 0 ), 10 );
			spec.StompWarning = unit.GetStringProperty( "m_StompWarningEffect" );
			spec.StompImpact = unit.GetStringProperty( "m_StompImpactEffect" );
			float laserRange = DeadlockHeroData.AbilityProperty( laser, "AbilityCastRange", 0 );
			float laserWindup = DeadlockHeroData.AbilityProperty( laser, "AbilityCastDelay", 0 );
			float laserChannel = DeadlockHeroData.AbilityProperty( laser, "AbilityDuration", 0 );
			if ( playerDps is > 0 and <= 1000 )
			{
				spec.Dps = playerDps;
				spec.MaxHpDps = playerMaxHpDps;
				if ( laserRange is > 0 and <= 5000 ) spec.Range = laserRange;
				spec.Windup = laserWindup is > 0 and <= 5 ? laserWindup : 0;
				spec.Channel = laserChannel is > 0 and <= 30 ? laserChannel : 0;
				spec.Charge = laser.GetSubCollection( "m_LaserCharge" )?.GetStringProperty( "m_BeamChargingEffect" );
				// The walker's firing beam lives on the laser ability, not the unit entry.
				spec.Beam ??= laser.GetSubCollection( "m_LaserMid" )?.GetStringProperty( "m_BeamActiveEffect" );
			}
			if ( spec.Range <= 0 || spec.Dps <= 0 && !spec.Stomps ) spec = null;
		}
		if ( key == "npc_boss_tier3" && abilities?.Get( "citadel_ability_tier3boss_laser_beam" ) is { } patronLaser &&
			patronLaser.GetSubCollection( "m_BeamModifier" ) is { } beam )
		{
			spec ??= new ObjectiveSpec();
			// The patron's laser numbers live on the ability's beam modifier; the phase split
			// and both cooldowns live on the unit entry.
			float range = DeadlockHeroData.AbilityProperty( patronLaser, "AbilityCastRange", 0 );
			if ( playerDps is > 0 and <= 1000 && range is > 0 and <= 5000 )
			{
				spec.Dps = playerDps;
				spec.MaxHpDps = playerMaxHpDps;
				spec.Range = range;
				spec.Channel = Bounded( unit.GetFloatProperty( "m_flLaserDurationPhase1", 0 ), 30 );
				spec.PhaseTwoChannel = Bounded( unit.GetFloatProperty( "m_flLaserDurationPhase2", 0 ), 30 );
				spec.Cooldown = Bounded( unit.GetFloatProperty( "m_flLaserCooldownPhase1", 0 ), 60 );
				spec.PhaseTwoCooldown = Bounded( unit.GetFloatProperty( "m_flLaserCooldownPhase2", 0 ), 60 );
				// Team three is Mother, whose model group the loader reads as Sapphire.
				bool sapphire = DefendingTeam == 3;
				spec.Charge = beam.GetStringProperty( sapphire ? "m_SapphLaserChargingEffect" : "m_AmberLaserChargingEffect" );
				spec.Beam = beam.GetStringProperty( sapphire ? "m_SapphLaserBeamEffect" : "m_AmberLaserBeamEffect" );
			}
			if ( spec.Range <= 0 || spec.Dps <= 0 ) spec = null;
		}
		ObjectiveSpecs[cacheKey] = spec;
		return spec;
	}

	private static float Bounded( float value, float limit ) => float.IsFinite( value ) && value is > 0 ? MathF.Min( value, limit ) : 0;

	// Where the structure sees from, as against where its beam is drawn: the sight point sits at the height
	// the mount's trooper pulse (WorldPosition + Up*72) and the map checks already use, while the beam leaves
	// the body's core. Tying the sight to the model put the patron's eye at the top of a 1,962-unit statue,
	// where the pit's own geometry stands between it and anything in the arena and nothing was ever acquired.
	private Vector3 SightOrigin() => WorldPosition + Vector3.Up * 96;

	private Vector3 BeamOrigin() => Body.IsValid() && Body.Model is { } model
		? Body.WorldTransform.PointToWorld( model.Bounds.Center )
		: WorldPosition + Vector3.Up * 96;

	private bool PawnFocusValid( ObjectiveSpec spec, Vector3 origin )
	{
		if ( pawnFocus is not { Active: true } focus || !DeadlockSouls.Eligible( focus ) ) return false;
		if ( DeadlockHero.HiddenFrom( focus.GameObject, GameObject ) ) return false;
		int team = DeadlockLaneRoutes.TeamFor( focus.GameObject );
		if ( team is not (2 or 3) || team == DefendingTeam ) return false;
		if ( WorldPosition.DistanceSquared( focus.GameObject.WorldPosition ) > AttackRange( spec ) * AttackRange( spec ) ) return false;
		var aim = DeadlockMidboss.Aim( focus.GameObject );
		var ray = Scene.Trace.Ray( origin, aim ).IgnoreGameObjectHierarchy( GameObject )
			.IgnoreGameObjectHierarchy( focus.GameObject );
		// The gate brush stands on the structure: a ray from its own body starts inside that brush, which
		// without this left every structure unable to see a pawn inside its reach.
		if ( BlockingBrush.IsValid() ) ray = ray.IgnoreGameObjectHierarchy( BlockingBrush );
		var sight = ray.WithoutTags( "trigger", "npcclip", "playerclip" ).Run();
		return !sight.Hit && !sight.StartedSolid;
	}

	private Component NearestPawn( float range )
	{
		Component best = null;
		float nearest = range * range;
		void Consider( Component candidate )
		{
			if ( candidate is not { Active: true } || !DeadlockSouls.Eligible( candidate ) ) return;
			// An invisible hero inside its spotted radius is not a target a guardian or walker picks.
			if ( DeadlockHero.HiddenFrom( candidate.GameObject, GameObject ) ) return;
			int team = DeadlockLaneRoutes.TeamFor( candidate.GameObject );
			if ( team is not (2 or 3) || team == DefendingTeam ) return;
			float distance = WorldPosition.DistanceSquared( candidate.GameObject.WorldPosition );
			if ( distance >= nearest ) return;
			best = candidate;
			nearest = distance;
		}
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
			if ( !hero.KnockedOut ) Consider( hero );
		foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
			if ( pc.GetComponent<DeadlockHero>() is null ) Consider( pc );
		return best;
	}

	private float AttackRange( ObjectiveSpec spec ) =>
		PhaseTwo && PhaseTwoSight > 0 ? MathF.Min( PhaseTwoSight, spec.Range ) : spec.Range;

	private float BeamChannel( ObjectiveSpec spec ) =>
		PhaseTwo && spec.PhaseTwoChannel > 0 ? spec.PhaseTwoChannel : spec.Channel;

	private float BeamCooldown( ObjectiveSpec spec ) =>
		PhaseTwo && spec.PhaseTwoCooldown > 0 ? spec.PhaseTwoCooldown : spec.Cooldown;

	private void AttackPawns()
	{
		if ( !attackLoaded )
		{
			// A structure's team can arrive after the first tick that asks; a spec read without one is
			// empty, so only the read that has a team is the one worth keeping.
			if ( DefendingTeam is not (2 or 3) ) return;
			attackLoaded = true;
			attackSpec = LoadAttackSpec();
		}
		if ( attackSpec is not { } spec ) return;
		// A patron mid-reform neither fires nor holds a beam: the dying state is untargetable.
		if ( Transforming ) { StopPawnAttack(); return; }
		float now = Time.Now;

		if ( pawnPhase == 1 && now >= phaseUntil )
		{
			ClearChargeFx();
			if ( stomping ) StompImpact( spec );
			else if ( pawnFocus is { Active: true } && DeadlockSouls.Eligible( pawnFocus ) )
			{
				pawnPhase = 2;
				// Zero channels on the guardian and watcher beams: they hold until the target breaks away.
				float channel = BeamChannel( spec );
				channelEnd = channel > 0 ? now + channel : float.PositiveInfinity;
				pawnTick = now;
				beamMaxHealth = spec.MaxHpDps > 0 ? MaxHealthOf( pawnFocus.GameObject ) : 0;
				ShowBeam( spec );
			}
			else StopPawnAttack();
		}
		if ( pawnPhase == 2 )
		{
			if ( now >= channelEnd || !PawnFocusValid( spec, SightOrigin() ) )
			{
				beamReadyAt = now + BeamCooldown( spec );
				StopPawnAttack();
				return;
			}
			TickBeam( spec );
			return;
		}
		// A winding stomp keeps its committed target; otherwise pick fresh each scan.
		if ( pawnPhase == 0 )
		{
			if ( now < beamReadyAt ) return;
			pawnFocus = NearestPawn( spec.Stomps ? MathF.Max( AttackRange( spec ), spec.StompRange ) : AttackRange( spec ) );
			if ( pawnFocus is null ) return;
			// Only commit to a target the structure can draw a line to. On the frame clock an attempt that keeps
			// failing would otherwise raise and drop the charge telegraph every frame at a pawn behind cover.
			if ( !PawnFocusValid( spec, SightOrigin() ) ) { pawnFocus = null; return; }
			stomping = spec.Stomps && now >= stompReadyAt &&
				WorldPosition.DistanceSquared( pawnFocus.GameObject.WorldPosition ) <= spec.StompRange * spec.StompRange;
			pawnPhase = 1;
			phaseUntil = now + (stomping ? spec.StompWindup : spec.Windup);
			if ( stomping ) ShowCharge( spec.StompWarning );
			else if ( spec.Charge is not null ) ShowCharge( spec.Charge );
		}
	}

	private int pawnPhase;
	private bool stomping;

	private void StompImpact( ObjectiveSpec spec )
	{
		stompReadyAt = Time.Now + spec.StompCooldown;
		pawnPhase = 0;
		pawnFocus = null;
		var at = WorldPosition;
		if ( !Application.IsDedicatedServer && !string.IsNullOrEmpty( spec.StompImpact ) &&
			DeadlockParticleSystem.Load( spec.StompImpact ) is { Definition: not null } particle )
		{
			var go = new GameObject( true, "Walker stomp" ) { NetworkMode = NetworkMode.Never, WorldPosition = at };
			go.Components.Create<DeadlockParticleEffect>().Particle = particle;
		}
		float radiusSquared = spec.StompRadius * spec.StompRadius;
		void Hit( Component candidate )
		{
			if ( candidate is not { Active: true } || !DeadlockSouls.Eligible( candidate ) ) return;
			int team = DeadlockLaneRoutes.TeamFor( candidate.GameObject );
			if ( team is not (2 or 3) || team == DefendingTeam ) return;
			if ( candidate.GameObject.WorldPosition.DistanceSquared( at ) > radiusSquared ) return;
			if ( candidate.GameObject.GetComponentInParent<Component.IDamageable>() is not { } receiver ) return;
			float max = MaxHealthOf( candidate.GameObject );
			float damage = spec.StompDamage + (max > 0 ? spec.StompMaxHealthPct * .01f * max : 0);
			receiver.OnDamage( new DamageInfo { Attacker = GameObject, Position = candidate.GameObject.WorldPosition, Damage = damage } );
			if ( spec.StompStun > 0 )
				DeadlockStatus.Apply( candidate.GameObject, new DeadlockStatusSpec
				{ Attacker = GameObject, Name = "citadel_ability_tier2boss_stomp", Duration = spec.StompStun, Stunned = true } );
		}
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
			if ( !hero.KnockedOut ) Hit( hero );
		foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
			if ( pc.GetComponent<DeadlockHero>() is null ) Hit( pc );
	}

	private static float MaxHealthOf( GameObject pawn )
	{
		if ( pawn.GetComponentInParent<DeadlockHero>() is { } hero ) return hero.MaxHealth;
		var type = Game.TypeLibrary.GetType<Component>( "Player" );
		if ( type is not null && pawn.GetComponentInParent<PlayerController>() is { } pc &&
			pc.GameObject.Components.Get( type.TargetType, FindMode.Enabled | FindMode.InSelf ) is { } player &&
			type.GetProperty( "MaxHealth" )?.GetValue( player ) is float max )
			return max;
		return 0;
	}

	private void TickBeam( ObjectiveSpec spec )
	{
		float elapsed = Time.Now - pawnTick;
		pawnTick = Time.Now;
		if ( elapsed <= 0 ) return;
		var aim = DeadlockMidboss.Aim( pawnFocus.GameObject );
		if ( beamEnd.IsValid() ) beamEnd.WorldPosition = aim;
		if ( pawnFocus.GameObject.GetComponentInParent<Component.IDamageable>() is not { } receiver ) return;
		// m_flPlayerDPS is a rate against players and a beam is one, so the tick is this frame's share
		// of it; m_flLaserDPSMaxHealth rides on the victim's whole bar, sampled when the beam opened.
		float damage = (spec.Dps + spec.MaxHpDps * .01f * beamMaxHealth) * elapsed;
		receiver.OnDamage( new DamageInfo { Attacker = GameObject, Position = aim, Damage = damage } );
	}

	private void ShowCharge( string path )
	{
		ClearChargeFx();
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( path ) ||
			DeadlockParticleSystem.Load( path ) is not { Definition: not null } particle ) return;
		chargeFx = new GameObject( true, "Objective windup" ) { NetworkMode = NetworkMode.Never, WorldPosition = BeamOrigin() };
		chargeFx.Components.Create<DeadlockParticleEffect>().Particle = particle;
	}

	private void ShowBeam( ObjectiveSpec spec )
	{
		ClearBeam();
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( spec.Beam ) ||
			DeadlockParticleSystem.Load( spec.Beam ) is not { Definition: not null } particle ) return;
		beamEnd = new GameObject( true, "Objective aim" ) { NetworkMode = NetworkMode.Never, WorldPosition = DeadlockMidboss.Aim( pawnFocus.GameObject ) };
		beamFx = new GameObject( false, "Objective beam" ) { NetworkMode = NetworkMode.Never, WorldPosition = BeamOrigin() };
		var fx = beamFx.Components.Create<DeadlockParticleEffect>();
		fx.Particle = particle;
		fx.ControlPoints = [beamFx, beamEnd];
		beamFx.Enabled = true;
	}

	private void ClearChargeFx()
	{
		if ( chargeFx.IsValid() ) chargeFx.Destroy();
		chargeFx = null;
	}

	private void ClearBeam()
	{
		if ( beamFx.IsValid() ) beamFx.Destroy();
		if ( beamEnd.IsValid() ) beamEnd.Destroy();
		beamFx = beamEnd = null;
	}

	private void StopPawnAttack()
	{
		ClearChargeFx();
		ClearBeam();
		pawnPhase = 0;
		pawnFocus = null;
	}

	private DeadlockLaneRoutes growthRoutes;
	private float capacityBasis;
	private float phaseTwoBasis;
	private int grownMinute = -1;

	/// <summary>
	/// Both growth phases read the round clock and set an absolute value from their own basis, so the
	/// value is recomputed when the whole minute changes rather than accumulated per tick.
	/// </summary>
	private void Grow()
	{
		if ( !growthRoutes.IsValid() ) growthRoutes = Scene.GetAllComponents<DeadlockLaneRoutes>().FirstOrDefault();
		if ( !growthRoutes.IsValid() || growthRoutes.Winner > 0 ) return;
		int minute = DeadlockObjectiveGrowth.Minute( growthRoutes );
		if ( minute == grownMinute && capacityBasis > 0 ) return;
		if ( capacityBasis <= 0 ) capacityBasis = Capacity;
		if ( phaseTwoBasis <= 0 ) phaseTwoBasis = PhaseTwoHealth;
		grownMinute = minute;
		Capacity = DeadlockObjectiveGrowth.Health( capacityBasis, minute, GrowthPerMinute, GrowthStartMinute );
		if ( phaseTwoBasis > 0 )
			PhaseTwoHealth = DeadlockObjectiveGrowth.Health( phaseTwoBasis, minute, PhaseTwoGrowthPerMinute, PhaseTwoGrowthStartMinute );
	}

	protected override void OnUpdate()
	{
		if ( !Body.IsValid() || Capacity <= 0 )
			return;
		TickBodyState();
		TickTransition();
		if ( Midboss.IsValid() && Midboss.Waiting )
		{
			Body.Enabled = false;
			if ( Hull.IsValid() ) Hull.Enabled = false;
			displayed = -1;
			return;
		}
		if ( Sacrifice.IsValid() )
		{
			if ( Sacrifice.Tick( this, normal ) ) DamageTaken = 0;
			return;
		}
		if ( Networking.IsHost && ( GrowthPerMinute > 0 || PhaseTwoGrowthPerMinute > 0 ) ) Grow();
		if ( Networking.IsHost && DefendingTeam is 2 or 3 ) TickStage();
		// A beam's damage is a rate, so the whole attack machine — picking the target included — runs on the
		// frame clock; the camp scan that calls Defend is only one of the doors into it. Ticking here is what
		// makes a second of beam the data's dps instead of one sample per scan.
		if ( Networking.IsHost && DefendsArea && DefendingTeam is 2 or 3 ) AttackPawns();
		if ( Networking.IsHost && pendingSoul && Time.Now >= nextPayment ) TryPay();
		if ( Networking.IsHost && DefendingTeam != 0 ) Recover();
		if ( DefendingTeam != 0 ) UpdateProtectionEffects();
		if ( Networking.IsHost && !Match.IsValid() && DamageTaken >= TotalHealth && (remaining -= Time.Delta) <= 0 && !pendingSoul )
		{
			if ( gift.IsValid() ) gift.Destroy();
			DamageTaken = 0;
			// The free-play respawn is the only reset outside a round's own objective reset.
			if ( Networking.IsHost ) { PhaseTwoReached = false; PhaseTwoBegins = 0; }
		}
		if ( flash > 0 && DamageTaken < TotalHealth && displayed == DamageTaken )
		{
			flash -= Time.Delta;
			Body.Tint = new Color( 1.8f, 1.55f, 1.1f );
			if ( flash <= 0 ) displayed = -1;
			return;
		}
		if ( displayed == DamageTaken ) return;
		displayed = DamageTaken;
		var up = DamageTaken < TotalHealth;
		// The effigy is the pit statue the patron is bound to; TickTransition takes it down for the
		// collapse and raises it again for the transform up before the orb replaces it.
		if ( ObjectiveAmbient.IsValid() ) ObjectiveAmbient.Enabled = up && !PhaseTwoReached;
		// The full animation envelope includes outstretched arms. During
		// phase two it would fill the pit and block entry to the shield.
		if ( PhaseTwoHealth > 0 && Hull is BoxCollider box && ObjectiveAmbient.IsValid() &&
			ObjectiveAmbient.GetComponent<ModelRenderer>( true ) is { Model: { } pedestal } )
		{
			var bounds = Body.Model.Bounds;
			box.Center = bounds.Center;
			box.Scale = PhaseTwo && !Transforming
				? new Vector3( Math.Min( bounds.Size.x, pedestal.Bounds.Size.x ),
					Math.Min( bounds.Size.y, pedestal.Bounds.Size.y ), bounds.Size.z )
				: bounds.Size;
		}
		SetShrineLights( !up );
		var fraction = PhaseTwo ? (DamageTaken - Capacity) / PhaseTwoHealth : DamageTaken / Capacity;
		Body.Tint = Color.Lerp( normal, new Color( 1, 0.18f, 0.08f ), fraction * 0.75f );
		Body.Enabled = up;
		if ( Hull.IsValid() ) Hull.Enabled = up;
		if ( !up || !PhaseTwo || Transforming )
		{
			if ( core.IsValid() ) core.Destroy();
		}
		else if ( !core.IsValid() && !Application.IsDedicatedServer )
			core = BuildPhaseCore();
		TickFade( Time.Now );
	}
}
