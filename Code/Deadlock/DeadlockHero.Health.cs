using System;
using Sandbox.Npcs;

namespace Deadlock;

public sealed partial class DeadlockHero : Component.IDamageable
{
	[Sync( SyncFlags.FromHost )] public float Health { get; private set; }
	[Sync( SyncFlags.FromHost )] public float MaxHealth { get; private set; }

	/// <summary>
	/// Seconds left on the respawn clock the host counts down in <see cref="UpdateVitals"/>. The death screen
	/// reads it instead of the host's own field so the countdown runs on a client too.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public float Recovery { get; private set; }

	/// <summary>The level the round's earned souls have reached (1 outside a round, and at the hideout and range).</summary>
	[Sync( SyncFlags.FromHost )] public int Level { get; private set; } = 1;
	public bool KnockedOut => MaxHealth > 0 && Health <= 0;
	private Vector3 practiceStart;
	private Angles practiceFacing;
	// Where the hero fell and the clock it died with: a clock no longer than ReturnToSpawnDelay has no spawn wait
	// to hold, so the handover below reads the starting length rather than the running one.
	private Vector3 deathSpot;
	private float deathClock;
	private bool returnedToSpawn;
	private float healthBonus;
	private float boonHealth, boonMeleeDamage;
	private float boonAttackRange, boonBulletResist, boonTechResist;
	private int roundSouls = -1;

	/// <summary>
	/// The spirit the hero's levels have paid (one boon is MODIFIER_VALUE_TECH_POWER). The shop keeps the gear's
	/// share of spirit, so a cast's spirit is this plus that total.
	/// </summary>
	public float BoonSpirit { get; private set; }

	/// <summary>
	/// The hero's spirit: what the levels' boons paid plus what the mounted gear adds (the store owns the one place
	/// the items are summed) plus the leech stacks the Nurse carries (SpiritPowerPerLeechStack). An ability's
	/// damage, healing and scaling read it.
	/// </summary>
	public float TechPower => (BoonSpirit +
		(Scene?.GetAllComponents<DeadlockStore>().FirstOrDefault( s => s.Active )?.TechPower( GameObject ) ?? 0f) +
		DeadlockLeechStacks.Spirit( GameObject )) *
		DeadlockStatus.TechPowerScale( GameObject );

	/// <summary>How much further the hero's weapon reaches than the VData's own range, from its boons.</summary>
	public float BoonAttackRange => boonAttackRange;
	internal float GearHealth, GearSprint, GearStamina, GearRecovery, GearClipPercent, GearClipBonus, GearDamage;
	internal float GearBulletResist, GearTechResist, GearMoveSpeed, GearRegenAmp;
	internal float GearFireRate, GearReloadSpeed, GearCooldownReduction, GearLifesteal, GearAttackRangePercent;
	internal float GearCloseRange, GearCloseRangeDistance, GearLongRange, GearLongRangeDistance, GearNonPlayerDamage, GearNonPlayerResist;
	internal float GearMeleeDamage, GearHealthPercent;
	internal float GearMeleeResist, GearStatusResist, GearSlowResist, GearAllDamagePercent, GearBulletSpeedPercent;
	internal float GearHealAmpCast, GearUltCooldownReduction, GearGravityScale, GearMoveShootPenaltyReduction;
	// The ability surface the spirit items reach: magic reach's range and radius, duration extender's length,
	// extra charge and rapid recharge's charges and charge gap, mystic reverb's tech lifesteal and damage multiplier.
	internal float GearAbilityRange, GearAbilityRadius, GearAbilityDuration, GearAbilityCharges;
	internal float GearChargeInterval, GearChargedCooldown, GearTechLifesteal, GearTechDamage;
	// The pool and its window travel together, because the HUD draws the ring on every machine: a client spends
	// the synced amount and lapses it on the synced seconds, and a client that has seen no grant reads zero and
	// draws nothing. Seconds, not an end time: every machine's clock is its own. Whole seconds, because a
	// modifier's ring does not need a per-frame delta.
	[Sync( SyncFlags.FromHost )] private float BarrierAmount { get; set; }
	[Sync( SyncFlags.FromHost )] private float BarrierSeconds { get; set; }
	// The host's precise clock behind the published seconds, and how long it has been since that was rounded.
	private float barrierRemaining;

