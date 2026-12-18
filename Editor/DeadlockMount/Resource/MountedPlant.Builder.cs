using Deadlock;
using Sandbox.Npcs.Layers;
using System;

namespace Sandbox.Mounting.Deadlock;

internal static class MountedPlant
{
	// Explicit models for Midtown's ordinary camp slots. No discovery by filename or NPC class.
	internal static IEnumerable<(string Slug, string Title, string ModelPath)> Catalog { get; } =
	[
		("jungle_plant", "Jungle Plant", "models/npc_units/neutral_plant_small_01/neutral_plant_small_01.vmdl"),
		("jungle_plant_large", "Large Jungle Plant", "models/npc_units/neutral_plant_large_01/neutral_plant_large_01.vmdl"),
		("barrel_mimic", "Barrel Mimic", "models/npc_units/neutral_barrel_mimic_01/neutral_barrel_mimic_01.vmdl"),
		("barrel_mimic_02", "Barrel Mimic 2", "models/npc_units/neutral_barrel_mimic_02/neutral_barrel_mimic_02.vmdl"),
		("drain_creature", "Drain Creature", "models/npc/neutral_drain_creature/neutral_drain_creature.vmdl"),
		("drain_creature_large", "Large Drain Creature", "models/npc/neutral_drain_creature/neutral_drain_creature_large.vmdl"),
		("lantern", "Lantern", "models/npc_units/neutral_ct_lanterns/neutral_ct_lantern.vmdl"),
		("lantern_elite", "Elite Lantern", "models/npc_units/neutral_ct_lanterns/neutral_ct_lantern_elite.vmdl"),
		("bookmoth", "Book Moth", "models/npc_units/neutral_library_bookmoth/neutral_library_bookmoth.vmdl"),
		("library_watcher", "Library Watcher", "models/npc_units/neutral_library_watcher_01/neutral_library_watcher_01.vmdl"),
		("mushroom", "Mushroom", "models/npc_units/neutral_mushroom_small_01/neutral_mushroom_small_01.vmdl"),
		("mushroom_large", "Large Mushroom", "models/npc_units/neutral_mushroom_large_01/neutral_mushroom_large_01.vmdl"),
		("specimen", "Specimen", "models/npc_units/neutral_specimens/neutral_specimen_01.vmdl"),
		("puppeteer", "Theatre Puppeteer", "models/npc_units/neutral_theatre_puppeteer_01/neutral_theatre_puppeteer_01.vmdl"),
		("puppeteer_02", "Theatre Puppeteer 2", "models/npc_units/neutral_theatre_puppeteer_02/neutral_theatre_puppeteer_02.vmdl"),
		("puppeteer_03", "Theatre Puppeteer 3", "models/npc_units/neutral_theatre_puppeteer_03/neutral_theatre_puppeteer_03.vmdl"),
		("underhand", "Underhand", "models/npc_units/neutral_underhand_01/neutral_underhand_01.vmdl"),
	];

	private static readonly Dictionary<string, string> Slugs = Catalog.ToDictionary( x => x.ModelPath, x => x.Slug, StringComparer.OrdinalIgnoreCase );

	internal static string FindSlug( string modelPath ) =>
		string.IsNullOrEmpty( modelPath ) ? null : Slugs.GetValueOrDefault( CompiledWorld.NormalizePath( modelPath ) );

