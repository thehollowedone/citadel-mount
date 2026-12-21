using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Threading;

namespace Sandbox.Mounting.Deadlock;

/// <summary>
/// A Valve Pak (VPK) directory and the archive chunks it indexes. Reads to each archive stream
/// are serialized so concurrent loaders can seek safely.
/// </summary>
internal sealed class VpkArchive : IDisposable
{
	private const uint Signature = 0x55AA1234;
	private const ushort EmbeddedArchiveIndex = 0x7FFF;

	private static readonly uint[] Crc32Table = BuildCrc32Table();

	private readonly record struct Entry( uint Crc, ushort ArchiveIndex, uint Offset, uint Length, int PreloadOffset, ushort PreloadLength );

	private readonly string _archivePathPrefix;
	private readonly Func<string, Stream> _openRead;
	private readonly byte[] _tree;
	private readonly long _embeddedDataOffset;
	private readonly Dictionary<string, Entry> _entries = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<ushort, Stream> _archives = [];
	private readonly Lock _archiveLock = new();
	private bool _disposed;

	/// <summary>
	/// The path of the directory file this archive was opened from.
	/// </summary>
	public string FilePath { get; }

	/// <summary>
	/// Every file path in the archive, using forward slashes.
	/// </summary>
	public IEnumerable<string> Files => _entries.Keys;

	public int Count => _entries.Count;

	public VpkArchive( string path, Func<string, Stream> openRead )
	{
		FilePath = path;
		_openRead = openRead;

		var suffixLength = path.EndsWith( "_dir.vpk", StringComparison.OrdinalIgnoreCase ) ? 8 : 4;
		_archivePathPrefix = path[..^suffixLength];

		using var stream = _openRead( path );
		using var reader = new BinaryReader( stream );

		if ( reader.ReadUInt32() != Signature )
			throw new InvalidDataException( $"'{path}' is not a VPK." );

		var version = reader.ReadUInt32();
		if ( version is not (1 or 2) )
			throw new InvalidDataException( $"'{path}' has unsupported VPK version {version}." );

		var treeSize = reader.ReadUInt32();
		if ( version == 2 )
			stream.Position += 16; // file data, archive md5, other md5 and signature section sizes

		if ( treeSize == 0 || treeSize > Array.MaxLength || stream.Position + treeSize > stream.Length )
			throw new InvalidDataException( $"'{path}' has an invalid directory tree size." );

		_tree = GC.AllocateUninitializedArray<byte>( (int)treeSize );
		stream.ReadExactly( _tree );
		_embeddedDataOffset = stream.Position;

		ReadTree();
	}

	private void ReadTree()
	{
		var position = 0;

		while ( true )
		{
			var extension = ReadString( ref position );
			if ( extension.Length == 0 )
				break;

			var suffix = extension == " " ? "" : "." + extension;

			while ( true )
			{
				var directory = ReadString( ref position );
				if ( directory.Length == 0 )
					break;

				var prefix = directory == " " ? "" : directory.Replace( '\\', '/' ).Trim( '/' ) + "/";

				while ( true )
				{
					var name = ReadString( ref position );
					if ( name.Length == 0 )
						break;

					if ( _tree.Length - position < 18 )
						throw new InvalidDataException( $"'{FilePath}' has a truncated directory entry." );
					var entry = _tree.AsSpan( position, 18 );
					position += 18;

					// The first four bytes are the CRC32 of the whole file.
					var crc = BinaryPrimitives.ReadUInt32LittleEndian( entry );
					var preloadLength = BinaryPrimitives.ReadUInt16LittleEndian( entry[4..] );
					var archiveIndex = BinaryPrimitives.ReadUInt16LittleEndian( entry[6..] );
					var offset = BinaryPrimitives.ReadUInt32LittleEndian( entry[8..] );
					var length = BinaryPrimitives.ReadUInt32LittleEndian( entry[12..] );

					if ( BinaryPrimitives.ReadUInt16LittleEndian( entry[16..] ) != 0xFFFF || preloadLength > _tree.Length - position )
						throw new InvalidDataException( $"'{FilePath}' has a corrupt directory entry." );

					_entries[prefix + name + suffix] = new Entry( crc, archiveIndex, offset, length, position, preloadLength );
					position += preloadLength;
				}
			}
		}
	}

	private string ReadString( ref int position )
	{
		var length = _tree.AsSpan( position ).IndexOf( (byte)0 );
		if ( length < 0 )
			throw new InvalidDataException( $"'{FilePath}' has an unterminated directory string." );

		var value = Encoding.UTF8.GetString( _tree, position, length );
		position += length + 1;
		return value;
	}

	public bool Contains( string path ) => _entries.ContainsKey( path );

