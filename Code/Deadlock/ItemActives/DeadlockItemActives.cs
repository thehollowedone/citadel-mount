using System;
using System.Collections.Generic;
using Sandbox.Npcs;

namespace Deadlock;

/// <summary>
/// The hero's purchased active items and the conditional stats some passives gate on health. The game keeps both on
/// the item's own ability entry in scripts/abilities.vdata, which this reads at runtime through the mount. The store
/// creates one on the hero's GameObject next to itself and syncs what is equipped; the hero's input calls
/// <see cref="Use"/>, and the conditional totals ride the store's gear recalculation into the fields the hero
/// already reads. An item whose effect needs a mechanic the hero does not model (teleports, flight, invisibility,
/// reflects, split shots, ability imbues) appears in the store report with the hook it needs.
/// </summary>
public sealed partial class DeadlockItemActives : Component, Component.IDamageable.IEvents
{
	/// <summary>The stat slots a conditional or a timed buff can add to, folded into the store's gear totals.</summary>
	public enum StatKind
	{
		Damage,
		FireRate,
		MoveSpeed,
		Sprint,
		Spirit,
		Cooldown,
		Clip,
		ClipPercent,
		Health,
		BulletResist,
		TechResist,
		MeleeDamage,
		Lifesteal,
		Reload,
		AllDamage,
		MeleeResist,
		StatusResist,
		SlowResist,
		MoveShootPenalty,

		// Arcane Surge's TechRangeMultiplierBuff/TechRadiusMultiplierBuff: the cast surface, not a gear total.
		AbilityRange,
		AbilityRadius,
	}

	/// <summary>The totals one recalculation pass adds on top of the items' own stats.</summary>
	public struct Contribution
	{
		public float Damage, FireRate, MoveSpeed, Sprint, Spirit, Cooldown, Clip, ClipPercent;
		public float Health, BulletResist, TechResist, MeleeDamage, Lifesteal, Reload;
		public float AllDamage, MeleeResist, StatusResist, SlowResist;
		public float MoveShootPenalty;
	}

	/// <summary>What a conditional passive waits for. On-hit procs are not here: the hero's fire and strike paths
	/// own the hit events, and until they call a hook nothing can consume them.</summary>
	private enum ConditionKind
	{
		// LifeThreshold and HealthThreshold gate stats above a health percent.
		AboveHealth,

		// The same gates read from the other side: a passive that holds while health is under the threshold.
		BelowHealth,

		// LowHealthThreshold arms a timed burst on the crossing, with the item's cooldown before it re-arms.
		LowHealthBurst,

		// RestoreDelay plus HealLifePercentOutOfCombat: regen while nothing has damaged the hero for a while.
		NoDamageRegen,
	}

	/// <summary>
	/// Who an item's own data lets it land on: <c>m_nAbilityTargetTypes</c> names the unit classes, the holder
	/// counts when <c>m_AbilityBehaviorsBits</c> carries ALLOW_SELF_CAST or the cast starts on it
	/// (<c>m_eAbilityTargetingLocation</c> SELF). Enemy and ally classes are read apart because an item's own
	/// target rule decides which side the reticle has to find.
	/// </summary>
	[Flags]
	internal enum TargetClass
	{
		None = 0,
		Self = 1,
		AllyHero = 2,
		AllyPawn = 4,
		EnemyHero = 8,
		EnemyPawn = 16,
	}

	/// <summary>
	/// The classes an item's VData names. An on-hit passive names no class at all on some of the mount's items
	/// (Juggernaut, Healbane), and the game leaves those to whatever the weapon hits, so they read as every enemy.
	/// </summary>
	internal static TargetClass TargetsOf( KVObject data )
	{
		var types = data.GetStringProperty( "m_nAbilityTargetTypes" ) ?? "";
		var bits = data.GetStringProperty( "m_AbilityBehaviorsBits" ) ?? "";
		var activation = data.GetStringProperty( "m_eAbilityActivation" ) ?? "";
		var location = data.GetStringProperty( "m_eAbilityTargetingLocation" ) ?? "";
		bool Names( params string[] names )
		{
			foreach ( var name in names )
				if ( types.Contains( name, StringComparison.Ordinal ) ) return true;
			return false;
		}

		var targets = TargetClass.None;
		if ( types.Contains( "CITADEL_UNIT_TARGET_ALL_ENEMY", StringComparison.Ordinal ) )
			targets |= TargetClass.EnemyHero | TargetClass.EnemyPawn;
		else
		{
			if ( Names( "CITADEL_UNIT_TARGET_HERO_ENEMY" ) ) targets |= TargetClass.EnemyHero;
			if ( Names( "CITADEL_UNIT_TARGET_CREEP_ENEMY", "CITADEL_UNIT_TARGET_MINION_ENEMY", "CITADEL_UNIT_TARGET_BOSS_ENEMY",
				"CITADEL_UNIT_TARGET_NEUTRAL" ) ) targets |= TargetClass.EnemyPawn;
		}
		if ( types.Contains( "CITADEL_UNIT_TARGET_ALL_FRIENDLY", StringComparison.Ordinal ) )
			targets |= TargetClass.AllyHero | TargetClass.AllyPawn;
		else
		{
			if ( Names( "CITADEL_UNIT_TARGET_HERO_FRIENDLY" ) ) targets |= TargetClass.AllyHero;
			if ( Names( "CITADEL_UNIT_TARGET_TROOPER_FRIENDLY", "CITADEL_UNIT_TARGET_MINION_FRIENDLY" ) )
				targets |= TargetClass.AllyPawn;
		}
		// A passive is aimed at its holder by data but never lands there, so only a cast the player fires counts.
		bool active = activation.Contains( "PRESS", StringComparison.Ordinal ) || activation.Contains( "INSTANT_CAST", StringComparison.Ordinal );
		if ( bits.Contains( "ALLOW_SELF_CAST", StringComparison.Ordinal ) ||
			(active && location.EndsWith( "TARGETING_LOCATION_SELF", StringComparison.Ordinal )) )
			targets |= TargetClass.Self;
		if ( targets == TargetClass.None )
			targets = active ? TargetClass.Self : TargetClass.EnemyHero | TargetClass.EnemyPawn;
		return targets;
	}


	/// <summary>The classes a hit's victim has to be in: a passive's own rule, or every enemy when it names none.</summary>
	private static TargetClass ProcTargets( KVObject data )
	{
		var fixedTargets = TargetsOf( data ) & (TargetClass.EnemyHero | TargetClass.EnemyPawn);
		return fixedTargets == TargetClass.None ? TargetClass.EnemyHero | TargetClass.EnemyPawn : fixedTargets;
	}

	private sealed class ActiveEntry
	{
		public string Key;
		public KVObject Data;
		public float Cooldown;
		public float ReadyAt;
		// The order the item was first registered in, what the actives' indices mean across sells.
		public int Sequence;
	}

	private sealed class Conditional
	{
		public string Key;
		public ConditionKind Kind;
		public float Threshold;
		public float Duration;
		public float Cooldown;
		public float Delay;
		public float RegenPercent;
		public (StatKind Kind, float Value)[] Stats = [];
		public float BurstUntil;
		public float CooldownUntil;
		public bool Active;
	}

	private sealed class Buff
	{
		public string Key;
		public StatKind Kind;
		public float Value;
		public float Until;
		// Kinetic Sash holds its buff only up to the holder's next reload, not for its whole window.
		public bool UntilReload;
	}

	/// <summary>
	/// The moment an item's conditional stats wait for: the item's own modifier entry names it, and its
	/// description says the same event in the player's words. A kind nothing here answers leaves those stats in
	/// the worn totals, where the store names the item once.
	/// </summary>
	private enum TriggerKind
	{
		// Headhunter: "your next headshot against an enemy Hero ... briefly grants BonusMoveSpeed".
		Headshot,

		// Burst Fire: "gain Fire Rate and Move Speed when one of your bullets hits a hero".
		BulletHit,

		// Weapon Backstabber: "dealing Weapon Damage at close range ... grants you BonusMoveSpeed", inside the
		// watcher's own ProcRadius.
		CloseRange,

		// Kinetic Sash: "when you Dash-Jump you gain Fire Rate and bonus Ammo until your next reload".
		DashJump,

		// Arcane Surge: "after you Dash-Jump, the next ability you use within ArcaneSurgeWindow".
		DashJumpCast,

		// Melee Rebuttal: "on a successful Parry against an enemy Hero ... temporarily gain increased damage".
		Parried,

		// Veil Walker: "walking through a cosmic veil grants you Stealth, Heal and increased Move Speed".
		Veil,

		// Active Reload: "while reloading, pressing Reload when the indicator is inside the highlighted section will
		// instantly finish your reload and grant temporary Fire Rate, Bullet Lifesteal and Move Speed".
		ActiveReload,
	}

	/// <summary>
	/// One item's trigger with the numbers its moment reads: the watcher's reach, the window a dash jump opens, how long
	/// the item waits before the moment pays again.
	/// </summary>
	private sealed class Trigger
	{
		public string Key;
		public TriggerKind Kind;
		public float Reach;

		// The timed stats' window where the moment's own key governs it rather than AbilityDuration: Arcane Surge's
		// dash-jump window, Veil Walker's invisibility.
		public float Window;
		public float Until;

		// How long the item waits before its moment can pay again, and when that wait ends.
		public float Cooldown, ReadyAt;

		// Active Reload's highlighted section: how long it stays open (m_flGraceTime), in seconds.
		public float Grace;

		// Whether this reload has already sounded the window opening (m_strWindowEnteredSound), once per reload.
		public bool Announced;

		// The item's own entry, for the numbers only the moment reads (a veil's invisibility and heal).
		public KVObject Data;

		// Headhunter's headshot payout: HeadShotBonusDamage on the shot and HealPercentPerHeadshot of the
		// holder's maximum health.
		public float BonusDamage, HealPercent;

		// Melee Rebuttal's ParrySuccessHealPercentage: the share of the parried hit the catch heals and returns.
		public float Share;
	}

	private sealed class Blast
	{
		public string Key;
		public GameObject Attacker;
		public Vector3 Origin;
		public float Spawned;
		public float Start, End, Spread, Damage, Height, SlowPercent, SlowDuration;
		public HashSet<GameObject> Hit = [];
	}

	/// <summary>An area that damages and shreds what stands in it for a while (Thermal Detonator, Discord).</summary>
	private sealed class GroundArea
	{
		public string Key;
		public GameObject Attacker;
		public Vector3 Origin;
		public float Radius;
		public float DamagePerSecond;
		public float ResistReduction;
		public float Until;
		public float Carry;
		public float TickRate = .5f;
		public TargetClass Targets;
	}

	/// <summary>
	/// An aura an item leaves on an ally (Discord): every enemy inside its radius takes the item's share of its own
	/// maximum health a second, at the item's own tick, while the item's duration runs on the ally.
	/// </summary>
	private sealed class AllyAura
	{
		public string Key;
		public GameObject Attacker, Centre;
		public float Radius, Percent, Scale, Until, Carry, TickRate = .25f;
	}


	/// <summary>
	/// An on-hit proc an item carries: the game's own slow on every weapon hit of its kind, the resist shred some
	/// bullets leave (which reads as extra damage taken), the boxing glove's heal-on-melee (its flat and
	/// percent lifesteal, spirit-scaled the cast way, reduced against non-heroes by the item's own NonHeroHealPct),
	/// Tesla Bullets' chance to shock what it hits, Toxic Bullets' bleed, and the healing-received and fire-rate
	/// penalties a hit leaves on the victim. The VData's BuildUp fields carry a stacking rate the game applies in
	/// code this mount doesn't reach, so each hit applies the item's full slow instead.
	/// </summary>
	private sealed class Proc
	{
		public string Key;
		public KVObject Data;
		public bool Melee;

		// The victim classes the item's own m_nAbilityTargetTypes names (every enemy when it names none).
		public TargetClass Targets;
		public float SlowPercent, SlowDuration;
		public float DamageTakenPercent;
		public float HealFlat, HealFlatScale, HealPct, HealPctScale, NonHeroHealPct;
		public float HealAmpReceive, HealAmpRegen, FireRateSlow, DamageDealtPenalty, TechPowerPenalty;

		// GroundDashReductionPercent: how much of the victim's dash the hit takes away, as a negative percent.
		public float DashReduction;

		// Acolyte's Glove: SpiritDamage plus its spirit scale, the hit's own extra damage on the melee strike.
		public float SpiritDamage, SpiritScale;

		// One hit can reach a victim through more than one path (a swing the melee strike and a weapon event both
		// report); the proc answers the first and stays quiet for the rest of that frame.
		public GameObject LastVictim;
		public float LastFireAt;

		// Tesla Bullets: ProcChance of a hit shocking the victim and jumping on, no more often than ProcCooldown.
		public float ChainChance, ChainCount, ChainRadius, ChainDamage, ChainScale, ChainCooldown, ChainReadyAt;

		// Toxic Bullets' bleed: DotHealthPercent of the victim's max health over DotDuration, TickRate apart,
		// DotMultiplerTroopers of it against non-heroes.
		public float DotPercent, DotScale, DotDuration, DotTick, DotNonHeroPct;

		// Weapon Backstabber's wound: DPS for DebuffDuration, TickRate apart, and the ProcRadius it lands inside.
		public float Dps, DpsScale, TickRate, Reach;
	}

	/// <summary>Glass Cannon's per-kill stacks: clip and fire rate per stack, lost on the holder's own death.</summary>
	private sealed class KillStacks
	{
		public string Key;
		public int ClipPer, RatePer, Max, Count;
	}

	/// <summary>A passive barrier's trigger: the damage it waits for, then its own cooldown before it re-arms.</summary>
	private sealed class BarrierProc
	{
		public string Key;
		public float Amount, Duration, Cooldown, Threshold, Window;
		public float ReadyAt, Accrued, WindowStart;
	}

	/// <summary>
	/// Counter Spell's watcher, read from the item's <c>m_AutoIntrinsicModifiers</c> entry
	/// (<c>modifier_counterspell_watcher</c>): the innate parry it is worn over catches an enemy ability for
	/// <c>SpellParryDuration</c> from the press, the catch heals <c>HealOnSuccess</c>, and the item's
	/// <c>AbilityCooldown</c> runs from it.
	/// </summary>
	private sealed class Counterspell
	{
		public string Key, SuccessSound, HealParticle;
		public float Window, Heal, Cooldown, ReadyAt;
	}

	/// <summary>
	/// A passive that answers the hero's ability damage instead of its weapon: Mystic Reverb's delayed echo,
	/// Mystic Burst's charged bonus hit, Spirit Burn's threshold explosion and burn, Ballistic Enchantment's weapon
	/// damage per unique hit. Every field is the item's own VData property of the same name (see
	/// <see cref="ReadAbilityProc"/>); a passive that carries none of them registers nothing.
	/// </summary>
	private sealed class AbilityProc
	{
		public string Key;

		// Mystic Reverb: TechDamagePercent of the damage echoes after DelayDuration in Radius, slowing by
		// MovementSpeedSlow; MinimumDamage is the ability damage a hit must reach to echo at all.
		public float EchoPercent, EchoDelay, EchoRadius, EchoMinimum, EchoSlow, EchoSlowDuration;

		// Mystic Burst: an ability hit of at least MinimumDamage deals Damage more, charged up over
		// AbilityChargeUpTime since the last one.
		public float BurstDamage, BurstMinimum, BurstChargeTime, BurstLast;

		// Spirit Burn: DamageThreshold of ability damage inside DamageThresholdDuration arms a burn of DPS for
		// DebuffDuration with HealAmpReceivePenaltyPercent and HealAmpRegenPenaltyPercent, an ExplosionDamage burst in
		// ExplosionRadius, then ImmunityDuration before it arms again.
		public float BurnThreshold, BurnWindow, BurnDps, BurnScale, BurnDuration, BurnHealPenalty, BurnHealRegenPenalty;
		public float BurnExplosion, BurnExplosionRadius, BurnImmunity, BurnReadyAt, BurnAccrued, BurnWindowStart;
		public float BurnNonHeroPct;

		// Ballistic Enchantment: WeaponPowerPerStack of weapon damage per unique hit, reduced to
		// WeaponPowerPerStackNonHero and capped at NonHeroStackLimit on non-heroes.
		public float WeaponPowerPerStack, WeaponPowerPerStackNonHero;
		public int NonHeroStackLimit, Stacks;
		public float StacksUntil, StackDuration;
		public readonly HashSet<GameObject> Hit = [];
	}

	/// <summary>
	/// A status an item's active leaves on a target after a delay the item names (Target Stun's StunDelay): the
	/// item's own holder stays responsible for it, so selling the item between the cast and the landing still
	/// resolves what the cast started.
	/// </summary>
	private sealed class PendingStatus
	{
		public GameObject Target;
		public DeadlockStatusSpec Spec;
		public float At;
	}

	/// <summary>An active whose cast time has not run out: the item's own AbilityCastDelay, and the cooldown
	/// it held before the press so an effect this mount cannot carry out can hand it back.</summary>
	private sealed class Cast
	{
		public ActiveEntry Entry;
		public float At;
		public float Restore;
	}

	/// <summary>
	/// An echo of ability damage on a point, landing after its delay: Mystic Reverb's whole shape. The game applies
	/// it to the enemies around the hit target rather than to one of them.
	/// </summary>
	private sealed class Echo
	{
		public string Key;
		public GameObject Attacker;
		public Vector3 Point;
		public float Damage, Radius, Slow, SlowDuration, At;
	}

	// Timers survive a resync: buying a fifth item must not reset the fourth's cooldown.
	private readonly Dictionary<string, ActiveEntry> activeEntries = new( StringComparer.OrdinalIgnoreCase );
	private int nextSequence;
	private readonly Dictionary<string, Conditional> conditionals = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<string, KillStacks> killStacks = new( StringComparer.OrdinalIgnoreCase );
	// The stats each worn item grants for a window instead of for as long as it is worn, read from its own data.
	private readonly Dictionary<string, (string Property, StatKind Kind, float Value, float Duration)[]> timed =
		new( StringComparer.OrdinalIgnoreCase );
	// The event each of those items waits for, registered beside its window and dropped with it.
	private readonly Dictionary<string, Trigger> triggers = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<string, BarrierProc> barrierProcs = new( StringComparer.OrdinalIgnoreCase );
	private Counterspell counterspell;
	private readonly Dictionary<string, AbilityProc> abilityProcs = new( StringComparer.OrdinalIgnoreCase );
	private readonly HashSet<string> toggled = new( StringComparer.OrdinalIgnoreCase );
	private readonly List<ActiveEntry> activeOrder = [];
	private readonly List<Proc> procs = [];
	private readonly List<Buff> buffs = [];
	private readonly List<Blast> blasts = [];
	private readonly List<Echo> echoes = [];
	private readonly List<Cast> casts = [];
	private readonly List<PendingStatus> pending = [];
	private readonly List<GroundArea> areas = [];
	private readonly List<AllyAura> auras = [];

	private DeadlockStore store;
	private DeadlockHero hero;
	private bool dirty;
	private float lastHealth = -1f;
	private float lastDamage;
	private readonly List<string> dropped = [];

	/// <summary>
	/// The spirit an item's scaling reads: the hero's, which is the levels' boons plus the gear's share. The
	/// store holds only the gear's part, so scaling on it alone left items blind to the hero's levels.
	/// </summary>
	private float Spirit => hero.IsValid() ? hero.TechPower : 0f;

	// The ability surface the spirit passives reach, summed as the items register: the range and radius multipliers
	// the casts read (Magic Reach), the duration percent (Duration Extender), extra charges and the charge gap
	// (Extra Charge, Rapid Recharge), and Mystic Reverb's tech lifesteal and damage multiplier.
	private float abilityRange, abilityRadius, abilityDuration, bonusCharges, chargeInterval, chargedCooldown, techLifesteal, techDamage;
	private float parryCooldown;

