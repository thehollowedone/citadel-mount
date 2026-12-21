using System;

namespace Sandbox.Mounting.Deadlock;

/// <summary>
/// Loads a compiled panorama vector graphic (vsvg_c) as an s&amp;box <see cref="Texture"/>. The document is
/// rasterized from the SVG the compiler keeps in the file, because the engine's texture path only takes the
/// compiled texture formats.
/// </summary>
internal sealed class VsvgLoader( string filePath ) : ResourceLoader<DeadlockMount>
{
	// An icon is authored at its own few dozen pixels; four times that keeps its edges clean when the HUD
	// draws it larger than authored, and <see cref="VsvgDocument.MaxSide"/> caps what a large frame costs.
	private const int Scale = 4;

	protected override object Load()
	{
		var document = VsvgDocument.Read( Host.ReadFile( filePath ) );
		foreach ( var unsupported in document.Unsupported )
			Log.Warning( $"Vector graphic {filePath}: the mount's reader cannot draw a <{unsupported}>, so that part of the file is left out." );

		var pixels = document.Rasterize( Scale, out var width, out var height );

		return Texture.Create( width, height, ImageFormat.RGBA8888 )
			.WithData( pixels )
			.WithName( Path )
			.Finish();
	}
}
