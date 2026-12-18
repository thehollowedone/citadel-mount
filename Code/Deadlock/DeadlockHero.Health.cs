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

	internal void SetGearHealth( float amount, bool purchased = false )
	{
		if ( MaxHealth > 0 )
		{
			var change = amount - GearHealth;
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

	private void LoadVitals()
	{
		if ( !Networking.IsHost ) return;
		// Switching profiles preserves the fraction of health remaining, including a knockout.
		float fraction = MaxHealth > 0 ? Health / MaxHealth : 1;
		MaxHealth = (Data.MaxHealth is > 0 and <= 100000 ? Data.MaxHealth : 740) + healthBonus + GearHealth;
		Health = Math.Clamp( fraction, 0, 1 ) * MaxHealth;
	}

	internal void SetHealthBonus( float bonus )
	{
		if ( !Networking.IsHost || MaxHealth <= 0 || !float.IsFinite( bonus ) || bonus < 0 ) return;
		var change = bonus - healthBonus;
		healthBonus = bonus;
		MaxHealth += change;
		if ( Health > 0 ) Health = Math.Min( MaxHealth, Health + Math.Max( 0, change ) );
	}

	internal void Heal( float amount )
	{
		if ( Networking.IsHost && Active && Health > 0 && float.IsFinite( amount ) && amount > 0 )
			Health = Math.Min( MaxHealth, Health + amount );
	}

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || !Active || Scene.IsEditor || Health <= 0 ||
			!float.IsFinite( hit.Damage ) || hit.Damage <= 0 ||
			(hit.Attacker.IsValid() && hit.Attacker.Scene != Scene) ) return;
		// Spirit-tagged hits answer to spirit resist; everything else the mount fires is bullets.
		bool spirit = hit.Tags.Has( "spirit" );
		float resist = spirit ? GearTechResist : GearBulletResist;
		if ( !spirit && hit.Attacker.IsValid() &&
			(hit.Attacker.GetComponentInParent<BaseCombatNpc>() is { Active: true } ||
				hit.Attacker.GetComponentInParent<DeadlockMidboss>() is { Active: true }) )
			resist += GearNonPlayerResist;
		Health = Math.Max( 0, Health - hit.Damage * (1 - Math.Clamp( resist, -100, 90 ) * .01f) );
		combatTime = OutOfCombatDelay;
		if ( Health > 0 ) return;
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
		pendingAction = null;
		MoveState = HeroMoveState.Normal;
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
