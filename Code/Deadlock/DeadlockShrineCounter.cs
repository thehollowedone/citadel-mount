namespace Deadlock;

/// <summary>Midtown's two-shrine math_counter, scoped to its own team's map connections.</summary>
[Hide]
public sealed class DeadlockShrineCounter : Component
{
	[Property] public List<DeadlockPracticeTarget> Shrines { get; set; } = [];

	// Derive the count from replicated health. Each destroyed shrine contributes
	// once, including for late joiners, until its Sandbox practice reset.
	public int Value => System.Math.Min( 2, Shrines.Count( shrine =>
		shrine.IsValid() && shrine.Capacity > 0 && shrine.DamageTaken >= shrine.TotalHealth ) );
}
