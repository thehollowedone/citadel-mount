using System;
using System.Linq;
using Sandbox.Npcs;

namespace Deadlock;

/// <summary>
/// The parry, from the shipped ability data in <c>scripts/abilities.vdata</c>: the innate slot every hero binds (the
/// <c>citadel_ability_melee_parry</c> on <c>ESlot_Ability_Innate_3</c>, Deadlock's <c>HeldItem</c> key — F in
/// <c>cfg/citadel_keys.lst</c>, <c>+in_ability_held</c>) and the shorter window the melee press carries itself
/// (<c>citadel_hold_melee</c>). A melee strike landing inside either window is caught instead of taken: its
/// attacker is stunned, and the innate parry also marks it for <see cref="Settings.DamageTakenPercent"/> more
/// damage and gives the parrier <see cref="Settings.MoveSpeed"/> to close on it.
/// </summary>
/// <remarks>
/// <para>
/// The innate parry: <c>m_flActiveTime</c> 0.75 is the window it opens from the press, <c>AbilityCooldown</c> 4.5
/// runs from that press and the ability costs no resource (<c>AbilityResourceCost</c> 0) and carries no charges.
/// Melee Rebuttal's <c>ParryCooldownReduction</c> 1.25 —
/// <c>MODIFIER_VALUE_PARRY_COOLDOWN_REDUCTION_FIXED</c>, auto-registered on its
/// <c>modifier_rebuttal_watcher</c> — is fixed seconds off that cooldown, so a holder pays 3.25.
/// A catch stuns for <c>ParriedStunTime</c> 2.75, marks <c>VictimDamageTakenScale</c> 25 and runs
/// <c>m_flSuccessActiveTime</c> 0.3 at <c>ParryMoveSpeed</c> 50; a window that catches nothing costs
/// <c>m_flWhiffDuration</c> 1. The server class confirms the shape: <c>CCitadel_Ability_MeleeParry</c> keeps
/// <c>m_flParryStartTime</c>, <c>m_flParryActiveTime</c>, <c>m_flParrySuccessEndTime</c> and <c>m_bAttackParried</c>
/// as its network vars.
/// </para>
/// <para>
/// The melee's own window: <c>citadel_hold_melee</c> carries <c>m_flParryWindow</c> 0.28 and
/// <c>m_flParryStunTime</c> 1.1 for every hero — a press arms it, and a catch stuns its attacker for 1.1 with no
/// damage amp, wearing the melee's own activate, success particle and sound.
/// </para>
/// <para>
/// The edges the data alone left open, as the server class implements them. The window is <c>m_flActiveTime</c>
/// and nothing more: each time it expires, a key still held extends it by <c>m_flHoldExtensionTime</c> 0.1, up
/// to <c>MODIFIER_VALUE_PARRY_MAX_HOLD_TIME</c> — ability modifier value 257, registered with a default of 0 and
/// named by no entry in <c>scripts/abilities.vdata</c>, so a held key adds nothing anywhere in the shipped game.
/// A window that catches nothing applies <c>m_ParryEndVisualModifier</c> for <c>m_flParryEndVisualTime</c> 0.6
/// and fires the "Parry Miss" game event; that modifier is hidden and carries neither a particle nor a status
/// effect, so it draws nothing. The catch answers ability hits as well as melee ones, playing
/// <c>m_SuccessfulAbilityParryParticle</c>, but only an ability a <c>CCitadel_Modifier_CounterspellWatcher</c>
/// intercepts reaches it: the watcher arms on the parry's press for the Counter Spell entry's
/// <c>SpellParryDuration</c> 0.8 and one interception spends it. Without Counter Spell the catch is melee
/// only. A parried boss is not stunned the way a hero is: it takes <c>m_ParryBossVictimNoMeleeModifier</c>
/// (<c>MODIFIER_STATE_MELEE_DISABLED</c>) for <c>m_flBossVictimNoMeleeTime</c> 7, then
/// <c>m_ParryBossVictimCalmModifier</c> (<c>MODIFIER_STATE_AI_FORCE_CALM</c>) for
/// <c>m_flBossVictimCalmTime</c> 2.25.
/// </para>
/// </remarks>
internal sealed class DeadlockParry
{
	/// <summary>What one parry is worth, read once from the ability entries.</summary>
	internal sealed record Settings(
		float Window, float Cooldown, float StunTime, float DamageTakenPercent, float MoveSpeed, float SuccessWindow,
		float WhiffDuration, float MeleeWindow, float MeleeStunTime, float Reach,
		string ActiveParticle, string SuccessParticle, string AbilityParticle, string VictimParticle, string MeleeActiveParticle, string MeleeSuccessParticle,
		string CastSound, string SuccessSound, string TrooperSound, string MeleeSuccessSound, string AnimTag );

	private const string AbilityKey = "citadel_ability_melee_parry";
	private const string MeleeKey = "citadel_hold_melee";

