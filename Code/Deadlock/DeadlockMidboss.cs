using System;
using System.Linq;

namespace Deadlock;

[Hide]
public sealed partial class DeadlockMidboss : Component
{
	[Property] public DeadlockPracticeTarget Target { get; set; }
	[Property] public float InitialDelay { get; set; }
	[Property] public float Interval { get; set; }
	[Property] public float Minimum { get; set; }
	[Property] public float Change { get; set; }
	[Property] public float Growth { get; set; }
	[Property] public float BaseHealth { get; set; }
	[Property] public float Regen { get; set; }
	[Property] public float Damage { get; set; }
	[Property] public float Period { get; set; }
	[Property] public float Range { get; set; }
	[Property] public float DeathDelay { get; set; }
	[Property] public float DropHeight { get; set; }
	[Property] public float DropTime { get; set; }
	[Property] public float Spread { get; set; }
	[Property] public float Clearance { get; set; }
	[Property] public int Count { get; set; }
	[Property] public int Value { get; set; }
	[Property] public float RewardGrowth { get; set; }
	[Property] public float BuffDuration { get; set; }
	[Property] public float[] TrooperHealth { get; set; } = [];
	[Property] public float[] Recovery { get; set; } = [];
	[Sync( SyncFlags.FromHost )] public int AmberStacks { get; private set; }
	[Sync( SyncFlags.FromHost )] public int SapphireStacks { get; private set; }
	private int amberUntil, sapphireUntil;

	private int Stacks( int team ) => !Active || !round.IsValid() || !round.RoundLive ? 0 :
		team == 2 && round.RoundSeconds < amberUntil ? AmberStacks :
		team == 3 && round.RoundSeconds < sapphireUntil ? SapphireStacks : 0;

	internal float RecoveryScale( int team ) => Factor( Recovery, Stacks( team ), .1f, 1 );
	internal float WaveScale( int team ) => Factor( TrooperHealth, Stacks( team ), 1, 3 );

