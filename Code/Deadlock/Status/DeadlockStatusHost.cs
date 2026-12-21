using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace Deadlock;

/// <summary>
/// The statuses one target carries, put there by <see cref="DeadlockStatus.Apply"/> and ticked until the last falls
/// off. Host only. Enforces what a component on the victim reaches by itself: an NPC's movement layer carries the
/// slow, a stun or a root disables its movement (a stun its senses too), a stun or a disarm puts its weapon away,
/// damage-taken amplification rides the damage events NPCs raise, and over-time effects tick through the target's own
/// damageable. A hero's own movement and actions, and the troopers' own march speeds and fire, read
/// <see cref="DeadlockStatus"/> from short hooks in their files instead. A fear walks a pawn from here at its own
/// run speed and hands a hero the point through <see cref="DeadlockStatus.Fear"/>; neither leaves a layer disabled.
///
/// A hero has a barrier pool and a weapon-buff list of its own; a pawn has neither, so the host keeps the pool and
/// applies the buffs through <see cref="WeaponDamageScale"/> and <see cref="FireRateScale"/>, which the pawn's fire
/// reads on the way out. Silence stays inert on a pawn: nothing in the mount gives an NPC a cast to take away.
///
/// The slow, the holds and the fear's source ride <see cref="SyncedSlowPercent"/>, <see cref="SyncedHolds"/> and
/// <see cref="SyncedFleeFrom"/> to every machine, because the hero that carries them is simulated on its own owner's
/// machine and draws its own HUD there; the strip's pills ride <see cref="Strip"/>, since a client can't see the
/// host's entries.
/// </summary>
public sealed partial class DeadlockStatusHost : Component, Component.IDamageable.IEvents
{
	private sealed class Entry
	{
		public DeadlockStatusSpec Spec;
		public float TimeLeft;
		public float TickCarry;
		public DeadlockParticleEffect Effect;
	}

	private readonly List<Entry> entries = [];
	private Component.IDamageable damageable;
	private BaseNpc npc;

	// The strongest of each effect over the live entries, recomputed as they come and go.
	private float slow;
	private float amp;
	private float bulletAmp;
	private float healReceive;
	private float healRegen;
	private float dealt;
	private float spirit;
	private float weaponDamage;
	private float fireRate;
	private float techResist;
	private float statusResist;
	private float meleeResist;
	private float dashPercent;
	private float cameraTurnRateMax;
	private float airControl;
	private bool stun;
	private bool root;
	private bool silenced;
	private bool disarmed;
	private bool movementSilenced;
	private bool dashDisabled;

	// The live fear the host drives the target with: its nearest source, that entry's steer rate, and the travel
	// a pawn has turned to so far.
	private bool flee;
	private Vector3 fleeFrom;
	private float steerTurnRate;
	private float fearYaw;
	private bool fearSteering;

	// A pawn's barrier pool: BaseNpc has no field for one, so the host holds it and spends it on the pawn's hits.
	private float barrier;
	private float barrierUntil;

	// The tightest per-hit damage cap the target's statuses carry; zero when none of them caps a hit.
	private float damageCap;

	// The NPC state a hold takes and puts back when it ends.
	private MovementLayer heldMovement;
	private SensesLayer heldSenses;
	private Component heldWeapon;
	private bool movementWasEnabled, sensesWasEnabled, weaponWasEnabled;

	// The movement layer a slow has scaled, its unscaled speeds, and the slow it's scaled by.
	private MovementLayer slowLayer;
	private float slowWalk, slowRun, slowApplied = -1f;

	/// <summary>A stun holds everything: movement, senses, weapon, abilities.</summary>
	public const int StunHold = 1;

	/// <summary>A root holds movement alone; the target still fires and casts.</summary>
	public const int RootHold = 2;

	/// <summary>A silence denies casts.</summary>
	public const int SilenceHold = 4;

	/// <summary>A disarm takes the weapon away without touching abilities.</summary>
	public const int DisarmHold = 8;

	/// <summary>A movement silence denies the casts whose entry declares a movement ability, and no others.</summary>
	public const int MovementSilenceHold = 16;

	/// <summary>A dash hold denies the dash start without shortening a dash already running.</summary>
	public const int DashHold = 32;

	/// <summary>The slow in percent, as the host computed it, mirrored to every machine.</summary>
	[Sync( SyncFlags.FromHost )] public float SyncedSlowPercent { get; private set; }

