using System;

namespace Deadlock;

/// <summary>One host-controlled pickup per map spawner. Only presentation runs on clients.</summary>
[Hide]
public sealed partial class DeadlockFloatingHealth : Component
{
	[Property] public float Delay { get; set; }
	[Property] public float Respawn { get; set; }
	[Property] public float Duration { get; set; }
	[Property] public float Percent { get; set; }
	[Property] public float Radius { get; set; }
	[Property] public bool CheckSight { get; set; }
	[Property] public string Ambient { get; set; }
	[Property] public string Claim { get; set; }
	[Property] public string Gained { get; set; }
	[Property] public DeadlockMapAudioSource VacuumSound { get; set; }
	[Property] public DeadlockMapAudioSource PickupSound { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Available { get; private set; }
	[Sync( SyncFlags.FromHost )] public GameObject Recipient { get; private set; }

	private const float Flight = 0.45f;
	private float wait, scan, elapsed, amount, flightTime;
	private Component patient;
	private GameObject visual;
	private SoundHandle sound;
	private int state = -1;

	protected override void OnStart() => wait = Delay;

	protected override void OnUpdate()
	{
		if ( Scene.IsEditor ) return;
		if ( Networking.IsHost && !IsProxy ) Advance();
		if ( !Application.IsDedicatedServer ) Present();
	}

	internal static bool ReadHealth( Component pawn, out float health, out float maximum )
	{
		health = maximum = 0;
		if ( pawn is DeadlockHero hero )
		{
			if ( !hero.IsValid() || !hero.Active || !(hero.Health > 0 && hero.Health < hero.MaxHealth) ) return false;
			health = hero.Health;
			maximum = hero.MaxHealth;
			return true;
		}
		if ( !pawn.IsValid() || !pawn.Active || Game.TypeLibrary.GetType<Component>( "Player" ) is not { } type ||
			type.GetProperty( "Health" )?.GetValue( pawn ) is not float hp ||
			type.GetProperty( "MaxHealth" )?.GetValue( pawn ) is not float max ||
			!(hp > 0 && hp < max) || !float.IsFinite( max ) ) return false;
		health = hp;
		maximum = max;
		return true;
	}

	private void Advance()
	{
		if ( !Available )
		{
			if ( patient.IsValid() )
			{
				if ( ReadHealth( patient, out var hp, out var max ) )
				{
					// Pay only the fraction of the duration elapsed, including the final partial frame.
					var step = Math.Min( Time.Delta, Duration - elapsed );
					var updated = Math.Min( max, hp + amount * (step / Duration) );
					if ( patient is DeadlockHero hero ) hero.Heal( updated - hp );
					else Game.TypeLibrary.GetType<Component>( "Player" ).GetProperty( "Health" ).SetValue( patient, updated );
					elapsed += step;
					if ( elapsed >= Duration || updated >= max ) patient = null;
				}
				else patient = null;
			}
			if ( (wait -= Time.Delta) > 0 ) return;
			Available = true;
			Recipient = null;
			patient = null;
		}

		if ( patient is not null )
		{
			if ( !ReadHealth( patient, out _, out var max ) || patient.GameObject != Recipient )
			{
				patient = null;
				Recipient = null;
				return;
			}
			if ( (elapsed += Time.Delta) < Flight ) return;
			Available = false;
			wait = Respawn;
			amount = max * (Percent / 100f);
			elapsed = 0;
			return;
		}

		if ( (scan -= Time.Delta) > 0 ) return;
		scan = 0.1f;
		var best = Radius * Radius;
		var type = Game.TypeLibrary.GetType<Component>( "Player" );
		void Consider( Component actor )
		{
			if ( !actor.Active ) return;
			var center = actor.WorldPosition + Vector3.Up * (36f * actor.WorldScale.z);
			var distance = WorldPosition.DistanceSquared( center );
			if ( !(distance <= best) ) return;
			var pawn = actor is PlayerController
				? actor.GameObject.Components.Get( type.TargetType, FindMode.Enabled | FindMode.InSelf ) : actor;
			if ( !ReadHealth( pawn, out _, out _ ) ) return;
			if ( CheckSight )
			{
				var trace = Scene.Trace.Ray( WorldPosition, center ).IgnoreGameObjectHierarchy( pawn.GameObject )
					.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
				if ( trace.Hit || trace.StartedSolid ) return;
			}
			best = distance;
			patient = pawn;
		}
		if ( type is not null )
			foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
				if ( pc.GameObject.Tags.Has( "player" ) ) Consider( pc );
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() ) Consider( hero );
		if ( !patient.IsValid() ) return;
		Recipient = patient.GameObject;
		elapsed = 0;
	}

	private void Present()
	{
		int next = Available ? (Recipient.IsValid() ? 2 : 1) : 0;
		if ( next != state )
		{
			if ( visual.IsValid() ) visual.Destroy();
			flightTime = 0;
			if ( next == 1 ) Show( Ambient, null );
			if ( next == 2 ) Show( Claim, VacuumSound );
			if ( next == 0 && state == 2 && Recipient.IsValid() ) Show( Gained, PickupSound );
			state = next;
		}
		if ( !visual.IsValid() || state == 1 ) return;
		flightTime += Time.Delta;
		if ( !Recipient.IsValid() || (state == 0 && flightTime >= 2f) )
		{
			visual.Destroy();
			return;
		}
		var t = state == 0 ? 1f : Math.Min( 1f, flightTime / Flight );
		var destination = Recipient.WorldPosition + Vector3.Up * (36f * Recipient.WorldScale.z);
		visual.WorldPosition = WorldPosition + (destination - WorldPosition) * (t * t) + Vector3.Up * (144f * t * (1 - t));
	}

	private void Show( string path, DeadlockMapAudioSource cue )
	{
		visual = new GameObject( GameObject, true, "Floating health" );
		visual.NetworkMode = NetworkMode.Never;
		if ( DeadlockParticleSystem.Load( path ) is { } particle )
		{
			var effect = visual.Components.Create<DeadlockParticleEffect>( false );
			effect.Particle = particle;
			effect.Enabled = true;
		}
		else if ( Available )
		{
			var cross = visual.Components.Create<TextRenderer>();
			cross.Billboard = TextRenderer.BillboardMode.Always;
			cross.TextScope = new TextRendering.Scope( "+", new Color( 0, 1, 0.8f ), 32 );
		}
		if ( cue?.Tracks is not { Length: > 0 } ) return;
		var tracks = cue.Tracks.Select( SoundFile.Load ).Where( s => s is { IsValid: true } ).ToList();
		if ( tracks.Count == 0 ) return;
		sound?.Stop( 0.05f );
		var position = !Available && Recipient.IsValid() ? Recipient.WorldPosition : WorldPosition;
		sound = DeadlockMapAudio.Play( cue, tracks, position, cue.Volume, 0 );
	}

	protected override void OnDisabled()
	{
		if ( visual.IsValid() ) visual.Destroy();
		sound?.Stop();
		state = -1;
	}
}