	private static float Factor( float[] data, int stacks, float min, float max ) =>
		stacks > 0 && stacks <= data.Length && data[stacks - 1] >= min && data[stacks - 1] <= max
			? data[stacks - 1] : 1;
	[Property] public string Beam { get; set; }
	// m_DyingSmallExplosion plays where the boss falls; m_DyingFinalExplosion goes off a dying duration later.
	[Property] public string Dying { get; set; }
	[Property] public string Explosion { get; set; }
	[Property] public string Falling { get; set; }
	[Property] public string Ready { get; set; }
	[Property] public DeadlockMapAudioSource Telegraph { get; set; }
	[Property] public DeadlockMapAudioSource Pickup { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Waiting { get; private set; }
	[Sync( SyncFlags.FromHost )] public int SpawnAt { get; private set; }
	[Sync( SyncFlags.FromHost )] public GameObject Focus { get; private set; }
	private DeadlockLaneRoutes round;
	private readonly List<DeadlockMidbossDrop> drops = [];
	private GameObject beam, end, explosion, shown;
	private float fireAt, nextScan, lastContact, release, clearBurst, nextWake;
	private int kills;
	private bool engaged;
	private Vector3 Eye => WorldPosition + Vector3.Up * 120;
	// The pit opens with the round: neutral_camp_midboss.m_iInitialSpawnDelayInSeconds is 0, and the
	// only gate is CTriggerMidBossShield's modifier_citadel_can_damage_mid_boss, mirrored by OnDamage.
	// COND_MIDBOSS_AGGROED holds while now < last aggro + m_flAggroDuration (npc_mid_boss.cpp,
	// GatherConditions), and the generic AI refreshes that stamp whenever the boss has an enemy,
	// so entering the pit wakes it and a hit only refreshes the same clock.
	public bool AcceptsHits => Active && !Waiting && (!round.IsValid() || round.RoundLive);

	internal void Restart( DeadlockLaneRoutes match )
	{
		if ( !Networking.IsHost || !Target.IsValid() ) return;
		Clear();
		round = match;
		kills = 0;
		LoadRamp();
		LoadCharge();
		SpawnAt = round.IsValid() ? (int)Math.Ceiling( Math.Max( 0, InitialDelay ) ) : 0;
		Waiting = SpawnAt > 0;
		Target.BulletResist = BulletArmour;
		Target.ResetMidboss( BaseHealth );
		ResetEngagement();
	}

	private void ResetEngagement()
	{
		engagedSeconds = 0;
		RampResist = 0;
		charging = false;
		chargeReleaseAt = 0;
		nextCharge = 0;
		fired = false;
		shieldReadyAt = 0;
		if ( Target.IsValid() ) Target.MidbossResist = 0;
		if ( Shielded ) LowerShield();
	}

	// npc_super_neutral's npc_boss_intrinsic lists MODIFIER_VALUE_BULLET_ARMOR_DAMAGE_RESIST: 15.
	// The target's resist channel applies it to every hit it takes, so the pit boss stands up to
	// the damage the unit data implies.
	private static float? bulletArmour;

	private static float BulletArmour
	{
		get
		{
			if ( bulletArmour.HasValue ) return bulletArmour.Value;
			float value = 15;
			if ( DeadlockVData.Find( "scripts/npc_units.vdata" )?.Get( "npc_super_neutral" )?.GetArray( "m_vecIntrinsicModifiers" ) is { } modifiers )
				foreach ( var stat in modifiers.SelectMany( mod => mod.GetArray( "m_vecScriptValues" ) ?? [] ) )
					if ( stat.GetStringProperty( "m_eModifierValue" ) == "MODIFIER_VALUE_BULLET_ARMOR_DAMAGE_RESIST" &&
						stat.GetFloatProperty( "m_value" ) is > 0 and <= 90 )
						value = stat.GetFloatProperty( "m_value" );
			bulletArmour = value;
			return value;
		}
	}

	// modifier_damage_resistance on the same entry: 35 points a second of engagement, plus 5 a
	// game minute, on the tick interval the modifier declares (0.05s). The target's resist
	// channel applies the sum, clamped where every other resist in the mount clamps.
	private const float MaxRampResist = 90f;
	private float rampPerSecond = 35, rampPerMinute = 5;
	private bool rampLoaded;
	[Sync( SyncFlags.FromHost )] public float RampResist { get; private set; }
	private float engagedSeconds;

	private void LoadRamp()
	{
		if ( rampLoaded ) return;
		rampLoaded = true;
		if ( DeadlockVData.Find( "scripts/npc_units.vdata" )?.Get( "npc_super_neutral" )?.GetArray( "m_vecIntrinsicModifiers" ) is not { } modifiers )
			return;
		foreach ( var modifier in modifiers )
		{
			if ( modifier.GetStringProperty( "_class" ) != "modifier_damage_resistance" ) continue;
			if ( modifier.GetFloatProperty( "m_flDamageResistancePerSecond", 0 ) is > 0 and <= 100 and var perSecond ) rampPerSecond = perSecond;
			if ( modifier.GetFloatProperty( "m_flDamageResistanceBonusPerGameMinute", 0 ) is > 0 and <= 100 and var perMinute ) rampPerMinute = perMinute;
		}
	}

	// super_neutral_shield: 10000 shield health, drawn at 2.5x. A broken shield stays down for
	// citadel_trooper_boss_shield_disable_duration (20s) before the ability's own 1s cooldown
	// lets the midboss raise it again.
	private const float ShieldHealth = 10000;
	private const float ShieldScale = 2.5f;
	private const float ShieldDisable = 20f;
	[Sync( SyncFlags.FromHost )] public bool Shielded { get; private set; }
	private float shieldLeft, shieldReadyAt;
	private GameObject shieldFx;

	/// <summary>What a hit keeps after the shield has taken its share.</summary>
	internal float Absorb( float amount )
	{
		if ( !Shielded || amount <= 0 ) return amount;
		float taken = MathF.Min( shieldLeft, amount );
		shieldLeft -= taken;
		if ( shieldLeft <= .01f ) LowerShield();
		return amount - taken;
	}

	private void RaiseShield()
	{
		if ( Shielded || Time.Now < shieldReadyAt ) return;
		Shielded = true;
		shieldLeft = ShieldHealth;
		ShowShield();
	}

	private void LowerShield()
	{
		Shielded = false;
		shieldLeft = 0;
		shieldReadyAt = Time.Now + ShieldDisable;
		if ( shieldFx.IsValid() ) shieldFx.Destroy();
		shieldFx = null;
	}

	private void ShowShield()
	{
		if ( Application.IsDedicatedServer || shieldFx.IsValid() ) return;
		var path = DeadlockVData.Find( "scripts/modifiers.vdata" )?.Get( "modifier_boss_invuln" )?.GetStringProperty( "m_ShieldParticle" );
		if ( string.IsNullOrEmpty( path ) || DeadlockParticleSystem.Load( path ) is not { Definition: not null } particle ) return;
		shieldFx = new GameObject( false, "Midboss shield" ) { NetworkMode = NetworkMode.Never, WorldPosition = WorldPosition };
		shieldFx.WorldScale = Vector3.One * ShieldScale;
		var fx = shieldFx.Components.Create<DeadlockParticleEffect>();
		fx.Particle = particle;
		shieldFx.Enabled = true;
	}

	// super_neutral_charge: 156 damage and a 0.5s stun after a 0.8s wind-up, on a 10s cooldown.
	// The pit body is static in the mount, so the tackle's 1000 u/s dash is played as the strike
	// landing on anything still inside its 2.5m tackle radius.
	private static float chargeDamage = 156, chargeStun = .5f, chargeCooldown = 10, chargeWindup = .8f, chargeRadius;
	private static bool chargeLoaded;
	private float nextCharge, chargeReleaseAt;
	private bool charging, fired;

	private static void LoadCharge()
	{
		if ( chargeLoaded ) return;
		chargeLoaded = true;
		var ability = DeadlockVData.Find( "scripts/abilities.vdata" )?.Get( "super_neutral_charge" );
		if ( ability is null ) return;
		float Read( string key, float fallback, float min, float max )
		{
			float value = DeadlockHeroData.AbilityProperty( ability, key, fallback );
			return float.IsFinite( value ) && value >= min && value <= max ? value : fallback;
		}
		chargeDamage = Read( "Damage", 156, 1, 5000 );
		chargeStun = Read( "StunDuration", .5f, 0, 10 );
		chargeCooldown = Read( "AbilityCooldown", 10, .1f, 120 );
		chargeWindup = Read( "PrepareTime", .8f, 0, 5 );
		chargeRadius = Read( "TackleRadius", 0, 0, 1000 );
	}

	// The pit opens with its rifle: m_flBulletDamage on the primary's m_flCycleTime. The tackle is
	// an ability on its own AbilityCooldown, so its clock starts with the first bullet (Track)
	// rather than at zero and landing 156 before a single shot has left the barrel.
	private void Engage()
	{
		if ( !engaged ) { nextScan = 0; lastContact = Time.Now; }
		engaged = true;
		RaiseShield();
	}

	// The pit is not an objective: its death is its own report, and the target's objective road skips the body
	// this returns true for. False leaves the kill to DeadlockPracticeTarget.
	internal bool Hit( GameObject attacker )
	{
		if ( !round.IsValid() || !round.RoundLive || Waiting ) return false;
		if ( Target.DamageTaken < Target.TotalHealth )
		{
			Engage();
			return false;
		}
		Focus = null;
		Waiting = true;
		engaged = false;
		SpawnAt = round.RoundSeconds + (int)Math.Ceiling( Math.Max( Minimum, Interval + Change * kills ) );
		kills++;
		release = Time.Now + Math.Max( .05f, DeathDelay );
		DeadlockHero.ReportKill( GameObject, attacker );
		Burst( Dying );
		return true;
	}

	private void Burst( string path )
	{
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( path ) ||
			DeadlockParticleSystem.Load( path ) is not { Definition: not null } particle ) return;
		Deadlock.Animation.DeadlockAnimationEffect.Play( particle, new Transform( Eye ), null );
	}

