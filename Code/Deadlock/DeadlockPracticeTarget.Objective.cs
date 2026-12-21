using System;
using Sandbox.Npcs;

namespace Deadlock;

/// <summary>
/// The unit data's own stage behaviour for the objectives: intrinsic bullet armour, the melee
/// swing, the walker's rocket barrage and AoE wave, its friendly aura and the watcher's death fade.
/// The attack machine in the main file keeps the beam, the stomp and the laser; everything here runs
/// on its own clocks off the same scan. A shrine's health is one pool, the map's building_health.
/// </summary>
public sealed partial class DeadlockPracticeTarget
{
	private sealed class StageSpec
	{
		public float IntrinsicResist;
		public float PlayerResist, TrooperResist;
		public float MeleeAttempt, MeleeHit, MeleeTime, MeleeDuration, MeleeDamage, MeleeHealthPct;
		public string MeleeSwing, MeleeImpact;
		public float BarrageRange, BarrageCooldown, BarrageInterval, BarrageCount, BarrageDamage, BarrageRadius;
		public float FireDps, FireTime, FireRadius, FireTrooperFactor;
		public float WaveDamage, WaveHealthPct, WaveDelay, WaveRange, WaveRadiusStart, WaveRadiusEnd, WaveSpeed, WaveCooldown, WaveSlow;
		public float AuraRadius, AuraResist;
		public float FadeStart, FadeEnd;
		public string ShieldParticle;
		public float ShieldRadius;
		public float ShieldRange;
		// npc_boss_tier3's first-pool death: the four stages the graph runs before phase two's pool opens.
		public float DyingBegin, DyingDrop, DyingWait, DyingTransformUp;
		// The radius the patron's exposed core is drawn at (m_flCoreRadius, 130 on npc_boss_tier3).
		public float CoreRadius;
		public string DyingBeginParticle, EffigyExplosionParticle, EffigyExplosionSound;
	}

	private static readonly Dictionary<string, StageSpec> stageSpecs = [];
	private StageSpec stage;
	private bool stageLoaded;
	private float meleeReadyAt, meleeHitAt, meleeEndAt, barrageReadyAt, waveReadyAt, waveCastAt, waveRadius, auraAt;
	private Component meleeVictim, waveFocus;
	private readonly List<(float At, Vector3 At3, float Radius, float Damage, float TrooperFactor)> barrage = [];
	private readonly HashSet<Component> waveHit = [];

	/// <summary>The target's own class in the unit data, or null for the classes without one.</summary>
	private string StageKey => GetComponent<DeadlockEntity>()?.Classname switch
	{
		"info_super_trooper_spawn" => "npc_boss_tier1",
		"npc_boss_tier2" => "npc_boss_tier2",
		"npc_barrack_boss" => "npc_barrack_boss",
		"destroyable_building" => "destroyable_building",
		"npc_boss_tier3" => "npc_boss_tier3",
		_ => null
	};