	// Whether the worn items lend any of that surface, which is a reason to keep the component alive on its own:
	// Magic Reach, Extra Charge and Rapid Recharge register nothing else, and the hero reads what this sums.
	private bool lendsSurface;
	internal float AbilityRangePercent => abilityRange + LiveBuff( StatKind.AbilityRange );
	internal float AbilityRadiusPercent => abilityRadius + LiveBuff( StatKind.AbilityRadius );
	internal float AbilityDurationPercent => abilityDuration;
	internal float BonusCharges => bonusCharges;
	internal float ChargeIntervalReduction => chargeInterval;
	internal float ChargedCooldownReduction => chargedCooldown;
	internal float TechLifestealPercent => techLifesteal;
	internal float TechDamagePercent => techDamage;

	/// <summary>
	/// Fixed seconds off the innate parry's cooldown while Melee Rebuttal is held: its
	/// ParryCooldownReduction is a MODIFIER_VALUE_PARRY_COOLDOWN_REDUCTION_FIXED the item auto-registers on
	/// modifier_rebuttal_watcher, and the parry reads it on its press.
	/// </summary>
	internal float ParryCooldownReduction => parryCooldown;

	// Unstoppable's window, and Return Fire's: both answer a hit rather than a stat.
	private float controlImmuneUntil;
	private float reflectUntil, reflectBullet, reflectSpirit;
	private float outgoingPenalty;

	// Goose Egg's BonusGoldPerMinute: the egg pays while it is carried, one minute's worth at a time.
	private float goldPerMinute;
	private float nextGoldAt;

	/// <summary>Item cooldown reduction the store's recalculation folds in, in percent (Transcendent Cooldown).</summary>
	internal float ItemCooldownReduction { get; set; }

	/// <summary>Health per second while the no-damage conditionals run, before the hero's heal amp.</summary>
	internal float NoDamageRegen( float maxHealth )
	{
		if ( maxHealth <= 0f ) return 0f;
		float rate = 0f;
		foreach ( var conditional in conditionals.Values )
			if ( conditional.Kind == ConditionKind.NoDamageRegen && conditional.Active )
				rate += conditional.RegenPercent * maxHealth * .01f;
		return rate;
	}

	/// <summary>The live conditional, buff and kill-stack totals for this gear recalculation.</summary>
	internal void Contribute( ref Contribution sums )
	{
		foreach ( var conditional in conditionals.Values )
		{
			if ( !conditional.Active ) continue;
			foreach ( var stat in conditional.Stats )
				Add( ref sums, stat.Kind, stat.Value );
		}
		foreach ( var buff in buffs )
		{
			if ( Time.Now >= buff.Until ) continue;
			Add( ref sums, buff.Kind, buff.Value );
		}
		foreach ( var stacks in killStacks.Values )
			if ( stacks.Count > 0 )
			{
				sums.Clip += stacks.ClipPer * stacks.Count;
				sums.FireRate += stacks.RatePer * stacks.Count;
			}
		// Ballistic Enchantment's weapon damage per unique hit, while its window runs.
		foreach ( var ability in abilityProcs.Values )
			if ( ability.Stacks > 0 && Time.Now < ability.StacksUntil )
				sums.Damage += ability.Stacks * ability.WeaponPowerPerStack;
		// An item that lowers its holder's own damage (Goose Egg's OutgoingDamagePenaltyPercent) is a stat too.
		sums.AllDamage += outgoingPenalty;
	}

	private void Add( ref Contribution sums, StatKind kind, float value )
	{
		switch ( kind )
		{
			case StatKind.Damage: sums.Damage += value; break;
			case StatKind.FireRate: sums.FireRate += value; break;
			case StatKind.MoveSpeed: sums.MoveSpeed += value; break;
			case StatKind.Sprint: sums.Sprint += value; break;
			case StatKind.Spirit: sums.Spirit += value; break;
			case StatKind.Cooldown: sums.Cooldown += value; break;
			case StatKind.Clip: sums.Clip += value; break;
			case StatKind.ClipPercent: sums.ClipPercent += value; break;
			case StatKind.Health: sums.Health += value; break;
			case StatKind.BulletResist: sums.BulletResist += value; break;
			case StatKind.TechResist: sums.TechResist += value; break;
			case StatKind.MeleeDamage: sums.MeleeDamage += value; break;
			case StatKind.Lifesteal: sums.Lifesteal += value; break;
			case StatKind.Reload: sums.Reload += value; break;
			case StatKind.AllDamage: sums.AllDamage += value; break;
			case StatKind.MeleeResist: sums.MeleeResist += value; break;
			case StatKind.StatusResist: sums.StatusResist += value; break;
			case StatKind.SlowResist: sums.SlowResist += value; break;
			case StatKind.MoveShootPenalty: sums.MoveShootPenalty += value; break;
		}
	}

	/// <summary>
	/// A weapon hit by the pawn's own hand: the bullet volley and the melee strike report here, and the items'
	/// on-hit procs answer. Only living enemy units proc - props, balls, allies and corpses don't, and ability
	/// or area damage stays out of it (the game's proc items are weapon mods).
	/// </summary>
	public static void NotifyHit( GameObject attacker, GameObject victim, float damage, bool melee, bool headshot = false, float distance = 0f )
	{
		if ( !Networking.IsHost || !attacker.IsValid() || !victim.IsValid() || damage <= 0f ) return;
		if ( attacker.GetComponentInParent<DeadlockItemActives>() is not { } actives || !actives.IsValid() ) return;
		if ( victim.GetComponentInParent<DeadlockHero>() is not { Active: true } &&
			victim.GetComponentInParent<BaseNpc>() is not { Health: > 0 } ) return;
		actives.ApplyProcs( victim, damage, melee, distance );
		actives.ApplyTriggers( victim, melee, headshot, distance );
	}

	// The items whose conditional stats wait on a weapon hit: a head box, a bullet that found a hero, or a hit
	// inside the watcher's own close range.
	private void ApplyTriggers( GameObject victim, bool melee, bool headshot, float distance )
	{
		foreach ( var trigger in triggers.Values )
		{
			switch ( trigger.Kind )
			{
				case TriggerKind.Headshot:
					if ( !headshot || !HitsHero( victim ) ) continue;
					break;
				case TriggerKind.BulletHit:
					if ( melee || !HitsHero( victim ) ) continue;
					break;
				case TriggerKind.CloseRange:
					if ( melee || distance <= 0f || distance > trigger.Reach || !IsFoe( victim ) ) continue;
					break;
				default:
					continue;
			}
			GrantTimed( trigger.Key );
			if ( trigger.Kind != TriggerKind.Headshot ) continue;
			if ( trigger.BonusDamage > 0f ) Hit( victim, trigger.BonusDamage, "bullet" );
			if ( trigger.HealPercent > 0f && hero.IsValid() ) hero.Heal( hero.MaxHealth * trigger.HealPercent * .01f * HealAmp );
		}
	}

	// A victim the game counts as an enemy hero: the practice target answers as one in the hideout, the way it
	// answers every class an item's data names.
	private bool HitsHero( GameObject victim )
		=> victim.GetComponentInParent<DeadlockPracticeTarget>() is not null ||
			(victim.GetComponentInParent<DeadlockHero>() is { Active: true } && IsFoe( victim ));

	/// <summary>
	/// Marks an item's own damage, so the ability-driven passives don't answer it: Mystic Reverb's echo would
	/// otherwise echo itself forever, and a boot's area damage would arm Spirit Burn as if it were a cast.
	/// </summary>
	internal const string SecondaryTag = "itemSecondary";

	/// <summary>The light-melee cooldown multiplier the pawn's melee items carry (the boxing glove's drawback).</summary>
	public static float LightMeleeCooldownMult( GameObject pawn )
		=> pawn.IsValid() && pawn.GetComponentInParent<DeadlockItemActives>() is { } actives && actives.IsValid()
			? actives.LightMeleeMult() : 1f;

	private float LightMeleeMult()
	{
		float mult = 1f;
		foreach ( var proc in procs )
			if ( proc.Melee )
				mult = MathF.Max( mult, DeadlockHeroData.AbilityProperty( proc.Data, "LightMeleeCooldownMult", 1f ) );
		return mult;
	}

	/// <summary>Whether a body is an enemy of the hero's side, by the same rule the abilities take.</summary>
	private bool IsFoe( GameObject target )
		=> target.IsValid() && target != GameObject && !GameObject.IsDescendant( target ) &&
			DeadlockLaneRoutes.Hostile( GameObject, target );

	/// <summary>
	/// Whether a hit's victim is one of the classes a passive's own data lets it land on. The hideout's practice
	/// target is the body a player aims at and the mount's stand-in for any unit, so it answers as whichever class
	/// the item names; a real hero or creep answers only as its own.
	/// </summary>
	private static bool Accepts( TargetClass targets, GameObject victim )
	{
		if ( victim.GetComponentInParent<DeadlockPracticeTarget>() is not null ) return true;
		return victim.GetComponentInParent<DeadlockHero>() is { Active: true }
			? (targets & TargetClass.EnemyHero) != 0
			: (targets & TargetClass.EnemyPawn) != 0;
	}

	/// <summary>Whether an ally-targeted active may land on this body: the class its data names, hero or pawn.</summary>
	private static bool AllowsAlly( TargetClass targets, GameObject target )
		=> target.GetComponentInParent<DeadlockHero>() is { Active: true }
			? (targets & TargetClass.AllyHero) != 0
			: (targets & TargetClass.AllyPawn) != 0;

	/// <summary>
	/// Whether a body is on the hero's own side and can take a friendly effect: a live hero or pawn, never the
	/// holder itself (its own buffs are the gear path's).
	/// </summary>
	private bool IsAlly( GameObject target )
		=> target.IsValid() && target != GameObject && !GameObject.IsDescendant( target ) &&
			(target.GetComponentInParent<DeadlockHero>() is { Active: true, Health: > 0 } ||
				target.GetComponentInParent<BaseNpc>() is { Health: > 0 }) && !IsFoe( target );

	/// <summary>
	/// The holder jumped out of a ground dash: Kinetic Sash's buff starts and ends at the next reload, and Arcane
	/// Surge opens the window its next ability reads.
	/// </summary>
	public static void NotifyDashJump( GameObject pawn )
	{
		if ( !Networking.IsHost || !pawn.IsValid() ) return;
		if ( pawn.GetComponentInParent<DeadlockItemActives>() is not { } actives || !actives.IsValid() ) return;
		foreach ( var trigger in actives.triggers.Values )
		{
			if ( trigger.Kind == TriggerKind.DashJump ) actives.GrantTimed( trigger.Key, untilReload: true );
			else if ( trigger.Kind == TriggerKind.DashJumpCast ) trigger.Until = Time.Now + trigger.Window;
		}
	}

	/// <summary>
	/// The holder is casting an ability. Arcane Surge pays the first cast inside the window a dash jump opened and
	/// the window is spent; the gear is recomputed here because the cast reads the raised range, radius, duration
	/// and spirit as it is built. True when a window was spent.
	/// </summary>
	public static bool NotifyAbilityUsed( GameObject pawn )
	{
		if ( !Networking.IsHost || !pawn.IsValid() ) return false;
		if ( pawn.GetComponentInParent<DeadlockItemActives>() is not { } actives || !actives.IsValid() ) return false;
		foreach ( var trigger in actives.triggers.Values )
		{
			if ( trigger.Kind != TriggerKind.DashJumpCast || Time.Now >= trigger.Until ) continue;
			trigger.Until = 0f;
			actives.GrantTimed( trigger.Key );
			actives.store?.RecalculateGear( pawn );
			return true;
		}
		return false;
	}

	/// <summary>The holder began a reload, which is what ends Kinetic Sash's buff whatever its window had left.</summary>
	public static void NotifyReload( GameObject pawn )
	{
		if ( !Networking.IsHost || !pawn.IsValid() ) return;
		if ( pawn.GetComponentInParent<DeadlockItemActives>() is not { } actives || !actives.IsValid() ) return;
		if ( actives.buffs.RemoveAll( buff => buff.UntilReload ) > 0 ) actives.dirty = true;
		foreach ( var trigger in actives.triggers.Values )
			if ( trigger.Kind == TriggerKind.ActiveReload ) trigger.Announced = false;
	}

	/// <summary>
	/// A reload running, <paramref name="progress"/> of the way through. Active Reload's indicator sounds its own
	/// m_strWindowEnteredSound as the reload passes into the highlighted section, once per reload.
	/// </summary>
	public static void NotifyReloadProgress( GameObject pawn, float progress )
	{
		if ( !Networking.IsHost || !pawn.IsValid() ) return;
		if ( pawn.GetComponentInParent<DeadlockItemActives>() is not { } actives || !actives.IsValid() ) return;
		foreach ( var trigger in actives.triggers.Values )
		{
			if ( trigger.Kind != TriggerKind.ActiveReload || trigger.Announced || Time.Now < trigger.ReadyAt ||
				progress < ActiveReloadWindowStart ) continue;
			trigger.Announced = true;
			DeadlockMapAudio.PlayEvent( trigger.Data.GetStringProperty( "m_strWindowEnteredSound" ), actives.GameObject, actives.WorldPosition );
		}
	}

	/// <summary>
	/// A parry caught a strike. Melee Rebuttal's buff follows the parry its description names: a hero's melee
	/// caught by the parrier's own window. The catch also heals the parried damage and returns it to the striker,
	/// at the item's own ParrySuccessHealPercentage share.
	/// </summary>
	public static void NotifyParried( GameObject parrier, GameObject attacker, bool melee, float damage )
	{
		if ( !Networking.IsHost || !melee || !parrier.IsValid() || !attacker.IsValid() ) return;
		if ( parrier.GetComponentInParent<DeadlockItemActives>() is not { } actives || !actives.IsValid() ) return;
		if ( attacker.GetComponentInParent<DeadlockHero>() is not { Active: true } || !actives.IsFoe( attacker ) ) return;
		foreach ( var trigger in actives.triggers.Values )
		{
			if ( trigger.Kind != TriggerKind.Parried ) continue;
			actives.GrantTimed( trigger.Key );
			if ( damage <= 0f || trigger.Share <= 0f ) continue;
			var parried = damage * trigger.Share * .01f;
			if ( actives.hero.IsValid() ) actives.hero.Heal( parried * actives.HealAmp );
			actives.Hit( attacker, parried, "melee" );
		}
	}

	/// <summary>
	/// A hero's step crossed a cosmic veil. Veil Walker's moment: the invisibility the item's own modifier starts, the
	/// heal it pays on the crossing and the move speed that rides them, no more often than its AbilityCooldown.
	/// </summary>
	public static void NotifyVeilCrossed( GameObject pawn )
	{
		if ( !Networking.IsHost || !pawn.IsValid() ) return;
		if ( pawn.GetComponentInParent<DeadlockItemActives>() is not { } actives || !actives.IsValid() ) return;
		foreach ( var trigger in actives.triggers.Values )
		{
			if ( trigger.Kind != TriggerKind.Veil || Time.Now < trigger.ReadyAt ) continue;
			trigger.ReadyAt = Time.Now + trigger.Cooldown;
			actives.GrantTimed( trigger.Key );
			if ( !actives.hero.IsValid() ) continue;

			var data = trigger.Data;
			// The intrinsic carries the invisibility as a nested modifier, the way the item's own watcher names it.
			var invisibility = data.GetArray( "m_AutoIntrinsicModifiers" )?.FirstOrDefault()?.GetSubCollection( "m_InvisModifier" );
			actives.hero.BeginStealth( trigger.Window,
				DeadlockHeroData.AbilityProperty( data, "SpottedRadius", 0f ),
				DeadlockHeroData.AbilityProperty( data, "InvisFadeToDuration", 0f ),
				DeadlockHeroData.AbilityProperty( data, "RevealOnDamageDuration", 0f ),
				DeadlockHeroData.AbilityProperty( data, "RevealOnSpottedDuration", 0f ),
				DeadlockHeroData.AbilitySpeed( data, "InvisMoveSpeedMod" ),
				invisibility?.GetStringProperty( "m_strParticleEffect" ) );

			var heal = DeadlockHeroData.AbilityProperty( data, "HealOnVeil", 0f );
			if ( heal > 0f ) actives.hero.Heal( heal * actives.HealAmp );
		}
	}

	// Active Reload's highlighted section opens halfway through the reload. The game draws the section in client code
	// and no shipped key places it, so the share is the mount's own; m_flGraceTime 0.3 is the item's width for it.
	private const float ActiveReloadWindowStart = .5f;

	/// <summary>
	/// A reload press while the holder's reload is already running, <paramref name="progress"/> of the way through a
	/// reload of <paramref name="length"/> seconds. Active Reload's test: a press inside the highlighted section
	/// finishes the reload now and grants the item's stats for its AbilityDuration, and a press outside it spends the
	/// same cooldown. True when the press was inside.
	/// </summary>
	public static bool NotifyReloadPressed( GameObject pawn, float progress, float length )
	{
		if ( !Networking.IsHost || !pawn.IsValid() ) return false;
		if ( pawn.GetComponentInParent<DeadlockItemActives>() is not { } actives || !actives.IsValid() ) return false;
		foreach ( var trigger in actives.triggers.Values )
		{
			if ( trigger.Kind != TriggerKind.ActiveReload || Time.Now < trigger.ReadyAt ) continue;
			trigger.ReadyAt = Time.Now + trigger.Cooldown;
			var inside = length > 0f && progress >= ActiveReloadWindowStart &&
				progress <= ActiveReloadWindowStart + trigger.Grace / length;
			if ( inside ) actives.GrantTimed( trigger.Key );
			DeadlockMapAudio.PlayEvent( trigger.Data.GetStringProperty( inside ? "m_strSuccessSound" : "m_strFailureSound" ), actives.GameObject, actives.WorldPosition );
			return inside;
		}
		return false;
	}

	/// <summary>Whether the pawn is inside Unstoppable's window, where a hold lands without taking effect.</summary>
	public static bool ControlsImmune( GameObject pawn )
		=> pawn.IsValid() && pawn.GetComponentInParent<DeadlockItemActives>() is { } actives && actives.IsValid() &&
			Time.Now < actives.controlImmuneUntil;

	/// <summary>
	/// The ability damage a pawn dealt to a hero, reported from the victim's intake. The spirit passives answer it:
	/// Mystic Reverb echoes a share of it, Mystic Burst adds its charged hit, Spirit Burn arms on the total within
	/// its window, Ballistic Enchantment banks its stack, and every tech-lifesteal item pays the caster back.
	/// </summary>
	public static void OnAbilityHit( GameObject attacker, GameObject victim, float damage )
	{
		if ( !Networking.IsHost || !attacker.IsValid() || !victim.IsValid() || damage <= 0f ) return;
		if ( attacker.GetComponentInParent<DeadlockItemActives>() is not { } actives || !actives.IsValid() ) return;
		actives.AbilityHit( victim, damage );
	}

	/// <summary>
	/// A hero took a hit: Return Fire's window answers the attacker with a share of it. The share is the item's own
	/// BulletDamageReflectedPct for a bullet and SpiritDamageReflectedPct for a spirit or ability hit.
	/// </summary>
	public static void OnHeroDamaged( GameObject victim, GameObject attacker, float damage, bool spirit )
	{
		if ( !Networking.IsHost || !victim.IsValid() || !attacker.IsValid() || damage <= 0f ) return;
		if ( victim.GetComponentInParent<DeadlockItemActives>() is not { } actives || !actives.IsValid() ) return;
		actives.Reflect( attacker, damage, spirit );
	}

	private void Reflect( GameObject attacker, float damage, bool spirit )
	{
		if ( Time.Now >= reflectUntil || !attacker.IsValid() || attacker == GameObject ) return;
		var percent = spirit ? reflectSpirit : reflectBullet;
		var back = damage * percent * .01f;
		if ( back <= 0f || !IsFoe( attacker ) ) return;
		Hit( attacker, back );
	}

	/// <summary>
	/// A hero died: whatever the victim stacked is gone, a hero killer banks a stack of their own, and the
	/// kill feed and scoreboard hear about it. Called from the hero's death path before the orb routing, so
	/// free play and postgame kills count alike. A self-kill banks nothing.
	/// </summary>
	public static void OnHeroKilled( GameObject victim, GameObject killer )
	{
		if ( !Networking.IsHost || !victim.IsValid() ) return;
		if ( victim.GetComponentInParent<DeadlockItemActives>() is { } fallen && fallen.IsValid() )
			fallen.LoseKillStacks();
		if ( killer.IsValid() && killer != victim &&
			killer.GetComponentInParent<DeadlockItemActives>() is { } killer_actives && killer_actives.IsValid() )
			killer_actives.GainKillStack();
		DeadlockHudFeed.HeroDeath( victim, killer, Time.Now );
	}

