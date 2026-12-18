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

	private void Recover()
	{
		// Read-only queries can run outside the scene tick. Keep the timers on the host's simulation clock.
		protectionRemaining = Math.Max( 0, protectionRemaining - Time.Delta );
		restRemaining = Math.Max( 0, restRemaining - Time.Delta );
		presenceRemaining = Math.Max( 0, presenceRemaining - Time.Delta );
		// Never undo a phase transition or resurrect a defeated objective.
		float floor = PhaseTwo ? Capacity : 0;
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
	[Property] public float PhaseTwoSight { get; set; }
	[Property] public string PhaseTwoEffect { get; set; }
	public bool PhaseTwo => PhaseTwoHealth > 0 && DamageTaken >= Capacity;
	public float TotalHealth => Capacity + PhaseTwoHealth;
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
			if ( Sacrifice.Strike( this, damage ) )
				DamageTaken = Capacity * Sacrifice.Hits / 8f;
			return;
		}
		if ( !Networking.IsHost || !Active || !float.IsFinite( damage.Damage ) || damage.Damage <= 0 ||
			Capacity <= 0 || DamageTaken >= TotalHealth )
			return;
		if ( Match.IsValid() && !Match.AllowsHit( this, damage.Attacker ) ) return;
		if ( Midboss.IsValid() && !Midboss.AcceptsHits ) return;
		// Ownerless scripted changes still work, including practice reset.
		if ( damage.Attacker is not null && damage.Attacker != GameObject && ShieldActive && !InsideShield( damage.Attacker ) ) return;
		// Crossing the first threshold opens the authored brush. A single hit
		// cannot consume the health of a phase that has not yet begun.
		if ( !Vault && damage.Attacker != GameObject ) DeadlockVents.Reveal( damage.Attacker );
		float amount = damage.Damage;
		if ( Mitigation > 0 && damage.Attacker.IsValid() &&
			(damage.Attacker.GetComponentInParent<DeadlockHero>().IsValid() ||
			 damage.Attacker.GetComponentInParent<PlayerController>().IsValid()) && CheckProtection( true ) )
		{
			amount *= 1 - Mitigation * .01f;
			if ( !string.IsNullOrEmpty( ImpactPath ) && impactCooldown <= 0 )
			{
				impactCooldown = .08f;
				var center = Body.IsValid() ? Body.WorldTransform.PointToWorld( Body.Model.Bounds.Center ) : WorldPosition;
				var at = damage.Position;
				if ( !float.IsFinite( at.LengthSquared ) || at.DistanceSquared( center ) > 1024 * 1024 ) at = center;
				var direction = damage.Attacker.WorldPosition - at;
				ShowProtectionImpact( at, float.IsFinite( direction.LengthSquared ) && direction.LengthSquared > .001f
					? direction.Normal : Vector3.Up );
			}
		}
		restRemaining = RestDelay;
		DamageTaken = Math.Min( PhaseTwo ? TotalHealth : Capacity, DamageTaken + amount );
		if ( Midboss.IsValid() ) Midboss.Hit();
		if ( DamageTaken < TotalHealth ) return;
		if ( Match.IsValid() ) Match.ObjectiveDown( this );
		remaining = Math.Clamp( ResetDelay, 1, 120 );
		if ( Vault )
		{
			DropGift();
			if ( GetComponent<DeadlockHideoutButton>() is { ClaimParticle.Length: > 0 } button && button.Present == this )
			{
				opener = damage.Attacker;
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
			float resist = npc is MountedLaneTrooper unit ? unit.Against( this )?.Resistance ?? 0 : 0;
			((IDamageable)npc).OnDamage( new DamageInfo { Attacker = GameObject, Position = npc.EyePosition,
				Damage = TrooperDps * 1.5f * (1 - Math.Clamp( resist, 0, 100 ) * .01f) } );
			break;
		}
	}

	// The lane objectives' own attacks on player pawns, straight from the VPK: the
	// guardian and watcher beams (m_flPlayerDPS with the player resist), the walker's
	// stomp and laser channel (its tier2 abilities). The patron and the base sentries
	// carry no extractable attack numbers, so they keep shooting nothing.
	internal sealed class ObjectiveSpec
	{
		public float Dps, Resist, Range, MaxHpDps, Windup, Channel;
		public string Beam, Charge, StompWarning, StompImpact;
		public bool Stomps;
		public float StompRange, StompRadius, StompDamage, StompMaxHealthPct, StompStun, StompWindup, StompCooldown;
	}

	private static readonly Dictionary<string, ObjectiveSpec> ObjectiveSpecs = [];
	private bool attackLoaded;
	private ObjectiveSpec attackSpec;
	private Component pawnFocus;
	private float phaseUntil, channelEnd, pawnTick, stompReadyAt;
	private GameObject chargeFx, beamFx, beamEnd;

	private ObjectiveSpec LoadAttackSpec()
	{
		if ( DefendingTeam is not (2 or 3) ) return null;
		var key = GetComponent<DeadlockEntity>()?.Classname switch
		{
			"info_super_trooper_spawn" => "npc_boss_tier1",
			"npc_boss_tier2" => "npc_boss_tier2",
			"npc_barrack_boss" => "npc_barrack_boss",
			_ => null
		};
		if ( key is null ) return null;
		if ( ObjectiveSpecs.TryGetValue( key, out var cached ) ) return cached;

		var unit = DeadlockVData.Find( "scripts/npc_units.vdata" )?.Get( key );
		var abilities = DeadlockVData.Find( "scripts/abilities.vdata" );
		ObjectiveSpec spec = null;
		if ( unit?.GetFloatProperty( "m_flPlayerDPS", 0 ) is > 0 and <= 1000 )
		{
			var weapon = unit.GetSubCollection( "m_mapWeaponInfos" )?.GetSubCollection( "primary" );
			var range = unit.GetFloatProperty( "m_flPlayerAutoAttackRange", 0 );
			if ( range is not (> 0 and <= 5000) )
				range = weapon?.GetFloatProperty( "m_flRange", 0 ) ?? 0;
			if ( range is > 0 and <= 5000 )
				spec = new ObjectiveSpec
				{
					Dps = unit.GetFloatProperty( "m_flPlayerDPS", 0 ),
					Resist = unit.GetFloatProperty( "m_flPlayerDamageResistPct", 0 ),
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
			float laserDps = DeadlockHeroData.AbilityProperty( laser, "DPS", 0 );
			float laserMaxHpDps = DeadlockHeroData.AbilityProperty( laser, "MaxHPDPS", 0 );
			float laserRange = DeadlockHeroData.AbilityProperty( laser, "AbilityCastRange", 0 );
			float laserWindup = DeadlockHeroData.AbilityProperty( laser, "AbilityCastDelay", 0 );
			float laserChannel = DeadlockHeroData.AbilityProperty( laser, "AbilityDuration", 0 );
			if ( laserDps is > 0 and <= 1000 )
			{
				spec.Dps = laserDps;
				spec.MaxHpDps = laserMaxHpDps is > 0 and <= 100 ? laserMaxHpDps : 0;
				if ( laserRange is > 0 and <= 5000 ) spec.Range = laserRange;
				spec.Windup = laserWindup is > 0 and <= 5 ? laserWindup : 0;
				spec.Channel = laserChannel is > 0 and <= 30 ? laserChannel : 0;
				spec.Charge = laser.GetSubCollection( "m_LaserCharge" )?.GetStringProperty( "m_BeamChargingEffect" );
				// The walker's firing beam lives on the laser ability, not the unit entry.
				spec.Beam ??= laser.GetSubCollection( "m_LaserMid" )?.GetStringProperty( "m_BeamActiveEffect" );
			}
			if ( spec.Range <= 0 || spec.Dps <= 0 && !spec.Stomps ) spec = null;
		}
		ObjectiveSpecs[key] = spec;
		return spec;
	}

	private static float Bounded( float value, float limit ) => float.IsFinite( value ) && value is > 0 ? MathF.Min( value, limit ) : 0;

	private Vector3 BeamOrigin()
	{
		if ( Body.IsValid() && Body.Model is { } model )
		{
			var center = Body.WorldTransform.PointToWorld( model.Bounds.Center );
			return center + Vector3.Up * (model.Bounds.Size.z * Body.WorldScale.z * .5f);
		}
		return WorldPosition + Vector3.Up * 96;
	}

	private bool PawnFocusValid( ObjectiveSpec spec, Vector3 origin )
	{
		if ( pawnFocus is not { Active: true } focus || !DeadlockSouls.Eligible( focus ) ) return false;
		int team = DeadlockLaneRoutes.TeamFor( focus.GameObject );
		if ( team is not (2 or 3) || team == DefendingTeam ) return false;
		if ( WorldPosition.DistanceSquared( focus.GameObject.WorldPosition ) > spec.Range * spec.Range ) return false;
		var aim = DeadlockMidboss.Aim( focus.GameObject );
		var sight = Scene.Trace.Ray( origin, aim ).IgnoreGameObjectHierarchy( GameObject )
			.IgnoreGameObjectHierarchy( focus.GameObject ).WithoutTags( "trigger", "npcclip", "playerclip" ).Run();
		return !sight.Hit && !sight.StartedSolid;
	}

	private Component NearestPawn( float range )
	{
		Component best = null;
		float nearest = range * range;
		void Consider( Component candidate )
		{
			if ( candidate is not { Active: true } || !DeadlockSouls.Eligible( candidate ) ) return;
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

	private void AttackPawns()
	{
		if ( !attackLoaded ) { attackLoaded = true; attackSpec = LoadAttackSpec(); }
		if ( attackSpec is not { } spec ) return;
		float now = Time.Now;

		if ( pawnPhase == 1 && now >= phaseUntil )
		{
			ClearChargeFx();
			if ( stomping ) StompImpact( spec );
			else if ( pawnFocus is { Active: true } && DeadlockSouls.Eligible( pawnFocus ) )
			{
				pawnPhase = 2;
				// Zero channels on the guardian and watcher beams: they hold until the target breaks away.
				channelEnd = spec.Channel > 0 ? now + spec.Channel : float.PositiveInfinity;
				pawnTick = now;
				ShowBeam( spec );
			}
			else StopPawnAttack();
		}
		if ( pawnPhase == 2 )
		{
			if ( now >= channelEnd || !PawnFocusValid( spec, BeamOrigin() ) )
			{
				StopPawnAttack();
				return;
			}
			TickBeam( spec );
			return;
		}
		// A winding stomp keeps its committed target; otherwise pick fresh each scan.
		if ( pawnPhase == 0 )
		{
			pawnFocus = NearestPawn( spec.Stomps ? MathF.Max( spec.Range, spec.StompRange ) : spec.Range );
			if ( pawnFocus is null ) return;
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
		float damage = spec.Dps * elapsed * (1 - Math.Clamp( spec.Resist, -100, 100 ) * .01f);
		float max = spec.MaxHpDps > 0 ? MaxHealthOf( pawnFocus.GameObject ) : 0;
		if ( max > 0 ) damage += spec.MaxHpDps * .01f * max * elapsed;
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

	protected override void OnUpdate()
	{
		if ( !Body.IsValid() || Capacity <= 0 )
			return;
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
		if ( Networking.IsHost && pendingSoul && Time.Now >= nextPayment ) TryPay();
		if ( Networking.IsHost && DefendingTeam != 0 ) Recover();
		if ( DefendingTeam != 0 ) UpdateProtectionEffects();
		if ( Networking.IsHost && !Match.IsValid() && DamageTaken >= TotalHealth && (remaining -= Time.Delta) <= 0 && !pendingSoul )
		{
			if ( gift.IsValid() ) gift.Destroy();
			DamageTaken = 0;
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
		if ( ObjectiveAmbient.IsValid() ) ObjectiveAmbient.Enabled = up && !PhaseTwo;
		// The full animation envelope includes outstretched arms. During
		// phase two it would fill the pit and block entry to the shield.
		if ( PhaseTwoHealth > 0 && Hull is BoxCollider box && ObjectiveAmbient.IsValid() &&
			ObjectiveAmbient.GetComponent<ModelRenderer>( true ) is { Model: { } pedestal } )
		{
			var bounds = Body.Model.Bounds;
			box.Center = bounds.Center;
			box.Scale = PhaseTwo
				? new Vector3( Math.Min( bounds.Size.x, pedestal.Bounds.Size.x ),
					Math.Min( bounds.Size.y, pedestal.Bounds.Size.y ), bounds.Size.z )
				: bounds.Size;
		}
		SetShrineLights( !up );
		var fraction = PhaseTwo ? (DamageTaken - Capacity) / PhaseTwoHealth : DamageTaken / Capacity;
		Body.Tint = Color.Lerp( normal, new Color( 1, 0.18f, 0.08f ), fraction * 0.75f );
		Body.Enabled = up;
		if ( Hull.IsValid() ) Hull.Enabled = up;
		if ( BlockingBrush.IsValid() ) BlockingBrush.Enabled = DamageTaken < Capacity;
		if ( !up || !PhaseTwo )
		{
			if ( core.IsValid() ) core.Destroy();
		}
		else if ( !core.IsValid() && !Application.IsDedicatedServer && !string.IsNullOrEmpty( PhaseTwoEffect ) &&
			DeadlockParticleSystem.Load( PhaseTwoEffect ) is { } particle )
		{
			core = new GameObject( GameObject, true, "Exposed core" );
			core.NetworkMode = NetworkMode.Never;
			core.LocalPosition = Body.Model.Bounds.Center;
			var fx = core.Components.Create<DeadlockParticleEffect>( false );
			fx.Particle = particle;
			fx.Enabled = true;
		}
	}
}
