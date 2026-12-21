using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace Sandbox.Mounting.Deadlock;

/// <summary>
/// Reads binary KeyValues3 (versions 1 to 5) as found in DATA, CTRL, MDAT and similar blocks.
/// The layout follows ValveResourceFormat's reader.
/// </summary>
internal static class KV3Reader
{
	private const uint LegacyMagic = 0x03564B56; // VKV3
	private const uint Magic = 0x4B563300; // KV3 followed by the version byte
	private const uint Trailer = 0xFFEEDD00;

	// A map scene decodes to about 254 MB, the largest buffer the game's content holds, so this only bounds a
	// header that claims more than any document could need.
	private const int MaxBufferSize = 1024 * 1024 * 1024;

	// The game's documents nest 35 levels at most, so this only catches a document built to exhaust the stack.
	private const int MaxDepth = 256;

	private enum Compression
	{
		None = 0,
		Lz4 = 1,
		Zstd = 2,
	}

	private enum NodeType : byte
	{
		Null = 1,
		Boolean = 2,
		Int64 = 3,
		UInt64 = 4,
		Double = 5,
		String = 6,
		BinaryBlob = 7,
		Array = 8,
		Object = 9,
		ArrayTyped = 10,
		Int32 = 11,
		UInt32 = 12,
		BooleanTrue = 13,
		BooleanFalse = 14,
		Int64Zero = 15,
		Int64One = 16,
		DoubleZero = 17,
		DoubleOne = 18,
		Float = 19,
		Int16 = 20,
		UInt16 = 21,
		Int8 = 22,
		UInt8 = 23,
		ArrayTypeByteLength = 24,
		ArrayTypeAuxiliaryBuffer = 25,
		UInt32Zero = 26,
		UInt32One = 27,
	}

	/// <summary>
	/// A cursor over one region of a decoded buffer.
	/// </summary>
	private sealed class Lane
	{
		private readonly byte[] _data;
		private readonly int _end;
		private int _position;

		private Lane( byte[] data, int start, int end )
		{
			if ( start < 0 || end < start || end > data.Length )
				throw new KV3FormatException( start, $"Buffer span {start}..{end} is outside a {data.Length} byte buffer." );

			_data = data;
			_end = end;
			_position = start;
		}

		public static Lane Empty { get; } = new( [], 0, 0 );

		public static Lane Over( byte[] data, int start, int end ) => new( data, start, end );

		public static Lane Of( byte[] data ) => new( data, 0, data.Length );

		public bool IsEmpty => _position >= _end;

		public int Position => _position;

		public int Remaining => _end - _position;

		public ReadOnlySpan<byte> Take( int count )
		{
			if ( count < 0 || count > _end - _position )
				throw new KV3FormatException( _position, $"Read of {count} bytes runs past a {_end} byte buffer." );

			var span = _data.AsSpan( _position, count );
			_position += count;
			return span;
		}

		public byte ReadByte() => Take( 1 )[0];
		public short ReadInt16() => BinaryPrimitives.ReadInt16LittleEndian( Take( 2 ) );
		public ushort ReadUInt16() => BinaryPrimitives.ReadUInt16LittleEndian( Take( 2 ) );
		public int ReadInt32() => BinaryPrimitives.ReadInt32LittleEndian( Take( 4 ) );
		public uint ReadUInt32() => BinaryPrimitives.ReadUInt32LittleEndian( Take( 4 ) );
		public float ReadSingle() => BinaryPrimitives.ReadSingleLittleEndian( Take( 4 ) );
		public long ReadInt64() => BinaryPrimitives.ReadInt64LittleEndian( Take( 8 ) );
		public ulong ReadUInt64() => BinaryPrimitives.ReadUInt64LittleEndian( Take( 8 ) );
		public double ReadDouble() => BinaryPrimitives.ReadDoubleLittleEndian( Take( 8 ) );

		public string ReadNullTerminatedString()
		{
			var remaining = _data.AsSpan( _position, _end - _position );
			var length = remaining.IndexOf( (byte)0 );
			if ( length < 0 )
				throw new KV3FormatException( _position, "String is unterminated." );

			var value = Encoding.UTF8.GetString( remaining[..length] );
			_position += length + 1;
			return value;
		}
	}

