namespace Deadlock;

/// <summary>Local response to the Chinatown tower's connected props and vaults.</summary>
[Hide]
public sealed partial class DeadlockTowerBell : Component
{
	[Property] public DeadlockMapAudioSource Sound { get; set; }
	[Property] public SkinnedModelRenderer Renderer { get; set; }
	[Property] public Prop[] Breakables { get; set; } = [];
	[Property] public DeadlockPracticeTarget[] Vaults { get; set; } = [];
	public bool Playing => voice is { IsPlaying: true };
	private SoundHandle voice;
	private float[] lastDamage = [];
	private float remaining;
	private bool started;
	private bool reported;

	protected override void OnStart()
	{
		started = true;
		Listen();
	}

	protected override void OnEnabled()
	{
		if ( started ) Listen();
	}

	private void Listen()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer ) return;
		lastDamage = Vaults.Select( v => v.IsValid() ? v.DamageTaken : 0f ).ToArray();
		foreach ( var prop in Breakables )
		{
			if ( !prop.IsValid() ) continue;
			prop.OnPropBreak -= Ring;
			prop.OnPropBreak += Ring;
		}
	}

	protected override void OnUpdate()
	{
		if ( remaining > 0 ) remaining -= Time.Delta;
		// Track the synchronized damage counter. Respawns decrease it and must stay silent.
		for ( int i = 0; i < lastDamage.Length && i < Vaults.Length; i++ )
		{
			if ( !Vaults[i].IsValid() ) continue;
			var current = Vaults[i].DamageTaken;
			if ( current > lastDamage[i] ) Ring();
			lastDamage[i] = current;
		}
	}

	private void Ring()
	{
		if ( !Active || remaining > 0 || Sound is null ) return;
		// The installed bell_tower prefab gates the next swing for 30 seconds.
		remaining = 30;
		Swing();
		var tracks = Sound.Tracks.Select( SoundFile.Load ).Where( s => s is { IsValid: true } ).ToList();
		if ( tracks.Count == 0 ) return;
		voice?.Stop();
		voice = DeadlockMapAudio.Play( Sound, tracks, WorldPosition, Sound.Volume, 0 );
	}

	// The map names the bell's idle, so the mount imports this model's embedded clips and the swing travels in
	// the same block. A bell that cannot play it names the missing link instead of ringing silently.
	private void Swing()
	{
		const string swing = "chinatown_bell_large_01_swing";
		if ( Renderer.IsValid() && Renderer.Model is { } model && model.TryGetData<DeadlockLegacySequences>( out var clips ) &&
			clips.Clips.Any( x => x.Name == swing ) )
		{
			Renderer.Sequence.Name = swing;
			Renderer.Sequence.Looping = false;
			Renderer.Sequence.TimeNormalized = 0;
			return;
		}

		if ( reported ) return;
		reported = true;
		Log.Warning( Renderer.IsValid()
			? $"Tower bell: the model '{Renderer.Model?.ResourcePath}' carries no {swing} clip, so it rings without swinging."
			: $"Tower bell: no SkinnedModelRenderer is bound, so {swing} has nothing to play." );
	}

	protected override void OnDisabled()
	{
		foreach ( var prop in Breakables )
			if ( prop.IsValid() ) prop.OnPropBreak -= Ring;
		voice?.Stop();
		voice = null;
		lastDamage = [];
	}
}
