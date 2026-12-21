using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// The pad Astro's Bounce Pad (ability_bounce_pad) leaves in the scene: a hero standing on it is thrown up the
/// ability's BounceVelocity, stretched by its UpFactor, and landed bodies are let alone until they come down again.
/// It stands the ability's AbilityDuration. The pad's stomp damage on landing and its air-control buff ride rules
/// this package doesn't run, so the throw is what it carries.
/// </summary>
public sealed partial class DeadlockBouncePad : Component
{
	/// <summary>Who put it down, for the team read and for the scene name.</summary>
	public DeadlockHero Owner { get; set; }

	public float Radius { get; set; } = 9f * DeadlockHeroData.UnitsPerMeter;

	public float BounceSpeed { get; set; } = 750f;

	public float UpFactor { get; set; } = 1.2f;

	public float Lifetime { get; set; }

	/// <summary>What the pad is called in the scene.</summary>
	public string Label { get; set; } = "Bounce Pad";

	// Bodies launched this recently are still in the air; one standing on the pad waits its turn again.
	private readonly Dictionary<GameObject, float> launched = [];

	private float age;

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost ) return;

		age += Time.Delta;
		if ( age >= Lifetime )
		{
			GameObject.Destroy();
			return;
		}

		foreach ( var unit in Scene.FindInPhysics( new Sphere( WorldPosition, Radius ) ) )
		{
			if ( !unit.IsValid() || unit.GetComponentInParent<DeadlockHero>() is not { Controller: { } controller } hero )
				continue;
			if ( !controller.IsValid() || !controller.IsOnGround ) continue;
			if ( launched.GetValueOrDefault( unit, 0f ) > age ) continue;

			launched[unit] = age + 1f;
			controller.Punch( Vector3.Up * BounceSpeed * MathF.Max( UpFactor, 0f ) );
		}
	}
}
