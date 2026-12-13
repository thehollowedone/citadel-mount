using Deadlock;
using System;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	private void BuildBridge( GameObject anchor, string key )
	{
		var source = Host.GetVData( key );
		if ( source?.GetObject( "m_mapPickupChances" ) is not { } odds ||
			source.GetFloat( "m_flInitialSpawnTime" ) is not (>= 0 and <= 3600) ||
			source.GetFloat( "m_flSpawnInterval" ) is not (>= 1 and <= 3600) ) return;
		var pool = new List<DeadlockBridge.Item>();
		foreach ( var name in odds.Keys )
		{
			var weight = odds.GetFloat( name );
			var item = Host.GetVData( name );
			if ( weight is not (> 0 and <= 10000) || item?.GetString( "m_eCollectionMethod" ) != "Punch" ||
				item.GetFloat( "m_iHitsRequired" ) != 1 || item.GetObject( "m_sModifer" ) is not { } mod ||
				item.GetArray( "m_Color" ) is not { Length: 3 } tint ) continue;
			var spec = new DeadlockBridge.Item
			{
				Name = name, Weight = weight, Duration = mod.GetFloat( "m_flDuration" ),
				StartMinute = mod.GetFloat( "m_flTimeMin" ), EndMinute = mod.GetFloat( "m_flTimeMax" ),
				Radius = item.GetFloat( "m_flCollisionRadius" ),
				Reach = item.GetObject( "m_flPickupRadius" )?.GetFloat( "m_flBase" ) ?? 0,
				Expiration = item.GetObject( "m_flPickupExpirationDuration" )?.GetFloat( "m_flBase" ) ?? 0,
				Tint = new Vector3( Convert.ToSingle( tint[0] ), Convert.ToSingle( tint[1] ), Convert.ToSingle( tint[2] ) ),
				Sheet = item.GetFloat( "m_iTempParticleSheetIndex" ),
				Scale = item.GetFloat( "m_flParticleRadius", 1 ),
				Gained = item.GetString( "m_gainedParticle" ), Buff = mod.GetString( "m_BuffParticle" ),
				Spawn = FindParticleSound( Host, item.GetString( "m_sSpawnSound", "" ) ),
				Punch = FindParticleSound( Host, item.GetString( "m_sHitSound", "" ) ),
				Claim = FindParticleSound( Host, item.GetString( "m_sPickupSound", "" ) ),
				Hum = FindParticleSound( Host, item.GetString( "m_sAmbientSound", "" ) )
			};
			foreach ( var stat in (mod.GetArray( "m_vecModifierValues" ) ?? []).OfType<KVObject>() )
			{
				var min = stat.GetFloat( "m_valueMin" );
				var max = stat.GetFloat( "m_valueMax" );
				if ( stat.GetString( "m_eModifierValue" ) is { Length: > 0 } id && min >= 0 && max >= min && max <= 10000 )
					spec.Values.Add( new() { Name = id, Minimum = min, Maximum = max } );
			}
			if ( spec.Values.Count > 0 && spec.Scale is > 0 and <= 10 &&
				spec.Duration is > 0 and <= 3600 && spec.Expiration is > 0 and <= 3600 &&
				spec.Radius is > 0 and <= 80 && spec.Reach is > 0 and <= 200 && spec.EndMinute > spec.StartMinute )
				pool.Add( spec );
		}
		if ( pool.Count == 0 ) return;
		var station = anchor.Components.Create<DeadlockBridge>();
		station.Items = pool;
		station.Delay = source.GetFloat( "m_flInitialSpawnTime" );
		station.Interval = source.GetFloat( "m_flSpawnInterval" );
		station.Inactive = source.GetString( "m_InactiveParticle" );
		station.Ambient = source.GetString( "m_ActiveParticle" );
		station.Skin = anchor.GetComponent<SkinnedModelRenderer>();
	}
}