	// The ramp the modifier declares, and the charge on its own clock. Both ride the engaged
	// window: leaving the pit's sight resets the ramp with the rest of the fight.
	private void TickEngagement()
	{
		engagedSeconds += Time.Delta;
		float minutes = round.IsValid() ? round.RoundSeconds / 60f : 0;
		float resist = engagedSeconds * rampPerSecond + minutes * rampPerMinute;
		RampResist = Math.Clamp( resist, 0, MaxRampResist );
		if ( Target.IsValid() ) Target.MidbossResist = RampResist;
		if ( shieldFx.IsValid() ) shieldFx.WorldPosition = Eye;
		if ( Focus.IsValid() && fired && !charging && Time.Now >= nextCharge && chargeWindup > 0 )
		{
			charging = true;
			chargeReleaseAt = Time.Now + chargeWindup;
		}
		if ( !charging || Time.Now < chargeReleaseAt ) return;
		charging = false;
		nextCharge = Time.Now + MathF.Max( 1, chargeCooldown );
		if ( !Focus.IsValid() || !round.IsValid() || !round.RoundLive || !Target.InsideShield( Focus ) ) return;
		float radius = MathF.Max( chargeRadius, 64 );
		if ( Focus.WorldPosition.Distance( WorldPosition ) > radius ) return;
		if ( Focus.GetComponentInParent<Component.IDamageable>() is { } receiver )
			receiver.OnDamage( new DamageInfo { Attacker = GameObject, Position = Aim( Focus ), Damage = chargeDamage } );
		if ( chargeStun > 0 )
			DeadlockStatus.Apply( Focus, new DeadlockStatusSpec
			{ Attacker = GameObject, Name = "super_neutral_charge", Duration = chargeStun, Stunned = true } );
	}