	private static Settings cached;
	private static int cachedFileCount = -1;

	/// <summary>
	/// The two entries' numbers. Re-read when the mounted VData files change count, so a mount swapped under a
	/// live session does not keep the previous game's parry.
	/// </summary>
	internal static Settings Load()
	{
		var abilities = DeadlockVData.Find( "scripts/abilities.vdata" );
		var count = abilities?.Data?.Count ?? 0;
		if ( cached is not null && count == cachedFileCount )
			return cached;

		var parry = abilities?.Get( AbilityKey );
		var melee = abilities?.Get( MeleeKey );

		static float Property( KVObject entry, string name )
			=> entry is null ? 0f : DeadlockHeroData.AbilityProperty( entry, name, 0f );

		static float Field( KVObject entry, string name )
			=> entry is null ? 0f : entry.GetFloatProperty( name, 0f );

		static string Text( KVObject entry, string name )
			=> entry is null ? null : entry.GetStringProperty( name );

		cachedFileCount = count;
		return cached = new Settings(
			Window: Field( parry, "m_flActiveTime" ),
			Cooldown: Property( parry, "AbilityCooldown" ),
			StunTime: Property( parry, "ParriedStunTime" ),
			DamageTakenPercent: Property( parry, "VictimDamageTakenScale" ),
			MoveSpeed: Property( parry, "ParryMoveSpeed" ),
			SuccessWindow: Field( parry, "m_flSuccessActiveTime" ),
			WhiffDuration: Field( parry, "m_flWhiffDuration" ),
			MeleeWindow: Field( melee, "m_flParryWindow" ),
			MeleeStunTime: Field( melee, "m_flParryStunTime" ),
			Reach: Property( melee, "MeleeAttackLength" ),
			ActiveParticle: Text( parry, "m_ActiveParryParticle" ),
			SuccessParticle: Text( parry, "m_SuccessfulParryParticle" ),
			AbilityParticle: Text( parry, "m_SuccessfulAbilityParryParticle" ),
			VictimParticle: parry?.GetSubCollection( "m_ParryVictimModifier" )?.GetStringProperty( "m_strParticleEffect" ),
			MeleeActiveParticle: Text( melee, "m_ParryActivateParticle" ),
			MeleeSuccessParticle: Text( melee, "m_SuccessfulParryParticle" ),
			CastSound: Text( parry, "m_strCastSound" ),
			SuccessSound: Text( parry, "m_strSuccessfulParrySound" ),
			TrooperSound: Text( parry, "m_strSuccessfulParryTrooperSound" ),
			MeleeSuccessSound: Text( melee, "m_strSuccessfulParrySound" ),
			AnimTag: Text( parry, "m_strAG2SourceName" ) );
	}

	private readonly Settings data = Load();

	// The innate window still open, the cooldown from its press, the success window the parry's own catch runs, the
	// whiff a window that caught nothing leaves behind, the melee press's shorter window, and the ability window
	// Counter Spell's watcher arms from the same press.
	private float window, cooldown, success, whiff, meleeWindow, abilityWindow;
	private DeadlockParticleEffect stance;

	/// <summary>Whether the parry's own catch is running, which is when its move speed applies.</summary>
	internal float SpeedBonus => success > 0f ? data.MoveSpeed : 0f;

	/// <summary>
	/// Opens the innate parry. False when its cooldown has not run, a press is already open, a whiff is still
	/// running, the hero is stunned or busy with an action (<c>m_bitsPreCastEnabledStateMask</c> is
	/// MODIFIER_STATE_BUSY_WITH_ACTION), or the data carries no window.
	/// </summary>
	internal bool Press( DeadlockHero hero, bool actionBusy )
	{
		// ability_golden_idol's holding modifier sets MODIFIER_STATE_PARRY_DISABLED: a carrier's F throws the urn.
		if ( hero.Scene.GetAllComponents<DeadlockUrn>().Any( u => u.State == DeadlockUrn.Stage.Carried && u.Carrier == hero.GameObject ) )
			return false;

		if ( data.Window <= 0f || actionBusy || window > 0f || cooldown > 0f || whiff > 0f )
			return false;
		if ( DeadlockStatus.IsStunned( hero.GameObject ) )
			return false;

		window = data.Window;
		var items = hero.GetComponentInParent<DeadlockItemActives>();
		bool held = items.IsValid();
		// Melee Rebuttal's ParryCooldownReduction is fixed seconds off this ability's own cooldown, not a percent
		// of a slot's: 4.5 becomes 3.25 while the item is worn.
		cooldown = MathF.Max( 0f, data.Cooldown - (held ? items.ParryCooldownReduction : 0f) );
		abilityWindow = held ? items.SpellParryWindow : 0f;
		stance = hero.PlayEffect( data.ActiveParticle, hero.WorldPosition, Rotation.FromYaw( hero.EyeAngles.yaw ), true, attachment: "palm_L" );
		DeadlockMapAudio.PlayEvent( data.CastSound, hero.GameObject, hero.WorldPosition );
		hero.Trigger( data.AnimTag );
		return true;
	}

