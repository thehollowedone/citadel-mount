using System;
using System.Collections.Generic;
using System.Linq;

namespace Deadlock;

// The passives the playable heroes bind, each driven by its own ability entry in scripts/abilities.vdata, and the
// one Necro does not bind yet (the wither, reached only by a slot that names that entry). Every one activates on
// CITADEL_ABILITY_ACTIVATION_PASSIVE, so none is ever cast; a payload this package cannot reach is named in the
// class.

/// <summary>
/// Infernus' Afterburn (ability_afterburn): a bullet leaves a charge on its victim - BuildUpBulletPercentPerHit
/// (8.1), CritBuildup (15.4) on a headshot - and a full charge sets the victim burning for DPS (14, 0.66 a point
/// of spirit) over BurnDuration (3), wearing the burn modifier's own particle. A charge nobody tops up drains over
/// BuildUpDuration (17) once RefillDuration (0.5) has passed since the last hit. The melee charges
/// (m_flLightMeleeBuildUp, m_flHeavyMeleeBuildUp) ride the melee strike, which reports no hit to this layer.
/// </summary>
public sealed class DeadlockAfterburn : DeadlockPassive
{
	private readonly List<(GameObject Target, float Amount, float At)> charges = [];

	public DeadlockAfterburn( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	internal override void OnPrimaryHit( GameObject target, float damage, bool headshot )
	{
		if ( !Alive || !target.IsValid() || !IsEnemy( target ) ) return;

		var amount = headshot ? Property( "CritBuildup", 15.4f ) : Property( "BuildUpBulletPercentPerHit", 8.1f );
		var index = charges.FindIndex( c => c.Target == target );
		var charge = (Target: target, Amount: amount, At: Time.Now);
		if ( index >= 0 )
		{
			charge.Amount += charges[index].Amount;
			charges[index] = charge;
		}
		else
		{
			charges.Add( charge );
		}

		if ( charge.Amount < 100f ) return;
		charges.Remove( charge );
		Burn( target );
	}

	internal override void Tick( float dt )
	{
		if ( charges.Count == 0 ) return;

		var delay = Property( "RefillDuration", 0.5f );
		var drain = 100f / MathF.Max( Property( "BuildUpDuration", 17f ), 0.5f ) * dt;
		for ( var i = charges.Count - 1; i >= 0; i-- )
		{
			var charge = charges[i];
			if ( !charge.Target.IsValid() )
			{
				charges.RemoveAt( i );
				continue;
			}
			if ( Time.Now - charge.At > delay )
				charge.Amount = MathF.Max( 0f, charge.Amount - drain );
			if ( charge.Amount <= 0f ) charges.RemoveAt( i );
			else charges[i] = charge;
		}
	}

	internal override void Release() => charges.Clear();

	private void Burn( GameObject target )
	{
		var dot = FirstIntrinsic?.GetSubCollection( "m_AfterburnDotModifier" );
		Play( FirstIntrinsic?.GetStringProperty( "m_sAfterburnExplodeParticle" ), target.WorldPosition, Rotation.Identity );
		Sound( dot?.GetStringProperty( "m_strAfterburnHitSound" ), target.WorldPosition );
		DeadlockStatus.Apply( target, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = dot?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
			Duration = Property( "BurnDuration", Property( "BurnDurationBase", 3f ) ),
			DamagePerSecond = Scaled( "DPS", Property( "DPS", 14f ) ),
			TickInterval = MathF.Max( Property( "TickRate", 0.5f ), 0.05f ),
			Particle = dot?.GetStringProperty( "m_sAfterburnParticle" ),
		} );
	}
}

/// <summary>
/// Abrams' Beefy (citadel_ability_passive_beefy): BonusHealthRegen (1) a second, and RegenIncomingDamagePercent
/// (13) of every hit taken paid back over RegenIncomingDamageDuration (20) at RegenDamageInterval (1). Its
/// BonusMaxHealth is 0 at the ability's base level and the mount models no ability levels, so there is no
/// max-health share to add; NonHeroHealPct (40) halves nothing this layer can see, since the mount's heals carry
/// no source.
/// </summary>
public sealed class DeadlockBeefy : DeadlockPassive
{
	private float owed;
	private float sinceHealParticle;

