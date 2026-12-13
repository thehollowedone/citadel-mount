using System;
using System.IO;

namespace Sandbox.Mounting.Deadlock;

internal sealed class MapSoundLoader( string file ) : ResourceLoader<DeadlockMount>
{
	protected override object Load()
	{
		try
		{
			var sample = MapSoundData.Read( Host.ReadFile( file, 24 * 1024 * 1024 ) );
			var data = sample.Data.AsSpan( sample.Offset, sample.Length );
			SoundFile sound;
			if ( sample.Format == "MP3" )
			{
				sound = SoundFile.FromMp3( Path, data, new SoundFile.LoadOptions
				{
					Loop = sample.LoopStart >= 0,
					LoopStart = sample.LoopStart,
					LoopEnd = sample.LoopEnd,
				} );
			}
			else
			{
				sound = SoundFile.FromPcm( Path, data, new SoundFile.PcmOptions
				{
					Channels = sample.Channels,
					Rate = (uint)sample.Rate,
					Bits = sample.Format == "PCM8" ? 8 : 16,
					Loop = sample.LoopStart >= 0,
					LoopStart = sample.LoopStart,
					LoopEnd = sample.LoopEnd,
				} );
			}

			sound?.Preload();
			return sound;
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException or ArgumentException )
		{
			Log.Warning( $"Deadlock audio: couldn't load '{file}': {e.Message}" );
			return null;
		}
	}
}