	internal static DeadlockNeutralProfile ReadProfile( DeadlockMount host, string key, float tether = -1 )
	{
		var p = new DeadlockNeutralProfile { Key = key };
		if ( host.GetVData( key ) is not { } unit ) return p;
		var melee = host.GetVData( unit.GetString( "m_sNeutralMelee" ) );
		var primary = unit.GetObject( "m_mapWeaponInfos" )?.GetObject( "primary" );
		p.Skin = unit.GetString( "m_sDefaultMaterialGroupName" );
		p.Health = unit.GetFloat( "m_nMaxHealth", p.Health );
		p.Reward = unit.GetFloat( "m_flGoldReward" );
		p.RewardGrowth = unit.GetFloat( "m_flGoldRewardBonusPercentPerMinute" );
		p.Sight = unit.GetFloat( "m_flSightRangeNPCs", p.Sight );
		p.Speed = unit.GetFloat( "m_flRunSpeed", p.Speed );
		p.TurnRate = unit.GetFloat( "m_flTurnRate", p.TurnRate );
		p.Acceleration = unit.GetFloat( "m_flAcceleration", p.Acceleration );
		p.ReturnSpeed = unit.GetFloat( "m_flReturnToSpawnSpeed", p.ReturnSpeed );
		p.Tether = tether > 0 ? tether : unit.GetFloat( "m_flSpawnTetherRadius", p.Tether );
		p.HoldTime = unit.GetFloat( "m_flNonMoveAttackDuration", p.HoldTime );
		p.StrafeTime = unit.GetFloat( "m_flStrafeSideDuration", p.StrafeTime );
		p.StrafeSpeed = unit.GetFloat( "m_flStrafeSpeed" );
		p.Preferred = unit.GetFloat( "m_flAttackRangeTarget", p.Preferred );
		p.NoMelee = unit.GetBool( "m_bNoMelee" );
		p.OnlyMelee = unit.GetBool( "m_bOnlyMelee" );
		p.Sleep = unit.GetBool( "m_bUseSleepPoseWhenNoTarget" );
		p.Limit = unit.GetInt32( "m_iMaxSquadAttackers" );
		p.Reach = Math.Min( unit.GetFloat( "m_flMeleeAttemptRange", p.Reach ),
			(melee?.GetFloat( "m_flForwardOffset", 50 ) ?? 50) + (melee?.GetFloat( "m_flMeleeRadius", 100 ) ?? 100) );
		p.MeleeDamage = melee?.GetFloat( "m_flDamage", p.MeleeDamage ) ?? p.MeleeDamage;
		p.Windup = melee?.GetFloat( "m_flCastDelayTime", p.Windup ) ?? p.Windup;
		p.Recovery = melee?.GetFloat( "m_flCooldownTime", p.Recovery ) ?? p.Recovery;
		p.Range = primary?.GetFloat( "m_flRange", p.Range ) ?? p.Range;
		p.Damage = primary?.GetFloat( "m_flBulletDamage", p.Damage ) ?? p.Damage;
		p.Cycle = primary?.GetFloat( "m_flCycleTime", p.Cycle ) ?? p.Cycle;
		p.TravelSpeed = primary?.GetFloat( "m_flBulletSpeed", p.TravelSpeed ) ?? p.TravelSpeed;
		p.Ability = unit.GetStringArray( "m_vNeutralAbilities" ).FirstOrDefault();
		if ( host.GetVData( p.Ability ) is not { } ability ) return p;
		var self = ability.GetObject( "m_SelfCastModifier" );
		var ground = ability.GetObject( "m_GroundPointModifier" );
		p.Chance = unit.GetFloat( "m_flAbilityChance01" );
		p.Delay = ability.GetFloat( "m_flCastDelayTime" );
		p.Channel = ability.GetFloat( "m_flChannelTime" );
		p.PostCast = ability.GetFloat( "m_flPostCastTime" );
		p.Cooldown = ability.GetFloat( "m_flCooldownTime", 20 );
		p.Interval = ability.GetFloat( "m_flFireRate", .2f );
		p.VolleySize = Math.Clamp( ability.GetInt32( "m_nBulletCount", 1 ), 1, 24 );
		p.HangTime = ability.GetFloat( "m_flHangTime" );
		p.CastSpeed = ability.GetFloat( "m_flBulletSpeed" );
		p.Scatter = ability.GetFloat( "m_flTargetPosRNG", ability.GetFloat( "m_flMaxRadius" ) );
		p.Dps = ability.GetFloat( "m_flBeamDPS", self?.GetFloat( "m_flDPS" ) ?? 0 );
		p.Power = ability.GetFloat( "m_flDamage", ability.GetFloat( "m_flExplodeDamage",
			self?.GetFloat( "m_flDamage" ) ?? ground?.GetFloat( "m_flExplodeDamage" ) ?? 0 ) );
		p.Radius = ability.GetFloat( "m_flExplodeRadius", ability.GetFloat( "m_flImpactEffectRadius",
			self?.GetFloat( "m_flRadius", p.Reach ) ?? 0 ) );
		return p;
	}

	internal static void Build( DeadlockMount host, string title, string modelPath )
	{
		if ( FindSlug( modelPath ) is not { } slug || Model.Load( global::Deadlock.DeadlockMounts.Path( modelPath ) ) is not { IsValid: true, IsError: false } model )
			throw new InvalidOperationException( $"Cannot create {title} from {modelPath}." );

		var root = new GameObject( false, title );
		root.Tags.Add( "npc" );
		var body = new GameObject( true, "Body" );
		body.SetParent( root, false );
		var renderer = body.Components.Create<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = false;
		var animator = body.Components.Create<DeadlockAnimator>();
		animator.Renderer = renderer;
		animator.PlayInEditor = false;

		var height = Math.Clamp( model.Bounds.Size.z, 24f, 220f );
		var radius = Math.Clamp( height * 0.24f, 6f, 48f );
		var hull = root.Components.Create<CapsuleCollider>();
		hull.Radius = radius;
		hull.Start = Vector3.Up * radius;
		hull.End = Vector3.Up * (height - radius);
		var rigidbody = root.Components.Create<Rigidbody>();
		rigidbody.MotionEnabled = false;
		rigidbody.Gravity = false;
		root.Components.Create<AnimationLayer>().EnableFootstepSounds = false;
		var senses = root.Components.Create<SensesLayer>();
		senses.HearingRange = 0;
		senses.FieldOfView = 360;
		var npc = root.Components.Create<MountedPlantNpc>();
		npc.DisplayName = title;
		npc.Renderer = renderer;
		npc.Animator = animator;
		npc.EyeHeight = height * 0.75f;
		npc.Configure( ReadProfile( host, host.FindNeutral( modelPath ) ), null, null );
		root.Enabled = true;
	}
}
