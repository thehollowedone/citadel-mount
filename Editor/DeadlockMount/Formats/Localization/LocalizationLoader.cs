using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Deadlock;

namespace Sandbox.Mounting.Deadlock;

/// <summary>
/// Loads one of the game's loose localisation tables as a <see cref="DeadlockLocalization"/>, at
/// <c>mount://citadel/localization/&lt;group&gt;</c>: the table's token text, straight out of the file the game
/// ships beside its VPKs.
/// </summary>
internal sealed class LocalizationLoader( string group ) : ResourceLoader<DeadlockMount>
{
	protected override object Load()
	{
		var path = DeadlockMount.LocalizationPath( group );
		var tokens = LocalizationTable.Read( Host.ReadLoose( path ) ).Tokens;

		var table = new Dictionary<string, string>( tokens.Count, StringComparer.Ordinal );
		foreach ( var (token, text) in tokens )
			table[token] = text;

		return new DeadlockLocalization { Tokens = table };
	}
}

public sealed partial class DeadlockMount
{
	/// <summary>Where the game keeps its loose localisation groups.</summary>
	internal const string LocalizationDirectory = "game/citadel/resource/localization";

	/// <summary>One group's English table, e.g. <c>…/localization/citadel_main/citadel_main_english.txt</c>.</summary>
	internal static string LocalizationPath( string group ) => $"{LocalizationDirectory}/{group}/{group}_english.txt";

	/// <summary>
	/// The groups the install ships an English table for, by directory name. The localisation is loose, not in a
	/// VPK, so the install's filesystem is the only index of it.
	/// </summary>
	internal IReadOnlyList<string> LocalizationGroups()
	{
		var groups = new List<string>();
		if ( _steamFiles?.DirectoryExists( LocalizationDirectory ) != true )
			return groups;

		foreach ( var file in _steamFiles.FindFile( LocalizationDirectory, "*_english.txt", true ) )
		{
			var group = Path.GetFileName( Path.GetDirectoryName( file.Replace( '\\', '/' ).Replace( '/', Path.DirectorySeparatorChar ) ) );
			if ( group is { Length: > 0 } && !groups.Any( known => string.Equals( known, group, StringComparison.OrdinalIgnoreCase ) ) )
				groups.Add( group );
		}

		return groups;
	}

	/// <summary>A loose file from the install, e.g. one of the localisation tables: the files beside the VPKs.</summary>
	internal byte[] ReadLoose( string path ) => _steamFiles is not null && _steamFiles.FileExists( path )
		? _steamFiles.ReadAllBytes( path ).ToArray()
		: throw new FileNotFoundException( $"'{path}' is not in the installed game's loose files.", path );
}
