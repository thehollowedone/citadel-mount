using Deadlock;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	private void BuildTeamStation( GameObject anchor, DeadlockEncounters practice, string key )
	{
		var source = Host.GetVData( key );
		if ( source is null || source.GetFloat( "m_flInitialSpawnTime" ) != -1 ||
			Host.GetVData( source.GetString( "m_sSinglePickupOverride" ) ) is not { } item ||
			item.GetObject( "m_sModifer" )?.GetString( "_class" ) != "citadel_change_team" ||
			item.GetString( "m_eCollectionMethod" ) != "Punch" || item.GetFloat( "m_iHitsRequired" ) != 1 ) return;

		var radius = item.GetFloat( "m_flCollisionRadius" );
		var reach = item.GetObject( "m_AuraModifier" )?.GetFloat( "m_flAuraRadius" ) ?? 0;
		var expiration = item.GetObject( "m_flPickupExpirationDuration" )?.GetFloat( "m_flBase" ) ?? 0;
		var respawn = source.GetFloat( "m_flRespawnTime" );
		if ( radius is not (> 0 and <= 80) || reach is not (> 0 and <= 200) ||
			expiration is not (> 0 and <= 3600) || respawn is not (> 0 and <= 60) ) return;
		var station = anchor.Components.Create<DeadlockTeamStation>();
		station.Practice = practice;
		station.Radius = radius;
		station.Reach = reach;
		station.Expiration = expiration;
		station.Respawn = respawn;
		station.Ambient = item.GetString( "m_friendlyParticle" );
		station.Gained = item.GetString( "m_gainedParticle" );
		station.LabelHeight = item.GetFloat( "m_nNameOffset" );
		station.Sheet = item.GetFloat( "m_iTempParticleSheetIndex" );
		if ( item.GetArray( "m_Color" ) is { Length: 3 } color )
			station.Tint = new Vector3( System.Convert.ToSingle( color[0] ), System.Convert.ToSingle( color[1] ), System.Convert.ToSingle( color[2] ) );
		station.Spawn = FindParticleSound( Host, item.GetString( "m_sSpawnSound", "" ) );
		station.Punch = FindParticleSound( Host, item.GetString( "m_sHitSound", "" ) );
		station.Claim = FindParticleSound( Host, item.GetString( "m_sPickupSound", "" ) );
		station.Hum = FindParticleSound( Host, item.GetString( "m_sAmbientSound", "" ) );
	}
}