	/// <summary>
	/// The 1, 2, 4 and 8 byte value lanes of a buffer.
	/// </summary>
	private sealed class Lanes
	{
		public int Size;
		public Lane Bytes1 = Lane.Empty;
		public Lane Bytes2 = Lane.Empty;
		public Lane Bytes4 = Lane.Empty;
		public Lane Bytes8 = Lane.Empty;
	}

	private sealed class Context
	{
		public int Version;
		public string[] Strings;
		public Lane Types;
		public Lane ObjectLengths = Lane.Empty;
		public Lane BlobLengths = Lane.Empty;
		public Lane Blobs = Lane.Empty;
		public Lanes Buffer;
		public Lanes Auxiliary;
	}

	/// <summary>
	/// The format a binary KeyValues3 document says it's in: what its data describes and in which version, e.g. a
	/// particle system format. Empty for data too short to have one.
	/// </summary>
	public static Guid ReadFormat( ReadOnlySpan<byte> data ) => data.Length >= 20 ? new Guid( data.Slice( 4, 16 ) ) : Guid.Empty;

	public static KVObject Read( ReadOnlySpan<byte> data )
	{
		if ( data.Length < 4 )
			throw new KV3FormatException( data.Length, $"Document is too short for a magic ({data.Length} bytes)." );

		var magic = BinaryPrimitives.ReadUInt32LittleEndian( data );

		if ( magic == LegacyMagic )
			throw new NotSupportedException( "Legacy VKV3 binary KeyValues are not supported." );

		if ( (magic & 0xFFFFFF00) != Magic )
			throw new InvalidDataException( $"Not binary KeyValues3 (magic 0x{magic:X8})." );

		var version = (int)(magic & 0xFF);
		if ( version is < 1 or > 5 )
			throw new NotSupportedException( $"KeyValues3 version {version} is not supported." );

		var root = ReadDocument( version, data );

		// A null root is how the writer spells an empty document: three of the shipped hero VO sound-event files
		// (generated_vo_hero_genericperson, _targetdummy, _yakuza) are a valid v5 document whose root type byte is
		// Null where the eleven other empty tables write a zero-member object. Neither carries a member, so both
		// read as the empty table they are.
		if ( root is null )
			return new KVObject();

		return root as KVObject ?? throw new InvalidDataException( root is object[]
			? "KeyValues3 root is an array, not an object."
			: $"KeyValues3 root is a {root.GetType().Name}, not an object." );
	}

	private static object ReadDocument( int version, ReadOnlySpan<byte> data )
	{
		var position = 4 + 16; // magic and format guid
		var compression = (Compression)ReadInt32( data, ref position );

		if ( compression is not (Compression.None or Compression.Lz4 or Compression.Zstd) )
			throw new KV3FormatException( position - 4, $"Compression method {(int)compression} is unknown." );

		int countBytes1, countBytes2 = 0, countBytes4, countBytes8, countTypes = 0;
		int sizeUncompressedTotal, sizeCompressedTotal, countBlobs = 0, sizeBlobs = 0;

		if ( version == 1 )
		{
			countBytes1 = ReadCount( data, ref position );
			countBytes4 = ReadCount( data, ref position );
			countBytes8 = ReadCount( data, ref position );
			sizeUncompressedTotal = ReadCount( data, ref position );
			sizeCompressedTotal = data.Length - position;
		}
		else
		{
			var dictionaryId = ReadUInt16( data, ref position );
			ReadUInt16( data, ref position ); // compression frame size
			countBytes1 = ReadCount( data, ref position );
			countBytes4 = ReadCount( data, ref position );
			countBytes8 = ReadCount( data, ref position );
			countTypes = ReadCount( data, ref position );
			ReadUInt16( data, ref position ); // object count
			ReadUInt16( data, ref position ); // array count
			sizeUncompressedTotal = ReadCount( data, ref position );
			sizeCompressedTotal = ReadCount( data, ref position );
			countBlobs = ReadCount( data, ref position );
			sizeBlobs = ReadCount( data, ref position );

			if ( dictionaryId != 0 )
				throw new NotSupportedException( "KV3 compression dictionaries are not supported." );
		}

		if ( version >= 4 )
		{
			countBytes2 = ReadCount( data, ref position );
			ReadCount( data, ref position ); // size of the blob compressed sizes
		}

		int sizeUncompressed1, sizeCompressed1, sizeUncompressed2 = 0, sizeCompressed2 = 0;
		int countBytes1Buffer2 = 0, countBytes2Buffer2 = 0, countBytes4Buffer2 = 0, countBytes8Buffer2 = 0, countObjectsBuffer2 = 0;

