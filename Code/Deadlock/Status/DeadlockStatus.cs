namespace Deadlock;

/// <summary>
/// The status effects NPCs and heroes carry: slows, stuns, roots, damage-taken amplification, damage over time and
/// healing over time, each one a <see cref="DeadlockStatusSpec"/> from the game's own VData. <see cref="Apply"/>
/// leaves one on a target; a <see cref="DeadlockStatusHost"/> the first Apply creates on it ticks the durations and
/// enforces what a component on the victim can reach on its own. What a component can't reach - a hero's own
/// movement and actions, the troopers' own march speeds - reads the statics here from one-line hooks in the
/// victim's own files.
/// </summary>
public static class DeadlockStatus
{
	/// <summary>
	/// Marks a hit whose damage-taken amplification the applicator already applied, so the victim's own host doesn't
	/// apply it a second time when the victim raises the hit as a damage event (NPCs raise every hit).
	/// </summary>
	internal const string AmplifiedTag = "statusAmplified";

	/// <summary>
	/// Leaves a status on the target, refreshing the one of the same name. The status lives where the target's
	/// damage handling lives, so every hit on it finds one host. False: no target, no host, or a spec with no
	/// duration (an ability whose VData carries no such effect).
	/// </summary>
	public static bool Apply( GameObject target, DeadlockStatusSpec spec )
	{
		if ( !Networking.IsHost || !target.IsValid() || spec is null || spec.Duration <= 0f ) return false;

		// Unstoppable holds control out entirely: the status still lands, its hold, its fear and its slow do not.
		// The copy keeps the caller's spec whole for every other unit an area hands it to.
		bool control = spec.Stunned || spec.Root || spec.Silenced || spec.Disarmed || spec.MovementSilenced ||
			spec.DashDisabled || spec.Flee || spec.SlowPercent > 0f;
		if ( control && DeadlockItemActives.ControlsImmune( target ) )
		{
			spec = spec.Copy();
			spec.Stunned = spec.Root = spec.Silenced = spec.Disarmed = spec.Flee = false;
			spec.MovementSilenced = spec.DashDisabled = false;
			spec.SlowPercent = 0f;
		}

		// The status lives where the target's damage handling lives, so every hit on it finds one host.
		var holder = (target.GetComponentInParent<Component.IDamageable>() as Component)?.GameObject ?? target;
		var created = holder.Components.Get<DeadlockStatusHost>() is null;
		if ( holder.Components.GetOrCreate<DeadlockStatusHost>() is not { } host || !host.IsValid() ) return false;

		// A component added to an object the clients already know is invisible to them until it's refreshed.
		if ( created && holder.Network.Active ) holder.Network.Refresh();

		host.Apply( spec );
		return true;
	}

	/// <summary>How much of its speed a moving target keeps (1 unslowed; the ice grenade's 32% slow is 0.68).</summary>
	public static float MovementScale( GameObject target )
		=> target.IsValid() && target.GetComponentInParent<DeadlockStatusHost>() is { } host ? host.MovementScale : 1f;

	/// <summary>How much damage a target takes (1 normal; the parry's amp is 1.25).</summary>
	public static float DamageTakenScale( GameObject target )
		=> target.IsValid() && target.GetComponentInParent<DeadlockStatusHost>() is { } host ? host.DamageTakenScale : 1f;

	/// <summary>How much of a heal a target receives (1 normal; toxic bullets' bleed is 0.6).</summary>
	public static float HealReceiveScale( GameObject target )
		=> target.IsValid() && target.GetComponentInParent<DeadlockStatusHost>() is { } host ? host.HealReceiveScale : 1f;

	/// <summary>How much of its regeneration a target keeps (1 normal; Spirit Burn's -70% is 0.3).</summary>
	public static float HealRegenScale( GameObject target )
		=> target.IsValid() && target.GetComponentInParent<DeadlockStatusHost>() is { } host ? host.HealRegenScale : 1f;

