using System;

namespace Deadlock;

/// <summary>
/// The HUD's small numbers as text, cached: a plate formats its cooldown or charges every frame, and an
/// unchanged formatted number would allocate each time.
/// </summary>
internal static class DeadlockHudText
{
	private const int Cached = 2048;

	private static readonly string[] Numbers = new string[Cached];
	private static readonly string[] OverMaximums = new string[Cached];

	internal static string Number( int value )
	{
		if ( (uint)value >= Cached )
			return value.ToString();

		return Numbers[value] ??= value.ToString();
	}

	/// <summary>
	/// The health bar's <c>/ maximum</c> column, cached by the maximum.
	/// </summary>
	internal static string OverMaximum( int maximum )
	{
		if ( (uint)maximum >= Cached )
			return "/ " + maximum;

		return OverMaximums[maximum] ??= "/ " + maximum;
	}
}
