namespace Deadlock.Animation;

/// <summary>
/// Plays the particle system an animation event names, and removes its effect once the system has finished or
/// runs longer than such an event should, as a looping system would.
/// </summary>
[Hide]
public sealed partial class DeadlockAnimationEffect : Component
{
	private const float MaxSeconds = 30f;

	[Property] public DeadlockParticleEffect Effect { get; set; }

	private float age;

	/// <summary>
	/// Starts <paramref name="particle"/> at <paramref name="at"/>, following <paramref name="follow"/> when given.
	/// </summary>
	internal static void Play( DeadlockParticleSystem particle, global::Transform at, GameObject follow )
	{
		var root = new GameObject( true, "Animation effect" );
		root.NetworkMode = NetworkMode.Never;
		root.WorldTransform = at;
		if ( follow.IsValid() )
			root.SetParent( follow, true );

		var effect = root.Components.Create<DeadlockParticleEffect>();
		effect.Particle = particle;
		root.Components.Create<DeadlockAnimationEffect>().Effect = effect;
	}

	protected override void OnUpdate()
	{
		if ( !Effect.IsValid() )
		{
			GameObject.Destroy();
			return;
		}

		age += Time.Delta;
		// A system reports playing from the step it first emits, so its end only counts after a moment.
		if ( (age > 0.5f && !Effect.IsPlaying) || age > MaxSeconds )
			GameObject.Destroy();
	}
}
