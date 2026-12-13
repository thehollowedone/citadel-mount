namespace Deadlock;

/// <summary>Animate a continuously running brush around its authored pivot.</summary>
[Hide]
public sealed partial class DeadlockRotor : Component
{
	[Property] public float DegreesPerSecond { get; set; }
	[Property] public Vector3 Axis { get; set; }
	private Rotation initial;
	private float angle;

	protected override void OnStart() => initial = LocalRotation;

	protected override void OnUpdate()
	{
		angle = (angle + DegreesPerSecond * Time.Delta) % 360;
		LocalRotation = initial * Rotation.FromAxis( Axis, angle );
	}
}
