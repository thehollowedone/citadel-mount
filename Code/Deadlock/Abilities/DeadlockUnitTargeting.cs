using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// The classes of body an ability entry's <c>m_nAbilityTargetTypes</c> names: the game's own vocabulary for what a
/// cast may land on.
/// </summary>
[Flags]
internal enum DeadlockUnitClass
{
	None = 0,
	Hero = 1,
	Trooper = 2,
	Minion = 4,
	Neutral = 8,
	Boss = 16,
	Building = 32,
	Prop = 64,
	Pickup = 128,
}

/// <summary>
/// Who a cast's own entry lets it land on. <c>m_nAbilityTargetTypes</c> joins the classes with <c>|</c> and carries
/// the side in the class name (HERO_ENEMY against HERO_FRIENDLY); a body the map gives no team - a camp unit, a
/// breakable, the midboss - reads as an enemy, the rule <see cref="DeadlockLaneRoutes.Hostile"/> already answers
/// damage with. An entry that names no class reads as every enemy, which is what the unit-targeted casts fell
/// back to while this field went unread.
/// </summary>
internal static class DeadlockUnitTargeting
{
	/// <summary>What a body is, from the components the mount spawns: null for anything that is not a unit.</summary>
	internal static DeadlockUnitClass ClassOf( GameObject body )
	{
		if ( !body.IsValid() ) return DeadlockUnitClass.None;
		if ( body.GetComponentInParent<DeadlockHero>( true ) is not null ) return DeadlockUnitClass.Hero;
		if ( body.GetComponentInParent<MountedLaneTrooper>( true ) is not null ) return DeadlockUnitClass.Trooper;
		if ( body.GetComponentInParent<DeadlockSummon>( true ) is not null ||
			body.GetComponentInParent<DeadlockCritter>( true ) is not null ) return DeadlockUnitClass.Minion;
		if ( body.GetComponentInParent<MountedPlantNpc>( true ) is not null ) return DeadlockUnitClass.Neutral;
		if ( body.GetComponentInParent<DeadlockMidboss>( true ) is not null ) return DeadlockUnitClass.Boss;
		// An objective is the target the map gives a side: a guardian, a walker, a patron. A target with no side
		// is the hideout dummy, which reads as the hero it stands in for so a practice session can cast on it.
		if ( body.GetComponentInParent<DeadlockPracticeTarget>( true ) is { } target )
			return target.DefendingTeam is 2 or 3 ? DeadlockUnitClass.Building : DeadlockUnitClass.Hero;
		if ( body.GetComponentInParent<MountedBreakableProp>( true ) is not null ) return DeadlockUnitClass.Prop;
		if ( body.GetComponentInParent<DeadlockSouls>( true ) is not null ) return DeadlockUnitClass.Pickup;
		return DeadlockUnitClass.None;
	}

	// The tokens each class answers to: the side it stands on, then the side-free name the same class carries.
	private static readonly (DeadlockUnitClass Kind, string[] Enemy, string[] Friendly, string[] Either)[] Tokens =
	[
		(DeadlockUnitClass.Hero,
			["CITADEL_UNIT_TARGET_HERO_ENEMY"], ["CITADEL_UNIT_TARGET_HERO_FRIENDLY"], ["CITADEL_UNIT_TARGET_HERO"]),
		(DeadlockUnitClass.Trooper,
			["CITADEL_UNIT_TARGET_TROOPER_ENEMY"], ["CITADEL_UNIT_TARGET_TROOPER_FRIENDLY"], []),
		(DeadlockUnitClass.Minion,
			["CITADEL_UNIT_TARGET_MINION_ENEMY", "CITADEL_UNIT_TARGET_CREEP_ENEMY"],
			["CITADEL_UNIT_TARGET_MINION_FRIENDLY", "CITADEL_UNIT_TARGET_CREEP_FRIENDLY"], []),
		(DeadlockUnitClass.Neutral,
			["CITADEL_UNIT_TARGET_NEUTRAL"], ["CITADEL_UNIT_TARGET_NEUTRAL"], ["CITADEL_UNIT_TARGET_NEUTRAL"]),
		(DeadlockUnitClass.Boss,
			["CITADEL_UNIT_TARGET_BOSS_ENEMY"], ["CITADEL_UNIT_TARGET_BOSS_FRIENDLY"], ["CITADEL_UNIT_TARGET_BOSS"]),
		(DeadlockUnitClass.Building,
			["CITADEL_UNIT_TARGET_BUILDING_ENEMY"], ["CITADEL_UNIT_TARGET_BUILDING_FRIENDLY"], []),
		(DeadlockUnitClass.Prop,
			["CITADEL_UNIT_TARGET_PROP_ENEMY"], ["CITADEL_UNIT_TARGET_PROP_FRIENDLY"],
			["CITADEL_UNIT_TARGET_PROP", "CITADEL_UNIT_TARGET_BREAKABLE_PROP"]),
		(DeadlockUnitClass.Pickup,
			["CITADEL_UNIT_TARGET_PICKUP_ENEMY", "CITADEL_UNIT_TARGET_GOLD_ORBS_ENEMY"],
			["CITADEL_UNIT_TARGET_PICKUP_FRIENDLY", "CITADEL_UNIT_TARGET_GOLD_ORBS_FRIENDLY"],
			["CITADEL_UNIT_TARGET_PICKUP", "CITADEL_UNIT_TARGET_GOLD_ORBS"]),
	];

