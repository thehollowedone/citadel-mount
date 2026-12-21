using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Sandbox.Mounting.Deadlock;

/// <summary>What one surface property's entry says a bullet landing on it produces.</summary>
internal readonly record struct SurfaceImpact( string Effect, string Decal );

/// <summary>What one surface property resolves to once its inheritance chain has been walked.</summary>
internal sealed record SurfaceResponse( string Name, string Material, string[] Footsteps, float FootstepDb,
	string Effect, string Decal );

/// <summary>
/// The game's surface property tables, keyed by surface property name. <c>surfaceproperties_game.txt</c> gives each
/// surface the sound-stack material it stands on; <c>surfaceproperties_impact_effects.txt</c> gives the effect and
/// decal group a bullet on it leaves; <c>surfaceproperties/surfaceproperties.vsurf</c> holds the names and the
/// surface each one inherits from, so a property that names neither takes its parent's.
/// </summary>
internal static class SurfaceProperties
{
	internal const string GamePath = "scripts/surfaceproperties_game.txt";
	internal const string ImpactPath = "scripts/surfaceproperties_impact_effects.txt";
	internal const string DefinitionsPath = "surfaceproperties/surfaceproperties.vsurf_c";

	/// <summary>The type the sound event declares when it resolves a surface to its material's samples.</summary>
	internal const string FootstepType = "citadel_footsteps";

	/// <summary>What such an event names one material's samples with.</summary>
	internal const string FootstepPrefix = "vsnd_files_footstep_";

	/// <summary>What the footstep type's sound stack names one material's level with.</summary>
	internal const string FootstepLevelPrefix = "footstep_";

	/// <summary>The tail of such a level key.</summary>
	internal const string FootstepLevelSuffix = "_vol_offset_db";

	// A surface property inherits a few levels at most; this only guards against a chain that loops.
	private const int MaxInheritanceDepth = 8;

	/// <summary>Each surface property's sound-stack material (<c>soundstackmaterial</c>), by name.</summary>
	internal static Dictionary<string, string> ReadMaterials( string text )
	{
		var result = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );

		foreach ( var entry in Entries( text ) )
			if ( entry.GetString( "surfacePropertyName" ) is { Length: > 0 } name &&
				entry.GetString( "soundstackmaterial" ) is { Length: > 0 } material )
				result[name] = material;

