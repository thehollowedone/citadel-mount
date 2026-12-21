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
	/// <summary>
	/// A copy for one target: a resist has to change that target's numbers only. An ability that hits several
	/// units builds one spec and hands it to each, so scaling the original would let the first resister weaken the
	/// status for everyone after it.
	/// </summary>
	public DeadlockStatusSpec Copy() => (DeadlockStatusSpec)MemberwiseClone();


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

	/// <summary>Whether the target can't cast an ability for the duration (a silence or EMP).</summary>
	public bool Silenced { get; set; }

	/// <summary>Whether the target can't fire its weapon for the duration (a disarm).</summary>
	public bool Disarmed { get; set; }

	/// <summary>
	/// Whether the target can't cast an ability whose entry declares it a movement ability for the duration: the
	/// Nurse's gaze, whose modifier's enabled-state mask names MODIFIER_STATE_SILENCE_MOVEMENT_ABILITES. Narrower
	/// than <see cref="Silenced"/> - a cast that moves nothing still goes through.
	/// </summary>
	public bool MovementSilenced { get; set; }

	/// <summary>
	/// Whether the target can't start a dash for the duration: the same gaze, whose mask names
	/// MODIFIER_STATE_DASH_DISABLED_DEBUFF. Distinct from <see cref="DashScalePercent"/>, which shortens a dash
	/// the target can still start.
	/// </summary>
	public bool DashDisabled { get; set; }

	/// <summary>
	/// A barrier pool granted when the status lands and lapsing with it, the game's CombatBarrier modifier on an
	/// ally (the knight barrier's 125): the target's damage lands on it before its health.
	/// </summary>
	public float Barrier { get; set; }

	/// <summary>Weapon damage the target gains for the duration, in percent (the knight barrier's BaseAttackDamagePercent, 25).</summary>
	public float WeaponDamagePercent { get; set; }

	/// <summary>Fire rate the target gains for the duration, in percent (the knight barrier's upgraded BonusFireRate).</summary>
	public float FireRatePercent { get; set; }

	/// <summary>Bullet lifesteal the target gains for the duration, in percent of the damage its shots land.</summary>
	public float LifestealPercent { get; set; }

	/// <summary>Movement speed the target gains for the duration, in metres a second (Divine Barrier's BonusMoveSpeed is 2.75m).</summary>
	public float MoveSpeed { get; set; }

	/// <summary>Sprint speed the target gains for the duration, in metres a second (Health Stimpak's BonusSprintSpeed is 2m).</summary>
	public float SprintSpeed { get; set; }

	/// <summary>Tech resist the target gains for the duration, in percent (Fury Trance grants an ally 40).</summary>
	public float TechResistPercent { get; set; }

	/// <summary>Status resist the target gains for the duration, in percent (Discord grants an ally 20).</summary>
	public float StatusResistPercent { get; set; }

	/// <summary>Melee resist the target gains for the duration, in percent (Baba's Bench Run holds 25).</summary>
	public float MeleeResistPercent { get; set; }

	/// <summary>Whether the target can't move but can still act, for the duration.</summary>
	public bool Root { get; set; }

	/// <summary>
	/// Whether the target runs from <see cref="FleeFrom"/> while the status rides it: its own movement keys and
	/// movement actions are ignored and its own travel turns away from the point (the Nurse's fear debuff).
	/// </summary>
	public bool Flee { get; set; }

	/// <summary>The point a fleeing target runs from, fixed where the status landed (the Nurse's own position).</summary>
	public Vector3 FleeFrom { get; set; }

	/// <summary>
	/// Degrees a second a fleeing body's travel turns away from <see cref="FleeFrom"/>, the fear modifier's
	/// <c>m_flSteerTurnRate</c> (50). Zero holds the direction of travel it had when the status landed.
	/// </summary>
	public float SteerTurnRate { get; set; }

	/// <summary>Extra damage the target takes, in percent (the parry's VictimDamageTakenScale is 25).</summary>
	public float DamageTakenPercent { get; set; }

	/// <summary>
	/// Extra damage the target takes from bullets, in percent (Blasted's BulletDamageAmp is 10). The game scopes
	/// an amp by the property's own type - <c>MODIFIER_VALUE_BULLET_DAMAGE_TAKEN_INCREASE</c> here, against
	/// <c>MODIFIER_VALUE_ALL_DAMAGE_TAKEN_INCREASE</c> on an ability that means every hit (frank_painaura's
	/// IncomingDamagePercent) - so a bullet reads this one and a melee strike or a cast does not.
	/// </summary>
	public float BulletDamageTakenPercent { get; set; }

	/// <summary>
	/// Healing the target receives, in percent on top of it (the toxic bullets bleed's
	/// HealAmpReceivePenaltyPercent is -40): every heal the target takes multiplies by it.
	/// </summary>
	public float HealAmpReceivePercent { get; set; }

	/// <summary>
	/// The target's health regeneration, in percent on top of it (toxic bullets' HealAmpRegenPenaltyPercent is
	/// -40): the regen ticks multiply by it, and the heals they become still answer
	/// <see cref="HealAmpReceivePercent"/>.
	/// </summary>
	public float HealAmpRegenPercent { get; set; }

	/// <summary>
	/// Damage the target deals, in percent on top of it (Glitch's OutgoingDamagePenaltyPercent is -25): the weapon
	/// and the melee strike read it on the way out.
	/// </summary>
	public float DamageDealtPercent { get; set; }

	/// <summary>
	/// The target's spirit, in percent on top of it (Spirit Sap's TechPowerReduction is -30): its casts scale by
	/// the reduced total while the status rides it.
	/// </summary>
	public float TechPowerPercent { get; set; }

	/// <summary>
	/// Distance a ground dash covers, in percent on top of it (the banner's DashSlowPercent is -20, so a dash under
	/// it covers 80% of its own): the game's MOVEMENT_GROUND_DASH_REDUCTION_PERCENT.
	/// </summary>
	public float DashScalePercent { get; set; }

	/// <summary>
	/// The fastest the target's camera turns, in degrees a second (the fear's <c>CameraTurnRateMax</c> is 15).
	/// Zero leaves the look alone; the tightest cap on a target wins.
	/// </summary>
	public float CameraTurnRateMax { get; set; }

	/// <summary>
	/// The target's air control, in percent on top of it (the fear's <c>AirControlAccelPercent</c> is -50, so
	/// the keys add half in the air): the strongest penalty wins, as the slows do.
	/// </summary>
	public float AirControlPercent { get; set; }

	/// <summary>
	/// Most one hit may take off the target while the status rides it (Royal Pestments' MaxDamagePerHit, 250 from
	/// tier three); zero means no cap.
	/// </summary>
	public float DamageCapPerHit { get; set; }

	/// <summary>
	/// Whether the target cannot be slowed at all while the status rides it (the banner's ally buff,
	/// MODIFIER_STATE_SLOW_IMMUNE): the slows it carries stop contributing for as long as it holds.
	/// </summary>
	public bool SlowImmune { get; set; }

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
