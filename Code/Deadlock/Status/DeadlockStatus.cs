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

		// The status lives where the target's damage handling lives, so every hit on it finds one host.
		var holder = (target.GetComponentInParent<Component.IDamageable>() as Component)?.GameObject ?? target;
		if ( holder.Components.GetOrCreate<DeadlockStatusHost>() is not { } host || !host.IsValid() ) return false;

		host.Apply( spec );
		return true;
	}

	/// <summary>How much of its speed a moving target keeps (1 unslowed; the ice grenade's 32% slow is 0.68).</summary>
	public static float MovementScale( GameObject target )
		=> target.IsValid() && target.GetComponentInParent<DeadlockStatusHost>() is { } host ? host.MovementScale : 1f;

	/// <summary>How much damage a target takes (1 normal; the parry's amp is 1.25).</summary>
	public static float DamageTakenScale( GameObject target )
		=> target.IsValid() && target.GetComponentInParent<DeadlockStatusHost>() is { } host ? host.DamageTakenScale : 1f;

	/// <summary>Whether a target is stunned and can't act. Hero movement and actions answer to this from their own files.</summary>
	public static bool IsStunned( GameObject target )
		=> target.IsValid() && target.GetComponentInParent<DeadlockStatusHost>() is { Stunned: true };

	/// <summary>Whether a target can't move at all: stunned or rooted. March speeds answer to this from their own files.</summary>
	public static bool IsHeld( GameObject target )
		=> target.IsValid() && target.GetComponentInParent<DeadlockStatusHost>() is { Held: true };

	/// <summary>
	/// Prescales a hit by the damage-taken statuses its victim carries and marks it scaled, so the victim's own host
	/// doesn't scale it again when it raises the hit as a damage event. Everything delivering damage through
	/// <see cref="Component.IDamageable.OnDamage"/> calls this first - area hits, a charge's direct hit, an item.
	/// </summary>
	public static void ScaleIncoming( GameObject victim, DamageInfo hit )
	{
		if ( hit is null || !victim.IsValid() ) return;
		var scale = DamageTakenScale( victim );
		if ( scale == 1f ) return;

		hit.Damage *= scale;
		hit.Tags.Add( AmplifiedTag );
	}
}
