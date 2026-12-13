using System;

namespace Deadlock;

// Short-lived contact hazards have no spawn timer, reward or NPC targeting slot.
[Hide]
public sealed class DeadlockChaser : Component, Component.IDamageable
{
	internal float Speed, Age, Elapsed;
	internal int Ticks;

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( Networking.IsHost && Active && !Scene.IsEditor && hit.Attacker.IsValid() &&
			hit.Attacker.Scene == Scene && float.IsFinite( hit.Damage ) && hit.Damage > 0 )
			GameObject.Destroy();
	}
}

public sealed partial class DeadlockCritter
{
	public sealed class SwarmSettings
	{
		public int Count { get; set; }
		public int Immune { get; set; }
		public float Min { get; set; }
		public float Max { get; set; }
		public float SpeedMin { get; set; }
		public float SpeedMax { get; set; }
		public float Step { get; set; }
		public float Drop { get; set; }
		public float Lifetime { get; set; }
		public float Radius { get; set; }
		public float Height { get; set; }
		public float Scale { get; set; }
		public float Duration { get; set; }
		public float Dps { get; set; }
		public float Interval { get; set; }
		public float Fraction { get; set; }
		public string[] Runs { get; set; }
		public string Particle { get; set; }
		public int ParticleLimit { get; set; }
		public DeadlockMapAudioSource Attach { get; set; }
		public DeadlockMapAudioSource Release { get; set; }
		public DeadlockMapAudioSource Loop { get; set; }

		internal bool Valid => Count is > 0 and <= 8 && Min > 0 && Max >= Min && Max <= 2048 &&
			SpeedMin > 0 && SpeedMax >= SpeedMin && SpeedMax <= 500 && Step is > 0 and <= 64 &&
			Drop is > 0 and <= 2000 && Lifetime is > 0 and <= 20 && Radius is > 0 and <= 128 &&
			Height is > 0 and <= 192 && Scale is > 0 and <= 5 && Duration is > 0 and <= 20 &&
			Dps is > 0 and <= 50 && Interval is >= .05f and <= 10 && Fraction is >= 0 and <= 1;
	}

	private readonly List<DeadlockChaser> swarm = new();
	private DeadlockHero visitor;
	private PlayerController player;
	private int dash;
	[Sync( SyncFlags.FromHost )] public int Attached { get; private set; }
	[Sync( SyncFlags.FromHost )] private GameObject Victim { get; set; }
	private readonly List<GameObject> marks = new();
	private SoundHandle loop;
	private int lastCount;

	private bool Eligible() => Victim.IsValid() && Victim.Scene == Scene && Victim.Active &&
		(visitor is null ? player.IsValid() && player.Active && Victim.GetComponent<IDamageable>() is not null :
			visitor.IsValid() && visitor.Active && visitor.Health > 0 && visitor.Data is { } profile &&
			(Data.Swarm.Immune <= 0 || profile.HeroId != Data.Swarm.Immune));

	private void StartSwarm( GameObject attacker )
	{
		if ( Data.Swarm is not { Valid: true } s || swarm.Count > 0 || Data.Alternate is not { IsError: false } model ) return;
		visitor = attacker.GetComponentInParent<DeadlockHero>();
		player = attacker.GetComponentInParent<PlayerController>();
		Victim = visitor?.GameObject ?? player?.GameObject;
		if ( !Eligible() ) { ClearSwarm(); return; }
		dash = visitor?.DashSerial ?? 0;
		var origin = Victim.WorldPosition;
		var phase = Random.Shared.NextSingle() * 360;
		model.TryGetData<DeadlockLegacySequences>( out var sequences );
		var runs = sequences?.Clips.Where( c => s.Runs?.Contains( c.Name ) == true ).ToArray();
		for ( int i = 0; i < s.Count; i++ )
		{
			var dir = Rotation.FromYaw( phase + 360f * i / s.Count ).Forward;
			var point = origin + dir * MathX.Lerp( s.Min, s.Max, Random.Shared.NextSingle() );
			if ( !Ground( point, s.Step * 3, out var pos ) ) continue;
			var go = new GameObject( false, "Contact hazard" );
			go.Tags.Add( "swarm" );
			go.NetworkMode = NetworkMode.Object;
			go.Network.SetOwnerTransfer( OwnerTransfer.Fixed );
			go.WorldPosition = pos;
			go.WorldRotation = Rotation.LookAt( -dir );
			go.WorldScale = Vector3.One * s.Scale;
			var member = go.Components.Create<DeadlockChaser>();
			member.Speed = MathX.Lerp( s.SpeedMin, s.SpeedMax, Random.Shared.NextSingle() );
			var body = go.Components.Create<SkinnedModelRenderer>();
			body.Model = model;
			body.UseAnimGraph = false;
			if ( runs is { Length: > 0 } )
			{
				body.Sequence.Name = runs[i % runs.Length].Name;
				body.Sequence.Looping = true;
			}
			var box = go.Components.Create<BoxCollider>();
			box.Center = model.Bounds.Center;
			box.Scale = model.Bounds.Size;
			go.Enabled = true;
			if ( Networking.IsActive && !go.NetworkSpawn( true, null ) ) go.Destroy();
			else swarm.Add( member );
		}
		if ( swarm.Count == 0 ) ClearSwarm();
	}

