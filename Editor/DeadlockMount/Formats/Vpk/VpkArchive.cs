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

	private readonly record struct Entry( ushort ArchiveIndex, uint Offset, uint Length, int PreloadOffset, ushort PreloadLength );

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
					var preloadLength = BinaryPrimitives.ReadUInt16LittleEndian( entry[4..] );
					var archiveIndex = BinaryPrimitives.ReadUInt16LittleEndian( entry[6..] );
					var offset = BinaryPrimitives.ReadUInt32LittleEndian( entry[8..] );
					var length = BinaryPrimitives.ReadUInt32LittleEndian( entry[12..] );

					if ( BinaryPrimitives.ReadUInt16LittleEndian( entry[16..] ) != 0xFFFF || preloadLength > _tree.Length - position )
						throw new InvalidDataException( $"'{FilePath}' has a corrupt directory entry." );

					_entries[prefix + name + suffix] = new Entry( archiveIndex, offset, length, position, preloadLength );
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

		var length = (int)Math.Min( (long)entry.PreloadLength + entry.Length, maxLength );
		var preloadLength = Math.Min( (int)entry.PreloadLength, length );

		if ( length == preloadLength )
			return _tree.AsSpan( entry.PreloadOffset, preloadLength ).ToArray();
		if ( length > Array.MaxLength )
			throw new InvalidDataException( $"'{path}' is too large to read into memory." );

		var stream = GetArchive( entry.ArchiveIndex );
		var offset = (long)entry.Offset + (entry.ArchiveIndex == EmbeddedArchiveIndex ? _embeddedDataOffset : 0);
		lock ( stream )
		{
			if ( offset + length - preloadLength > stream.Length )
				throw new EndOfStreamException( $"'{path}' is truncated in '{FilePath}'." );

			var data = GC.AllocateUninitializedArray<byte>( length );
			_tree.AsSpan( entry.PreloadOffset, preloadLength ).CopyTo( data );
			stream.Position = offset;
			stream.ReadExactly( data.AsSpan( preloadLength ) );
			return data;
		}
	}

	private Stream GetArchive( ushort index )
	{
		lock ( _archiveLock )
		{
			ObjectDisposedException.ThrowIf( _disposed, this );

			if ( !_archives.TryGetValue( index, out var stream ) )
			{
				var path = index == EmbeddedArchiveIndex ? FilePath : FormattableString.Invariant( $"{_archivePathPrefix}_{index:000}.vpk" );
				stream = _openRead( path );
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
