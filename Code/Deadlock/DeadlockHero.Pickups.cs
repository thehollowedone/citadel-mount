using System;

namespace Deadlock;

/// <summary>
/// The permanent stats the map's powerup pickups have paid this hero. A pickup is one modifier value added for the
/// rest of the match; the shop folds these into the totals it sums, so one rides the same surface an item's stat
/// does. A knockout, a level or a hero switch keeps them, and the gear going with the round takes them.
/// </summary>
public sealed partial class DeadlockHero
{
	[Sync( SyncFlags.FromHost )] public float PickupTechPower { get; private set; }
	[Sync( SyncFlags.FromHost )] public float PickupFireRate { get; private set; }
	[Sync( SyncFlags.FromHost )] public float PickupClipPercent { get; private set; }
	[Sync( SyncFlags.FromHost )] public float PickupHealth { get; private set; }
	[Sync( SyncFlags.FromHost )] public float PickupCooldownReduction { get; private set; }
	[Sync( SyncFlags.FromHost )] public float PickupWeaponDamage { get; private set; }
	[Sync( SyncFlags.FromHost )] public float PickupBulletResist { get; private set; }
	[Sync( SyncFlags.FromHost )] public float PickupTechResist { get; private set; }
	[Sync( SyncFlags.FromHost )] public float PickupAbilityRange { get; private set; }
	[Sync( SyncFlags.FromHost )] public float PickupAbilityRadius { get; private set; }
	[Sync( SyncFlags.FromHost )] public float PickupMoveSpeed { get; private set; }

	/// <summary>
	/// Adds one pickup's modifier value, and answers false for a stat this hero has no surface for so the caller can
	/// name it rather than let the pickup pay nothing.
	/// </summary>
	internal bool GrantPickup( string stat, float amount )
	{
		if ( !Networking.IsHost || !float.IsFinite( amount ) ) return false;

		switch ( stat )
		{
			case "MODIFIER_VALUE_TECH_POWER": PickupTechPower += amount; return true;
			case "MODIFIER_VALUE_FIRE_RATE": PickupFireRate += amount; return true;
			case "MODIFIER_VALUE_AMMO_CLIP_SIZE_PERCENT": PickupClipPercent += amount; return true;
			case "MODIFIER_VALUE_HEALTH_MAX": PickupHealth += amount; return true;
			case "MODIFIER_VALUE_COOLDOWN_REDUCTION_PERCENTAGE": PickupCooldownReduction += amount; return true;
			case "MODIFIER_VALUE_WEAPON_DAMAGE_INCREASE": PickupWeaponDamage += amount; return true;
			case "MODIFIER_VALUE_BULLET_ARMOR_DAMAGE_RESIST": PickupBulletResist += amount; return true;
			case "MODIFIER_VALUE_TECH_RESIST": PickupTechResist += amount; return true;
			case "MODIFIER_VALUE_TECH_RANGE_PERCENT": PickupAbilityRange += amount; return true;
			case "MODIFIER_VALUE_TECH_RADIUS_PERCENT": PickupAbilityRadius += amount; return true;
			case "MODIFIER_VALUE_MOVEMENT_SPEED_MAX": PickupMoveSpeed += amount; return true;
		}
		return false;
	}

	/// <summary>The pickups a match paid go with the match's gear.</summary>
	internal void ClearPickups()
	{
		if ( !Networking.IsHost ) return;
		PickupTechPower = PickupFireRate = PickupClipPercent = PickupHealth = PickupCooldownReduction = 0f;
		PickupWeaponDamage = PickupBulletResist = PickupTechResist = 0f;
		PickupAbilityRange = PickupAbilityRadius = PickupMoveSpeed = 0f;
	}
}
