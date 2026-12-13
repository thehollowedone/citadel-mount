namespace Deadlock;

/// <summary>One charge per occupied booth and a separate sound at the arrival marker.</summary>
[Hide]
public sealed class DeadlockTeleportAudio : Component
{
	[Property] public DeadlockMapAudioSource Enter { get; set; }
	[Property] public DeadlockMapAudioSource Buildup { get; set; }
	[Property] public DeadlockMapAudioSource Appear { get; set; }
	[Property] public Vector3 Offset { get; set; }

	private SoundHandle enter, buildup, appear;
	private bool charging;

	private SoundHandle Play( DeadlockMapAudioSource cue, Vector3 position )
	{
		var handle = DeadlockMapAudio.PlayAt( cue, position + Offset );
		if ( handle is not null ) handle.DistanceAttenuation = true;
		return handle;
	}

	internal void UpdateContact( bool occupied, GameObject arrival )
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer ) return;
		if ( charging != occupied )
		{
			charging = occupied;
			enter?.Stop( Enter?.FadeOut ?? 0 );
			buildup?.Stop( Buildup?.FadeOut ?? 0 );
			enter = occupied ? Play( Enter, WorldPosition ) : null;
			buildup = occupied ? Play( Buildup, WorldPosition ) : null;
		}
		if ( arrival.IsValid() )
		{
			appear?.Stop( Appear?.FadeOut ?? 0 );
			appear = Play( Appear, arrival.WorldPosition );
		}
	}

	internal void Stop()
	{
		charging = false;
		enter?.Stop();
		buildup?.Stop();
		appear?.Stop();
		enter = buildup = appear = null;
	}

	protected override void OnDisabled() => Stop();
}