		if ( version >= 5 )
		{
			sizeUncompressed1 = ReadCount( data, ref position );
			sizeCompressed1 = ReadCount( data, ref position );
			sizeUncompressed2 = ReadCount( data, ref position );
			sizeCompressed2 = ReadCount( data, ref position );
			countBytes1Buffer2 = ReadCount( data, ref position );
			countBytes2Buffer2 = ReadCount( data, ref position );
			countBytes4Buffer2 = ReadCount( data, ref position );
			countBytes8Buffer2 = ReadCount( data, ref position );
			ReadCount( data, ref position ); // node count
			countObjectsBuffer2 = ReadCount( data, ref position );
			ReadCount( data, ref position ); // array count
			ReadCount( data, ref position ); // array element count
		}
		else
		{
			sizeUncompressed1 = sizeUncompressedTotal;
			sizeCompressed1 = sizeCompressedTotal;
		}

		var context = new Context { Version = version };

		// Before version 5, zstd stores the buffer and the blobs as two consecutive frames covered by one compressed size.
		var zstdIncludesBlobs = version < 5 && compression == Compression.Zstd;
		var buffer1 = Decompress( data, ref position, compression, sizeCompressed1, zstdIncludesBlobs ? sizeUncompressed1 + sizeBlobs : sizeUncompressed1 );

		var buffer1Lanes = new Lanes { Size = buffer1.Length };
		var offset = 0;

		offset = ReadLanes( buffer1, offset, buffer1Lanes, countBytes1, countBytes2, countBytes4, countBytes8, alignEmpty: version < 5 );

		var countStrings = buffer1Lanes.Bytes4.ReadInt32();

		// Every string takes at least its terminator, so the table can't be longer than the bytes that hold it.
		var stringBytes = version >= 5 ? buffer1Lanes.Bytes1.Remaining : buffer1.Length - offset;

		if ( countStrings < 0 || countStrings > stringBytes )
			throw new KV3FormatException( buffer1Lanes.Bytes4.Position - 4, $"String count {countStrings} doesn't fit the {stringBytes} bytes left for strings." );

		context.Strings = new string[countStrings];
		context.Auxiliary = buffer1Lanes;

		Lane blobSizes = null;

		if ( version >= 5 )
		{
			for ( var i = 0; i < countStrings; i++ )
				context.Strings[i] = buffer1Lanes.Bytes1.ReadNullTerminatedString();

			var buffer2 = Decompress( data, ref position, compression, sizeCompressed2, sizeUncompressed2 );
			var buffer2Lanes = new Lanes { Size = buffer2.Length };
			context.Buffer = buffer2Lanes;

			var objectLengthsSize = countObjectsBuffer2 * 4;
			context.ObjectLengths = Lane.Over( buffer2, 0, objectLengthsSize );

			var offset2 = ReadLanes( buffer2, objectLengthsSize, buffer2Lanes, countBytes1Buffer2, countBytes2Buffer2, countBytes4Buffer2, countBytes8Buffer2, alignEmpty: false );

			context.Types = Lane.Over( buffer2, offset2, offset2 + countTypes );
			offset2 += countTypes;

			if ( countBlobs == 0 )
				ExpectTrailer( buffer2, offset2 );
			else
				blobSizes = Lane.Over( buffer2, offset2, sizeUncompressed2 );
		}
		else
		{
			context.Buffer = buffer1Lanes;

			var stringsStart = offset;
			var strings = Lane.Over( buffer1, offset, sizeUncompressed1 );

			for ( var i = 0; i < countStrings; i++ )
			{
				var value = strings.ReadNullTerminatedString();
				context.Strings[i] = value;
				offset += Encoding.UTF8.GetByteCount( value ) + 1;
			}

			var typesLength = version == 1 ? sizeUncompressedTotal - offset - 4 : countTypes - (offset - stringsStart);
			context.Types = Lane.Over( buffer1, offset, offset + typesLength );
			offset += typesLength;

			if ( countBlobs == 0 )
				ExpectTrailer( buffer1, offset );
			else
				blobSizes = Lane.Over( buffer1, offset, sizeUncompressed1 );
		}

