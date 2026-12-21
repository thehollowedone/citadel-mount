namespace Deadlock;

/// <summary>
/// Tengu's Stone Form (citadel_ability_tengu_stone_form): the stone settles after the game's AbilityCastDelay (0.25)
/// and breaks the ground it lands on for Damage (75, spirit-scaled) in Radius (5.75m), stunning what it catches for
/// StunDuration (0.75). The form's own slow fall (MaxFallSpeed 0, MoveSpeedMax 8m) and the regeneration it carries
/// (MaxHealthRegen 6) ride modifier states this package doesn't carry.
/// </summary>
public sealed class DeadlockAbilityStoneForm : DeadlockAbility
{
	private float pending = -1f;

	public DeadlockAbilityStoneForm( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "Radius" ) <= 0f || Property( "Damage" ) <= 0f ) return false;

		pending = Property( "AbilityCastDelay", 0.25f );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		pending -= dt;
		if ( pending > 0f ) return;

		Play( Slot.ImpactParticle, Hero.WorldPosition, Rotation.Identity, false );
		DamageArea( Hero.WorldPosition, Property( "Radius", 5.75f * DeadlockHeroData.UnitsPerMeter ),
			Scaled( "Damage", Property( "Damage" ) ), status: StunAtRank() );
		Finish();
	}
}
