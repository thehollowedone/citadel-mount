using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// Carries other bodies for a cast: the pulls, holds and tosses the package has no shape for - Bebop's hook reeling
/// a victim in, his uppercut throwing one off its feet, Mo &amp; Krill holding one in front, Dynamo's sphere drawing
/// an ally along, the airlift keeping an ally at its hold point on a spring. A carried body is stepped outright, the
/// way the map's pads move a pawn, because no cast can drive another body's own movement. Every step is traced against
/// the world, so a drag can't push a body through a wall; a body the trace stops leaves a pull, while a spring keeps
/// it and climbs it over the obstruction. A knockout, a dead reference or a body that reaches its anchor drops out
/// on its own.
/// <para>
/// A toss leaves the cast's own <see cref="Air"/> on the flight: a hero keeps flying on its controller, held to that
/// fall speed and drag, and a body with no controller of its own - a lane trooper - is moved here under the same
/// numbers with its brain held, so it flies instead of marching on.
/// </para>
/// </summary>
internal sealed class DeadlockBodyCarry
{
	/// <summary>
	/// The air physics a cast's toss puts on what it throws: the fall speed the body is held to, the rate its
	/// horizontal speed bleeds off, and how long both rule it (0 rules it until it lands). <see cref="Any"/> false is
	/// an entry that names none of them, which leaves the body on its own physics.
	/// </summary>
	internal readonly record struct Air( float FallSpeedMax, float AirDrag, float TossDuration )
	{
		internal bool Any => FallSpeedMax > 0f || AirDrag > 0f || TossDuration > 0f;
	}

	/// <summary>
	/// The spring a drag holds a body with: the gap to the hold point closes at the damping factor a second
	/// (m_flDampingFactor 20), a body further behind than the stuck distance reads as wedged on something and is
	/// drawn to the source's own height instead (m_flStuckDistance 320, zero disables it), and a drag that chases at
	/// least the source's speed never closes slower than the source travels (m_bChaseAtLeastSourceSpeed).
	/// </summary>
	internal readonly record struct Drag( float DampingFactor, float StuckDistance, bool ChaseSource )
	{
		internal bool Any => DampingFactor > 0f;
	}

	private sealed class Carried
	{
		public GameObject Body;
		public Vector3 Anchor;
		public Vector3 Source;
		public float SourceSpeed;
		public Drag Drag;
		public Vector3 Velocity;
		public float Speed;
		public bool Pulling;
		public bool Springing;
		public bool Landed;
		public Air Air;
		public float Age;
		public bool Flying;
		public bool Controlled;
	}

	private readonly List<Carried> carried = [];

	/// <summary>Whether anything is still being carried.</summary>
	internal bool Any => carried.Count > 0;

	/// <summary>
	/// Drags <paramref name="body"/> to <paramref name="anchor"/> at <paramref name="speed"/> units a second, holding
	/// it there while the anchor stands. A body already carried just takes the new anchor.
	/// </summary>
	internal void Pull( GameObject body, Vector3 anchor, float speed )
	{
		if ( !body.IsValid() || speed <= 0f ) return;

		foreach ( var entry in carried )
		{
			if ( entry.Body != body ) continue;
			entry.Anchor = anchor;
			entry.Speed = speed;
			return;
		}

		carried.Add( new Carried { Body = body, Anchor = anchor, Speed = speed, Pulling = true } );
	}

	/// <summary>
	/// Holds <paramref name="body"/> on a drag's spring at <paramref name="anchor"/>, the point its offsets put the
	/// body at, chasing <paramref name="source"/> at <paramref name="sourceSpeed"/>. A body already carried takes the
	/// new anchor. Unlike <see cref="Pull"/> the hold does not give a wedged body up: the world stopping it is what
	/// the drag's stuck distance answers.
	/// </summary>
	internal void Spring( GameObject body, Vector3 anchor, Drag drag, Vector3 source, float sourceSpeed )
	{
		if ( !body.IsValid() || !drag.Any ) return;

		foreach ( var entry in carried )
		{
			if ( entry.Body != body ) continue;
			entry.Anchor = anchor;
			entry.Source = source;
			entry.SourceSpeed = sourceSpeed;
			entry.Drag = drag;
			entry.Pulling = false;
			entry.Springing = true;
			return;
		}

		carried.Add( new Carried
		{
			Body = body,
			Anchor = anchor,
			Source = source,
			SourceSpeed = sourceSpeed,
			Drag = drag,
			Springing = true,
		} );
	}