		if ( countBlobs > 0 )
		{
			var lengthBytes = blobSizes.Take( countBlobs * 4 ).ToArray();
			context.BlobLengths = Lane.Of( lengthBytes );
			ExpectTrailer( blobSizes.ReadUInt32(), blobSizes.Position - 4 );

			context.Blobs = ReadBlobs( data, ref position, compression, version, sizeBlobs, lengthBytes, blobSizes,
				sizeCompressedTotal - sizeCompressed1 - sizeCompressed2, zstdIncludesBlobs ? buffer1 : null, sizeUncompressed1 );

			ExpectTrailer( (uint)ReadInt32( data, ref position ), position - 4 );
		}

		var (rootType, _) = ReadType( context );
		return ReadValue( context, rootType, context.Buffer );
	}

	private static int ReadLanes( byte[] buffer, int offset, Lanes lanes, int count1, int count2, int count4, int count8, bool alignEmpty )
	{
		if ( count1 > 0 )
		{
			lanes.Bytes1 = Lane.Over( buffer, offset, offset + count1 );
			offset += count1;
		}

		if ( count2 > 0 )
		{
			offset = Align( offset, 2 );
			lanes.Bytes2 = Lane.Over( buffer, offset, offset + count2 * 2 );
			offset += count2 * 2;
		}

		if ( count4 > 0 )
		{
			offset = Align( offset, 4 );
			lanes.Bytes4 = Lane.Over( buffer, offset, offset + count4 * 4 );
			offset += count4 * 4;
		}

		if ( count8 > 0 )
		{
			offset = Align( offset, 8 );
			lanes.Bytes8 = Lane.Over( buffer, offset, offset + count8 * 8 );
			offset += count8 * 8;
		}
		else if ( alignEmpty )
		{
			// Before version 5 the lanes end aligned even when the 8 byte lane is empty.
			offset = Align( offset, 8 );
		}

		return offset;
	}

	private static byte[] Decompress( ReadOnlySpan<byte> data, ref int position, Compression compression, int compressedSize, int uncompressedSize )
	{
		if ( compressedSize < 0 || compressedSize > data.Length - position )
			throw new KV3FormatException( position, $"Compressed size {compressedSize} exceeds the {data.Length - position} bytes left." );

		if ( uncompressedSize < 0 || uncompressedSize > MaxBufferSize || (compression == Compression.None && uncompressedSize > data.Length - position) )
			throw new KV3FormatException( position, $"Buffer size {uncompressedSize} doesn't fit the {data.Length - position} bytes left." );

		var output = GC.AllocateUninitializedArray<byte>( uncompressedSize );

		switch ( compression )
		{
			case Compression.None:
				data.Slice( position, uncompressedSize ).CopyTo( output );
				position += uncompressedSize;
				break;

			case Compression.Lz4:
				if ( Lz4.Decode( data.Slice( position, compressedSize ), output ) != uncompressedSize )
					throw new KV3FormatException( position, "LZ4 buffer decoded to the wrong size." );

				position += compressedSize;
				break;

			case Compression.Zstd:
				Zstd.Decompress( data.Slice( position, compressedSize ), output );
				position += compressedSize;
				break;
		}

		return output;
	}

	private static Lane ReadBlobs( ReadOnlySpan<byte> data, ref int position, Compression compression, int version, int sizeBlobs,
		byte[] lengthBytes, Lane frameSizes, int zstdCompressedSize, byte[] zstdBuffer, int zstdBlobsOffset )
	{
		if ( compression == Compression.Zstd && version < 5 )
			return Lane.Over( zstdBuffer, zstdBlobsOffset, zstdBlobsOffset + sizeBlobs );

		if ( compression != Compression.Lz4 )
			return Lane.Over( Decompress( data, ref position, compression, zstdCompressedSize, sizeBlobs ), 0, sizeBlobs );

		// Each blob is split into LZ4 frames that never span two blobs. Frames are chained, so later frames can
		// reference earlier output, which decoding into one contiguous buffer gives us for free.
		var blobs = GC.AllocateUninitializedArray<byte>( sizeBlobs );
		var blobOffset = 0;

		for ( var i = 0; i < lengthBytes.Length; i += 4 )
		{
			var blobEnd = blobOffset + BinaryPrimitives.ReadInt32LittleEndian( lengthBytes.AsSpan( i ) );

			if ( blobEnd < blobOffset || blobEnd > sizeBlobs )
				throw new KV3FormatException( blobOffset, $"Blob length {blobEnd - blobOffset} runs past the {sizeBlobs} bytes of blobs." );

			while ( blobOffset < blobEnd )
			{
				var frameSize = frameSizes.ReadUInt16();

				if ( frameSize > data.Length - position )
					throw new KV3FormatException( position, $"Blob frame of {frameSize} bytes runs past the {data.Length - position} bytes left." );

				var decoded = Lz4.Decode( data.Slice( position, frameSize ), blobs.AsSpan( 0, blobEnd ), blobOffset );
				position += frameSize;

				if ( decoded < 1 )
					throw new KV3FormatException( position - frameSize, "LZ4 blob frame is empty." );

				blobOffset += decoded;
			}
		}

		return Lane.Over( blobs, 0, sizeBlobs );
	}