	/// <summary>
	/// The ability damage a pawn took from this hero, which only the scene event reports: a hero's own intake hands
	/// its ability damage to <see cref="OnAbilityHit"/> itself, but a trooper publishes the hit through the scene and
	/// nothing else turns it into the spirit passives' answer.
	/// </summary>
	void Component.IDamageable.IEvents.OnDamaged( Component.IDamageable.DamageEvent e )
	{
		if ( !Networking.IsHost || !hero.IsValid() || e.Instigator != GameObject ) return;
		var info = e.DamageInfo;
		if ( info is null || e.AcceptedDamage <= 0f || !info.Tags.Has( "ability" ) || info.Tags.Has( SecondaryTag ) ) return;
		// The hero's own intake already reported its hits; a pawn's are the ones only this listener sees.
		if ( e.Victim is not GameObject victim || !victim.IsValid() ) return;
		if ( victim.GetComponentInParent<DeadlockHero>() is not null ) return;
		AbilityHit( victim, e.AcceptedDamage );
	}

	void Component.IDamageable.IEvents.OnDamaging( Component.IDamageable.DamageEvent e ) { }
	void Component.IDamageable.IEvents.OnDying( Component.IDamageable.DyingEvent e ) { }
	void Component.IDamageable.IEvents.OnDied( Component.IDamageable.DeathEvent e ) { }

	private void ApplyProcs( GameObject victim, float damage, bool melee, float distance )
	{
		// Ballistic Enchantment banks its stack off the weapon hit itself: WeaponPowerPerStack is weapon damage
		// per unique hit, not a share of an ability's damage.
		BankWeaponStacks( victim );

		foreach ( var proc in procs )
		{
			if ( proc.Melee != melee ) continue;
			if ( !IsFoe( victim ) ) continue;
			if ( !Accepts( proc.Targets, victim ) ) continue;
			// A close-range proc lands inside its own ProcRadius and nowhere else, the reach its watcher names.
			if ( proc.Reach > 0f && (distance <= 0f || distance > proc.Reach) ) continue;
			// The same hit reported twice in one frame leaves one proc.
			if ( proc.LastVictim == victim && proc.LastFireAt == Time.Now ) continue;
			proc.LastVictim = victim;
			proc.LastFireAt = Time.Now;
			GrantTimed( proc.Key );
			if ( proc.SpiritDamage > 0f )
				Hit( victim, proc.SpiritDamage + Spirit * proc.SpiritScale );
			if ( proc.SlowPercent > 0f && proc.SlowDuration > 0f )
				DeadlockStatus.Apply( victim, new DeadlockStatusSpec
				{
					Attacker = GameObject,
					Name = proc.Key,
					Duration = proc.SlowDuration,
					SlowPercent = proc.SlowPercent,
				} );
			// One wound carries the shred and the spirit damage a close-range item opens with the same window.
			if ( (proc.DamageTakenPercent > 0f || proc.Dps > 0f) && proc.SlowDuration > 0f )
				DeadlockStatus.Apply( victim, new DeadlockStatusSpec
				{
					Attacker = GameObject,
					Name = proc.Key + "_wound",
					Duration = proc.SlowDuration,
					DamageTakenPercent = proc.DamageTakenPercent,
					DamagePerSecond = proc.Dps > 0f ? proc.Dps + Spirit * proc.DpsScale : 0f,
					TickInterval = proc.TickRate > 0f ? MathF.Max( .05f, proc.TickRate ) : .5f,
				} );
			if ( proc.FireRateSlow > 0f && proc.SlowDuration > 0f )
				DeadlockStatus.Apply( victim, new DeadlockStatusSpec
				{
					Attacker = GameObject,
					Name = proc.Key + "_fire_rate",
					Duration = proc.SlowDuration,
					FireRatePercent = -proc.FireRateSlow,
				} );
			if ( proc.DashReduction < 0f && proc.SlowDuration > 0f )
				DeadlockStatus.Apply( victim, new DeadlockStatusSpec
				{
					Attacker = GameObject,
					Name = proc.Key + "_dash",
					Duration = proc.SlowDuration,
					DashScalePercent = proc.DashReduction,
				} );
			if ( proc.DamageDealtPenalty < 0f && proc.SlowDuration > 0f )
				DeadlockStatus.Apply( victim, new DeadlockStatusSpec
				{
					Attacker = GameObject,
					Name = proc.Key + "_damage_dealt",
					Duration = proc.SlowDuration,
					DamageDealtPercent = proc.DamageDealtPenalty,
				} );
			if ( (proc.HealAmpReceive < 0f || proc.HealAmpRegen < 0f) && proc.SlowDuration > 0f )
				DeadlockStatus.Apply( victim, new DeadlockStatusSpec
				{
					Attacker = GameObject,
					Name = proc.Key + "_healing",
					Duration = proc.SlowDuration,
					HealAmpReceivePercent = proc.HealAmpReceive,
					HealAmpRegenPercent = proc.HealAmpRegen,
				} );
			// Spirit Snatch's melee steals the victim's spirit as well as its tech armor.
			if ( proc.TechPowerPenalty < 0f && proc.SlowDuration > 0f )
				DeadlockStatus.Apply( victim, new DeadlockStatusSpec
				{
					Attacker = GameObject,
					Name = proc.Key + "_spirit",
					Duration = proc.SlowDuration,
					TechPowerPercent = proc.TechPowerPenalty,
				} );
			if ( proc.DotPercent > 0f && proc.DotDuration > 0f )
				Bleed( victim, proc );
			if ( proc.ChainChance > 0f && proc.ChainCount > 0f && proc.ChainRadius > 0f && Time.Now >= proc.ChainReadyAt &&
				Game.Random.Float( 0f, 100f ) < proc.ChainChance )
			{
				proc.ChainReadyAt = Time.Now + MathF.Max( .05f, proc.ChainCooldown );
				Shock( victim, proc.ChainRadius, (int)proc.ChainCount,
					proc.ChainDamage + Spirit * proc.ChainScale, proc.Key );
			}
			if ( !hero.IsValid() ) continue;

			// The game heals lifesteal as a flat amount plus a share of the hit, both spirit-scaled, and
			// pays only its NonHeroHealPct fraction of the whole against non-heroes.
			float healed = 0f;
			if ( proc.HealFlat > 0f )
				healed += proc.HealFlat + Spirit * proc.HealFlatScale;
			if ( proc.HealPct > 0f )
				healed += damage * (proc.HealPct + Spirit * proc.HealPctScale) * .01f;
			if ( healed <= 0f ) continue;
			if ( victim.GetComponentInParent<DeadlockHero>() is not { Active: true } )
				healed *= proc.NonHeroHealPct * .01f;
			hero.Heal( healed * HealAmp );
		}
	}

	/// <summary>
	/// Toxic Bullets' bleed: DotHealthPercent of the victim's maximum health a second for DotDuration, the game's
	/// TickRate apart, at DotMultiplerTroopers of it against anything that isn't a hero.
	/// </summary>
	private void Bleed( GameObject victim, Proc proc )
	{
		var fraction = (proc.DotPercent + Spirit * proc.DotScale) * .01f;
		if ( fraction <= 0f ) return;
		var pool = victim.GetComponentInParent<DeadlockHero>() is { Active: true, MaxHealth: > 0 } target
			? target.MaxHealth
			: victim.GetComponentInParent<BaseNpc>() is { MaxHealth: > 0 } unit ? unit.MaxHealth : 0f;
		if ( pool <= 0f ) return;
		var perSecond = pool * fraction;
		if ( victim.GetComponentInParent<DeadlockHero>() is not { Active: true } )
			perSecond *= proc.DotNonHeroPct * .01f;
		DeadlockStatus.Apply( victim, new DeadlockStatusSpec
		{
			Attacker = GameObject,
			Name = proc.Key,
			Duration = proc.DotDuration,
			DamagePerSecond = perSecond,
			TickInterval = MathF.Max( .05f, proc.DotTick ),
			HealAmpReceivePercent = proc.HealAmpReceive,
			HealAmpRegenPercent = proc.HealAmpRegen,
		} );
	}

	/// <summary>
	/// Tesla Bullets' shock, and Capacitor's chain: the hit body takes the damage, then the charge jumps to the
	/// nearest enemy within <paramref name="radius"/> of each body it reached, up to <paramref name="count"/> jumps.
	/// </summary>
	private void Shock( GameObject first, float radius, int count, float damage, string key )
	{
		if ( !first.IsValid() || damage <= 0f ) return;
		var reached = new List<GameObject> { first };
		var seen = new HashSet<GameObject> { first };
		Hit( first, damage );
		for ( var jump = 0; jump < count; jump++ )
		{
			GameObject next = null;
			var nearest = radius * radius;
			foreach ( var candidate in Scene.FindInPhysics( new Sphere( reached[^1].WorldPosition, radius ) ) )
			{
				if ( !candidate.IsValid() || seen.Contains( candidate ) || GameObject.IsDescendant( candidate ) ) continue;
				if ( candidate.GetComponentInParent<Component.IDamageable>() is null || !IsFoe( candidate ) ) continue;
				var distance = candidate.WorldPosition.DistanceSquared( reached[^1].WorldPosition );
				if ( distance > nearest ) continue;
				nearest = distance;
				next = candidate;
			}
			if ( !next.IsValid() ) return;
			seen.Add( next );
			reached.Add( next );
			Hit( next, damage );
		}
	}

	/// <summary>
	/// One ability hit on a hero, from the victim's intake: the spirit passives answer it here. Each answers with
	/// its own item's numbers, and none of them fires on the echo or the burn it caused (those arrive tagged
	/// <c>ability</c> but are delivered by <see cref="Hit"/>, which is why the echo is scheduled rather than called).
	/// </summary>
	private void AbilityHit( GameObject victim, float damage )
	{
		foreach ( var ability in abilityProcs.Values )
		{
			if ( ability.EchoPercent > 0f && damage >= ability.EchoMinimum )
				echoes.Add( new Echo
				{
					Key = ability.Key,
					Attacker = GameObject,
					Point = victim.WorldPosition,
					Damage = damage * ability.EchoPercent * .01f * (1f + TechDamagePercent * .01f),
					Radius = ability.EchoRadius,
					Slow = ability.EchoSlow,
					SlowDuration = ability.EchoSlowDuration,
					At = Time.Now + MathF.Max( 0f, ability.EchoDelay ),
				} );

			// Mystic Burst: an ability hit of at least MinimumDamage deals Damage more, at the share of it the
			// time since the last one has charged up (AbilityChargeUpTime for the whole of it).
			if ( ability.BurstDamage > 0f && damage >= ability.BurstMinimum )
			{
				var charged = ability.BurstChargeTime <= 0f ? 1f
					: Math.Clamp( (Time.Now - ability.BurstLast) / ability.BurstChargeTime, 0f, 1f );
				ability.BurstLast = Time.Now;
				if ( charged > 0f ) Hit( victim, ability.BurstDamage * charged );
			}

			if ( ability.BurnThreshold > 0f )
				Burn( ability, victim, damage );
		}

		// Tech lifesteal (Mystic Reverb's AbilityLifestealPercentHero, Infuser and the Spirit Lifesteal chain): the
		// caster takes back its own percent of the ability damage it lands, converted at its own effectiveness
		// (EHeroSpiritLifestealEffectiveness, the Ratking's 0.75).
		if ( hero.IsValid() && TechLifestealPercent > 0f )
			hero.Heal( damage * TechLifestealPercent * .01f * HealAmp * (hero.Data?.SpiritLifestealEffectiveness ?? 1f) );
	}

	/// <summary>
	/// Ballistic Enchantment's stack: WeaponPowerPerStack of weapon damage per unique victim its weapon hits,
	/// capped at NonHeroStackLimit outside heroes, holding for the item's own window.
	/// </summary>
	private void BankWeaponStacks( GameObject victim )
	{
		foreach ( var ability in abilityProcs.Values )
		{
			if ( ability.WeaponPowerPerStack <= 0f || !ability.Hit.Add( victim ) ) continue;
			var cap = victim.GetComponentInParent<DeadlockHero>() is { Active: true } ? int.MaxValue : ability.NonHeroStackLimit;
			ability.Stacks = Math.Min( cap, ability.Stacks + 1 );
			ability.StacksUntil = Time.Now + ability.StackDuration;
			dirty = true;
		}
	}


	/// <summary>
	/// Spirit Burn: DamageThreshold of ability damage to one enemy inside DamageThresholdDuration arms an explosion
	/// around it and a burn on it (DPS, reduced healing, DebuffDuration), then ImmunityDuration before it arms again.
	/// </summary>
	private void Burn( AbilityProc ability, GameObject victim, float damage )
	{
		if ( Time.Now < ability.BurnReadyAt ) return;
		if ( ability.BurnWindowStart + ability.BurnWindow < Time.Now )
		{
			ability.BurnWindowStart = Time.Now;
			ability.BurnAccrued = 0f;
		}
		ability.BurnAccrued += damage;
		if ( ability.BurnAccrued < ability.BurnThreshold ) return;
		ability.BurnAccrued = 0f;
		ability.BurnWindowStart = Time.Now;
		ability.BurnReadyAt = Time.Now + ability.BurnImmunity;

		var dps = ability.BurnDps + Spirit * ability.BurnScale;
		// The item's own DamagePctVsNonHeroes: half of it on anything that isn't a hero.
		if ( victim.GetComponentInParent<DeadlockHero>() is not { Active: true } ) dps *= ability.BurnNonHeroPct * .01f;
		DeadlockStatus.Apply( victim, new DeadlockStatusSpec
		{
			Attacker = GameObject,
			Name = ability.Key,
			Duration = ability.BurnDuration,
			DamagePerSecond = dps,
			HealAmpReceivePercent = ability.BurnHealPenalty,
			HealAmpRegenPercent = ability.BurnHealRegenPenalty,
		} );
		if ( ability.BurnExplosion <= 0f || ability.BurnExplosionRadius <= 0f ) return;
		foreach ( var caught in Scene.FindInPhysics( new Sphere( victim.WorldPosition, ability.BurnExplosionRadius ) ) )
		{
			if ( !caught.IsValid() || GameObject.IsDescendant( caught ) || !IsFoe( caught ) ) continue;
			if ( caught.GetComponentInParent<Component.IDamageable>() is null ) continue;
			var amount = ability.BurnExplosion;
			if ( caught.GetComponentInParent<DeadlockHero>() is not { Active: true } ) amount *= ability.BurnNonHeroPct * .01f;
			Hit( caught, amount );
		}
	}

	// Goose Egg's minute: the ledger credits what the egg's own BonusGoldPerMinute names.
	private void TickGold()
	{
		if ( goldPerMinute <= 0f ) return;
		if ( nextGoldAt <= 0f ) { nextGoldAt = Time.Now + 60f; return; }
		if ( Time.Now < nextGoldAt ) return;
		nextGoldAt = Time.Now + 60f;
		store?.AwardGold( GameObject, (int)goldPerMinute );
	}

	private void TickPending()
	{
		if ( pending.Count == 0 ) return;
		for ( var i = pending.Count - 1; i >= 0; i-- )
		{
			if ( Time.Now < pending[i].At ) continue;
			var item = pending[i];
			pending.RemoveAt( i );
			if ( item.Target.IsValid() ) DeadlockStatus.Apply( item.Target, item.Spec );
		}
	}

	private void TickEchoes()
	{
		for ( var i = echoes.Count - 1; i >= 0; i-- )
		{
			var echo = echoes[i];
			if ( Time.Now < echo.At ) continue;
			echoes.RemoveAt( i );
			if ( !echo.Attacker.IsValid() ) continue;
			foreach ( var caught in Scene.FindInPhysics( new Sphere( echo.Point, echo.Radius ) ) )
			{
				if ( !caught.IsValid() || echo.Attacker.IsDescendant( caught ) || !IsFoe( caught ) ) continue;
				if ( caught.GetComponentInParent<Component.IDamageable>() is null ) continue;
				Hit( caught, echo.Damage );
				if ( echo.Slow <= 0f || echo.SlowDuration <= 0f ) continue;
				DeadlockStatus.Apply( caught, new DeadlockStatusSpec
				{
					Attacker = echo.Attacker,
					Name = echo.Key + "_reverb",
					Duration = echo.SlowDuration,
					SlowPercent = echo.Slow,
				} );
			}
		}
	}

	private void GainKillStack()
	{		foreach ( var stacks in killStacks.Values )
		{
			if ( stacks.Count >= stacks.Max ) continue;
			stacks.Count++;
			dirty = true;
			GrantTimed( stacks.Key );
		}
	}

	private void LoseKillStacks()
	{
		foreach ( var stacks in killStacks.Values )
		{
			if ( stacks.Count == 0 ) continue;
			stacks.Count = 0;
			dirty = true;
		}
	}

	// Healing Amp (Cast) scales every heal these items hand out, the game's HealAmpCastPercent.
	private float HealAmp => 1f + (hero.IsValid() ? hero.GearHealAmpCast : 0f) * .01f;

	/// <summary>
	/// Fires the index-th registered active (the order the items were equipped). False leaves the cooldown alone:
	/// no such index, still cooling down, or an effect this mount cannot carry out.
	/// </summary>
	public bool Use( int index )
	{
		if ( !Networking.IsHost || !hero.IsValid() || index < 0 || index >= activeOrder.Count ) return false;
		var entry = activeOrder[index];
		if ( Time.Now < entry.ReadyAt ) return false;

		// The same movement silence the hero's own casts answer to: an item whose entry declares a movement ability
		// (the rocket boots, the warp stone) is held, and every other active still fires.
		if ( DeadlockStatus.IsMovementSilenced( hero.GameObject ) && DeadlockHeroData.IsMovementAbility( entry.Data ) )
			return false;

		// A toggle answers again while it runs: the press that turns it off is not a new cast.
		var wasOn = toggled.Contains( entry.Key );
		if ( Toggle( entry ) )
		{
			// The line is keyed off the cast, so the press that ends a toggle says nothing.
			if ( !wasOn ) DeadlockVoice.Item( hero, entry.Key );
			return true;
		}

		// An item that names a cast time (Healing Nova's 0.25 s, the stimpak's 0.2 s) puts its cooldown on the
		// press and lands the effect when the cast finishes; one with none fires on the press.
		float delay = DeadlockHeroData.AbilityProperty( entry.Data, "AbilityCastDelay", 0f );
		float ready = entry.ReadyAt;

		// Item cooldowns stand on their own: the game types item cooldown reduction apart from ability CDR and only
		// Transcendent Cooldown carries it. Fast cooldowns (the practice button) shorten these with the rest.
		entry.ReadyAt = hero.FastCooldowns ? 0f
			: Time.Now + entry.Cooldown * (1f - Math.Clamp( ItemCooldownReduction, -100, 90 ) * .01f);
		dirty = true;
		if ( delay > 0f )
			casts.Add( new Cast { Entry = entry, At = Time.Now + delay, Restore = ready } );
		else if ( !Fire( entry ) )
		{
			entry.ReadyAt = ready;
			return false;
		}
		else GrantTimed( entry.Key );

		// The line plays on the press, where the game's ConceptAbilityCast rule fires it.
		DeadlockVoice.Item( hero, entry.Key );
		return true;
	}

	// Each shape reads only the item's own VData, so the first one whose fields are all present is the item's
	// effect; a shape whose fields are absent leaves the cooldown alone and the next one answers.
	private bool Fire( ActiveEntry entry )
		=> UseBarrier( entry ) || UseHeal( entry ) || UseBlast( entry ) || UseArea( entry ) || UseSacrifice( entry ) ||
			UseRoot( entry ) || UseResist( entry ) || UseTarget( entry ) || UseChain( entry ) || UseReflect( entry ) ||
			UseImmunity( entry ) || UseReset( entry ) || UseSplitShot( entry ) || UseFlight( entry ) ||
			UseStealth( entry ) || UseBuff( entry ) || UseRefresh( entry ) || UseGold( entry );

