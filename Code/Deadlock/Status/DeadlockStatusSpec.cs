namespace Deadlock;

/// <summary>
/// One status to leave on a target: one of the game's own modifiers as data. Every effect it carries rides one
/// duration, the way a game modifier carries several at once (the parry's stun and its damage-taken amp are one
/// modifier). Build it from an ability's VData with <see cref="Stun"/> or <see cref="Slow"/>, or by hand for values
/// the game keeps under other names (the parry: <c>ParriedStunTime</c> and <c>VictimDamageTakenScale</c>); item
/// slows read their own item VData the same way.
/// </summary>
public sealed class DeadlockStatusSpec
{
	/// <summary>Who left the status: the attacker on damage-over-time ticks and for kill credit.</summary>
	public GameObject Attacker { get; set; }

	/// <summary>
	/// How the game names its modifier, e.g. <c>ability_ice_grenade</c>: applying one of the same name refreshes it
	/// instead of stacking a second.
	/// </summary>
	public string Name { get; set; }

	/// <summary>Seconds before every effect falls off.</summary>
	public float Duration { get; set; }

	/// <summary>Movement slow, in percent (the ice grenade's SlowPercent is 32).</summary>
	public float SlowPercent { get; set; }

	/// <summary>Whether the target can't act for the duration (a charge's StunDuration).</summary>
	public bool Stunned { get; set; }

	/// <summary>Whether the target can't move but can still act, for the duration.</summary>
	public bool Root { get; set; }

	/// <summary>Extra damage the target takes, in percent (the parry's VictimDamageTakenScale is 25).</summary>
	public float DamageTakenPercent { get; set; }

	/// <summary>Damage the target takes per second for the duration.</summary>
	public float DamagePerSecond { get; set; }

	/// <summary>Healing the target gains per second for the duration.</summary>
	public float HealPerSecond { get; set; }

	/// <summary>Seconds between damage-over-time and heal-over-time ticks.</summary>
	public float TickInterval { get; set; } = 0.5f;

	/// <summary>The game's own status particle to play on the target while it lasts (a slow modifier's m_strParticleEffect).</summary>
	public string Particle { get; set; }

	/// <summary>
	/// A stun out of an ability's VData: its <c>StunDuration</c> property, which the charge and the leap carry. A
	/// duration of zero (the ability stuns nothing) is refused by <see cref="DeadlockStatus.Apply"/>.
	/// </summary>
	public static DeadlockStatusSpec Stun( KVObject ability, GameObject attacker )
		=> new() { Attacker = attacker, Name = ModifierName( ability, "stun" ), Duration = DeadlockHeroData.AbilityProperty( ability, "StunDuration", 0f ), Stunned = true };

	/// <summary>A movement slow out of an ability's VData: its <c>SlowPercent</c> over its <c>SlowDuration</c>.</summary>
	public static DeadlockStatusSpec Slow( KVObject ability, GameObject attacker )
		=> new() { Attacker = attacker, Name = ModifierName( ability, "slow" ), Duration = DeadlockHeroData.AbilityProperty( ability, "SlowDuration", 0f ), SlowPercent = DeadlockHeroData.AbilityProperty( ability, "SlowPercent", 0f ) };

	private static string ModifierName( KVObject ability, string fallback )
		=> ability?.GetStringProperty( "_class" ) ?? fallback;
}
