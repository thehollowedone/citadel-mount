using System;

namespace Deadlock;

[Hide]
public sealed partial class DeadlockHideoutClock : Component
{
	[Property] public DeadlockAnimator Animator { get; set; }
	[Property] public DeadlockMapAudioSource StartChime { get; set; }
	[Property] public DeadlockMapAudioSource HourChime { get; set; }
	[Property] public DeadlockMapAudioSource MinuteChime { get; set; }
	[Property] public float Interval { get; set; }
	[Property] public string HourGlow { get; set; }
	[Property] public string MinuteGlow { get; set; }

	private long minute = -1;
	private int strikes;
	private float poll, delay, lifetime;
	private SoundHandle sound;
	private GameObject glow;

	protected override void OnUpdate()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer || !Animator.IsValid() || !Animator.Renderer.IsValid() ) return;
		if ( glow.IsValid() && (lifetime -= Time.Delta) <= 0 ) glow.Destroy();
		if ( (poll -= Time.Delta) <= 0 )
		{
			poll = 0.25f;
			SetTime( DateTime.Now );
		}

		if ( strikes > 0 && (delay -= Time.Delta) <= 0 )
		{
			strikes--;
			delay = Interval;
			Chime( HourChime, HourGlow, "hour_hand_fx" );
		}
	}

	// The graph remaps a 12-hour dial and a 60-minute dial to separate pose clips.
	internal void SetTime( DateTime now )
	{
		var next = now.Ticks / TimeSpan.TicksPerMinute;
		if ( next == minute ) return;
		var hour = now.Hour % 12;
		Animator.SetFloat( "hour", hour + now.Minute / 60f );
		Animator.SetFloat( "minute", now.Minute );
		Animator.Step( 0 );

		// Never replay missed chimes on load, after suspend or when switching time zones.
		var tick = next == minute + 1;
		minute = next;
		strikes = 0;
		if ( !tick ) return;
		if ( now.Minute != 0 )
		{
			Chime( MinuteChime, MinuteGlow, "minute_hand_fx" );
			return;
		}

		Chime( StartChime, MinuteGlow, "minute_hand_fx" );
		strikes = hour == 0 ? 12 : hour;
		delay = Interval;
	}

	private void Chime( DeadlockMapAudioSource source, string path, string attachment )
	{
		sound?.Stop( 0.05f );
		sound = DeadlockMapAudio.PlayAt( source, WorldPosition );
		if ( glow.IsValid() ) glow.Destroy();
		if ( string.IsNullOrEmpty( path ) || DeadlockParticleSystem.Load( path ) is not { } particle ) return;
		glow = new GameObject( GameObject, false, "Clock glow" );
		glow.WorldTransform = Animator.Renderer.GetAttachment( attachment ) ?? WorldTransform;
		glow.Components.Create<DeadlockParticleEffect>().Particle = particle;
		lifetime = 2;
		glow.Enabled = true;
	}

	protected override void OnDisabled()
	{
		if ( glow.IsValid() ) glow.Destroy();
		sound?.Stop( 0 );
		sound = null;
		minute = -1;
		strikes = 0;
		poll = 0;
	}
}