	/// <summary>Arms the melee press's own parry window and its activate flash.</summary>
	internal void MeleePressed( DeadlockHero hero )
	{
		if ( data.MeleeWindow <= 0f )
			return;

		meleeWindow = data.MeleeWindow;
		hero.PlayEffect( data.MeleeActiveParticle, hero.WorldPosition, Rotation.FromYaw( hero.EyeAngles.yaw ), true, attachment: "palm_L" );
	}

	internal void Update( float dt, DeadlockHero hero )
	{
		cooldown = MathF.Max( 0f, cooldown - dt );
		success = MathF.Max( 0f, success - dt );
		whiff = MathF.Max( 0f, whiff - dt );
		meleeWindow = MathF.Max( 0f, meleeWindow - dt );
		abilityWindow = MathF.Max( 0f, abilityWindow - dt );

		if ( window <= 0f )
			return;

		// A stun interrupts the parry (m_bitsInterruptingStates), and a window nothing lands in ends as a whiff.
		window -= dt;
		if ( window > 0f && !DeadlockStatus.IsStunned( hero.GameObject ) )
			return;

		// A stun drops both windows; a window that simply ran out leaves the item's 0.8 to finish on its own.
		if ( DeadlockStatus.IsStunned( hero.GameObject ) )
			abilityWindow = 0f;

		window = 0f;
		whiff = data.WhiffDuration;
		DeadlockHero.StopEffect( ref stance );
	}

	/// <summary>
	/// Catches a melee strike landing inside an open window: the attacker is stunned — 2.75 by the innate parry,
	/// which also marks it for 25% more damage, or 1.1 by the melee press — and the feedback the data names plays.
	/// An ability landing inside the Counter Spell window is caught instead of taken: it is dropped without
	/// stunning its caster, wears the ability-parry particle, and the item pays its heal and cooldown. False
	/// leaves the hit to land.
	/// </summary>
	internal bool TryCatch( DeadlockHero hero, in DamageInfo hit )
	{
		var melee = hit.Tags.Has( "melee" );
		if ( melee ? window <= 0f && meleeWindow <= 0f : abilityWindow <= 0f || !hit.Tags.Has( "ability" ) )
			return false;

		var attacker = hit.Attacker;
		if ( !attacker.IsValid() || attacker == hero.GameObject || attacker.Scene != hero.Scene )
			return false;
		// The melee catch only lands inside the parry's reach; an ability the item intercepts is caught wherever
		// its caster stood.
		if ( melee && (!float.IsFinite( data.Reach ) || data.Reach <= 0f ||
			attacker.WorldPosition.DistanceSquared( hero.WorldPosition ) > data.Reach * data.Reach) )
			return false;

		var chest = hero.WorldPosition + Vector3.Up * (hero.StandingHeight * 0.6f);
		var facing = Rotation.FromYaw( hero.EyeAngles.yaw );
		DeadlockVoice.Parried( hero );

		if ( !melee )
		{
			window = meleeWindow = abilityWindow = whiff = 0f;
			success = data.SuccessWindow;
			DeadlockHero.StopEffect( ref stance );
			hero.PlayEffect( data.AbilityParticle, chest, facing, true );
			hero.GetComponentInParent<DeadlockItemActives>()?.SpellParried();
			return true;
		}

		var innate = window > 0f;
		var stun = innate ? data.StunTime : data.MeleeStunTime;
		window = meleeWindow = abilityWindow = whiff = 0f;
		DeadlockHero.StopEffect( ref stance );

		var trooper = attacker.GetComponentInParent<BaseCombatNpc>().IsValid();
		var sound = innate ? (trooper ? data.TrooperSound : data.SuccessSound) : data.MeleeSuccessSound;
		if ( innate )
			success = data.SuccessWindow;
		hero.PlayEffect( innate ? data.SuccessParticle : data.MeleeSuccessParticle, chest, facing, true );
		DeadlockMapAudio.PlayEvent( sound, hero.GameObject, chest );

		DeadlockStatus.Apply( attacker, new DeadlockStatusSpec
		{
			Attacker = hero.GameObject,
			Name = innate ? AbilityKey : MeleeKey,
			Duration = stun,
			Stunned = true,
			DamageTakenPercent = innate ? data.DamageTakenPercent : 0f,
			Particle = innate ? data.VictimParticle : null
		} );
		return true;
	}

	/// <summary>Drops every window, for a knockout or a possession change.</summary>
	internal void Clear()
	{
		window = cooldown = success = whiff = meleeWindow = abilityWindow = 0f;
		DeadlockHero.StopEffect( ref stance );
	}
}
