namespace Deadlock;

/// <summary>Local shop music and optional greetings inside the map's player-contact trigger.</summary>
[Hide]
public sealed partial class DeadlockShopAudio : Component
{
	[Property] public DeadlockMapAudioSource Source { get; set; }
	[Property] public Vector3 AudioOffset { get; set; }
	[Property] public DeadlockMapAudioSource[] Calls { get; set; } = [];
	[Property] public DeadlockMapAudioSource[] Departures { get; set; } = [];
	public bool IsPlaying => current is { IsPlaying: true };
	public bool Speaking => voice is { IsPlaying: true };

	private SoundHandle current;
	private SoundHandle fading;
	private SoundHandle voice;
	private bool visiting;
	private bool greeted;
	private bool farewell;
	public bool CanGreet => Active && visiting && !Speaking && Calls.Length > 0 && !Application.IsDedicatedServer;
	private int lastCall = -1;
	private int lastDeparture = -1;

	protected override void OnEnabled()
	{
		if ( GetComponent<DeadlockMapTrigger>()?.Inside == true )
			SetInside( true );
	}

	protected override void OnUpdate()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer ) return;
		if ( farewell && !Speaking )
		{
			farewell = false;
			Speak( Departures, ref lastDeparture );
		}
		if ( !CanGreet || GetComponentInParent<DeadlockStore>() is { Browsing: true } ) return;
		if ( Scene.Camera.IsValid() )
			Scene.Camera.Hud.DrawText( $"[{Input.GetButtonOrigin( "Use" ) ?? "Use"}] Talk to shopkeeper", 18, Color.White,
				new Vector2( Screen.Width * .5f, Screen.Height * .68f ), TextFlag.Center );
		if ( Input.Pressed( "Use" ) ) TryGreet();
	}

	public bool TryGreet()
	{
		if ( !visiting || !Speak( Calls, ref lastCall ) ) return false;
		greeted = true;
		return true;
	}

	private bool Speak( DeadlockMapAudioSource[] choices, ref int last )
	{
		if ( !Active || Application.IsDedicatedServer || Speaking || choices.Length == 0 ) return false;
		var index = System.Random.Shared.Next( choices.Length );
		if ( choices.Length > 1 && index == last )
			index = (index + 1 + System.Random.Shared.Next( choices.Length - 1 )) % choices.Length;

		var line = choices[index];
		var tracks = line.Tracks.Select( SoundFile.Load ).Where( x => x is { IsValid: true } ).ToList();
		if ( tracks.Count == 0 ) return false;
		voice = DeadlockMapAudio.Play( line, tracks, WorldTransform.PointToWorld( AudioOffset ), line.Volume, 0 );
		if ( !Speaking ) return false;
		last = index;
		return true;
	}

	public void SetInside( bool inside )
	{
		if ( !inside || !Active || Application.IsDedicatedServer )
		{
			if ( visiting && greeted && !inside )
			{
				farewell = Speaking;
				if ( !farewell ) Speak( Departures, ref lastDeparture );
			}
			visiting = greeted = false;
			if ( current is not null )
			{
				fading?.Stop();
				fading = current;
				current = null;
				fading.Stop( Source?.FadeOut ?? 0f );
			}
			return;
		}

		farewell = false;
		visiting = true;
		if ( Source is null || IsPlaying ) return;
		var tracks = Source.Tracks.Select( SoundFile.Load ).Where( x => x is { IsValid: true } ).ToList();
		if ( tracks.Count == 0 ) return;
		fading?.Stop();
		fading = null;
		current = DeadlockMapAudio.Play( Source, tracks, WorldTransform.PointToWorld( AudioOffset ), Source.Volume, Source.FadeIn );
	}

	protected override void OnDisabled()
	{
		current?.Stop();
		fading?.Stop();
		voice?.Stop();
		farewell = false;
		visiting = greeted = false;
		current = fading = voice = null;
	}
}
