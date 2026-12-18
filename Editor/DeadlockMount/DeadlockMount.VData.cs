using System;
using System.IO;

namespace Sandbox.Mounting.Deadlock;

public sealed partial class DeadlockMount
{
	private Dictionary<string, KVObject> _vdata;
	private KVObject genericData;

	internal float[] TrooperShares()
	{
		lock ( _resolvedVData )
		{
			_vdata ??= ReadAllVData();
			var values = genericData?.GetFloatArray( "m_flTrooperKillGoldShareFrac" );
			return values is { Length: > 0 and <= 12 } && values[0] == 1 && values.All( v => v is > 0 and <= 1 )
				? values : [];
		}
	}

	// The hero table's killer share is 1.25 by design: a hero kill pays the killer more than the orb carries.
	internal float[] HeroShares()
	{
		lock ( _resolvedVData )
		{
			_vdata ??= ReadAllVData();
			var values = genericData?.GetFloatArray( "m_flHeroKillGoldShareFrac" );
			return values is { Length: > 0 and <= 12 } && values[0] == 1.25f && values.All( v => v is > 0 and <= 2 )
				? values : [];
		}
	}

	internal int DealerHealthPenalty()
	{
		lock ( _resolvedVData )
		{
			_vdata ??= ReadAllVData();
			if ( genericData?.GetArray( "m_nItemCorruptionPricePerTier" ) is not { Length: > 1 } prices ||
				prices[1] is not (int or long or uint or ulong or short or byte) || KVValue.ToInt64( prices[1] ) != 0 ) return 0;
			foreach ( var entry in genericData.GetObjects( "m_vecCorruptedPenaltyDefs" ) )
			{
				if ( entry.GetString( "m_strName" ) != "Health" || entry.GetFloat( "m_flRollWeight" ) <= 0 ) continue;
				foreach ( var effect in entry.GetObjects( "m_vecEffects" ) )
					if ( effect.GetString( "m_eModifierValue" ) == "MODIFIER_VALUE_HEALTH_MAX" &&
						effect.GetStringArray( "m_strBonusPerTier" ) is { Length: > 1 } amounts &&
						int.TryParse( amounts[1], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int delta ) &&
						delta is < 0 and >= -1000 ) return delta;
			}
			return 0;
		}
	}

	internal int ItemPrice( int tier )
	{
		lock ( _resolvedVData )
		{
			_vdata ??= ReadAllVData();
			if ( tier < 1 || genericData?.GetArray( "m_nItemPricePerTier" ) is not { } prices ||
				tier >= prices.Length || prices[tier] is not (int or long or uint or ulong or short or byte) ) return 0;
			long value = KVValue.ToInt64( prices[tier] );
			return value is > 0 and <= 1000000 ? (int)value : 0;
		}
	}
	private readonly Dictionary<string, KVObject> _resolvedVData = new( StringComparer.OrdinalIgnoreCase );

	private void ClearVData()
	{
		lock ( _resolvedVData )
		{
			_vdata = null;
			genericData = null;
			_resolvedVData.Clear();
		}
	}

	/// <summary>
	/// A VData entry by name, with what it inherits through <c>_base</c> merged in, or null. Entity subclasses
	/// live here: a <c>citadel_breakable_prop</c> names its kind in <c>subclass_name</c> and the model comes from VData.
	/// </summary>
	internal KVObject GetVData( string entryName )
	{
		if ( string.IsNullOrEmpty( entryName ) )
			return null;

		lock ( _resolvedVData )
		{
			_vdata ??= ReadAllVData();
			return Resolve( entryName, 0 );
		}
	}

	internal string FindNeutral( string model )
	{
		lock ( _resolvedVData )
		{
			_vdata ??= ReadAllVData();
			// The spawn menu has one entry per model. Map spawners use their own explicit subclass.
			foreach ( var suffix in new[] { "_normal", "_weak", "_strong" } )
				foreach ( var key in _vdata.Keys.Where( k => k.StartsWith( "neutral_", StringComparison.Ordinal ) &&
					k.EndsWith( suffix, StringComparison.Ordinal ) ).OrderBy( k => k, StringComparer.Ordinal ) )
					if ( string.Equals( Resolve( key, 0 )?.GetString( "m_sModelName" ), model, StringComparison.OrdinalIgnoreCase ) )
						return key;
			return null;
		}
	}

	private KVObject Resolve( string entryName, int depth )
	{
		if ( _resolvedVData.TryGetValue( entryName, out var cached ) )
			return cached;

		if ( depth > 16 || !_vdata.TryGetValue( entryName, out var entry ) )
			return null;

		var result = new KVObject();

		if ( entry.GetString( "_base" ) is { Length: > 0 } baseName && Resolve( baseName, depth + 1 ) is { } inherited )
		{
			foreach ( var key in inherited.Keys )
				result[key] = inherited[key];
		}

		foreach ( var key in entry.Keys )
			result[key] = entry[key];

		_resolvedVData[entryName] = result;
		return result;
	}

	/// <summary>
	/// Every entry of every scripts/*.vdata_c, earlier search paths winning.
	/// </summary>
	private Dictionary<string, KVObject> ReadAllVData()
	{
		var entries = new Dictionary<string, KVObject>( StringComparer.OrdinalIgnoreCase );

		foreach ( var path in _files.Keys.Where( x => x.StartsWith( "scripts/", StringComparison.OrdinalIgnoreCase ) && x.EndsWith( ".vdata_c", StringComparison.OrdinalIgnoreCase ) ).ToArray() )
		{
			try
			{
				if ( new ResourceFile( ReadFile( path ) ).ReadKeyValues( "DATA" ) is not { } data )
					continue;

				if ( path.Equals( "scripts/generic_data.vdata_c", StringComparison.OrdinalIgnoreCase ) ) genericData = data;
				foreach ( var key in data.Keys )
				{
					if ( data[key] is KVObject entry )
						entries.TryAdd( key, entry );
				}
			}
			catch ( Exception e ) when ( e is InvalidDataException or IOException or NotSupportedException )
			{
				Log.Trace( $"Couldn't read VData '{path}': {e.Message}" );
			}
		}

		return entries;
	}
}