	private void LoadStage()
	{
		if ( stageLoaded ) return;
		if ( StageKey is not { } key ) return;
		// The loader can assign a structure's team after the first tick that asks for its stage; latching
		// before the team is known would leave the unit with no stage for the rest of the round.
		if ( DefendingTeam is not (2 or 3) ) return;
		stageLoaded = true;
		var cacheKey = $"{key}:{DefendingTeam}";
		if ( stageSpecs.TryGetValue( cacheKey, out var cached ) ) { stage = cached; return; }
		var unit = DeadlockVData.Find( "scripts/npc_units.vdata" )?.Get( key );
		var abilities = DeadlockVData.Find( "scripts/abilities.vdata" );
		var spec = new StageSpec();
		foreach ( var modifier in unit?.GetArray( "m_vecIntrinsicModifiers" ) ?? [] )
			foreach ( var stat in modifier.GetArray( "m_vecScriptValues" ) ?? [] )
				if ( stat.GetStringProperty( "m_eModifierValue" ) == "MODIFIER_VALUE_BULLET_ARMOR_DAMAGE_RESIST" &&
					stat.GetFloatProperty( "m_value", 0 ) is > 0 and <= 90 ) spec.IntrinsicResist = stat.GetFloatProperty( "m_value", 0 );

		float Float( string field, float fallback, float min, float max )
		{
			float value = unit?.GetFloatProperty( field, fallback ) ?? fallback;
			return float.IsFinite( value ) && value >= min && value <= max ? value : fallback;
		}

		// The structure's incoming resistance by attacker class: a stat block, so it holds outside a round.
		spec.PlayerResist = Float( "m_flPlayerDamageResistPct", 0, -100, 100 );
		spec.TrooperResist = Float( "m_flTrooperDamageResistPct", 0, -100, 100 );

		// Melee: the attempt range is where the swing starts, the hit range is where it lands.
		spec.MeleeAttempt = Float( "m_flMeleeAttemptRange", 0, 1, 3000 );
		spec.MeleeHit = Float( "m_flMeleeHitRange", Float( "m_flMeleeAttackRadius", spec.MeleeAttempt, 1, 3000 ), 1, 3000 );
		spec.MeleeTime = Float( "m_flMinMeleeAttackTime", Float( "m_flMeleeHitTime", 0, 0, 10 ), 0, 10 );
		spec.MeleeDuration = Float( "m_flMeleeDuration", 0, 0, 10 );
		spec.MeleeDamage = Float( "m_flMeleeDamage", 0, 0, 5000 );
		spec.MeleeHealthPct = Float( "m_flMeleeDamageHealthPct", 0, 0, 100 );
		spec.MeleeSwing = unit?.GetStringProperty( "m_MeleeSwingParticle" );
		spec.MeleeImpact = unit?.GetStringProperty( "m_MeleeActivateParticle" );

		if ( key == "npc_boss_tier2" )
		{
			spec.AuraRadius = Float2( unit, "m_FriendlyAuraModifier", "m_flAuraRadius", 0, 5000 );
			foreach ( var aura in unit?.GetSubCollection( "m_FriendlyAuraModifier" )?.GetSubCollection( "m_modifierProvidedByAura" )
				?.GetArray( "m_vecScriptValues" ) ?? [] )
				if ( aura.GetStringProperty( "m_eModifierValue" ) == "MODIFIER_VALUE_BULLET_ARMOR_DAMAGE_RESIST" &&
					aura.GetFloatProperty( "m_value", 0 ) is > 0 and <= 100 ) spec.AuraResist = aura.GetFloatProperty( "m_value", 0 );
			if ( abilities?.Get( "citadel_ability_tier2boss_rocket_barrage" ) is { } barrageAbility )
			{
				spec.BarrageCooldown = DeadlockHeroData.AbilityProperty( barrageAbility, "AbilityCooldown", 10 );
				spec.BarrageRange = DeadlockHeroData.AbilityProperty( barrageAbility, "AbilityCastRange", 1400 );
				spec.BarrageInterval = DeadlockHeroData.AbilityProperty( barrageAbility, "VolleyInterval", .5f );
				spec.BarrageCount = DeadlockHeroData.AbilityProperty( barrageAbility, "GrenadesInVolley", 6 );
				spec.BarrageDamage = DeadlockHeroData.AbilityProperty( barrageAbility, "Damage", 200 );
				spec.BarrageRadius = DeadlockHeroData.AbilityProperty( barrageAbility, "Radius", 0 );
				spec.FireDps = DeadlockHeroData.AbilityProperty( barrageAbility, "FireDPS", 0 );
				spec.FireTime = DeadlockHeroData.AbilityProperty( barrageAbility, "FireDuration", 0 );
				spec.FireRadius = DeadlockHeroData.AbilityProperty( barrageAbility, "FireRadius", 0 );
				spec.FireTrooperFactor = DeadlockHeroData.AbilityProperty( barrageAbility, "FireDPSTrooperFactor", 1 );
			}
			if ( abilities?.Get( "citadel_ability_tier2boss_aoe_wave" ) is { } wave )
			{
				spec.WaveDamage = DeadlockHeroData.AbilityProperty( wave, "Damage", 0 );
				spec.WaveHealthPct = DeadlockHeroData.AbilityProperty( wave, "DamageHealthPercent", 0 );
				spec.WaveDelay = DeadlockHeroData.AbilityProperty( wave, "AbilityCastDelay", 0 );
				spec.WaveRange = DeadlockHeroData.AbilityProperty( wave, "AbilityCastRange", 0 );
				spec.WaveRadiusStart = DeadlockHeroData.AbilityProperty( wave, "WaveStartRadius", 0 );
				spec.WaveRadiusEnd = DeadlockHeroData.AbilityProperty( wave, "WaveFinalRadius", 0 );
				spec.WaveSpeed = DeadlockHeroData.AbilityProperty( wave, "WaveSpeed", 0 );
				spec.WaveCooldown = DeadlockHeroData.AbilityProperty( wave, "AbilityCooldown", 3 );
				spec.WaveSlow = DeadlockHeroData.AbilityProperty( wave, "SlowPercent", 0 );
			}
		}
		if ( key is "npc_boss_tier1" or "npc_barrack_boss" || key == "npc_boss_tier2" )
		{
			// modifier_boss_invuln: the shield the objective raises while a hit is refused. The
			// guardian names it through m_TrooperBossInvulnModifier and sizes it by m_flInvulRange;
			// the walker carries m_InvulModifier with its own 300-unit shield radius.
			var invuln = unit?.GetSubCollection( "m_TrooperBossInvulnModifier" ) ?? unit?.GetSubCollection( "m_InvulModifier" );
			spec.ShieldParticle = invuln?.GetStringProperty( "m_ShieldParticle" );
			spec.ShieldRadius = unit?.GetSubCollection( "m_InvulModifier" )?.GetFloatProperty( "m_flShieldRadius", 0 ) ?? 0;
			if ( spec.ShieldRadius <= 0 ) spec.ShieldRadius = Float( "m_flInvulRange", 0, 0, 5000 );
			if ( string.IsNullOrEmpty( spec.ShieldParticle ) )
				spec.ShieldParticle = DeadlockVData.Find( "scripts/modifiers.vdata" )?.Get( "modifier_boss_invuln" )
					?.GetStringProperty( "m_ShieldParticle" );
			// The range the invulnerability covers: m_flInvulRange on the guardian, the walker's
			// own m_flInvulModifierRange.
			spec.ShieldRange = unit?.GetFloatProperty( "m_flInvulModifierRange", 0 ) ?? 0;
			if ( spec.ShieldRange <= 0 ) spec.ShieldRange = Float( "m_flInvulRange", 0, 0, 5000 );
		}
		if ( key == "npc_barrack_boss" )
		{
			spec.FadeStart = Float( "m_flDeathFadeTimeStart", 0, 0, 60 );
			spec.FadeEnd = Float( "m_flDeathFadeTimeEnd", 0, 0, 60 );
		}
		if ( key == "npc_boss_tier3" )
		{
			// The stats spell Sapphire "Sapph" (m_SapphEffigyModel, m_SapphBeginDyingParticle).
			bool sapphire = DefendingTeam == 3;
			spec.DyingBegin = Float( "m_flPhase1DyingBegin", 0, 0, 60 );
			spec.DyingDrop = Float( "m_flPhase1DyingDrop", 0, 0, 60 );
			spec.DyingWait = Float( "m_flPhase1DyingWait", 0, 0, 60 );
			spec.DyingTransformUp = Float( "m_flPhase1DyingTransformUp", 0, 0, 60 );
			spec.CoreRadius = Float( "m_flCoreRadius", 0, 1, 1000 );
			spec.DyingBeginParticle = unit?.GetStringProperty( sapphire ? "m_SapphBeginDyingParticle" : "m_AmberBeginDyingParticle" );
			spec.EffigyExplosionParticle = unit?.GetStringProperty( sapphire ? "m_SapphEffigyExplosionParticle" : "m_AmberEffigyExplosionParticle" );
			spec.EffigyExplosionSound = unit?.GetStringProperty( sapphire ? "m_EffigySapphireExplodeSound" : "m_EffigyAmberExplodeSound" );
		}
		stageSpecs[cacheKey] = spec;
		stage = spec;
	}