	public DeadlockBeefy( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	internal override float HealthRegen => Property( "BonusHealthRegen", 1f );

	internal override void OnDamaged( float damage )
	{
		if ( !Alive || damage <= 0f ) return;
		owed += damage * Property( "RegenIncomingDamagePercent", 13f ) * 0.01f;
	}

	internal override void Tick( float dt )
	{
		if ( !Alive || owed <= 0f ) return;

		var window = MathF.Max( Property( "RegenIncomingDamageDuration", 20f ), 0.1f );
		var payback = MathF.Min( owed, owed * dt / window );
		if ( payback <= 0f ) return;

		owed -= payback;
		Hero.Heal( payback );

		// The heal's particle stands once per RegenDamageInterval (1 s), not once a frame for the whole window.
		sinceHealParticle += dt;
		var interval = MathF.Max( Property( "RegenDamageInterval", 1f ), 0.05f );
		if ( sinceHealParticle < interval ) return;
		sinceHealParticle = 0f;
		Play( Slot.Data?.GetStringProperty( "m_HealParticle" ), Hero.WorldPosition, Hero.WorldRotation, true );
	}

	internal override void Release()
	{
		owed = 0f;
		sinceHealParticle = 0f;
	}
}

/// <summary>
/// Haze's Stacking Damage (ability_stacking_damage): every hit adds a stack (HeadshotStacks 3 on a headshot), each
/// stack adds DamageBonusFixedPerStack (0.2) to her weapon damage, to MaxStacks (40), and the stacks are gone once
/// AbilityDuration (6) has passed without a hit. The entry's ProcDamage is 0 and it names no proc particle, so the
/// stacks are the damage and nothing fires on them.
/// </summary>
public sealed class DeadlockStackingDamage : DeadlockPassive
{
	private float stacks;
	private float lastHitAt;

	public DeadlockStackingDamage( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	internal override float DamageBonus => stacks * Scaled( "DamageBonusFixedPerStack", Property( "DamageBonusFixedPerStack", 0.2f ) );

	internal override void OnPrimaryHit( GameObject target, float damage, bool headshot )
	{
		if ( !Alive ) return;
		stacks = MathF.Min( Property( "MaxStacks", 40f ), stacks + (headshot ? Property( "HeadshotStacks", 3f ) : 1f) );
		lastHitAt = Time.Now;
	}

	internal override void Tick( float dt )
	{
		if ( stacks <= 0f ) return;
		if ( !Alive )
		{
			stacks = 0f;
			return;
		}

		var timer = MathF.Max( Property( "AbilityDuration", 6f ), 0.1f );
		if ( Time.Now - lastHitAt > timer )
			stacks = MathF.Max( 0f, stacks - Property( "MaxStacks", 40f ) / timer * dt );
	}

	internal override void Release() => stacks = 0f;
}

/// <summary>
/// Holliday's Crackshot (ability_crackshot): a headshot sets off the shot's explosion - Damage (55, 0.9 a point of
/// spirit) in ExplosionRadius (2m) and the FadingSlowPercent (40) slow for DebuffDuration (2) - once per
/// AbilityCooldown (20), wearing the ability's own impact, victim and slow particles. The ability activates on
/// PASSIVE: it has no key, which is why its slot starts no cast. Its BulletResistReduction (0 at base) has no
/// reader in this package, and AbilityCooldownPerHeadshot refunds a cooldown the mount starts at the ability's
/// own rather than per headshot.
/// </summary>
public sealed class DeadlockCrackshot : DeadlockPassive
{
	private float readyAt;

