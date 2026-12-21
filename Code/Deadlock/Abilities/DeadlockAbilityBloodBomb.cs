namespace Deadlock;

/// <summary>
/// Ghost's Blood Bomb (ability_blood_bomb): a lob at the game's own projectile speed that sticks where it lands,
/// arms for ArmingDuration (0.8) and bursts for Damage (85, spirit-scaled) in its Radius (7m), taking SelfDamagePct
/// (50) of the blast off the thrower when it is caught in it. The pool of spilled blood it leaves behind rides a
/// thinker this package doesn't run.
/// </summary>
public sealed class DeadlockAbilityBloodBomb : DeadlockAbilityProjectile
{
	public DeadlockAbilityBloodBomb( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Blood Bomb";

	protected override bool Sticks => true;

	// The game starts its detonate timer when the bomb lands.
	protected override float FuseTime => Property( "ArmingDuration", 0.8f );

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		Play( Slot.Data?.GetStringProperty( "m_ExplodeParticle" ), at, Rotation.Identity, false );

		var radius = Property( "Radius", 7f * DeadlockHeroData.UnitsPerMeter );
		var damage = Scaled( "Damage", Property( "Damage" ) );

		// The bomb's own blast hurts the thrower too, the game's percent of the damage it deals.
		var self = damage * Property( "SelfDamagePct" ) * 0.01f;
		if ( self > 0f && (Hero.WorldPosition - at).Length <= radius + Hero.Radius )
			((Component.IDamageable)Hero).OnDamage( new DamageInfo { Attacker = Hero.GameObject, Position = at, Damage = self } );

		DamageArea( at, radius, damage );
		Finish();
	}
}
