using System;
using System.Collections.Generic;
using Sandbox.Npcs;

namespace Deadlock;

/// <summary>
/// The hero's purchased active items and the conditional stats some passives gate on health. The game keeps both on
/// the item's own ability entry in scripts/abilities.vdata, which this reads at runtime through the mount. The store
/// creates one on the hero's GameObject next to itself and syncs what's equipped; the hero's input calls
/// <see cref="Use"/>, and the conditional totals ride the store's gear recalculation into the fields the hero
/// already reads. Actives whose effects need hero cooperation (teleports, silences, curses) are not implemented -
/// see the store report for the hook list.
/// </summary>
public sealed class DeadlockItemActives : Component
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
	}

	/// <summary>The totals one recalculation pass adds on top of the items' own stats.</summary>
	public struct Contribution
	{
		public float Damage, FireRate, MoveSpeed, Sprint, Spirit, Cooldown, Clip;
	}

	/// <summary>What a conditional passive waits for. On-hit procs are not here: the hero's fire and strike paths
	/// own the hit events, and until they call a hook nothing can consume them.</summary>
	private enum ConditionKind
	{
		// LifeThreshold and HealthThreshold gate stats above a health percent.
		AboveHealth,

		// LowHealthThreshold arms a timed burst on the crossing, with the item's cooldown before it re-arms.
		LowHealthBurst,

		// RestoreDelay plus HealLifePercentOutOfCombat: regen while nothing has damaged the hero for a while.
		NoDamageRegen,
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

	/// <summary>
	/// An on-hit proc an item carries: the game's own slow on every weapon hit of its kind, and the boxing
	/// glove's heal-on-melee (its flat and percent lifesteal, spirit-scaled the cast way, reduced against
	/// non-heroes by the item's own NonHeroHealPct). The VData's BuildUp fields carry a stacking rate the
	/// game applies in code this mount doesn't reach, so each hit applies the item's full slow instead.
	/// </summary>
	private sealed class Proc
	{
		public string Key;
		public KVObject Data;
		public bool Melee;
		public float SlowPercent, SlowDuration;
		public float HealFlat, HealFlatScale, HealPct, HealPctScale, NonHeroHealPct;
	}

	/// <summary>Glass Cannon's per-kill stacks: clip and fire rate per stack, lost on the holder's own death.</summary>
	private sealed class KillStacks
	{
		public string Key;
		public int ClipPer, RatePer, Max, Count;
	}

	// Timers survive a resync: buying a fifth item must not reset the fourth's cooldown.
	private readonly Dictionary<string, ActiveEntry> activeEntries = new( StringComparer.OrdinalIgnoreCase );
	private int nextSequence;
	private readonly Dictionary<string, Conditional> conditionals = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<string, KillStacks> killStacks = new( StringComparer.OrdinalIgnoreCase );
	private readonly List<ActiveEntry> activeOrder = [];
	private readonly List<Proc> procs = [];
	private readonly List<Buff> buffs = [];
	private readonly List<Blast> blasts = [];

	private DeadlockStore store;
	private DeadlockHero hero;
	private bool dirty;
	private float lastHealth = -1f;
	private float lastDamage;
	private readonly List<string> dropped = [];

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
		}
	}

	/// <summary>
	/// A weapon hit by the pawn's own hand: the bullet volley and the melee strike report here, and the items'
	/// on-hit procs answer. Only living enemy units proc - props, balls, allies and corpses don't, and ability
	/// or area damage stays out of it (the game's proc items are weapon mods).
	/// </summary>
	public static void NotifyHit( GameObject attacker, GameObject victim, float damage, bool melee )
	{
		if ( !Networking.IsHost || !attacker.IsValid() || !victim.IsValid() || damage <= 0f ) return;
		if ( attacker.GetComponentInParent<DeadlockItemActives>() is not { } actives || !actives.IsValid() ) return;
		if ( victim.GetComponentInParent<DeadlockHero>() is not { Active: true } &&
			victim.GetComponentInParent<BaseCombatNpc>() is not { Active: true } ) return;
		actives.ApplyProcs( victim, damage, melee );
	}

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

	private void ApplyProcs( GameObject victim, float damage, bool melee )
	{
		foreach ( var proc in procs )
		{
			if ( proc.Melee != melee ) continue;
			if ( store is { } team && team.Team( victim ) == team.Team( GameObject ) ) continue;
			if ( proc.SlowPercent > 0f && proc.SlowDuration > 0f )
				DeadlockStatus.Apply( victim, new DeadlockStatusSpec
				{
					Attacker = GameObject,
					Name = proc.Key,
					Duration = proc.SlowDuration,
					SlowPercent = proc.SlowPercent,
				} );
			if ( !hero.IsValid() ) continue;

			// The game heals lifesteal as a flat amount plus a share of the hit, both spirit-scaled, and
			// pays only its NonHeroHealPct fraction of the whole against non-heroes.
			float healed = 0f;
			if ( proc.HealFlat > 0f )
				healed += proc.HealFlat + store.TechPower( GameObject ) * proc.HealFlatScale;
			if ( proc.HealPct > 0f )
				healed += damage * (proc.HealPct + store.TechPower( GameObject ) * proc.HealPctScale) * .01f;
			if ( healed <= 0f ) continue;
			if ( victim.GetComponentInParent<DeadlockHero>() is not { Active: true } )
				healed *= proc.NonHeroHealPct * .01f;
			hero.Heal( healed );
		}
	}

	private void GainKillStack()
	{
		foreach ( var stacks in killStacks.Values )
		{
			if ( stacks.Count >= stacks.Max ) continue;
			stacks.Count++;
			dirty = true;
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

	/// <summary>
	/// Fires the index-th registered active (the order the items were equipped). False leaves the cooldown alone:
	/// no such index, still cooling down, or an effect that needs hero cooperation.
	/// </summary>
	public bool Use( int index )
	{
		if ( !Networking.IsHost || !hero.IsValid() || index < 0 || index >= activeOrder.Count ) return false;
		var entry = activeOrder[index];
		if ( Time.Now < entry.ReadyAt ) return false;

		bool used = UseHeal( entry ) || UseBlast( entry ) || UseBurst( entry );
		if ( !used ) return false;

		// Item cooldowns stand on their own: the game types item cooldown reduction apart from ability CDR and no
		// shop item carries it. Fast cooldowns (the practice button) shorten these with the rest.
		entry.ReadyAt = hero.FastCooldowns ? 0f : Time.Now + entry.Cooldown;
		return true;
	}

	// Healing Rite and Health Nova: TotalHealthRegen over RegenDuration, spirit-scaled the cast way, as a status so
	// the status host ticks the healing. BonusSprintSpeed rides the same window; AuraRadius extends the heal to
	// same-team heroes.
	private bool UseHeal( ActiveEntry entry )
	{
		var data = entry.Data;
		var duration = DeadlockHeroData.AbilityProperty( data, "RegenDuration", 0f );
		var total = DeadlockHeroData.AbilityProperty( data, "TotalHealthRegen", 0f );
		if ( duration <= 0f || total <= 0f ) return false;

		total += store.TechPower( GameObject ) * StatScale( data, "TotalHealthRegen" );
		ApplyHoT( GameObject, entry.Key, total, duration );

		var sprint = DeadlockHeroData.AbilityProperty( data, "BonusSprintSpeed", 0f );
		if ( sprint > 0f ) StartBuff( entry.Key, StatKind.Sprint, sprint, duration );

		var radius = DeadlockHeroData.AbilityProperty( data, "AuraRadius", 0f );
		if ( radius > 0f )
			foreach ( var ally in Scene.GetAllComponents<DeadlockHero>() )
			{
				if ( !ally.IsValid() || !ally.Active || ally == hero || ally.Health <= 0f ) continue;
				if ( ally.GameObject.WorldPosition.Distance( WorldPosition ) > radius ) continue;
				if ( store.Team( ally.GameObject ) != store.Team( GameObject ) ) continue;
				ApplyHoT( ally.GameObject, entry.Key, total, duration );
			}
		dirty = true;
		return true;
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
		if ( damage > 0f ) damage += store.TechPower( GameObject ) * StatScale( data, "Damage" );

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
			if ( !target.IsValid() || target == blast.Attacker || target.IsDescendant( blast.Attacker ) ) continue;
			if ( !blast.Hit.Add( target ) ) continue;
			if ( target.GetComponentInParent<Component.IDamageable>() is not { } receiver ) continue;
			if ( blast.Height > 0f && target.WorldPosition.z - blast.Origin.z > blast.Height ) continue;
			// The game's actives never touch their own side.
			if ( store is { } team && team.Team( target ) == team.Team( GameObject ) ) continue;

			if ( blast.Damage > 0f )
			{
				var hit = new DamageInfo { Attacker = blast.Attacker, Position = target.WorldPosition, Damage = blast.Damage };
				hit.Tags.Add( "ability" );
				hit.Tags.Add( "spirit" );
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

	// Fleetfoot's active: ActiveBonusMoveSpeed for AbilityDuration, as a timed move-speed buff.
	private bool UseBurst( ActiveEntry entry )
	{
		var speed = DeadlockHeroData.AbilityProperty( entry.Data, "ActiveBonusMoveSpeed", 0f );
		var duration = DeadlockHeroData.AbilityProperty( entry.Data, "AbilityDuration", 0f );
		if ( speed <= 0f || duration <= 0f ) return false;
		StartBuff( entry.Key, StatKind.MoveSpeed, speed, duration );
		dirty = true;
		return true;
	}

	private void StartBuff( string key, StatKind kind, float value, float duration )
	{
		// The game refreshes its own modifier instead of stacking a second; so does the status host above.
		for ( var i = 0; i < buffs.Count; i++ )
		{
			if ( buffs[i].Key != key || buffs[i].Kind != kind ) continue;
			buffs[i].Value = value;
			buffs[i].Until = Time.Now + duration;
			return;
		}
		buffs.Add( new Buff { Key = key, Kind = kind, Value = value, Until = Time.Now + duration } );
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || Scene.IsEditor || !hero.IsValid() ) return;

		// Damage taken (and only that - healing and respawns move health up) resets the no-damage clocks.
		var health = hero.Health;
		if ( lastHealth < 0f || health < lastHealth - .01f )
			lastDamage = Time.Now;
		lastHealth = health;

		TickBlasts();
		TickConditionals();

		if ( buffs.Count > 0 && buffs.RemoveAll( b => Time.Now >= b.Until ) > 0 )
			dirty = true;

		if ( !dirty ) return;
		dirty = false;
		store?.RecalculateGear( GameObject );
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
			}
		}

		// The actives' indices are the bindings the player learns: order them by when each was first registered,
		// so selling one never reshuffles the rest onto other keys.
		activeOrder.Sort( ( a, b ) => a.Sequence.CompareTo( b.Sequence ) );

		// Sold items leave the registry; a pawn with none left has no use for the component.
		foreach ( var key in activeEntries.Keys )
			if ( !seen.Contains( key ) )
				dropped.Add( key );
		foreach ( var key in dropped )
			activeEntries.Remove( key );
		dropped.Clear();
		foreach ( var id in conditionals.Keys )
			if ( !seen.Contains( id ) )
				dropped.Add( id );
		foreach ( var id in dropped )
			conditionals.Remove( id );
		dropped.Clear();
		procs.RemoveAll( p => !seen.Contains( p.Key + "#proc" ) );
		foreach ( var id in killStacks.Keys )
			if ( !seen.Contains( id ) )
				dropped.Add( id );
		foreach ( var id in dropped )
			killStacks.Remove( id );
		dropped.Clear();
		if ( activeEntries.Count == 0 && conditionals.Count == 0 && buffs.Count == 0 && blasts.Count == 0 && procs.Count == 0 && killStacks.Count == 0 )
			Destroy();
	}

	// An on-hit item slows what its owner's weapon hits. The melee items name themselves: the boxing glove is
	// the one entry carrying melee stats of its own, and everything else that slows is a bullet mod.
	private Proc ReadProc( string key, KVObject data )
	{
		var properties = data.GetSubCollection( "m_mapAbilityProperties" );
		if ( properties is null ) return null;
		var slowPercent = DeadlockHeroData.AbilityProperty( data, "SlowPercent", 0f );
		var slowDuration = DeadlockHeroData.AbilityProperty( data, "SlowDuration", 0f );
		if ( slowPercent <= 0f || slowDuration <= 0f ) return null;

		bool melee = properties.GetSubCollection( "BonusMeleeDamagePercent" ) is { } ||
			properties.GetSubCollection( "LightMeleeCooldownMult" ) is { };
		var proc = new Proc
		{
			Key = key,
			Data = data,
			Melee = melee,
			SlowPercent = slowPercent,
			SlowDuration = slowDuration,
		};

		// The boxing glove's heal: its flat and percent lifesteal, each with the spirit scale its own
		// scale function carries, and NonHeroHealPct reducing the whole against non-heroes.
		if ( melee )
		{
			proc.HealFlat = DeadlockHeroData.AbilityProperty( data, "LifestealHeal", 0f );
			proc.HealFlatScale = StatScale( data, "LifestealHeal" );
			proc.HealPct = DeadlockHeroData.AbilityProperty( data, "LifestealHealPercent", 0f );
			proc.HealPctScale = StatScale( data, "LifestealHealPercent" );
			proc.NonHeroHealPct = DeadlockHeroData.AbilityProperty( data, "NonHeroHealPct", 100f );
			if ( proc.NonHeroHealPct <= 0f ) proc.NonHeroHealPct = 100f;
		}
		return proc;
	}

	// Glass Cannon's stacks: clip and fire rate per kill, up to its own cap, lost on the holder's death.
	private KillStacks ReadKillStacks( string key, KVObject data )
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

	// An item can carry two gates at once (Chonky: the no-damage regen and an above-health move speed), so read
	// every one the entry names.
	private IEnumerable<Conditional> ReadConditionals( string key, KVObject data )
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
					if ( StatKindOf( property ) is not { } kind ) continue;
					stats.Add( (kind, DeadlockHeroData.AbilityProperty( data, name, 0f )) );
				}
		}
		if ( stats.Count == 0 ) yield break;

		yield return new Conditional
		{
			Key = key,
			Kind = below ? ConditionKind.LowHealthBurst : ConditionKind.AboveHealth,
			Threshold = PropertyValue( gate ),
			Duration = DeadlockHeroData.AbilityProperty( data, "AbilityDuration", 0f ),
			Cooldown = DeadlockHeroData.AbilityProperty( data, "AbilityCooldown", 0f ),
			Stats = [.. stats],
		};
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
		_ => null,
	};

	private static float StatScale( KVObject data, string property )
		=> data.GetSubCollection( "m_mapAbilityProperties" )?.GetSubCollection( property )?
			.GetSubCollection( "m_subclassScaleFunction" )?.GetFloatProperty( "m_flStatScale" ) ?? 0f;
}
