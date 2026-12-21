using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Sandbox.Mounting.Deadlock;

/// <summary>
/// Compiles a scene thumbnail PNG into the compiled texture the map picker reads.
/// </summary>
/// <remarks>
/// The picker asks for <c>thumb:mount://&lt;ident&gt;/&lt;scene&gt;</c>. Sandbox.TextureLoader.ThumbLoader fixes that
/// path, cuts the mount prefix, hashes the rest (MD5, first 16 hex characters) and loads
/// <c>BaseGameMount.ThumbsFileSystem/&lt;hash&gt;.vtex_c</c>, which is <c>Mounts/&lt;ident&gt;/thumbs/&lt;hash&gt;.vtex_c</c>
/// in the mount's folder. So each scene needs a compiled texture under a name derived from its own path, not a PNG.
/// <para>
/// The output is the smallest texture the engine's reader (Borealis.Source2.Materials.TextureFile) accepts: a resource
/// header, one DATA block holding a VTEX v1 header, and the PNG itself after the block. A PNG texture is one
/// RGBA8888 mip, decoded on load, which is what <c>format = PNG_RGBA8888</c> means to it; the extra data table is
/// empty because nothing in it applies.
/// </para>
/// </remarks>
internal static class Program
{
	// ResourceFile: a 16 byte resource header, then a table of blocks, then the blocks. The header's first field is
	// where the resource's own data starts, which for a PNG texture is where the image file begins.
	private const int ResourceHeaderBytes = 16;
	private const int BlockEntryBytes = 12;
	private const int TextureHeaderBytes = 40;
	private const ushort ResourceHeaderVersion = 12;
	private const ushort ResourceVersion = 1;

	private static int Main( string[] args )
	{
		if ( args.Length != 4 || !args[0].Equals( "compile", StringComparison.OrdinalIgnoreCase ) )
		{
			Console.Error.WriteLine( "usage: Thumbs compile <png folder> <output folder> <mount ident>" );
			return 2;
		}

		var source = Path.GetFullPath( args[1] );
		var output = Path.GetFullPath( args[2] );
		var ident = args[3];

		if ( !Directory.Exists( source ) )
		{
			Console.Error.WriteLine( $"No thumbnail folder at '{source}'." );
			return 1;
		}

		// maps/dl_midtown.scene.png is the thumbnail of the scene the mount registers as maps/dl_midtown.
		var pngs = Directory.GetFiles( source, "*.png", SearchOption.AllDirectories ).Order( StringComparer.Ordinal ).ToArray();

		if ( pngs.Length == 0 )
		{
			Console.Error.WriteLine( $"No PNGs in '{source}'." );
			return 1;
		}

		Directory.CreateDirectory( output );

		var failed = false;

		foreach ( var png in pngs )
		{
			var resourcePath = ResourcePath( source, png );
			var mountPath = $"mount://{ident}/{resourcePath}";
			var name = ThumbnailName( mountPath, ident );
			var image = File.ReadAllBytes( png );

			try
			{
				var (width, height) = ReadImageSize( image, png );
				var compiled = Build( image, width, height );

				if ( !Verify( compiled, image, width, height, out var result ) )
				{
					Console.Error.WriteLine( $"{png}: {result}" );
					failed = true;
					continue;
				}

				File.WriteAllBytes( Path.Combine( output, name ), compiled );

				// The loader is asked by the resource loader's Path, which the engine spells without the type's own
				// extension, so the same picture is shipped under the extension-less hash too: one of the two is the
				// name the picker actually asks for, and a spare copy costs nothing.
				var bare = resourcePath.EndsWith( ".scene", StringComparison.OrdinalIgnoreCase ) ? resourcePath[..^".scene".Length] : null;
				if ( bare is not null )
				{
					var bareName = ThumbnailName( $"mount://{ident}/{bare}", ident );
					File.WriteAllBytes( Path.Combine( output, bareName ), compiled );
				}

				Console.WriteLine( $"{resourcePath,-26} {name} {compiled.Length,8} B  {width}x{height}  {result}" );
			}
			catch ( Exception e ) when ( e is InvalidDataException or IOException or OverflowException )
			{
				Console.Error.WriteLine( $"{png}: {e.Message}" );
				failed = true;
			}
		}

		return failed ? 1 : 0;
	}

	/// <summary>
	/// The path the mount registers for the scene, which the hash covers: the PNG's name inside the thumbnail folder
	/// without the image extension, e.g. <c>maps/dl_hideout.scene</c>.
	/// </summary>
	private static string ResourcePath( string source, string png )
	{
		var relative = Path.GetRelativePath( source, png ).Replace( '\\', '/' );

		if ( !relative.EndsWith( ".png", StringComparison.OrdinalIgnoreCase ) )
			throw new InvalidDataException( $"'{png}' is not a PNG." );

		return relative[..^".png".Length];
	}

	/// <summary>
	/// The file name ThumbLoader.GetShippedThumbnailPath derives for a resource path: the path inside the mount,
	/// lowercased, hashed with MD5, its first 16 hex characters and <c>.vtex_c</c>.
	/// </summary>
	private static string ThumbnailName( string mountPath, string ident )
	{
		// Resource.FixPath lowercases and normalizes separators before the engine's arithmetic runs; it also drops a
		// trailing "_c", which no scene path has.
		var path = mountPath.Replace( '\\', '/' ).ToLowerInvariant().TrimStart( '/' );

		if ( path.EndsWith( "_c", StringComparison.Ordinal ) )
			path = path[..^2];

		var prefix = $"mount://{ident}/";

		// The engine cuts it with Substring(9 + ident.Length): "mount://" is eight characters and the separator one.
		if ( !path.StartsWith( prefix, StringComparison.Ordinal ) || prefix.Length != 9 + ident.Length )
			throw new InvalidDataException( $"'{path}' is not in {prefix}." );

		var inside = path[prefix.Length..];
		var hash = MD5.HashData( Encoding.UTF8.GetBytes( inside ) );

		return Convert.ToHexString( hash )[..16].ToLowerInvariant() + ".vtex_c";
	}