	/// <summary>
	/// The barrier pool item passives and actives grant: damage lands on it before health, and it lapses whole at
	/// the end of its window (the game's CombatBarrier modifier). A second grant refreshes the pool, not stacks it.
	/// </summary>
	internal float Barrier => MathF.Max( 0f, BarrierAmount );

	internal void AddBarrier( float amount, float duration )
	{
		if ( !Networking.IsHost || !Active || !float.IsFinite( amount ) || amount <= 0 || !float.IsFinite( duration ) ) return;
		BarrierAmount = MathF.Max( Barrier, amount );
		barrierRemaining = MathF.Max( .01f, duration );
		BarrierSeconds = MathF.Ceiling( barrierRemaining );
	}

	private void TickBarrier( float dt )
	{
		if ( !Networking.IsHost ) return;
		if ( barrierRemaining > 0f ) barrierRemaining = MathF.Max( 0f, barrierRemaining - dt );
		if ( barrierRemaining <= 0f )
		{
			// The window lapsed: the pool goes with it, and a spent one already reads zero here.
			if ( BarrierAmount != 0f || BarrierSeconds != 0f ) BarrierAmount = BarrierSeconds = 0f;
			return;
		}
		float shown = MathF.Ceiling( barrierRemaining );
		if ( shown != BarrierSeconds ) BarrierSeconds = shown;
	}

	// Every max-health write composes the raw total, then the gear's percent loss rides on the whole
	// (Glass Cannon's -13%), deltas included, so the number never drifts between recalcs.
	private float HealthFactor => 1f + GearHealthPercent * .01f;

	// A hero kill pays a bounty that ramps with the round clock - citadel_player_gold_reward_min 200 to
	// _max 2200 over _time 2400 s - times the killer's m_flHeroKillGoldShareFrac[0] of 1.25, plus
	// citadel_player_gold_reward_first_kill_bonus 175 for the match's first blood. An assist is worth the
	// bounty over citadel_player_gold_killer_to_assist_ratio 2.2, to anyone who damaged the hero inside
	// citadel_bounty_player_assist_window 10 s. A trailing team's kill also carries the comeback gold
	// that DeadlockSoulLedger.KillComeback() recovers.
	private const int HeroKillBountyMin = 200;
	private const int HeroKillBountyMax = 2200;
	private const int HeroKillBountyTime = 2400;
	private const int FirstKillBonus = 175;
	private const float KillerShare = 1.25f;
	private const float KillerToAssistRatio = 2.2f;
	private const float AssistWindow = 10f;

	// The respawn clock: citadel_death_return_to_spawn_delay 4 s before the spawn timer runs, then the two
	// ramp curves - citadel_player_spawn_time_min_ramp_1/_1_time 8/300 s, _2 38/1200, _3 70/1800, with the
	// maximum curve sharing 38 s at 20:00 and 70 s at 30:00 and continuing to 85 s at 40:00
	// (citadel_player_spawn_time_max_ramp_3/_3_time). Both curves' shared points make one ramp of 8 to 85 s.
	private const float ReturnToSpawnDelay = 4;
	private const float SpawnTimeRamp1 = 8, SpawnTimeRamp1Time = 300;
	private const float SpawnTimeRamp2 = 38, SpawnTimeRamp2Time = 1200;
	private const float SpawnTimeRamp3 = 70, SpawnTimeRamp3Time = 1800;
	private const float SpawnTimeMaxRamp3 = 85, SpawnTimeMaxRamp3Time = 2400;
	private const float SpawnTimeCap = 90;             // citadel_player_spawn_time_max_respawn_time
	private const float InBaseSpawnPenalty = 10;       // citadel_player_spawn_time_in_base_penalty
	// citadel_player_spawn_time_rich_nw_penalty_min_ramp_* / _max_ramp_*: a 5 % deficit earns +6 s from
	// 10:00 and a 20 % one +22 s by 25:00; between the two both edges of the ramp interpolate.
	private const float NetWorthMinRampBehindPct = 5, NetWorthMinRampExtraTime = 6, NetWorthMinRampGameTime = 600;
	private const float NetWorthMaxRampBehindPct = 20, NetWorthMaxRampExtraTime = 22, NetWorthMaxRampGameTime = 1500;

