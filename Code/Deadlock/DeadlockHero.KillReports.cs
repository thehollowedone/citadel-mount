namespace Deadlock;

public sealed partial class DeadlockHero
{
	/// <summary>
	/// Reports a body's death to the hero that killed it, the way a hero death reports itself in the health intake:
	/// the killer's Jar of the Dead drops what that body is worth where it fell. Host only, and a death the world
	/// dealt (no attacker) reports nothing.
	/// </summary>
	internal static void ReportKill( GameObject victim, GameObject attacker )
	{
		if ( !Networking.IsHost || !victim.IsValid() || !attacker.IsValid() ) return;
		if ( attacker.GetComponentInParent<DeadlockHero>() is not { } killer || killer.GameObject == victim ) return;
		killer.abilities?.NotifyNpcKill( victim );
	}
}
