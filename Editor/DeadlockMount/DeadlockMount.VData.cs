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

	/// <summary>
	/// One entry of a tracked-stat table: the key the game names it by, its id, and how the value is made
	/// (<c>k_ePlayerTrackedStatImpl_Direct</c> read as-is, or <c>Expression</c>/aggregate over another key).
	/// </summary>
	internal sealed record TrackedStat( string Name, long Id, string Impl, string Individual, string Aggregate, string Expression );

	private readonly Dictionary<string, IReadOnlyList<TrackedStat>> _trackedStats = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// The game's tracked-stat table for one scope — <c>player</c>, <c>team</c> or <c>match</c> — in stat-id
	/// order. The post-game scoreboard and the accolade table both name these keys; reading the table is what
	/// lets the mount publish the game's own vocabulary instead of a second list that can drift from it.
	/// </summary>
	internal IReadOnlyList<TrackedStat> TrackedStats( string scope )
	{
		lock ( _trackedStats )
		{
			if ( _trackedStats.TryGetValue( scope, out var cached ) ) return cached;

			var stats = new List<TrackedStat>();
			foreach ( var path in new[] { $"stats/tracked_stats_{scope}.vdata_c", $"stats/tracked_stats_{scope}_staging.vdata_c" } )
			{
				if ( !_files.ContainsKey( path ) ) continue;
				try
				{
					if ( new ResourceFile( ReadFile( path ) ).ReadKeyValues( "DATA" ) is not { } data ) continue;
					int entries = 0;
					foreach ( var key in data.Keys )
					{
						if ( data[key] is not KVObject entry ) continue;
						entries++;
						var aggregate = entry.GetObject( "m_aggregateData" );
						stats.Add( new TrackedStat( key, entry.GetInt64( "m_unStatID" ), entry.GetString( "m_eStatImpl", "" ),
							aggregate?.GetString( "m_strIndividualStat", "" ), aggregate?.GetString( "m_eAggregate", "" ),
							entry.GetObject( "m_expressionData" )?.GetString( "strExpression", "" ) ) );
					}
					// The staging twins ship as empty headers in the build; naming them keeps the parse from
					// looking like a file the mount skipped.
					if ( entries == 0 ) Log.Info( $"Tracked stats '{path}' holds no entries." );
				}
				catch ( Exception e ) when ( e is InvalidDataException or IOException or NotSupportedException )
				{
					Log.Trace( $"Couldn't read tracked stats '{path}': {e.Message}" );
				}
			}

			stats.Sort( static ( a, b ) => a.Id.CompareTo( b.Id ) );
			_trackedStats[scope] = stats;
			return stats;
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
		lock ( _trackedStats ) _trackedStats.Clear();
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

	/// <summary>Every VData entry the mounted content holds, by name.</summary>
	internal string[] VDataNames()
	{
		lock ( _resolvedVData )
		{
			_vdata ??= ReadAllVData();
			return [.. _vdata.Keys];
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
				// A tagged-sound table's keys are animation tags and there is one table per unit, so published bare
				// they share one key space: "footstep" would answer with whichever unit's file was read first and
				// the other 53 would lose theirs. DeadlockTaggedSounds reads these by file; here every row stays
				// reachable under its own table instead of standing in for an entity entry.
				var prefix = TaggedSoundPrefix( path );
				foreach ( var key in data.Keys )
				{
					if ( data[key] is KVObject entry )
						entries.TryAdd( prefix + key, entry );
				}
			}
			catch ( Exception e ) when ( e is InvalidDataException or IOException or NotSupportedException )
			{
				Log.Trace( $"Couldn't read VData '{path}': {e.Message}" );
			}
		}

		return entries;
	}

	/// <summary>
	/// The prefix a tagged-sound table's rows are published under, empty for every other VData file:
	/// <c>scripts/tagged_sounds/abrams_anim_sounds.vdata_c</c> becomes <c>tagged_sounds/abrams/</c>.
	/// </summary>
	private static string TaggedSoundPrefix( string path )
	{
		const string directory = "scripts/tagged_sounds/";
		const string suffix = "_anim_sounds.vdata_c";
		if ( !path.StartsWith( directory, StringComparison.OrdinalIgnoreCase ) )
			return string.Empty;

		var name = path[directory.Length..];
		if ( name.EndsWith( suffix, StringComparison.OrdinalIgnoreCase ) )
			name = name[..^suffix.Length];
		return $"tagged_sounds/{name}/";
	}
}
