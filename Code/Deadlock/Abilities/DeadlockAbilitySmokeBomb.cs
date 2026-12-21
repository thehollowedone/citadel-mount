using System;

namespace Deadlock;

/// <summary>
/// Haze's Smoke Bomb (ability_smoke_bomb): the caster goes invisible for AbilityDuration (8, spirit-scaled at 0.1 a
/// point) over InvisFadeToDuration (1.5), with the fade's own smoke at its feet. Enemies pick the hero out again
/// inside SpottedRadius (18m), for RevealOnSpottedDuration (0.5) after leaving that radius and for
/// RevealOnDamageDuration (1.5) after a hit lands on it. InvisMoveSpeedMod runs the hero faster while it holds, and
/// the PostInvisBuffDuration lifesteal is an upgrade over a property this cast reads as zero; the hero's own
/// eye-level invisibility effects (m_InvisLoopParticle, full-InvisDistance fade of the model at 50m) are not drawn.
/// </summary>
public sealed class DeadlockAbilitySmokeBomb : DeadlockAbility
{
	public DeadlockAbilitySmokeBomb( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		var duration = Scaled( "AbilityDuration", Property( "AbilityDuration", 8f ) );
		if ( duration <= 0f ) return false;

		var modifier = Slot.Data?.GetSubCollection( "m_InvisModifier" );
		Hero.BeginStealth( duration,
			Property( "SpottedRadius", 18f * DeadlockHeroData.UnitsPerMeter ),
			Property( "InvisFadeToDuration", 1.5f ),
			Property( "RevealOnDamageDuration", 1.5f ),
			Property( "RevealOnSpottedDuration", 0.5f ),
			Property( "InvisMoveSpeedMod", 0f ),
			modifier?.GetStringProperty( "m_strParticleEffect" ) );

		Hero.Trigger( Slot.CastAction );
		Finish();
		return true;
	}
}