	/// <summary>
	/// A thumbnail's width and height, read from the PNG header the engine's decoder also reads.
	/// </summary>
	private static (int Width, int Height) ReadImageSize( byte[] image, string png )
	{
		ReadOnlySpan<byte> signature = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];

		if ( image.Length < 33 || !image.AsSpan( 0, 8 ).SequenceEqual( signature ) )
			throw new InvalidDataException( $"'{png}' is not a PNG." );

		if ( BinaryPrimitives.ReadUInt32BigEndian( image.AsSpan( 8 ) ) != 13 || !image.AsSpan( 12, 4 ).SequenceEqual( "IHDR"u8 ) )
			throw new InvalidDataException( $"'{png}' has no PNG header chunk." );

		var width = (int)BinaryPrimitives.ReadUInt32BigEndian( image.AsSpan( 16 ) );
		var height = (int)BinaryPrimitives.ReadUInt32BigEndian( image.AsSpan( 20 ) );

		// A texture header stores both as 16 bits.
		if ( width is <= 0 or > ushort.MaxValue || height is <= 0 or > ushort.MaxValue )
			throw new InvalidDataException( $"'{png}' is {width}x{height}, which a texture header can't hold." );

		return (width, height);
	}

	/// <summary>
	/// The compiled texture: the resource header and its one block entry, the VTEX v1 header, then the PNG as shipped.
	/// </summary>
	private static byte[] Build( byte[] image, int width, int height )
	{
		var blockOffset = ResourceHeaderBytes + BlockEntryBytes;
		var imageOffset = blockOffset + TextureHeaderBytes;
		var file = new byte[checked( imageOffset + image.Length )];

		// Resource header: the offset the resource's own data starts at, the header version, the resource version,
		// and the block table's offset (from its own field) and length.
		BinaryPrimitives.WriteUInt32LittleEndian( file, (uint)imageOffset );
		BinaryPrimitives.WriteUInt16LittleEndian( file.AsSpan( 4 ), ResourceHeaderVersion );
		BinaryPrimitives.WriteUInt16LittleEndian( file.AsSpan( 6 ), ResourceVersion );
		BinaryPrimitives.WriteUInt32LittleEndian( file.AsSpan( 8 ), (uint)(ResourceHeaderBytes - 8) );
		BinaryPrimitives.WriteUInt32LittleEndian( file.AsSpan( 12 ), 1 );

		// The DATA block: its type, its offset (from its own field) and its length, the header alone.
		"DATA"u8.CopyTo( file.AsSpan( ResourceHeaderBytes ) );
		BinaryPrimitives.WriteUInt32LittleEndian( file.AsSpan( ResourceHeaderBytes + 4 ), (uint)(blockOffset - (ResourceHeaderBytes + 4)) );
		BinaryPrimitives.WriteUInt32LittleEndian( file.AsSpan( ResourceHeaderBytes + 8 ), TextureHeaderBytes );

		var header = file.AsSpan( blockOffset, TextureHeaderBytes );
		BinaryPrimitives.WriteUInt16LittleEndian( header, 1 );
		BinaryPrimitives.WriteUInt16LittleEndian( header[2..], 0 );
		for ( var i = 0; i < 4; i++ )
			BinaryPrimitives.WriteSingleLittleEndian( header[(4 + i * 4)..], 1f );
		BinaryPrimitives.WriteUInt16LittleEndian( header[20..], (ushort)width );
		BinaryPrimitives.WriteUInt16LittleEndian( header[22..], (ushort)height );
		BinaryPrimitives.WriteUInt16LittleEndian( header[24..], 1 );
		header[26] = (byte)VTexFormat.PNG_RGBA8888;
		header[27] = 1;

		image.CopyTo( file.AsSpan( imageOffset ) );

		return file;
	}

	/// <summary>
	/// Reads the texture back with the mount's own parser and checks it says what the picker needs: one PNG mip of the
	/// PNG's size, whose payload is the PNG byte for byte.
	/// </summary>
	private static bool Verify( byte[] compiled, byte[] image, int width, int height, out string result )
	{
		var texture = new CompiledTexture( compiled );

		if ( texture.Format != VTexFormat.PNG_RGBA8888 )
			return Fail( $"format {texture.Format}, not PNG_RGBA8888", out result );

		if ( texture.Width != width || texture.Height != height || texture.DisplayWidth != width || texture.DisplayHeight != height )
			return Fail( $"size {texture.DisplayWidth}x{texture.DisplayHeight}, not {width}x{height}", out result );

		if ( texture.MipCount != 1 || !texture.IsRawImage )
			return Fail( $"{texture.MipCount} mips, raw image {texture.IsRawImage}", out result );

		if ( !texture.ReadRawImage().AsSpan().SequenceEqual( image ) )
			return Fail( "the embedded image differs from the PNG", out result );

		result = $"{texture.Format}, {texture.MipCount} mip, reads back identical";
		return true;
	}

	private static bool Fail( string reason, out string result )
	{
		result = reason;
		return false;
	}
}