	private static float Float2( KVObject unit, string block, string field, float min, float max )
	{
		float value = unit?.GetSubCollection( block )?.GetFloatProperty( field, 0 ) ?? 0;
		return float.IsFinite( value ) && value > min && value <= max ? value : 0;
	}

	// The first pool's death is the sequence the unit's m_flPhase1Dying* fields time: begin, drop,
	// wait, then the effigy transforms up as the weakened patron. Phase two only takes hits when the
	// last stage ends. PhaseTwoBegins is the end instant, so every machine derives the same stages.
	[Sync( SyncFlags.FromHost )] public float PhaseTwoBegins { get; private set; }

	/// <summary>How long the first pool spends dying before phase two's pool opens (0 when the entry lacks the stages).</summary>
	private float DyingSeconds => stage is null ? 0 :
		stage.DyingBegin + stage.DyingDrop + stage.DyingWait + stage.DyingTransformUp;

	private int transitionStage;
	private Vector3 effigyHome;
	private bool effigyHomeTaken;

	private void TickTransition()
	{
		if ( PhaseTwoHealth <= 0 || !PhaseTwoReached )
		{
			transitionStage = 0;
			if ( effigyHomeTaken && ObjectiveAmbient.IsValid() ) ObjectiveAmbient.LocalPosition = effigyHome;
			return;
		}
		LoadStage();
		if ( stage is not { } spec || PhaseTwoBegins <= 0 ) return;
		// An entry without the stages keeps the old one-shot: the phase change plays as it did.
		if ( DyingSeconds <= 0 )
		{
			if ( transitionStage == 0 ) { transitionStage = 3; ShowTransition(); }
			return;
		}
		float elapsed = Time.Now - (PhaseTwoBegins - DyingSeconds);
		if ( transitionStage == 0 && elapsed >= 0 )
		{
			transitionStage = 1;
			ShowOneShot( spec.DyingBeginParticle );
		}
		// The effigy stands in the pit through phase one; the collapse takes it down and the
		// transform-up raises it again before it bursts into the orb.
		float riseAt = spec.DyingBegin + spec.DyingDrop + spec.DyingWait;
		if ( transitionStage == 1 && elapsed >= riseAt )
		{
			transitionStage = 2;
			if ( !string.IsNullOrEmpty( TransitionSound ) ) DeadlockMapAudio.PlayEvent( TransitionSound, BodyCenter );
			ShowOneShot( TransitionEffect );
			if ( !effigyHomeTaken && ObjectiveAmbient.IsValid() )
			{
				effigyHome = ObjectiveAmbient.LocalPosition;
				effigyHomeTaken = true;
			}
		}
		if ( transitionStage != 2 ) return;
		if ( effigyHomeTaken && ObjectiveAmbient.IsValid() )
		{
			float rise = Math.Clamp( (elapsed - riseAt) / MathF.Max( .01f, spec.DyingTransformUp ), 0, 1 );
			float height = ObjectiveAmbient.GetComponent<ModelRenderer>( true ) is { Model: { } model } ? model.Bounds.Size.z : 0;
			ObjectiveAmbient.LocalPosition = effigyHome - Vector3.Up * height * (1 - rise);
			ObjectiveAmbient.Enabled = true;
		}
		if ( elapsed < DyingSeconds ) return;
		transitionStage = 3;
		ShowOneShot( spec.EffigyExplosionParticle );
		if ( !string.IsNullOrEmpty( spec.EffigyExplosionSound ) ) DeadlockMapAudio.PlayEvent( spec.EffigyExplosionSound, BodyCenter );
		if ( ObjectiveAmbient.IsValid() )
		{
			ObjectiveAmbient.LocalPosition = effigyHome;
			ObjectiveAmbient.Enabled = false;
		}
		// The pool did not move when the beat ended, so the display pass that builds the orb needs a
		// reason to run: the next frame must draw the weakened patron, not the empty first pool.
		displayed = -1;
	}