	/// <summary>The holds live on the target, mirrored to every machine: the <c>*Hold</c> bits.</summary>
	[Sync( SyncFlags.FromHost )] public int SyncedHolds { get; private set; }

	/// <summary>Whether a fear drives the target, mirrored to every machine.</summary>
	[Sync( SyncFlags.FromHost )] public bool SyncedFlee { get; private set; }

	/// <summary>The point the target's fear drives it from, mirrored to every machine.</summary>
	[Sync( SyncFlags.FromHost )] public Vector3 SyncedFleeFrom { get; private set; }

	/// <summary>Degrees a second the fleeing target's travel turns away, mirrored to every machine.</summary>
	[Sync( SyncFlags.FromHost )] public float SyncedSteerTurnRate { get; private set; }

	/// <summary>The ground-dash cut in percent, as the host summed it, mirrored to every machine.</summary>
	[Sync( SyncFlags.FromHost )] public float SyncedDashPercent { get; private set; }

	/// <summary>The tightest camera turn rate a status puts on the target, mirrored so its own machine can cap the look.</summary>
	[Sync( SyncFlags.FromHost )] public float SyncedCameraTurnRateMax { get; private set; }

	/// <summary>The air control a status takes off the target, in percent, mirrored to every machine.</summary>
	[Sync( SyncFlags.FromHost )] public float SyncedAirControlPercent { get; private set; }

	/// <summary>Bumps each time the host republishes <see cref="Strip"/>.</summary>
	[Sync( SyncFlags.FromHost )] public int StripSeq { get; private set; }

	/// <summary>
	/// The strip's pills as the host publishes them, one encoded status per line: the HUD draws from
	/// <see cref="Snapshot"/> on every machine, and only the host has the specs behind it.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public NetList<string> Strip { get; private set; } = new();

	// The pills as this machine last read them, when they arrived, and the host's publish cadence.
	private readonly List<(DeadlockStatusSpec Spec, float Left)> pills = [];
	private int stripSeen;
	private float stripAt;
	private string stripKey;
	private float nextPublish;

	/// <summary>How much of its speed the target keeps while slowed (the strongest slow wins, as slows don't stack).</summary>
	public float MovementScale => SyncedSlowPercent > 0f ? Math.Clamp( 1f - SyncedSlowPercent / 100f, 0f, 1f ) : 1f;

	/// <summary>How much of a ground dash's distance the target keeps while a dash cut rides it (the banner's -20 is 0.8).</summary>
	public float DashScale => Math.Clamp( 1f + SyncedDashPercent / 100f, 0f, 2f );

	/// <summary>The fastest the target's camera may turn while a status caps it; <c>float.MaxValue</c> when none does.</summary>
	public float CameraTurnRateCap => SyncedCameraTurnRateMax > 0f ? SyncedCameraTurnRateMax : float.MaxValue;

	/// <summary>How much of its air control a target keeps (1 normal; the fear's -50% is 0.5).</summary>
	public float AirControlScale => Math.Clamp( 1f + SyncedAirControlPercent / 100f, 0f, 2f );

	/// <summary>The most one hit may take off the target, <c>float.MaxValue</c> when nothing caps it.</summary>
	public float DamageCap => damageCap > 0f ? damageCap : float.MaxValue;

	/// <summary>What is live on this target right now, for the HUD's buff pills: each status with its seconds left.</summary>
	public IEnumerable<(DeadlockStatusSpec Spec, float TimeLeft)> Snapshot()
	{
		if ( Networking.IsHost )
			return entries.Select( e => (e.Spec, e.TimeLeft) );
		var elapsed = Time.Now - stripAt;
		return pills.Select( p => (p.Spec, MathF.Max( 0f, p.Left - elapsed )) );
	}

	/// <summary>How much damage the target takes while amplified; amplifications add up.</summary>
	public float DamageTakenScale => 1f + amp / 100f;

	/// <summary>
	/// How much damage a hit of this kind deals to the target: the all-damage family on every hit, and the
	/// bullet-only family on a bullet, both summed as the game's own percentages do (Blasted's 10 on top of the
	/// parry's 25 is 1.35 for a bullet).
	/// </summary>
	internal float IncomingScale( DamageInfo hit )
		=> DeadlockStatus.IsBullet( hit ) ? 1f + (amp + bulletAmp) / 100f : DamageTakenScale;

	/// <summary>How much of a heal the target receives while a healing-received penalty rides it (toxic bullets' -40%).</summary>
	public float HealReceiveScale => Math.Clamp( 1f + healReceive / 100f, 0f, 2f );