	public DeadlockCrackshot( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	internal override void OnPrimaryHit( GameObject target, float damage, bool headshot )
	{
		if ( !Alive || !headshot || Time.Now < readyAt || !target.IsValid() || !IsEnemy( target ) ) return;
		readyAt = Time.Now + Property( "AbilityCooldown", 20f );

		var radius = Property( "ExplosionRadius", 2f * DeadlockHeroData.UnitsPerMeter );
		var at = target.WorldPosition + Vector3.Up * 32f;
		Play( Slot.Data?.GetStringProperty( "m_ExplosionParticle" ), at, Rotation.Identity );
		Play( Slot.Data?.GetStringProperty( "m_ExplosionVictimParticle" ), at, Rotation.Identity, parent: target );
		Sound( Slot.Data?.GetStringProperty( "m_HeadShotConfirmationSound" ), at );

		var slow = Modifier( "m_DebuffModifier" );
		DamageAround( at, radius, Scaled( "Damage", Property( "Damage", 55f ) ), new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = slow?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
			Duration = Property( "DebuffDuration", 2f ),
			SlowPercent = Property( "FadingSlowPercent", 40f ),
			Particle = slow?.GetStringProperty( "m_strParticleEffect" ),
		} );
	}

	internal override void Release() => readyAt = 0f;
}

/// <summary>
/// Vyper's Snake Dash (ability_snake_dash): a slide passive with one number, SlideScale (15), read here as 15% more
/// slide. The entry names no damage, no proc and no projectile, and its Stamina, SlideResist and KnockupImmune
/// fields are all 0 in this VData; the barrier the game's slide buff can carry (CombatBarrier) is 0 at base and
/// paid only by the ability's third upgrade tier.
/// </summary>
public sealed class DeadlockSnakeDash : DeadlockPassive
{
	public DeadlockSnakeDash( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	internal override float SlideScale => 1f + Property( "SlideScale", 15f ) * 0.01f;
}

/// <summary>
/// Mina's Lovebites (ability_vampirebat_lovebites): every bullet carries MagicDamagePerBullet (4, 0.09 a point of
/// spirit) of its own and BuildUpPerShot (18.4) of buildup on its victim; a full charge spends BonusDamage (45,
/// 1.5 a point) on the victim, no more than once per PerTargetCooldown (10) per target. The entry names no heal
/// anywhere - the buff the proc grants is BonusFireRate, which the mount's weapon doesn't take from here.
/// </summary>
public sealed class DeadlockLovebites : DeadlockPassive
{
	private readonly List<(GameObject Target, float Amount, float At)> buildup = [];
	private readonly Dictionary<GameObject, float> spent = [];