	private GameObject lastAttacker;
	private readonly List<(GameObject Source, float Time)> assailants = [];

	internal void SetGearHealth( float amount, bool purchased = false )
	{
		if ( MaxHealth > 0 )
		{
			var change = (amount - GearHealth) * HealthFactor;
			MaxHealth += change;
			if ( Health > 0 ) Health = Math.Clamp( Health + (purchased ? change : 0), 1f, MaxHealth );
		}
		GearHealth = amount;
	}

	internal void EnterPracticeMap( Angles facing )
	{
		MarkPassableMapColliders();
		practiceStart = WorldPosition;
		practiceFacing = EyeAngles = facing;
		bodyYaw = facing.yaw;
		controller.Velocity = Vector3.Zero;
		ClearTransientMovement();
	}

	// The one place max health is composed: the game's base, the levels' boons, the flat bonuses, then the gear's
	// percent (Glass Cannon's -13%) over the whole. Deltas re-compose instead of patching, so the number cannot drift.
	private float ComposeMaxHealth()
		=> ((Data.MaxHealth is > 0 and <= 100000 ? Data.MaxHealth : 740) + boonHealth + healthBonus + GearHealth) * HealthFactor;

	private void LoadVitals( float? keep = null )
	{
		if ( !Networking.IsHost ) return;
		// Switching profiles preserves the fraction of health remaining, including a knockout. The switch reads
		// it before its new hero's boons move health, so the fraction is the one the old hero ended on.
		float fraction = keep ?? (MaxHealth > 0 ? Health / MaxHealth : 1);
		MaxHealth = ComposeMaxHealth();
		Health = Math.Clamp( fraction, 0, 1 ) * MaxHealth;
	}

	internal void SetHealthPercent( float percent )
	{
		if ( !Networking.IsHost || !float.IsFinite( percent ) ) return;
		GearHealthPercent = percent;
		if ( MaxHealth > 0 )
		{
			var recomposed = ComposeMaxHealth();
			var change = recomposed - MaxHealth;
			MaxHealth = recomposed;
			if ( Health > 0 ) Health = Math.Clamp( Health + change, 1f, MaxHealth );
		}
	}

	internal void SetHealthBonus( float bonus )
	{
		if ( !Networking.IsHost || MaxHealth <= 0 || !float.IsFinite( bonus ) || bonus < 0 ) return;
		var change = (bonus - healthBonus) * HealthFactor;
		healthBonus = bonus;
		MaxHealth += change;
		if ( Health > 0 ) Health = Math.Min( MaxHealth, Health + Math.Max( 0, change ) );
	}

	/// <summary>
	/// Levels follow the souls a round has paid, by m_mapLevelInfo's threshold for each, and every level that
	/// upgrades the hero pays one more boon of the VData's bundle. Outside a round the ledger pays nothing, so the
	/// hideout and the practice range stay at level one with base stats.
	/// </summary>
	internal void SyncLevel()
	{
		if ( !Networking.IsHost || Data is null ) return;
		var souls = Scene.GetSystem<DeadlockSoulLedger>()?.Earned( GameObject ) ?? 0;
		if ( souls != roundSouls )
		{
			roundSouls = souls;
			SetLevel( Data.LevelFor( souls ) );
		}
		// A round opening or closing changes what the ability panel is paid with no soul having moved.
		GrantAbilities();
	}

