using Deadlock;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	private void BuildRift( GameObject root, List<(MapEntity Entity, GameObject GameObject)> entities )
	{
		if ( mapName != "dl_midtown" || root.GetComponent<DeadlockLaneRoutes>( true ) is not { } routes ||
			Host.GetVData( "m_KothParams" ) is not { } profile ||
			Host.GetVData( "citadel_koth_cashin" ) is not { } zone ||
			zone.GetObject( "m_TrooperModifier" ) is not { } boost ) return;
		var locations = entities.Where( pair => pair.Entity.Classname == "info_koth_spawn_location" )
			.Select( pair => pair.GameObject ).ToList();
		if ( locations.Count < 2 || profile.GetFloat( "m_flKothRadius" ) is not (> 0 and <= 100) ||
			zone.GetFloat( "m_flTotalTimeToCapture" ) is not (> 0 and <= 120) ) return;
		var rift = root.Components.Create<DeadlockRift>();
		rift.Routes = routes;
		rift.Locations = locations;
		rift.Radius = profile.GetFloat( "m_flKothRadius" ) * DeadlockHeroData.UnitsPerMeter;
		rift.Height = zone.GetFloat( "m_flZoneHeightMeters" ) * DeadlockHeroData.UnitsPerMeter;
		rift.Duration = zone.GetFloat( "m_flTotalTimeToCapture" );
		rift.GiveUp = zone.GetFloat( "m_flTimeToGiveUp" );
		rift.Warn = zone.GetFloat( "m_flTimeToWarnAboutGivingUp" );
		rift.Decay = zone.GetFloat( "m_flDecaySpeed" );
		rift.WarningFx = profile.GetString( "m_KothEarlyWarningParticle" );
		rift.TimerFx = profile.GetString( "m_KothSpawnLocationParticle" );
		rift.SpawnFx = profile.GetString( "m_KothOnSpawnParticle" );
		rift.ZoneFx = zone.GetString( "m_ZoneParticle" );
		rift.BuffFx = boost.GetString( "m_strParticleStatusEffect" );
		rift.Health = (boost.GetArray( "m_vecHealthPercents" ) ?? []).Select( KVValue.ToFloat ).ToArray();
		rift.Damage = (boost.GetArray( "m_vecDamagePercents" ) ?? []).Select( KVValue.ToFloat ).ToArray();
		rift.Arrival = FindParticleSound( Host, profile.GetString( "m_strKothSpawnCompleteSound" ) );
		rift.Contest = FindParticleSound( Host, zone.GetString( "m_strKothContestedSound" ) );
		rift.Success = FindParticleSound( Host, zone.GetString( "m_strKothCashedInSoundFriendly" ) );
		rift.Loss = FindParticleSound( Host, zone.GetString( "m_strKothCashedInSoundEnemy" ) );
		rift.Timeout = FindParticleSound( Host, zone.GetString( "m_strKothGiveUpSound" ) );
	}
}