	public DeadlockLovebites( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	internal override void OnPrimaryHit( GameObject target, float damage, bool headshot )
	{
		if ( !Alive || !target.IsValid() || !IsEnemy( target ) ) return;

		Damage( target, Scaled( "MagicDamagePerBullet", Property( "MagicDamagePerBullet", 4f ) ) );

		var growth = Property( "BuildUpPerShot", 18.4f ) * (headshot ? Property( "BuildUpHeadshotBonus", 1.5f ) : 1f);
		var index = buildup.FindIndex( b => b.Target == target );
		var entry = (Target: target, Amount: growth, At: Time.Now);
		if ( index >= 0 )
		{
			entry.Amount += buildup[index].Amount;
			buildup[index] = entry;
		}
		else
		{
			buildup.Add( entry );
		}

		if ( entry.Amount < 100f ) return;
		buildup.Remove( entry );
		Proc( target );
	}

	internal override void Tick( float dt )
	{
		// A charge that stops being fed drains over BuildUpDuration, the game's own buildup mode.
		if ( buildup.Count == 0 ) return;
		var drain = 100f / MathF.Max( Property( "BuildUpDuration", 5f ), 0.5f ) * dt;
		for ( var i = buildup.Count - 1; i >= 0; i-- )
		{
			var entry = buildup[i];
			if ( !entry.Target.IsValid() )
			{
				buildup.RemoveAt( i );
				continue;
			}
			entry.Amount = MathF.Max( 0f, entry.Amount - drain );
			if ( entry.Amount <= 0f ) buildup.RemoveAt( i );
			else buildup[i] = entry;
		}
	}

	internal override void Release()
	{
		buildup.Clear();
		spent.Clear();
	}

	private void Proc( GameObject target )
	{
		// One proc per target per PerTargetCooldown: a charge that fills again inside the window pays nothing.
		var cooldown = Property( "PerTargetCooldown", 10f );
		if ( spent.TryGetValue( target, out var at ) && Time.Now - at < cooldown ) return;
		foreach ( var unit in spent.Where( s => Time.Now - s.Value >= cooldown ).Select( s => s.Key ).ToArray() )
			spent.Remove( unit );
		spent[target] = Time.Now;

		var proc = Modifier( "m_DamageProcModifier" );
		Play( proc?.GetStringProperty( "m_strParticleEffect" ), target.WorldPosition + Vector3.Up * 32f, Rotation.Identity );
		Sound( proc?.GetStringProperty( "m_strProcHitSound" ), target.WorldPosition );
		Damage( target, Scaled( "BonusDamage", Property( "BonusDamage", 45f ) ) );
	}
}

/// <summary>
/// Drifter's Hunger (ability_drifter_hunger): a victim with none of its own side within IsolationRange (20m) takes
/// AmpDamagePercent (15) more of Drifter's weapon damage, and killing one gives WeaponDmgPerIsolationKill (3) of
/// weapon damage for KillDuration (300). The entry's invisibility arm (InvisDuration, SpottedRadius, the invis
/// modifier's particles) rides a stealth system this package doesn't have, and its fields are 0 besides.
/// </summary>
public sealed class DeadlockHunger : DeadlockPassive
{
	private const float MarkInterval = 1f;

	private readonly List<(float Damage, float At)> kills = [];
	private readonly List<(GameObject Target, float At)> marked = [];

	public DeadlockHunger( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	internal override float DamageBonus
	{
		get
		{
			var total = 0f;
			foreach ( var (damage, _) in kills ) total += damage;
			return total;
		}
	}

	internal override float DamageScale( GameObject target )
	{
		if ( !Alive || target is null || !target.IsValid() ) return 1f;
		return IsIsolated( target ) ? 1f + Property( "AmpDamagePercent", 15f ) * 0.01f : 1f;
	}

	internal override void OnPrimaryHit( GameObject target, float damage, bool headshot )
	{
		// The target marker is the game's own "this one is alone" flag; it stands a second rather than once a bullet.
		if ( !Alive || !target.IsValid() || !IsIsolated( target ) ) return;
		var index = marked.FindIndex( m => m.Target == target );
		if ( index >= 0 && Time.Now - marked[index].At < MarkInterval ) return;
		if ( index >= 0 ) marked[index] = (target, Time.Now);
		else marked.Add( (target, Time.Now) );
		Play( Modifier( "m_TargetModifier" )?.GetStringProperty( "m_HungerTargetParticle" ), target.WorldPosition + Vector3.Up * 32f, Rotation.Identity );
	}

	internal override void OnKill( GameObject victim )
	{
		if ( !Alive || victim is null || !IsIsolated( victim ) ) return;

		kills.Add( (Property( "WeaponDmgPerIsolationKill", 3f ), Time.Now) );
		Play( Modifier( "m_TargetModifier" )?.GetStringProperty( "m_HungerTargetKillParticle" ), victim.WorldPosition, Rotation.Identity );
		Sound( Slot.Data?.GetStringProperty( "m_strStackGainedSound" ) );
	}

	internal override void Tick( float dt )
	{
		var duration = Property( "KillDuration", 300f );
		for ( var i = kills.Count - 1; i >= 0; i-- )
			if ( Time.Now - kills[i].At > duration )
				kills.RemoveAt( i );

		for ( var i = marked.Count - 1; i >= 0; i-- )
			if ( !marked[i].Target.IsValid() || Time.Now - marked[i].At > MarkInterval * 2f )
				marked.RemoveAt( i );
	}

	internal override void Release()
	{
		kills.Clear();
		marked.Clear();
	}

	/// <summary>Whether a unit has none of its own side within the isolation range (nothing friendly is near).</summary>
	private bool IsIsolated( GameObject unit )
	{
		var reach = Property( "IsolationRange", 20f * DeadlockHeroData.UnitsPerMeter );
		foreach ( var other in Hero.Scene.FindInPhysics( new Sphere( unit.WorldPosition, reach ) ) )
		{
			if ( !other.IsValid() || other == unit || other == Hero.GameObject || unit.IsDescendant( other ) ) continue;
			if ( other.GetComponentInParent<Component.IDamageable>() is null ) continue;
			if ( IsEnemy( other ) ) continue;
			return false;
		}
		return true;
	}
}

/// <summary>
/// Victor's Reanimation (ability_frank_revive): the ultimate is passive - it fires on his own death, once per
/// AbilityCooldown (240). After RespawnDelay (3) he is back at RespawnHealthPercent (50) and the reanimation bursts
/// for Damage (200, 2 a point of spirit) in Radius (18m), up to HalfHeight (15m), slowing what it catches by
/// SlowPercent (120) for SlowDuration (3) and stunning it for StunDuration (1.5).
/// </summary>
public sealed class DeadlockRevive : DeadlockPassive
{
	private bool pending;
	private float reviveAt;
	private float readyAt;

