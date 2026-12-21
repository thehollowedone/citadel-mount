using System;

namespace Deadlock;

/// <summary>
/// A small body an ability sends out partway through its cast - the barrage's shells, the fire beetles - rather than
/// the single throw <see cref="DeadlockAbilityProjectile"/> carries. It flies straight at the speed and gravity it
/// was given and stops on the first thing it can damage or the world; the cast owns what the landing means.
/// </summary>
public sealed class DeadlockAbilityBolt
{
	private GameObject body;
	private Vector3 velocity;
	private readonly float radius;
	private float life;

	public DeadlockAbilityBolt( string name, Vector3 from, Vector3 velocity, float radius, float life )
	{
		body = new GameObject( true, name );
		body.WorldPosition = from;
		this.velocity = velocity;
		this.radius = MathF.Max( radius, 1f );
		this.life = life;
	}

	/// <summary>The bolt's body, null once it has landed or flown out.</summary>
	public GameObject Body => body.IsValid() ? body : null;

	/// <summary>
	/// Flies the bolt one step. True once it stopped: <paramref name="hit"/> is the trace that stopped it (empty when
	/// its life ran out or it fell out of the world) and <paramref name="at"/> is where it came to rest.
	/// </summary>
	public bool Fly( float dt, GameObject caster, float gravity, out SceneTraceResult hit, out Vector3 at )
	{
		hit = default;
		at = body.IsValid() ? body.WorldPosition : Vector3.Zero;
		if ( !body.IsValid() ) return true;

		life -= dt;
		velocity = velocity.WithZ( velocity.z - gravity * dt );
		var from = body.WorldPosition;
		var to = from + velocity * dt;
		var trace = body.Scene.Trace.Ray( from, to ).Radius( radius )
			.IgnoreGameObjectHierarchy( caster )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();

		body.WorldPosition = trace.Hit ? trace.EndPosition : to;
		at = body.WorldPosition;
		if ( !trace.Hit && life > 0f && to.z > -500f ) return false;

		hit = trace;
		Destroy();
		return true;
	}

	/// <summary>Takes the bolt out of the scene.</summary>
	public void Destroy()
	{
		if ( body.IsValid() ) body.Destroy();
		body = null;
	}
}