	private bool Ground( Vector3 at, float depth, out Vector3 foot )
	{
		var floor = Scene.Trace.Ray( at + Vector3.Up * Data.Swarm.Step, at + Vector3.Down * depth )
			.IgnoreGameObjectHierarchy( Victim ).WithoutTags( "trigger", "swarm" ).Run();
		foot = floor.EndPosition;
		return floor.Hit && !floor.StartedSolid && floor.Normal.z > .7f;
	}

	private bool Chase( DeadlockChaser m, SwarmSettings s )
	{
		var from = m.WorldPosition;
		var delta = Victim.WorldPosition - from;
		var flat = delta.WithZ( 0 );
		var contact = flat.Length <= s.Radius && Math.Abs( delta.z ) <= s.Height;
		var up = Vector3.Up * 7;
		var step = flat.Normal * Math.Min( flat.Length, Time.Delta * m.Speed );
		var end = contact ? Victim.WorldPosition + up : from + up + step;
		var sweep = Scene.Trace.Sphere( 5, from + up, end ).IgnoreGameObjectHierarchy( Victim )
			.WithoutTags( "trigger", "swarm" ).Run();
		if ( sweep.Hit || sweep.StartedSolid ) return false;
		if ( contact ) return true;
		if ( flat.Length > .01f && Ground( from + step, s.Drop * Time.Delta + 1, out var next ) )
		{
			m.WorldRotation = Rotation.LookAt( flat );
			m.WorldPosition = next;
		}
		return false;
	}

	private void UpdateSwarm()
	{
		if ( !Networking.IsHost || Scene.IsEditor || Data?.Swarm is not { Valid: true } s || !Eligible() )
		{
			ClearSwarm();
			return;
		}
		int drop = 0;
		if ( visitor is not null && dash != visitor.DashSerial )
		{
			dash = visitor.DashSerial;
			drop = (int)MathF.Ceiling( Attached * s.Fraction );
			if ( drop > 0 ) DeadlockMapAudio.PlayAt( s.Release, Victim.WorldPosition );
		}
		int ticks = 0, count = 0;
		for ( int i = swarm.Count - 1; i >= 0; i-- )
		{
			var m = swarm[i];
			if ( !m.IsValid() ) { swarm.RemoveAt( i ); continue; }
			if ( m.GameObject.Enabled )
			{
				m.Age += Time.Delta;
				if ( m.Age >= s.Lifetime ) { Remove( i ); continue; }
				if ( !Chase( m, s ) ) continue;
				m.GameObject.Enabled = false;
			}
			else
			{
				if ( drop > 0 ) { drop--; Remove( i ); continue; }
				m.Elapsed += Time.Delta;
				int due = (int)((Math.Min( m.Elapsed, s.Duration ) + .00001f) / s.Interval);
				ticks += due - m.Ticks;
				m.Ticks = due;
				if ( m.Elapsed >= s.Duration ) { Remove( i ); continue; }
			}
			count++;
		}
		Attached = count;
		if ( ticks > 0 && (visitor as IDamageable ?? Victim.GetComponent<IDamageable>()) is { } receiver )
			receiver.OnDamage( new DamageInfo { Damage = ticks * s.Dps * s.Interval, Attacker = GameObject, Position = Victim.WorldPosition } );
		if ( swarm.Count == 0 || !Eligible() ) ClearSwarm();
	}

	private void Remove( int index )
	{
		var member = swarm[index];
		swarm.RemoveAt( index );
		if ( member.IsValid() ) member.GameObject.Destroy();
	}

	private void ClearSwarm()
	{
		while ( swarm.Count > 0 ) Remove( swarm.Count - 1 );
		if ( Networking.IsHost ) { Attached = 0; Victim = null; }
		visitor = null;
		player = null;
		ClearPresentation();
	}

	private void ClearPresentation()
	{
		foreach ( var mark in marks ) if ( mark.IsValid() ) mark.Destroy();
		marks.Clear();
		loop?.Stop();
		loop = null;
		lastCount = 0;
	}

	private void PresentSwarm()
	{
		if ( Attached <= 0 || !Victim.IsValid() || Data?.Swarm is not { } s )
		{
			ClearPresentation();
			return;
		}
		var pos = Victim.WorldPosition;
		if ( lastCount < Attached ) DeadlockMapAudio.PlayAt( s.Attach, pos );
		if ( lastCount == 0 ) loop = DeadlockMapAudio.PlayAt( s.Loop, pos );
		if ( loop is not null ) loop.Position = pos;
		lastCount = Attached;
		int wanted = Math.Clamp( s.ParticleLimit, 0, Attached );
		while ( marks.Count > wanted )
		{
			if ( marks[^1].IsValid() ) marks[^1].Destroy();
			marks.RemoveAt( marks.Count - 1 );
		}
		if ( marks.Count >= wanted || string.IsNullOrEmpty( s.Particle ) || DeadlockParticleSystem.Load( s.Particle ) is not { } fx ) return;
		while ( marks.Count < wanted )
		{
			var mark = new GameObject( Victim, false, "Contact effect" );
			mark.NetworkMode = NetworkMode.Never;
			mark.LocalPosition = Vector3.Up * (10 + 6 * marks.Count);
			mark.Components.Create<DeadlockParticleEffect>().Particle = fx;
			mark.Enabled = true;
			marks.Add( mark );
		}
	}
}