	public DeadlockRevive( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	internal override bool OnDeath()
	{
		if ( Time.Now < readyAt ) return false;

		pending = true;
		reviveAt = Time.Now + Property( "RespawnDelay", 3f );
		readyAt = Time.Now + Property( "AbilityCooldown", 240f );
		Play( Slot.Data?.GetStringProperty( "m_PreExplodeParticle" ), Hero.WorldPosition, Rotation.Identity );
		Sound( Modifier( "m_RevivingModifier" )?.GetStringProperty( "m_sStartSound" ) );
		return true;
	}

	internal override bool HoldRespawn()
	{
		if ( !pending ) return false;
		if ( Time.Now < reviveAt ) return true;

		pending = false;
		var at = Hero.WorldPosition;
		Hero.Revive( Property( "RespawnHealthPercent", 50f ) * 0.01f );
		Play( Slot.Data?.GetStringProperty( "m_ExplodeParticle" ), at, Rotation.Identity );
		Sound( Modifier( "m_RevivingModifier" )?.GetStringProperty( "m_sExpiredSound" ), at );
		DamageAround( at, Property( "Radius", 18f * DeadlockHeroData.UnitsPerMeter ),
			Scaled( "Damage", Property( "Damage", 200f ) ), new DeadlockStatusSpec
			{
				Attacker = Hero.GameObject,
				Name = Slot.Key,
				Duration = Property( "SlowDuration", 3f ),
				SlowPercent = Property( "SlowPercent", 120f ),
				Stunned = Property( "StunDuration", 1.5f ) > 0f,
				Particle = Modifier( "m_SlowModifier" )?.GetStringProperty( "m_strParticleEffect" ),
			}, Property( "HalfHeight", 15f * DeadlockHeroData.UnitsPerMeter ) );
		return false;
	}

	internal override void Release()
	{
		pending = false;
		readyAt = 0f;
	}

	// The reanimation's own window is the bar: RespawnDelay from the knockout to the burst, which is the whole of
	// what the player waits through with the hero down.
	internal override (string Name, float Elapsed, float Total, bool Channeling)? BarProgress
	{
		get
		{
			if ( !pending ) return null;
			float total = Property( "RespawnDelay", 3f );
			if ( total <= 0f ) return null;
			return (Slot.Key, Math.Clamp( total - (reviveAt - Time.Now), 0f, total ), total, false);
		}
	}
}

/// <summary>
/// Necro's Fear (ability_necro_fear): shooting one target for ShootDurationForMax (4) of sustained fire steals up to
/// MaxStolenAttackDamage (25, 0.25 a point of spirit) of its weapon damage and MaxStolenSpiritResist (10) of its
/// spirit resist, from up to MaxStolenTargets (3) targets at once, and the hold bleeds away at
/// ProgressLossPerSecond (1) after DelayBeforeLoss (0.5) without a hit. The entry carries no fear, no stun and no
/// damage proc (ProcDamage 0, the debuff modifier has no particle): the steal is the passive.
/// </summary>
public sealed class DeadlockStolenStats : DeadlockPassive
{
	private readonly List<(GameObject Target, float Held, float At)> hold = [];

