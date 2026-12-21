using System;
using System.Buffers.Binary;
using Quaternion = System.Numerics.Quaternion;
using NumericsVector = System.Numerics.Vector3;

namespace Sandbox.Mounting.Deadlock;

internal readonly record struct LegacyAnimationPose( NumericsVector Position, Quaternion Rotation, float Scale );
internal sealed record LegacyAnimationClip( string Name, float Fps, bool Looping, LegacyAnimationPose[][] Frames )
{
	public int SequenceIndex { get; init; } = -1;
}

/// <summary>
/// Reads local skeletal poses for simple embedded ModelDoc sequences.
/// Source 2 segment layouts and packed rotations follow ValveResourceFormat (MIT; see ThirdPartyNotices).
/// </summary>
internal static class LegacyAnimationDecoder
{
	private const int MaxPoses = 250_000;

	private enum Attribute { Other, Position, Angle, Scale }
	private enum Codec { Unsupported, StaticHalf3, StaticFloat3, Half3, Float3, Delta3, StaticQuat48, Quat48, Quat128, StaticFloat, Float }

	private sealed record Channel( Attribute Attribute, Dictionary<int, int> ElementToBone );
	private sealed record Segment( Attribute Attribute, Codec Codec, int[] Bones, ReadOnlyMemory<byte> Samples );

	public static IReadOnlyList<LegacyAnimationClip> Read( CompiledModel model )
	{
		var animation = model.Resource.ReadKeyValues( "ANIM" );
		var key = model.Resource.ReadKeyValues( "AGRP" )?.GetObject( "m_decodeKey" );
		if ( animation is null || key is null || model.Bones.Length == 0 )
			return [];

		var boneIndices = model.Bones.Select( (bone, index) => (bone, index) )
			.ToDictionary( x => x.bone.Name, x => x.index, StringComparer.OrdinalIgnoreCase );
		var channels = key.GetObjects( "m_dataChannelArray" ).Select( channel => ReadChannel( channel, boneIndices ) ).ToArray();
		var codecs = animation.GetObjects( "m_decoderArray" ).Select( x => ReadCodec( x.GetString( "m_szName" ) ) ).ToArray();
		var segments = (animation.GetArray( "m_segmentArray" ) ?? []).Select( x => ReadSegment( x as KVObject, channels, codecs ) ).ToArray();
		var bindPose = model.Bones.Select( x => new LegacyAnimationPose(
			new( x.Position[0], x.Position[1], x.Position[2] ),
			new( x.Rotation[0], x.Rotation[1], x.Rotation[2], x.Rotation[3] ), 1 ) ).ToArray();

		var posesUsed = 0;
		var byName = new Dictionary<string, LegacyAnimationClip>( StringComparer.OrdinalIgnoreCase );
		foreach ( var clip in animation.GetObjects( "m_animArray" ) )
		{
			var flags = clip.GetObject( "m_flags" );
			var data = clip.GetObject( "m_pData" );
			var name = clip.GetString( "m_name" );
			var fps = clip.GetFloat( "fps" );
			var frames = data?.GetInt32( "m_nFrames" ) ?? 0;
			if ( string.IsNullOrEmpty( name ) || data is null || !float.IsFinite( fps ) || fps <= 0 || frames <= 0 ||
				flags?.GetBool( "m_bDelta" ) == true || flags?.GetBool( "m_bLegacyWorldspace" ) == true ||
				(long)frames * bindPose.Length > MaxPoses - posesUsed )
				continue;

			var poses = DecodeClip( data, segments, bindPose, frames );
			if ( poses is not null && byName.TryAdd( name, new( name, fps, flags?.GetBool( "m_bLooping" ) == true, poses ) ) )
				posesUsed += frames * bindPose.Length;
		}

		var sequence = model.Resource.ReadKeyValues( "ASEQ" );
		var names = sequence?.GetStringArray( "m_localSequenceNameArray" ) ?? [];
		var exported = new Dictionary<string, LegacyAnimationClip>( StringComparer.OrdinalIgnoreCase );
		foreach ( var desc in sequence?.GetObjects( "m_localS1SeqDescArray" ) ?? [] )
		{
			var sequenceName = desc.GetString( "m_sName" );
			var references = desc.GetObject( "m_fetch" )?.GetInt64Array( "m_localReferenceArray" );
			if ( string.IsNullOrEmpty( sequenceName ) || references is not [var target] || target < 0 || target >= names.Length ||
				!byName.TryGetValue( names[target], out var clip ) )
				continue;

			var index = Array.FindIndex( names, x => x.Equals( sequenceName, StringComparison.OrdinalIgnoreCase ) );
			exported.TryAdd( sequenceName, clip with
			{
				Name = sequenceName,
				Looping = desc.GetObject( "m_flags" )?.GetBool( "m_bLooping", clip.Looping ) ?? clip.Looping,
				SequenceIndex = index
			} );
		}

		foreach ( var (name, clip) in byName )
			exported.TryAdd( name, clip );
		return exported.Values.ToArray();
	}

