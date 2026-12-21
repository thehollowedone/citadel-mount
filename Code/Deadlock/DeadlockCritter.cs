using System;

namespace Deadlock;

/// <summary>Host-owned ambient spawn. It has no NPC faction, sensors or combat slot.</summary>
[Hide]
public sealed partial class DeadlockCritter : Component, Component.IDamageable
{
	public sealed class Settings
	{
		public Model Model { get; set; }
		public Model Alternate { get; set; }
		public SwarmSettings Swarm { get; set; }
		public float Health { get; set; }
		public int Reward { get; set; }
		public float Delay { get; set; }
		public float Respawn { get; set; }
		public float Chance { get; set; }
		public float Scale { get; set; } = 1;
		public float Radius { get; set; }
		public float SpeedMin { get; set; }
		public float SpeedMax { get; set; }
		public float Wait { get; set; }
		public string[] Runs { get; set; } = [];
		public string Effect { get; set; }
		public DeadlockMapAudioSource Sound { get; set; }
	}

	[Property] public Settings Data { get; set; }
	[Property] public DeadlockEncounters Encounters { get; set; }
	[Sync( SyncFlags.FromHost )] public float Health { get; private set; }

	/// <summary>The pool a hit empties, which is the entry's own health: what a listener reads to size the body.</summary>
	public float MaxHealth => Data?.Health ?? 0f;
	[Sync( SyncFlags.FromHost )] public bool Replaced { get; private set; }
	[Sync( SyncFlags.FromHost )] public Vector3 Offset { get; private set; }
	private Vector3 goal;
	private float waitUntil, speed;
	private SkinnedModelRenderer runner;
	private float ready, cleanup, retry;
	private GameObject visual, effect, recipient;
	private SoundHandle sound;
	private bool pending, shownAlternate;

	protected override void OnStart()
	{
		if ( Networking.IsHost && Data is not null && Encounters is { UseCampStartTimes: true } )
			ready = Time.Now + Math.Clamp( Data.Delay, 0, 3600 );
	}

	protected override void OnUpdate()
	{
		if ( swarm.Count > 0 ) UpdateSwarm();
		if ( !Application.IsDedicatedServer && (Attached > 0 || lastCount > 0) ) PresentSwarm();
		if ( Scene.IsEditor || Data?.Model is not { IsError: false } ) return;
		if ( effect.IsValid() && Time.Now >= cleanup ) effect.Destroy();
		if ( Networking.IsHost )
		{
			if ( pending && Time.Now >= retry ) Pay();
			if ( Health <= 0 && !pending && Time.Now >= ready )
			{
				Replaced = Data.Alternate is { IsError: false } && Random.Shared.NextSingle() < Data.Chance;
				Offset = goal = Vector3.Zero;
				waitUntil = 0;
				Health = Math.Clamp( Data.Health, 1, 10000 );
			}
		}
		if ( visual.IsValid() && (Health <= 0 || Replaced != shownAlternate) )
		{
			visual.Destroy();
			visual = null;
			if ( Health <= 0 ) Feedback();
		}
		if ( Health <= 0 ) return;
		if ( !visual.IsValid() ) Show();
		if ( Replaced ) Move();
	}

	private void Show()
	{
		shownAlternate = Replaced;
		var model = Replaced && Data.Alternate is { IsError: false } ? Data.Alternate : Data.Model;
		visual = new GameObject( GameObject, false, "Ambient creature" );
		visual.NetworkMode = NetworkMode.Never;
		visual.LocalScale = Vector3.One * (Replaced ? Data.Scale : 1);
		ModelRenderer body = model.BoneCount > 0 ? visual.Components.Create<SkinnedModelRenderer>() : visual.Components.Create<ModelRenderer>();
		body.Model = model;
		if ( body is SkinnedModelRenderer skin )
		{
			skin.UseAnimGraph = false;
			if ( model.TryGetData<DeadlockLegacySequences>( out var clips ) )
			{
				var clip = Replaced ? clips.Clips.FirstOrDefault( c => Data.Runs.Contains( c.Name ) )
					: clips.Clips.FirstOrDefault( c => c.Name.Contains( "idle", StringComparison.OrdinalIgnoreCase ) );
				if ( clip is not null )
				{
					skin.Sequence.Name = clip.Name;
					skin.Sequence.Looping = true;
					if ( Replaced ) runner = skin;
				}
			}
		}
		var hull = visual.Components.Create<BoxCollider>();
		hull.Static = !Replaced;
		hull.Center = model.Bounds.Center;
		hull.Scale = model.Bounds.Size;
		visual.Enabled = true;
	}

