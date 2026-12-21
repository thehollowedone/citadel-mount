namespace Deadlock;

/// <summary>Local shop music and optional greetings inside the map's player-contact trigger.</summary>
[Hide]
public sealed partial class DeadlockShopAudio : Component
{
	[Property] public DeadlockMapAudioSource Source { get; set; }
	[Property] public DeadlockMapAudioSource MenuMusic { get; set; }
	[Property] public Dictionary<string, DeadlockMapAudioSource> Cues { get; set; } = [];
	private SoundHandle cue, layer, hover;
	private bool menu;
	private float retryAt;

	internal void PlayCue( string key )
	{
		if ( !Active || Application.IsDedicatedServer || !Cues.TryGetValue( key, out var source ) ) return;
		if ( key.StartsWith( "Mod.Hover.", System.StringComparison.Ordinal ) )
		{
			hover?.Stop( .05f );
			hover = DeadlockMapAudio.PlayAt( source, WorldPosition );
			return;
		}
		cue?.Stop( .05f );
		layer?.Stop( .05f );
		cue = DeadlockMapAudio.PlayAt( source, WorldPosition );
		layer = Cues.TryGetValue( key + ".Layer", out var extra ) ? DeadlockMapAudio.PlayAt( extra, WorldPosition ) : null;
	}

	internal void SetMenu( bool open )
	{
		if ( menu == open || !Active || Application.IsDedicatedServer ) return;
		menu = open;
		if ( open && visiting ) greeted = true;
		hover?.Stop( .05f );
		PlayCue( open ? "Enter" : "Exit" );
		if ( Source != null ) return;
		if ( open ) StartMusic( MenuMusic );
		else StopMusic();
	}
	[Property] public Vector3 AudioOffset { get; set; }
	[Property] public DeadlockMapAudioSource[] Calls { get; set; } = [];
	[Property] public DeadlockMapAudioSource[] Departures { get; set; } = [];
	[Property] public Dictionary<string, DeadlockMapAudioSource[]> Purchases { get; set; } = [];
	private readonly Dictionary<string, int> lastPurchase = [];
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
		if ( !IsPlaying && Time.Now >= retryAt && (visiting || menu) )
			StartMusic( visiting && Source != null ? Source : menu ? MenuMusic : null );
		if ( farewell && !Speaking )
		{
			farewell = false;
			Speak( Departures, ref lastDeparture );
		}
		if ( !CanGreet || GetComponentInParent<DeadlockStore>() is { CoversHud: true } ) return;
		// The store draws the counter's prompt, the shop key and this line together; a trigger outside a
		// map that builds one still names its own.
		if ( GetComponentInParent<DeadlockStore>() is not { Active: true } )
			DeadlockInteractPrompt.Draw( this, [new( DeadlockHud.Key( null ), "Talk to shopkeeper" )] );
		if ( Input.Pressed( "Use" ) ) TryGreet();
	}

	public bool TryGreet()
	{
		if ( !visiting || !Speak( Calls, ref lastCall ) ) return false;
		greeted = true;
		return true;
	}

	internal void OnPurchase( string category )
	{
		// Keep immediate feedback on the UI channel. A purchase during an
		// existing line must not interrupt it or queue a stale reaction.
		if ( !menu || !visiting || Speaking || string.IsNullOrEmpty( category ) ||
			!Purchases.TryGetValue( category, out var choices ) ) return;
		int last = lastPurchase.GetValueOrDefault( category, -1 );
		if ( Speak( choices, ref last ) ) lastPurchase[category] = last;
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
			if ( menu ) SetMenu( false );
			StopMusic();
			return;
		}

		farewell = false;
		visiting = true;
		StartMusic( Source );
	}

	private void StopMusic()
	{
		if ( current == null ) return;
		fading?.Stop();
		fading = current;
		current = null;
		fading.Stop( (Source ?? MenuMusic)?.FadeOut ?? 0 );
	}

	private void StartMusic( DeadlockMapAudioSource music )
	{
		if ( music == null || IsPlaying ) return;
		retryAt = Time.Now + 1;
		fading?.Stop();
		fading = null;
		current = DeadlockMapAudio.PlayAt( music, WorldTransform.PointToWorld( AudioOffset ) );
	}

	protected override void OnDisabled()
	{
		menu = false;
		cue?.Stop();
		layer?.Stop();
		hover?.Stop();
		cue = layer = hover = null;
		current?.Stop();
		fading?.Stop();
		voice?.Stop();
		farewell = false;
		visiting = greeted = false;
		current = fading = voice = null;
	}
}
