using System;

namespace Sandbox.Mounting.Deadlock;

internal static class BreakablePieces
{
	// Sandbox starts shaking the camera at mass * normal speed >= 1000.
	// Keep temporary chips below that even at a 2000 unit/s impact.
	internal static float BodyMass( string path, float mass, Func<string, bool> supports )
	{
		var split = path.LastIndexOf( "/piece", StringComparison.Ordinal );
		if ( split < 1 || !path.EndsWith( ".vmdl", StringComparison.Ordinal ) || path.Length < split + 11
			|| path.Length > split + 18 || path.AsSpan( split + 6, path.Length - split - 11 ).ContainsAnyExcept( "0123456789_" )
			|| !supports( path[..split] + ".vmdl" ) )
			return mass;

		return mass > 0 ? Math.Min( mass, .4f ) : .4f;
	}

	// The supported vmdlkeys4 files use zero-offset pieces in a subdirectory named after the model.
	// Only accept those local files. Do not follow arbitrary resource references embedded in model text.
	internal static List<string> Read( string modelPath, string text, Func<string, bool> fileExists )
	{
		var pieces = new List<string>();
		if ( text is not { Length: > 0 and <= 262144 } || !modelPath.EndsWith( ".vmdl", StringComparison.Ordinal ) )
			return pieces;

		var prefix = modelPath[..^5] + "/piece";
		const string field = "model = resource:\"";
		foreach ( var raw in text.AsSpan().EnumerateLines() )
		{
			var line = raw.Trim();
			if ( !line.StartsWith( field, StringComparison.Ordinal ) || !line.EndsWith( ".vmdl\"", StringComparison.Ordinal ) )
				continue;

			var path = line[field.Length..^1];
			if ( !path.StartsWith( prefix, StringComparison.Ordinal ) || path.Length > prefix.Length + 12
				|| path[prefix.Length..^5].ContainsAnyExcept( "0123456789_" ) )
				continue;

			var piece = path.ToString();
			if ( !pieces.Contains( piece ) && fileExists( piece + "_c" ) )
				pieces.Add( piece );

			// Some containers list 36 rigid bodies. Bound bursts when several crates break together.
			if ( pieces.Count == 8 )
				break;
		}
		return pieces;
	}
}