	/// <summary>How much of its regeneration the target keeps while a regen penalty rides it (Spirit Burn's -70 is 0.3).</summary>
	public float HealRegenScale => Math.Clamp( 1f + healRegen / 100f, 0f, 2f );

	/// <summary>How much of its outgoing damage the target keeps while a penalty rides it (Glitch's -25%).</summary>
	public float DamageDealtScale => Math.Clamp( 1f + dealt / 100f, 0f, 2f );

	/// <summary>How much of its spirit the target keeps while a reduction rides it (Spirit Sap's -30).</summary>
	public float TechPowerScale => Math.Clamp( 1f + spirit / 100f, 0f, 2f );

	/// <summary>How much of its weapon damage a pawn keeps: an ally's buff adds, a penalty takes away.</summary>
	public float WeaponDamageScale => Math.Clamp( 1f + weaponDamage / 100f, 0f, 2f );

	/// <summary>How much of its weapon fire rate a pawn keeps: the knight barrier's 14% is 1.14.</summary>
	public float FireRateScale => Math.Clamp( 1f + fireRate / 100f, .1f, 3f );

	/// <summary>Tech resist a status grants its target, in percent (Fury Trance and Discord put 40 on an ally).</summary>
	public float TechResistBonus => techResist;

	/// <summary>Status resist a status grants its target, in percent (Discord puts 20 on an ally).</summary>
	public float StatusResistBonus => statusResist;

	/// <summary>Melee resist a status grants its target, in percent (Baba's Bench Run holds 25).</summary>
	public float MeleeResistBonus => meleeResist;

	/// <summary>What is left of the barrier pool a pawn was granted; always zero on a hero, which owns its own.</summary>
	public float BarrierPool => Time.Now < barrierUntil ? MathF.Max( 0f, barrier ) : 0f;

	/// <summary>Whether a stun is holding the target.</summary>
	public bool Stunned => (SyncedHolds & StunHold) != 0;

	/// <summary>Whether the target can't move at all: stunned or rooted.</summary>
	public bool Held => (SyncedHolds & (StunHold | RootHold)) != 0;

	/// <summary>Whether a fear is driving the target away from <see cref="SyncedFleeFrom"/>.</summary>
	public bool Feared => SyncedFlee;

	/// <summary>Whether the target can't cast: a silence or an EMP.</summary>
	public bool Silenced => (SyncedHolds & (SilenceHold | StunHold)) != 0;

	/// <summary>Whether the target can't fire its weapon: a disarm.</summary>
	public bool Disarmed => (SyncedHolds & (DisarmHold | StunHold)) != 0;

	/// <summary>Whether the target can't cast an ability that moves it: a movement silence.</summary>
	public bool MovementSilenced => (SyncedHolds & (MovementSilenceHold | StunHold)) != 0;

	/// <summary>Whether the target can't start a dash: a dash hold.</summary>
	public bool DashDisabled => (SyncedHolds & (DashHold | StunHold)) != 0;

	internal void Apply( DeadlockStatusSpec spec )
	{
		damageable ??= GameObject.GetComponentInParent<Component.IDamageable>();
		npc ??= damageable as BaseNpc;

		// A target's own gear resists what a debuff does to it: Status Resist shortens the duration and Slow
		// Resist softens the slow, both in percent (the game's MODIFIER_VALUE_STATUS_RESISTANCE and
		// MODIFIER_VALUE_MOVEMENT_SLOW_RESISTANCE modifiers). A status that only gives - an ally's barrier, a heal
		// - is not resisted.
		if ( damageable is DeadlockHero resister && Debuff( spec ) )
		{
			// On a copy: the caller's spec is one object handed to every unit an area or a cone caught, so scaling
			// it in place would let the first resister weaken the status for the rest of them.
			spec = spec.Copy();
			// The hero's starting debuff resist (Mina's -8) sits under the gear's, and a negative one lengthens
			// what the debuff does instead of shortening it.
			var statusScale = resister.GearStatusResist + statusResist + (resister.Data?.DebuffResist ?? 0f);
			spec.Duration *= 1f - Math.Clamp( statusScale, -100f, 90f ) * .01f;
			spec.SlowPercent *= 1f - Math.Clamp( resister.GearSlowResist, 0f, 90f ) * .01f;
		}

		// The game refreshes a modifier of the same name instead of stacking a second.
		foreach ( var entry in entries )
		{
			if ( entry.Spec.Name != spec.Name ) continue;
			entry.Spec = spec;
			entry.TimeLeft = spec.Duration;
			if ( !entry.Effect.IsValid() )
				PlayParticle( entry );
			Grant( spec );
			Refresh();
			return;
		}

		var added = new Entry { Spec = spec, TimeLeft = spec.Duration };
		entries.Add( added );
		PlayParticle( added );
		Grant( spec );
		Refresh();
	}