	public DeadlockStolenStats( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	internal override float DamageBonus
		=> Fraction * Scaled( "MaxStolenAttackDamage", Property( "MaxStolenAttackDamage", 25f ) );

	internal override float TechResist
		=> Fraction * Property( "MaxStolenSpiritResist", 10f );

	internal override void OnPrimaryHit( GameObject target, float damage, bool headshot )
	{
		if ( !Alive || !target.IsValid() || !IsEnemy( target ) ) return;

		// Time under fire on this target is the progress: a hit on a target nobody has shot for a while starts over.
		var index = hold.FindIndex( h => h.Target == target );
		var at = index >= 0 ? hold[index].At : Time.Now;
		var entry = (Target: target, Held: MathF.Min( Time.Now - at, 1f ), At: Time.Now);
		if ( index >= 0 )
		{
			entry.Held += hold[index].Held;
			hold[index] = entry;
		}
		else
		{
			hold.Add( entry );
		}

		// Only the game's own number of targets stay held.
		var max = Math.Max( 1, (int)Property( "MaxStolenTargets", 3f ) );
		while ( hold.Count > max )
		{
			var weakest = 0;
			for ( var i = 1; i < hold.Count; i++ )
				if ( hold[i].Held < hold[weakest].Held )
					weakest = i;
			hold.RemoveAt( weakest );
		}
	}

	internal override void Tick( float dt )
	{
		if ( hold.Count == 0 ) return;

		var delay = Property( "DelayBeforeLoss", 0.5f );
		var loss = Property( "ProgressLossPerSecond", 1f ) * dt;
		var full = MathF.Max( Property( "ShootDurationForMax", 4f ), 0.1f );
		for ( var i = hold.Count - 1; i >= 0; i-- )
		{
			var entry = hold[i];
			if ( !entry.Target.IsValid() )
			{
				hold.RemoveAt( i );
				continue;
			}
			if ( Time.Now - entry.At <= delay ) continue;
			entry.Held = MathF.Min( full, MathF.Max( 0f, entry.Held - loss ) );
			if ( entry.Held <= 0f ) hold.RemoveAt( i );
			else hold[i] = entry;
		}
	}

	internal override void Release() => hold.Clear();

	/// <summary>How far the steal has come: the held time against the time full fire takes, 0 to 1.</summary>
	private float Fraction
	{
		get
		{
			var held = 0f;
			foreach ( var entry in hold ) held += entry.Held;
			return Math.Clamp( held / MathF.Max( Property( "ShootDurationForMax", 4f ), 0.1f ), 0f, 1f );
		}
	}
}

/// <summary>
/// Mirage's Sand Phantom (mirage_sand_phantom): every weapon hit rolls the phantom's proc (ProcChance 100, once a
/// ProcCooldown 2.75) and leaves a mark on the victim (<see cref="DeadlockDjinnMark"/>, up to MaxStacks 4, all
/// falling off together after VictimStackDuration 5). The mark that fills the last stack is consumed where it
/// stands: the victim takes ProcDamageBase (11, spirit-scaled at 0.35) times DMarkMultiplierPerStack (2) for each
/// mark it was carrying, wearing the game's applied and consume particles. The entry's RevealDuration (6) has no
/// field in the mount's statuses, so nothing here reveals the victim.
/// </summary>
public sealed class DeadlockSandPhantom : DeadlockPassive
{
	private float nextProc;