	/// <summary>How much of its outgoing damage a target keeps (1 normal; Glitch's -25% is 0.75).</summary>
	public static float DamageDealtScale( GameObject target )
		=> target.IsValid() && target.GetComponentInParent<DeadlockStatusHost>() is { } host ? host.DamageDealtScale : 1f;

	/// <summary>How much of its spirit a target keeps (1 normal; Spirit Sap's -30% is 0.7).</summary>
	public static float TechPowerScale( GameObject target )
		=> target.IsValid() && target.GetComponentInParent<DeadlockStatusHost>() is { } host ? host.TechPowerScale : 1f;

	/// <summary>
	/// Tech resist a status gives the target, in percent on top of its own (Fury Trance and Discord put 40 on the
	/// ally they were cast on). Zero when nothing carries one.
	/// </summary>
	public static float TechResistBonus( GameObject target )
		=> target.IsValid() && target.GetComponentInParent<DeadlockStatusHost>() is { } host ? host.TechResistBonus : 0f;

	/// <summary>
	/// Melee resist a status gives the target, in percent on top of its own (Baba's Bench Run holds 25 while it
	/// runs). Zero when nothing carries one.
	/// </summary>
	public static float MeleeResistBonus( GameObject target )
		=> target.IsValid() && target.GetComponentInParent<DeadlockStatusHost>() is { } host ? host.MeleeResistBonus : 0f;

	/// <summary>
	/// How much of its weapon damage a pawn keeps (1 normal; the knight barrier's BaseAttackDamagePercent is 1.25).
	/// What an NPC's own fire multiplies by on the way out, since it has no weapon-buff list of its own.
	/// </summary>
	public static float WeaponDamageScale( GameObject target )
		=> target.IsValid() && target.GetComponentInParent<DeadlockStatusHost>() is { } host ? host.WeaponDamageScale : 1f;

	/// <summary>How much of its weapon fire rate a pawn keeps (1 normal; the knight barrier's upgraded 14% is 1.14).</summary>
	public static float FireRateScale( GameObject target )
		=> target.IsValid() && target.GetComponentInParent<DeadlockStatusHost>() is { } host ? host.FireRateScale : 1f;

	/// <summary>How much of a ground dash's distance a target keeps (1 normal; the banner's DashSlowPercent -20 is 0.8).</summary>
	public static float DashScale( GameObject target )
		=> target.IsValid() && target.GetComponentInParent<DeadlockStatusHost>() is { } host ? host.DashScale : 1f;

	/// <summary>The most one hit may take off a target, <c>float.MaxValue</c> when nothing caps it.</summary>
	public static float DamageCap( GameObject target )
		=> target.IsValid() && target.GetComponentInParent<DeadlockStatusHost>() is { } host ? host.DamageCap : float.MaxValue;

	/// <summary>What is left of a pawn's barrier pool, the damage its health won't take yet (0 for a hero's own).</summary>
	public static float BarrierPool( GameObject target )
		=> target.IsValid() && target.GetComponentInParent<DeadlockStatusHost>() is { } host ? host.BarrierPool : 0f;

	/// <summary>
	/// The fastest a target's camera turns, in degrees a second, or <c>float.MaxValue</c> when nothing caps it: the
	/// hero's own look reads this every update, so the cap ends with the status that set it.
	/// </summary>
	public static float CameraTurnRateCap( GameObject target )
		=> target.IsValid() && target.GetComponentInParent<DeadlockStatusHost>() is { } host ? host.CameraTurnRateCap : float.MaxValue;

	/// <summary>How much of its air control a target keeps (1 normal; the fear's -50% is 0.5).</summary>
	public static float AirControlScale( GameObject target )
		=> target.IsValid() && target.GetComponentInParent<DeadlockStatusHost>() is { } host ? host.AirControlScale : 1f;

	/// <summary>Whether a target is stunned and can't act. Hero movement and actions answer to this from their own files.</summary>
	public static bool IsStunned( GameObject target )
		=> target.IsValid() && target.GetComponentInParent<DeadlockStatusHost>() is { Stunned: true };

