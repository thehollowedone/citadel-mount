using Deadlock;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	private void BuildFloatingHealth( List<(MapEntity Entity, GameObject GameObject)> entities )
	{
		const string key = "citadel_pickup_floating_health";
		if ( mapName != "dl_midtown" || Host.GetVData( key ) is not { } spawner ||
			Host.GetVData( spawner.GetString( "m_sPickup" ) ) is not { } item ||
			item.GetString( "_class" ) != "citadel_pickup_health" ) return;

		var radius = item.GetObject( "m_flPickupRadius" )?.GetFloat( "m_flBase" ) ?? 0;
		var percent = item.GetObject( "m_flRegenMaxHealthPercent" )?.GetFloat( "m_flBase" ) ?? 0;
		var duration = item.GetFloat( "m_flRegenDuration" );
		var respawn = spawner.GetFloat( "m_flRespawnTime" );
		if ( radius is not (> 0 and <= 1024) || percent is not (> 0 and <= 100) ||
			duration is not (> 0 and <= 60) || respawn is not (>= 1 and <= 3600) ) return;

		var vacuum = FindParticleSound( Host, item.GetString( "m_strVacuumStartSound", "" ) );
		var pickup = FindParticleSound( Host, item.GetString( "m_sPickupSound", "" ) );
		foreach ( var (entity, go) in entities )
		{
			if ( entity.Classname != "citadel_pickup_spawner" || entity.GetString( "subclass_name" ) != key ) continue;
			var delay = entity.GetFloat( "spawn_delay_override", -1 );
			if ( delay < 0 ) delay = spawner.GetFloat( "m_flSpawnDelay" );
			if ( delay is not (>= 0 and <= 3600) ) continue;
			var pack = go.Components.Create<DeadlockFloatingHealth>();
			pack.Delay = delay;
			pack.Respawn = respawn;
			pack.Duration = duration;
			pack.Percent = percent;
			pack.Radius = radius;
			pack.CheckSight = item.GetBool( "m_bLosCheckOnTouchRadius", true );
			pack.Ambient = item.GetString( "m_friendlyModelParticle" );
			pack.Claim = item.GetString( "m_vacuumStartParticle" );
			pack.Gained = item.GetString( "m_gainedParticle" );
			pack.VacuumSound = vacuum;
			pack.PickupSound = pickup;
		}
	}
}
