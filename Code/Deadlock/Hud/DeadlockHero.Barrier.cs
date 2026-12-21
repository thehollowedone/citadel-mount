namespace Deadlock;

public sealed partial class DeadlockHero
{
	/// <summary>
	/// The game's HasBulletShield / HasTechShield gate: the plate stays up for the pool's whole window, at half
	/// opacity with a red value once the pool is spent, so it outlives <see cref="Barrier"/>. The window is the
	/// synced seconds, so a client draws the ring for as long as the host grants it.
	/// </summary>
	internal bool BarrierWindow => Active && BarrierSeconds > 0f;
}