	private void TickCasts()
	{
		for ( var i = casts.Count - 1; i >= 0; i-- )
		{
			if ( Time.Now < casts[i].At ) continue;
			var cast = casts[i];
			casts.RemoveAt( i );
			// A cast whose item was sold or whose holder died mid-cast lands nothing; the cooldown stands, as it
			// does in the game when a cast is interrupted. An unimplemented effect hands the cooldown back.
			if ( hero.KnockedOut ) continue;
			if ( !Fire( cast.Entry ) ) cast.Entry.ReadyAt = cast.Restore;
			else GrantTimed( cast.Entry.Key );
		}
	}

	// The durations an active names, in the order the game's own modifiers read them.
	private static float Duration( KVObject data )
	{
		float duration = DeadlockHeroData.AbilityProperty( data, "AbilityDuration", 0f );
		if ( duration <= 0f ) duration = DeadlockHeroData.AbilityProperty( data, "BuffDuration", 0f );
		if ( duration <= 0f ) duration = DeadlockHeroData.AbilityProperty( data, "CasterBuffDuration", 0f );
		if ( duration <= 0f ) duration = DeadlockHeroData.AbilityProperty( data, "BarrierDuration", 0f );
		return duration;
	}

	private bool UseBarrier( ActiveEntry entry )
	{
		var amount = BarrierAmount( entry.Data );
		if ( amount <= 0f ) return false;
		var duration = DeadlockHeroData.AbilityProperty( entry.Data, "BarrierDuration", 0f );
		if ( duration <= 0f ) duration = Duration( entry.Data );
		if ( duration <= 0f ) duration = 3f;

		// Divine Barrier and Guardian Ward are cast on an ally hero; the holder takes the pool only when its own
		// data allows a self cast and no ally is under the reticle.
		var targets = TargetsOf( entry.Data );
		if ( AllyOnly( targets ) ) return UseAlly( entry, targets );
		hero.AddBarrier( amount, duration );
		return true;
	}

	/// <summary>An active whose own target data names only the holder's side: an ally buff, never a debuff.</summary>
	private static bool AllyOnly( TargetClass targets )
		=> (targets & (TargetClass.AllyHero | TargetClass.AllyPawn)) != 0 &&
			(targets & (TargetClass.EnemyHero | TargetClass.EnemyPawn)) == 0;

	private static float BarrierAmount( KVObject data )
	{
		float amount = DeadlockHeroData.AbilityProperty( data, "CombatBarrier", 0f );
		if ( amount <= 0f ) amount = DeadlockHeroData.AbilityProperty( data, "GuardianWardCombatBarrier", 0f );
		if ( amount <= 0f ) amount = DeadlockHeroData.AbilityProperty( data, "VexBarrierCombatBarrier", 0f );
		return amount;
	}

	/// <summary>
	/// Healing Rite, Health Stimpak, Rescue Beam, Restorative Locket and Health Nova: TotalHealthRegen over
	/// RegenDuration, spirit-scaled the cast way, as a status so the status host ticks the healing. HealOnActivate
	/// and HealPercentAmount heal at once (a share of the target's own health), HealPerStack adds the locket's
	/// charge. An item whose own data names an ally lands on the ally the reticle finds; one with an AuraRadius
	/// (Health Nova) heals every friendly hero and pawn inside it, which is what its target types name; everything
	/// else is the holder's own rite.
	/// </summary>
	private bool UseHeal( ActiveEntry entry )
	{
		var data = entry.Data;
		var targets = TargetsOf( data );
		var total = DeadlockHeroData.AbilityProperty( data, "TotalHealthRegen", 0f ) + Spirit * StatScale( data, "TotalHealthRegen" );
		var instant = DeadlockHeroData.AbilityProperty( data, "HealOnActivate", 0f ) +
			DeadlockHeroData.AbilityProperty( data, "HealPerStack", 0f ) + Spirit * StatScale( data, "HealPerStack" ) +
			DeadlockHeroData.AbilityProperty( data, "HealPercentAmount", 0f );
		// A heal with a cast range is a unit cast: the ally under the reticle takes it. An aura cast is the
		// holder's own, and an item that heals nothing here (Discord) is another shape's.
		if ( (instant > 0f || total > 0f) && AllyOnly( targets ) &&
			DeadlockHeroData.AbilityProperty( data, "AbilityCastRange", 0f ) > 0f )
			return UseAlly( entry, targets );

		var duration = DeadlockHeroData.AbilityProperty( data, "RegenDuration", 0f );
		var percent = DeadlockHeroData.AbilityProperty( data, "HealPercentAmount", 0f );
		if ( percent > 0f ) instant += hero.MaxHealth * percent * .01f;
		if ( instant <= 0f && (duration <= 0f || total <= 0f) ) return false;

		if ( instant > 0f ) hero.Heal( instant * HealAmp );
		if ( duration > 0f && total > 0f ) ApplyHoT( GameObject, entry.Key, total * HealAmp, duration );

		var sprint = DeadlockHeroData.AbilityProperty( data, "BonusSprintSpeed", 0f );
		if ( sprint > 0f && duration > 0f ) StartBuff( entry.Key, StatKind.Sprint, sprint, duration );

		// The aura reaches the friendly units the item's own target types name, pawns included.
		var radius = DeadlockHeroData.AbilityProperty( data, "AuraRadius", 0f );
		if ( radius > 0f && duration > 0f && total > 0f )
		{
			foreach ( var ally in FriendlyIn( radius ) )
				if ( AllowsAlly( targets, ally ) )
					ApplyHoT( ally, entry.Key, total * HealAmp, duration );
		}
		dirty = true;
		return true;
	}

	/// <summary>Every live friendly hero and pawn within <paramref name="radius"/> of the holder, the holder aside.</summary>
	private IEnumerable<GameObject> FriendlyIn( float radius )
	{
		foreach ( var candidate in Scene.FindInPhysics( new Sphere( WorldPosition, radius ) ) )
			if ( IsAlly( candidate ) && candidate != GameObject && !GameObject.IsDescendant( candidate ) &&
				candidate.WorldPosition.Distance( WorldPosition ) <= radius )
				yield return candidate;
	}

	/// <summary>
	/// Hands an ally-targeted active to the unit its own target data allows: the barrier its active section names,
	/// the heals it carries, and the stats it lists, all on one status so the ally's HUD draws the buff and every
	/// effect lapses with it.
	/// </summary>
	private bool UseAlly( ActiveEntry entry, TargetClass targets )
	{
		var target = UnitTarget( entry.Data, targets );
		return target.IsValid() && ApplyAlly( entry, target );
	}

	private bool ApplyAlly( ActiveEntry entry, GameObject target )
	{
		var data = entry.Data;
		var regen = DeadlockHeroData.AbilityProperty( data, "RegenDuration", 0f );
		var channel = DeadlockHeroData.AbilityProperty( data, "AbilityChannelTime", 0f );
		var duration = Duration( data );
		if ( duration <= 0f ) duration = regen > 0f ? regen : channel;
		duration = MathF.Max( .1f, duration );

		var spec = new DeadlockStatusSpec { Attacker = GameObject, Name = entry.Key, Duration = duration };
		var barrier = BarrierAmount( data );
		if ( barrier > 0f ) spec.Barrier = barrier;

		// What the ally gains while the status runs, from the item's own active section.
		foreach ( var (kind, value) in ActiveStats( data ) )
			switch ( kind )
			{
				case StatKind.FireRate: spec.FireRatePercent += value; break;
				case StatKind.Damage: spec.WeaponDamagePercent += value; break;
				case StatKind.Lifesteal: spec.LifestealPercent += value; break;
				case StatKind.MoveSpeed: spec.MoveSpeed += value; break;
				case StatKind.Sprint: spec.SprintSpeed += value; break;
				case StatKind.TechResist: spec.TechResistPercent += value; break;
				case StatKind.StatusResist: spec.StatusResistPercent += value; break;
			}

		var pool = Pool( target );
		var instant = DeadlockHeroData.AbilityProperty( data, "HealOnActivate", 0f ) +
			DeadlockHeroData.AbilityProperty( data, "HealPerStack", 0f ) + Spirit * StatScale( data, "HealPerStack" );
		var percent = DeadlockHeroData.AbilityProperty( data, "HealPercentAmount", 0f );
		var total = DeadlockHeroData.AbilityProperty( data, "TotalHealthRegen", 0f ) + Spirit * StatScale( data, "TotalHealthRegen" );

		if ( total > 0f && regen > 0f )
			spec.HealPerSecond = total * HealAmp / regen;
		else if ( percent > 0f && channel > 0f )
		{
			// Rescue Beam's share of the target's health comes in over its channel rather than in one beat.
			spec.Duration = MathF.Max( duration, channel );
			spec.HealPerSecond = pool * percent * .01f * HealAmp / channel;
		}
		else if ( percent > 0f )
			instant += pool * percent * .01f;

		if ( instant > 0f ) HealUnit( target, instant * HealAmp );

		var applied = DeadlockStatus.Apply( target, spec );
		dirty = true;
		return applied || instant > 0f;
	}

	/// <summary>A unit's maximum health, hero or pawn, zero when it has none.</summary>
	private static float Pool( GameObject unit )
		=> unit.GetComponentInParent<DeadlockHero>() is { MaxHealth: > 0 } hero ? hero.MaxHealth
			: unit.GetComponentInParent<BaseNpc>() is { MaxHealth: > 0 } npc ? npc.MaxHealth : 0f;

	private static bool HealUnit( GameObject unit, float amount )
	{
		if ( amount <= 0f ) return false;
		if ( unit.GetComponentInParent<DeadlockHero>() is { Health: > 0 } hero ) { hero.Heal( amount ); return true; }
		if ( unit.GetComponentInParent<BaseNpc>() is { Health: > 0 } npc )
		{
			npc.Health = MathF.Min( npc.MaxHealth, npc.Health + amount );
			return true;
		}
		return false;
	}


	private void ApplyHoT( GameObject target, string key, float total, float duration )
	{
		DeadlockStatus.Apply( target, new DeadlockStatusSpec
		{
			Attacker = GameObject,
			Name = key,
			Duration = duration,
			HealPerSecond = total / duration,
		} );
	}

	// Cold Front and Arctic Blast: an expanding blast from the hero, damaging and slowing what it reaches once.
	private bool UseBlast( ActiveEntry entry )
	{
		var data = entry.Data;
		var spread = DeadlockHeroData.AbilityProperty( data, "SpreadDuration", 0f );
		var end = DeadlockHeroData.AbilityProperty( data, "EndRadius", 0f );
		if ( spread <= 0f || end <= 0f ) return false;

		var damage = DeadlockHeroData.AbilityProperty( data, "Damage", 0f );
		if ( damage > 0f ) damage += Spirit * StatScale( data, "Damage" );

		var slowPercent = DeadlockHeroData.AbilityProperty( data, "SlowPercent", 0f );
		if ( slowPercent <= 0f ) slowPercent = DeadlockHeroData.AbilityProperty( data, "MovementSpeedSlow", 0f );
		// Cold Front names no SlowDuration; AbilityDuration is the only length it carries.
		var slowDuration = DeadlockHeroData.AbilityProperty( data, "SlowDuration", 0f );
		if ( slowDuration <= 0f ) slowDuration = DeadlockHeroData.AbilityProperty( data, "AbilityDuration", 0f );

		blasts.Add( new Blast
		{
			Key = entry.Key,
			Attacker = GameObject,
			Origin = WorldPosition,
			Spawned = Time.Now,
			Start = DeadlockHeroData.AbilityProperty( data, "StartRadius", 0f ),
			End = end,
			Spread = spread,
			Damage = damage,
			Height = DeadlockHeroData.AbilityProperty( data, "DamageHeight", 0f ),
			SlowPercent = slowPercent,
			SlowDuration = slowDuration,
		} );
		return true;
	}

	/// <summary>
	/// The area actives: Thermal Detonator's patch of ground that ticks damage on whatever stands in it, and
	/// Discord, which its own target data puts on an ally hero - that ally carries the buff and the aura, and the
	/// enemies inside the aura's radius take the item's share of their own maximum health a second. An ally item
	/// with no share-of-health payload has nothing to burn, so UseBuff hands its stats out instead.
	/// </summary>
	private bool UseArea( ActiveEntry entry )
	{
		var data = entry.Data;
		var radius = DeadlockHeroData.AbilityProperty( data, "Radius", 0f );
		if ( radius <= 0f ) radius = DeadlockHeroData.AbilityProperty( data, "AuraRadius", 0f );
		var tickRate = DeadlockHeroData.AbilityProperty( data, "TickRate", 0f );
		if ( tickRate <= 0f ) tickRate = .5f;
		var targets = TargetsOf( data );

		if ( AllyOnly( targets ) )
		{
			// An ally item carrying no share-of-health payload is a buff, not a ground aura: its active section's
			// stats are the whole of it, and UseBuff is the shape that puts them on the holder and on every
			// friendly unit inside the radius (dps_aura's 35 m). The ones that do carry the payload (Discord)
			// keep the aura that burns whatever stands in it.
			var percent = DeadlockHeroData.AbilityProperty( data, "MaxHealthPercentAsDPS", 0f );
			if ( percent <= 0f ) return UseBuff( entry );
			var ally = UnitTarget( data, targets );
			if ( !ally.IsValid() ) return false;
			ApplyAlly( entry, ally );
			if ( radius > 0f )
				auras.Add( new AllyAura
				{
					Key = entry.Key,
					Attacker = GameObject,
					Centre = ally,
					Radius = radius,
					Percent = percent,
					Scale = StatScale( data, "MaxHealthPercentAsDPS" ),
					Until = Time.Now + MathF.Max( .1f, Duration( data ) ),
					TickRate = tickRate,
				} );
			dirty = true;
			return true;
		}

		var damage = DeadlockHeroData.AbilityProperty( data, "DPS", 0f );
		if ( radius <= 0f || damage <= 0f ) return false;

		areas.Add( new GroundArea
		{
			Key = entry.Key,
			Attacker = GameObject,
			Origin = AreaOrigin( data ),
			Radius = radius,
			DamagePerSecond = damage,
			ResistReduction = Shred( data ),
			Until = Time.Now + MathF.Max( .1f, Duration( data ) ),
			TickRate = tickRate,
			Targets = targets,
		} );
		return true;
	}


	/// <summary>
	/// Cultist Sacrifice: the press consumes the enemy trooper, neutral or minion body its reticle finds inside the
	/// item's own 7 m cast range, pays the holder that body's soul value again at the item's BonusSoulsPct share
	/// (170%), and hands it the buff its active section lists for AbilityDuration (160 s) - BonusHealth,
	/// BaseAttackDamagePercent, and the TechRangeMultiplier/TechRadiusMultiplier pair the ability surface reads.
	/// </summary>
	private bool UseSacrifice( ActiveEntry entry )
	{
		var data = entry.Data;
		var share = DeadlockHeroData.AbilityProperty( data, "BonusSoulsPct", 0f );
		var targets = TargetsOf( data );
		if ( share <= 0f || (targets & TargetClass.EnemyPawn) == 0 ) return false;

		var target = UnitOnAim( data, targets );
		if ( !target.IsValid() ) return false;

		var souls = SoulValue( target );
		Consume( target );
		if ( souls > 0 ) store?.AwardGold( GameObject, (int)MathF.Round( souls * share * .01f ) );

		var duration = Duration( data );
		if ( duration > 0f )
			foreach ( var (kind, name) in SacrificeStats )
			{
				var value = DeadlockHeroData.AbilityProperty( data, name, 0f );
				if ( value != 0f ) StartBuff( entry.Key, kind, value, duration );
			}
		dirty = true;
		return true;
	}

	private static readonly (StatKind Kind, string Name)[] SacrificeStats =
	[
		(StatKind.Health, "BonusHealth"),
		(StatKind.Damage, "BaseAttackDamagePercent"),
		(StatKind.AbilityRange, "TechRangeMultiplier"),
		(StatKind.AbilityRadius, "TechRadiusMultiplier"),
	];

	/// <summary>
	/// What the mount's own bounty paths pay for a body: a camp neutral carries its spawn's value, an ambient
	/// critter its entry's reward, and a lane trooper is worth the wave's rate at the round clock. A body none of
	/// them values pays nothing.
	/// </summary>
	private int SoulValue( GameObject body )
	{
		if ( body.GetComponentInParent<MountedPlantNpc>() is { CampBounty: > 0 } camp ) return camp.CampBounty;
		if ( body.GetComponentInParent<DeadlockCritter>() is { Data.Reward: > 0 } critter ) return critter.Data.Reward;
		if ( body.GetComponentInParent<MountedLaneTrooper>() is null ) return 0;
		return Scene.GetAllComponents<DeadlockLaneRoutes>().FirstOrDefault( lanes => lanes.Active )?.TrooperReward ?? 0;
	}

	// The sacrifice empties the body's own pool through the damage path, so its death effects and the mount's kill
	// bookkeeping run as they do for any other kill.
	private void Consume( GameObject body )
	{
		var pool = Pool( body );
		if ( pool > 0f ) Hit( body, pool * 2f + 1f );
	}

	private Vector3 AreaOrigin( KVObject data )
	{
		var range = DeadlockHeroData.AbilityProperty( data, "AbilityCastRange", 0f );
		return range > 0f ? hero.Aim( range ).EndPosition : WorldPosition;
	}