	public DeadlockSandPhantom( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	internal override void OnPrimaryHit( GameObject target, float damage, bool headshot )
	{
		if ( !Alive || !target.IsValid() || !IsEnemy( target ) ) return;
		if ( Time.Now < nextProc ) return;

		var chance = Property( "ProcChance", 100f );
		if ( chance < 100f && Random.Shared.NextSingle() * 100f > chance ) return;

		nextProc = Time.Now + MathF.Max( Property( "ProcCooldown", 2.75f ), 0.1f );
		DeadlockDjinnMark.Strike( Hero, target, MarkModifier, Math.Max( 1, (int)Property( "MaxStacks", 4f ) ),
			Property( "VictimStackDuration", 5f ), Scaled( "ProcDamageBase", Property( "ProcDamageBase", 11f ) ),
			Property( "DMarkMultiplierPerStack", 2f ) );
	}

	/// <summary>The victim modifier the ability's own proc entry carries, with the mark's particles.</summary>
	internal KVObject MarkModifier => FirstIntrinsic?.GetSubCollection( "m_PassiveVictimModifier" );
}

/// <summary>
/// Necro's Wither &amp; Die (ability_necro_wither): every weapon hit leaves a stack on the victim, each one
/// SlowPercentPerStack (0.5) of slow and TechArmorDamageReductionPerStack (-0.5) shed off its spirit resist, up to
/// MaxStacks (40), and a victim left StackDuration (4) without a hit loses the lot. A victim that dies while the
/// stacks ride it leaves Deadheads: SkullsOnPlayerKill (3) for a hero, SkullsOnKill (1) for anything else, each a
/// skull body (m_SkullModel at m_flSkullScale) that follows the caster and bites whatever comes within
/// TargetSearchRadius (5m) for Damage (20, 0.3 a point of spirit) on the entry's own hit cue, living SkullLifetime
/// (10) on its loop and its two ending cues. No hero binds the entry in this VData, so the passive is reachable
/// only when a slot names it, and <see cref="DeadlockPassive.Create"/> finds it by that name: its
/// ability_necro_hauntingskull class is Necro's jar, which is a cast this package already runs. The entry's other
/// stack fields (IncomingDamagePercentFromCasterPerStack, OutgoingDamagePercentPerStack) and its StacksToProcSkull
/// and SummonBuffDuration are 0 here, and the friendly chase's leash and acceleration
/// (m_flFriendlyChaseMaxDistance, m_flFriendlyChaseAcceleration) are not numbers the mount's summon walks to.
/// </summary>
public sealed class DeadlockWither : DeadlockPassive
{
	private readonly Dictionary<GameObject, (int Stacks, float At)> withered = [];
	private readonly List<GameObject> lapsed = [];

	public DeadlockWither( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	internal override void OnPrimaryHit( GameObject target, float damage, bool headshot )
	{
		if ( !Alive || !target.IsValid() || !IsEnemy( target ) ) return;

		var stacks = Math.Min( MaxStacks, Stacks( target ) + 1 );
		if ( stacks <= 0 ) return;

		// The game's stack is one modifier whose numbers grow, so each hit re-applies it under its own name and the
		// target keeps one slow and one spirit-resist shred carrying the count, refreshed for another StackDuration.
		var debuff = Modifier( "m_StackingDebuffModifier" );
		withered[target] = (stacks, Time.Now);
		DeadlockStatus.Apply( target, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = debuff?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
			Duration = Window,
			SlowPercent = stacks * Property( "SlowPercentPerStack", 0.5f ),
			TechResistPercent = stacks * Property( "TechArmorDamageReductionPerStack", -0.5f ),
			Particle = debuff?.GetStringProperty( "m_strParticleEffect" ),
		} );
	}

	// A victim that dies with the stacks still on it leaves the Deadheads behind: three for a hero, one for a body.
	internal override void OnKill( GameObject victim ) => Deadheads( victim, (int)Property( "SkullsOnPlayerKill", 3f ) );

