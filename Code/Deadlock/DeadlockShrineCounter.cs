namespace Deadlock;

/// <summary>Midtown's two-shrine math_counter, scoped to its own team's map connections.</summary>
[Hide]
public sealed class DeadlockShrineCounter : Component
{
	[Property] public List<DeadlockPracticeTarget> Shrines { get; set; } = [];

	// The map's counter steps on a shrine's OnDestroyed, which is the same output that kills its blocking
	// brush: the brush state is the count. A health comparison cannot stand in for it, since a target's
	// DamageTaken is clamped at Capacity while TotalHealth carries the second pool, so a shrine that has
	// fallen never reads as down. A shrine with no brush of its own still counts off its pool.
	public int Value => System.Math.Min( 2, Shrines.Count( shrine => shrine.IsValid() &&
		(shrine.BlockingBrush.IsValid() ? !shrine.BlockingBrush.Enabled : shrine.DamageTaken >= shrine.TotalHealth) ) );
}
