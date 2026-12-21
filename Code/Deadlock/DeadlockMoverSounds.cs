using System;

namespace Deadlock;

/// <summary>
/// The cues a <c>func_mover</c> names for its own travel: a start, a loop and a stop for each direction it can
/// move, and an arrival for the moment it comes to rest. <see cref="Step"/> is fed the mover's speed, so each
/// cue plays on the edge it belongs to and the loop voice is held only for as long as the mover rolls.
/// </summary>
public sealed class DeadlockMoverSounds
{
	[Property] public string Arrive { get; set; }
	[Property] public string LoopForward { get; set; }
	[Property] public string LoopReverse { get; set; }
	[Property] public string StartForward { get; set; }
	[Property] public string StartReverse { get; set; }
	[Property] public string StopForward { get; set; }
	[Property] public string StopReverse { get; set; }

	private DeadlockSoundVoice voice;
	private bool voiceForward, wasMoving, wasSlowing;
	private float retryAt;

	/// <summary>The seven keyvalues, read by name, so a loader names each key once.</summary>
	public static DeadlockMoverSounds Read( Func<string, string> key ) => new()
	{
		Arrive = key( "arrive_at_destination_sound" ),
		LoopForward = key( "loop_forward_sound" ),
		LoopReverse = key( "loop_reverse_sound" ),
		StartForward = key( "start_forward_sound" ),
		StartReverse = key( "start_reverse_sound" ),
		StopForward = key( "stop_forward_sound" ),
		StopReverse = key( "stop_reverse_sound" ),
	};

	/// <summary>Each cue under the key that names it, for a load report.</summary>
	public (string Key, string Event)[] Named() =>
	[
		("arrive_at_destination_sound", Arrive),
		("loop_forward_sound", LoopForward),
		("loop_reverse_sound", LoopReverse),
		("start_forward_sound", StartForward),
		("start_reverse_sound", StartReverse),
		("stop_forward_sound", StopForward),
		("stop_reverse_sound", StopReverse),
	];

	/// <summary>
	/// One step of the mover's travel. Above zero it is moving, and <paramref name="slowing"/> says it is aiming
	/// at a stop, so the stop cue plays as it decelerates and the arrival cue the step it reaches rest.
	/// </summary>
	public void Step( bool forward, float speed, bool slowing, GameObject mover, Vector3 at )
	{
		var moving = speed > 0;
		if ( moving && !wasMoving )
			DeadlockMapAudio.PlayEvent( forward ? StartForward : StartReverse, mover, at );
		if ( !moving && wasMoving )
			DeadlockMapAudio.PlayEvent( Arrive, mover, at );
		if ( moving && slowing && !wasSlowing )
			DeadlockMapAudio.PlayEvent( forward ? StopForward : StopReverse, mover, at );
		if ( moving )
			Sustain( forward, mover, at );
		else
			Release();
		wasMoving = moving;
		wasSlowing = slowing;
	}

	/// <summary>Stops the loop voice, for a mover torn down mid-travel.</summary>
	public void Silence() => Release();

	private void Sustain( bool forward, GameObject mover, Vector3 at )
	{
		if ( voice is { IsPlaying: true } && voiceForward == forward )
			return;

		if ( voiceForward != forward )
		{
			voiceForward = forward;
			retryAt = 0;
		}

		if ( Time.Now < retryAt )
			return;

		voice?.Stop();
		voice = DeadlockMapAudio.PlayEventLoop( forward ? LoopForward : LoopReverse, mover, at );
		// A loop the event table does not answer yet is asked again rather than every frame.
		if ( voice is null )
			retryAt = Time.Now + 1;
	}

	private void Release()
	{
		voice?.Stop();
		voice = null;
	}
}