	/// <summary>
	/// Throws <paramref name="body"/> at <paramref name="velocity"/> under the cast's <paramref name="air"/>, and
	/// reports the ground it comes to through <see cref="Landed"/>. False leaves the body where it stands: it has
	/// neither a hero's controller nor a lane trooper's body to fly.
	/// </summary>
	internal bool Toss( GameObject body, Vector3 velocity, Air air )
	{
		if ( !body.IsValid() ) return false;

		// A hero's controller punches and carries its own flight; a lane trooper, which picks its own way, is moved
		// here with its brain held.
		var hero = body.GetComponentInParent<DeadlockHero>();
		var controlled = hero.IsValid() && hero.Controller.IsValid();
		if ( !controlled && !body.GetComponentInParent<MountedLaneTrooper>().IsValid() ) return false;

		foreach ( var entry in carried )
			if ( entry.Body == body )
			{
				entry.Velocity = velocity;
				entry.Pulling = false;
				entry.Springing = false;
				entry.Landed = false;
				entry.Flying = false;
				entry.Age = 0f;
				entry.Air = air;
				entry.Controlled = controlled;
				if ( controlled )
					hero.Controller.Punch( velocity );
				else
					March( body, true );
				return true;
			}

		carried.Add( new Carried { Body = body, Velocity = velocity, Air = air, Controlled = controlled } );
		if ( controlled )
			hero.Controller.Punch( velocity );
		else
			March( body, true );
		return true;
	}

	/// <summary>Whether the body has been thrown and come back down since its toss.</summary>
	internal bool Landed( GameObject body )
	{
		foreach ( var entry in carried )
			if ( entry.Body == body )
				return entry.Landed;
		return false;
	}

	/// <summary>Whether this body is one the carry still holds.</summary>
	internal bool Holds( GameObject body )
	{
		foreach ( var entry in carried )
			if ( entry.Body == body )
				return true;
		return false;
	}

	/// <summary>Stops carrying one body, leaving it where it is.</summary>
	internal void Release( GameObject body )
	{
		for ( var i = carried.Count - 1; i >= 0; i-- )
			if ( carried[i].Body == body )
				Drop( i );
	}

	/// <summary>Steps every carried body for one update.</summary>
	internal void Step( float dt, float gravity )
	{
		if ( dt <= 0f ) return;

		for ( var i = carried.Count - 1; i >= 0; i-- )
		{
			var entry = carried[i];
			var body = entry.Body;
			if ( !body.IsValid() || !body.Active || (body.GetComponentInParent<DeadlockHero>() is { KnockedOut: true }) )
			{
				Drop( i );
				continue;
			}

			if ( entry.Springing )
			{
				Hold( entry, dt );
				continue;
			}

			if ( entry.Pulling )
			{
				var want = entry.Anchor - body.WorldPosition;
				if ( want.Length <= 4f ) continue;
				if ( !Move( body, want.Normal * MathF.Min( entry.Speed * dt, want.Length ) ) )
					Drop( i );
				continue;
			}

			entry.Age += dt;
			if ( entry.Landed ) continue;

			// The cast's numbers rule the flight for TossDuration, and until it lands when the entry names no length.
			var air = entry.Air;
			var ruling = air.Any && (air.TossDuration <= 0f || entry.Age < air.TossDuration);

			if ( entry.Controlled )
			{
				var controller = body.GetComponentInParent<DeadlockHero>()?.Controller;
				if ( !controller.IsValid() )
				{
					Drop( i );
					continue;
				}

				var velocity = controller.Velocity;
				if ( ruling && air.AirDrag > 0f )
					velocity = Dragged( velocity, air.AirDrag, dt );
				if ( ruling && air.FallSpeedMax > 0f )
					velocity = velocity.WithZ( MathF.Max( velocity.z, -air.FallSpeedMax ) );
				controller.Velocity = velocity;

				// A punch off the ground reads as airborne for the frame it starts, so the landing is what follows it.
				entry.Flying |= !controller.IsOnGround;
				if ( entry.Flying && controller.IsOnGround )
					entry.Landed = true;
				continue;
			}

			entry.Flying |= entry.Velocity.z > 0f;
			entry.Velocity = entry.Velocity.WithZ( entry.Velocity.z - gravity * dt );
			if ( ruling && air.AirDrag > 0f )
				entry.Velocity = Dragged( entry.Velocity, air.AirDrag, dt );
			if ( ruling && air.FallSpeedMax > 0f )
				entry.Velocity = entry.Velocity.WithZ( MathF.Max( entry.Velocity.z, -air.FallSpeedMax ) );

			if ( !Move( body, entry.Velocity * dt ) )
			{
				entry.Velocity = Vector3.Zero;
				entry.Landed = true;
				March( body, false );
				continue;
			}
			if ( entry.Flying && entry.Velocity.z <= 0f && Grounded( body ) )
			{
				entry.Velocity = Vector3.Zero;
				entry.Landed = true;
				March( body, false );
			}
		}
	}