	private bool Visible( GameObject pawn, Vector3 aim )
	{
		if ( !Target.InsideShield( pawn ) || Eye.DistanceSquared( aim ) > Range * Range || DeadlockHero.HiddenFrom( pawn, GameObject ) ) return false;
		var hit = Scene.Trace.Ray( Eye, aim ).IgnoreGameObjectHierarchy( GameObject )
			.IgnoreGameObjectHierarchy( pawn ).WithoutTags( "trigger", "npcclip", "playerclip" ).Run();
		return !hit.Hit && !hit.StartedSolid;
	}

	// The sight the shipped boss wakes on: anything eligible it can see inside the pit volume.
	private bool Spotted()
	{
		foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
			if ( DeadlockSouls.Eligible( pc ) && Visible( pc.GameObject, Aim( pc.GameObject ) ) ) return true;
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
			if ( DeadlockSouls.Eligible( hero ) && Visible( hero.GameObject, Aim( hero.GameObject ) ) ) return true;
		return false;
	}

	internal static Vector3 Aim( GameObject pawn ) => pawn.GetComponent<PlayerController>() is { } pc
		? pc.EyePosition : pawn.WorldPosition + Vector3.Up * (pawn.GetComponent<DeadlockHero>()?.CameraHeight ?? 60);

