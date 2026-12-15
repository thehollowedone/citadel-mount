using System;
using System.Buffers.Binary;
using System.IO;

namespace Sandbox.Mounting.Deadlock;

/// <summary>Reads the streaming payload and loop metadata from a version 5 Source 2 sound.</summary>
internal readonly record struct MapSoundData( byte[] Data, int Offset, int Length, string Format, int Channels, int Rate, int LoopStart, int LoopEnd )
{
	public static MapSoundData Read( byte[] bytes )
	{
		var file = new ResourceFile( bytes );
		var values = file.Version == 5 ? file.ReadKeyValues( "CTRL" )?.GetObject( "m_vSound" ) : null;
		if ( values is null )
			throw new NotSupportedException( "There is no supported sampled sound payload." );

		var offset = BinaryPrimitives.ReadInt32LittleEndian( bytes );
		var length = values.GetInt32( "m_nStreamingSize" );
		var format = values.GetString( "m_nFormat" );
		var rate = values.GetInt32( "m_nRate" );
		var channels = values.GetInt32( "m_nChannels" );
		var loop = values.GetInt32( "m_nLoopStart", -1 );
		var end = values.GetInt32( "m_nLoopEnd" );
		if ( offset < 16 || file.Blocks.Any( b => b.Size > 0 && b.Offset + (long)b.Size > offset ) ||
			length <= 0 || bytes.Length - (long)offset < length || channels is < 1 or > 2 || rate is < 8000 or > 192000 )
			throw new InvalidDataException( "Invalid sampled sound metadata." );
		if ( format is not ("MP3" or "PCM8" or "PCM16") )
			throw new NotSupportedException( $"Unsupported sampled sound format '{format}'." );

		var count = values.GetInt32( "m_nSampleCount" );
		(loop, end) = ResolveLoop( format, channels, length, count, loop, end );
		return new( bytes, offset, length, format, channels, rate, loop, end );
	}

	private static (int Start, int End) ResolveLoop( string format, int channels, int length, int count, int loop, int end )
	{
		if ( format != "MP3" )
		{
			var frameSize = channels * (format == "PCM8" ? 1 : 2);
			if ( length % frameSize != 0 )
				throw new InvalidDataException( "Incomplete PCM sound frame." );
			count = Math.Min( count, length / frameSize );
		}

		if ( loop < 0 || loop >= count )
			return (-1, 0);
		if ( end <= loop || end > count )
			end = count;
		return (loop, end);
	}
}
