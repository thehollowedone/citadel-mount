using System;

namespace Deadlock;

public sealed class DeadlockShowButton : Component, Component.IPressable
{
	[Property] public DeadlockFireworks Show { get; set; }
	[Property] public float Distance { get; set; }
	private const string ActionLabel = "Start fireworks";
	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) =>
		DeadlockHud.Tooltip( this, e, new IPressable.Tooltip( ActionLabel, "celebration", null ) );
	void IPressable.Look( IPressable.Event e ) => DeadlockHud.Look( this, e, ActionLabel );
	bool IPressable.Press( IPressable.Event e ) => e.Source.IsValid() && e.Source.WorldPosition.Distance( WorldPosition ) <= Distance
		&& Show.IsValid() && Show.Begin();
}

public sealed partial class DeadlockFireworks : Component
{
	public sealed class Cue
	{
		[Property] public GameObject Anchor { get; set; }
		[Property] public float Delay { get; set; }
		[Property] public float Duration { get; set; }
		[Property] public float Min { get; set; }
		[Property] public float Max { get; set; }
		[Property] public string[] Effects { get; set; } = [];
		[Property] public string Clip { get; set; }
		internal float Next;
	}

	[Property] public List<Cue> Cues { get; set; } = [];
	[Property] public DeadlockMapAudioSource Bed { get; set; }
	[Property] public DeadlockMapAudioSource Boom { get; set; }
	[Property] public bool PlayAtStart { get; set; }
	[Sync( SyncFlags.FromHost )] public int Run { get; private set; }
	public int Bursts { get; private set; }
	private int seen;
	private float elapsed, end, nextSound;
	private readonly List<(GameObject Object, float Until)> live = [];
	private SoundHandle music, sound;
	private Random random;

	protected override void OnStart()
	{
		if ( PlayAtStart ) Begin();
	}

	public bool Begin()
	{
		if ( !Networking.IsHost || !Active || Scene.IsEditor || Cues.Count == 0 || Run != seen || elapsed < end ) return false;
		Run++;
		return true;
	}


	protected override void OnUpdate()
	{
		if ( Scene.IsEditor || Run == 0 ) return;
		// Run is the show's whole cue: each peer times the sequence off its own receipt of it. An absolute
		// host start time would be measured against a session clock that is not the same on two machines.
		if ( Run != seen )
		{
			seen = Run;
			random = new Random( seen );
			elapsed = nextSound = 0;
			Bursts = 0;
			end = 120;
			foreach ( var cue in Cues )
			{
				cue.Next = cue.Delay;
				end = Math.Max( end, cue.Delay + cue.Duration );
			}
			music = DeadlockMapAudio.PlayAt( Bed, Scene.Camera?.WorldPosition ?? WorldPosition );
		}
		if ( elapsed >= end && live.Count == 0 ) return;
		elapsed += Time.Delta;
		for ( int i = live.Count - 1; i >= 0; i-- )
		{
			if ( elapsed < live[i].Until ) continue;
			if ( live[i].Object.IsValid() ) live[i].Object.Destroy();
			live.RemoveAt( i );
		}
		if ( elapsed >= end )
		{
			music?.Stop( .3f );
			music = null;
			return;
		}
		foreach ( var cue in Cues )
		{
			if ( !cue.Anchor.IsValid() || elapsed < cue.Next || elapsed >= cue.Delay + cue.Duration ) continue;
			cue.Next = elapsed + Math.Max( .25f, cue.Min + random.NextSingle() * (cue.Max - cue.Min) );
			var effect = cue.Effects.Length > 0 ? cue.Effects[random.Next( cue.Effects.Length )] : null;
			if ( Application.IsDedicatedServer || live.Count >= 48 ) continue;
			if ( !string.IsNullOrEmpty( cue.Clip ) && cue.Anchor.GetComponent<SkinnedModelRenderer>() is { } skin
				&& skin.Model.TryGetData<DeadlockLegacySequences>( out var clips ) && clips.Clips.Any( c => c.Name == cue.Clip ) )
			{
				skin.UseAnimGraph = false;
				skin.Sequence.Name = cue.Clip;
				skin.Sequence.Looping = false;
				skin.Sequence.TimeNormalized = 0;
			}
			var host = new GameObject( cue.Anchor, true, "Winter burst" );
			host.NetworkMode = NetworkMode.Never;
			host.LocalPosition = Vector3.Zero;
			live.Add( (host, elapsed + 4) );
			if ( !Attach( host, effect ) )
			{
				Attach( host, "particles/event/winter/fireworks_rocket_explode_fish.vpcf", true );
				Attach( host, "particles/event/winter/fireworks_rocket_explode_flash.vpcf", true );
			}
			Bursts++;
			if ( elapsed < nextSound ) continue;
			nextSound = elapsed + .6f;
			sound?.Stop( .1f );
			sound = DeadlockMapAudio.PlayAt( Boom, host.WorldPosition );
			if ( sound is not null ) sound.DistanceAttenuation = true;
		}
	}

	private static bool Attach( GameObject go, string path, bool burstAtAnchor = false )
	{
		if ( string.IsNullOrEmpty( path ) || DeadlockParticleSystem.Load( path ) is not { } particle ) return false;
		var fx = go.Components.Create<DeadlockParticleEffect>( false );
		fx.Particle = particle;
		fx.BurstAtAnchor = burstAtAnchor;
		// Without the rocket the two CPs read as black. Use the colors stored
		// alongside the effect's two CP providers for the standalone cue.
		if ( burstAtAnchor && path.EndsWith( "_fish.vpcf", StringComparison.Ordinal ) )
			fx.ControlPointValues = [
				new() { ControlPoint = 10, Value = new Vector3( 255, 52, 52 ) / 255f },
				new() { ControlPoint = 11, Value = new Vector3( 255, 177, 44 ) / 255f }
			];
		fx.Enabled = true;
		return true;
	}

	protected override void OnDisabled()
	{
		foreach ( var item in live ) if ( item.Object.IsValid() ) item.Object.Destroy();
		live.Clear();
		music?.Stop();
		sound?.Stop();
		elapsed = end;
	}
}
