using System;

namespace Sandbox.Mounting.Deadlock;

internal static class BreakablePieces
{
	// Sandbox starts shaking the camera at mass * normal speed >= 1000.
	// Keep temporary chips below that even at a 2000 unit/s impact.
	internal static float BodyMass( string path, float mass, Func<string, bool> isPiece )
	{
		return isPiece( path ) ? (mass > 0 ? Math.Min( mass, .4f ) : .4f) : mass;
	}

	// The game lists a breakable's pieces as model references in its own compiled text. Accept the ones
	// that resolve inside the mounted archive, however the artist laid them out: the crates keep theirs
	// in a folder of their own, the pumpkins' smashed halves sit beside the model. Bounded at the eight
	// heaviest pieces a container lists, so several crates breaking together stay cheap.
	internal static List<string> Read( string modelPath, string text, Func<string, bool> fileExists )
	{
		var pieces = new List<string>();
		if ( text is not { Length: > 0 and <= 262144 } || !modelPath.EndsWith( ".vmdl", StringComparison.Ordinal ) )
			return pieces;

		foreach ( var raw in text.AsSpan().EnumerateLines() )
		{
			var line = raw.Trim().ToString();
			if ( !line.StartsWith( "model = resource:\"", StringComparison.Ordinal ) || !line.EndsWith( ".vmdl\"", StringComparison.Ordinal ) )
				continue;

			var path = line["model = resource:\"".Length..^1];
			if ( !path.StartsWith( "models/", StringComparison.Ordinal) || path.Contains( "..", StringComparison.Ordinal ) ||
				string.Equals( path, modelPath, StringComparison.OrdinalIgnoreCase ) )
				continue;

			if ( !pieces.Contains( path ) && fileExists( path + "_c" ) )
				pieces.Add( path );

			if ( pieces.Count == 8 )
				break;
		}
		return pieces;
	}
}
