using System;

namespace Deadlock;

/// <summary>The Hideout locomotive and its linked wagons travel the same closed, map-local track.</summary>
[Hide]
public sealed partial class DeadlockTrain : Component
{
	public sealed class Node
	{
		[Property] public Vector3 Position { get; set; }
		[Property] public Vector3 Incoming { get; set; }
		[Property] public Vector3 Outgoing { get; set; }
		[Property] public float Roll { get; set; }
		[Property] public float SetSpeed { get; set; }
	}

	[Property] public List<Node> Track { get; set; } = [];
	[Property] public List<GameObject> Cars { get; set; } = [];
	[Property] public float InitialSpeed { get; set; }
	[Property] public float AccelerateTime { get; set; }
	[Property] public float BrakeTime { get; set; }
	[Property] public ModelCollider Crossing { get; set; }
	[Property] public float StopDelay { get; set; }
	[Property] public float RestartDelay { get; set; }
	[Property] public SpotLight Headlight { get; set; }
	[Property] public DeadlockParticleEffect Beam { get; set; }
	[Property] public float BeamDelay { get; set; }

	public GameObject Engine => Cars.Count > 0 ? Cars[0] : null;
	public float Speed { get; private set; }
	public float SpeedLimit { get; private set; }
	public bool Moving => Speed > 0;
	public bool Blocked { get; private set; }
	public float Distance { get; private set; }
	public float Length => distances.Length == 0 ? 0 : distances[^1];

	// Arc length converts Hammer's speeds in units per second to a Bezier parameter. Only this
	// table uses line segments. Poses and tangents are evaluated on the cubic itself.
	private const int Samples = 48;
	private float[] distances = [];
	private float[] offsets = [];
	private readonly List<Collider> contacts = [];
	private float elapsed;
	private float contactTime;
	private bool braking;
	private bool beamStarted;

	protected override void OnStart()
	{
		if ( Scene.IsEditor || !Engine.IsValid() || Track.Count < 2 || Track.Count > 256 )
			return;

		distances = new float[Track.Count * Samples + 1];
		var previous = Track[0].Position;
		var nearest = Enumerable.Repeat( float.MaxValue, Cars.Count ).ToArray();
		offsets = new float[Cars.Count];
		for ( int i = 1; i < distances.Length; i++ )
		{
			var current = Evaluate( i - 1, 1, out _, out _ );
			var edge = current - previous;
			distances[i] = distances[i - 1] + edge.Length;
			for ( int car = 0; car < Cars.Count; car++ )
			{
				if ( !Cars[car].IsValid() || edge.LengthSquared < 1e-8f ) continue;
				var point = Cars[car].LocalPosition;
				var fraction = Math.Clamp( (point - previous).Dot( edge ) / edge.LengthSquared, 0, 1 );
				var error = point.DistanceSquared( previous + edge * fraction );
				if ( error >= nearest[car] ) continue;
				nearest[car] = error;
				offsets[car] = distances[i - 1] + edge.Length * fraction;
			}
			previous = current;
		}

		if ( !float.IsFinite( Length ) || Length < 1 ) { distances = []; return; }
		Distance = offsets[0] % Length;
		// A negative follow_other_mover_distance in the winter map preserves initial spacing.
		for ( int i = 0; i < offsets.Length; i++ )
			offsets[i] = (Distance - offsets[i] + Length) % Length;
		SpeedLimit = InitialSpeed;
		PlaceCars();
	}

	private Vector3 Evaluate( int sample, float fraction, out Vector3 tangent, out float roll )
	{
		var index = sample / Samples;
		var a = Track[index];
		var b = Track[(index + 1) % Track.Count];
		var t = (sample % Samples + fraction) / Samples;
		var u = 1f - t;
		var chord = b.Position - a.Position;
		tangent = u * u * a.Outgoing + 2 * u * t * (chord + b.Incoming - a.Outgoing) - t * t * b.Incoming;
		roll = a.Roll + (b.Roll - a.Roll) * t;
		return a.Position + chord * (t * t * (3 - 2 * t)) + 3 * u * t * (u * a.Outgoing + t * b.Incoming);
	}

	private void PlaceCars()
	{
		for ( int i = 0; i < offsets.Length && i < Cars.Count; i++ )
		{
			if ( !Cars[i].IsValid() ) continue;
			var distance = Distance - offsets[i];
			if ( distance < 0 ) distance += Length;
			var index = Array.BinarySearch( distances, distance );
			index = Math.Clamp( index >= 0 ? index : ~index - 1, 0, distances.Length - 2 );
			var span = distances[index + 1] - distances[index];
			var position = Evaluate( index, span > 0 ? (distance - distances[index]) / span : 0, out var tangent, out var roll );
			Cars[i].LocalPosition = position;
			if ( tangent.LengthSquared > 1e-8f )
				Cars[i].LocalRotation = Rotation.LookAt( tangent.Normal, Vector3.Up ) * Rotation.From( 0, 0, roll );
		}
	}

	private bool PlayerInCrossing()
	{
		if ( !Crossing.IsValid() || !Crossing.Active || !Crossing.IsTrigger ) return false;
		contacts.Clear();
		Crossing.GetTouching( contacts );
		foreach ( var collider in contacts )
		{
			if ( !collider.IsValid() || collider.IsTrigger ) continue;
			if ( collider.GameObject.Tags.Has( "player" ) || collider.GetComponentInParent<PlayerController>().IsValid()
				|| collider.GetComponentInParent<DeadlockHero>().IsValid() )
				return true;
		}
		// A character controller may overlap without registering a physics contact.
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
			if ( hero.TouchesVolume( Crossing ) ) return true;
		return false;
	}

	protected override void OnUpdate() => Step( Time.Delta );

	public void Step( float seconds )
	{
		if ( Length <= 0 || !Engine.IsValid() || seconds <= 0 || !float.IsFinite( seconds ) ) return;
		var touched = PlayerInCrossing();
		if ( touched != Blocked ) { contactTime = 0; Blocked = touched; }
		contactTime += seconds;
		elapsed += seconds;
		if ( contactTime >= (Blocked ? StopDelay : RestartDelay) ) braking = Blocked;

		var target = braking ? 0 : SpeedLimit;
		var ramp = target > Speed ? AccelerateTime : BrakeTime;
		var oldSpeed = Speed;
		Speed = ramp > 0 ? Speed.Approach( target, seconds * SpeedLimit / ramp ) : target;
		var next = Distance + (oldSpeed + Speed) * 0.5f * seconds;
		for ( int i = 0; i < Track.Count; i++ )
		{
			if ( Track[i].SetSpeed <= 0 ) continue;
			var mark = distances[i * Samples];
			if ( mark <= Distance ) mark += Length;
			if ( mark <= next ) SpeedLimit = Track[i].SetSpeed;
		}
		Distance = next % Length;
		if ( oldSpeed > 0 || Moving ) PlaceCars();

		if ( !beamStarted && elapsed >= BeamDelay && Beam.IsValid() )
		{
			Beam.Play();
			beamStarted = true;
		}
		// The mover selects medium_strobe on stop and restores steady light as the crossing clears.
		if ( Headlight.IsValid() )
			Headlight.Enabled = Moving || !Blocked || contactTime % 0.5f < 0.25f;
	}
}