	private static (NodeType Type, byte Flags) ReadType( Context context )
	{
		var value = context.Types.ReadByte();
		byte flags = 0;

		if ( context.Version >= 3 )
		{
			if ( (value & 0x80) != 0 )
				flags = context.Types.ReadByte();

			// No known writer sets this bit; readers skip the byte that follows it.
			if ( (value & 0x40) != 0 )
				context.Types.ReadByte();

			value &= 0x3F;
		}
		else
		{
			if ( (value & 0x80) != 0 )
				flags = context.Types.ReadByte();

			value &= 0x7F;
		}

		return ((NodeType)value, flags);
	}

	private static string GetString( Context context, int id )
	{
		// -1 is the writer's "no string" sentinel, which the game's documents do carry.
		if ( id == -1 )
			return string.Empty;

		if ( (uint)id >= (uint)context.Strings.Length )
			throw new KV3FormatException( context.Types.Position, $"String id {id} is outside the {context.Strings.Length} entry string table." );

		return context.Strings[id];
	}

	/// <summary>
	/// Reads a value. Primitives come from <paramref name="lane"/>, which is the auxiliary buffer for elements of
	/// auxiliary typed arrays; strings, blobs and container lengths always come from the main buffer.
	/// </summary>
	private static object ReadValue( Context context, NodeType type, Lanes lane, int depth = 0 )
	{
		if ( depth > MaxDepth )
			throw new KV3FormatException( context.Types.Position, $"Values nest more than {MaxDepth} levels deep." );

		var buffer = context.Buffer;

		switch ( type )
		{
			case NodeType.Null: return null;
			case NodeType.BooleanTrue: return true;
			case NodeType.BooleanFalse: return false;
			case NodeType.Int64Zero: return 0L;
			case NodeType.Int64One: return 1L;
			case NodeType.DoubleZero: return 0.0;
			case NodeType.DoubleOne: return 1.0;
			case NodeType.UInt32Zero: return 0u;
			case NodeType.UInt32One: return 1u;

			case NodeType.Boolean: return lane.Bytes1.ReadByte() != 0;
			case NodeType.Int8: return (int)(sbyte)lane.Bytes1.ReadByte();
			case NodeType.UInt8: return (uint)lane.Bytes1.ReadByte();
			case NodeType.Int16: return lane.Bytes2.ReadInt16();
			case NodeType.UInt16: return lane.Bytes2.ReadUInt16();
			case NodeType.Int32: return lane.Bytes4.ReadInt32();
			case NodeType.UInt32: return lane.Bytes4.ReadUInt32();
			case NodeType.Float: return lane.Bytes4.ReadSingle();
			case NodeType.Int64: return lane.Bytes8.ReadInt64();
			case NodeType.UInt64: return lane.Bytes8.ReadUInt64();
			case NodeType.Double: return lane.Bytes8.ReadDouble();

			case NodeType.String:
				return GetString( context, buffer.Bytes4.ReadInt32() );

			case NodeType.BinaryBlob when context.Version < 2:
				return buffer.Bytes1.Take( buffer.Bytes4.ReadInt32() ).ToArray();

			case NodeType.BinaryBlob:
				return context.Blobs.Take( context.BlobLengths.ReadInt32() ).ToArray();

			case NodeType.Array:
			{
				var array = new object[ReadLength( context, buffer.Bytes4.ReadInt32() )];

				for ( var i = 0; i < array.Length; i++ )
				{
					var (elementType, _) = ReadType( context );
					array[i] = ReadValue( context, elementType, context.Buffer, depth + 1 );
				}

				return array;
			}

			case NodeType.ArrayTyped:
			case NodeType.ArrayTypeByteLength:
			case NodeType.ArrayTypeAuxiliaryBuffer:
			{
				var elementLane = type == NodeType.ArrayTypeAuxiliaryBuffer ? context.Auxiliary : buffer;
				var length = ReadTypedLength( context, elementLane, type == NodeType.ArrayTyped ? buffer.Bytes4.ReadInt32() : buffer.Bytes1.ReadByte() );
				var (elementType, _) = ReadType( context );
				var array = new object[length];

				for ( var i = 0; i < array.Length; i++ )
					array[i] = ReadValue( context, elementType, elementLane, depth + 1 );

				return array;
			}

			case NodeType.Object:
			{
				var length = ReadLength( context, context.Version >= 5 ? context.ObjectLengths.ReadInt32() : buffer.Bytes4.ReadInt32() );
				var result = new KVObject( length );

				for ( var i = 0; i < length; i++ )
				{
					var (memberType, _) = ReadType( context );
					var name = GetString( context, buffer.Bytes4.ReadInt32() );
					result[name] = ReadValue( context, memberType, context.Buffer, depth + 1 );
				}

				return result;
			}

			default:
				throw new KV3FormatException( context.Types.Position - 1, $"Unknown node type {(int)type}." );
		}
	}