	private static Channel ReadChannel( KVObject channel, Dictionary<string, int> bones )
	{
		var attribute = channel.GetString( "m_szVariableName" ) switch
		{
			"Position" => Attribute.Position,
			"Angle" => Attribute.Angle,
			"Scale" => Attribute.Scale,
			_ => Attribute.Other
		};
		var mapping = new Dictionary<int, int>();
		if ( channel.GetString( "m_szChannelClass" ) != "BoneChannel" || attribute == Attribute.Other )
			return new( Attribute.Other, mapping );

		var names = channel.GetStringArray( "m_szElementNameArray" );
		var indices = channel.GetInt64Array( "m_nElementIndexArray" );
		for ( var i = 0; i < Math.Min( names.Length, indices.Length ); i++ )
		{
			if ( indices[i] is >= 0 and <= short.MaxValue && bones.TryGetValue( names[i], out var bone ) )
				mapping.TryAdd( (int)indices[i], bone );
		}
		return new( attribute, mapping );
	}

	private static Segment ReadSegment( KVObject segment, Channel[] channels, Codec[] codecs )
	{
		var channelIndex = segment?.GetInt32( "m_nLocalChannel", -1 ) ?? -1;
		if ( channelIndex < 0 || channelIndex >= channels.Length )
			return null;
		var channel = channels[channelIndex];
		if ( channel.Attribute == Attribute.Other )
			return new( channel.Attribute, Codec.Unsupported, [], default );
		if ( segment["m_container"] is not byte[] { Length: >= 8 } data )
			return null;

		var codecIndex = BinaryPrimitives.ReadInt16LittleEndian( data );
		var count = BinaryPrimitives.ReadInt16LittleEndian( data.AsSpan( 4 ) );
		var headerSize = 8 + count * sizeof(short);
		if ( codecIndex < 0 || codecIndex >= codecs.Length || count < 0 || headerSize > data.Length )
			return null;

		var bones = new int[count];
		for ( var i = 0; i < bones.Length; i++ )
		{
			var element = BinaryPrimitives.ReadInt16LittleEndian( data.AsSpan( 8 + i * sizeof(short) ) );
			bones[i] = channel.ElementToBone.GetValueOrDefault( element, -1 );
		}
		return new( channel.Attribute, codecs[codecIndex], bones, data.AsMemory( headerSize ) );
	}

	private static LegacyAnimationPose[][] DecodeClip( KVObject data, Segment[] segments, LegacyAnimationPose[] bind, int count )
	{
		var frames = new LegacyAnimationPose[count][];
		foreach ( var block in data.GetObjects( "m_frameblockArray" ) )
		{
			var start = block.GetInt32( "m_nStartFrame", -1 );
			var end = block.GetInt32( "m_nEndFrame", -1 );
			if ( start < 0 || end < start || end >= count )
				return null;
			var blockSegments = block.GetInt64Array( "m_segmentIndexArray" );
			for ( var frame = start; frame <= end; frame++ )
			{
				frames[frame] ??= (LegacyAnimationPose[])bind.Clone();
				foreach ( var index in blockSegments )
				{
					if ( index < 0 || index >= segments.Length || segments[index] is not { } segment ||
						!DecodeSegment( segment, frames[frame], frame - start ) )
						return null;
				}
			}
		}
		return frames.Any( x => x is null ) ? null : frames;
	}