	/// <summary>Whether a target can't move at all: stunned or rooted. March speeds answer to this from their own files.</summary>
	public static bool IsHeld( GameObject target )
		=> target.IsValid() && target.GetComponentInParent<DeadlockStatusHost>() is { Held: true };

	/// <summary>
	/// A body driven to run from a point: where it runs from and the degrees a second its travel turns away (the
	/// Nurse's fear modifier holds <c>m_flSteerTurnRate</c> 50).
	/// </summary>
	public readonly record struct FearDrive( Vector3 From, float SteerTurnRate );

	/// <summary>
	/// What a fleeing target runs from, or null when no status drives it. A hero's own update reads this to set its
	/// travel; the host walks a pawn with it.
	/// </summary>
	public static FearDrive? Fear( GameObject target )
		=> target.IsValid() && target.GetComponentInParent<DeadlockStatusHost>() is { Feared: true } host
			? new FearDrive( host.SyncedFleeFrom, host.SyncedSteerTurnRate ) : null;

	/// <summary>Whether a status is driving a target away from a point.</summary>
	public static bool IsFeared( GameObject target )
		=> target.IsValid() && target.GetComponentInParent<DeadlockStatusHost>() is { Feared: true };

	/// <summary>Whether a target can't cast an ability; the hero's cast path answers to this from its own file.</summary>
	public static bool IsSilenced( GameObject target )
		=> target.IsValid() && target.GetComponentInParent<DeadlockStatusHost>() is { Silenced: true };

	/// <summary>Whether a target can't fire its weapon; the hero's fire path answers to this from its own file.</summary>
	public static bool IsDisarmed( GameObject target )
		=> target.IsValid() && target.GetComponentInParent<DeadlockStatusHost>() is { Disarmed: true };

	/// <summary>
	/// Whether a target can't cast an ability that moves it; the hero's cast path answers to this from its own file,
	/// with <see cref="DeadlockHeroData.IsMovementAbility"/> deciding which presses it reaches.
	/// </summary>
	public static bool IsMovementSilenced( GameObject target )
		=> target.IsValid() && target.GetComponentInParent<DeadlockStatusHost>() is { MovementSilenced: true };

	/// <summary>Whether a target can't start a dash; the hero's dash answers to this from its own file.</summary>
	public static bool IsDashDisabled( GameObject target )
		=> target.IsValid() && target.GetComponentInParent<DeadlockStatusHost>() is { DashDisabled: true };

	/// <summary>
	/// Prescales a hit by the damage-taken statuses its victim carries and marks it scaled, so the victim's own host
	/// doesn't scale it again when it raises the hit as a damage event. Everything delivering damage through
	/// <see cref="Component.IDamageable.OnDamage"/> calls this first - area hits, a charge's direct hit, an item.
	/// The hit's own kind decides which amps reach it: a bullet answers to the bullet-only ones too (Blasted's 10),
	/// a cast or a melee strike does not.
	/// </summary>
	public static void ScaleIncoming( GameObject victim, DamageInfo hit )
	{
		if ( hit is null || !victim.IsValid() ) return;
		if ( victim.GetComponentInParent<DeadlockStatusHost>() is not { } host ) return;
		var scale = host.IncomingScale( hit );
		if ( scale == 1f ) return;

		hit.Damage *= scale;
		hit.Tags.Add( AmplifiedTag );
	}

	/// <summary>
	/// Whether a hit is a bullet, which is what the game's BULLET_DAMAGE_TAKEN modifiers answer to: the mount tags
	/// spirit and ability damage <c>spirit</c>/<c>ability</c>/<c>status</c> and a strike <c>melee</c>, leaves weapon
	/// fire untagged, and the hero's own intake reads the tags the same way (DeadlockHero.Health.cs:277).
	/// </summary>
	internal static bool IsBullet( DamageInfo hit )
		=> hit is { } info && !info.Tags.Has( "spirit" ) && !info.Tags.Has( "ability" ) &&
			!info.Tags.Has( "status" ) && !info.Tags.Has( "melee" );
}
