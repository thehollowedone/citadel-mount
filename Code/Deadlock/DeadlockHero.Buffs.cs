using System;
using System.Collections.Generic;

namespace Deadlock;

public sealed partial class DeadlockHero
{
	// A buff a cast or a status leaves on the hero's weapon for a while: the wraith's rapid fire, the knight's
	// barrier on an ally.
	private sealed class WeaponBuff
	{
		public string Name;
		public float Left, FireRate, DamagePercent, Lifesteal, MagicDamage;
		public bool UnlimitedAmmo;
	}

	private readonly List<WeaponBuff> buffs = [];

	/// <summary>Fire rate the weapon buffs add, in percent (the rapid fire's BonusFireRate is 20).</summary>
	public float BuffFireRate { get; private set; }

	/// <summary>Weapon damage the buffs add, in percent (the knight barrier's BaseAttackDamagePercent is 25).</summary>
	public float BuffWeaponDamage { get; private set; }

	/// <summary>Bullet lifesteal the buffs add, in percent of the damage a shot lands.</summary>
	public float BuffLifesteal { get; private set; }

	/// <summary>Spirit damage a bullet carries while buffed, on top of its own (the rapid fire's MagicDamagePerBullet).</summary>
	public float BuffMagicDamage { get; private set; }

	/// <summary>Whether the buffs fill the clip on their own: the rapid fire's upgraded UnlimitedAmmo.</summary>
	public bool BuffUnlimitedAmmo { get; private set; }

	/// <summary>
	/// Leaves a weapon buff on the hero for <paramref name="duration"/> seconds, refreshing one of the same name
	/// instead of stacking a second, the way the game refreshes a modifier.
	/// </summary>
	internal void AddWeaponBuff( string name, float duration, float fireRate = 0f, float damagePercent = 0f,
		float lifesteal = 0f, bool unlimitedAmmo = false, float magicDamage = 0f )
	{
		if ( !Networking.IsHost || string.IsNullOrEmpty( name ) || !float.IsFinite( duration ) || duration <= 0f ) return;

		var buff = buffs.Find( b => b.Name == name );
		if ( buff is null ) buffs.Add( buff = new WeaponBuff { Name = name } );
		buff.Left = duration;
		buff.FireRate = fireRate;
		buff.DamagePercent = damagePercent;
		buff.Lifesteal = lifesteal;
		buff.UnlimitedAmmo = unlimitedAmmo;
		buff.MagicDamage = magicDamage;
		RecountBuffs();
	}

	/// <summary>Takes one buff off by name, when the status that granted it falls away.</summary>
	internal void RemoveWeaponBuff( string name )
	{
		if ( buffs.RemoveAll( b => b.Name == name ) > 0 ) RecountBuffs();
	}

	internal void ClearWeaponBuffs()
	{
		if ( buffs.Count == 0 ) return;
		buffs.Clear();
		RecountBuffs();
	}

	private void TickWeaponBuffs( float dt )
	{
		if ( buffs.Count == 0 ) return;
		var dropped = false;
		for ( var i = buffs.Count - 1; i >= 0; i-- )
		{
			buffs[i].Left -= dt;
			if ( buffs[i].Left > 0f ) continue;
			buffs.RemoveAt( i );
			dropped = true;
		}
		if ( dropped ) RecountBuffs();
	}

	// The buffs add up: the game sums modifiers of the same stat, and one buff expiring leaves the rest standing.
	private void RecountBuffs()
	{
		float fireRate = 0f, damage = 0f, lifesteal = 0f, magic = 0f;
		var unlimited = false;
		foreach ( var buff in buffs )
		{
			fireRate += buff.FireRate;
			damage += buff.DamagePercent;
			lifesteal += buff.Lifesteal;
			magic += buff.MagicDamage;
			unlimited |= buff.UnlimitedAmmo;
		}
		BuffFireRate = fireRate;
		BuffWeaponDamage = damage;
		BuffLifesteal = lifesteal;
		BuffMagicDamage = magic;
		BuffUnlimitedAmmo = unlimited;
	}
}
