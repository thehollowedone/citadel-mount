using System;

namespace Deadlock;

/// <summary>
/// Mirage's Sand Phantom (mirage_sand_phantom): the phantom is a proc, not a strike. Mirage's own bullets roll it
/// (see <see cref="DeadlockSandPhantom"/>) and every proc leaves a mark on the victim, up to MaxStacks 4, which the
/// last one consumes for ProcDamageBase (11, spirit-scaled) times DMarkMultiplierPerStack (2) a mark. The slot's
/// press lays the same mark on the enemy it is aimed at inside ProcMaxRange (40m), with the mark's own particle and
/// sound; the entry carries no damage of its own, and its cooldown (2.75) is the proc's ProcCooldown.
/// </summary>
public sealed class DeadlockAbilitySandPhantom : DeadlockAbility
{
	public DeadlockAbilitySandPhantom( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		var target = AimedUnit( aim.EndPosition, Property( "ProcMaxRange", 40f * DeadlockHeroData.UnitsPerMeter ) );
		if ( target is null ) return false;

		var intrinsic = Slot.Data?["m_AutoIntrinsicModifiers"];
		var proc = intrinsic is { IsArray: true } && intrinsic.Count > 0 ? intrinsic[0] : null;
		DeadlockDjinnMark.Strike( Hero, target, proc?.GetSubCollection( "m_PassiveVictimModifier" ),
			Math.Max( 1, (int)Property( "MaxStacks", 4f ) ), Property( "VictimStackDuration", 5f ),
			Scaled( "ProcDamageBase", Property( "ProcDamageBase", 11f ) ), Property( "DMarkMultiplierPerStack", 2f ) );

		Play( Slot.CastParticle, target.WorldPosition, Rotation.Identity, false );
		PlaySound( Slot.CastSound, target.WorldPosition );
		Hero.Trigger( Slot.CastAction );
		Finish();
		return true;
	}
}
