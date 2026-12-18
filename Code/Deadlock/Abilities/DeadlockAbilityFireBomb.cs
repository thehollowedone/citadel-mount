using System;

namespace Deadlock;

/// <summary>
/// Infernus' Fire Bomb (ability_fire_bomb): a thrown bomb that sticks where it lands and burns down the game's
/// ExplodeDelay (3.25) wearing its own charge particle, then goes off for the game's damage (125, spirit-scaled) in
/// its Radius (12m), stunning what it catches for the game's StunDuration (1.25).
/// </summary>
public sealed class DeadlockAbilityFireBomb : DeadlockAbilityProjectile
{
	public DeadlockAbilityFireBomb( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Fire Bomb";

	protected override bool Sticks => true;

	protected override float FuseTime => Property( "ExplodeDelay", 3.25f );

	// The bomb's own burning visual is the charge particle the game puts on its holder.
	protected override string ThrowParticle => Slot.Data?.GetSubCollection( "m_FireBombModifier" )?.GetStringProperty( "m_ChargeParticle" ) ?? base.ThrowParticle;

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		Play( Slot.ImpactParticle, at, Rotation.Identity, false );
		DamageArea( at, Property( "Radius", 12f * DeadlockHeroData.UnitsPerMeter ),
			Scaled( "Damage", Slot.Damage ), status: DeadlockStatusSpec.Stun( Slot.Data, Hero.GameObject ) );
		Finish();
	}
}