	private void SetLevel( int level )
	{
		Level = Math.Clamp( level, 1, Math.Max( 1, Data.Levels.Count ) );
		var boons = Data.BoonsAt( Level );
		boonHealth = boons * Data.BoonHealth;
		boonMeleeDamage = boons * Data.BoonMeleeDamage;
		boonAttackRange = boons * Data.BoonAttackRange;
		boonBulletResist = boons * Data.BoonBulletResist;
		boonTechResist = boons * Data.BoonTechResist;
		BoonSpirit = boons * Data.BoonSpirit;
		Data.Primary?.ApplyBoonDamage( boons, Data.BoonBulletDamage );
		Data.Secondary?.ApplyBoonDamage( boons, Data.BoonBulletDamage );
		weaponSwap?.ApplyBoonDamage( boons, Data.BoonBulletDamage );
		GrantAbilities();
		if ( MaxHealth <= 0 ) return;

		// A health boon heals by what it adds; a level the round took back only trims health to the new maximum.
		var recomposed = ComposeMaxHealth();
		var change = recomposed - MaxHealth;
		MaxHealth = recomposed;
		if ( Health > 0 ) Health = change >= 0 ? Math.Min( MaxHealth, Health + change ) : Math.Min( Health, MaxHealth );
	}

	// The hero the ability panel's ranks belong to, the level they were paid at and whether that was inside a
	// round: another hero, a cleared ledger or a match starting or ending starts the panel over.
	private DeadlockHeroData abilityData;
	private int panelLevel;
	private bool panelRound;

	/// <summary>
	/// Hands the hero what its level pays on the ability side: the curve's ability unlocks and ability points,
	/// less what the panel has already spent. Outside a live round - the hideout, the practice range, free play -
	/// every slot comes trained to its first rank and no points are paid, which is the freedom the sandbox had
	/// before ranks existed.
	/// </summary>
	private void GrantAbilities()
	{
		if ( !Networking.IsHost || Data is null ) return;
		var round = Scene.GetSystem<DeadlockSoulLedger>() is { InRound: true };
		if ( abilityData == Data && panelLevel == Level && panelRound == round ) return;

		// A rank is never refunded, so what another hero or another match paid buys nothing here.
		if ( abilityData != Data || panelLevel > Level || panelRound != round )
		{
			SlotRanks = 0;
			spentPoints = spentUnlocks = 0;
			AbilityPoints = AbilityUnlocks = 0;
		}
		abilityData = Data;
		panelLevel = Level;
		panelRound = round;

		if ( !round )
		{
			for ( var slot = 0; slot < 4; slot++ )
				SlotRanks |= 1 << (slot * 3);
			AbilityPoints = AbilityUnlocks = 0;
			return;
		}

		// The curve pays one unlock per signature slot and one point at every level that is not an unlock.
		AbilityUnlocks = Math.Max( 0, Data.UnlocksAt( Level ) - spentUnlocks );
		AbilityPoints = Math.Max( 0, Data.AbilityPointsAt( Level ) - spentPoints );
	}

	internal void Heal( float amount )
	{
		// The regen amp answers every heal the hero receives - ticks, HoTs, lifesteal - so it lives here once, and
		// a healing-received penalty (toxic bullets' bleed, Healbane) counters it on the way in.
		if ( Networking.IsHost && Active && Health > 0 && float.IsFinite( amount ) && amount > 0 )
			Health = Math.Min( MaxHealth, Health + amount * (1 + GearRegenAmp * .01f) * DeadlockStatus.HealReceiveScale( GameObject ) );
	}