	/// <summary>Whether a status takes anything from its target: control, a slow, a penalty or damage over time.</summary>
	private static bool Debuff( DeadlockStatusSpec spec )
		=> spec.Stunned || spec.Root || spec.Silenced || spec.Disarmed || spec.MovementSilenced || spec.DashDisabled ||
			spec.Flee || spec.SlowPercent > 0f ||
			spec.DamageTakenPercent != 0f || spec.BulletDamageTakenPercent != 0f || spec.HealAmpReceivePercent != 0f ||
			spec.HealAmpRegenPercent != 0f ||
			spec.DamageDealtPercent != 0f || spec.TechPowerPercent != 0f || spec.DamagePerSecond > 0f || spec.DashScalePercent < 0f ||
			spec.AirControlPercent < 0f || spec.CameraTurnRateMax > 0f;

	/// <summary>
	/// Hands over what a status gives its target rather than takes from it: the barrier pool and the weapon,
	/// movement and resist buffs an ally-targeted status carries (the knight's barrier on a friendly hero, Fury
	/// Trance's fire rate).
	/// </summary>
	private void Grant( DeadlockStatusSpec spec )
	{
		if ( damageable is DeadlockHero hero )
		{
			if ( spec.Barrier > 0f ) hero.AddBarrier( spec.Barrier, spec.Duration );
			if ( spec.WeaponDamagePercent != 0f || spec.FireRatePercent != 0f || spec.LifestealPercent != 0f )
				hero.AddWeaponBuff( spec.Name ?? "status", spec.Duration, spec.FireRatePercent, spec.WeaponDamagePercent,
					spec.LifestealPercent );
			if ( spec.MoveSpeed != 0f || spec.SprintSpeed != 0f )
				hero.AddMoveBuff( spec.Name ?? "status", spec.Duration, spec.MoveSpeed, spec.SprintSpeed );
			return;
		}
		if ( spec.Barrier <= 0f ) return;
		// A pawn's pool: a second grant refreshes it rather than stacking, as the hero's does.
		barrier = MathF.Max( BarrierPool, spec.Barrier );
		barrierUntil = Time.Now + spec.Duration;
	}

	private void Revoke( DeadlockStatusSpec spec )
	{
		if ( spec.MoveSpeed != 0f || spec.SprintSpeed != 0f )
			(damageable as DeadlockHero)?.RemoveMoveBuff( spec.Name ?? "status" );
		if ( spec.WeaponDamagePercent == 0f && spec.FireRatePercent == 0f && spec.LifestealPercent == 0f ) return;
		(damageable as DeadlockHero)?.RemoveWeaponBuff( spec.Name ?? "status" );
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost )
		{
			Decode();
			return;
		}

		var dt = Time.Delta;
		for ( var i = entries.Count - 1; i >= 0; i-- )
		{
			var entry = entries[i];
			entry.TimeLeft -= dt;
			if ( entry.TimeLeft <= 0f )
			{
				StopParticle( entry );
				Revoke( entry.Spec );
				entries.RemoveAt( i );
				continue;
			}
			TickOverTime( entry, dt );
		}