	/// <summary>
	/// Press-to-cast items aimed at one unit: Withering Whip and its greater form, Containment, Target Stun,
	/// Spirit Sap, Focus Lens, Phantom Strike, Rupture, Silencing Glyph, Glitch on the enemy side, and Divine
	/// Barrier, Guardian Ward, Health Stimpak, Rescue Beam and Restorative Locket on the ally side. Whatever the
	/// item's own target data names is who the reticle has to find; whatever its active section names - an impact
	/// hit, a share of the target's health, a slow, a stun, a silence, a disarm, a resist or spirit reduction, a
	/// bleed, a fire-rate slow, a barrier, a heal - is what lands there.
	/// </summary>
	private bool UseTarget( ActiveEntry entry )
	{
		var data = entry.Data;
		if ( (TargetsOf( data ) & (TargetClass.EnemyHero | TargetClass.EnemyPawn)) == 0 ) return false;
		var range = DeadlockHeroData.AbilityProperty( data, "AbilityCastRange", 0f );
		if ( range <= 0f ) return false;
		var percentDamage = DeadlockHeroData.AbilityProperty( data, "PercentDamage", 0f );
		var slow = DeadlockHeroData.AbilityProperty( data, "SlowPercent", 0f );
		if ( slow <= 0f ) slow = DeadlockHeroData.AbilityProperty( data, "MovementSpeedSlow", 0f );
		var shred = Shred( data );
		var stun = DeadlockHeroData.AbilityProperty( data, "StunDuration", 0f );
		var silence = HasToken( data, "StatusEffectEMP" );
		var disarm = HasToken( data, "StatusEffectDisarmed" );
		var fireRateSlow = DeadlockHeroData.AbilityProperty( data, "FireRateSlow", 0f );
		var healPenalty = DeadlockHeroData.AbilityProperty( data, "HealAmpReceivePenaltyPercent", 0f );
		var healRegenPenalty = DeadlockHeroData.AbilityProperty( data, "HealAmpRegenPenaltyPercent", 0f );
		var spiritPenalty = DeadlockHeroData.AbilityProperty( data, "TechPowerReduction", 0f );
		var damageDealtPenalty = DeadlockHeroData.AbilityProperty( data, "OutgoingDamagePenaltyPercent", 0f );
		var dotPercent = DeadlockHeroData.AbilityProperty( data, "DotHealthPercent", 0f );
		var damage = DeadlockHeroData.AbilityProperty( data, "Damage", 0f ) + DeadlockHeroData.AbilityProperty( data, "ImpactDamage", 0f );
		// Target Stun names StunDelay: the hold lands that long after the hit rather than on it.
		var stunDelay = DeadlockHeroData.AbilityProperty( data, "StunDelay", 0f );
		if ( damage <= 0f && percentDamage <= 0f && slow <= 0f && shred <= 0f && stun <= 0f && !silence && !disarm &&
			fireRateSlow <= 0f && healPenalty >= 0f && healRegenPenalty >= 0f && spiritPenalty >= 0f &&
			damageDealtPenalty >= 0f && dotPercent <= 0f ) return false;

		var target = UnitOnAim( data, TargetsOf( data ) );
		if ( !target.IsValid() ) return false;

		// Focus Lens names a share of the target's own health rather than a flat hit.
		if ( percentDamage > 0f && target.GetComponentInParent<DeadlockHero>() is { MaxHealth: > 0 } pool )
			damage += pool.MaxHealth * percentDamage * .01f;
		if ( damage > 0f ) Hit( target, damage + Spirit * StatScale( data, "Damage" ) );
		var duration = DeadlockHeroData.AbilityProperty( data, "SlowDuration", 0f );
		if ( duration <= 0f ) duration = Duration( data );
		if ( duration <= 0f ) duration = 3f;
		if ( slow > 0f || shred > 0f || stun > 0f || silence || disarm || fireRateSlow > 0f || healPenalty < 0f ||
			healRegenPenalty < 0f || spiritPenalty < 0f || damageDealtPenalty < 0f )
			DeadlockStatus.Apply( target, new DeadlockStatusSpec
			{
				Attacker = GameObject,
				Name = entry.Key,
				Duration = duration,
				SlowPercent = slow,
				DamageTakenPercent = shred,
				Stunned = stun > 0f && stunDelay <= 0f,
				Silenced = silence,
				Disarmed = disarm,
				FireRatePercent = -fireRateSlow,
				HealAmpReceivePercent = healPenalty,
				HealAmpRegenPercent = healRegenPenalty,
				TechPowerPercent = spiritPenalty,
				DamageDealtPercent = damageDealtPenalty,
			} );

		// Rupture's bleed: DotHealthPercent of the target's maximum health over the item's own duration.
		if ( dotPercent > 0f )
		{
			var bleedFor = MathF.Max( 1f, Duration( data ) );
			var tick = DeadlockHeroData.AbilityProperty( data, "TickRate", .5f );
			var poolHealth = target.GetComponentInParent<DeadlockHero>() is { MaxHealth: > 0 } heroPool ? heroPool.MaxHealth
				: target.GetComponentInParent<BaseNpc>() is { MaxHealth: > 0 } unitPool ? unitPool.MaxHealth : 0f;
			if ( poolHealth > 0f )
				DeadlockStatus.Apply( target, new DeadlockStatusSpec
				{
					Attacker = GameObject,
					Name = entry.Key + "_bleed",
					Duration = bleedFor,
					DamagePerSecond = poolHealth * (dotPercent + Spirit * StatScale( data, "DotHealthPercent" )) * .01f,
					TickInterval = MathF.Max( .05f, tick ),
					HealAmpReceivePercent = healPenalty,
					HealAmpRegenPercent = healRegenPenalty,
				} );
		}

		if ( stun > 0f && stunDelay > 0f )
		{
			pending.Add( new PendingStatus
			{
				Target = target,
				At = Time.Now + stunDelay,
				Spec = new DeadlockStatusSpec
				{
					Attacker = GameObject,
					Name = entry.Key + "_stun",
					Duration = MathF.Max( stun, DeadlockHeroData.AbilityProperty( data, "MaxBonusDuration", 0f ) ),
					Stunned = true,
				},
			} );
		}
		return true;
	}

	// Every positive resist reduction the active's tooltip names reads as extra damage taken while it lasts.
	private static float Shred( KVObject data )
		=> ShredOf( data, "BulletResistReduction" ) + ShredOf( data, "BulletArmorReduction" ) +
			ShredOf( data, "MagicResistReduction" ) + ShredOf( data, "TechArmorDamageReduction" );

	private static float ShredOf( KVObject data, string name )
		=> MathF.Max( 0f, -DeadlockHeroData.AbilityProperty( data, name, 0f ) );

	private static bool HasToken( KVObject data, string token )
	{
		foreach ( var section in data["m_vecTooltipSectionInfo"]?.Values ?? [] )
			foreach ( var group in section["m_vecSectionAttributes"]?.Values ?? [] )
			{
				foreach ( var key in group["m_vecElevatedAbilityProperties"]?.Values ?? [] )
					if ( (string)key == token ) return true;
				foreach ( var prop in group["m_vecImportantAbilityProperties"]?.Values ?? [] )
					if ( prop.GetStringProperty( "m_strImportantProperty" ) == token ) return true;
			}
		return false;
	}

	/// <summary>
	/// The unit an aimed item lands on, by the game's own unit-target rule: the body the reticle's trace landed
	/// on; else the body nearest the line the reticle casts, within the item's own capture radius (CaptureRadius
	/// or VisualContractRadius, at least a metre), which keeps a body the ray only grazes; else the nearest body
	/// of the classes the item names inside the cone its own data aims with (<c>m_flTargetingConeAngle</c>) at its
	/// cast range - the game's target assist, which is what lets a unit cast land without a precise shot. The
	/// capture radius alone is a visual contract's width, so it takes none of the bodies a reticle covers.
	/// </summary>
	private GameObject UnitOnAim( KVObject data, TargetClass targets, float rangeOverride = 0f )
	{
		var range = rangeOverride > 0f ? rangeOverride : DeadlockHeroData.AbilityProperty( data, "AbilityCastRange", 0f );
		if ( range <= 0f ) return null;
		bool enemies = (targets & (TargetClass.EnemyHero | TargetClass.EnemyPawn)) != 0;
		bool Eligible( GameObject found )
			=> found.IsValid() && found != GameObject && !GameObject.IsDescendant( found ) &&
				(found.GetComponentInParent<Component.IDamageable>() is not null) &&
				(found.WorldPosition - WorldPosition).Length <= range &&
				(enemies ? IsFoe( found ) && Accepts( targets, found ) : IsAlly( found ) && AllowsAlly( targets, found ));

		var aim = hero.Aim( range );
		if ( aim.Hit && Eligible( aim.GameObject ) ) return aim.GameObject;

		var capture = MathF.Max( DeadlockHeroData.UnitsPerMeter, MathF.Max(
			DeadlockHeroData.AbilityProperty( data, "CaptureRadius", 0f ),
			DeadlockHeroData.AbilityProperty( data, "VisualContractRadius", 0f ) ) );
		var eye = GameObject.WorldPosition + Vector3.Up * (hero.StandingHeight * .6f);
		var end = aim.Hit && (aim.EndPosition - eye).Length >= capture ? aim.EndPosition : eye + hero.EyeAngles.ToRotation().Forward * range;

		var best = (GameObject)null;
		var nearest = capture;
		foreach ( var found in Scene.FindInPhysics( new BBox( Vector3.Min( eye, end ) - Vector3.One * (capture + 64f),
			Vector3.Max( eye, end ) + Vector3.One * (capture + 64f) ) ) )
		{
			if ( !Eligible( found ) ) continue;
			var across = SegmentDistance( found.WorldPosition + Vector3.Up * 32f, eye, end );
			if ( across > nearest ) continue;
			nearest = across;
			best = found;
		}
		if ( best.IsValid() ) return best;

		// The game's target assist: the nearest body inside the cone the item's own data aims with, the unit casts
		// taking 45 degrees when it names none.
		var cone = data.GetFloatProperty( "m_flTargetingConeAngle", 0f );
		if ( cone <= 0f ) cone = 45f;
		var yaw = hero.EyeAngles.yaw;
		var closest = range;
		foreach ( var found in Scene.FindInPhysics( new Sphere( WorldPosition, range + 64f ) ) )
		{
			if ( !Eligible( found ) ) continue;
			var to = found.WorldPosition - WorldPosition;
			if ( to.Length >= closest ) continue;
			if ( MathF.Abs( MathX.DeltaDegrees( DeadlockHero.YawOf( to ), yaw ) ) > cone * .5f ) continue;
			closest = to.Length;
			best = found;
		}
		return best;
	}

	/// <summary>Distance from a point to a from→end segment, what the aim line is measured by.</summary>
	private static float SegmentDistance( Vector3 point, Vector3 from, Vector3 end )
	{
		var across = end - from;
		var along = Math.Clamp( Vector3.Dot( point - from, across ) / MathF.Max( Vector3.Dot( across, across ), 1f ), 0f, 1f );
		return (point - (from + across * along)).Length;
	}

	/// <summary>
	/// The unit an active lands on: the body the reticle finds that its own target data allows, or the holder when
	/// the data lets the item be cast on itself and nothing is under the reticle.
	/// </summary>
	private GameObject UnitTarget( KVObject data, TargetClass targets )
	{
		var found = UnitOnAim( data, targets );
		if ( found.IsValid() ) return found;
		return (targets & TargetClass.Self) != 0 ? GameObject : null;
	}

	// The tag is the hit the damage rides: an ability's own is spirit, a headshot's extra is bullet damage and a
	// parry's return is the melee strike it answers, so each meets the resist its source meets.
	private void Hit( GameObject target, float damage, string tag = "ability" )
	{
		if ( !target.IsValid() || damage <= 0f ) return;
		if ( target.GetComponentInParent<Component.IDamageable>() is not { } receiver ) return;
		var hit = new DamageInfo { Attacker = GameObject, Position = target.WorldPosition, Damage = damage };
		hit.Tags.Add( tag );
		if ( tag == "ability" ) hit.Tags.Add( "spirit" );
		hit.Tags.Add( SecondaryTag );
		DeadlockStatus.ScaleIncoming( target, hit );
		receiver.OnDamage( hit );
	}

	/// <summary>
	/// A timed buff out of the item's own active section: every stat it names rides the duration, the way the
	/// game's item modifiers stack their properties under one duration. An active whose own target data names the
	/// holder's side is a status on the holder and, when it carries a radius (Heroic Aura), on every friendly unit
	/// inside that radius - a buff on a hero the status host can grant.
	/// </summary>
	private bool UseBuff( ActiveEntry entry )
	{
		var stats = ActiveStats( entry.Data );
		var duration = Duration( entry.Data );
		if ( stats.Count == 0 || duration <= 0f ) return false;
		var targets = TargetsOf( entry.Data );
		if ( AllyOnly( targets ) )
		{
			ApplyAlly( entry, GameObject );
			var radius = DeadlockHeroData.AbilityProperty( entry.Data, "Radius", 0f );
			if ( radius <= 0f ) radius = DeadlockHeroData.AbilityProperty( entry.Data, "AuraRadius", 0f );
			if ( radius > 0f )
				foreach ( var ally in FriendlyIn( radius ) )
					if ( AllowsAlly( targets, ally ) ) ApplyAlly( entry, ally );
			dirty = true;
			return true;
		}
		foreach ( var (kind, value) in stats ) StartBuff( entry.Key, kind, value, duration );
		dirty = true;
		return true;
	}

	// The stat names an item's active section lists, in the kinds the gear recalculates.
	private static List<(StatKind Kind, float Value)> ActiveStats( KVObject data )
	{
		var stats = new List<(StatKind, float)>();
		foreach ( var section in data["m_vecTooltipSectionInfo"]?.Values ?? [] )
		{
			var kind = section.GetStringProperty( "m_eAbilitySectionType" );
			if ( kind != "EArea_Active" && kind != "EArea_Passive" ) continue;
			foreach ( var group in section["m_vecSectionAttributes"]?.Values ?? [] )
			{
				foreach ( var key in group["m_vecElevatedAbilityProperties"]?.Values ?? [] )
					Consider( (string)key );
				foreach ( var prop in group["m_vecImportantAbilityProperties"]?.Values ?? [] )
					Consider( prop.GetStringProperty( "m_strImportantProperty" ) );
			}
		}
		return stats;

		void Consider( string name )
		{
			if ( string.IsNullOrEmpty( name ) || data.GetSubCollection( "m_mapAbilityProperties" )?.GetSubCollection( name ) is not { } property ) return;
			// A reduction or a penalty in the same section is what the item does to the enemy, not what it buffs.
			if ( name.EndsWith( "Reduction", StringComparison.Ordinal ) || name.Contains( "Penalty", StringComparison.Ordinal ) ) return;
			if ( (StatKindOfName( name ) ?? StatKindOf( property )) is not { } kind ) return;
			var value = DeadlockHeroData.AbilityProperty( data, name, 0f );
			if ( value == 0f ) return;
			stats.Add( (kind, value) );
		}
	}

	// Refresher's own key carries no effect properties, so it is recognised by the key: every signature slot comes
	// back, charges included.
	private bool UseRefresh( ActiveEntry entry )
	{
		if ( !entry.Key.Contains( "refresher", StringComparison.OrdinalIgnoreCase ) ) return false;
		hero.ResetSignatureCooldowns();
		return true;
	}

	/// <summary>
	/// Goose Egg: the press hatches the egg and pays the gold its own active section names, and the item's
	/// BonusGoldPerMinute then pays by the minute while it is carried. The egg's active section carries nothing
	/// else, so a gold payout is the whole of the press.
	/// </summary>
	private bool UseGold( ActiveEntry entry )
	{
		if ( !NamedProperties( entry.Data, "EArea_Active" ).Contains( "BonusGoldPerMinute" ) ) return false;
		var starting = DeadlockHeroData.AbilityProperty( entry.Data, "StartingGold", 0f );
		if ( starting > 0f ) store?.AwardGold( GameObject, (int)starting );
		nextGoldAt = Time.Now + 60f;
		return true;
	}

	// Ability Power Shard: ImbuedCooldownMultiplier is its whole active - the imbued ability's cooldown comes back.
	// The mount has no imbue target, so the reset lands on every signature slot, which is what a 100% cooldown
	// multiplier on an ability amounts to.
	private bool UseReset( ActiveEntry entry )
	{
		if ( DeadlockHeroData.AbilityProperty( entry.Data, "ImbuedCooldownMultiplier", 0f ) <= 0f ) return false;
		hero.ResetSignatureCooldowns();
		return true;
	}

	// The area root: CaptureRadius is the patch's reach at the aimed point, and what it catches is rooted
	// (StatusEffectImmobilize) and slowed by SlowPercent for the item's AbilityDuration.
	private bool UseRoot( ActiveEntry entry )
	{
		var data = entry.Data;
		var radius = DeadlockHeroData.AbilityProperty( data, "CaptureRadius", 0f );
		if ( radius <= 0f || !HasToken( data, "StatusEffectImmobilize" ) ) return false;
		var slow = DeadlockHeroData.AbilityProperty( data, "SlowPercent", 0f );
		var duration = MathF.Max( .1f, Duration( data ) );
		var center = AreaOrigin( data );
		var rooted = 0;
		foreach ( var caught in Scene.FindInPhysics( new Sphere( center, radius ) ) )
		{
			if ( !caught.IsValid() || GameObject.IsDescendant( caught ) || !IsFoe( caught ) ) continue;
			if ( caught.GetComponentInParent<Component.IDamageable>() is null ) continue;
			DeadlockStatus.Apply( caught, new DeadlockStatusSpec
			{
				Attacker = GameObject,
				Name = entry.Key,
				Duration = duration,
				Root = true,
				SlowPercent = slow,
			} );
			rooted++;
		}
		return rooted > 0;
	}

	// Capacitor: a spirit-damage discharge at whatever the reticle finds, a strong slow that recovers over
	// SlowDuration, then the chain jumping on to ChainCount more enemies within ChainRadius.
	private bool UseChain( ActiveEntry entry )
	{
		var data = entry.Data;
		var damage = DeadlockHeroData.AbilityProperty( data, "Damage", 0f );
		var count = DeadlockHeroData.AbilityProperty( data, "ChainCount", 0f );
		var radius = DeadlockHeroData.AbilityProperty( data, "ChainRadius", 0f );
		if ( damage <= 0f || count <= 0f || radius <= 0f ) return false;

		// The item names no cast range of its own; the discharge reaches what the reticle does at arm's length.
		var target = UnitOnAim( data, TargetClass.EnemyHero | TargetClass.EnemyPawn, DefaultAimRange );
		if ( !target.IsValid() ) return false;

		var duration = MathF.Max( .1f, DeadlockHeroData.AbilityProperty( data, "SlowDuration", 0f ) );
		var slow = DeadlockHeroData.AbilityProperty( data, "MaxSlowPercent", 0f );
		Hit( target, damage + Spirit * StatScale( data, "Damage" ) );
		DeadlockStatus.Apply( target, new DeadlockStatusSpec
		{
			Attacker = GameObject,
			Name = entry.Key,
			Duration = duration,
			SlowPercent = slow,
		} );
		Shock( target, radius, (int)count,
			DeadlockHeroData.AbilityProperty( data, "DamagePerChain", 0f ) + Spirit * StatScale( data, "DamagePerChain" ), entry.Key );
		return true;
	}

	// Return Fire: while the window runs the hero's intake gives a share of every hit back to its attacker -
	// BulletDamageReflectedPct of a bullet, SpiritDamageReflectedPct of a spirit hit - and BulletResist rides it.
	private bool UseReflect( ActiveEntry entry )
	{
		var data = entry.Data;
		var bullet = DeadlockHeroData.AbilityProperty( data, "BulletDamageReflectedPct", 0f );
		var spirit = DeadlockHeroData.AbilityProperty( data, "SpiritDamageReflectedPct", 0f );
		if ( bullet <= 0f && spirit <= 0f ) return false;
		var duration = MathF.Max( .1f, Duration( data ) );
		reflectBullet = bullet;
		reflectSpirit = spirit;
		reflectUntil = Time.Now + duration;
		var resist = DeadlockHeroData.AbilityProperty( data, "BulletResist", 0f );
		if ( resist > 0f ) StartBuff( entry.Key, StatKind.BulletResist, resist, duration );
		dirty = true;
		return true;
	}

	// Metal Skin: for its AbilityDuration the hero carries the item's own BulletResist pool, and pays the slowing
	// its active section names for the same window (ActiveMoveSpeedPenalty, -1.5 m/s).
	private bool UseResist( ActiveEntry entry )
	{
		var data = entry.Data;
		var resist = DeadlockHeroData.AbilityProperty( data, "BulletResist", 0f );
		var duration = Duration( data );
		if ( resist <= 0f || duration <= 0f ) return false;
		StartBuff( entry.Key, StatKind.BulletResist, resist, duration );
		var penalty = DeadlockHeroData.AbilityProperty( data, "ActiveMoveSpeedPenalty", 0f );
		if ( penalty < 0f ) StartBuff( entry.Key, StatKind.MoveSpeed, penalty, duration );
		dirty = true;
		return true;
	}

	// Unstoppable: its active section carries only the window, and the modifier it leans on is the
	// StatusResistancePercent its innate section lists, so the window is control refusing to hold at all. An active
	// that names buff stats of its own is UseBuff's item, not this one.
	private bool UseImmunity( ActiveEntry entry )
	{
		var duration = Duration( entry.Data );
		if ( duration <= 0f || ActiveStats( entry.Data ).Count > 0 ) return false;
		if ( !NamedProperties( entry.Data, "EArea_Innate", "EArea_Passive" ).Contains( "StatusResistancePercent" ) ) return false;
		controlImmuneUntil = Time.Now + duration;
		return true;
	}

	// Split Shot: BulletSplitShot extra volleys, SpreadAngleDegrees apart, for BonusShotsDuration.
	private bool UseSplitShot( ActiveEntry entry )
	{
		var data = entry.Data;
		var count = DeadlockHeroData.AbilityProperty( data, "BulletSplitShot", 0f );
		var angle = DeadlockHeroData.AbilityProperty( data, "SpreadAngleDegrees", 0f );
		var duration = DeadlockHeroData.AbilityProperty( data, "BonusShotsDuration", 0f );
		if ( count <= 0f || angle <= 0f || duration <= 0f ) return false;
		hero.AddSplitShots( (int)count, angle, duration );
		return true;
	}