	// One step of a drag's hold. The gap closes at the damping factor a second; past the stuck distance the line to
	// the hold point runs through whatever the body is wedged on, so it climbs to the source's height instead. The
	// trace stopping the step is not a reason to let go: the drag keeps the body it has hold of.
	private static void Hold( Carried entry, float dt )
	{
		var body = entry.Body;
		var want = entry.Anchor - body.WorldPosition;
		var gap = want.Length;
		if ( gap <= 4f ) return;

		var toward = entry.Drag.StuckDistance > 0f && gap > entry.Drag.StuckDistance
			? body.WorldPosition.WithZ( entry.Source.z ) - body.WorldPosition
			: want;
		if ( toward.Length <= 0.01f ) return;

		var close = MathF.Max( gap * entry.Drag.DampingFactor, entry.Drag.ChaseSource ? entry.SourceSpeed : 0f ) * dt;
		Move( body, toward.Normal * MathF.Min( close, toward.Length ) );
	}

	// Deadlock's air drag, the hero's own formula: horizontal speed drops by max(StopSpeed, speed) times the drag a
	// second. StopSpeed is DeadlockHero.StopSpeed, 100; a body in flight is past it within a frame of the toss.
	private const float StopSpeed = 100f;

	private static Vector3 Dragged( Vector3 velocity, float drag, float dt )
	{
		var horizontal = velocity.WithZ( 0f );
		var speed = horizontal.Length;
		if ( speed < 0.1f ) return velocity;

		var scale = MathF.Max( 0f, speed - MathF.Max( StopSpeed, speed ) * drag * dt ) / speed;
		return (horizontal * scale).WithZ( velocity.z );
	}

	/// <summary>Drops every body where it stands.</summary>
	internal void Clear()
	{
		for ( var i = carried.Count - 1; i >= 0; i-- )
			Drop( i );
	}

	// One step of a body: the move the trace allows, false when the world is in the way.
	private static bool Move( GameObject body, Vector3 step )
	{
		if ( step.Length < 0.01f ) return true;

		var from = body.WorldPosition;
		var trace = body.Scene.Trace.Ray( from, from + step )
			.IgnoreGameObjectHierarchy( body )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();

		if ( trace.Hit )
		{
			// Stopped short of the wall, still clear of it.
			body.WorldPosition = trace.EndPosition - step.Normal * 4f;
			return false;
		}

		body.WorldPosition = from + step;
		return true;
	}

	private static bool Grounded( GameObject body )
	{
		var from = body.WorldPosition + Vector3.Up * 4f;
		var trace = body.Scene.Trace.Ray( from, from + Vector3.Down * 16f )
			.IgnoreGameObjectHierarchy( body )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();

		return trace.Hit;
	}

	// A body the carry moves walks on its own brain: hold it, the way the deployment holds a trooper on a cable.
	private static void March( GameObject body, bool riding )
	{
		if ( body.IsValid() && body.GetComponentInParent<MountedLaneTrooper>() is { } trooper )
			trooper.SetRiding( riding );
	}

	private void Drop( int index )
	{
		March( carried[index].Body, false );
		carried.RemoveAt( index );
	}
}
