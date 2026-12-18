using Deadlock;
using System;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	private void BuildPracticeRewards( List<(MapEntity Entity, GameObject GameObject)> entities )
	{
		if ( mapName is not ("dl_hideout" or "dl_midtown") ) return;
		var data = Host.GetVData( "xp_orb_trooper" );
		var trainer = Host.GetVData( "citadel_herotest_orbspawner" );
		var practice = Host.GetVData( "xp_orb_spawner" );
		float Read( string key, float fallback, float max )
		{
			var value = data?.GetFloat( key, fallback ) ?? fallback;
			return float.IsFinite( value ) && value > 0 && value <= max ? value : fallback;
		}
		foreach ( var (entity, go) in entities )
		{
			if ( entity.Classname == "citadel_herotest_orbspawner" )
			{
				var station = go.Components.Create<DeadlockOrbStation>();
				if ( trainer != null && practice != null )
				{
					station.Practice = new()
					{
						Radius = practice.GetFloat( "m_flCollisionRadius" ),
						VisualRadius = practice.GetFloat( "m_flRadius" ),
						LaunchSpeed = practice.GetBool( "m_bUseKillerPlaneOffsets" )
							? practice.GetFloat( "m_flKillerPlaneVerticalSpeed" ) : practice.GetFloat( "m_flUpSpeedMin" ),
						Offset = practice.GetFloat( "m_flOrbSpawnOffsetZ" ),
						Speed = practice.GetFloat( "m_flUpSpeedMin" ),
						SideSpeed = practice.GetFloat( "m_flLateralSpeedMin" ),
						SideDuration = practice.GetFloat( "m_flLateralMoveDuration" ),
						BurstMultiplier = practice.GetFloat( "m_flBurstSpeedMultiplier" ),
						BurstDuration = practice.GetFloat( "m_flBurstSpeedDuration" ),
						ClaimWindow = practice.GetFloat( "m_flOrbClaimWindow" ),
						FriendlyGlow = practice.GetString( "m_sFriendlyGlowParticle", "" ),
						EnemyGlow = practice.GetString( "m_sEnemyGlowParticle", "" ),
						FriendlyHit = practice.GetString( "m_sFriendlyHitConfirmParticle", "" ),
						EnemyHit = practice.GetString( "m_sEnemyHitConfirmParticle", "" ),
						FriendlyDenied = practice.GetString( "m_sFriendlyOrbDeniedParticle", "" ),
						EnemyDenied = practice.GetString( "m_sEnemyOrbDeniedParticle", "" ),
						FriendlyEarned = practice.GetString( "m_sFriendlyOrbEarnedParticle", "" ),
						EnemyEarned = practice.GetString( "m_sEnemyOrbEarnedParticle", "" ),
						Processing = practice.GetString( "m_sPredictedHitLimboGlowParticle", "" ),
						Hit = FindParticleSound( Host, practice.GetString( "m_strOrbHitConfirm", "" ) ),
						Claim = FindParticleSound( Host, practice.GetString( "m_strOrbClaimed", "" ) ),
						Deny = FindParticleSound( Host, practice.GetString( "m_strOrbDenied", "" ) ),
					};
					station.PracticeValue = Math.Clamp( trainer.GetInt32( "m_iGoldValue" ), 1, 10000 );
					station.Interval = Math.Clamp( trainer.GetFloat( "m_flSpawnRate", 2 ), .5f, 30 );
					station.SpawnEffect = trainer.GetString( "m_SpawnParticle", "" );
					station.PracticeLifetime = practice.GetFloat( "m_flLifeTime" );
					station.PracticeImmunity = practice.GetFloat( "m_flInvulDuration" );
					station.PracticeDelayMin = practice.GetFloat( "m_flOrbSpawnDelayMin" );
					station.PracticeDelayMax = practice.GetFloat( "m_flOrbSpawnDelayMax" );
					var path = trainer.GetString( "m_hModel", "" );
					if ( path.Length > 0 && LoadModel( path ) is { IsError: false } ventModel )
					{
						var vent = new GameObject( go, false, "Orb vent" ) { NetworkMode = NetworkMode.Never };
						vent.LocalPosition = Vector3.Zero;
						vent.LocalRotation = Rotation.Identity;
						vent.LocalScale = Vector3.One * Math.Clamp( trainer.GetFloat( "m_flModelScale", 1 ), .1f, 4 );
						vent.Components.Create<ModelRenderer>().Model = ventModel;
						station.Ambient = trainer.GetString( "m_AmbientParticle", "" );
						station.Vent = vent;
					}
				}
				station.TrooperShares = Host.TrooperShares();
				station.HeroShares = Host.HeroShares();
				station.Hit = FindParticleSound( Host, data?.GetString( "m_strOrbHitConfirm" ) ?? "Player.ClaimOrb.Hit" );
				station.Lifetime = Read( "m_flLifeTime", .7f, 5 );
				station.Immunity = Math.Min( station.Lifetime * .5f, Read( "m_flInvulDuration", .2f, 1 ) );
				station.Speed = Read( "m_flUpSpeedMin", 65, 300 );
				station.SideSpeed = Read( "m_flLateralSpeedMin", 40, 300 );
				station.SideDuration = Read( "m_flLateralMoveDuration", .3f, 2 );
				station.BurstMultiplier = Read( "m_flBurstSpeedMultiplier", 1.5f, 5 );
				station.BurstDuration = Read( "m_flBurstSpeedDuration", .2f, 2 );
				station.Offset = Read( "m_flOrbSpawnOffsetZ", 30, 128 );
				station.Radius = Read( "m_flCollisionRadius", 12, 32 );
				station.DelayMin = Read( "m_flOrbSpawnDelayMin", .4f, 5 );
				station.DelayMax = Math.Max( station.DelayMin, Read( "m_flOrbSpawnDelayMax", .7f, 5 ) );
			}
			if ( mapName != "dl_hideout" || entity.Classname != "citadel_hideout_button" ||
				entity.GetInt( "hideout_action" ) != 10 || entity.GetString( "interact_loc_string" ) != "#Citadel_Hideout_HolidayChallenge" )
				continue;

			var gifts = entities.Where( x => x.Entity.Classname == "citadel_hideout_button" &&
				x.Entity.GetString( "interact_loc_string" ) == "#Citadel_Event_Xmas2026_OpenPresent" )
				.Select( x => x.GameObject.GetComponent<DeadlockPracticeTarget>() ).Where( t => t.IsValid() ).ToList();
			if ( gifts.Count == 0 ) continue;
			var tree = go.Components.Create<DeadlockHolidayTree>();
			tree.Presents = gifts;
			tree.Distance = entity.GetFloat( "interact_distance", 180 );
			if ( !go.GetComponent<Collider>().IsValid() && go.GetComponent<ModelRenderer>() is { Model: { } model } )
			{
				var box = go.Components.Create<BoxCollider>();
				box.Static = true;
				box.Center = model.Bounds.Center;
				box.Scale = model.Bounds.Size;
			}
		}
	}
}