	/// <summary>Damage the target's intrinsic bullet armour takes off a bullet hit (0 for tech).</summary>
	private float IntrinsicResist( bool tech )
	{
		LoadStage();
		return tech ? 0 : stage?.IntrinsicResist ?? 0;
	}

	private void TickStage()
	{
		LoadStage();
		if ( stage is null ) return;
		float now = Time.Now;
		TickShield( now );
		TickMelee( now );
		TickBarrage( now );
		TickWave( now );
		TickAura( now );
	}

	// The boss invuln shield, drawn at the radius the unit entry gives it for as long as a refused
	// hit keeps it up. The round's own stage gate is what refuses the hit; this only shows it.
	[Sync( SyncFlags.FromHost )] public float ShieldUntil { get; private set; }
	private GameObject shieldFx;

	internal void RaiseShield( GameObject attacker )
	{
		if ( stage is { ShieldRange: > 0 } && attacker.IsValid() &&
			WorldPosition.DistanceSquared( attacker.WorldPosition ) > stage.ShieldRange * stage.ShieldRange ) return;
		ShieldUntil = Time.Now + 1.5f;
	}

	private void TickShield( float now )
	{
		if ( stage.ShieldParticle is not { Length: > 0 } path )
		{
			if ( shieldFx.IsValid() ) shieldFx.Destroy();
			shieldFx = null;
			return;
		}
		if ( now >= ShieldUntil )
		{
			if ( shieldFx.IsValid() ) shieldFx.Destroy();
			shieldFx = null;
			return;
		}
		if ( shieldFx.IsValid() || Application.IsDedicatedServer ) return;
		if ( DeadlockParticleSystem.Load( path ) is not { Definition: not null } particle ) return;
		// The walker's particle is authored for its own 300-unit shield; anything else draws at its
		// authored size rather than at a scale nothing in the data gives.
		var model = Body.IsValid() ? Body.Model : null;
		var at = model is null ? WorldPosition : Body.WorldTransform.PointToWorld( model.Bounds.Center );
		shieldFx = new GameObject( true, "Boss invuln shield" ) { NetworkMode = NetworkMode.Never, WorldPosition = at };
		shieldFx.WorldScale = Vector3.One * MathF.Max( .1f, stage.ShieldRadius / 300f );
		shieldFx.Components.Create<DeadlockParticleEffect>().Particle = particle;
	}