	/// <summary>
	/// Brings a knocked-out hero back where it fell at a fraction of its max health (Victor's reanimation), instead
	/// of the recovery that walks it back to the spawn. Host only.
	/// </summary>
	internal void Revive( float percent )
	{
		if ( !Networking.IsHost || MaxHealth <= 0 || !float.IsFinite( percent ) ) return;
		Health = Math.Clamp( percent, 0.01f, 1f ) * MaxHealth;
		Recovery = 0f;
		combatTime = OutOfCombatDelay;
	}

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || !Active || Scene.IsEditor || Health <= 0 ||
			!float.IsFinite( hit.Damage ) || hit.Damage <= 0 ||
			(hit.Attacker.IsValid() && hit.Attacker.Scene != Scene) ) return;
		if ( parry.TryCatch( this, hit ) )
		{
			abilities?.NotifyParried();
			DeadlockItemActives.NotifyParried( GameObject, hit.Attacker, hit.Tags.Has( "melee" ), hit.Damage );
			return;
		}

		// The hit is announced before it lands, as a player's is: a listener may lower it, re-aim the credit or
		// cancel it, and a cancelled hit takes nothing below.
		var announced = DeadlockDamage.Damaging( GameObject, hit, hit.Damage );
		if ( announced.Cancelled ) return;
		var attacker = announced.Instigator;
		var amount = MathF.Max( 0f, announced.AcceptedDamage );
		if ( attacker.IsValid() )
		{
			lastAttacker = attacker;
			NoteAssailant( attacker );
		}
		// The statuses' damage-taken scale rides on the hit here rather than in every weapon that deals one; a hit
		// the attacker already scaled carries the tag and skips it.
		if ( !hit.Tags.Has( DeadlockStatus.AmplifiedTag ) )
			amount *= DeadlockStatus.DamageTakenScale( GameObject );
		// A hit finds an invisible hero again for the smoke bomb's RevealOnDamageDuration.
		RevealOnDamage();
		// Spirit- and ability-tagged hits answer to spirit resist; everything else the mount fires is bullets.
		bool spirit = hit.Tags.Has( "spirit" ) || hit.Tags.Has( "ability" ) || hit.Tags.Has( "status" );
		// A level's boons pay their own share of both resists (Bebop's bullet armour, Kelvin's tech resist), a
		// tech resist an ally's item granted rides on top, and the hero's starting defences are under all of it
		// (Lash's 10 tech, Baba's -4 bullets and -5 melee, the Familiar's -5).
		float resist = spirit
			? GearTechResist + boonTechResist + (Data?.TechResist ?? 0f) + (abilities?.PassiveTechResist ?? 0f) + DeadlockStatus.TechResistBonus( GameObject )
			: GearBulletResist + boonBulletResist + (Data?.BulletResist ?? 0f);
		if ( hit.Tags.Has( "melee" ) ) resist += GearMeleeResist + (Data?.MeleeResist ?? 0f) + DeadlockStatus.MeleeResistBonus( GameObject );
		if ( !spirit && attacker.IsValid() &&
			(attacker.GetComponentInParent<BaseCombatNpc>() is { Active: true } ||
				attacker.GetComponentInParent<DeadlockMidboss>() is { Active: true }) )
			resist += GearNonPlayerResist;
		// The barrier takes what is left of the hit before health does.
		var taken = amount * (1 - Math.Clamp( resist, -100, 90 ) * .01f);
		// A status that caps a hit takes the excess before the barrier and the health pool do (Royal Pestments'
		// MaxDamagePerHit, which the armour grants at tier three).
		taken = MathF.Min( taken, DeadlockStatus.DamageCap( GameObject ) );
		if ( Barrier is var pool && pool > 0f )
		{
			var absorbed = MathF.Min( pool, taken );
			BarrierAmount = pool - absorbed;
			taken -= absorbed;
		}
		Health = Math.Max( 0, Health - taken );
		DeadlockVoice.LowHealth( this );
		abilities?.NotifyDamaged( taken, hit );
		combatTime = OutOfCombatDelay;
		// The item surface reads the same hit from both ends: the attacker's spirit items see the ability damage
		// they dealt (Mystic Reverb's echo, Mystic Burst, Spirit Burn, tech lifesteal), and the victim's Return Fire
		// answers the attacker.
		if ( attacker.IsValid() && attacker != GameObject )
		{
			if ( hit.Tags.Has( "ability" ) && !hit.Tags.Has( DeadlockItemActives.SecondaryTag ) )
				DeadlockItemActives.OnAbilityHit( attacker, GameObject, taken );
			// An item's own damage isn't reflected again, which is what keeps two Return Fire windows from
			// bouncing one hit between them.
			if ( !hit.Tags.Has( DeadlockItemActives.SecondaryTag ) )
				DeadlockItemActives.OnHeroDamaged( GameObject, attacker, taken, hit.Tags.Has( "spirit" ) || hit.Tags.Has( "ability" ) );
		}
		// The settled hit every NPC intake raises too, so a scene listener sees a hit on a hero the same way. The
		// reticle's hit marker and its damage bearing are the two that do. Raised after the health is settled, and
		// deliberately after the barrier: what the pool ate is not in the published figure, so a lifesteal fed by
		// it cannot turn a barrier into a healing engine.
		DeadlockDamage.Damaged( GameObject, hit, attacker, taken );
		if ( Health > 0 ) return;
		var dying = DeadlockDamage.Dying( GameObject, hit, attacker );
		if ( dying.Cancelled )
		{
			Health = MathF.Max( Health, 1f );
			return;
		}
		var corpse = dying.CreateRagdoll ? LeaveCorpse() : null;
		DeadlockDamage.Died( GameObject, hit, attacker, corpse );
		DropKillOrb();
		// A hit with no attacker - a status tick, the pit, the world, a scripted knockout - leaves nothing to
		// look a killer up on.
		if ( lastAttacker.IsValid() && lastAttacker.GetComponentInParent<DeadlockHero>() is { } killer && killer != this )
		{
			killer.abilities?.NotifyKill( GameObject );
			DeadlockVoice.Kill( killer, this, hit.Tags.Has( "melee" ) );
		}
		abilities?.NotifyDeath();
		DeadlockVoice.Died( this );
		DeadlockItemActives.OnHeroKilled( GameObject, lastAttacker );
		Recovery = RespawnTime();
		float scale = 1;
		foreach ( var pit in Scene.GetAllComponents<DeadlockMidboss>() )
			scale = Math.Min( scale, pit.RecoveryScale( SpawnTeam ) );
		Recovery *= scale;
		deathClock = Recovery;
		deathSpot = WorldPosition;
		returnedToSpawn = false;
		if ( controller.IsValid() ) controller.Velocity = Vector3.Zero;
		ClearTransientMovement();
	}

	private void ClearTransientMovement()
	{
		abilities?.Clear();
		RestoreWeapon();
		ClearWeaponBuffs();
		ClearMoveBuffs();
		EndStealth();
		mantlePushTime = 0;
		StopEffect( ref meleeChargeEffect );
		StopEffect( ref slideEffect );
		StopEffect( ref dashEffect );
		meleePhase = MeleePhase.None;
		parry.Clear();
		pendingAction = null;
		MoveState = HeroMoveState.Normal;
	}

	/// <summary>
	/// The hero-kill orb, by the troopers' rule: in a live round it flies for the killer's team with the killer
	/// first in line, in free play it's the orb station's own, and once a round has a winner it drops nothing —
	/// postgame kills must not credit individual balances while the round wallet is still open.
	/// </summary>
	private void DropKillOrb()
	{
		if ( Scene.IsEditor || !Networking.IsHost ) return;
		var attacker = lastAttacker;
		if ( !attacker.IsValid() || attacker.Scene != Scene ||
			(!attacker.GetComponentInParent<PlayerController>().IsValid() && !attacker.GetComponentInParent<DeadlockHero>().IsValid()) ) return;
		if ( Scene.GetAllComponents<DeadlockOrbStation>().FirstOrDefault( s => s.Active ) is not { } station ) return;

		var routes = Scene.GetAllComponents<DeadlockLaneRoutes>().FirstOrDefault( r => r.Active );
		if ( routes.IsValid() && routes.Winner > 0 ) return;
		// A self-kill feeds the other side, the way the game pays a suicide.
		var creditTeam = DeadlockLaneRoutes.TeamFor( attacker );
		if ( attacker == GameObject ) creditTeam = 5 - creditTeam;
		if ( !routes.IsValid() || !routes.RoundLive )
		{
			assailants.Clear();
			DeadlockSouls.Launch( station, WorldPosition, WorldRotation.Right );
			return;
		}
		// Paid as orbs: the killer's carries the 1.25 killer share and the first-blood bonus, and each
		// assist flies its own. The comeback pool splits over the team that took the kill, so the helpers
		// are counted before the killer's orb is launched.
		float bounty = MathX.Lerp( HeroKillBountyMin, HeroKillBountyMax, Math.Clamp( routes.RoundSeconds / (float)HeroKillBountyTime, 0, 1 ) );
		bool firstBlood = attacker != GameObject && Scene.GetSystem<DeadlockSoulLedger>()?.ClaimFirstBlood() == true;
		var paid = new HashSet<Guid> { DeadlockSoulLedger.Account( attacker ), DeadlockSoulLedger.Account( GameObject ) };
		var helpers = new List<GameObject>();
		foreach ( var (source, at) in assailants )
		{
			if ( !source.IsValid() || source.Scene != Scene || Time.Now - at > AssistWindow ) continue;
			if ( !source.GetComponentInParent<PlayerController>().IsValid() && !source.GetComponentInParent<DeadlockHero>().IsValid() ) continue;
			if ( DeadlockLaneRoutes.TeamFor( source ) != creditTeam || !paid.Add( DeadlockSoulLedger.Account( source ) ) ) continue;
			helpers.Add( source );
		}
		var (comeback, comebackAssist) = Scene.GetSystem<DeadlockSoulLedger>() is { } wallet
			? wallet.KillComeback( attacker, GameObject, helpers.Count, (int)MathF.Round( bounty ), routes.RoundSeconds ) : (0, 0);
		int killerSouls = (int)MathF.Round( bounty * KillerShare ) + (firstBlood ? FirstKillBonus : 0) + comeback;
		DeadlockSouls.LaunchLane( station, WorldPosition, WorldRotation.Right, creditTeam, killerSouls, attacker, heroKill: true );

		int assistSouls = (int)MathF.Round( bounty / KillerToAssistRatio ) + comebackAssist;
		foreach ( var source in helpers )
			DeadlockSouls.LaunchLane( station, WorldPosition, WorldRotation.Right, creditTeam, assistSouls, source, heroKill: true );
		assailants.Clear();
	}

	private void NoteAssailant( GameObject source )
	{
		// One entry per attacker, stamped at their latest hit: the window the game pays assists over.
		var now = Time.Now;
		assailants.RemoveAll( entry => now - entry.Time > AssistWindow );
		if ( source == GameObject ) return;
		int known = assailants.FindIndex( entry => entry.Source == source );
		if ( known >= 0 ) assailants[known] = (source, now);
		else assailants.Add( (source, now) );
	}

	/// <summary>The wait between a knockout and the respawn, in seconds.</summary>
	private float RespawnTime()
	{
		// Practice and the hideout stay on the bare death delay; only a live round runs the game's clock.
		var routes = Scene.GetAllComponents<DeadlockLaneRoutes>().FirstOrDefault( r => r.Active );
		if ( !routes.IsValid() || !routes.RoundLive ) return ReturnToSpawnDelay;
		float seconds = routes.RoundSeconds;
		float total = ReturnToSpawnDelay + SpawnTimeCurve( seconds ) + NetWorthSpawnPenalty( seconds ) + InBasePenalty();
		return MathF.Min( total, SpawnTimeCap );
	}

	private static float SpawnTimeCurve( float seconds )
	{
		if ( seconds <= SpawnTimeRamp1Time ) return SpawnTimeRamp1;
		if ( seconds < SpawnTimeRamp2Time )
			return MathX.Lerp( SpawnTimeRamp1, SpawnTimeRamp2, (seconds - SpawnTimeRamp1Time) / (SpawnTimeRamp2Time - SpawnTimeRamp1Time) );
		if ( seconds < SpawnTimeRamp3Time )
			return MathX.Lerp( SpawnTimeRamp2, SpawnTimeRamp3, (seconds - SpawnTimeRamp2Time) / (SpawnTimeRamp3Time - SpawnTimeRamp2Time) );
		return MathX.Lerp( SpawnTimeRamp3, SpawnTimeMaxRamp3, Math.Clamp( (seconds - SpawnTimeRamp3Time) / (SpawnTimeMaxRamp3Time - SpawnTimeRamp3Time), 0, 1 ) );
	}

	private float NetWorthSpawnPenalty( float seconds )
	{
		// Unrecovered: whether the min and max ramp curves are a pair the deficit picks between. Their shared
		// 20- and 30-minute points rule that out as the whole story, so the deficit is an additive penalty.
		float behind = Scene.GetSystem<DeadlockSoulLedger>() is { } ledger ? ledger.BehindNetWorth( GameObject ) : 0;
		if ( !(behind > 0) ) return 0;
		float ramp = Math.Clamp( (seconds - NetWorthMinRampGameTime) / (NetWorthMaxRampGameTime - NetWorthMinRampGameTime), 0, 1 );
		float threshold = MathX.Lerp( NetWorthMinRampBehindPct, NetWorthMaxRampBehindPct, ramp ) * .01f;
		return MathX.Lerp( NetWorthMinRampExtraTime, NetWorthMaxRampExtraTime, ramp ) * Math.Clamp( behind / threshold, 0, 1 );
	}

	private float InBasePenalty()
	{
		var regions = Scene.GetAllComponents<DeadlockRegions>().FirstOrDefault();
		return regions.IsValid() && regions.Contains( DeadlockRegions.Kind.Base, WorldPosition, team: SpawnTeam ) ? InBaseSpawnPenalty : 0;
	}

	/// <summary>
	/// Where a knocked-out hero stands up: the nearest of its own side's spawn markers to where it fell, so a hero
	/// that died across the map comes back in its base. A map with no marker for that side - the hideout, the
	/// practice range - has none to give, and the hero returns to the spot it was placed at.
	/// </summary>
	private (Vector3 Position, Angles Facing) RespawnPlace()
	{
		int team = DeadlockLaneRoutes.TeamFor( GameObject );
		if ( team is 2 or 3 && NearestTeamSpawn( team, deathSpot ) is { IsValid: true } spawn )
			return (spawn.WorldPosition, new Angles( 0f, spawn.WorldRotation.Yaw(), 0f ));
		return (practiceStart, practiceFacing);
	}

	private void UpdateVitals()
	{
		TickBarrier( Time.Delta );
		if ( !Networking.IsHost || Scene.IsEditor || Data is null || MaxHealth <= 0 ) return;
		SyncLevel();
		if ( !KnockedOut )
		{
			if ( Health < MaxHealth )
				Heal( Time.Delta * (Data.HealthRegen + (IsOutOfCombat ? Data.RestRegen : 0) + (abilities?.PassiveHealthRegen ?? 0f)) *
					(1 + GearRegenAmp * .01f) * DeadlockStatus.HealRegenScale( GameObject ) );
			return;
		}
		// A passive that caught the knockout (Victor's reanimation) holds the respawn until it has played out.
		if ( abilities?.HoldRespawn() is true ) return;
		var remaining = Recovery -= Time.Delta;
		// The body leaves the corpse at the game's own delay and waits out the rest of the clock at spawn. A clock
		// no longer than that delay - the hideout, the practice range - has no such wait, so the body stays where
		// it fell for the death camera to watch.
		if ( !returnedToSpawn && deathClock > ReturnToSpawnDelay && remaining <= ReturnToSpawnDelay )
		{
			returnedToSpawn = true;
			WorldPosition = RespawnPlace().Position;
			if ( controller.IsValid() ) controller.Velocity = Vector3.Zero;
		}
		if ( remaining > 0 ) return;
		var place = RespawnPlace();
		WorldPosition = place.Position;
		EyeAngles = place.Facing;
		Transform.ClearInterpolation();
		combatTime = meleeCooldown = 0;
		Health = MaxHealth;
		Stamina = Data.Stamina + GearStamina + BridgeStat( "MODIFIER_VALUE_STAMINA" );
		ResetActions();
	}
}
