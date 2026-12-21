using Deadlock;
using System;

namespace Sandbox.Mounting.Deadlock;

/// <summary>
/// One map objective the spawn menu can place: the unit entry the game fields it with, the team it stands for,
/// and the entity class the game keys that objective's own attacks by. Model and scale come from the unit entry
/// unless the entry names its own - the map-placed buildings have no unit model at all.
/// </summary>
internal sealed record MountedStructure(
	string Slug, string Title, string UnitKey, int Team, string Classname, string Description,
	string ModelPath = null, float Health = 0 );

/// <summary>
/// The game's objectives - the guardians, walkers, patrons, shrines and the rest of the map's structures - as
/// spawn menu prefabs. The body, hull and objective behaviour are the mount's own components, composed the way
/// the map loader composes them for a map's own entities.
/// </summary>
internal static class MountedStructures
{
	private const string Guardian = "models/npc/boss_tier_01_brazier_guardian/boss_tier_01_brazier_guardian.vmdl";

	// Every destroyable_building a map places carries its own building_health: 8,000 on the shrines and
	// generators (final = 0), 40,000 on the final building (final = 1). The unit entry's
	// m_iMaxHealthGenerator, m_iMaxHealthGeneratorSecond and m_iMaxHealthFinal are role defaults that no
	// shipped map uses; the maps' own numbers are what the game fields these structures with.
	private const float BuildingHealth = 8000;
	private const float FinalBuildingHealth = 40000;

	// Amber stands for team two, Sapphire for team three, exactly as the maps' teamnumber does.
	private static readonly (string Slug, string Name)[] Sides = [("amber", "Amber"), ("sapphire", "Sapphire")];

	internal static IEnumerable<MountedStructure> Catalog { get; } = BuildCatalog();

	private static MountedStructure[] BuildCatalog()
	{
		var list = new List<MountedStructure>();

		foreach ( var (slug, side) in Sides )
		{
			bool sapphire = slug == "sapphire";
			int team = sapphire ? 3 : 2;
			string Alt = sapphire ? "alt_" : "";
			// A sandbox pawn counts as team two (DeadlockLaneRoutes.TeamFor), so only the Sapphire objectives
			// have anyone to shoot at until a hero carries a team of its own.
			var note = sapphire ? " A sandbox player counts as Amber, so it fires on you."
				: " A sandbox player counts as Amber too, so it leaves you alone.";

			list.Add( new( $"guardian_{slug}", $"Guardian ({side})", Alt + "npc_boss_tier1", team, "info_super_trooper_spawn",
				$"{side}'s lane guardian: 5,500 HP, fires on heroes and troopers in the lane, and rebuilds a minute after it is destroyed." + note ) );
			list.Add( new( $"walker_{slug}", $"Walker ({side})", Alt + "npc_boss_tier2", team, "npc_boss_tier2",
				$"{side}'s walker: 6,000 HP, lasers and stomps anyone in its lane, and shrugs off backdoor hits while no enemy troopers are near." + note ) );
			list.Add( new( $"patron_{slug}", $"Patron ({side})", Alt + "npc_boss_tier3", team, "npc_boss_tier3",
				$"{side}'s patron: 12,000 HP, then a 12,000 HP second phase with its own laser." + note ) );
			list.Add( new( $"base_guardian_{slug}", $"Base Guardian ({side})", $"npc_barrack_boss_{slug}", team, "npc_barrack_boss",
				$"{side}'s base guardian: 4,000 HP, holds the base and shoots whatever comes at it." + note ) );
			list.Add( new( $"shrine_{slug}", $"Shrine ({side})", "destroyable_building", team, "destroyable_building",
				$"{side}'s shrine: {BuildingHealth:N0} HP, the health the map's own shrine entities carry. Takes damage the way the map's own does." )
			{ Health = BuildingHealth } );
			list.Add( new( $"patron_core_{slug}", $"Patron Core ({side})", "destroyable_building", team, "destroyable_building",
				$"{side}'s final building: {FinalBuildingHealth:N0} HP, the base core the training maps place behind the generators." )
			{ ModelPath = "models/props_gameplay/base_core.vmdl", Health = FinalBuildingHealth } );
			list.Add( new( $"generator_{slug}", $"Generator ({side})", "destroyable_building", team, "destroyable_building",
				$"{side}'s base generator: {BuildingHealth:N0} HP, the model the training maps field their generators with." )
			{ ModelPath = "models/props_street/generator.vmdl", Health = BuildingHealth } );
		}

		// The map's own sentry entities carry a thousand hit points; its unit entry carries none.
		list.Add( new( "sentry", "Sentry Turret", "npc_base_defense_sentry", 2, "npc_base_defense_sentry",
			"A base defense sentry: 1,000 HP gargoyle. The game gives it no attack numbers, so it only takes hits." )
			{ Health = 1000 } );
		list.Add( new( "midboss", "Mid-Boss", "npc_super_neutral", 0, "npc_super_neutral",
			"The pit boss: 12,500 HP. It takes damage and dies, but its beam and respawn cycle run off a match round, so in a sandbox it does not fight back." ) );

		return [.. list];
	}

