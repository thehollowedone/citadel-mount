using System;
using System.IO;
using System.Text.RegularExpressions;

namespace Sandbox.Mounting.Deadlock;

/// <summary>
/// A neutral camp unit the spawn menu can build: the VData entry the game fields it with, the model it
/// shows, the game's own name for it, and the scale the game gives that tier.
/// </summary>
internal sealed record MountedNeutral( string Key, string Slug, string Title, string ModelPath, float Scale );

public sealed partial class DeadlockMount
{
	private List<MountedNeutral> _neutrals;

	/// <summary>
	/// Every neutral camp unit in the game's data, one entry per distinct model and scale. The generic
	/// <c>neutral_trooper_*</c> templates share their model and scale with a family's own entry, so they
	/// dedupe into it; a camp naming a template still resolves through <see cref="FindNeutralSlug"/>.
	/// Read once, when first asked for.
	/// </summary>
	internal IReadOnlyList<MountedNeutral> Neutrals()
	{
		lock ( _files )
		{
			if ( _neutrals is not null )
				return _neutrals;
		}

		var neutrals = new List<MountedNeutral>();
		var titles = ReadNeutralTitles();

		try
		{
			var listed = new HashSet<(string Model, string Scale)>();

			foreach ( var key in NeutralKeys().Order( StringComparer.Ordinal ) )
			{
				if ( GetVData( key ) is not { } unit || unit.GetString( "m_sModelName" ) is not { Length: > 0 } model )
					continue;

				var scale = Math.Clamp( unit.GetFloat( "m_flModelScale", 1 ), 0.1f, 4f );
				if ( !FileExists( model + "_c" ) || !listed.Add( (CompiledWorld.NormalizePath( model ), scale.ToString( "0.###" )) ) )
					continue;

				var family = key["neutral_".Length..];
				family = family[..family.LastIndexOf( '_' )];

				// The game's per-tier name lives on the localization token the VData entry points at.
				var token = unit.GetString( "m_sLocUnitName" );
				var title = token is { Length: > 1 } ? titles.GetValueOrDefault( token.TrimStart( '#' ) ) : null;
				neutrals.Add( new MountedNeutral( key, key, title ?? family, model, scale ) );
			}
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
		{
			Log.Warning( $"Couldn't list Deadlock's neutral units for the spawn menu: {e.Message}" );
		}

		// The game gives several zone variants one name ("Gutter Ghoul II" covers four models); call
		// the model out when a name would otherwise list two or more prefabs that only icons tell apart.
		foreach ( var shared in neutrals.GroupBy( x => x.Title, StringComparer.OrdinalIgnoreCase ).Where( x => x.Count() > 1 ) )
			foreach ( var unit in shared )
			{
				var family = unit.Key["neutral_".Length..];
				family = family[..family.LastIndexOf( '_' )];
				var words = family.Split( '_' ).Select( w => $"{char.ToUpperInvariant( w[0] )}{w[1..]}" );
				var title = $"{unit.Title} ({string.Join( ' ', words )})";
				neutrals[neutrals.IndexOf( unit )] = unit with { Title = title };
			}

		lock ( _files )
		{
			_neutrals ??= neutrals;
			return _neutrals;
		}
	}

	/// <summary>
	/// The camp units: every tiered <c>neutral_*</c> entry. The untiered ones are map machinery
	/// (Sinner's Sacrifice) or templates the tiers inherit.
	/// </summary>
	private IEnumerable<string> NeutralKeys()
	{
		lock ( _resolvedVData )
		{
			_vdata ??= ReadAllVData();
			return _vdata.Keys.Where( x => x.StartsWith( "neutral_", StringComparison.Ordinal ) &&
				(x.EndsWith( "_weak", StringComparison.Ordinal ) || x.EndsWith( "_normal", StringComparison.Ordinal ) ||
					x.EndsWith( "_strong", StringComparison.Ordinal )) ).ToArray();
		}
	}

	/// <summary>
	/// The prefab slug that spawns a camp unit, by the VData key a camp names, falling back to the model
	/// and scale the key resolves to. Null when the mount has no such unit.
	/// </summary>
	internal string FindNeutralSlug( string key, string model, float scale )
	{
		var units = Neutrals();
		if ( key is not null )
			foreach ( var unit in units )
				if ( string.Equals( unit.Key, key, StringComparison.OrdinalIgnoreCase ) )
					return unit.Slug;

		if ( string.IsNullOrEmpty( model ) )
			return null;

		model = CompiledWorld.NormalizePath( model );
		var scaled = scale.ToString( "0.###" );
		foreach ( var unit in units )
			if ( string.Equals( unit.ModelPath, model, StringComparison.OrdinalIgnoreCase ) &&
				unit.Scale.ToString( "0.###" ) == scaled )
				return unit.Slug;

		foreach ( var unit in units )
			if ( string.Equals( unit.ModelPath, model, StringComparison.OrdinalIgnoreCase ) )
				return unit.Slug;

		return null;
	}

	/// <summary>
	/// The neutral units' names as the game shows them, by VData name, from the loose English
	/// localization beside the VPKs.
	/// </summary>
	private Dictionary<string, string> ReadNeutralTitles()
	{
		var titles = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		const string path = "game/citadel/resource/localization/citadel_main/citadel_main_english.txt";

		if ( _steamFiles?.FileExists( path ) != true )
			return titles;

		foreach ( Match match in Regex.Matches( _steamFiles.ReadAllText( path ), "\"(neutral_[A-Za-z0-9_]+)\"\\s+\"([^\"]*)\"" ) )
			titles.TryAdd( match.Groups[1].Value, match.Groups[2].Value );

		return titles;
	}
}
