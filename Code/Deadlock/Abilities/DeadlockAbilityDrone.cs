using System;

namespace Deadlock;

/// <summary>
/// Thumper's third ability (thumper_ability_3): a drone that takes the enemy the aim catches inside AbilityCastRange
/// (30m) and the entry's own m_flTargetingConeAngle (20) and hangs on it for AbilityDuration (8), burning it for DPS
/// (8, spirit-scaled) every TickInterval (0.5). The drone wears m_DroneParticle and circles its mark above it.
/// <para>
/// The entry carries no flight speed for the drone, so it appears on its mark rather than flying there, and its
/// VisibilityTime (0.2) reveals the victim to a fog this package has no reader for.
/// </para>
/// </summary>
public sealed class DeadlockAbilityDrone : DeadlockAbility
{
	private GameObject drone;
	private DeadlockParticleEffect body;
	private GameObject mark;
	private float left;
	private float orbit;

	public DeadlockAbilityDrone( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		var range = Property( "AbilityCastRange", 30f * DeadlockHeroData.UnitsPerMeter );
		if ( range <= 0f || Property( "DPS" ) <= 0f || Property( "AbilityDuration" ) <= 0f ) return false;

		mark = UnitTarget( aim, range, Slot.Data?.GetFloatProperty( "m_flTargetingConeAngle", 20f ) ?? 20f );
		if ( !mark.IsValid() ) return false;

		left = Property( "AbilityDuration", 8f );
		orbit = 0f;
		drone = new GameObject( true, "Drone" );
		drone.WorldPosition = Seat();
		body = Play( Slot.Data?.GetStringProperty( "m_DroneParticle" ), drone.WorldPosition, Rotation.Identity, false, parent: drone );

		DeadlockStatus.Apply( mark, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Key,
			Duration = left,
			DamagePerSecond = Scaled( "DPS", Property( "DPS" ) ),
			TickInterval = MathF.Max( Property( "TickInterval", 0.5f ), 0.05f ),
		} );

		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( !drone.IsValid() || !mark.IsValid() )
		{
			Finish();
			return;
		}

		left -= dt;
		if ( left <= 0f )
		{
			Finish();
			return;
		}

		orbit += dt;
		drone.WorldPosition = Seat();
	}

	public override void End()
	{
		DeadlockHero.StopEffect( ref body );
		if ( drone.IsValid() )
			drone.Destroy();
		drone = null;
		mark = null;
	}

	// The drone rides above its mark and circles it, so the body it burns is always the one under the rotor.
	private Vector3 Seat()
		=> mark.WorldPosition + Vector3.Up * 96f + Rotation.FromYaw( orbit * 180f ).Forward * 48f;
}