	internal override void OnNpcKill( GameObject victim ) => Deadheads( victim, (int)Property( "SkullsOnKill", 1f ) );

	internal override void Tick( float dt )
	{
		if ( withered.Count == 0 ) return;

		lapsed.Clear();
		foreach ( var (unit, entry) in withered )
			if ( !unit.IsValid() || Time.Now - entry.At > Window )
				lapsed.Add( unit );
		foreach ( var unit in lapsed )
			withered.Remove( unit );
	}

	internal override void Release() => withered.Clear();

	/// <summary>Seconds a stack rides a victim before the whole count falls off.</summary>
	private float Window => MathF.Max( Property( "StackDuration", 4f ), 0.1f );

	private int MaxStacks => Math.Max( 1, (int)Property( "MaxStacks", 40f ) );

	/// <summary>How many stacks a victim still carries: none once Window has passed since the last hit.</summary>
	private int Stacks( GameObject target )
		=> target.IsValid() && withered.TryGetValue( target, out var entry ) && Time.Now - entry.At <= Window ? entry.Stacks : 0;

	private void Deadheads( GameObject victim, int count )
	{
		if ( !Alive || victim is null || count <= 0 || Stacks( victim ) <= 0 ) return;

		withered.Remove( victim );
		var at = victim.WorldPosition + Vector3.Up * 32f;
		var model = Slot.Data?.GetStringProperty( "m_SkullModel" );
		var scale = Slot.Data?.GetFloatProperty( "m_flSkullScale", 1f ) ?? 1f;
		var health = Scaled( "SummonHealth", Property( "SummonHealth", 20f ) );
		var reach = Scaled( "TargetSearchRadius", Property( "TargetSearchRadius", 5f * DeadlockHeroData.UnitsPerMeter ) );

		for ( var i = 0; i < count; i++ )
		{
			var offset = Rotation.FromYaw( i * 360f / count ).Forward * 32f;
			var body = DeadlockSummon.Spawn( Hero, at + offset, "Deadhead", model, health, scale, 32f );
			body.Host = Hero.GameObject;
			body.Speed = Slot.Data?.GetFloatProperty( "m_flFriendlyChaseMaxSpeed", 800f ) ?? 800f;
			body.Chase = true;
			body.SightRange = reach;
			body.Reach = 96f;
			body.Damage = Scaled( "Damage", Property( "Damage", 20f ) );
			body.AttackInterval = 1f;
			body.Lifetime = Property( "SkullLifetime", 10f );
			body.HitSound = Slot.Data?.GetStringProperty( "m_SkullHitSound" );

			var voice = DeadlockMapAudio.PlayEventLoop( Slot.Data?.GetStringProperty( "m_SkullLoopSound" ), body.GameObject, body.WorldPosition );
			body.Ended = ( ended, reason ) => Ended( ended, reason, voice );
		}
	}

	/// <summary>One Deadhead's ending: its loop stops, and the entry's cue plays for the way it went.</summary>
	private void Ended( DeadlockSummon body, DeadlockSummonEnd reason, DeadlockSoundVoice voice )
	{
		voice?.Stop();
		if ( !body.IsValid() || reason == DeadlockSummonEnd.Dismissed ) return;

		var cue = reason switch
		{
			DeadlockSummonEnd.Killed => Slot.Data?.GetStringProperty( "m_SkullKilledSound" ),
			DeadlockSummonEnd.Expired => Slot.Data?.GetStringProperty( "m_SkullLoopEndSound" ),
			_ => null,
		};

		Sound( cue, body.GameObject, body.WorldPosition );
		// A Deadhead outlives the caster it lost, and its particle rides the caster's own effect plumbing.
		if ( Hero.IsValid() )
			Play( Slot.Data?.GetStringProperty( "m_SkullExplodeParticle" ), body.WorldPosition, Rotation.Identity );
	}
}