	private static void ExpectTrailer( uint value, int offset )
	{
		if ( value != Trailer )
			throw new KV3FormatException( offset, $"Trailer is 0x{value:X8}." );
	}

	/// <summary>
	/// A container length, checked against the bytes its elements still need: every value carries at least one
	/// type byte, so a container longer than the type bytes left is corrupt.
	/// </summary>
	private static int ReadLength( Context context, int length )
	{
		if ( (uint)length > (uint)context.Types.Remaining )
			throw new KV3FormatException( context.Types.Position, $"Container length {length} exceeds the {context.Types.Remaining} type bytes left." );

		return length;
	}

	/// <summary>
	/// A typed array's length: its elements share one type byte and take their values from one lane, so the count
	/// can't exceed the elements that lane still holds. Elements of a constant type take no lane bytes, and a
	/// buffer can't describe more values than it has bytes.
	/// </summary>
	private static int ReadTypedLength( Context context, Lanes lanes, int length )
	{
		var laneElements = Math.Max( lanes.Bytes1.Remaining, Math.Max( lanes.Bytes2.Remaining / 2, Math.Max( lanes.Bytes4.Remaining / 4, lanes.Bytes8.Remaining / 8 ) ) );
		var limit = Math.Max( laneElements, lanes.Size );

		if ( (uint)length > (uint)limit )
			throw new KV3FormatException( context.Types.Position, $"Typed array length {length} exceeds the {limit} elements its buffer can hold." );

		return length;
	}

	private static void ExpectTrailer( byte[] buffer, int offset )
	{
		if ( offset < 0 || buffer.Length - offset < 4 )
			throw new KV3FormatException( offset, $"Trailer offset is past the {buffer.Length} bytes of its buffer." );

		ExpectTrailer( BinaryPrimitives.ReadUInt32LittleEndian( buffer.AsSpan( offset ) ), offset );
	}

	private static int Align( int value, int alignment ) => (value + alignment - 1) & ~(alignment - 1);

	private static int ReadInt32( ReadOnlySpan<byte> data, ref int position )
	{
		if ( data.Length - position < 4 )
			throw new KV3FormatException( position, $"Header field runs past the {data.Length} bytes of the document." );

		var value = BinaryPrimitives.ReadInt32LittleEndian( data[position..] );
		position += 4;
		return value;
	}

	/// <summary>
	/// A header count or size, none of which a document can carry as a negative number.
	/// </summary>
	private static int ReadCount( ReadOnlySpan<byte> data, ref int position )
	{
		var offset = position;
		var value = ReadInt32( data, ref position );

		if ( value < 0 )
			throw new KV3FormatException( offset, $"Header value {value} is negative." );

		return value;
	}

	private static ushort ReadUInt16( ReadOnlySpan<byte> data, ref int position )
	{
		if ( data.Length - position < 2 )
			throw new KV3FormatException( position, $"Header field runs past the {data.Length} bytes of the document." );

		var value = BinaryPrimitives.ReadUInt16LittleEndian( data[position..] );
		position += 2;
		return value;
	}
}

/// <summary>
/// A KeyValues3 document whose header or buffer layout disagrees with the bytes it carries.
/// </summary>
internal sealed class KV3FormatException( int offset, string message )
	: Exception( $"KeyValues3 at 0x{offset:X}: {message}" )
{
	public int Offset { get; } = offset;
}
