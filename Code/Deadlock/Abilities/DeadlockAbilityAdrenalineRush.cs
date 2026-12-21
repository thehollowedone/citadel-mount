using System;

namespace Deadlock;

/// <summary>
/// The Nurse's Adrenaline Rush (ability_nurse_adrenaline_rush): the rush runs AbilityDuration (4) with the caster's time
/// at RushTimeScaleBonusPercent (25, spirit-scaled) faster, wearing the game's cast and hit cues. Its aimed ally is not
/// carried: an ability here can raise only its own caster's run, and the damage the game defers off a rushed body
/// (DeferredDamagePercent) rides no damage pipeline this package has.
/// </summary>
public sealed class DeadlockAbilityAdrenalineRush : DeadlockAbility
{
	private float left;
	private DeadlockParticleEffect rush;

	public DeadlockAbilityAdrenalineRush( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	// The entry names a friendly hero, but the rush is the caster's own: no body to require.
	internal override bool TargetsUnit => false;

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Slot.Duration <= 0f || Property( "RushTimeScaleBonusPercent" ) <= 0f ) return false;

		left = Slot.Duration;
		rush = Play( Slot.Data?.GetStringProperty( "m_previewParticle" ), Hero.WorldPosition, Rotation.Identity, true );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastDelaySound" ) );
		PlaySound( Slot.Data?.GetStringProperty( "m_strHitConfirmationSound" ) );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		left -= dt;
		if ( left <= 0f ) Finish();
	}

	public override float MoveSpeedBonus
	{
		get
		{
			var run = Hero.Data.MaxMoveSpeed + Hero.GearMoveSpeed;
			return left > 0f ? run * Scaled( "RushTimeScaleBonusPercent", Property( "RushTimeScaleBonusPercent" ) ) * 0.01f : 0f;
		}
	}

	public override void End() => DeadlockHero.StopEffect( ref rush );
}
