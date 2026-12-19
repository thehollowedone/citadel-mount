using System;
using Sandbox.Npcs;

namespace Deadlock;

public sealed partial class DeadlockHero : Component.IDamageable
{
	[Sync( SyncFlags.FromHost )] public float Health { get; private set; }
	[Sync( SyncFlags.FromHost )] public float MaxHealth { get; private set; }
	public bool KnockedOut => MaxHealth > 0 && Health <= 0;
	private Vector3 practiceStart;
	private Angles practiceFacing;
	private float recovery, healthBonus;
	internal float GearHealth, GearSprint, GearStamina, GearRecovery, GearClipPercent, GearClipBonus, GearDamage;
	internal float GearBulletResist, GearTechResist, GearMoveSpeed, GearRegenAmp;
	internal float GearFireRate, GearReloadSpeed, GearCooldownReduction, GearLifesteal, GearAttackRangePercent;
	internal float GearCloseRange, GearCloseRangeDistance, GearLongRange, GearLongRangeDistance, GearNonPlayerDamage, GearNonPlayerResist;
	internal float GearMeleeDamage, GearHealthPercent;

	// Every max-health write composes the raw total, then the gear's percent loss rides on the whole
	// (Glass Cannon's -13%), deltas included, so the number never drifts between recalcs.
	private float HealthFactor => 1f + GearHealthPercent * .01f;

	/// <summary>What a hero kill drops in a live round (the game shares the pot by m_flHeroKillGoldShareFrac; this mount pays it as one orb).</summary>
	[Property, Group( "Combat" )] public int KillSouls { get; set; } = 250;

	private GameObject lastAttacker;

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

	// The one place max health is composed: the game's base, the flat bonuses, then the gear's percent
	// (Glass Cannon's -13%) over the whole. Deltas re-compose instead of patching, so the number cannot drift.
	private float ComposeMaxHealth()
		=> ((Data.MaxHealth is > 0 and <= 100000 ? Data.MaxHealth : 740) + healthBonus + GearHealth) * HealthFactor;

	private void LoadVitals()
	{
		if ( !Networking.IsHost ) return;
		// Switching profiles preserves the fraction of health remaining, including a knockout.
		float fraction = MaxHealth > 0 ? Health / MaxHealth : 1;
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

	internal void Heal( float amount )
	{
		// The regen amp answers every heal the hero receives - ticks, HoTs, lifesteal - so it lives here once.
		if ( Networking.IsHost && Active && Health > 0 && float.IsFinite( amount ) && amount > 0 )
			Health = Math.Min( MaxHealth, Health + amount * (1 + GearRegenAmp * .01f) );
	}

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || !Active || Scene.IsEditor || Health <= 0 ||
			!float.IsFinite( hit.Damage ) || hit.Damage <= 0 ||
			(hit.Attacker.IsValid() && hit.Attacker.Scene != Scene) ) return;
		if ( TryParry( hit ) ) return;
		if ( hit.Attacker.IsValid() ) lastAttacker = hit.Attacker;
		// Heroes raise no damage events of their own, so the intake applies the statuses' damage-taken
		// scale here; a hit the attacker already scaled carries the tag and skips it.
		if ( !hit.Tags.Has( DeadlockStatus.AmplifiedTag ) )
			hit.Damage *= DeadlockStatus.DamageTakenScale( GameObject );
		// Spirit- and ability-tagged hits answer to spirit resist; everything else the mount fires is bullets.
		bool spirit = hit.Tags.Has( "spirit" ) || hit.Tags.Has( "ability" ) || hit.Tags.Has( "status" );
		float resist = spirit ? GearTechResist : GearBulletResist;
		if ( !spirit && hit.Attacker.IsValid() &&
			(hit.Attacker.GetComponentInParent<BaseCombatNpc>() is { Active: true } ||
				hit.Attacker.GetComponentInParent<DeadlockMidboss>() is { Active: true }) )
			resist += GearNonPlayerResist;
		Health = Math.Max( 0, Health - hit.Damage * (1 - Math.Clamp( resist, -100, 90 ) * .01f) );
		combatTime = OutOfCombatDelay;
		if ( Health > 0 ) return;
		DropKillOrb();
		DeadlockItemActives.OnHeroKilled( GameObject, lastAttacker );
		recovery = 4;
		foreach ( var pit in Scene.GetAllComponents<DeadlockMidboss>() )
			recovery = Math.Min( recovery, 4 * pit.RecoveryScale( SpawnTeam ) );
		if ( controller.IsValid() ) controller.Velocity = Vector3.Zero;
		ClearTransientMovement();
	}

	private void ClearTransientMovement()
	{
		abilities?.Clear();
		mantlePushTime = 0;
		StopEffect( ref meleeChargeEffect );
		StopEffect( ref slideEffect );
		StopEffect( ref dashEffect );
		meleePhase = MeleePhase.None;
		parryWindow = 0;
		pendingAction = null;
		MoveState = HeroMoveState.Normal;
	}

	/// <summary>
	/// The parry: a melee strike (tagged, and from within melee reach) landing inside the window the press armed is
	/// caught instead of taken — the game stuns its attacker for ParriedStunTime and marks it for
	/// VictimDamageTakenScale more damage, and the hero gets ParryMoveSpeed to close on it. False keeps the hit.
	/// </summary>
	private bool TryParry( in DamageInfo hit )
	{
		if ( parryWindow <= 0f || Data is null || !hit.Tags.Has( "melee" ) || !hit.Attacker.IsValid() ||
			hit.Attacker == GameObject || hit.Attacker.Scene != Scene ) return false;
		var attacker = hit.Attacker;
		if ( WorldPosition.DistanceSquared( attacker.WorldPosition ) > Data.MeleeReach * Data.MeleeReach ) return false;

		parryWindow = 0f;
		parrySpeed = Data.ParriedStunTime;
		PlayEffect( Data.ParrySuccessParticle, WorldPosition + Vector3.Up * (StandingHeight * 0.6f), Rotation.FromYaw( EyeAngles.yaw ), true );
		DeadlockStatus.Apply( attacker, new DeadlockStatusSpec
		{
			Attacker = GameObject,
			Name = "citadel_ability_melee_parry",
			Duration = Data.ParriedStunTime,
			Stunned = true,
			DamageTakenPercent = Data.ParryDamageTakenPercent,
			Particle = Data.ParryVictimParticle
		} );
		return true;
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
		if ( routes.IsValid() && routes.RoundLive )
			DeadlockSouls.LaunchLane( station, WorldPosition, WorldRotation.Right, creditTeam, KillSouls, attacker, heroKill: true );
		else
			DeadlockSouls.Launch( station, WorldPosition, WorldRotation.Right );
	}

	private void UpdateVitals()
	{
		if ( !Networking.IsHost || Scene.IsEditor || Data is null || MaxHealth <= 0 ) return;
		if ( !KnockedOut )
		{
			if ( Health < MaxHealth )
				Heal( Time.Delta * (Data.HealthRegen + (IsOutOfCombat ? Data.RestRegen : 0)) * (1 + GearRegenAmp * .01f) );
			return;
		}
		if ( (recovery -= Time.Delta) > 0 ) return;
		WorldPosition = practiceStart;
		EyeAngles = practiceFacing;
		Transform.ClearInterpolation();
		combatTime = meleeCooldown = 0;
		Health = MaxHealth;
		Stamina = Data.Stamina + GearStamina + BridgeStat( "MODIFIER_VALUE_STAMINA" );
		ResetActions();
	}
}
