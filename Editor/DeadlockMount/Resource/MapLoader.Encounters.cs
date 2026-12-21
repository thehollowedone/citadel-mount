using Deadlock;
using System;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	private void BuildEncounters( GameObject root, List<(MapEntity Entity, GameObject GameObject)> entities, Dictionary<string, GameObject> byName )
	{
		if ( mapName is not ("dl_midtown" or "dl_hideout") )
			return;
		if ( mapName == "dl_midtown" )
		{
			BuildLaneRoutes( root, entities );
			BuildVents( root, entities );
		}
		var encounters = root.Components.Create<DeadlockEncounters>();
		BindUnitStatus( encounters );
		string[] vaultJoints = null;
		encounters.Training = mapName == "dl_hideout";
		bool HasRelay( string name, string input, string controller ) => entities.Any( x =>
			x.Entity.Classname == "logic_relay" && x.Entity.TargetName == name && !x.Entity.GetBool( "StartDisabled" ) &&
			x.Entity.Connections.Any( wire => wire.Output == "OnTrigger" && wire.Input == input &&
				wire.Target == controller && wire.Delay == 0 && wire.TimesToFire == -1 ) );
		encounters.SupportsLaneTest = encounters.Training && entities.Any( x =>
			x.Entity.Classname == "hero_testing_controller" && x.Entity.TargetName.Length > 0 &&
			HasRelay( "[PR#]laning_start_relay", "StartLaneTest", x.Entity.TargetName ) &&
			HasRelay( "[PR#]laning_stop_relay", "EndLaneTest", x.Entity.TargetName ) );
		// These named switches have no brushes in the shipped lump. Only expose them
		// when the two relays agree on both sides of the enable/disable pair.
		const string start = "[PR#]laning_start_trigger", stop = "[PR#]laning_stop_trigger";
		if ( encounters.SupportsLaneTest &&
			HasRelay( "[PR#]laning_start_relay", "Disable", start ) &&
			HasRelay( "[PR#]laning_start_relay", "Enable", stop ) &&
			HasRelay( "[PR#]laning_stop_relay", "Disable", stop ) &&
			HasRelay( "[PR#]laning_stop_relay", "Enable", start ) )
		{
			encounters.LaneStartTrigger = start;
			encounters.LaneStopTrigger = stop;
		}
		var testMarkers = entities.Where( x => x.Entity.Classname == "info_hero_testing_point" ).ToArray();
		static string CampName( string name ) => name.StartsWith( "[PR#]", StringComparison.Ordinal ) ? name[5..] : name;
		var camps = entities.Where( x => x.Entity.Classname == "info_neutral_trooper_camp" )
			.GroupBy( x => CampName( x.Entity.TargetName.Length > 0 ? x.Entity.TargetName : x.Entity.GetString( "CampName" ) ?? "" ), StringComparer.OrdinalIgnoreCase )
			.Where( g => g.Key.Length > 0 ).ToDictionary( g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase );

		DeadlockCritter.Settings critters = null;
		// A unit entry without a model, or with one the mount cannot load, builds no body and cannot be hit. Named
		// once per key so a camp of the same kind names itself once, not once per spawner.
		var bodilessUnits = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var (entity, go) in entities )
		{
			var type = entity.Classname;
			if ( type == "citadel_capture_point" )
			{
				BuildCapture( entity, go, encounters );
				continue;
			}
			var key = entity.GetString( "subclass_name" );
			if ( string.IsNullOrEmpty( key ) ) key = type;
			switch ( type )
			{
				case "trigger_modifier" when encounters.Training && entity.GetString( "modifier_name" ) == "modifier_hideout_snow_run" &&
					!entity.GetBool( "StartDisabled" ) && string.IsNullOrEmpty( entity.GetString( "filtername" ) ) &&
					go.GetComponent<ModelCollider>( true ) is { IsTrigger: true } snowVolume:
					var snow = Host.GetVData( entity.GetString( "modifier_name" ) );
					if ( snow?.GetString( "m_strParticleEffectConfig" ) == "follow" &&
						snow.GetString( "m_strParticleEffect" ) is { Length: > 0 } effectPath )
					{
						var surface = go.Components.Create<DeadlockSnowSurface>();
						surface.Volume = snowVolume;
						surface.Effect = effectPath;
						surface.Step = FindParticleSound( Host, snow.GetString( "m_FootstepAdditional", "" ) );
					}
					continue;
				case "citadel_item_powerup_spawner" when !encounters.Training && key == type && !entity.GetBool( "StartDisabled" ):
					BuildBridge( go, key );
					continue; // The pickup owns its collider. The station is not a practice target.
				case "citadel_item_powerup_spawner" when encounters.Training && key == "citadel_change_team_spawner" &&
					entity.TargetName == "[PR#]change_team_powerup_spawner" && !entity.GetBool( "StartDisabled" ):
					BuildTeamStation( go, encounters, key );
					break;
				case "citadel_trigger_bonk" when encounters.Training && !entity.GetBool( "StartDisabled" ) &&
					string.IsNullOrEmpty( entity.GetString( "filtername" ) ) && go.GetComponent<ModelCollider>( true ) is { IsTrigger: true } brush:
					var cue = FindParticleSound( Host, Host.GetVData( key )?.GetString( "m_strBonkSound" ) ?? "" );
					if ( cue is not null && entity.GetFloat( "bonk_range" ) is > 0 and <= 128 )
					{
						var bonk = go.Components.Create<DeadlockBonk>();
						bonk.Volume = brush;
						bonk.Range = entity.GetFloat( "bonk_range" );
						bonk.Cue = cue;
					}
					break;
				case "citadel_hideout_button" when encounters.Training && entity.GetInt( "hideout_action" ) == 9:
					var reset = go.Components.Create<DeadlockHideoutButton>();
					reset.Distance = entity.GetFloat( "interact_distance", 120 );
					reset.Practice = encounters;
					reset.ToggleFastCooldowns = entity.GetString( "interact_loc_string" ) == "#Citadel_Hideout_ToggleFastCooldowns";
					continue;
				case "citadel_hideout_button" when encounters.Training &&
					entity.GetString( "interact_loc_string" ) == "#Citadel_Event_Xmas2026_OpenPresent":
					break;
				case "info_ability_test_bot" when encounters.Training:
					// The two markers share horizontal coordinates with their bot anchors, but differ
					// in height and can appear in either order in the entity lump.
					var marker = testMarkers.Where( x =>
						(x.GameObject.WorldPosition - go.WorldPosition).WithZ( 0 ).LengthSquared < 1 &&
						MathF.Abs( x.GameObject.WorldPosition.z - go.WorldPosition.z ) <= 64 )
						.OrderBy( x => x.GameObject.WorldPosition.DistanceSquared( go.WorldPosition ) )
						.FirstOrDefault();
					var rival = marker.Entity?.GetInt( "PointType" ) == 1;
					// The anchors encode team roles only. Use the Hideout practice pair
					// for these roles, without changing the spawn menu's NPC prefabs.
					var practiceKey = rival ? "hero_atlas" : "hero_inferno";
					var practiceHero = marker.Entity == null ? null : Host.GetVData( practiceKey );
					encounters.Spots.Add( new DeadlockEncounters.Spot
					{
						Anchor = go, Camp = "practice", Slug = rival ? "bellkeeper_rival" : "stormweaver",
						PracticeFacing = marker.GameObject?.WorldRotation ?? go.WorldRotation,
						HeroTitle = Host.HeroTitle( practiceKey ),
						HeroModel = practiceHero?.GetString( "m_strModelName" ),
						HeroHealth = practiceHero?.GetObject( "m_mapStartingStats" )?.GetFloat( "EMaxHealth" ) ?? 0,
					} );
					continue;
				case "info_neutral_trooper_spawn":
					key = entity.GetString( "NeutralSubclass" );
					// These anchors name groups without corresponding camp entities.
					if ( key == "npc_neutral_bug" )
					{
						critters ??= ReadCritters( key );
						if ( critters.Model is { IsError: false } )
						{
							go.NetworkMode = NetworkMode.Object;
							go.Network.Flags |= NetworkFlags.NoTransformSync;
							var critter = go.Components.Create<DeadlockCritter>();
							critter.Data = critters;
							critter.Encounters = encounters;
						}
						continue;
					}
					var camp = CampName( entity.GetString( "CampName" ) ?? "" );
					if ( !camps.TryGetValue( camp, out var group ) ) continue;
					if ( key is "neutral_sinners_sacrifice" or "npc_super_neutral" ) break;
					var unit = Host.GetVData( key );
					var campData = Host.GetVData( group.Entity.GetString( "subclass_name" ) );
					// The prefab carries its tier's model and scale; a key without its own prefab falls
					// back to the entry listing the same model at the same scale.
					if ( unit?.GetString( "m_sModelName" ) is { Length: > 0 } modelPath &&
						Host.FindNeutralSlug( key, modelPath, unit.GetFloat( "m_flModelScale", 1 ) ) is { } slug )
						encounters.Spots.Add( new DeadlockEncounters.Spot
						{
							Center = group.GameObject,
							Profile = MountedPlant.ReadProfile( Host, key, group.Entity.GetFloat( "TetherRadiusOverride", -1 ) ),
							InitialDelay = group.Entity.GetFloat( "InitialSpawnDelayInSeconds", campData?.GetFloat( "m_iInitialSpawnDelayInSeconds" ) ?? 0 ),
							Respawn = group.Entity.GetFloat( "SpawnIntervalInSeconds", campData?.GetFloat( "m_iSpawnIntervalInSeconds", 45 ) ?? 45 ),
							Anchor = go, Camp = camp, Slug = slug,
						} );
					continue;
				case "info_super_trooper_spawn" when !entity.GetBool( "ReinforcementsOnly" ) && entity.GetString( "BossName" ) is { Length: > 0 }:
					key = entity.GetInt( "teamnumber" ) == 3 ? "alt_npc_boss_tier1" : "npc_boss_tier1";
					break;
				case "npc_boss_tier2":
				case "npc_boss_tier3":
				case "npc_base_defense_sentry":
				case "npc_barrack_boss":
				case "npc_neutral_sinners_sacrifice_hideout":
				case "destroyable_building":
					break;
				default: continue;
			}

			bool machine = key is "neutral_sinners_sacrifice" or "npc_neutral_sinners_sacrifice_hideout";
			var body = go.GetComponent<ModelRenderer>();
			if ( !body.IsValid() )
			{
				var data = Host.GetVData( key );
				if ( data?.GetString( "m_sModelName" ) is not { Length: > 0 } path )
				{
					if ( bodilessUnits.Add( key ) )
						Log.Warning( $"{mapName}: unit '{key}' has no m_sModelName, so its body is never built and cannot be hit." );
					continue;
				}
				var model = machine ? Host.LoadLegacyAnimatedModel( path, TextureLevel ) : null;
				if ( model is not { IsError: false } ) model = LoadModel( path );
				if ( model is not { IsError: false } )
				{
					if ( bodilessUnits.Add( key ) )
						Log.Warning( $"{mapName}: unit '{key}' names model '{path}', which the mount cannot load, so its body is never built and cannot be hit." );
					continue;
				}
				go.WorldScale *= Math.Clamp( data.GetFloat( "m_flModelScale", 1 ), 0.1f, 4f );
				body = model.BoneCount > 0 ? go.Components.Create<SkinnedModelRenderer>() : go.Components.Create<ModelRenderer>();
				body.Model = model;
				var group = data.GetString( entity.GetInt( "teamnumber" ) == 3 ? "m_sTeam2MaterialGroupName" : "m_sTeam1MaterialGroupName" );
				if ( !string.IsNullOrEmpty( group ) ) body.MaterialGroup = group;
				AddPassComponents( go, model );
			}
			if ( body is SkinnedModelRenderer skinned )
			{
				skinned.UseAnimGraph = false;
				if ( !machine && !skinned.Model.TryGetData<DeadlockLegacySequences>( out _ ) )
				{
					var animator = go.Components.Create<DeadlockAnimator>();
					animator.Renderer = skinned;
					animator.PlayInEditor = type is "npc_boss_tier2" or "npc_boss_tier3";
				}
			}
			var hull = go.GetComponent<Collider>();
			if ( !hull.IsValid() )
			{
				var box = go.Components.Create<BoxCollider>();
				box.Static = true;
				box.Center = body.Model.Bounds.Center;
				box.Scale = body.Model.Bounds.Size;
				hull = box;
			}
			go.NetworkMode = NetworkMode.Object;
			go.Network.Flags |= NetworkFlags.NoTransformSync;
			var target = go.Components.Create<DeadlockPracticeTarget>();
			if ( type == "npc_boss_tier2" && go.GetComponent<DeadlockAnimator>() is { } walker )
				walker.Walker = target;
			if ( type == "npc_boss_tier3" && go.GetComponent<DeadlockAnimator>() is { } patron )
				patron.Patron = target;
			if ( type == "npc_boss_tier3" || key == "npc_super_neutral" )
			{
				var mid = key == "npc_super_neutral";
				var shields = entities.Where( x => x.Entity.Classname == (mid ? "trigger_midboss_shield" : "trigger_tier3phase2_shield") &&
					(mid || x.Entity.GetInt( "teamnumber" ) == entity.GetInt( "teamnumber" )) &&
					!x.Entity.GetBool( "StartDisabled" ) ).Take( 2 ).ToArray();
				if ( shields.Length == 1 && shields[0].GameObject.GetComponent<ModelCollider>( true ) is { IsTrigger: true } shield )
					target.Shield = shield;
			}
			target.Body = body;
			target.Hull = hull;
			if ( type == "destroyable_building" && entity.GetInt( "teamnumber" ) is 2 or 3 &&
				entity.GetString( "TrooperApproach" ) is { Length: > 0 } approach &&
				root.GetComponent<DeadlockLaneRoutes>() is { } routes )
			{
				var paths = entities.Where( x => x.Entity.Classname == "trooper_approach_horizon" &&
					x.Entity.TargetName == approach && x.GameObject.Parent == root ).Take( 2 ).ToArray();
				if ( paths.Length == 1 && ReadLaneTrack( paths[0].Entity.GetString( "pathNodes" ),
					paths[0].GameObject.LocalTransform,
					$"shrine '{entity.TargetName}' trooper approach '{paths[0].Entity.TargetName}'" ) is { } horizon )
					routes.Approaches.Add( new DeadlockLaneRoutes.Approach
					{
						Target = target, Team = entity.GetInt( "teamnumber" ), Points = horizon.Points
					} );
			}
			target.DefendsArea = type is "npc_boss_tier2" or "npc_boss_tier3" or "npc_barrack_boss"
				or "info_super_trooper_spawn" or "npc_base_defense_sentry";
			if ( machine )
			{
				var data = Host.GetVData( key );
				if ( data is null ) continue;
				target.Vault = true;
				target.Capacity = data.GetFloat( "m_nMaxHealth", 500 );
				target.ResetDelay = encounters.Training ? data.GetFloat( "m_flRespawnTime", 10 )
					: Host.GetVData( "neutral_camp_vaults" )?.GetFloat( "m_iSpawnIntervalInSeconds", 300 ) ?? 300;
				var vault = go.Components.Create<DeadlockSacrifice>();
				target.Sacrifice = vault;
				vault.Reward = (int)data.GetFloat( "m_flGoldReward", 155 );
				vault.Cost = data.GetFloat( "m_flRetaliateDamage", 10 );
				vault.CostPercent = data.GetFloat( "m_flRetaliateDamageMaxHealthPercent", 0 );
				vault.Duration = data.GetFloat( "m_flVaultMiniGameTime", 3 );
				vault.Window = data.GetFloat( "m_flVaultMiniGameHitWindow", 0.5f );
				vault.DestroyDelay = data.GetFloat( "m_flVaultSuccessDestroyTime", 1.3f );
				vault.FastChance = data.GetFloat( "m_flMiniGameFastChance", 0.4f );
				vault.FastSpeed = data.GetFloat( "m_flMiniGameFastSpeed", 1.65f );
				vault.HitEffect = data.GetString( "m_retaliateParticle", "" );
				vault.SuccessEffect = data.GetString( "m_VaultSuccessParticle", "" );
				if ( vaultJoints is null )
				{
					vaultJoints = [];
					const string path = "particles/models/props_gameplay/sinners_sacrifice_vault/sinners_sacrifice/soul_position_fx_curve_model.vsnap_c";
					if ( Host.FileExists( path ) )
					{
						var snapshot = new ResourceFile( Host.ReadFile( path ) ).ReadKeyValues( "DATA" );
						if ( snapshot is not null && snapshot.GetInt32( "num_particles" ) is > 0 and <= 64 )
						{
							var joints = snapshot.GetStringArray( "string_list" ).Where( x => x?.StartsWith( "soul_orb_", StringComparison.Ordinal ) == true ).Distinct().ToArray();
							if ( joints.Length == snapshot.GetInt32( "num_particles" ) ) vaultJoints = joints;
						}
					}
				}
				vault.SoulJoints = vaultJoints;
				vault.LightRate = data.GetFloat( "m_flVaultSuccessLightsScroll" );
				vault.RewardGrowth = data.GetFloat( "m_flGoldRewardBonusPercentPerMinute" );
				vault.FastGroup = data.GetString( "m_strFastMaterialGroup", "fast" );
				foreach ( var field in new[] { "m_VaultHit01", "m_VaultHit02", "m_VaultHit03", "m_VaultHit04",
					"m_VaultHit05", "m_VaultHit06", "m_VaultHit07", "m_VaultLightHitWindow", "m_VaultHitSuccessSoundLight",
					"m_VaultHitFailSound", "m_DeathSound", "m_VaultStartActiveSound", "m_VaultStartCriticalSound",
					"m_VaultStartFastCriticalSound", "m_VaultWheelSuccessDing", "m_VaultActiveLoopSound", "m_VaultCriticalLoopSound",
					"m_VaultFastLightFlash", "m_VaultIdleLoopSound", "m_VaultHitSuccessSoundHeavy", "m_VaultLight" } )
				{
					var cue = data.GetString( field, "" );
					// The stinger below plays track 2, so the bed takes track 1 alone.
					var source = FindParticleSound( Host, cue, false ) ?? new DeadlockMapAudioSource();
					vault.Sounds.Add( source );
					vault.Accents.Add( VaultStinger( Host, cue, source.Volume ) );
				}
				continue;
			}
			// Only the three winter presents are openable. The same class name dresses the fortune teller, the news
			// computer, the ranked board and the voice-line reel, which are stations with a prompt, not targets.
			target.Vault = type == "citadel_hideout_button" &&
				entity.GetString( "interact_particle" ) == "particles/event/christmas/xmas_2026_present_claim.vpcf";
			if ( target.Vault )
				target.ResetDelay = encounters.Training ? 10 : 15;
			var stats = Host.GetVData( type == "destroyable_building" ? type : key );
			float ReadStat( string field, float fallback )
			{
				var value = stats?.GetFloat( field, fallback ) ?? fallback;
				return float.IsFinite( value ) && value is > 0 and <= 1000000 ? value : fallback;
			}
			var health = type switch
			{
				"citadel_hideout_button" => 40,
				"destroyable_building" => entity.GetFloat( "building_health", 8000 ),
				"npc_base_defense_sentry" => entity.GetFloat( "health", 1000 ),
				"info_neutral_trooper_spawn" => ReadStat( "m_iStartingHealth", 12500 ),
				_ => ReadStat( "m_nMaxHealth", 200 )
			};
			target.Capacity = float.IsFinite( health ) && health is > 0 and <= 1000000 ? health : 200;
			DeadlockObjectiveBody.Read( target, stats, entity.GetInt( "teamnumber" ), type == "destroyable_building" );
			if ( key == "npc_super_neutral" && mapName == "dl_midtown" && target.Shield.IsValid() &&
				stats?.GetObject( "m_mapWeaponInfos" )?.GetObject( "primary" ) is { } primary &&
				Host.GetVData( "neutral_camp_midboss" ) is { } timing && Host.GetVData( "m_RejuvParams" ) is { } reward &&
				Host.GetVData( "citadel_item_pickup_rejuv" )?.GetObject( "m_PunchPickupModifier" ) is { } pickup )
			{
				var boss = go.Components.Create<DeadlockMidboss>();
				target.Midboss = boss;
				boss.Target = target;
				boss.InitialDelay = timing.GetFloat( "m_iInitialSpawnDelayInSeconds" );
				boss.Interval = timing.GetFloat( "m_iSpawnIntervalInSeconds" );
				boss.Change = timing.GetFloat( "m_iSpawnIntervalChange" );
				boss.Minimum = timing.GetFloat( "m_iSpawnIntervalMin" );
				boss.BaseHealth = target.Capacity;
				boss.Growth = stats.GetFloat( "m_iHealthGainPerMinute" );
				boss.Range = stats.GetFloat( "m_flSightRangePlayers" );
				boss.Damage = primary.GetFloat( "m_flBulletDamage" );
				boss.Period = primary.GetFloat( "m_flCycleTime" );
				boss.Beam = stats.GetString( "m_BeamWeaponParticle" );
				boss.Telegraph = FindParticleSound( Host, stats.GetString( "m_BeamStartSound" ) );
				boss.Explosion = stats.GetString( "m_DyingFinalExplosion" );
				boss.Dying = stats.GetString( "m_DyingSmallExplosion" );
				boss.DeathDelay = stats.GetFloat( "m_flDyingDuration" );
				boss.DropHeight = reward.GetFloat( "m_flRejuvinatorDropHeight" );
				boss.DropTime = reward.GetFloat( "m_flRejuvinatorDropDuration" );
				boss.Spread = reward.GetFloat( "m_flRejuvinatorDropSpreadRadius" );
				boss.Clearance = reward.GetFloat( "m_flRejuvinatorDropWallClearance" );
				boss.Count = reward.GetInt32( "m_nRejuvinatorDropCount" );
				// citadel_super_neutral_gold_reward = 1500 grown citadel_super_neutral_gold_reward_bonus_per_minute
				// = 25 percent a minute, both convars: the unit entry carries no gold of its own.
				// m_nRejuvinatorBreakGold (500 + 9/min) is the rejuvinator's break value, not the boss's.
				boss.Value = 1500;
				boss.RewardGrowth = 25;
				boss.BuffDuration = reward.GetFloat( "m_flRejuvinatorBuffDuration" );
				boss.TrooperHealth = (reward.GetArray( "m_TrooperHealthMult" ) ?? []).Select( KVValue.ToFloat ).ToArray();
				boss.Recovery = (reward.GetArray( "m_PlayerRespawnMult" ) ?? []).Select( KVValue.ToFloat ).ToArray();
				boss.Falling = pickup.GetString( "m_IsDroppingParticle" );
				boss.Ready = pickup.GetString( "m_IsPunchableParticle" );
				boss.Pickup = FindParticleSound( Host, reward.GetString( "m_strRejuvPickupSound" ) );
				foreach ( var mod in (stats.GetArray( "m_vecIntrinsicModifiers" ) ?? []).OfType<KVObject>() )
				foreach ( var stat in (mod.GetArray( "m_vecScriptValues" ) ?? []).OfType<KVObject>() )
					if ( stat.GetString( "m_eModifierValue" ) == "MODIFIER_VALUE_HEALTH_REGEN_PER_SECOND" )
						boss.Regen = stat.GetFloat( "m_value" );
			}
			var protection = stats?.GetObject( "m_BackdoorProtection" ) ?? stats?.GetObject( "m_BackdoorProtectionModifier" );
			if ( protection?.GetString( "_class" ) == "modifier_citadel_backdoor_protection" &&
				mapName == "dl_midtown" && entity.GetInt( "teamnumber" ) is 2 or 3 )
			{
				target.DefendingTeam = entity.GetInt( "teamnumber" );
				var name = entity.GetString( "BackdoorProtectionTrigger", "" );
				if ( name.Length > 0 )
				{
					var detector = byName.GetValueOrDefault( name ) ?? byName.GetValueOrDefault( "[PR#]" + name );
					if ( detector?.GetComponent<DeadlockEntity>() is { Classname: "trigger_trooper_detector" } info &&
						info.Get( "teamnumber" ) == target.DefendingTeam.ToString() &&
						detector.GetComponent<ModelCollider>( true ) is { IsTrigger: true } volume )
						target.Detector = volume;
				}
				else target.ProtectionRange = ReadStat( "m_flBackDoorProtectionRange", 0 );
				float Bounded( string field, float limit )
				{
					var value = protection.GetFloat( field );
					return float.IsFinite( value ) && value >= 0 && value <= limit ? value : 0;
				}
				target.Mitigation = Bounded( "m_flBackdoorProtectionDamageMitigationFromPlayers", 100 );
				target.ProtectedRegen = Bounded( "m_flHealthPerSecondRegen", target.Capacity );
				target.ProtectionDelay = Bounded( "m_flActivationTime", 120 );
				target.AuraPath = protection.GetString( "m_ShieldActiveParticle" );
				target.AuraConfig = protection.GetString( "m_strActiveEffectConfigName" );
				target.ImpactPath = protection.GetString( "m_ShieldImpactParticle" );
				if ( stats.GetObject( "m_ObjectiveRegen" ) is { } regen &&
					regen.GetFloat( "m_flOutOfCombatHealthRegen" ) is > 0 and <= 10000 &&
					regen.GetFloat( "m_flOutOfCombatRegenDelay" ) is > 0 and <= 600 )
				{
					target.RestRegen = regen.GetFloat( "m_flOutOfCombatHealthRegen" );
					target.RestDelay = regen.GetFloat( "m_flOutOfCombatRegenDelay" );
				}
			}
			// Objective resist modifiers live on the unit entry and only matter on a live match objective.
			if ( target.DefendingTeam != 0 )
			{
				if ( stats?.GetObject( "m_BackdoorBulletResistModifier" ) is { } bullets &&
					bullets.GetString( "_class" ) == "modifier_citadel_objective_bullet_resist" &&
					bullets.GetFloat( "m_BulletResist" ) is > 0 and <= 100 &&
					bullets.GetFloat( "m_BulletResistReductionPerHero" ) is >= 0 and <= 100 )
				{
					target.BulletResist = bullets.GetFloat( "m_BulletResist" );
					target.BulletResistPerHero = bullets.GetFloat( "m_BulletResistReductionPerHero" );
				}
				if ( stats?.GetObject( "m_NearbyEnemyResist" ) is { } nearby &&
					nearby.GetString( "_class" ) == "modifier_nearby_enemy_resist" &&
					nearby.GetFloat( "m_flNearbyEnemyResistRange" ) is > 0 and <= 5000 &&
					(nearby.GetArray( "m_flResistValues" ) ?? []).Select( KVValue.ToFloat ).ToArray() is { Length: > 1 } ladder &&
					Array.TrueForAll( ladder, x => float.IsFinite( x ) && x is >= 0 and <= 100 ) )
				{
					target.NearbyEnemyResist = ladder;
					target.NearbyEnemyRange = nearby.GetFloat( "m_flNearbyEnemyResistRange" );
				}
				// Ranged armor is the tier-2 boss's guard against snipers; the patron's twin block is
				// not modelled, since its pit shield already gates every hit.
				if ( type != "npc_boss_tier3" && stats?.GetObject( "m_RangedArmorModifier" ) is { } ranged &&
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
			}
			if ( target.DefendsArea )
			{
				target.Sight = ReadStat( "m_flSightRangeNPCs", 400 );
				target.TrooperDps = ReadStat( "m_flTrooperDPS", 10 );
			}
			// The game grows an objective's health by whole hit points a minute from a start minute,
			// one modifier per phase, and only the tier-3 boss carries them.
			foreach ( var (field, phase) in new[] { ( "m_ObjectiveHealthGrowthPhase1", 0 ), ( "m_ObjectiveHealthGrowthPhase2", 1 ) } )
			{
				var modifier = stats?.GetObject( field );
				if ( modifier?.GetString( "_class" ) != "modifier_citadel_objective_healthgrowth" ) continue;
				float perMinute = modifier.GetFloat( "m_iGrowthPerMinute" );
				if ( !float.IsFinite( perMinute ) || perMinute is < 0 or > 100000 ) continue;
				int from = modifier.GetInt32( "m_iGrowthStartTimeInMinutes" );
				if ( from is < 0 or > 600 ) continue;
				if ( phase == 0 ) ( target.GrowthPerMinute, target.GrowthStartMinute ) = ( perMinute, from );
				else ( target.PhaseTwoGrowthPerMinute, target.PhaseTwoGrowthStartMinute ) = ( perMinute, from );
			}
			if ( type == "npc_boss_tier3" )
			{
				target.PhaseTwoHealth = ReadStat( "m_nPhase2Health", 12000 );
				target.PhaseTwoSight = ReadStat( "m_flPhase2SightRange", 600 );
				target.PhaseTwoEffect = stats?.GetString( key.StartsWith( "alt_", StringComparison.Ordinal )
					? "m_SapphPhase2AmbientParticle" : "m_AmberPhase2AmbientParticle" );
			}
			if ( type == "citadel_hideout_button" )
			{
				var open = go.Components.Create<DeadlockHideoutButton>();
				open.Distance = entity.GetFloat( "interact_distance", 130 );
				open.Present = target;
				if ( entity.GetString( "interact_particle" ) == "particles/event/christmas/xmas_2026_present_claim.vpcf" )
					open.ClaimParticle = Host.FileExists( "particles/event/christmas/xmas_2026_present_claim.vpcf_c" )
						? "particles/event/christmas/xmas_2026_present_claim.vpcf" : "particles/environment/spirit_orb_dropped_claim.vpcf";
			}
			// The body falls on death, but the patron opens its brush at the phase boundary.
			var output = type switch
			{
				"destroyable_building" => "OnDestroyed",
				"npc_barrack_boss" => "OnKilled",
				"npc_boss_tier3" => "OnBossPhase1End",
				_ => null
			};
			if ( output is null ) continue;
			foreach ( var link in entity.Connections )
			{
				if ( link.Output != output || link.Delay != 0 || link.TimesToFire != -1 ||
					!byName.TryGetValue( link.Target, out var receiver ) || !receiver.Enabled ) continue;
				var destination = receiver.GetComponent<DeadlockEntity>();
				if ( link.Input == "Kill" && destination?.Classname == "func_brush" )
					target.BlockingBrush = receiver;
				else if ( type == "destroyable_building" && link.Input == "Add" && link.Parameter == "1" &&
					destination?.Classname == "math_counter" && destination.Get( "startvalue" ) == "0" &&
					destination.Get( "min" ) == "0" && destination.Get( "max" ) == "2" )
				{
					var counter = receiver.GetComponent<DeadlockShrineCounter>() ?? receiver.Components.Create<DeadlockShrineCounter>();
					if ( !counter.Shrines.Contains( target ) ) counter.Shrines.Add( target );
				}
			}
		}
		BuildLaneShops( entities, byName );
		// The two group names in this map revision have no physical receiver.
		// Bind only the paired outputs and matching, co-located strong camps.
		if ( mapName == "dl_midtown" )
		foreach ( var (source, go) in entities )
		{
			if ( source.Classname != "citadel_capture_point" || go.GetComponent<DeadlockCapturePoint>( true ) is not { } point ||
				point.EnabledTarget != point.CapturedTarget || string.IsNullOrEmpty( point.EnabledTarget ) ||
				byName.ContainsKey( point.EnabledTarget ) ) continue;
			var camp = (source.TargetName, point.EnabledTarget) switch
			{
				("[PR#]cp_york", "[PR#]west_end_neutrals") => "dock_camp",
				("[PR#]cp_park", "[PR#]east_end_neutrals") => "park_gate_camp",
				_ => null
			};
			if ( camp == null || !camps.TryGetValue( camp, out var group ) ||
				group.Entity.GetString( "subclass_name" ) != "neutral_camp_strong" ||
				group.GameObject.WorldPosition.DistanceSquared( go.WorldPosition ) > 512 * 512 ) continue;
			var spots = encounters.Spots.Where( s => s.Center == group.GameObject ).ToArray();
			if ( spots.Length == 3 )
				foreach ( var spot in spots ) spot.Capture = point;
		}
	}

	private void BuildCapture( MapEntity entity, GameObject go, DeadlockEncounters encounters )
	{
		if ( entity.GetBool( "StartDisabled" ) || entity.GetString( "subclass_name" ) != "capture_point_escort" ||
			go.GetComponent<ModelCollider>( true ) is not { IsTrigger: true } volume ||
			Host.GetVData( "capture_point_escort" ) is not { } data ||
			data.GetFloatArray( "m_flInitialEnableTimeInSeconds" ) is not [var start, var end] ||
			data.GetFloatArray( "m_flRespawnRangeInSeconds" ) is not [var low, var high] ||
			data.GetFloatArray( "m_remapCapturersToCaptureTime" ) is not [var first, var last, var solo, var group] ||
			!(start >= 0 && start <= end && end <= 7200 && low > 0 && low <= high && high <= 3600 &&
				first >= 1 && last > first && last <= 128 && solo > 0 && solo <= 600 && group > 0 && group <= 600) ) return;
		var point = go.Components.Create<DeadlockCapturePoint>();
		go.NetworkMode = NetworkMode.Object;
		go.Network.Flags |= NetworkFlags.NoTransformSync;
		point.Volume = volume;
		if ( Host.GetVData( "shield_escort" ) is { } unit && unit.GetString( "_class" ) == "npc_escort" )
		{
			var support = unit.GetObject( "m_mapBoundAbilities" )?.GetString( "ESlot_Signature_1" );
			var props = string.IsNullOrEmpty( support ) ? null : Host.GetVData( support )?.GetObject( "m_mapAbilityProperties" );
			float Value( string field )
			{
				var raw = props?.GetObject( field )?.GetString( "m_strValue" ) ?? "";
				bool meters = raw.EndsWith( "m", StringComparison.Ordinal );
				return float.TryParse( meters ? raw[..^1] : raw, System.Globalization.NumberStyles.Float,
					System.Globalization.CultureInfo.InvariantCulture, out var number ) && float.IsFinite( number )
					? number * (meters ? 1f / .0254f : 1f) : 0;
			}
			point.Profile = new()
			{
				Health = unit.GetFloat( "m_nMaxHealth" ),
				Walk = unit.GetFloat( "m_flWalkSpeed" ),
				Run = unit.GetFloat( "m_flRunSpeed" ),
				Close = unit.GetFloat( "m_flEscortFriendlyHeroFastMoveSearchRadius" ),
				Far = unit.GetFloat( "m_flEscortFriendlyHeroSlowMoveSearchRadius" ),
				Enemy = unit.GetFloat( "m_flEscortEnemySlowWalkRadius" ),
				Goal = unit.GetFloat( "m_flEscortEnemyObjectiveSearchRadius" ),
				Radius = Value( "AuraRadius" ),
				Recovery = Value( "HeroAndSelfHPS" ),
				RecoveryGrowth = Value( "HeroAndSelfHPSGrowthPerMinute" ),
				TrooperRecovery = Value( "NPCHPS" ),
				TrooperGrowth = Value( "NPCHPSGrowthPerMinute" )
			};
		}
		point.Encounters = encounters;
		point.Initial = new Vector2( start, end );
		point.Respawn = new Vector2( low, high );
		point.Players = new Vector2( first, last );
		point.Seconds = new Vector2( solo, group );
		point.Warning = data.GetFloat( "m_flPreEnableWindowInSeconds" );
		point.Decay = data.GetFloat( "m_flDecaySpeed" );
		point.Arriving = data.GetString( "m_strPreEnableParticle" );
		point.Available = data.GetString( "m_strEnabledParticle" );
		point.EnabledBurst = data.GetString( "m_strOnBecomeEnableParticle" );
		point.CapturedBurst = data.GetString( "m_strOnFullyCapturedParticle" );
		if ( data.GetObject( "m_FriendlyCapturingLoopSounds" )?.GetString( "CITADEL_AUDIO_LOOP_LOOP_SOUND" ) is { Length: > 0 } cue )
			point.FriendlyLoop = FindParticleSound( Host, cue );
		foreach ( var wire in entity.Connections )
		{
			if ( wire.Input != "SetDisabled" || wire.TimesToFire != -1 || wire.Delay != 0 || string.IsNullOrEmpty( wire.Target ) ) continue;
			if ( wire.Output == "OnFullyCaptured" && wire.Parameter == "0" ) point.CapturedTarget = wire.Target;
			if ( wire.Output == "OnBecomeCapturable" && wire.Parameter == "1" ) point.EnabledTarget = wire.Target;
		}
	}

	private DeadlockCritter.Settings ReadCritters( string key )
	{
		var data = Host.GetVData( key );
		if ( data?.GetString( "m_sModelName" ) is not { Length: > 0 } path ) return new();
		var replacement = Host.GetVData( data.GetString( "m_sReplacementSubclass" ) );
		var result = new DeadlockCritter.Settings
		{
			Model = LoadModel( path ),
			Health = data.GetFloat( "m_nMaxHealth", 1 ),
			Reward = (int)data.GetFloat( "m_iGoldReward", 1 ),
			Delay = Host.GetVData( "neutral_camp_bug" )?.GetFloat( "m_iInitialSpawnDelayInSeconds" ) ?? 0,
			Respawn = data.GetFloat( "m_flRespawnTime", 15 ),
			Chance = data.GetFloat( "m_flReplacementChance" ),
			Effect = data.GetString( "m_DeathParticle" ),
			Sound = FindParticleSound( Host, data.GetString( "m_strLastHitSound", "" ) )
		};
		if ( replacement?.GetString( "m_sModelName" ) is { Length: > 0 } alternate )
		{
			result.Alternate = Host.LoadLegacyAnimatedModel( alternate, TextureLevel );
			if ( result.Alternate is not { IsError: false } ) result.Alternate = LoadModel( alternate );
			result.Scale = replacement.GetFloat( "m_flModelScale", 1 );
			result.Radius = replacement.GetFloat( "m_flRadius" );
			result.SpeedMin = replacement.GetFloat( "m_flMoveSpeedMin" );
			result.SpeedMax = replacement.GetFloat( "m_flMoveSpeedMax" );
			result.Wait = replacement.GetFloat( "m_flWaitTimeMax" );
			result.Runs = (replacement.GetArray( "m_vecRunSequences" ) ?? []).OfType<string>().ToArray();
			if ( replacement.GetString( "m_sDeathSwarmSubclass" ) is { Length: > 0 } keyName &&
				Host.GetVData( keyName ) is { } chase && chase.GetObject( "m_SwarmModifier" ) is { } mod &&
				chase.GetString( "m_sModelName" ) == alternate )
			{
				result.Swarm = new()
				{
					Count = (int)replacement.GetFloat( "m_nDeathSwarmCount" ),
					Immune = (int)replacement.GetFloat( "m_DeathSwarmImmuneHeroID" ),
					Min = replacement.GetFloat( "m_flDeathSwarmSpawnDistMin" ),
					Max = replacement.GetFloat( "m_flDeathSwarmSpawnDistMax" ),
					SpeedMin = chase.GetFloat( "m_flMoveSpeedMin" ),
					SpeedMax = chase.GetFloat( "m_flMoveSpeedMax" ),
					Step = chase.GetFloat( "m_flStepHeight" ),
					Drop = chase.GetFloat( "m_flDropDownRate" ),
					Lifetime = chase.GetFloat( "m_flChaseLifetime" ),
					Radius = chase.GetFloat( "m_flAttachRadius" ),
					Height = chase.GetFloat( "m_flAttachHeight" ),
					Runs = (chase.GetArray( "m_vecRunSequences" ) ?? []).OfType<string>().ToArray(),
					Scale = chase.GetFloat( "m_flModelScale", 1 ),
					Duration = mod.GetFloat( "m_flRatDuration" ),
					Dps = mod.GetFloat( "m_flDamagePerRatPerSecond" ),
					Interval = mod.GetFloat( "m_flDamageInterval" ),
					Fraction = mod.GetFloat( "m_flDashDropFraction" ),
					Particle = mod.GetString( "m_RatParticle" ),
					ParticleLimit = (int)mod.GetFloat( "m_nMaxRatParticles" ),
					Attach = FindParticleSound( Host, chase.GetString( "m_strRatAttachSound", "" ) ),
					Loop = FindParticleSound( Host, mod.GetString( "m_sAmbientLoopingSound", "" ) ),
					Release = FindParticleSound( Host, mod.GetString( "m_strDashOffSound", "" ) )
				};
			}
		}
		return result;
	}

	/// <summary>
	/// The stinger a vault event layers over its impact bed. Track 1 is the bed the mount already plays; track 2 is
	/// the line the seven hits climb, and the heavy payout under the fast round's success. One track per voice, so
	/// the layer rides alongside as its own.
	/// </summary>
	private static global::Deadlock.DeadlockMapAudioSource VaultStinger( DeadlockMount host, string name, float volume )
	{
		if ( string.IsNullOrWhiteSpace( name ) || !host.MapSoundEvents.TryGetValue( name, out var data ) ||
			data["track_2.track_vsnd_files"] is not object[] layer )
			return null;
		var tracks = layer.OfType<string>()
			.Where( p => DeadlockMount.IsMapSound( p + "_c" ) && host.FileExists( p + "_c" ) )
			.Select( p => $"mount://{host.Ident}/{p}" ).ToArray();
		if ( tracks.Length == 0 ) return null;
		return new()
		{
			Tracks = tracks,
			Spatial = true,
			// Track 2 as its own voice: the bed above is track 1 at its own level, so the stinger is placed
			// relative to it.
			Volume = volume * DbGain( TrackDb( host, name, 2 ) - TrackDb( host, name, 1 ) ),
		};
	}
}