	// Magic Carpet: FlyMoveSpeed for the item's AbilityDuration, with gravity a fraction of its own while it runs.
	private bool UseFlight( ActiveEntry entry )
	{
		var data = entry.Data;
		var speed = DeadlockHeroData.AbilityProperty( data, "FlyMoveSpeed", 0f );
		var duration = Duration( data );
		if ( speed <= 0f || duration <= 0f ) return false;
		hero.Fly( speed, duration );
		return true;
	}

	// Cloaking Device: the active section's own StatusEffectInvisible, with the item's SpottedRadius, its fade and
	// how long a hit finds the hero again, over AbilityDuration.
	private bool UseStealth( ActiveEntry entry )
	{
		var data = entry.Data;
		if ( !HasToken( data, "StatusEffectInvisible" ) ) return false;
		var duration = Duration( data );
		if ( duration <= 0f ) return false;
		hero.BeginStealth( duration,
			DeadlockHeroData.AbilityProperty( data, "SpottedRadius", 0f ),
			DeadlockHeroData.AbilityProperty( data, "InvisFadeToDuration", 0f ),
			DeadlockHeroData.AbilityProperty( data, "RevealOnDamageDuration", 0f ),
			DeadlockHeroData.AbilityProperty( data, "RevealOnSpottedDuration", 0f ),
			DeadlockHeroData.AbilitySpeed( data, "InvisMoveSpeedMod" ), null );
		return true;
	}

	// The reach an item's active uses when its own data names no cast range: the same ~40 m the game's mid-range
	// capacities cast at, long enough to find what the reticle covers indoors and out.
	private const float DefaultAimRange = 40f * DeadlockHeroData.UnitsPerMeter;

	// Blood Tribute's toggle: while it runs the item drains health a second and holds its own section's stats;
	// the press that turns it off pays nothing and starts no cooldown.
	private bool Toggle( ActiveEntry entry )
	{
		if ( entry.Data.GetStringProperty( "m_eAbilityActivation" ) != "CITADEL_ABILITY_ACTIVATION_INSTANT_CAST_TOGGLE" ) return false;
		if ( toggled.Remove( entry.Key ) )
		{
			buffs.RemoveAll( b => b.Key == entry.Key );
			dirty = true;
			return true;
		}
		toggled.Add( entry.Key );
		foreach ( var (kind, value) in ActiveStats( entry.Data ) )
			StartBuff( entry.Key, kind, value, float.MaxValue );
		dirty = true;
		return true;
	}

	private void TickToggles()
	{
		if ( toggled.Count == 0 || !hero.IsValid() ) return;
		foreach ( var key in toggled )
		{
			if ( !activeEntries.TryGetValue( key, out var entry ) ) continue;
			var drain = DeadlockHeroData.AbilityProperty( entry.Data, "HealthDrainedPerSecond", 0f );
			if ( drain <= 0f ) continue;
			var damage = new DamageInfo { Position = WorldPosition, Damage = drain * Time.Delta };
			damage.Tags.Add( "status" );
			((Component.IDamageable)hero).OnDamage( damage );
		}
	}

	// The stats an item grants while its own effect runs, for the window its data names. A second firing refreshes
	// that window, the way the game refreshes its modifier instead of stacking another.
	private void GrantTimed( string key, bool untilReload = false )
	{
		if ( !timed.TryGetValue( key, out var stats ) ) return;
		foreach ( var stat in stats ) StartBuff( key, stat.Kind, stat.Value, stat.Duration, untilReload );
		dirty = true;
	}

	// The live total of one stat the triggers grant: an item's own window still running.
	private float LiveBuff( StatKind kind )
	{
		float total = 0f;
		foreach ( var buff in buffs )
			if ( buff.Kind == kind && Time.Now < buff.Until ) total += buff.Value;
		return total;
	}

	private void StartBuff( string key, StatKind kind, float value, float duration, bool untilReload = false )
	{
		// The game refreshes its own modifier instead of stacking a second; so does the status host above.
		for ( var i = 0; i < buffs.Count; i++ )
		{
			if ( buffs[i].Key != key || buffs[i].Kind != kind ) continue;
			buffs[i].Value = value;
			buffs[i].Until = Time.Now + duration;
			buffs[i].UntilReload = untilReload;
			return;
		}
		buffs.Add( new Buff { Key = key, Kind = kind, Value = value, Until = Time.Now + duration, UntilReload = untilReload } );
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || Scene.IsEditor || !hero.IsValid() ) return;

		// Damage taken (and only that - healing and respawns move health up) resets the no-damage clocks.
		var health = hero.Health;
		var taken = lastHealth < 0f ? 0f : lastHealth - health;
		if ( taken > .01f )
			lastDamage = Time.Now;
		lastHealth = health;

		TickBlasts();
		TickCasts();
		TickAreas();
		TickAllyAuras();
		TickGold();
		TickEchoes();
		TickPending();
		TickBarriers( taken );
		TickConditionals();
		TickToggles();

		if ( buffs.Count > 0 && buffs.RemoveAll( b => Time.Now >= b.Until ) > 0 )
			dirty = true;

		// Ballistic Enchantment's stacks fall off on their own window, and the gear has to hear it.
		foreach ( var ability in abilityProcs.Values )
			if ( ability.Stacks > 0 && Time.Now >= ability.StacksUntil )
			{
				ability.Stacks = 0;
				ability.Hit.Clear();
				dirty = true;
			}