	// Keep each short run on the spawn's floor. A missing floor or obstructed
	// path leaves the creature in place until its next decision.
	private void Move()
	{
		if ( Networking.IsHost && Time.Now >= waitUntil && Data.Radius > 0 && Data.SpeedMin > 0 )
		{
			if ( goal == Offset )
			{
				var next = Rotation.FromYaw( Random.Shared.NextSingle() * 360 ).Forward * Data.Radius;
				var floor = Scene.Trace.Ray( WorldPosition + next + Vector3.Up * 12, WorldPosition + next + Vector3.Down * 12 )
					.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
				if ( floor.Hit && !floor.StartedSolid && floor.Normal.z > .8f )
				{
					next = floor.EndPosition - WorldPosition;
					var start = WorldPosition + Offset + Vector3.Up * 7;
					var path = Scene.Trace.Sphere( 5, start, start + next - Offset )
						.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
					if ( !path.Hit && !path.StartedSolid ) goal = next;
				}
				speed = MathX.Lerp( Data.SpeedMin, Data.SpeedMax, Random.Shared.NextSingle() );
			}
			var delta = goal - Offset;
			var step = speed * Time.Delta;
			Offset = delta.Length <= step ? goal : Offset + delta.Normal * step;
			if ( goal == Offset ) waitUntil = Time.Now + Math.Max( .05f, Data.Wait * Random.Shared.NextSingle() );
		}
		var position = WorldPosition + Offset;
		var direction = (position - visual.WorldPosition).WithZ( 0 );
		if ( runner.IsValid() ) runner.PlaybackRate = direction.LengthSquared > .001f ? 1 : 0;
		if ( direction.LengthSquared > .001f ) visual.WorldRotation = Rotation.LookAt( direction );
		visual.WorldPosition = position;
	}

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || Scene.IsEditor || !Active || Health <= 0 || !hit.Attacker.IsValid() ||
			hit.Attacker.Scene != Scene || !float.IsFinite( hit.Damage ) || hit.Damage <= 0 ) return;

		// Announced before it lands, so a listener can change or cancel it, then settled: the same pair a player and
		// an NPC raise, which is what lets anything that handles damage see a camp critter.
		var announced = DeadlockDamage.Damaging( GameObject, hit, hit.Damage );
		if ( announced.Cancelled ) return;
		var attacker = announced.Instigator;
		var amount = MathF.Max( 0f, announced.AcceptedDamage );
		Health = Math.Max( 0, Health - amount );
		DeadlockDamage.Damaged( GameObject, hit, attacker, amount );
		if ( Health > 0 ) return;
		var dying = DeadlockDamage.Dying( GameObject, hit, attacker );
		if ( dying.Cancelled )
		{
			Health = MathF.Max( Health, 1f );
			return;
		}

		DeadlockHero.ReportKill( GameObject, attacker );
		ready = Time.Now + Math.Clamp( Data.Respawn, 1, 3600 );
		recipient = attacker;
		if ( Replaced ) StartSwarm( recipient );
		Pay();
		DeadlockDamage.Died( GameObject, hit, attacker, null );
	}

	private void Pay()
	{
		pending = Data.Reward is > 0 and <= 10000 && !DeadlockSouls.Emit( GameObject, recipient.IsValid() ? recipient : null, Data.Reward, WorldPosition + Offset );
		retry = Time.Now + .25f;
		if ( !pending ) recipient = null;
	}

	private void Feedback()
	{
		if ( Application.IsDedicatedServer ) return;
		if ( !string.IsNullOrEmpty( Data.Effect ) && DeadlockParticleSystem.Load( Data.Effect ) is { } particle )
		{
			if ( effect.IsValid() ) effect.Destroy();
			effect = new GameObject( GameObject, false, "Critter hit" );
			effect.NetworkMode = NetworkMode.Never;
			effect.WorldPosition = WorldPosition + Offset;
			effect.Components.Create<DeadlockParticleEffect>().Particle = particle;
			effect.Enabled = true;
			cleanup = Time.Now + 3;
		}
		if ( Data.Sound?.Tracks is not { Length: > 0 } ) return;
		var files = Data.Sound.Tracks.Select( SoundFile.Load ).Where( f => f is { IsValid: true } ).ToList();
		if ( files.Count > 0 ) sound = DeadlockMapAudio.Play( Data.Sound, files, WorldPosition + Offset, Data.Sound.Volume, 0 );
	}

	protected override void OnDisabled()
	{
		ClearSwarm();
		if ( visual.IsValid() ) visual.Destroy();
		if ( effect.IsValid() ) effect.Destroy();
		sound?.Stop();
	}
}