	/// <summary>
	/// Builds the objective as the map loader builds a map's own: model at the unit's scale and team material
	/// group, its animation graph, a static hull, and the practice target that takes the damage and answers it.
	/// </summary>
	internal static void Build( DeadlockMount host, MountedStructure entry )
	{
		var unit = entry.UnitKey is { Length: > 0 } ? host.GetVData( entry.UnitKey ) : null;
		// destroyable_building names its two bodies rather than carrying one model: the shrines, the
		// patron core and the generators are all that class with their own model in the map.
		var modelPath = entry.ModelPath ?? (entry.UnitKey == "destroyable_building"
			? unit?.GetString( entry.Team == 3 ? "m_sSapphModelName" : "m_sAmberModelName" )
			: unit?.GetString( "m_sModelName" ));

		if ( string.IsNullOrEmpty( modelPath ) ||
			Model.Load( global::Deadlock.DeadlockMounts.Path( modelPath ) ) is not { IsValid: true, IsError: false } model )
			throw new InvalidOperationException( $"Cannot create {entry.Title} from {modelPath ?? entry.UnitKey}." );

		var root = new GameObject( false, entry.Title );
		root.Tags.Add( "npc" );
		root.LocalScale = Vector3.One * Math.Clamp( unit?.GetFloat( "m_flModelScale", 1 ) ?? 1, 0.1f, 4f );

		var skinned = model.BoneCount > 0;
		ModelRenderer body = skinned ? root.Components.Create<SkinnedModelRenderer>() : root.Components.Create<ModelRenderer>();
		body.Model = model;
		if ( skinned ) ((SkinnedModelRenderer)body).UseAnimGraph = false;
		if ( unit?.GetString( entry.Team == 3 ? "m_sTeam2MaterialGroupName" : "m_sTeam1MaterialGroupName" ) is { Length: > 0 } group )
			body.MaterialGroup = group;

		if ( DeadlockNprOutline.HasOutline( model ) )
			root.Components.Create<DeadlockNprOutline>();
		if ( DeadlockBloomLayer.HasBloom( model ) )
			root.Components.Create<DeadlockBloomLayer>();

		DeadlockAnimator animator = null;
		if ( skinned && !model.TryGetData<DeadlockLegacySequences>( out _ ) )
		{
			animator = root.Components.Create<DeadlockAnimator>();
			animator.Renderer = (SkinnedModelRenderer)body;
		}

		var hull = root.Components.Create<BoxCollider>();
		hull.Static = true;
		hull.Center = model.Bounds.Center;
		hull.Scale = model.Bounds.Size;

		// The objective's attack numbers hang off the entity class, so the prefab has to carry the class the
		// game gives this structure on a map.
		var entity = root.Components.Create<DeadlockEntity>();
		entity.Classname = entry.Classname;
		entity.KeyValues["teamnumber"] = entry.Team.ToString();

		var target = root.Components.Create<DeadlockPracticeTarget>();
		target.Body = body;
		target.Hull = hull;
		target.DefendingTeam = entry.Team;
		target.Capacity = Health( unit, entry );
		target.DefendsArea = Attacks( entry.Classname );
		target.Sight = Stat( unit, "m_flSightRangeNPCs", 400 );
		target.TrooperDps = Stat( unit, "m_flTrooperDPS", 10 );

		if ( animator is not null )
		{
			if ( entry.Classname == "npc_boss_tier2" ) animator.Walker = target;
			if ( entry.Classname == "npc_boss_tier3" ) animator.Patron = target;
		}

		ReadResists( unit, target, entry );
		ReadProtection( unit, target, entry );
		DeadlockObjectiveBody.Read( target, unit, entry.Team, entry.UnitKey == "destroyable_building" );

		// The objective's own attacks run from the encounters tick, which walks the practice targets under it.
		// Without it a spawned structure is a target that never fires back.
		if ( target.DefendsArea )
			root.Components.Create<DeadlockEncounters>();

		root.Enabled = true;
	}

	// The objectives that answer fire are the ones the game keys attacks by class; the rest are targets only.
	private static bool Attacks( string classname ) => classname is
		"info_super_trooper_spawn" or "npc_boss_tier2" or "npc_boss_tier3" or "npc_barrack_boss";

	private static float Health( KVObject unit, MountedStructure entry )
	{
		// A destroyable_building's health is the map's building_health, not the unit entry: every one of
		// the catalog's entries for it carries the value its map entities carry.
		if ( entry.Health > 0 ) return entry.Health;
		return entry.UnitKey == "npc_super_neutral"
			? Stat( unit, "m_iStartingHealth", 12500 )
			: Stat( unit, "m_nMaxHealth", 200 );
	}

