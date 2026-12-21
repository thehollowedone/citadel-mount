using System;

namespace Deadlock;

/// <summary>
/// The Punkgoat's Sigil (ability_punkgoat_ult): a sigil slams down PlaceDistanceInFrontOfCaster (6.2m) ahead after
/// its ExplodeDelay (0.5), rolling its wave out to WaveEndRadius (8m) for Damage (35, spirit-scaled) and holding
/// what it catches down for PullDownDuration (0.75). The game throws them TossForce (350) up and out; nothing here
/// carries another body, so the slam's damage and its hold are what lands.
/// </summary>
public sealed class DeadlockAbilityPunkgoatSigil : DeadlockAbility
{
	private Vector3 at;
	private float delay;
	private bool armed;

	public DeadlockAbilityPunkgoatSigil( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		var damage = Scaled( "Damage", Slot.Damage );
		if ( damage <= 0f || Property( "WaveEndRadius" ) <= 0f ) return false;

		var ahead = Rotation.FromYaw( Hero.EyeAngles.yaw ).Forward * Property( "PlaceDistanceInFrontOfCaster", 6.2f * DeadlockHeroData.UnitsPerMeter );
		at = Hero.WorldPosition + ahead;
		delay = Property( "ExplodeDelay", 0.5f );
		armed = true;

		Play( GroundParticle, at, Rotation.Identity, false );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( !armed ) return;

		delay -= dt;
		if ( delay > 0f ) return;

		armed = false;
		Slam();
		Finish();
	}

	public override void End() => armed = false;

	private void Slam()
	{
		Play( WaveParticle, at, Rotation.Identity, false );
		PlaySound( Aura?.GetStringProperty( "m_sStartSound" ), at );
		DamageArea( at, Property( "WaveEndRadius", 8f * DeadlockHeroData.UnitsPerMeter ), Scaled( "Damage", Slot.Damage ),
			status: new DeadlockStatusSpec
			{
				Attacker = Hero.GameObject,
				Name = Slot.Key,
				Duration = Property( "PullDownDuration", 0.75f ),
				Stunned = true,
			} );
	}

	private KVObject Aura => Slot.Data?.GetSubCollection( "m_GroundAuraModifier" );

	private string GroundParticle => Slot.Data?.GetStringProperty( "m_GroundParticle" );

	private string WaveParticle => Aura?.GetStringProperty( "m_WaveParticle" );
}