	private void Track()
	{
		if ( Time.Now < nextScan ) return;
		nextScan = Time.Now + .1f;
		Component.IDamageable victim = null;
		GameObject nearest = null;
		float distance = float.MaxValue;
		void Consider( Component c )
		{
			if ( !DeadlockSouls.Eligible( c ) ) return;
			var pawn = c.GameObject;
			float d = pawn == Focus ? 0 : Eye.DistanceSquared( pawn.WorldPosition );
			if ( d >= distance || pawn.GetComponent<Component.IDamageable>() is not { } receiver || !Visible( pawn, Aim( pawn ) ) ) return;
			nearest = pawn;
			distance = d;
			victim = receiver;
		}
		foreach ( var pc in Scene.GetAllComponents<PlayerController>() ) Consider( pc );
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() ) Consider( hero );
		if ( nearest != Focus )
		{
			Focus = nearest;
			fireAt = Time.Now + .85f;
		}
		if ( !nearest.IsValid() )
		{
			if ( Time.Now - lastContact >= 8 )
			{
				Target.ResetMidboss( Target.Capacity );
				engaged = false;
				ResetEngagement();
			}
			return;
		}
		lastContact = Time.Now;
		if ( Time.Now < fireAt ) return;
		fireAt = Time.Now + Math.Max( .1f, Period );
		// The tackle's cooldown starts with this first bullet, so the rifle's shot is always the first one
		// that lands and the pit never opens on the charge.
		if ( !fired ) { fired = true; nextCharge = Time.Now + MathF.Max( 1, chargeCooldown ); }
		victim.OnDamage( new DamageInfo { Attacker = GameObject, Position = Aim( nearest ), Damage = Damage } );
	}

	protected override void OnUpdate()
	{
		if ( Scene.IsEditor || !Target.IsValid() ) return;
		if ( Networking.IsHost && round.IsValid() )
		{
			if ( !round.RoundLive )
			{
				if ( engaged || release > 0 || drops.Count > 0 || explosion.IsValid() || AmberStacks + SapphireStacks > 0 ) Clear();
				return;
			}
			if ( AmberStacks > 0 && round.RoundSeconds >= amberUntil ) AmberStacks = 0;
			if ( SapphireStacks > 0 && round.RoundSeconds >= sapphireUntil ) SapphireStacks = 0;
			if ( release > 0 && Time.Now >= release )
			{
				release = 0;
				explosion = Effect( Explosion, Eye );
				clearBurst = Time.Now + 3;
				DropRewards();
			}
			if ( explosion.IsValid() && Time.Now >= clearBurst ) explosion.Destroy();
			if ( Waiting && round.RoundSeconds >= SpawnAt )
			{
				ClearDrops();
				Target.ResetMidboss( BaseHealth + Growth * (round.RoundSeconds / 60) );
				Waiting = false;
			}
			if ( !Waiting && engaged )
			{
				Target.RegenerateMidboss( Regen * Time.Delta );
				TickEngagement();
				Track();
			}
			else if ( !Waiting && Time.Now >= nextWake )
			{
				nextWake = Time.Now + .25f;
				if ( Spotted() ) Engage();
			}
		}
		if ( Application.IsDedicatedServer ) return;
		if ( shown != Focus || (!Focus.IsValid() && beam.IsValid()) )
		{
			ClearBeam();
			if ( Focus.IsValid() )
			{
				shown = Focus;
				end = new GameObject( true, "Midboss aim" ) { NetworkMode = NetworkMode.Never, WorldPosition = Aim( Focus ) };
				beam = Effect( Beam, Eye, end );
				DeadlockMapAudio.PlayAt( Telegraph, GameObject, Eye );
			}
		}
		if ( end.IsValid() && Focus.IsValid() ) end.WorldPosition = Aim( Focus );
	}

	internal GameObject Effect( string path, Vector3 at, GameObject aim = null )
	{
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( path ) ||
			DeadlockParticleSystem.Load( path ) is not { Definition: not null } particle ) return null;
		var go = new GameObject( false, "Pit effect" ) { NetworkMode = NetworkMode.Never, WorldPosition = at };
		var fx = go.Components.Create<DeadlockParticleEffect>();
		fx.Particle = particle;
		if ( aim.IsValid() ) fx.ControlPoints = [go, aim];
		go.Enabled = true;
		return go;
	}

	private bool FindLanding( float yaw, float sector, out Vector3 location, out Vector3 origin )
	{
		origin = location = default;
		var start = WorldPosition + Vector3.Up * 100;
		// Keep the original spoke first. Try nearer ground and both sides of a ledge.
		foreach ( var offset in new[] { 0f, .25f, -.25f } )
		{
			var dir = Rotation.FromYaw( yaw + offset * sector ) * Vector3.Forward;
			var wall = Scene.Trace.Ray( start, start + dir * Spread ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
			if ( wall.StartedSolid ) return false;
			var distance = Math.Max( 0, Spread * wall.Fraction - Clearance );
			for ( int step = 0; step < 4; step++ )
			{
				var point = start + dir * (distance * (1 - step * .25f));
				var ground = Scene.Trace.Ray( point, point + Vector3.Down * 420 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
				if ( !ground.Hit || ground.StartedSolid || ground.Normal.z < .65f ) continue;
				var candidate = ground.EndPosition + Vector3.Up * 44;
				if ( drops.Any( other => other.IsValid() && other.Landing.DistanceSquared( candidate ) < 64 * 64 ) ) continue;
				var ceiling = Scene.Trace.Sphere( DeadlockMidbossDrop.Radius, candidate, candidate + Vector3.Up * DropHeight )
					.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
				if ( ceiling.StartedSolid || ceiling.EndPosition.z <= candidate.z ) continue;
				location = candidate;
				origin = ceiling.EndPosition;
				return true;
			}
		}
		return false;
	}

	private void DropRewards()
	{
		var count = Math.Clamp( Count, 0, 8 );
		// The boss's bounty is the convar total, split across the drops it leaves; each share grows a
		// percent a minute off the round clock.
		float growth = 1 + Math.Clamp( RewardGrowth, 0, 100 ) * (round.RoundSeconds / 60) * .01f;
		int souls = count > 0 ? (int)Math.Clamp( MathF.Round( Value / count * growth ), 1f, 10000f ) : 0;
		for ( int i = 0; i < count; i++ )
		{
			if ( !FindLanding( i * 360f / count, 360f / count, out var location, out var origin ) ) continue;
			var go = new GameObject( false, "Pit reward" ) { NetworkMode = NetworkMode.Object, WorldPosition = origin };
			go.Network.SetOwnerTransfer( OwnerTransfer.Fixed );
			var drop = go.Components.Create<DeadlockMidbossDrop>();
			drop.Boss = this;
			drop.Landing = location;
			drop.Start = origin;
			drop.Souls = souls;
			if ( Networking.IsActive && !go.NetworkSpawn( true, null ) ) { go.Destroy(); continue; }
			drops.Add( drop );
			go.Enabled = true;
		}
	}

	internal bool Claim( DeadlockMidbossDrop drop, GameObject pawn )
	{
		if ( !Networking.IsHost || !round.IsValid() || !round.RoundLive || !drops.Contains( drop ) ||
			DeadlockLaneRoutes.TeamFor( pawn ) is not (2 or 3) ||
			!DeadlockSouls.Emit( GameObject, pawn, drop.Souls, drop.WorldPosition, unsecured: false ) ) return false;
		drops.Remove( drop );
		int team = DeadlockLaneRoutes.TeamFor( pawn );
		int stacks = Math.Min( 3, Stacks( team ) + 1 );
		int until = round.RoundSeconds + (int)Math.Ceiling( BuffDuration );
		if ( team == 2 ) { AmberStacks = stacks; amberUntil = until; }
		if ( team == 3 ) { SapphireStacks = stacks; sapphireUntil = until; }
		DeadlockMapAudio.PlayAt( Pickup, drop.WorldPosition );
		if ( pawn.GetComponentInParent<DeadlockHero>() is { } hero )
			DeadlockVoice.CollectedRejuv( hero );
		return true;
	}

	private void ClearBeam()
	{
		if ( beam.IsValid() ) beam.Destroy();
		if ( end.IsValid() ) end.Destroy();
		shown = beam = end = null;
	}

	private void ClearDrops()
	{
		foreach ( var drop in drops ) if ( drop.IsValid() ) drop.GameObject.Destroy();
		drops.Clear();
	}

	private void Clear()
	{
		ClearBeam();
		if ( explosion.IsValid() ) explosion.Destroy();
		if ( !Networking.IsHost ) return;
		Focus = null;
		release = 0;
		nextWake = 0;
		AmberStacks = SapphireStacks = amberUntil = sapphireUntil = 0;
		engaged = false;
		ResetEngagement();
		ClearDrops();
	}

	protected override void OnDisabled() => Clear();
}

[Hide]
public sealed partial class DeadlockMidbossDrop : Component, Component.IDamageable
{
	internal const float Radius = 24;
	[Property] public DeadlockMidboss Boss { get; set; }
	[Property] public Vector3 Start { get; set; }
	[Property] public Vector3 Landing { get; set; }
	[Property] public int Souls { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Landed { get; private set; }
	private GameObject effect;
	private bool ready, claimed, attempted;
	private float elapsed;

	protected override void OnUpdate()
	{
		if ( !Boss.IsValid() ) return;
		if ( Networking.IsHost && !Landed )
		{
			elapsed += Time.Delta;
			float t = Math.Clamp( elapsed / Math.Max( .1f, Boss.DropTime ), 0, 1 );
			WorldPosition = Vector3.Lerp( Start, Landing, t );
			if ( t >= 1 )
			{
				Landed = true;
				var hull = Components.Create<SphereCollider>();
				hull.Static = true;
				hull.Radius = Radius;
			}
		}
		if ( Application.IsDedicatedServer ) return;
		if ( ready != Landed || !attempted )
		{
			attempted = true;
			if ( effect.IsValid() ) effect.Destroy();
			ready = Landed;
			effect = Boss.Effect( ready ? Boss.Ready : Boss.Falling, WorldPosition );
		}
		if ( effect.IsValid() ) effect.WorldPosition = WorldPosition;
	}

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || !Active || !Landed || claimed || !Boss.IsValid() || !hit.Tags.Has( "melee" ) ||
			!float.IsFinite( hit.Damage ) || hit.Damage <= 0 || !hit.Attacker.IsValid() || hit.Attacker.Scene != Scene ) return;
		var actor = (Component)hit.Attacker.GetComponentInParent<PlayerController>() ?? hit.Attacker.GetComponentInParent<DeadlockHero>();
		if ( !actor.IsValid() || !DeadlockSouls.Eligible( actor ) ) return;
		var eye = DeadlockMidboss.Aim( actor.GameObject );
		if ( !(eye.DistanceSquared( WorldPosition ) <= 125 * 125) ) return;
		var ray = Scene.Trace.Ray( eye, WorldPosition ).IgnoreGameObjectHierarchy( GameObject )
			.IgnoreGameObjectHierarchy( actor.GameObject ).WithoutTags( "trigger" ).Run();
		if ( ray.Hit || ray.StartedSolid || !Boss.Claim( this, actor.GameObject ) ) return;
		claimed = true;
		GameObject.Destroy();
	}

	protected override void OnDisabled()
	{
		attempted = false;
		if ( effect.IsValid() ) effect.Destroy();
	}
}