	/// <summary>
	/// Whether the entry that names <paramref name="types"/> lets <paramref name="caster"/> cast on
	/// <paramref name="body"/>. A caster with no side of its own (the hideout before a round installs teams) reads
	/// the mask as its class names, side and all, so a practice session still casts.
	/// </summary>
	internal static bool Matches( GameObject caster, GameObject body, string types )
	{
		var kind = ClassOf( body );
		if ( kind == DeadlockUnitClass.None ) return false;

		// The mask is a | joined list, and the names nest (ALL against ALL_ENEMY, HERO against HERO_ENEMY), so the
		// tokens are compared whole rather than as substrings.
		var named = new HashSet<string>( StringComparer.Ordinal );
		foreach ( var token in (types ?? "").Split( '|' ) )
			if ( token.Trim() is { Length: > 0 } whole ) named.Add( whole );

		if ( named.Count == 0 ) return DeadlockLaneRoutes.Hostile( caster, body );

		bool Named( string token ) => named.Contains( token );
		bool Any( string[] tokens )
		{
			foreach ( var token in tokens )
				if ( Named( token ) ) return true;
			return false;
		}

		if ( Named( "CITADEL_UNIT_TARGET_ALL" ) ) return true;
		if ( Named( "CITADEL_UNIT_TARGET_NONE" ) ) return false;

		var mine = DeadlockLaneRoutes.TeamFor( caster );
		var theirs = DeadlockLaneRoutes.TeamFor( body );
		var enemy = mine is 2 or 3 && (theirs is not (2 or 3) || theirs != mine);
		var ally = mine is 2 or 3 && theirs is (2 or 3) && theirs == mine;

		// ALL_ENEMY and ALL_FRIENDLY name every pawn. A prop or a pickup is not a pawn: those casts name their
		// class when they mean it.
		if ( enemy && kind is not (DeadlockUnitClass.Prop or DeadlockUnitClass.Pickup) &&
			Named( "CITADEL_UNIT_TARGET_ALL_ENEMY" ) ) return true;
		if ( ally && kind is not (DeadlockUnitClass.Prop or DeadlockUnitClass.Pickup) &&
			Named( "CITADEL_UNIT_TARGET_ALL_FRIENDLY" ) ) return true;

		foreach ( var (tokensKind, enemyTokens, friendlyTokens, eitherTokens) in Tokens )
		{
			if ( tokensKind != kind ) continue;
			if ( Any( eitherTokens ) ) return true;
			if ( enemy && Any( enemyTokens ) ) return true;
			if ( ally && Any( friendlyTokens ) ) return true;
			// A body on neither side of the caster's: the mask is taken at face value rather than refusing every
			// cast in a session where nobody stands on a team.
			if ( !enemy && !ally ) return Any( enemyTokens ) || Any( friendlyTokens );
			return false;
		}
		return false;
	}
}