		Refresh();
		Publish();
	}

	protected override void OnDisabled()
	{
		// Put back whatever the statuses held: a ragdoll can outlive them on this object.
		if ( heldMovement.IsValid() ) heldMovement.Enabled = movementWasEnabled;
		if ( heldSenses.IsValid() ) heldSenses.Enabled = sensesWasEnabled;
		if ( heldWeapon.IsValid() ) heldWeapon.Enabled = weaponWasEnabled;
		RestoreSlow();
		foreach ( var entry in entries )
			Revoke( entry.Spec );
		entries.Clear();
		heldMovement = null;
		heldSenses = null;
		heldWeapon = null;
		slow = amp = 0f;
		bulletAmp = 0f;
		healReceive = healRegen = dealt = spirit = weaponDamage = fireRate = techResist = statusResist = meleeResist = dashPercent = 0f;
		cameraTurnRateMax = airControl = 0f;
		damageCap = 0f;
		barrier = barrierUntil = 0f;
		stun = root = silenced = disarmed = movementSilenced = dashDisabled = false;
		pills.Clear();
		if ( !Networking.IsHost ) return;
		if ( Strip.Count > 0 ) Strip.Clear();
		StripSeq++;
		stripKey = "";
		SyncedSlowPercent = 0f;
		SyncedDashPercent = 0f;
		SyncedCameraTurnRateMax = 0f;
		SyncedAirControlPercent = 0f;
		SyncedHolds = 0;
		SyncedFlee = false;
		SyncedFleeFrom = default;
		SyncedSteerTurnRate = 0f;
		flee = false;
		fleeFrom = default;
		steerTurnRate = 0f;
		fearSteering = false;
	}

	private void Refresh()
	{
		float strongestSlow = 0f, summedAmp = 0f, summedBulletAmp = 0f, summedHeal = 0f, summedRegen = 0f, summedDealt = 0f, summedSpirit = 0f;
		float summedWeapon = 0f, summedRate = 0f, summedTech = 0f, summedStatus = 0f, summedDash = 0f, summedMelee = 0f;
		float summedAir = 0f, tightestCamera = 0f;
		bool anyStun = false, anyRoot = false, anySilence = false, anyDisarm = false, slowImmune = false;
		bool anyMovementSilence = false, anyDashHold = false;
		// The tightest cap wins: two caps on one target bite as the smaller of them.
		damageCap = 0f;
		foreach ( var entry in entries )
		{
			strongestSlow = MathF.Max( strongestSlow, entry.Spec.SlowPercent );
			summedAmp += entry.Spec.DamageTakenPercent;
			summedBulletAmp += entry.Spec.BulletDamageTakenPercent;
			summedHeal += entry.Spec.HealAmpReceivePercent;
			summedRegen += entry.Spec.HealAmpRegenPercent;
			summedDealt += entry.Spec.DamageDealtPercent;
			summedSpirit += entry.Spec.TechPowerPercent;
			summedWeapon += entry.Spec.WeaponDamagePercent;
			summedRate += entry.Spec.FireRatePercent;
			summedTech += entry.Spec.TechResistPercent;
			summedStatus += entry.Spec.StatusResistPercent;
			summedDash += entry.Spec.DashScalePercent;
			summedMelee += entry.Spec.MeleeResistPercent;
			if ( entry.Spec.DamageCapPerHit > 0f && (damageCap <= 0f || entry.Spec.DamageCapPerHit < damageCap) )
				damageCap = entry.Spec.DamageCapPerHit;
			summedAir += entry.Spec.AirControlPercent;
			if ( entry.Spec.CameraTurnRateMax > 0f && (tightestCamera <= 0f || entry.Spec.CameraTurnRateMax < tightestCamera) )
				tightestCamera = entry.Spec.CameraTurnRateMax;
			anyStun |= entry.Spec.Stunned;
			anyRoot |= entry.Spec.Root;
			anySilence |= entry.Spec.Silenced;
			anyDisarm |= entry.Spec.Disarmed;
			anyMovementSilence |= entry.Spec.MovementSilenced;
			anyDashHold |= entry.Spec.DashDisabled;
			slowImmune |= entry.Spec.SlowImmune;
		}

		slow = slowImmune ? 0f : strongestSlow;
		amp = summedAmp;
		bulletAmp = summedBulletAmp;
		healReceive = summedHeal;
		healRegen = summedRegen;
		dealt = summedDealt;
		spirit = summedSpirit;
		weaponDamage = summedWeapon;
		fireRate = summedRate;
		techResist = summedTech;
		statusResist = summedStatus;
		meleeResist = summedMelee;
		dashPercent = summedDash;
		airControl = summedAir;
		cameraTurnRateMax = tightestCamera;
		stun = anyStun;
		root = anyRoot;
		silenced = anySilence;
		disarmed = anyDisarm;
		movementSilenced = anyMovementSilence;
		dashDisabled = anyDashHold;

		SyncedSlowPercent = slow;
		SyncedDashPercent = dashPercent;
		SyncedAirControlPercent = airControl;
		SyncedCameraTurnRateMax = cameraTurnRateMax;
		SyncedHolds = (stun ? StunHold : 0) | (root ? RootHold : 0) | (silenced ? SilenceHold : 0) | (disarmed ? DisarmHold : 0) |
			(movementSilenced ? MovementSilenceHold : 0) | (dashDisabled ? DashHold : 0);

		// The nearest source drives, so a second fear can't turn the body back toward the first.
		var nearest = float.MaxValue;
		flee = false;
		fleeFrom = default;
		steerTurnRate = 0f;
		foreach ( var entry in entries )
		{
			if ( !entry.Spec.Flee ) continue;
			var distance = (GameObject.WorldPosition - entry.Spec.FleeFrom).LengthSquared;
			if ( flee && distance >= nearest ) continue;
			flee = true;
			nearest = distance;
			fleeFrom = entry.Spec.FleeFrom;
			steerTurnRate = entry.Spec.SteerTurnRate;
		}
		SyncedFlee = flee;
		SyncedFleeFrom = fleeFrom;
		SyncedSteerTurnRate = steerTurnRate;

		if ( npc.IsValid() )
		{
			UpdateHold( npc );
			UpdateSlow( npc );
			UpdateFear( npc );
		}
	}

	/// <summary>
	/// Takes and puts back the layers a stun or a root holds. A stun drops the senses too and a stun or a disarm
	/// takes the weapon away; what its own schedules do from there is the victim file's hook.
	/// </summary>
	private void UpdateHold( BaseNpc npc )
	{
		if ( stun || root )
		{
			if ( !heldMovement.IsValid() && npc.Movement.IsValid() )
			{
				heldMovement = npc.Movement;
				movementWasEnabled = heldMovement.Enabled;
				heldMovement.Enabled = false;
			}
		}
		else if ( heldMovement.IsValid() )
		{
			heldMovement.Enabled = movementWasEnabled;
			heldMovement = null;
		}

		if ( stun && !heldSenses.IsValid() && npc.Senses.IsValid() )
		{
			heldSenses = npc.Senses;
			sensesWasEnabled = heldSenses.Enabled;
			heldSenses.Enabled = false;
		}
		else if ( !stun && heldSenses.IsValid() )
		{
			heldSenses.Enabled = sensesWasEnabled;
			heldSenses = null;
		}

		// A stun puts the weapon away, and so does a disarm: either way a stale last-sighting can't keep it firing
		// with nothing sensing. The pawn's melee is a schedule of its own and stays with a disarm.
		if ( (stun || disarmed) && !heldWeapon.IsValid() && (npc as BaseCombatNpc)?.Weapon as Component is { } weapon )
		{
			heldWeapon = weapon;
			weaponWasEnabled = weapon.Enabled;
			weapon.Enabled = false;
		}
		else if ( !stun && !disarmed && heldWeapon.IsValid() )
		{
			heldWeapon.Enabled = weaponWasEnabled;
			heldWeapon = null;
		}
	}

	/// <summary>Rides the movement layer's own speeds with the slow, putting them back when it ends or the layer changes.</summary>
	private void UpdateSlow( BaseNpc npc )
	{
		if ( slow <= 0f )
		{
			RestoreSlow();
			return;
		}

		var layer = heldMovement.IsValid() ? heldMovement : npc.Movement;
		if ( !layer.IsValid() )
		{
			RestoreSlow();
			return;
		}
		if ( slowLayer != layer )
		{
			RestoreSlow();
			slowLayer = layer;
			slowWalk = layer.WalkSpeed;
			slowRun = layer.RunSpeed;
			slowApplied = -1f;
		}
		if ( slowApplied == slow ) return;

		slowApplied = slow;
		var scale = MovementScale;
		layer.WalkSpeed = slowWalk * scale;
		layer.RunSpeed = slowRun * scale;
	}

	private void RestoreSlow()
	{
		if ( slowLayer.IsValid() && slowApplied > 0f )
		{
			slowLayer.WalkSpeed = slowWalk;
			slowLayer.RunSpeed = slowRun;
		}
		slowLayer = null;
		slowApplied = -1f;
	}

	/// <summary>
	/// Walks a fleeing pawn away from the source at its own run speed, its travel turning at the modifier's steer
	/// rate. Nothing is disabled and no layer is kept: the status ending leaves the pawn's brain to resume where the
	/// walk stopped.
	/// </summary>
	private void UpdateFear( BaseNpc npc )
	{
		if ( !flee )
		{
			fearSteering = false;
			return;
		}

		if ( !fearSteering )
		{
			fearSteering = true;
			fearYaw = npc.WorldRotation.Yaw();
		}

		var away = (npc.WorldPosition - fleeFrom).WithZ( 0f );
		if ( away.Length > 4f )
			fearYaw = DeadlockHero.ApproachAngle( fearYaw, DeadlockHero.YawOf( away ), steerTurnRate * Time.Delta );

		// A held body stands: a stun on top of the fear is the tighter one.
		if ( Held || !npc.Movement.IsValid() ) return;
		var speed = npc.Movement.RunSpeed;
		if ( speed <= 0f ) return;

		var step = Rotation.FromYaw( fearYaw ).Forward.WithZ( 0f ).Normal * (speed * Time.Delta);
		StepBody( npc.GameObject, step );
		npc.WorldRotation = Rotation.FromYaw( fearYaw );
	}

	// One step of a driven body: the rules a cast's carry steps with, and the march's own, so a column of units
	// doesn't wall in the one fleeing through it.
	private static void StepBody( GameObject body, Vector3 step )
	{
		if ( step.Length < 0.01f ) return;

		var from = body.WorldPosition;
		var trace = body.Scene.Trace.Ray( from, from + step )
			.IgnoreGameObjectHierarchy( body )
			.WithoutTags( DeadlockHero.PassableTag, "trigger", "unit", "player" )
			.Run();

		body.WorldPosition = trace.Hit ? trace.EndPosition - step.Normal * 4f : from + step;
	}

	private void TickOverTime( Entry entry, float dt )
	{
		var spec = entry.Spec;
		if ( spec.DamagePerSecond <= 0f && spec.HealPerSecond <= 0f ) return;

		entry.TickCarry += dt;
		var interval = MathF.Max( spec.TickInterval, 0.05f );
		var due = (int)(entry.TickCarry / interval);
		if ( due <= 0 ) return;
		entry.TickCarry -= due * interval;

		var amount = due * interval;
		if ( spec.DamagePerSecond > 0f && damageable is Component alive && alive.IsValid() )
		{
			var hit = new DamageInfo
			{
				Attacker = spec.Attacker.IsValid() ? spec.Attacker : GameObject,
				Position = GameObject.WorldPosition,
				Damage = amount * spec.DamagePerSecond
			};
			hit.Tags.Add( "status" );
			damageable.OnDamage( hit );
		}
		if ( spec.HealPerSecond > 0f )
			Heal( amount * spec.HealPerSecond );
	}

	private void Heal( float amount )
	{
		if ( amount <= 0f ) return;
		// A hero's own Heal applies the healing-received scale (and the regen amp) to every heal it takes, so
		// scaling here too would charge a hero's heal-over-time at the penalty twice.
		if ( damageable is DeadlockHero hero )
		{
			hero.Heal( amount );
			return;
		}
		amount *= HealReceiveScale;
		if ( damageable is BaseNpc { Health: > 0 } living )
			living.Health = MathF.Min( living.MaxHealth, living.Health + amount );
	}

	private void PlayParticle( Entry entry )
	{
		if ( entry.Effect.IsValid() || string.IsNullOrWhiteSpace( entry.Spec.Particle ) ) return;
		if ( DeadlockParticleSystem.Load( entry.Spec.Particle ) is not { } system ) return;

		var root = new GameObject( true, "Status Effect" );
		root.WorldPosition = GameObject.WorldPosition;
		root.SetParent( GameObject, true );
		entry.Effect = root.Components.Create<DeadlockParticleEffect>();
		entry.Effect.Particle = system;
	}

	private void StopParticle( Entry entry )
	{
		if ( !entry.Effect.IsValid() ) return;
		entry.Effect.StopEmission();
		entry.Effect.GameObject.Destroy();
		entry.Effect = null;
	}

	// ---- the wire ---------------------------------------------------------------------------------

	// Quantised, so a pill's remaining seconds only change the line about twice a second and an idle status
	// publishes nothing.
	private static string Encode( DeadlockStatusSpec spec, float left )
	{
		int holds = (spec.Stunned ? StunHold : 0) | (spec.Root ? RootHold : 0) |
			(spec.Silenced ? SilenceHold : 0) | (spec.Disarmed ? DisarmHold : 0) |
			(spec.MovementSilenced ? MovementSilenceHold : 0) | (spec.DashDisabled ? DashHold : 0);
		return string.Join( '|', Num( spec.Duration ), Num( MathF.Min( left, spec.Duration ) ), holds.ToString( CultureInfo.InvariantCulture ),
			Num( spec.SlowPercent ), Num( spec.DamagePerSecond ), Num( spec.DamageTakenPercent ),
			Num( spec.HealPerSecond ), Num( spec.Barrier ), Num( spec.BulletDamageTakenPercent ), spec.Flee ? "1" : "0" );
	}

	private static string Num( float value ) => value.ToString( "0.##", CultureInfo.InvariantCulture );

	private static bool TryRead( string line, out DeadlockStatusSpec spec, out float left )
	{
		spec = null;
		left = 0f;
		var field = line?.Split( '|' );
		if ( field is not { Length: 10 } || !int.TryParse( field[2], out int holds ) ) return false;

		float Number( int at ) => float.TryParse( field[at], NumberStyles.Float, CultureInfo.InvariantCulture, out var value ) &&
			float.IsFinite( value ) ? value : 0f;

		spec = new DeadlockStatusSpec
		{
			Duration = MathF.Max( 0f, Number( 0 ) ),
			Stunned = (holds & StunHold) != 0,
			Root = (holds & RootHold) != 0,
			Silenced = (holds & SilenceHold) != 0,
			Disarmed = (holds & DisarmHold) != 0,
			MovementSilenced = (holds & MovementSilenceHold) != 0,
			DashDisabled = (holds & DashHold) != 0,
			SlowPercent = Number( 3 ),
			DamagePerSecond = Number( 4 ),
			DamageTakenPercent = Number( 5 ),
			HealPerSecond = Number( 6 ),
			Barrier = Number( 7 ),
			BulletDamageTakenPercent = Number( 8 ),
			Flee = field[9] == "1"
		};
		left = MathF.Max( 0f, Number( 1 ) );
		return true;
	}

	// The host republishes its pills when one of them changes, at most five times a second.
	private void Publish()
	{
		if ( Time.Now < nextPublish ) return;
		var lines = new List<string>( entries.Count );
		foreach ( var entry in entries )
			lines.Add( Encode( entry.Spec, entry.TimeLeft ) );
		var key = string.Join( '\n', lines );
		if ( key == stripKey ) return;

		nextPublish = Time.Now + .2f;
		stripKey = key;
		if ( Strip.Count > 0 ) Strip.Clear();
		foreach ( var line in lines ) Strip.Add( line );
		StripSeq++;
	}

	// What a machine that isn't the host draws: the pills, counted down from the moment they arrived here.
	private void Decode()
	{
		if ( StripSeq == stripSeen ) return;
		stripSeen = StripSeq;
		stripAt = Time.Now;
		pills.Clear();
		foreach ( var line in Strip )
			if ( TryRead( line, out var spec, out var left ) )
				pills.Add( (spec, left) );
	}

	// Damage events the victim raises (every NPC hit goes through them): scale the ones on this host's own target,
	// skipping hits an applicator already scaled through DeadlockStatus.ScaleIncoming, cap a hit at the tightest
	// cap the target wears, and spend the pawn's barrier before its health.
	void Component.IDamageable.IEvents.OnDamaging( Component.IDamageable.DamageEvent e )
	{
		if ( !Networking.IsHost || !IsOwnHit( e.Victim ) ) return;
		if ( (amp > 0f || bulletAmp > 0f) && e.DamageInfo?.Tags.Has( DeadlockStatus.AmplifiedTag ) != true )
		{
			e.AcceptedDamage *= IncomingScale( e.DamageInfo );
			// A hero's intake scales the same hit by its damage-taken stat, so the tag is what keeps one
			// amplification from landing twice on the hero being shot.
			e.DamageInfo?.Tags.Add( DeadlockStatus.AmplifiedTag );
		}
		// A body that isn't a hero meets the cap here rather than in its own intake: Royal Pestments'
		// MaxDamagePerHit (250 from tier three) caps any body wearing the armour, and the excess comes off
		// before the barrier and the health the way the hero's intake takes it.
		if ( damageCap > 0f && e.AcceptedDamage > damageCap )
			e.AcceptedDamage = damageCap;
		if ( BarrierPool > 0f && e.AcceptedDamage > 0f )
		{
			var absorbed = MathF.Min( BarrierPool, e.AcceptedDamage );
			barrier = MathF.Max( 0f, barrier - absorbed );
			e.AcceptedDamage -= absorbed;
		}
	}

	void Component.IDamageable.IEvents.OnDamaged( Component.IDamageable.DamageEvent e ) { }

	void Component.IDamageable.IEvents.OnDying( Component.IDamageable.DyingEvent e ) { }

	void Component.IDamageable.IEvents.OnDied( Component.IDamageable.DeathEvent e ) { }

	// The event's victim is whatever is being hurt; only hits on this host's own target count.
	private bool IsOwnHit( object victim ) => victim switch
	{
		Component component => component.GameObject == GameObject,
		GameObject gameObject => gameObject == GameObject,
		_ => false
	};
}