	private void TickMelee( float now )
	{
		if ( stage.MeleeAttempt <= 0 ) return;
		if ( meleeHitAt > 0 )
		{
			if ( now < meleeHitAt ) return;
			meleeHitAt = 0;
			meleeEndAt = now + MathF.Max( 0, stage.MeleeDuration );
			var victim = meleeVictim;
			meleeVictim = null;
			if ( !victim.IsValid() || !victim.Active || !DeadlockSouls.Eligible( victim ) ) return;
			int team = DeadlockLaneRoutes.TeamFor( victim.GameObject );
			if ( team is not (2 or 3) || team == DefendingTeam ) return;
			if ( victim.WorldPosition.Distance( WorldPosition ) > stage.MeleeHit ) return;
			ShowMelee( stage.MeleeImpact, victim.WorldPosition );
			float damage = stage.MeleeDamage;
			if ( stage.MeleeHealthPct > 0 ) damage += MaxHealthOf( victim.GameObject ) * stage.MeleeHealthPct * .01f;
			if ( damage <= 0 ) return;
			if ( victim.GameObject.GetComponentInParent<IDamageable>() is { } receiver )
				receiver.OnDamage( new DamageInfo { Attacker = GameObject, Position = victim.WorldPosition, Damage = damage } );
			return;
		}
		if ( now < meleeReadyAt || now < meleeEndAt ) return;
		var target = NearestPawn( stage.MeleeAttempt );
		if ( target is null ) return;
		meleeVictim = target;
		meleeHitAt = now + MathF.Max( .05f, stage.MeleeTime );
		meleeReadyAt = meleeHitAt + MathF.Max( .5f, stage.MeleeDuration );
		ShowMelee( stage.MeleeSwing, target.WorldPosition );
	}

	// citadel_ability_tier2boss_rocket_barrage: six grenades half a second apart, each 200 in its
	// radius, then the ground fire (25 DPS for 5s, a third of it against troopers).
	private void TickBarrage( float now )
	{
		if ( stage.BarrageCooldown <= 0 || stage.BarrageCount <= 0 ) return;
		for ( int i = barrage.Count - 1; i >= 0; i-- )
		{
			var grenade = barrage[i];
			if ( now < grenade.At ) continue;
			barrage.RemoveAt( i );
			HitArea( grenade.At3, grenade.Radius, grenade.Damage, 0, grenade.TrooperFactor );
		}
		if ( now < barrageReadyAt ) return;
		var focus = NearestPawn( stage.BarrageRange );
		if ( focus is null ) return;
		barrageReadyAt = now + MathF.Max( 1, stage.BarrageCooldown );
		var aim = focus.WorldPosition;
		int count = Math.Clamp( (int)stage.BarrageCount, 1, 12 );
		for ( int i = 0; i < count; i++ )
			barrage.Add( (now + .4f + i * MathF.Max( .1f, stage.BarrageInterval ), aim, MathF.Max( 32, stage.BarrageRadius ),
				stage.BarrageDamage, 1) );
		if ( stage.FireDps > 0 && stage.FireTime > 0 )
			barrage.Add( (now + .4f + count * MathF.Max( .1f, stage.BarrageInterval ) + stage.FireTime * .5f, aim,
				MathF.Max( 32, stage.FireRadius ), stage.FireDps * stage.FireTime, stage.FireTrooperFactor) );
	}

