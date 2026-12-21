using System;
using System.Collections.Generic;
using System.IO;

namespace Sandbox.Mounting.Deadlock;

/// <summary>
/// Which Deadlock build the mounted content came from, so a support report can name it.
/// </summary>
public sealed partial class DeadlockMount
{
	private const string SteamInfoPath = "game/citadel/steam.inf";
	private const string MainArchivePath = "game/citadel/pak01_dir.vpk";

	/// <summary>
	/// Deadlock's client version, source revision and build date, from <c>game/citadel/steam.inf</c>. The main VPK's
	/// size stands in for it when that file is missing, and "unknown" when neither can be read.
	/// </summary>
	internal string GameBuild { get; private set; } = "unknown";

	private void ReadGameBuild()
	{
		GameBuild = ReadSteamInfo() ?? ReadArchiveSize() ?? "unknown";
	}

	private string ReadSteamInfo()
	{
		try
		{
			if ( _steamFiles is null || !_steamFiles.FileExists( SteamInfoPath ) )
				return null;

			using var stream = _steamFiles.OpenRead( SteamInfoPath, FileMode.Open );
			using var reader = new StreamReader( stream );
			string client = null, revision = null, date = null;

			while ( reader.ReadLine() is { } line )
			{
				var separator = line.IndexOf( '=' );
				if ( separator <= 0 )
					continue;

				var key = line[..separator].Trim();
				var value = line[(separator + 1)..].Trim();
				if ( key.Equals( "ClientVersion", StringComparison.OrdinalIgnoreCase ) ) client = value;
				else if ( key.Equals( "SourceRevision", StringComparison.OrdinalIgnoreCase ) ) revision = value;
				else if ( key.Equals( "VersionDate", StringComparison.OrdinalIgnoreCase ) ) date = value;
			}

			var parts = new List<string>();
			if ( !string.IsNullOrEmpty( client ) ) parts.Add( $"client {client}" );
			if ( !string.IsNullOrEmpty( revision ) ) parts.Add( $"source revision {revision}" );
			if ( !string.IsNullOrEmpty( date ) ) parts.Add( date );
			return parts.Count > 0 ? string.Join( ", ", parts ) : null;
		}
		catch ( Exception e ) when ( e is IOException or UnauthorizedAccessException or InvalidDataException )
		{
			Log.Warning( $"Couldn't read '{SteamInfoPath}': {e.Message}" );
			return null;
		}
	}

	private string ReadArchiveSize()
	{
		try
		{
			if ( _steamFiles is null || !_steamFiles.FileExists( MainArchivePath ) )
				return null;

			using var stream = _steamFiles.OpenRead( MainArchivePath, FileMode.Open );
			return $"{MainArchivePath}, {stream.Length} bytes";
		}
		catch ( Exception e ) when ( e is IOException or UnauthorizedAccessException )
		{
			Log.Warning( $"Couldn't read '{MainArchivePath}': {e.Message}" );
			return null;
		}
	}
}