	private static void ReadResists( KVObject unit, DeadlockPracticeTarget target, MountedStructure entry )
	{
		if ( entry.Team is not (2 or 3) || unit is null ) return;

		if ( unit.GetObject( "m_BackdoorBulletResistModifier" ) is { } bullets &&
			bullets.GetString( "_class" ) == "modifier_citadel_objective_bullet_resist" &&
			bullets.GetFloat( "m_BulletResist" ) is > 0 and <= 100 &&
			bullets.GetFloat( "m_BulletResistReductionPerHero" ) is >= 0 and <= 100 )
		{
			target.BulletResist = bullets.GetFloat( "m_BulletResist" );
			target.BulletResistPerHero = bullets.GetFloat( "m_BulletResistReductionPerHero" );
		}

		if ( unit.GetObject( "m_NearbyEnemyResist" ) is { } nearby &&
			nearby.GetString( "_class" ) == "modifier_nearby_enemy_resist" &&
			nearby.GetFloat( "m_flNearbyEnemyResistRange" ) is > 0 and <= 5000 &&
			(nearby.GetArray( "m_flResistValues" ) ?? []).Select( KVValue.ToFloat ).ToArray() is { Length: > 1 } ladder &&
			Array.TrueForAll( ladder, x => float.IsFinite( x ) && x is >= 0 and <= 100 ) )
		{
			target.NearbyEnemyResist = ladder;
			target.NearbyEnemyRange = nearby.GetFloat( "m_flNearbyEnemyResistRange" );
		}

		// Ranged armour is the walker's guard against snipers; the patron's twin block is not modelled,
		// since its pit shield already gates every hit.
		if ( entry.Classname != "npc_boss_tier3" && unit.GetObject( "m_RangedArmorModifier" ) is { } ranged &&
			ranged.GetString( "_class" ) == "modifier_citadel_ranged_armor_bonus" &&
			ranged.GetFloat( "m_flBulletResistancePctMax" ) is > 0 and <= 100 &&
			ranged.GetFloat( "m_flRangeMin" ) is >= 0 and <= 5000 &&
			ranged.GetFloat( "m_flRangeMax" ) is > 0 and <= 5000 &&
			ranged.GetFloat( "m_flRangeMax" ) > ranged.GetFloat( "m_flRangeMin" ) )
		{
			target.RangedBulletResist = ranged.GetFloat( "m_flBulletResistancePctMax" );
			target.RangedResistMin = ranged.GetFloat( "m_flRangeMin" );
			target.RangedResistMax = ranged.GetFloat( "m_flRangeMax" );
		}

		if ( unit.GetObject( "m_ObjectiveRegen" ) is { } regen &&
			regen.GetFloat( "m_flOutOfCombatHealthRegen" ) is > 0 and <= 10000 &&
			regen.GetFloat( "m_flOutOfCombatRegenDelay" ) is > 0 and <= 600 )
		{
			target.RestRegen = regen.GetFloat( "m_flOutOfCombatHealthRegen" );
			target.RestDelay = regen.GetFloat( "m_flOutOfCombatRegenDelay" );
		}

		target.PhaseTwoHealth = Stat( unit, "m_nPhase2Health" );
		target.PhaseTwoSight = Stat( unit, "m_flPhase2SightRange" );
		target.PhaseTwoEffect = unit.GetString( entry.Slug == "patron_sapphire" ? "m_SapphPhase2AmbientParticle" : "m_AmberPhase2AmbientParticle" );
	}

	// Backdoor protection without the map's own detector volume: the range the unit data gives stands in for it,
	// so a structure is shielded while no enemy trooper is near, as it is in the game.
	private static void ReadProtection( KVObject unit, DeadlockPracticeTarget target, MountedStructure entry )
	{
		if ( entry.Team is not (2 or 3) || unit is null ) return;
		var protection = unit.GetObject( "m_BackdoorProtection" ) ?? unit.GetObject( "m_BackdoorProtectionModifier" );
		if ( protection?.GetString( "_class" ) != "modifier_citadel_backdoor_protection" ) return;

		float Bounded( string field, float limit )
		{
			var value = protection.GetFloat( field );
			return float.IsFinite( value ) && value >= 0 && value <= limit ? value : 0;
		}

		target.ProtectionRange = Stat( unit, "m_flBackDoorProtectionRange" );
		target.Mitigation = Bounded( "m_flBackdoorProtectionDamageMitigationFromPlayers", 100 );
		target.ProtectedRegen = Bounded( "m_flHealthPerSecondRegen", target.Capacity );
		target.ProtectionDelay = Bounded( "m_flActivationTime", 120 );
		target.AuraPath = protection.GetString( "m_ShieldActiveParticle" );
		target.AuraConfig = protection.GetString( "m_strActiveEffectConfigName" );
		target.ImpactPath = protection.GetString( "m_ShieldImpactParticle" );
	}

	private static float Stat( KVObject unit, string field, float fallback = 0 )
	{
		var value = unit?.GetFloat( field, fallback ) ?? fallback;
		return float.IsFinite( value ) && value is >= 0 and <= 1000000 ? value : fallback;
	}
}