	private static bool DecodeSegment( Segment segment, LegacyAnimationPose[] frame, int frameIndex )
	{
		if ( segment.Attribute == Attribute.Other )
			return true;
		var codec = segment.Codec;
		var size = codec switch
		{
			Codec.StaticHalf3 or Codec.Half3 or Codec.Delta3 or Codec.StaticQuat48 or Codec.Quat48 => 6,
			Codec.StaticFloat3 or Codec.Float3 => 12,
			Codec.Quat128 => 16,
			Codec.StaticFloat or Codec.Float => 4,
			_ => 0
		};
		var count = segment.Bones.Length;
		if ( size == 0 || count == 0 )
			return count == 0;
		var staticFrame = codec is Codec.StaticHalf3 or Codec.StaticFloat3 or Codec.StaticQuat48 or Codec.StaticFloat;
		var baseSize = codec == Codec.Delta3 ? count * 12 : 0;
		var start = baseSize + (staticFrame ? 0L : (long)frameIndex * count * size);
		if ( start + (long)count * size > segment.Samples.Length )
			return false;

		var data = segment.Samples.Span;
		for ( var i = 0; i < count; i++ )
		{
			var bone = segment.Bones[i];
			if ( bone < 0 )
				continue;
			var p = data.Slice( (int)start + i * size, size );
			switch ( segment.Attribute, codec )
			{
				case (Attribute.Position, Codec.StaticHalf3 or Codec.Half3):
					frame[bone] = frame[bone] with { Position = ReadHalf3( p ) };
					break;
				case (Attribute.Position, Codec.StaticFloat3 or Codec.Float3):
					frame[bone] = frame[bone] with { Position = ReadFloat3( p ) };
					break;
				case (Attribute.Position, Codec.Delta3):
					frame[bone] = frame[bone] with { Position = ReadFloat3( data[(i * 12)..] ) + ReadHalf3( p ) };
					break;
				case (Attribute.Angle, Codec.StaticQuat48 or Codec.Quat48):
					frame[bone] = frame[bone] with { Rotation = ReadQuat48( p ) };
					break;
				case (Attribute.Angle, Codec.Quat128):
					frame[bone] = frame[bone] with { Rotation = new( ReadFloat( p ), ReadFloat( p[4..] ), ReadFloat( p[8..] ), ReadFloat( p[12..] ) ) };
					break;
				case (Attribute.Scale, Codec.StaticFloat or Codec.Float):
					frame[bone] = frame[bone] with { Scale = ReadFloat( p ) };
					break;
				default:
					return false;
			}
		}
		return true;
	}

	private static Codec ReadCodec( string name ) => name switch
	{
		"CCompressedStaticVector3" => Codec.StaticHalf3,
		"CCompressedStaticFullVector3" => Codec.StaticFloat3,
		"CCompressedAnimVector3" => Codec.Half3,
		"CCompressedFullVector3" => Codec.Float3,
		"CCompressedDeltaVector3" => Codec.Delta3,
		"CCompressedStaticQuaternion" => Codec.StaticQuat48,
		"CCompressedAnimQuaternion" => Codec.Quat48,
		"CCompressedFullQuaternion" => Codec.Quat128,
		"CCompressedStaticFloat" => Codec.StaticFloat,
		"CCompressedFullFloat" => Codec.Float,
		_ => Codec.Unsupported
	};

	private static float ReadFloat( ReadOnlySpan<byte> bytes ) => BinaryPrimitives.ReadSingleLittleEndian( bytes );
	private static float ReadHalf( ReadOnlySpan<byte> bytes ) => (float)BinaryPrimitives.ReadHalfLittleEndian( bytes );
	private static NumericsVector ReadFloat3( ReadOnlySpan<byte> bytes ) => new( ReadFloat( bytes ), ReadFloat( bytes[4..] ), ReadFloat( bytes[8..] ) );
	private static NumericsVector ReadHalf3( ReadOnlySpan<byte> bytes ) => new( ReadHalf( bytes ), ReadHalf( bytes[2..] ), ReadHalf( bytes[4..] ) );

	private static Quaternion ReadQuat48( ReadOnlySpan<byte> bytes )
	{
		static float Component( ushort word ) => ((word & 0x3FFF) - ((word & 0x4000) == 0 ? 16384 : 0)) * (0.70710677f / 16384f);
		var a = BinaryPrimitives.ReadUInt16LittleEndian( bytes );
		var b = BinaryPrimitives.ReadUInt16LittleEndian( bytes[2..] );
		var c = BinaryPrimitives.ReadUInt16LittleEndian( bytes[4..] );
		var x = Component( a );
		var y = Component( b );
		var z = Component( c );
		var missing = MathF.Sqrt( MathF.Max( 0f, 1 - x * x - y * y - z * z ) );
		if ( (c & 0x8000) != 0 )
			missing = -missing;
		var index = ((a >> 14) & 2) | (b >> 15);
		return index switch
		{
			0 => new( x, y, z, missing ),
			1 => new( missing, x, y, z ),
			2 => new( z, missing, x, y ),
			_ => new( y, z, missing, x )
		};
	}
}
