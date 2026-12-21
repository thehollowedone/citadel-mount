using System;

namespace Deadlock;

public sealed partial class DeadlockHero
{
	// Nothing hangs at the body's weapon_attach point, and nothing needs to: every hero that holds a gun draws it
	// in its own model, skinned to the rig's weapon bone (kelvin's `gun` mesh, werewolf's primary_weapon_only
	// slice, doorman's doorman_gun draw call), and the game ships no held-weapon model to hang in its place -
	// m_mapWeaponInfos carries no model field for any weapon and models/weapons holds no hero gun. The two bodies
	// with no weapon geometry at all, drifter and inferno, have none in the game either: their muzzle points ride
	// the hand, on the weapon bone drifter's arm drives and on inferno's index fingertip.
	private DeadlockHeroData.PrimaryAction weaponSwap;
	private float weaponSwapUntil;
	private float weaponSwapStart;
	private string weaponSwapSource;

	/// <summary>
	/// The body group choice a swapped weapon puts on the body, by the weapon's own key. The priest's crossbow is the
	/// one: his body carries the crossbow in its base mesh and the rifle in a body group of its own, so the crossbow
	/// shows by switching that group to <c>crossbow_out</c> (the model's <c>default_@3_#&amp;crossbow_out</c>). The
	/// game's weapon data names no group for either weapon; the model does.
	/// </summary>
	private static readonly Dictionary<string, (string Group, string Choice)> SwapBodyGroups = new()
	{
		["citadel_weapon_priest_crossbow"] = ("default", "crossbow_out"),
	};

	/// <summary>The choice the body group rests on while no swap is holding a weapon (his rifle's).</summary>
	private const string SwapBodyGroupRest = "base";

	/// <summary>
	/// The weapon in the hero's hands: the one a swap ability put there, else the weapon set's alternative weapon while
	/// its button is held (ESlot_Weapon_Secondary, fired on the zoom key), else the hero's own from
	/// <c>scripts/heroes.vdata</c>. The clip, cycle, falloff and cues all go through this.
	/// </summary>
	public DeadlockHeroData.PrimaryAction Primary =>
		weaponSwap ?? (AltWeaponHeld ? Data?.Secondary : Data?.Primary);

	/// <summary>
	/// Whether the alternative weapon is the one in hand: the hero's weapon set binds one (four heroes do, on
	/// ESlot_Weapon_Secondary) and the zoom key that fires it is held. A swap ability's weapon wins.
	/// </summary>
	public bool AltWeaponHeld => weaponSwap is null && Data?.Secondary is not null && input.Zoom;

	/// <summary>Whether the weapon in hand is held at its sights this update (the zoom key, on a weapon that zooms).</summary>
	public bool ZoomHeld => input.Zoom && Primary is { CanZoom: true };

	/// <summary>
	/// The weapon's live cone penalty, in degrees: what the shots since it was last quiet added, held for the weapon's
	/// decay delay before it narrows. The reticle reads it to show the cone a shot strays inside.
	/// </summary>
	internal float Bloom => bloom;

	/// <summary>The trigger the weapon in hand answers to: the alternative weapon rides the zoom key, the primary the fire
	/// key, so the same hold that aims a weapon down sights fires the second weapon of a set that has one.</summary>
	private bool TriggerHeld => AltWeaponHeld ? input.Zoom : input.PrimaryHeld;

	/// <summary>The weapon key a swap is holding, null while the hero carries its own.</summary>
	public string SwappedWeapon => weaponSwap?.Key;

	/// <summary>The signature slot that swapped the weapon in, so its own key can take it back while it charges.</summary>
	public string SwappedBy => weaponSwapSource;

	/// <summary>
	/// Puts a weapon ability's primary in the hero's hands for <paramref name="duration"/> seconds, refilling the clip
	/// and dropping any reload or burst in flight. Zero holds it until <see cref="EndWeaponSwap"/> or a knockout: the
	/// nurse's needles run on charges, and the game gives them no AbilityDuration.
	/// </summary>
	internal bool SwapWeapon( string abilityKey, float duration, float allyHeal = 0f, string allyHealParticle = null, string slotKey = null )
	{
		if ( !Networking.IsHost || weaponSwap is not null || !Active ) return false;
		if ( DeadlockHeroData.Weapon( abilityKey ) is not { } weapon ) return false;

		// A swapped weapon carries the same levels the hero's own does (m_flBulletDamage per boon).
		weapon.Damage = weapon.BaseDamage + Math.Max( 0, Data?.BoonsAt( Level ) ?? 0 ) * Math.Max( 0, Data?.BoonBulletDamage ?? 0f );
		weaponSwap = weapon with { AllyHeal = allyHeal, AllyHealParticle = allyHealParticle };
		weaponSwapSource = slotKey;
		weaponSwapStart = Time.Now;
		weaponSwapUntil = duration > 0f ? Time.Now + duration : float.MaxValue;
		// A weapon that heals allies changes the model's own set: the nurse's jar liquid turns healing-coloured.
		SetBodyVariant( allyHeal > 0f ? "healing" : "" );
		SetSwapBodyGroup( weapon.Key );

		// The old weapon's clip and its reload go with it; the hero's own clip is what comes back.
		ReloadTime = 0;
		burstShots = 0;
		actionDelay = 0;
		spin = 0;
		primaryClip = LoadedCapacity;
		return true;
	}

	/// <summary>
	/// Takes a swapped weapon back, no sooner than <paramref name="minTime"/> after it went in hand (the game's
	/// m_flMinTimeBeforeSwappingBack keeps a toggle from flipping on the press that armed it). True: it changed hands.
	/// </summary>
	internal bool EndWeaponSwap( float minTime = 0f )
	{
		if ( !Networking.IsHost || weaponSwap is null || Time.Now - weaponSwapStart < minTime ) return false;
		RestoreWeapon();
		return true;
	}

	/// <summary>Puts the hero's own weapon back, whatever the swap was waiting for.</summary>
	internal void RestoreWeapon()
	{
		if ( weaponSwap is null ) return;
		weaponSwap = null;
		weaponSwapSource = null;
		weaponSwapUntil = 0f;
		ReloadTime = 0;
		burstShots = 0;
		primaryClip = LoadedCapacity;
		SetBodyVariant( "" );
		SetSwapBodyGroup( null );
	}

	/// <summary>
	/// Puts a swapped weapon's choice on the body group it belongs to, or the resting choice when no swap is
	/// holding one. A model without the group (every hero but the priest) is left alone.
	/// </summary>
	private void SetSwapBodyGroup( string weaponKey )
	{
		if ( !body.IsValid() ) return;

		var held = weaponKey is not null && SwapBodyGroups.TryGetValue( weaponKey, out var entry ) ? entry : default;

		foreach ( var group in SwapBodyGroups.Values.Select( x => x.Group ).Distinct() )
			body.SetDeadlockBodyGroup( group, held.Group == group ? held.Choice : SwapBodyGroupRest );
	}

	// A swap runs out on its own clock, whatever the hero is doing with the trigger.
	private void TickWeaponSwap()
	{
		if ( weaponSwap is not null && Time.Now >= weaponSwapUntil ) RestoreWeapon();
	}
}
