using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// A cast that keeps several throws in the air at once - a fan of daggers, a barrage of rockets. Each throw is its
/// own body, stepped from the cast's tick along the same trace the single projectile cast flies (the game's wider
/// reach against units than against the world included), ending on the first thing it touches or when its life runs
/// out; the consumer hears every landing through <see cref="Land"/>. The casts fire them from their own tick, so
/// one that keeps firing for a while and one that empties its whole volley at the cast are the same shape.
/// </summary>
public abstract class DeadlockAbilityVolley : DeadlockAbility
{
	protected sealed class Flight
	{
		internal GameObject Body;
		internal DeadlockParticleEffect Trail;
		internal Vector3 Velocity;
		internal float Life;
		internal float Radius;
		internal float WorldRadius;
		internal float Gravity;
		internal bool Done;
	}

	private readonly List<Flight> flights = [];

	protected DeadlockAbilityVolley( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	/// <summary>Whether any throw is still in the air.</summary>
	protected bool InFlight
	{
		get
		{
			foreach ( var flight in flights )
				if ( !flight.Done )
					return true;
			return false;
		}
	}

	/// <summary>
	/// Sends one throw from <paramref name="from"/> at <paramref name="velocity"/>, no wider than
	/// <paramref name="radius"/> against units and <paramref name="worldRadius"/> against the world, for
	/// <paramref name="life"/> seconds under <paramref name="gravity"/>.
	/// </summary>
	protected Flight Launch( string name, Vector3 from, Vector3 velocity, float radius, float worldRadius,
		float life, float gravity, string particle )
	{
		if ( !Hero.Scene.IsValid() || velocity.Length < 1f ) return null;

		var body = new GameObject( true, name ) { WorldPosition = from };
		var flight = new Flight
		{
			Body = body,
			Velocity = velocity,
			Life = life,
			Radius = MathF.Max( radius, 1f ),
			WorldRadius = worldRadius > 0f ? worldRadius : MathF.Max( radius, 1f ),
			Gravity = gravity,
		};
		flight.Trail = Play( particle, from, Rotation.LookAt( velocity ), false, parent: body );
		flights.Add( flight );
		return flight;
	}

	/// <summary>Steps every throw in the air for one update, landing the ones that found something.</summary>
	protected void StepFlights( float dt )
	{
		for ( var i = flights.Count - 1; i >= 0; i-- )
		{
			var flight = flights[i];
			if ( flight.Done )
			{
				flights.RemoveAt( i );
				continue;
			}
			if ( !flight.Body.IsValid() )
			{
				FinishFlight( flight );
				flights.RemoveAt( i );
				continue;
			}

			flight.Life -= dt;
			flight.Velocity = flight.Velocity.WithZ( flight.Velocity.z - flight.Gravity * dt );

			var from = flight.Body.WorldPosition;
			var to = from + flight.Velocity * dt;
			var trace = Hero.Scene.Trace.Ray( from, to ).Radius( flight.Radius )
				.IgnoreGameObjectHierarchy( Hero.GameObject )
				.WithoutTags( DeadlockHero.PassableTag, "trigger" )
				.Run();

			// The game lets a throw reach units wider than it reaches the world: a fat trace that found no unit at
			// the world's own reach was a graze, and the throw keeps flying.
			if ( trace.Hit && UnitAt( trace ) is null && flight.WorldRadius < flight.Radius )
			{
				var worldTrace = Hero.Scene.Trace.Ray( from, to ).Radius( flight.WorldRadius )
					.IgnoreGameObjectHierarchy( Hero.GameObject )
					.WithoutTags( DeadlockHero.PassableTag, "trigger" )
					.Run();
				if ( !worldTrace.Hit && flight.Life > 0f && to.z > -500f )
				{
					flight.Body.WorldPosition = to;
					continue;
				}
				trace = worldTrace;
			}

			flight.Body.WorldPosition = trace.Hit ? trace.EndPosition : to;
			if ( trace.Hit || flight.Life <= 0f || to.z < -500f )
			{
				flight.Done = true;
				Land( flight, trace, flight.Body.WorldPosition );
				FinishFlight( flight );
				flights.RemoveAt( i );
			}
		}
	}

	/// <summary>What one throw does where it stops: the consumer's damage, status or burst.</summary>
	protected abstract void Land( Flight flight, SceneTraceResult trace, Vector3 at );

	public override void End()
	{
		foreach ( var flight in flights )
			FinishFlight( flight );
		flights.Clear();
	}

	private static void FinishFlight( Flight flight )
	{
		if ( flight.Body.IsValid() )
			flight.Body.Destroy();
		flight.Body = null;
		DeadlockHero.StopEffect( ref flight.Trail );
	}

	/// <summary>Whether a throw just landed on a unit that can take its payload, as against the world.</summary>
	protected static Component.IDamageable UnitAt( SceneTraceResult trace )
		=> trace.GameObject.IsValid() ? trace.GameObject.GetComponentInParent<Component.IDamageable>() : null;
}