		return result;
	}

	/// <summary>Each surface property's bullet impact, by name: the effect it spawns and the decal group it marks.</summary>
	internal static Dictionary<string, SurfaceImpact> ReadImpacts( string text )
	{
		var result = new Dictionary<string, SurfaceImpact>( StringComparer.OrdinalIgnoreCase );

		foreach ( var entry in Entries( text ) )
			if ( entry.GetString( "surfacePropertyName" ) is { Length: > 0 } name )
				result[name] = new SurfaceImpact( entry.GetString( "effect" ), entry.GetString( "impactDecalName" ) );

		return result;
	}

	/// <summary>Each surface property's inherited surface, by name.</summary>
	internal static Dictionary<string, string> ReadBases( byte[] data )
	{
		var properties = new ResourceFile( data ).ReadKeyValues( "DATA" )
			?? throw new InvalidDataException( "Surface properties have no DATA block." );

		var byHash = new Dictionary<uint, string>();
		var bases = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		var entries = new List<KVObject>();

		foreach ( var entry in properties.GetObjects( "SurfacePropertiesList" ) )
		{
			var name = entry.GetString( "surfacePropertyName" ) ?? "";
			if ( name.Length == 0 )
				continue;

			byHash.TryAdd( unchecked((uint)entry.GetInt64( "m_nameHash" )), name );
			entries.Add( entry );
			bases[name] = "";
		}

		foreach ( var entry in entries )
		{
			var name = entry.GetString( "surfacePropertyName" )!;
			if ( byHash.GetValueOrDefault( unchecked((uint)entry.GetInt64( "m_baseNameHash" )) ) is { } parent &&
				!parent.Equals( name, StringComparison.OrdinalIgnoreCase ) )
				bases[name] = parent;
		}

		return bases;
	}

	/// <summary>
	/// The footstep surface layer out of the sound events: the event whose type resolves a surface to its material's
	/// samples, and each material's samples in the order that event holds them.
	/// </summary>
	internal static (string Event, Dictionary<string, string[]> Samples) ReadFootstepSamples(
		IEnumerable<KeyValuePair<string, KVObject>> events )
	{
		var samples = new Dictionary<string, string[]>( StringComparer.OrdinalIgnoreCase );
		string eventName = null;

		foreach ( var (name, definition) in events )
		{
			if ( !string.Equals( definition.GetString( "type" ), FootstepType, StringComparison.OrdinalIgnoreCase ) )
				continue;

			eventName ??= name;

			foreach ( var key in definition.Keys )
			{
				if ( !key.StartsWith( FootstepPrefix, StringComparison.OrdinalIgnoreCase ) )
					continue;

				var paths = definition[key] switch
				{
					string path => [path],
					object[] list => list.OfType<string>().ToArray(),
					_ => [],
				};

				if ( paths.Length > 0 )
					samples[key[FootstepPrefix.Length..]] = paths;
			}
		}

		return (eventName, samples);
	}

	/// <summary>
	/// The footstep type's sound stack, which sets each material's level above the event's own
	/// (<c>footstep_&lt;material&gt;_vol_offset_db</c>).
	/// </summary>
	internal static Dictionary<string, float> ReadFootstepLevels( KVObject stack )
	{
		var levels = new Dictionary<string, float>( StringComparer.OrdinalIgnoreCase );

		// The stack keeps its operator graph under the name of the type it defines.
		var graph = stack?.GetObject( FootstepType ) ?? stack;

		foreach ( var op in graph?.GetObjects( "operators" ) ?? [] )
		{
			if ( op.GetObject( "operator_variables" ) is not { } variables )
				continue;

			foreach ( var key in variables.Keys )
			{
				if ( !key.StartsWith( FootstepLevelPrefix, StringComparison.OrdinalIgnoreCase ) ||
					!key.EndsWith( FootstepLevelSuffix, StringComparison.OrdinalIgnoreCase ) )
					continue;

				if ( variables[key] is not KVObject variable )
					continue;

				var level = Number( variable["value"] );
				if ( float.IsFinite( level ) )
					levels[key[FootstepLevelPrefix.Length..^FootstepLevelSuffix.Length]] = Math.Clamp( level, -60, 12 );
			}
		}

		return levels;
	}

	/// <summary>
	/// Every surface property's response, each field taken from the property or the nearest surface it inherits.
	/// A surface that names no material stands on the default one, and one whose material ships no samples gets an
	/// empty list rather than another material's samples.
	/// </summary>
	internal static Dictionary<string, SurfaceResponse> Resolve( Dictionary<string, string> bases,
		Dictionary<string, string> materials, Dictionary<string, SurfaceImpact> impacts,
		Dictionary<string, string[]> samples, Dictionary<string, float> levels )
	{
		var names = new SortedSet<string>( StringComparer.OrdinalIgnoreCase );
		names.UnionWith( bases.Keys );
		names.UnionWith( materials.Keys );
		names.UnionWith( impacts.Keys );

		var result = new Dictionary<string, SurfaceResponse>( StringComparer.OrdinalIgnoreCase );
		foreach ( var name in names )
		{
			var material = Inherit( name, bases, materials, x => x ) ?? "default";
			result[name] = new SurfaceResponse( name, material, samples.GetValueOrDefault( material, [] ),
				levels.GetValueOrDefault( material ), Inherit( name, bases, impacts, x => x.Effect ),
				Inherit( name, bases, impacts, x => x.Decal ) );
		}

		return result;
	}

	private static string Inherit<T>( string name, Dictionary<string, string> bases, Dictionary<string, T> values, Func<T, string> field )
	{
		for ( var depth = 0; depth < MaxInheritanceDepth && !string.IsNullOrEmpty( name ); depth++ )
		{
			if ( values.TryGetValue( name, out var value ) && field( value ) is { Length: > 0 } named )
				return named;

			if ( !bases.TryGetValue( name, out name ) )
				break;
		}

		return null;
	}

	/// <summary>A level the stack writes as text, or NaN when the value is not a number at all.</summary>
	private static float Number( object value ) => value switch
	{
		string text => float.TryParse( text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed ) ? parsed : float.NaN,
		bool flag => flag ? 1 : 0,
		IConvertible convertible => convertible.ToSingle( CultureInfo.InvariantCulture ),
		_ => float.NaN,
	};

	private static IEnumerable<KVObject> Entries( string text )
		=> KV3TextReader.Read( text ).GetObjects( "SurfacePropertiesList" );
}