	/// <summary>
	/// Reads a file out of the archive, or only its first <paramref name="maxLength"/> bytes.
	/// </summary>
	public byte[] ReadFile( string path, int maxLength = int.MaxValue )
	{
		ArgumentOutOfRangeException.ThrowIfNegative( maxLength );
		if ( !_entries.TryGetValue( path, out var entry ) )
			throw new FileNotFoundException( $"'{path}' is not in '{FilePath}'.", path );

		var total = (long)entry.PreloadLength + entry.Length;
		var length = (int)Math.Min( total, maxLength );
		var preloadLength = Math.Min( (int)entry.PreloadLength, length );

		// The crc32 covers the preload bytes and the archive bytes together, so only a whole file can be checked.
		var whole = length == total;

		if ( length == preloadLength )
		{
			var preload = _tree.AsSpan( entry.PreloadOffset, preloadLength ).ToArray();

			if ( whole )
				Verify( ArchivePath( entry.ArchiveIndex ), path, entry, preload );

			return preload;
		}

		if ( length > Array.MaxLength )
			throw new InvalidDataException( $"'{path}' is too large to read into memory." );

		var stream = GetArchive( entry.ArchiveIndex );
		var offset = (long)entry.Offset + (entry.ArchiveIndex == EmbeddedArchiveIndex ? _embeddedDataOffset : 0);
		byte[] data;

		lock ( stream )
		{
			if ( offset + length - preloadLength > stream.Length )
				throw new EndOfStreamException( $"'{path}' is truncated in '{FilePath}'." );

			data = GC.AllocateUninitializedArray<byte>( length );
			_tree.AsSpan( entry.PreloadOffset, preloadLength ).CopyTo( data );
			stream.Position = offset;
			stream.ReadExactly( data.AsSpan( preloadLength ) );
		}

		if ( whole )
			Verify( ArchivePath( entry.ArchiveIndex ), path, entry, data );

		return data;
	}

	private static void Verify( string archive, string path, in Entry entry, ReadOnlySpan<byte> data )
	{
		var actual = Crc32( data );
		if ( actual != entry.Crc )
			throw new CorruptEntryException( archive, path, entry.Crc, actual );
	}

	private string ArchivePath( ushort index )
	{
		return index == EmbeddedArchiveIndex ? FilePath : FormattableString.Invariant( $"{_archivePathPrefix}_{index:000}.vpk" );
	}

	private static uint Crc32( ReadOnlySpan<byte> data )
	{
		var table = Crc32Table;
		var crc = 0xFFFFFFFFu;

		while ( data.Length >= 8 )
		{
			var first = BinaryPrimitives.ReadUInt32LittleEndian( data ) ^ crc;
			var second = BinaryPrimitives.ReadUInt32LittleEndian( data[4..] );
			crc = table[7 * 256 + (int)(first & 0xFF)] ^
				table[6 * 256 + (int)((first >> 8) & 0xFF)] ^
				table[5 * 256 + (int)((first >> 16) & 0xFF)] ^
				table[4 * 256 + (int)(first >> 24)] ^
				table[3 * 256 + (int)(second & 0xFF)] ^
				table[2 * 256 + (int)((second >> 8) & 0xFF)] ^
				table[1 * 256 + (int)((second >> 16) & 0xFF)] ^
				table[(int)(second >> 24)];
			data = data[8..];
		}

		foreach ( var value in data )
			crc = (crc >> 8) ^ table[(int)((crc ^ value) & 0xFF)];

		return ~crc;
	}

	private static uint[] BuildCrc32Table()
	{
		var table = new uint[8 * 256];

		for ( var i = 0; i < 256; i++ )
		{
			var value = (uint)i;
			for ( var bit = 0; bit < 8; bit++ )
				value = (value & 1) != 0 ? (value >> 1) ^ 0xEDB88320 : value >> 1;

			table[i] = value;
		}

		for ( var slice = 1; slice < 8; slice++ )
		{
			for ( var i = 0; i < 256; i++ )
			{
				var previous = table[(slice - 1) * 256 + i];
				table[slice * 256 + i] = (previous >> 8) ^ table[previous & 0xFF];
			}
		}

		return table;
	}

	private Stream GetArchive( ushort index )
	{
		lock ( _archiveLock )
		{
			ObjectDisposedException.ThrowIf( _disposed, this );

			if ( !_archives.TryGetValue( index, out var stream ) )
			{
				stream = _openRead( ArchivePath( index ) );
				_archives.Add( index, stream );
			}

			return stream;
		}
	}

	public void Dispose()
	{
		lock ( _archiveLock )
		{
			if ( _disposed )
				return;

			_disposed = true;

			foreach ( var stream in _archives.Values )
			{
				lock ( stream )
					stream.Dispose();
			}

			_archives.Clear();
		}
	}
}

/// <summary>
/// An entry whose bytes don't match the crc32 in its directory entry: the archive is damaged, or it was written
/// while being read.
/// </summary>
internal sealed class CorruptEntryException( string archive, string path, uint expected, uint actual )
	: Exception( $"'{path}' in '{archive}' fails its crc32: 0x{actual:X8} read, 0x{expected:X8} stored." )
{
	public string Archive { get; } = archive;

	public string Path { get; } = path;
}