	// The AoE wave unlocks below m_flAoeWaveHealthThreshold and grows from its start radius to
	// its final one at the ability's wave speed, hitting each pawn once as the ring reaches it.
	private void TickWave( float now )
	{
		if ( stage.WaveRadiusEnd <= 0 ) return;
		if ( waveCastAt > 0 )
		{
			if ( now < waveCastAt ) return;
			waveCastAt = 0;
			waveRadius = MathF.Max( 32, stage.WaveRadiusStart );
			return;
		}
		if ( waveRadius > 0 )
		{
			waveRadius += MathF.Max( 1, stage.WaveSpeed ) * Time.Delta;
			HitWave();
			if ( waveRadius >= stage.WaveRadiusEnd )
			{
				waveRadius = 0;
				waveHit.Clear();
				waveFocus = null;
			}
			return;
		}
		if ( now < waveReadyAt ) return;
		// m_flAoeWaveHealthThreshold: the walker's wave answers a fight it is losing.
		float threshold = DeadlockVData.Find( "scripts/npc_units.vdata" )?.Get( "npc_boss_tier2" )
			?.GetFloatProperty( "m_flAoeWaveHealthThreshold", 0 ) ?? 0;
		if ( threshold <= 0 || TotalHealth <= 0 || DamageTaken < TotalHealth * threshold ) return;
		var focus = NearestPawn( stage.WaveRange );
		if ( focus is null ) return;
		waveFocus = focus;
		waveCastAt = now + MathF.Max( 0, stage.WaveDelay );
		waveReadyAt = waveCastAt + MathF.Max( 1, stage.WaveCooldown );
	}

	private void HitWave()
	{
		void Consider( Component pawn )
		{
			if ( pawn is null || !pawn.Active || waveHit.Contains( pawn ) || !DeadlockSouls.Eligible( pawn ) ) return;
			int team = DeadlockLaneRoutes.TeamFor( pawn.GameObject );
			if ( team is not (2 or 3) || team == DefendingTeam ) return;
			float distance = pawn.WorldPosition.Distance( WorldPosition );
			if ( distance > waveRadius || distance < waveRadius - MathF.Max( 1, stage.WaveSpeed ) * .5f - 32 ) return;
			waveHit.Add( pawn );
			float damage = stage.WaveDamage + MaxHealthOf( pawn.GameObject ) * stage.WaveHealthPct * .01f;
			if ( damage > 0 && pawn.GameObject.GetComponentInParent<IDamageable>() is { } receiver )
				receiver.OnDamage( new DamageInfo { Attacker = GameObject, Position = pawn.WorldPosition, Damage = damage } );
			if ( stage.WaveSlow > 0 )
				DeadlockStatus.Apply( pawn.GameObject, new DeadlockStatusSpec
				{ Attacker = GameObject, Name = "citadel_ability_tier2boss_aoe_wave", Duration = 2, SlowPercent = stage.WaveSlow } );
		}
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
			if ( !hero.KnockedOut ) Consider( hero );
		foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
			if ( pc.GetComponent<DeadlockHero>() is null ) Consider( pc );
	}

