using System;
using System.IO;
using Deadlock;

namespace Sandbox.Mounting.Deadlock;

public sealed partial class DeadlockMount
{
	private Dictionary<string, SnowCarver> snowCarvers;

	internal SnowCarver FindSnowCarver( string particle )
	{
		lock ( _resolvedVData )
		{
			if ( snowCarvers != null ) return snowCarvers.GetValueOrDefault( particle );
			var result = new Dictionary<string, SnowCarver>( StringComparer.OrdinalIgnoreCase );
			const string path = "scripts/snow_carvers.vdata_c";
			if ( _files.ContainsKey( path ) )
			{
				try
				{
					var data = new ResourceFile( ReadFile( path ) ).ReadKeyValues( "DATA" );
					if ( data != null )
					foreach ( var key in data.Keys )
					{
						if ( data.GetObject( key ) is not { } entry ) continue;
						var position = entry.GetInt32( "m_nPositionControlPoint" );
						var radius = entry.GetInt32( "m_nRadiusControlPoint", 1 );
						var scale = entry.GetFloat( "m_flRadius", 1 );
						var depth = entry.GetFloat( "m_flDepth", 1 );
						if ( position is < 0 or >= 64 || radius is < -1 or >= 64 ||
							scale is not (> 0 and <= 512) || depth is not (> 0 and <= 1) ) continue;
						var profile = new SnowCarver( position, radius, scale, depth,
							entry.GetBool( "m_bFollow" ), entry.GetBool( "m_bRandomRotation" ), entry.GetString( "m_Stencil" ) );
						foreach ( var name in entry.GetStringArray( "m_vecParticles" ) )
							if ( name.StartsWith( "particles/", StringComparison.OrdinalIgnoreCase ) )
								result.TryAdd( name, profile );
					}
				}
				catch ( Exception e ) when ( e is InvalidDataException or IOException or NotSupportedException or FormatException or OverflowException )
				{
					Log.Trace( $"Skipping unavailable snow profiles: {e.Message}" );
				}
			}
			snowCarvers = result;
			return result.GetValueOrDefault( particle );
		}
	}
}
