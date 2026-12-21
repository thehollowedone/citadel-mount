using System;
using System.Collections.Generic;
using System.IO;
using Deadlock;

namespace Sandbox.Mounting.Deadlock;

/// <summary>
/// Loads scripts/decalgroups.vdata_c as a <see cref="DeadlockDecalCatalog"/>: the game's decal groups, each option
/// resolved to the sheet cell it paints and the size and lifetime that cell carries. The group's material names the
/// sheet, the option's sequence name picks the cell in it, and the sheet's own float params give the numbers.
/// </summary>
internal sealed class DecalGroupsLoader : ResourceLoader<DeadlockMount>
{
	private const string GroupsPath = "scripts/decalgroups.vdata_c";

	protected override object Load()
	{
		if ( !Host.FileExists( GroupsPath ) )
		{
			Log.Warning( $"Decal groups: the game has no {GroupsPath}, so nothing leaves a decal." );
			return new DeadlockDecalCatalog();
		}

		var data = new ResourceFile( Host.ReadFile( GroupsPath ) ).ReadKeyValues( "DATA" )
			?? throw new InvalidDataException( "Decal groups have no DATA block." );

		var groups = new Dictionary<string, DeadlockDecalGroup>( StringComparer.OrdinalIgnoreCase );

		foreach ( var name in data.Keys )
		{
			if ( data[name] is not KVObject group )
				continue;

			var options = new List<DeadlockDecalOption>();
			foreach ( var option in group.GetObjects( "m_vecOptions" ) )
			{
				if ( ReadOption( name, option ) is { } read )
					options.Add( read );
			}

			if ( options.Count > 0 )
				groups[name] = new DeadlockDecalGroup { Options = options.ToArray() };
		}

		return new DeadlockDecalCatalog { Groups = groups };
	}

	/// <summary>
	/// One option of a group: its sheet cell's texture, the sequence's position in that sheet, and the scale,
	/// variation and fade the sheet gives the sequence. An option the game's own data can't fill in is named in one
	/// line and left out, so nothing else stands in for it.
	/// </summary>
	private DeadlockDecalOption ReadOption( string group, KVObject option )
	{
		var material = option.GetString( "m_hMaterial" ) ?? "";
		var sequence = option.GetString( "m_sSequenceName" ) ?? "";

		if ( material.Length == 0 || sequence.Length == 0 )
			return Drop( group, sequence, "names no material or sequence" );

		var materialPath = material.EndsWith( "_c" ) ? material[..^2] : material;
		if ( !Host.FileExists( materialPath + "_c" ) )
			return Drop( group, sequence, $"has no {materialPath}" );

		if ( new CompiledMaterial( Host.ReadFile( materialPath + "_c" ) ).GetTexture( "g_tColor" ) is not { Length: > 0 } sheetPath )
			return Drop( group, sequence, "has a material with no colour sheet" );

		var sheet = Host.ReadTextureSheet( sheetPath );
		var index = sheet is null ? -1 : Array.FindIndex( sheet.Sequences,
			x => string.Equals( x.Name, sequence, StringComparison.OrdinalIgnoreCase ) );
		if ( index < 0 )
			return Drop( group, sequence, $"is not a sequence of {sheetPath}" );

		var cell = sheet.Sequences[index];
		var color = Host.LoadTexture( sheetPath );
		if ( color is null || color.SequenceCount <= index )
			return Drop( group, sequence, $"paints {sheetPath}, which carries no sequence {index}" );

		if ( !cell.FloatParams.TryGetValue( "decalScale", out var scale ) || !float.IsFinite( scale ) || scale <= 0 )
			return Drop( group, sequence, "carries no decalScale in its sheet sequence" );

		if ( !cell.FloatParams.TryGetValue( "decalStartFadeTime", out var startFade ) ||
			!cell.FloatParams.TryGetValue( "decalFadeDuration", out var fadeDuration ) )
			return Drop( group, sequence, "carries no decalStartFadeTime and decalFadeDuration in its sheet sequence" );

		return new DeadlockDecalOption
		{
			// Width and height of 1 keep the decal's own world size on the component, which stays per hit.
			Definition = new DecalDefinition { ColorTexture = color, Width = 1, Height = 1 },
			SequenceId = (uint)index,
			Scale = scale,
			Variation = cell.FloatParams.GetValueOrDefault( "decalScaleVariation" ),
			StartFadeTime = startFade,
			FadeDuration = fadeDuration,
			Weight = option.GetFloat( "m_flProbability", 1 ),
			GravityAligned = option.GetBool( "m_bEnableAngleBetweenNormalAndGravityRange", true ),
		};
	}

	private static DeadlockDecalOption Drop( string group, string sequence, string reason )
	{
		Log.Warning( $"Decal group '{group}' option '{sequence}' {reason}, so the mount leaves it out." );
		return null;
	}
}