		if ( !dirty ) return;
		dirty = false;
		store?.RecalculateGear( GameObject );
	}

	private void TickBlasts()
	{
		for ( var i = blasts.Count - 1; i >= 0; i-- )
		{
			var blast = blasts[i];
			var elapsed = Time.Now - blast.Spawned;
			var radius = MathX.Lerp( blast.Start, blast.End, Math.Clamp( elapsed / blast.Spread, 0f, 1f ) );
			Sweep( blast, radius );
			if ( elapsed >= blast.Spread ) blasts.RemoveAt( i );
		}
	}

	private void Sweep( Blast blast, float radius )
	{
		if ( radius <= 0f ) return;
		foreach ( var target in Scene.FindInPhysics( new Sphere( blast.Origin, radius ) ) )
		{
			if ( !target.IsValid() || target == blast.Attacker || blast.Attacker.IsDescendant( target ) ) continue;
			if ( !blast.Hit.Add( target ) ) continue;
			if ( target.GetComponentInParent<Component.IDamageable>() is not { } receiver ) continue;
			if ( blast.Height > 0f && target.WorldPosition.z - blast.Origin.z > blast.Height ) continue;
			// The game's actives never touch their own side.
			if ( !IsFoe( target ) ) continue;

			if ( blast.Damage > 0f )
			{
				var hit = new DamageInfo { Attacker = blast.Attacker, Position = target.WorldPosition, Damage = blast.Damage };
				hit.Tags.Add( "ability" );
				hit.Tags.Add( "spirit" );
				hit.Tags.Add( SecondaryTag );
				DeadlockStatus.ScaleIncoming( target, hit );
				receiver.OnDamage( hit );
			}
			if ( blast.SlowPercent > 0f && blast.SlowDuration > 0f )
				DeadlockStatus.Apply( target, new DeadlockStatusSpec
				{
					Attacker = blast.Attacker,
					Name = blast.Key,
					Duration = blast.SlowDuration,
					SlowPercent = blast.SlowPercent,
				} );
		}
	}

	private void TickAreas()
	{
		for ( var i = areas.Count - 1; i >= 0; i-- )
		{
			var area = areas[i];
			if ( Time.Now >= area.Until ) { areas.RemoveAt( i ); continue; }
			area.Carry += Time.Delta;
			var due = (int)(area.Carry / area.TickRate);
			if ( due <= 0 ) continue;
			area.Carry -= due * area.TickRate;
			var amount = due * area.TickRate * area.DamagePerSecond;
			foreach ( var target in Scene.FindInPhysics( new Sphere( area.Origin, area.Radius ) ) )
			{
				if ( !target.IsValid() || target == area.Attacker || area.Attacker.IsDescendant( target ) ) continue;
				if ( !IsFoe( target ) ) continue;
				if ( area.Targets != TargetClass.None && !Accepts( area.Targets, target ) ) continue;
				if ( target.GetComponentInParent<Component.IDamageable>() is not { } receiver ) continue;
				var hit = new DamageInfo { Attacker = area.Attacker, Position = target.WorldPosition, Damage = amount };
				hit.Tags.Add( "ability" );
				hit.Tags.Add( "spirit" );
				hit.Tags.Add( SecondaryTag );
				DeadlockStatus.ScaleIncoming( target, hit );
				receiver.OnDamage( hit );
				if ( area.ResistReduction > 0f )
					DeadlockStatus.Apply( target, new DeadlockStatusSpec
					{
						Attacker = area.Attacker,
						Name = area.Key + "_shred",
						Duration = area.TickRate * 2f,
						DamageTakenPercent = area.ResistReduction,
					} );
			}
		}
	}

	/// <summary>
	/// Discord's aura: while it runs on the ally it was cast on, every enemy inside its radius takes the item's
	/// share of its own maximum health a second, spirit-scaled, at the item's own tick.
	/// </summary>
	private void TickAllyAuras()
	{
		for ( var i = auras.Count - 1; i >= 0; i-- )
		{
			var aura = auras[i];
			if ( !aura.Centre.IsValid() || Time.Now >= aura.Until ) { auras.RemoveAt( i ); continue; }
			aura.Carry += Time.Delta;
			var due = (int)(aura.Carry / aura.TickRate);
			if ( due <= 0 ) continue;
			aura.Carry -= due * aura.TickRate;
			var fraction = (aura.Percent + Spirit * aura.Scale) * .01f;
			if ( fraction <= 0f ) continue;
			var amount = due * aura.TickRate;
			foreach ( var target in Scene.FindInPhysics( new Sphere( aura.Centre.WorldPosition, aura.Radius ) ) )
			{
				if ( !target.IsValid() || GameObject.IsDescendant( target ) || !IsFoe( target ) ) continue;
				if ( target.GetComponentInParent<Component.IDamageable>() is null ) continue;
				var pool = Pool( target );
				if ( pool <= 0f ) continue;
				Hit( target, pool * fraction * amount );
			}
		}
	}

	private void TickBarriers( float taken )
	{
		if ( barrierProcs.Count == 0 ) return;
		foreach ( var barrier in barrierProcs.Values )
		{
			barrier.WindowStart += Time.Delta;
			if ( barrier.Window > 0f && barrier.WindowStart >= barrier.Window )
			{
				barrier.WindowStart = 0f;
				barrier.Accrued = 0f;
			}
			if ( taken > 0f ) barrier.Accrued += taken;
			if ( barrier.Accrued <= 0f || barrier.Accrued < barrier.Threshold || Time.Now < barrier.ReadyAt ) continue;
			barrier.Accrued = 0f;
			// An entry that names no cooldown (Vex Barrier, Diviner's Kevlar) re-arms when its own window lapses.
			barrier.ReadyAt = Time.Now + MathF.Max( barrier.Cooldown, barrier.Duration > 0f ? barrier.Duration : 3f );
			hero.AddBarrier( barrier.Amount, barrier.Duration > 0f ? barrier.Duration : 3f );
			GrantTimed( barrier.Key );
		}
	}

	private void TickConditionals()
	{
		if ( conditionals.Count == 0 || hero.MaxHealth <= 0f ) return;
		if ( hero.KnockedOut )
		{
			foreach ( var conditional in conditionals.Values )
				SetActive( conditional, false );
			return;
		}
		var fraction = hero.Health / hero.MaxHealth;
		foreach ( var conditional in conditionals.Values )
		{
			switch ( conditional.Kind )
			{
				case ConditionKind.AboveHealth:
					SetActive( conditional, fraction * 100f >= conditional.Threshold );
					break;

				case ConditionKind.BelowHealth:
					SetActive( conditional, fraction * 100f < conditional.Threshold );
					break;

				case ConditionKind.LowHealthBurst:
					if ( conditional.Active )
						SetActive( conditional, Time.Now < conditional.BurstUntil );
					else if ( fraction * 100f < conditional.Threshold && Time.Now >= conditional.CooldownUntil )
					{
						// The burst's cooldown runs from the trigger, the way the hero's own cast cooldowns do.
						conditional.BurstUntil = Time.Now + conditional.Duration;
						conditional.CooldownUntil = Time.Now + conditional.Cooldown;
						SetActive( conditional, true );
					}
					break;

				case ConditionKind.NoDamageRegen:
					SetActive( conditional, Time.Now - lastDamage >= conditional.Delay );
					break;
			}
		}
	}

	private void SetActive( Conditional conditional, bool active )
	{
		if ( conditional.Active == active ) return;
		conditional.Active = active;
		dirty = true;
	}

	/// <summary>
	/// Rebuilds the registry from the pawn's equipped items. Each item is classified by its own ability entry: an
	/// activation the shop sells as an active is an active, a health threshold or the no-damage pair gates the
	/// item's passive-section stats - the same rule the mount applies when it keeps those stats off the shop's
	/// always-on bonuses. Timers and conditional state survive the resync.
	/// </summary>
	internal void Sync( IReadOnlyCollection<string> keys, DeadlockStore owner )
	{
		store = owner;
		hero ??= GetComponentInParent<DeadlockHero>();
		activeOrder.Clear();
		if ( !hero.IsValid() ) return;

		abilityRange = abilityRadius = abilityDuration = bonusCharges = 0f;
		chargeInterval = chargedCooldown = techLifesteal = techDamage = outgoingPenalty = parryCooldown = 0f;
		lendsSurface = false;

		var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var abilities = DeadlockVData.Find( "scripts/abilities.vdata" );
		if ( abilities is not null )
		{
			foreach ( var key in keys )
			{
				var data = abilities.Get( key );
				if ( data is null || data.GetStringProperty( "m_eAbilityType" ) != "EAbilityType_Item" ) continue;
				seen.Add( key );

				var activation = data.GetStringProperty( "m_eAbilityActivation" ) ?? "";
				if ( activation.Contains( "PRESS", StringComparison.Ordinal ) || activation.Contains( "INSTANT_CAST", StringComparison.Ordinal ) )
				{
					if ( !activeEntries.TryGetValue( key, out var entry ) )
					{
						entry = new ActiveEntry { Key = key, Cooldown = DeadlockHeroData.AbilityProperty( data, "AbilityCooldown", 0f ), Sequence = nextSequence++ };
						activeEntries[key] = entry;
					}
					entry.Data = data;
					entry.Cooldown = DeadlockHeroData.AbilityProperty( data, "AbilityCooldown", entry.Cooldown );
					activeOrder.Add( entry );
				}

				foreach ( var conditional in ReadConditionals( key, data ) )
				{
					// Keep the stored object so a burst mid-flight and its cooldown survive a resync.
					var id = key + "#" + conditional.Kind;
					seen.Add( id );
					conditionals.TryAdd( id, conditional );
				}

				if ( ReadProc( key, data ) is { } proc )
				{
					seen.Add( key + "#proc" );
					procs.RemoveAll( p => p.Key == key );
					procs.Add( proc );
				}

				if ( ReadKillStacks( key, data ) is { } stacks )
				{
					seen.Add( key + "#stacks" );
					killStacks.TryAdd( key + "#stacks", stacks );
				}

				if ( ReadBarrierProc( key, data ) is { } barrier )
				{
					seen.Add( key + "#barrier" );
					barrierProcs.TryAdd( key + "#barrier", barrier );
				}

				if ( ReadCounterspell( key, data ) is { } spell )
				{
					seen.Add( key + "#counterspell" );
					spell.ReadyAt = counterspell?.Key == key ? counterspell.ReadyAt : 0f;
					counterspell = spell;
				}

				// The spirit passives: the ability surface they lend (range, radii, duration, charges, lifesteal)
				// and the ones that answer ability damage (Reverb's echo, Burst's hit, Spirit Burn's burn,
				// Ballistic Enchantment's stacks).
				ReadAbilitySurface( data );

				if ( !timed.ContainsKey( key ) && TimedStats( data ) is { Length: > 0 } stats )
					timed[key] = stats;
				if ( timed.ContainsKey( key ) )
				{
					seen.Add( key + "#timed" );
					// A window with no trigger never lapses, so an item gets one only when its moment is here.
					if ( !triggers.ContainsKey( key ) && ReadTrigger( key, data ) is { } trigger ) triggers[key] = trigger;
					if ( triggers.ContainsKey( key ) ) seen.Add( key + "#trigger" );
				}

				if ( ReadAbilityProc( key, data ) is { } ability )
				{
					seen.Add( key + "#ability" );
					abilityProcs.TryAdd( key + "#ability", ability );
				}
			}
		}

		// The actives' indices are the bindings the player learns: order them by when each was first registered,
		// so selling one never reshuffles the rest onto other keys.
		activeOrder.Sort( ( a, b ) => a.Sequence.CompareTo( b.Sequence ) );

		// Sold items leave the registry; a pawn with none left, and with no surface lent either, has no use for the
		// component.
		foreach ( var key in activeEntries.Keys )
			if ( !seen.Contains( key ) )
				dropped.Add( key );
		foreach ( var key in dropped )
		{
			activeEntries.Remove( key );
			buffs.RemoveAll( b => b.Key == key );
			// A cast whose item was sold mid-cast lands nothing.
			casts.RemoveAll( cast => cast.Entry.Key == key );
			toggled.Remove( key );
		}
		dropped.Clear();
		foreach ( var id in conditionals.Keys )
			if ( !seen.Contains( id ) )
				dropped.Add( id );
		foreach ( var id in dropped )
			conditionals.Remove( id );
		dropped.Clear();
		foreach ( var key in timed.Keys )
			if ( !seen.Contains( key + "#timed" ) )
				dropped.Add( key );
		foreach ( var key in dropped )
		{
			timed.Remove( key );
			triggers.Remove( key );
			if ( buffs.RemoveAll( b => b.Key == key ) > 0 ) dirty = true;
		}
		dropped.Clear();
		procs.RemoveAll( p => !seen.Contains( p.Key + "#proc" ) );
		foreach ( var id in killStacks.Keys )
			if ( !seen.Contains( id ) )
				dropped.Add( id );
		foreach ( var id in dropped )
			killStacks.Remove( id );
		dropped.Clear();
		foreach ( var id in barrierProcs.Keys )
			if ( !seen.Contains( id ) )
				dropped.Add( id );
		foreach ( var id in dropped )
			barrierProcs.Remove( id );
		dropped.Clear();
		foreach ( var id in abilityProcs.Keys )
			if ( !seen.Contains( id ) )
				dropped.Add( id );
		foreach ( var id in dropped )
			abilityProcs.Remove( id );
		dropped.Clear();
		if ( counterspell is not null && !seen.Contains( counterspell.Key + "#counterspell" ) )
			counterspell = null;
		if ( activeEntries.Count == 0 && conditionals.Count == 0 && buffs.Count == 0 && blasts.Count == 0 && procs.Count == 0 &&
			killStacks.Count == 0 && barrierProcs.Count == 0 && abilityProcs.Count == 0 && counterspell is null &&
			timed.Count == 0 && !lendsSurface )
			Destroy();
	}

	/// <summary>The key that fires the item, as the player's own bind table names it, or null when it isn't equipped.</summary>
	internal string KeyLabel( string key )
	{
		for ( var i = 0; i < activeOrder.Count; i++ )
		{
			if ( activeOrder[i].Key != key ) continue;
			var verb = i switch
			{
				0 => HeroBinds.Item1,
				1 => HeroBinds.Item2,
				2 => HeroBinds.Item3,
				_ => HeroBinds.Item4
			};
			var (actions, keys) = HeroBinds.Parse( verb );
			if ( keys.Length > 0 ) return string.Join( '+', keys ).ToUpperInvariant();
			return actions.Length > 0 ? (Input.GetButtonOrigin( actions[0] ) ?? actions[0]).ToUpperInvariant() : null;
		}
		return null;
	}

	// An on-hit item slows and/or shreds what its owner's weapon hits. The melee items name themselves: the boxing
	// glove is the one entry carrying melee stats of its own, and everything else that slows is a bullet mod.
	private static Proc ReadProc( string key, KVObject data )
	{
		var properties = data.GetSubCollection( "m_mapAbilityProperties" );
		if ( properties is null ) return null;
		// A property the item's active section names belongs to that active, not to every weapon hit: Rupture's
		// bleed and Withering Whip's fire-rate slow are what their presses do, so an active never registers them
		// as on-hit procs.
		var activation = data.GetStringProperty( "m_eAbilityActivation" ) ?? "";
		var active = activation.Contains( "PRESS", StringComparison.Ordinal ) || activation.Contains( "INSTANT_CAST", StringComparison.Ordinal );
		var onHit = NamedProperties( data, "EArea_Innate", "EArea_Passive", "EArea_Active" );
		HashSet<string> gated = active ? NamedProperties( data, "EArea_Active" ) : [];
		float Hit( string name )
		{
			if ( gated.Contains( name ) && !onHit.Contains( name ) ) return 0f;
			return DeadlockHeroData.AbilityProperty( data, name, 0f );
		}

		var slowPercent = Hit( "SlowPercent" );
		var slowDuration = Hit( "SlowDuration" );
		// A melee item names the debuff's own window (Crushing Fists' DebuffDuration is 8), and a suppression
		// names its fire-rate window apart from any slow's.
		if ( slowDuration <= 0f ) slowDuration = Hit( "DebuffDuration" );
		if ( slowDuration <= 0f ) slowDuration = Hit( "FireRateSlowDuration" );
		if ( slowDuration <= 0f ) slowDuration = Hit( "AbilityDuration" );
		var shred = Shred( data );
		var hasSlow = slowPercent > 0f && slowDuration > 0f;

		// The melee items name themselves: the boxing glove is the one entry carrying melee stats of its own, and
		// everything else that slows is a bullet mod.
		bool melee = properties.GetSubCollection( "BonusMeleeDamagePercent" ) is { } ||
			properties.GetSubCollection( "LightMeleeCooldownMult" ) is { };

		// Tesla Bullets' chain, Toxic Bullets' bleed, and the healing-received and fire-rate penalties a hit
		// leaves: each is an on-hit effect of its own, so any one of them registers the proc.
		// A chain on an active item's press (Capacitor's projectile) is that press's, not every bullet's: only a
		// passive's chain rides the weapon, which is the whole of Tesla Bullets.
		var chainChance = active ? 0f : Hit( "ProcChance" );
		var chainCount = active ? 0f : Hit( "ChainCount" );
		var chainRadius = active ? 0f : Hit( "ChainRadius" );
		var chainDamage = active ? 0f : Hit( "DamagePerChain" );
		var hasChain = chainChance > 0f && chainCount > 0f && chainRadius > 0f && chainDamage > 0f;
		var dotPercent = Hit( "DotHealthPercent" );
		var dotDuration = Hit( "DotDuration" );
		var hasDot = dotPercent > 0f && dotDuration > 0f;
		var healAmp = Hit( "HealAmpReceivePenaltyPercent" );
		var healRegen = Hit( "HealAmpRegenPenaltyPercent" );
		// Spirit Burn carries a healing penalty inside the burn it arms (its DamageThreshold), so it is not a
		// penalty every bullet leaves; Healbane and Banshee Slugs, which carry no such burn, are. Cheat Death's
		// penalty belongs to its death-immunity window, not to the hits before it.
		if ( properties.GetSubCollection( "DamageThreshold" ) is not null ||
			properties.GetSubCollection( "DeathImmunityDuration" ) is not null ) healAmp = healRegen = 0f;
		var fireRateSlow = Hit( "FireRateSlow" );
		var dashReduction = Hit( "GroundDashReductionPercent" );
		var damageDealtPenalty = Hit( "OutgoingDamagePenaltyPercent" );
		var spiritDamage = Hit( "SpiritDamage" );
		// Spirit Snatch takes the victim's spirit on a melee hit; a tech-power penalty an active names is its press's.
		var spiritPenalty = Hit( "TechPowerReduction" );
		// Weapon Backstabber's wound: DPS over DebuffDuration, inside the ProcRadius its watcher names. Spirit
		// Burn's DPS is its burn's (DamageThreshold), so an item that names a threshold leaves this to that reader.
		var dps = properties.GetSubCollection( "DamageThreshold" ) is null ? Hit( "DPS" ) : 0f;
		var reach = Hit( "ProcRadius" );

		// The boxing glove's heal: LifestrikeHeal (its own name for it) or LifestealHeal, each with the spirit
		// scale its own scale function carries.
		var healName = properties.GetSubCollection( "LifestrikeHeal" ) is not null ? "LifestrikeHeal" : "LifestealHeal";
		var healFlat = Hit( healName );
		var healPct = Hit( "LifestealHealPercent" );

		if ( !hasSlow && shred <= 0f && !hasChain && !hasDot && healAmp >= 0f && healRegen >= 0f &&
			fireRateSlow <= 0f && healFlat <= 0f && dps <= 0f &&
			healPct <= 0f && damageDealtPenalty >= 0f && spiritDamage <= 0f && spiritPenalty >= 0f && dashReduction >= 0f )
			return null;

		var proc = new Proc
		{
			Key = key,
			Data = data,
			Melee = melee,
			Targets = ProcTargets( data ),
			SlowPercent = hasSlow ? slowPercent : 0f,
			SlowDuration = slowDuration,
			DamageTakenPercent = shred,
			HealAmpReceive = healAmp,
			HealAmpRegen = healRegen,
			FireRateSlow = fireRateSlow,
			DashReduction = dashReduction,
			DamageDealtPenalty = damageDealtPenalty,
			SpiritDamage = spiritDamage,
			SpiritScale = StatScale( data, "SpiritDamage" ),
			TechPowerPenalty = spiritPenalty,
			Dps = dps,
			DpsScale = StatScale( data, "DPS" ),
			TickRate = DeadlockHeroData.AbilityProperty( data, "TickRate", 0f ),
			Reach = reach,
		};


		if ( hasChain )
		{
			proc.ChainChance = chainChance;
			proc.ChainCount = chainCount;
			proc.ChainRadius = chainRadius;
			proc.ChainDamage = chainDamage;
			proc.ChainScale = StatScale( data, "DamagePerChain" );
			proc.ChainCooldown = DeadlockHeroData.AbilityProperty( data, "ProcCooldown", .2f );
		}
		if ( hasDot )
		{
			proc.DotPercent = dotPercent;
			proc.DotScale = StatScale( data, "DotHealthPercent" );
			proc.DotDuration = dotDuration;
			proc.DotTick = DeadlockHeroData.AbilityProperty( data, "TickRate", .5f );
			proc.DotNonHeroPct = DeadlockHeroData.AbilityProperty( data, "DotMultiplerTroopers", 100f );
			if ( proc.DotNonHeroPct <= 0f ) proc.DotNonHeroPct = 100f;
		}

		if ( melee || healFlat > 0f || healPct > 0f )
		{
			proc.HealFlat = healFlat;
			proc.HealFlatScale = StatScale( data, healName );
			proc.HealPct = healPct;
			proc.HealPctScale = StatScale( data, "LifestealHealPercent" );
			proc.NonHeroHealPct = DeadlockHeroData.AbilityProperty( data, "NonHeroHealPct", 100f );
			if ( proc.NonHeroHealPct <= 0f ) proc.NonHeroHealPct = 100f;
		}
		return proc;
	}

	// Glass Cannon's stacks: clip and fire rate per kill, up to its own cap, lost on the holder's death.
	private static KillStacks ReadKillStacks( string key, KVObject data )
	{
		var clipPer = (int)DeadlockHeroData.AbilityProperty( data, "BonusClipPerKill", 0f );
		var ratePer = (int)DeadlockHeroData.AbilityProperty( data, "FireRatePerKill", 0f );
		if ( clipPer <= 0 && ratePer <= 0 ) return null;
		return new KillStacks
		{
			Key = key,
			ClipPer = clipPer,
			RatePer = ratePer,
			Max = Math.Max( 1, (int)DeadlockHeroData.AbilityProperty( data, "MaxStacks", 8f ) ),
		};
	}

	// A passive barrier (Weapon Shielding, Spirit Shielding, Vex Barrier, Diviner's Kevlar): the damage it waits
	// for, the pool and its window, and the cooldown before it arms again. An active barrier is UseBarrier's.
	private static BarrierProc ReadBarrierProc( string key, KVObject data )
	{
		if ( data.GetStringProperty( "m_eAbilityActivation" ) != "CITADEL_ABILITY_ACTIVATION_PASSIVE" ) return null;
		var amount = BarrierAmount( data );
		if ( amount <= 0f ) return null;
		return new BarrierProc
		{
			Key = key,
			Amount = amount,
			Duration = Duration( data ),
			Cooldown = DeadlockHeroData.AbilityProperty( data, "AbilityCooldown", 0f ),
			Threshold = DeadlockHeroData.AbilityProperty( data, "DamageThreshold", 0f ),
			Window = DeadlockHeroData.AbilityProperty( data, "DamageWindow", 0f ),
		};
	}

	// Counter Spell's watcher: SpellParryDuration is the ability window the innate parry gets, HealOnSuccess
	// pays on the catch, and the watcher's own entry carries the proc sound and the heal's FX.
	private static Counterspell ReadCounterspell( string key, KVObject data )
	{
		var window = DeadlockHeroData.AbilityProperty( data, "SpellParryDuration", 0f );
		if ( window <= 0f ) return null;
		KVObject watcher = null;
		// The intrinsic modifiers are an array, and the runtime KVObject is indexed rather than searched by name.
		if ( data["m_AutoIntrinsicModifiers"] is { Count: > 0 } modifiers )
			for ( var index = 0; index < modifiers.Count; index++ )
				if ( modifiers[index]?.GetStringProperty( "_my_subclass_name" ) == "modifier_counterspell_watcher" )
					watcher = modifiers[index];
		return new Counterspell
		{
			Key = key,
			Window = window,
			Heal = DeadlockHeroData.AbilityProperty( data, "HealOnSuccess", 0f ),
			Cooldown = DeadlockHeroData.AbilityProperty( data, "AbilityCooldown", 0f ),
			SuccessSound = watcher?.GetStringProperty( "m_strSuccessProcSound" ),
			HealParticle = watcher?.GetStringProperty( "m_HealFX" ),
		};
	}

	/// <summary>
	/// Seconds the innate parry catches an enemy ability for, from its press: zero when Counter Spell isn't held
	/// or the item's cooldown is still running.
	/// </summary>
	internal float SpellParryWindow => counterspell is { } spell && Time.Now >= spell.ReadyAt ? spell.Window : 0f;

	/// <summary>
	/// What the item pays when the parry catches an ability: HealOnSuccess on the holder, the watcher's heal FX
	/// and success-proc sound, and the item's own cooldown from now.
	/// </summary>
	internal void SpellParried()
	{
		if ( counterspell is not { } spell || !hero.IsValid() ) return;
		spell.ReadyAt = hero.FastCooldowns ? 0f
			: Time.Now + spell.Cooldown * (1f - Math.Clamp( ItemCooldownReduction, -100, 90 ) * .01f);

		var chest = hero.WorldPosition + Vector3.Up * (hero.StandingHeight * 0.6f);
		hero.Heal( spell.Heal * HealAmp );
		hero.PlayEffect( spell.HealParticle, chest, Rotation.FromYaw( hero.EyeAngles.yaw ), true );
		DeadlockMapAudio.PlayEvent( spell.SuccessSound, hero.GameObject, chest );
		GrantTimed( spell.Key );
		dirty = true;
	}

	/// <summary>
	/// What one item lends the hero's abilities, read from the item's own VData: Magic Reach's
	/// TechRangeMultiplier/TechRadiusMultiplier, Duration Extender's BonusAbilityDurationPercent, Extra Charge and
	/// Rapid Recharge's charges and charge gap, Melee Rebuttal's parry cooldown, the tech-lifesteal items, an item's
	/// own damage penalty (Goose Egg) and its gold payout.
	/// </summary>
	private struct Surface
	{
		public float Range, Radius, Duration, Charges, ChargeGap, ChargedCdr, ParryCdr, Lifesteal, TechDamage, OwnPenalty, Gold;
		public bool Any => Range != 0f || Radius != 0f || Duration != 0f || Charges != 0f || ChargeGap != 0f ||
			ChargedCdr != 0f || ParryCdr != 0f || Lifesteal != 0f || TechDamage != 0f || OwnPenalty != 0f || Gold != 0f;
	}

	private static Surface SurfaceOf( KVObject data )
	{
		var named = NamedProperties( data, "EArea_Innate", "EArea_Passive" );
		var innate = NamedProperties( data, "EArea_Innate" );
		// A passive has no active section, so every number it carries is its while it is worn; an active's are only
		// its own when an innate or passive section names them (Infuser's 75% lifesteal is the press's).
		var activation = data.GetStringProperty( "m_eAbilityActivation" ) ?? "";
		var active = activation.Contains( "PRESS", StringComparison.Ordinal ) || activation.Contains( "INSTANT_CAST", StringComparison.Ordinal );
		var properties = data.GetSubCollection( "m_mapAbilityProperties" );
		// The item's own value text, the reader the conditional thresholds use: an item property carries its number
		// in m_strValue, and a few of the surface fields sit behind a scale function of their own.
		float Value( string name ) => properties?.GetSubCollection( name ) is { } property ? PropertyValue( property ) : 0f;
		float Take( string name, bool innateOnly = false )
			=> innateOnly ? (innate.Contains( name ) ? Value( name ) : 0f) : (named.Contains( name ) || !active) ? Value( name ) : 0f;

		return new Surface
		{
			Range = Take( "TechRangeMultiplier" ),
			Radius = Take( "TechRadiusMultiplier" ),
			Duration = Take( "BonusAbilityDurationPercent" ),
			Charges = Take( "BonusAbilityCharges" ),
			ChargeGap = Take( "CooldownBetweenChargeReduction" ),
			ChargedCdr = Take( "CooldownReductionOnChargedAbilities" ),
			// Melee Rebuttal's 1.25 is stated in seconds, not the percent the other cooldown reductions are.
			ParryCdr = Take( "ParryCooldownReduction" ),
			// The lifesteal and the outgoing-damage penalty are the holder's only when the item's own innate
			// section says so: Infuser's 75% is a timed active, and Inhibitor's -30% is what its hits leave.
			// A passive lends its lifesteal wherever it lists it: Tech Defense Shredders keeps its 10% in the
			// passive section, which is the holder's while the item is worn.
			Lifesteal = Take( "AbilityLifestealPercentHero", innateOnly: active ),
			TechDamage = named.Contains( "TechDamagePercent" ) ? Value( "TechDamagePercent" ) : 0f,
			OwnPenalty = Take( "OutgoingDamagePenaltyPercent", innateOnly: true ),
			// Goose Egg keeps its payout in the active section because it is the item's one number, but the game
			// pays it while the egg is carried: read it wherever the section puts it.
			Gold = Value( "BonusGoldPerMinute" ),
		};
	}

	/// <summary>
	/// Whether a bought item does anything beyond a gear stat the store sums: an on-hit proc, a health gate, kill
	/// stacks, a passive barrier, an ability-driven passive, or an ability surface it lends the hero. The shop's
	/// own report asks this instead of guessing from a listing's stat table.
	/// </summary>
	public bool Owns( string key )
		=> !string.IsNullOrEmpty( key ) && EffectsOf( DeadlockVData.Find( "scripts/abilities.vdata" )?.Get( key ) ) is { Length: > 0 };

	/// <summary>
	/// Every surface an item's own VData makes this mount write, named by the field it writes: the statuses and
	/// hits its on-hit proc leaves on the victim, the health it heals its holder, the hero fields an ability passive
	/// lends the casts, and the gear totals a conditional, a kill stack or a barrier moves. Empty means the listing
	/// is stats and nothing else. The same readers that register the effects build the list, so an effect that
	/// stopped registering stops being named, and the shop publishes it on the listing for a sweep to read without
	/// a scene.
	/// </summary>
	public static string[] EffectsOf( KVObject data )
	{
		if ( data is null ) return [];
		var surfaces = new List<string>();
		void Add( string surface )
		{
			if ( !surfaces.Contains( surface ) ) surfaces.Add( surface );
		}

		if ( ReadProc( null, data ) is { } proc )
		{
			if ( proc.SlowPercent > 0f ) Add( "victim.SlowPercent" );
			if ( proc.DamageTakenPercent > 0f ) Add( "victim.DamageTakenPercent" );
			if ( proc.DamageDealtPenalty < 0f ) Add( "victim.DamageDealtPercent" );
			if ( proc.FireRateSlow > 0f ) Add( "victim.FireRatePercent" );
			if ( proc.HealAmpReceive < 0f ) Add( "victim.HealAmpReceivePercent" );
			if ( proc.HealAmpRegen < 0f ) Add( "victim.HealAmpRegenPercent" );
			if ( proc.TechPowerPenalty < 0f ) Add( "victim.TechPowerPercent" );
			if ( proc.SpiritDamage > 0f ) Add( "victim.Damage" );
			if ( proc.DotPercent > 0f ) Add( "victim.DamagePerSecond" );
			if ( proc.ChainChance > 0f ) Add( "victim.ChainDamage" );
			if ( proc.HealFlat > 0f || proc.HealPct > 0f ) Add( "hero.Health" );
		}

		var surface = SurfaceOf( data );
		if ( surface.Range != 0f ) Add( "hero.GearAbilityRange" );
		if ( surface.Radius != 0f ) Add( "hero.GearAbilityRadius" );
		if ( surface.Duration != 0f ) Add( "hero.GearAbilityDuration" );
		if ( surface.Charges != 0f ) Add( "hero.GearAbilityCharges" );
		if ( surface.ChargeGap != 0f ) Add( "hero.GearChargeInterval" );
		if ( surface.ChargedCdr != 0f ) Add( "hero.GearChargedCooldown" );
		if ( surface.ParryCdr != 0f ) Add( "hero.ParryCooldownReduction" );
		if ( surface.Lifesteal != 0f ) Add( "hero.GearTechLifesteal" );
		if ( surface.TechDamage != 0f ) Add( "hero.GearTechDamage" );
		if ( surface.OwnPenalty != 0f ) Add( "hero.GearAllDamagePercent" );

		if ( ReadAbilityProc( null, data ) is { } ability )
		{
			if ( ability.EchoPercent > 0f ) Add( "victim.EchoDamage" );
			if ( ability.BurstDamage > 0f ) Add( "victim.Damage" );
			if ( ability.BurnDps > 0f ) Add( "victim.DamagePerSecond" );
			if ( ability.BurnHealPenalty < 0f ) Add( "victim.HealAmpReceivePercent" );
			if ( ability.BurnHealRegenPenalty < 0f ) Add( "victim.HealAmpRegenPercent" );
			if ( ability.WeaponPowerPerStack > 0f ) Add( "hero.GearDamage" );
		}
		if ( ReadBarrierProc( null, data ) is not null ) Add( "hero.Barrier" );
		if ( ReadCounterspell( null, data ) is not null ) Add( "hero.SpellParryWindow" );
		if ( ReadKillStacks( null, data ) is { } stacks )
		{
			if ( stacks.ClipPer > 0 ) Add( "hero.GearClipBonus" );
			if ( stacks.RatePer > 0 ) Add( "hero.GearFireRate" );
		}
		foreach ( var conditional in ReadConditionals( null, data ) )
		{
			if ( conditional.Kind == ConditionKind.NoDamageRegen ) Add( "hero.Health" );
			foreach ( var stat in conditional.Stats ) Add( "hero." + GearField( stat.Kind ) );
		}
		// The stats a trigger pays for its own window reach the hero only when its moment fires.
		foreach ( var (_, kind, _, _) in TimedStats( data ) ) Add( "hero." + GearField( kind ) );

		var activation = data.GetStringProperty( "m_eAbilityActivation" ) ?? "";
		if ( activation.Contains( "PRESS", StringComparison.Ordinal ) || activation.Contains( "INSTANT_CAST", StringComparison.Ordinal ) )
			Add( "active" );
		return [.. surfaces];
	}

	// The hero field a conditional's stat lands in, as the store's own recalculation writes it.
	private static string GearField( StatKind kind ) => kind switch
	{
		StatKind.Damage => "GearDamage",
		StatKind.FireRate => "GearFireRate",
		StatKind.MoveSpeed => "GearMoveSpeed",
		StatKind.Sprint => "GearSprint",
		StatKind.Spirit => "TechPower",
		StatKind.Cooldown => "GearCooldownReduction",
		StatKind.Clip => "GearClipBonus",
		StatKind.ClipPercent => "GearClipPercent",
		StatKind.Health => "GearHealth",
		StatKind.BulletResist => "GearBulletResist",
		StatKind.TechResist => "GearTechResist",
		StatKind.MeleeDamage => "GearMeleeDamage",
		StatKind.Lifesteal => "GearLifesteal",
		StatKind.Reload => "GearReloadSpeed",
		StatKind.AllDamage => "GearAllDamagePercent",
		StatKind.MeleeResist => "GearMeleeResist",
		StatKind.StatusResist => "GearStatusResist",
		StatKind.SlowResist => "GearSlowResist",
		StatKind.MoveShootPenalty => "GearMoveShootPenaltyReduction",
		StatKind.AbilityRange => "GearAbilityRange",
		StatKind.AbilityRadius => "GearAbilityRadius",
		_ => "GearHealth",
	};

	/// <summary>The ability-facing stats an item lends its holder, summed into the surface the hero reads.</summary>
	private void ReadAbilitySurface( KVObject data )
	{
		var surface = SurfaceOf( data );
		if ( surface.Any ) lendsSurface = true;
		abilityRange += surface.Range;
		abilityRadius += surface.Radius;
		abilityDuration += surface.Duration;
		bonusCharges += surface.Charges;
		chargeInterval += surface.ChargeGap;
		chargedCooldown += surface.ChargedCdr;
		parryCooldown += surface.ParryCdr;
		techLifesteal += surface.Lifesteal;
		techDamage += surface.TechDamage;
		outgoingPenalty += surface.OwnPenalty;
		goldPerMinute += surface.Gold;
	}

	/// <summary>Every property an item's tooltip sections of the given kinds name, whichever field it sits in.</summary>
	private static HashSet<string> NamedProperties( KVObject data, params string[] kinds )
	{
		var names = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var section in data["m_vecTooltipSectionInfo"]?.Values ?? [] )
		{
			var kind = section.GetStringProperty( "m_eAbilitySectionType" ) ?? "";
			if ( Array.IndexOf( kinds, kind ) < 0 ) continue;
			foreach ( var group in section["m_vecSectionAttributes"]?.Values ?? [] )
			{
				foreach ( var name in group["m_vecElevatedAbilityProperties"]?.Values ?? [] )
					if ( (string)name is { Length: > 0 } elevated ) names.Add( elevated );
				foreach ( var name in group["m_vecAbilityProperties"]?.Values ?? [] )
					if ( (string)name is { Length: > 0 } plain ) names.Add( plain );
				foreach ( var prop in group["m_vecImportantAbilityProperties"]?.Values ?? [] )
					if ( prop.GetStringProperty( "m_strImportantProperty" ) is { Length: > 0 } important ) names.Add( important );
			}
		}
		return names;
	}

	/// <summary>
	/// The passives that answer the hero's ability damage, read from each one's own VData properties into the
	/// fields <see cref="AbilityProc"/> names.
	/// </summary>
	private static AbilityProc ReadAbilityProc( string key, KVObject data )
	{
		var named = NamedProperties( data, "EArea_Innate", "EArea_Passive" );
		float Of( string name ) => DeadlockHeroData.AbilityProperty( data, name, 0f );
		var proc = new AbilityProc { Key = key };

		if ( named.Contains( "TechDamagePercent" ) )
		{
			proc.EchoPercent = Of( "TechDamagePercent" );
			proc.EchoDelay = Of( "DelayDuration" );
			proc.EchoRadius = Of( "Radius" );
			proc.EchoMinimum = Of( "MinimumDamage" );
			proc.EchoSlow = Of( "MovementSpeedSlow" );
			proc.EchoSlowDuration = Of( "DebuffDuration" );
			if ( proc.EchoSlowDuration <= 0f ) proc.EchoSlowDuration = MathF.Max( 1f, proc.EchoDelay );
		}
		if ( named.Contains( "AbilityChargeUpTime" ) )
		{
			proc.BurstDamage = Of( "Damage" );
			proc.BurstMinimum = Of( "MinimumDamage" );
			proc.BurstChargeTime = Of( "AbilityChargeUpTime" );
		}
		// Spirit Burn's threshold, but only when the item also names what the burn does: Weapon Shielding's
		// DamageThreshold is its barrier's, and its burn would be empty.
		if ( named.Contains( "DamageThreshold" ) && (Of( "DPS" ) > 0f || Of( "ExplosionDamage" ) > 0f) )
		{
			proc.BurnThreshold = Of( "DamageThreshold" );
			proc.BurnWindow = MathF.Max( .1f, Of( "DamageThresholdDuration" ) );
			proc.BurnDps = Of( "DPS" );
			proc.BurnScale = StatScale( data, "DPS" );
			proc.BurnDuration = Of( "DebuffDuration" );
			proc.BurnHealPenalty = Of( "HealAmpReceivePenaltyPercent" );
			proc.BurnHealRegenPenalty = Of( "HealAmpRegenPenaltyPercent" );
			proc.BurnExplosion = Of( "ExplosionDamage" );
			proc.BurnExplosionRadius = Of( "ExplosionRadius" );
			proc.BurnNonHeroPct = Of( "DamagePctVsNonHeroes" );
			if ( proc.BurnNonHeroPct <= 0f ) proc.BurnNonHeroPct = 100f;
			proc.BurnImmunity = Of( "ImmunityDuration" );
		}
		if ( named.Contains( "WeaponPowerPerStack" ) )
		{
			proc.WeaponPowerPerStack = Of( "WeaponPowerPerStack" );
			proc.WeaponPowerPerStackNonHero = Of( "WeaponPowerPerStackNonHero" );
			proc.NonHeroStackLimit = Math.Max( 1, (int)Of( "NonHeroStackLimit" ) );
			// The stacks' window is the item's own WeaponDamageBonusDuration; AbilityDuration is the fallback.
			proc.StackDuration = MathF.Max( 1f, Of( "WeaponDamageBonusDuration" ) > 0f ? Of( "WeaponDamageBonusDuration" ) : Of( "AbilityDuration" ) );
		}

		return proc.EchoPercent > 0f || proc.BurstDamage > 0f || proc.BurnThreshold > 0f || proc.WeaponPowerPerStack > 0f ? proc : null;
	}


	private static IEnumerable<Conditional> ReadConditionals( string key, KVObject data )
	{
		var properties = data.GetSubCollection( "m_mapAbilityProperties" );
		if ( properties is null ) yield break;

		if ( properties.GetSubCollection( "RestoreDelay" ) is { } delay && properties.GetSubCollection( "HealLifePercentOutOfCombat" ) is { } heal )
			yield return new Conditional
			{
				Key = key,
				Kind = ConditionKind.NoDamageRegen,
				Delay = PropertyValue( delay ),
				RegenPercent = PropertyValue( heal ),
			};

		KVObject gate = null;
		bool below = false;
		if ( properties.GetSubCollection( "LowHealthThreshold" ) is { } low ) { gate = low; below = true; }
		else if ( properties.GetSubCollection( "LifeThreshold" ) is { } life ) gate = life;
		else if ( properties.GetSubCollection( "HealthThreshold" ) is { } health ) gate = health;
		if ( gate is null ) yield break;

		var stats = new List<(StatKind, float)>();
		foreach ( var section in data["m_vecTooltipSectionInfo"]?.Values ?? [] )
		{
			if ( section.GetStringProperty( "m_eAbilitySectionType" ) != "EArea_Passive" ) continue;
			foreach ( var group in section["m_vecSectionAttributes"]?.Values ?? [] )
				foreach ( var prop in group["m_vecImportantAbilityProperties"]?.Values ?? [] )
				{
					var name = prop.GetStringProperty( "m_strImportantProperty" );
					if ( string.IsNullOrEmpty( name ) || properties.GetSubCollection( name ) is not { } property ) continue;
					if ( (StatKindOfName( name ) ?? StatKindOf( property )) is not { } kind ) continue;
					// Only the gated stat itself: the section also lists the threshold it gates on.
					if ( name.Contains( "Threshold", StringComparison.Ordinal ) ) continue;
					below |= name.Contains( "Below", StringComparison.Ordinal );
					stats.Add( (kind, DeadlockHeroData.AbilityProperty( data, name, 0f )) );
				}
		}
		if ( stats.Count == 0 ) yield break;

		yield return new Conditional
		{
			Key = key,
			Kind = below ? ConditionKind.BelowHealth : ConditionKind.AboveHealth,
			Threshold = PropertyValue( gate ),
			Duration = DeadlockHeroData.AbilityProperty( data, "AbilityDuration", 0f ),
			Cooldown = DeadlockHeroData.AbilityProperty( data, "AbilityCooldown", 0f ),
			Stats = [.. stats],
		};
	}

	/// <summary>
	/// The stats an item's data flags <c>ConditionallyApplied</c>, each with the window it rides. Such a stat is
	/// granted while one of the item's own effects runs, so the gear totals must not carry it. Empty when the item
	/// names no window, or no effect this mount answers - those stats stay in the worn totals, since nothing here
	/// would grant them.
	/// </summary>
	internal static (string Property, StatKind Kind, float Value, float Duration)[] TimedStats( KVObject data )
	{
		var properties = data?.GetSubCollection( "m_mapAbilityProperties" );
		if ( properties is null ) return [];
		var flagged = new List<(string Property, StatKind Kind, float Value)>();
		foreach ( var (name, property) in properties.Children )
		{
			if ( property.GetStringProperty( "m_eStatsUsageFlags" ) != "ConditionallyApplied" ) continue;
			if ( (StatKindOfName( name ) ?? StatKindOf( property )) is not { } kind ) continue;
			var value = PropertyValue( property );
			if ( value == 0f ) continue;
			flagged.Add( (name, kind, value) );
		}
		if ( flagged.Count == 0 ) return [];
		var duration = Duration( data );
		// Where the moment's own key names the window, that is the window: Veil Walker's move speed lasts as long as
		// the invisibility it rides, not the AbilityDuration 16 that no tooltip shows.
		if ( ReadTrigger( null, data ) is { Window: > 0f } moment ) duration = moment.Window;
		if ( duration <= 0f ) duration = DeadlockHeroData.AbilityProperty( data, "MovementSpeedBonusDuration", 0f );
		if ( duration <= 0f || !Answered( data ) ) return [];
		return [.. flagged.Select( stat => (stat.Property, stat.Kind, stat.Value, duration) )];
	}

	/// <summary>
	/// The moment an item's conditional stats wait on, read from the modifier the item names for it. A watcher's
	/// class says which hit it answers; ProcRadius is the reach a close-range proc lands inside, and the item's
	/// AbilityDuration is the window a dash jump leaves for the next ability.
	/// </summary>
	private static Trigger ReadTrigger( string key, KVObject data )
	{
		foreach ( var name in ModifierNames( data ) )
		{
			switch ( name )
			{
				case "modifier_headhunter_watcher":
					return new Trigger
					{
						Key = key,
						Kind = TriggerKind.Headshot,
						BonusDamage = DeadlockHeroData.AbilityProperty( data, "HeadShotBonusDamage", 0f ),
						HealPercent = DeadlockHeroData.AbilityProperty( data, "HealPercentPerHeadshot", 0f ),
					};
				case "modifier_burst_fire_buff": return new Trigger { Key = key, Kind = TriggerKind.BulletHit };
				case "modifier_rebuttal_watcher":
					return new Trigger
					{
						Key = key,
						Kind = TriggerKind.Parried,
						Share = DeadlockHeroData.AbilityProperty( data, "ParrySuccessHealPercentage", 0f ),
					};
				case "modifier_kinetic_sash": return new Trigger { Key = key, Kind = TriggerKind.DashJump };
				case "modifier_backstabber_watcher":
					var reach = DeadlockHeroData.AbilityProperty( data, "ProcRadius", 0f );
					if ( reach <= 0f ) return null;
					return new Trigger { Key = key, Kind = TriggerKind.CloseRange, Reach = reach };
				case "modifier_arcane_surge":
					var window = DeadlockHeroData.AbilityProperty( data, "AbilityDuration", 0f );
					if ( window <= 0f ) return null;
					return new Trigger { Key = key, Kind = TriggerKind.DashJumpCast, Window = window };
				case "modifier_veil_walker_watcher":
					// The invisibility's own length is also the move speed's: its modifier is DurationExtendible and
					// rides the invisibility, and AbilityDuration 16 is on nothing this item shows the player - the
					// passive section's own numbers are InvisDuration 8 and AbilityCooldown 15.
					var invisibility = DeadlockHeroData.AbilityProperty( data, "InvisDuration", 0f );
					if ( invisibility <= 0f ) return null;
					return new Trigger
					{
						Key = key,
						Kind = TriggerKind.Veil,
						Window = invisibility,
						Cooldown = DeadlockHeroData.AbilityProperty( data, "AbilityCooldown", 0f ),
						Data = data,
					};
			}
		}

		// Active Reload's intrinsic is the generic base modifier, so its moment is named by the sound the window
		// opens with: one of the 251 shipped upgrade entries carries it.
		var grace = data.GetFloatProperty( "m_flGraceTime", 0f );
		if ( grace > 0f && data.GetStringProperty( "m_strWindowEnteredSound" ) is { Length: > 0 } )
			return new Trigger
			{
				Key = key,
				Kind = TriggerKind.ActiveReload,
				Grace = grace,
				Cooldown = DeadlockHeroData.AbilityProperty( data, "AbilityCooldown", 0f ),
				Data = data,
			};

		return null;
	}

	// The item's own modifier entries: the watchers it carries as intrinsics, and the buff a passive applies as a
	// named slot on the entry itself.
	private static IEnumerable<string> ModifierNames( KVObject data )
	{
		if ( data["m_AutoIntrinsicModifiers"] is { Count: > 0 } modifiers )
			for ( var index = 0; index < modifiers.Count; index++ )
				if ( modifiers[index]?.GetStringProperty( "_my_subclass_name" ) is { Length: > 0 } intrinsic )
					yield return intrinsic;
		foreach ( var slot in new[] { "m_BuffModifier", "m_SuccessModifier" } )
			if ( data.GetSubCollection( slot )?.GetStringProperty( "_my_subclass_name" ) is { Length: > 0 } named )
				yield return named;
	}

	// Whether this mount answers the event an item's conditional stats wait on: a press it fires, a barrier it
	// arms, a parry it catches, an on-hit proc, the kill stacks it counts, or a weapon hit one of the item's own
	// watchers names.
	private static bool Answered( KVObject data )
	{
		if ( ReadTrigger( null, data ) is not null ) return true;
		var activation = data.GetStringProperty( "m_eAbilityActivation" ) ?? "";
		if ( activation.Contains( "PRESS", StringComparison.Ordinal ) || activation.Contains( "INSTANT_CAST", StringComparison.Ordinal ) ) return true;
		if ( ReadBarrierProc( null, data ) is not null ) return true;
		if ( DeadlockHeroData.AbilityProperty( data, "SpellParryDuration", 0f ) > 0f ) return true;
		if ( ReadProc( null, data ) is not null ) return true;
		return ReadKillStacks( null, data ) is not null;
	}

	// The item VData keeps values as text, meters with an m suffix, the same way DeadlockHeroData.AbilityProperty
	// reads them off an ability.
	private static float PropertyValue( KVObject property )
	{
		if ( property["m_strValue"] is not { } value ) return 0f;
		var text = value.ToString().Trim();
		var scale = 1f;
		if ( text.EndsWith( 'm' ) )
		{
			text = text[..^1];
			scale = DeadlockHeroData.UnitsPerMeter;
		}
		return float.TryParse( text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number ) ? number * scale : 0f;
	}

	private static StatKind? StatKindOf( KVObject property ) => property.GetStringProperty( "m_eProvidedPropertyType" ) switch
	{
		"MODIFIER_VALUE_WEAPON_DAMAGE_INCREASE" => StatKind.Damage,
		"MODIFIER_VALUE_FIRE_RATE" => StatKind.FireRate,
		"MODIFIER_VALUE_MOVEMENT_SPEED_MAX" => StatKind.MoveSpeed,
		"MODIFIER_VALUE_SPRINT_SPEED_BONUS" => StatKind.Sprint,
		"MODIFIER_VALUE_TECH_POWER" => StatKind.Spirit,
		"MODIFIER_VALUE_COOLDOWN_REDUCTION_PERCENTAGE" => StatKind.Cooldown,
		"MODIFIER_VALUE_AMMO_CLIP_SIZE" => StatKind.Clip,
		"MODIFIER_VALUE_AMMO_CLIP_SIZE_PERCENT" => StatKind.ClipPercent,
		"MODIFIER_VALUE_HEALTH_MAX" => StatKind.Health,
		"MODIFIER_VALUE_BULLET_ARMOR_DAMAGE_RESIST" => StatKind.BulletResist,
		"MODIFIER_VALUE_TECH_RESIST" => StatKind.TechResist,
		"MODIFIER_VALUE_MELEE_DAMAGE_INCREASE" => StatKind.MeleeDamage,
		"MODIFIER_VALUE_BULLET_LIFESTEAL" => StatKind.Lifesteal,
		"MODIFIER_VALUE_RELOAD_SPEED" => StatKind.Reload,
		"MODIFIER_VALUE_ALL_DAMAGE_MULTIPLIER" => StatKind.AllDamage,
		"MODIFIER_VALUE_MELEE_RESIST" => StatKind.MeleeResist,
		"MODIFIER_VALUE_STATUS_RESISTANCE" => StatKind.StatusResist,
		"MODIFIER_VALUE_MOVEMENT_SLOW_RESISTANCE" => StatKind.SlowResist,
		"MODIFIER_VALUE_MOVEMENT_SPEED_WHILE_SHOOTING_PENALTY_REDUCTION_PERCENT" => StatKind.MoveShootPenalty,
		_ => null,
	};

	// The active-buff properties carry no provided type of their own; their names are the game's own labels for
	// the same stats, and a few gated passives (BulletResistBelowThreshold) name their stat only this way.
	private static StatKind? StatKindOfName( string name ) => name switch
	{
		"ActiveBonusMoveSpeed" or "BonusMoveSpeed" or "FervorMovespeed" => StatKind.MoveSpeed,
		"ActiveBonusFireRate" or "BonusFireRate" or "FervorFireRate" or "ActivatedFireRate" or "FireRateBonus" => StatKind.FireRate,
		"ActiveBonusLifesteal" => StatKind.Lifesteal,
		"BuffBulletResist" or "BulletResist" or "BulletResistBelowThreshold" or "BulletResistPerStack" => StatKind.BulletResist,
		"BuffTechResist" or "TechResist" or "TechResistBelowThreshold" => StatKind.TechResist,
		"BonusMeleeDamagePercent" => StatKind.MeleeDamage,
		"BonusSpirit" or "TechPower" => StatKind.Spirit,
		"ActiveReloadPercent" => StatKind.Reload,
		"StatusResistancePercent" => StatKind.StatusResist,
		"SlowResistancePercent" => StatKind.SlowResist,
		"BonusHealth" => StatKind.Health,
		"BaseAttackDamagePercent" => StatKind.Damage,
		"BonusSprintSpeed" => StatKind.Sprint,
		"BonusClipSizePercent" => StatKind.ClipPercent,
		"BonusClipSize" => StatKind.Clip,
		// Arcane Surge holds its range and radius pair under the buff's own names; the worn surface uses the
		// unsuffixed ones (Magic Reach), so nothing else reads these.
		"TechRangeMultiplierBuff" => StatKind.AbilityRange,
		"TechRadiusMultiplierBuff" => StatKind.AbilityRadius,
		_ => null,
	};

	private static float StatScale( KVObject data, string property )
		=> data.GetSubCollection( "m_mapAbilityProperties" )?.GetSubCollection( property )?
			.GetSubCollection( "m_subclassScaleFunction" )?.GetFloatProperty( "m_flStatScale" ) ?? 0f;
}
