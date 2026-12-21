using System;

namespace Deadlock;

/// <summary>
/// The Hideout locomotive and its linked wagons travel the same closed, map-local track. The map hangs the
/// locomotive, its wagons and the helper riding with them off the movers by <c>parentname</c>, so those ride by
/// being children. Anything standing on a car has no such parent: the deck carries it by hand here.
/// </summary>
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

	/// <summary>The mover's <c>move_type</c>: a closed loop, a there-and-back path, or one trip to the end.</summary>
	public enum Travel
	{
		Loop,
		Oscillate,
		StopAtEnd,
	}

	[Property] public List<Node> Track { get; set; } = [];
	[Property] public List<GameObject> Cars { get; set; } = [];
	[Property] public float InitialSpeed { get; set; }
	[Property] public float AccelerateTime { get; set; }
	[Property] public float BrakeTime { get; set; }
	[Property] public Travel MoveType { get; set; }
	[Property] public bool StartsMoving { get; set; } = true;
	[Property] public DeadlockMoverCurve StartCurve { get; set; }
	[Property] public DeadlockMoverCurve StopCurve { get; set; }
	[Property] public List<DeadlockMoverSounds> CarSounds { get; set; } = [];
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
	public int Direction { get; private set; } = 1;
	public float Distance { get; private set; }
	public float Length => distances.Length == 0 ? 0 : distances[^1];

	// Arc length converts Hammer's speeds in units per second to a Bezier parameter. Only this
	// table uses line segments. Poses and tangents are evaluated on the cubic itself.
	private const int Samples = 48;
	private float[] distances = [];
	private float[] offsets = [];
	private Transform[] deck = [];
	private readonly List<Collider> contacts = [];
	private float elapsed;
	private float contactTime;
	private bool braking;
	private bool started;
	private bool ended;
	private bool beamStarted;
	private float rampFrom;
	private float rampTo;
	private float rampSeconds;
	private float rampElapsed;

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
		started = StartsMoving;
		PlaceCars();
		Remember();
	}

	/// <summary>
	/// The mover's <c>Start</c> input. An entity that names <c>starts_moving</c> 0 stands where the map placed
	/// it at zero speed until this arrives; the four shipped movers name 1 and start on their first step.
	/// </summary>
	public void Start() => started = true;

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
				Cars[i].LocalRotation = Rotation.LookAt( tangent.Normal * Direction, Vector3.Up ) * Rotation.From( 0, 0, roll );
		}
	}

	/// <summary>
	/// The game lets the mover carry its riders: they are its children, so its transform moves them. A car's
	/// transform is written here instead, which nothing resting on top of it follows, so each body standing on a
	/// car is moved into that car's new frame by hand.
	/// </summary>
	private void Carry()
	{
		if ( deck.Length == 0 ) return;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( !player.Active || player.IsProxy || !player.IsOnGround || player.GroundComponent is not { } ground ) continue;
			if ( !Deck( ground.GameObject, out var car ) ) continue;
			Shift( player.GameObject, car );
		}
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
		{
			if ( !hero.Active || hero.IsProxy || hero.Controller is not { IsValid: true, IsOnGround: true } walker ||
				hero.GetComponent<PlayerController>().IsValid() || walker.GroundCollider is not { } ground ) continue;
			if ( !Deck( ground.GameObject, out var car ) ) continue;
			Shift( hero.GameObject, car );
		}
		Remember();
	}

	/// <summary>The car whose deck the body stands on, counting the props and colliders the car owns.</summary>
	private bool Deck( GameObject ground, out int car )
	{
		for ( var node = ground; node.IsValid(); node = node.Parent )
		{
			for ( int i = 0; i < deck.Length && i < Cars.Count; i++ )
			{
				if ( !Cars[i].IsValid() || Cars[i] != node ) continue;
				car = i;
				return true;
			}
		}
		car = -1;
		return false;
	}

	private void Shift( GameObject body, int car )
	{
		var local = deck[car].PointToLocal( body.WorldPosition );
		body.WorldPosition = Cars[car].WorldTransform.PointToWorld( local );
		body.Transform.ClearInterpolation();
	}

	private void Remember()
	{
		if ( deck.Length != Cars.Count ) deck = new Transform[Cars.Count];
		for ( int i = 0; i < Cars.Count; i++ )
			if ( Cars[i].IsValid() ) deck[i] = Cars[i].WorldTransform;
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

	protected override void OnDisabled()
	{
		foreach ( var cue in CarSounds )
			cue?.Silence();
	}

	/// <summary>
	/// One step of a speed ramp toward <paramref name="target"/>, on the curve the mover's entity named:
	/// <c>m_startCurve</c> while speeding up, <c>m_stopCurve</c> while slowing. The entity's
	/// <c>time_to_reach_max_speed</c> and <c>time_to_reach_zero_speed</c> span a ramp from rest to its own
	/// <c>speed</c>, so a speed change of less than that takes the share of the time it covers and a node's
	/// SetSpeed moves the target without changing the rate.
	/// </summary>
	private float Ramped( float target, float baseTime, float seconds )
	{
		if ( !float.IsFinite( target ) )
			return Speed;

		// The schema pairs each authored time with a computed distance to reach that speed, which for a
		// constant-acceleration ramp is speed·time/2: the shipped engine's 100 over 2 s is 50 units/s² and
		// 100 units of travel. m_flSpeed is the mover's only authored speed, so the rate is its own.
		var rate = baseTime > 0 ? InitialSpeed / baseTime : 0;
		if ( rate <= 0 )
			return target;

		// Keyed on the target alone: a node's SetSpeed that lands while braking would otherwise restart the
		// stop and carry it past time_to_reach_zero_speed.
		if ( target != rampTo )
		{
			rampFrom = Speed;
			rampTo = target;
			rampSeconds = MathF.Abs( target - rampFrom ) / rate;
			rampElapsed = 0;
		}

		if ( rampSeconds <= 0 )
			return target;

		rampElapsed = MathF.Min( rampSeconds, rampElapsed + seconds );
		var trip = rampElapsed / rampSeconds;
		var speed = target >= rampFrom
			? rampFrom + (target - rampFrom) * (StartCurve?.Evaluate( trip ) ?? trip)
			: target + (rampFrom - target) * (StopCurve?.Evaluate( trip ) ?? (1 - trip));
		return Math.Clamp( speed, MathF.Min( rampFrom, target ), MathF.Max( rampFrom, target ) );
	}

	/// <summary>
	/// The path parameter after travelling to <paramref name="next"/>, on the route the mover's
	/// <c>move_type</c> names. Oscillate turns the train at each end; stop-at-end holds the last node.
	/// </summary>
	private float Advance( float next )
	{
		switch ( MoveType )
		{
			case Travel.Oscillate:
				if ( next > Length ) { Direction = -Direction; next = 2 * Length - next; }
				else if ( next < 0 ) { Direction = -Direction; next = -next; }
				return Math.Clamp( next, 0, Length );
			case Travel.StopAtEnd:
				if ( next < Length ) return next;
				ended = true;
				return Length;
			default:
				next %= Length;
				return next < 0 ? next + Length : next;
		}
	}

	public void Step( float seconds )
	{
		if ( Length <= 0 || !Engine.IsValid() || seconds <= 0 || !float.IsFinite( seconds ) ) return;
		// A mover that names starts_moving 0 holds its place at zero speed until a Start input arrives.
		if ( !started ) return;
		var touched = PlayerInCrossing();
		if ( touched != Blocked ) { contactTime = 0; Blocked = touched; }
		contactTime += seconds;
		elapsed += seconds;
		if ( contactTime >= (Blocked ? StopDelay : RestartDelay) ) braking = Blocked;

		var target = braking || ended ? 0 : SpeedLimit;
		var ramp = target > Speed ? AccelerateTime : BrakeTime;
		var oldSpeed = Speed;
		Speed = Ramped( target, ramp, seconds );
		// Every car is its own mover with its own cues; the pair follows the direction of travel.
		for ( int i = 0; i < Cars.Count && i < CarSounds.Count; i++ )
			if ( Cars[i].IsValid() && CarSounds[i] is { } cue )
				cue.Step( Direction > 0, Speed, braking, Cars[i], Cars[i].WorldPosition );
		var travel = (oldSpeed + Speed) * 0.5f * seconds;
		var next = Distance + travel * Direction;
		for ( int i = 0; i < Track.Count; i++ )
		{
			if ( Track[i].SetSpeed <= 0 ) continue;
			var mark = Direction > 0 ? distances[i * Samples] - Distance : Distance - distances[i * Samples];
			if ( mark < 0 ) mark += Length;
			if ( mark <= travel ) SpeedLimit = Track[i].SetSpeed;
		}
		Distance = ended ? Length : Advance( next );
		if ( oldSpeed > 0 || Moving ) { PlaceCars(); Carry(); }

		if ( !beamStarted && elapsed >= BeamDelay && Beam.IsValid() )
		{
			Beam.Play();
			beamStarted = true;
		}
		// The mover selects medium_strobe on stop and restores steady light as the crossing clears.
		bool lit = Moving || !Blocked || contactTime % 0.5f < 0.25f;
		if ( Headlight.IsValid() )
			Headlight.Enabled = lit;
		// The shaft is drawn by that light, so it goes dark with it rather than hanging over a dark pool.
		if ( Beam.IsValid() )
			Beam.Drawn = lit;
	}
}
