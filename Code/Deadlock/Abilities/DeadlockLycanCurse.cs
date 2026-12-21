namespace Deadlock;

/// <summary>
/// The always-on half of Silver's Lycan Curse (ability_werewolf_transformation): the slot casts on a key, and this
/// passive runs the rage bar the cast spends - the damage a bullet deals paid in, and the entry's two clocks run.
/// Melee and the hero's own casts add nothing here: a strike reports no amount to a passive and a running cast
/// reports to the abilities, so the bar is paid by bullets.
/// </summary>
public sealed class DeadlockLycanCurse : DeadlockPassive
{
	internal DeadlockLycanCurse( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	/// <summary>A freshly loaded hero starts on an empty bar, whatever the last one was carrying.</summary>
	internal override void Apply() => Hero.ResetRage();

	internal override void Tick( float dt ) => Hero.TickRage( dt );

	internal override void OnPrimaryHit( GameObject target, float damage, bool headshot )
	{
		Hero.PayRage( damage );
		// BonusDurationOnBullet (0.15) is the transformed time a landed hit buys.
		if ( Hero.CurseRunning )
			Hero.AddRageCarry( Property( "BonusDurationOnBullet" ) );
	}
}