	// m_FriendlyAuraModifier: friendly heroes inside the aura take 15% less bullet and tech damage
	// while they stand in it. The hero intake reads one damage-taken scale, so the aura refreshes
	// a negative one rather than two separate resists.
	private void TickAura( float now )
	{
		if ( stage.AuraRadius <= 0 || stage.AuraResist <= 0 || now < auraAt ) return;
		auraAt = now + .5f;
		void Consider( GameObject pawn )
		{
			if ( !pawn.IsValid() || !pawn.Active || pawn.WorldPosition.DistanceSquared( WorldPosition ) > stage.AuraRadius * stage.AuraRadius ) return;
			DeadlockStatus.Apply( pawn, new DeadlockStatusSpec
			{
				Attacker = GameObject, Name = "modifier_walker_resist_aura", Duration = .75f,
				DamageTakenPercent = -stage.AuraResist,
			} );
		}
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
			if ( !hero.KnockedOut && DeadlockLaneRoutes.TeamFor( hero.GameObject ) == DefendingTeam ) Consider( hero.GameObject );
		foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
			if ( pc.GetComponent<DeadlockHero>() is null && DeadlockLaneRoutes.TeamFor( pc.GameObject ) == DefendingTeam ) Consider( pc.GameObject );
	}

	// The swing's own particle: the guardian and watcher carry no melee damage field in the shipped
	// entry, so the swing is drawn at its own timing and lands what the data carries (nothing).
	private void ShowMelee( string path, Vector3 at )
	{
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( path ) ||
			DeadlockParticleSystem.Load( path ) is not { Definition: not null } particle ) return;
		var go = new GameObject( true, "Objective melee" ) { NetworkMode = NetworkMode.Never, WorldPosition = at };
		go.Components.Create<DeadlockParticleEffect>().Particle = particle;
	}

	private void HitArea( Vector3 at, float radius, float damage, float healthPct, float trooperFactor )
	{
		if ( damage <= 0 && healthPct <= 0 ) return;
		void Consider( Component pawn )
		{
			if ( !pawn.Active || !DeadlockSouls.Eligible( pawn ) ) return;
			int team = DeadlockLaneRoutes.TeamFor( pawn.GameObject );
			if ( team is not (2 or 3) || team == DefendingTeam ) return;
			if ( pawn.WorldPosition.DistanceSquared( at ) > radius * radius ) return;
			if ( pawn.GameObject.GetComponentInParent<IDamageable>() is not { } receiver ) return;
			float amount = damage + MaxHealthOf( pawn.GameObject ) * healthPct * .01f;
			if ( pawn.GameObject.GetComponent<BaseNpc>().IsValid() ) amount *= Math.Clamp( trooperFactor, 0, 1 );
			receiver.OnDamage( new DamageInfo { Attacker = GameObject, Position = pawn.WorldPosition, Damage = amount } );
		}
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
			if ( !hero.KnockedOut ) Consider( hero );
		foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
			if ( pc.GetComponent<DeadlockHero>() is null ) Consider( pc );
	}

	// m_flDeathFadeTimeStart/End: the watcher's body stays for two seconds, then fades to nothing
	// over the next two instead of disappearing on the frame it dies.
	private float downAt;

	private void TickFade( float now )
	{
		if ( stage is null || stage.FadeEnd <= 0 || !Body.IsValid() || Body.Model is null ) return;
		bool down = DamageTaken >= TotalHealth;
		if ( down && downAt <= 0 ) downAt = now;
		if ( !down )
		{
			if ( downAt > 0 ) { downAt = 0; Body.Enabled = true; Body.Tint = normal; }
			return;
		}
		float elapsed = now - downAt;
		if ( elapsed >= stage.FadeEnd )
		{
			Body.Enabled = false;
			return;
		}
		Body.Enabled = true;
		float fade = Math.Clamp( (elapsed - stage.FadeStart) / MathF.Max( .05f, stage.FadeEnd - stage.FadeStart ), 0, 1 );
		Body.Tint = normal.WithAlpha( 1 - fade );
	}

	/// <summary>
	/// The patron's shrine attack: a fixed fraction of the shrine's health, applied without
	/// passing through the objective resists the shot path applies.
	/// </summary>
	internal void LoseFraction( float fraction )
	{
		if ( !Networking.IsHost || fraction <= 0 || DamageTaken >= TotalHealth || Capacity <= 0 ) return;
		DamageTaken = Math.Min( PhaseTwo ? TotalHealth : Capacity, DamageTaken + Capacity * fraction );
		EnterPhaseTwo();
		if ( DamageTaken < TotalHealth ) return;
		if ( Match.IsValid() ) Match.ObjectiveDown( this );
		remaining = Math.Clamp( ResetDelay, 1, 120 );
	}
}
