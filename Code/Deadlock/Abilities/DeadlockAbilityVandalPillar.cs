using System;

namespace Deadlock;

/// <summary>
/// Vandal's Pillar (ability_vandal_pillar): the aim takes a point inside AbilityCastRange (20m), the pillar stands there
/// for PreDetonateDuration (0.6) as the projectile's own warning particle, and then erupts for Damage (200,
/// spirit-scaled) in Radius (4m) up to HalfHeight (6m) over the mark. What it catches is petrified - the game's stunned
/// state for PetrifyDuration (3) - and the petrify's break threshold (PetrifyDamageBreakThreshold 200) rides a modifier
/// rule the status host does not reach, so the stone holds its whole duration.
/// </summary>
public sealed class DeadlockAbilityVandalPillar : DeadlockAbility
{
	private GameObject mark;
	private DeadlockParticleEffect warning;
	private DeadlockParticleEffect body;
	private Vector3 center;
	private float left;
	private bool struck;

	public DeadlockAbilityVandalPillar( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	private KVObject Projectile => Slot.Data?.GetSubCollection( "m_mapProjectileInfos" )?.GetSubCollection( "primary" );

	public override bool Cast( SceneTraceResult aim )
	{
		var radius = Property( "Radius" );
		if ( radius <= 0f ) return false;

		var across = aim.EndPosition - Hero.WorldPosition;
		var range = Property( "AbilityCastRange", 20f * DeadlockHeroData.UnitsPerMeter );
		if ( across.Length > range && across.Length > 1f ) across = across.Normal * range;
		center = Hero.WorldPosition + across;
		left = MathF.Max( Property( "PreDetonateDuration", 0.6f ), 0f );
		struck = false;

		mark = new GameObject( true, "Vandal Pillar" );
		mark.WorldPosition = center;
		warning = Play( Projectile?.GetStringProperty( "m_warningParticle" ), center, Rotation.Identity, false, parent: mark );
		body = Play( Projectile?.GetStringProperty( "m_particle" ), center, Rotation.Identity, false, parent: mark );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( struck ) return;
		left -= dt;
		if ( left > 0f ) return;

		struck = true;
		Strike();
		Finish();
	}

	private void Strike()
	{
		var radius = Property( "Radius", 4f * DeadlockHeroData.UnitsPerMeter );
		var height = Property( "HalfHeight", 6f * DeadlockHeroData.UnitsPerMeter );
		DamageArea( center, radius, Scaled( "Damage", Slot.Damage ), height, Petrify );
		Play( Slot.ImpactParticle ?? Slot.Data?.GetStringProperty( "m_ExplodeParticle" ), center, Rotation.Identity, false );
		PlaySound( Slot.ImpactSound, center );
	}

	private DeadlockStatusSpec Petrify => new()
	{
		Attacker = Hero.GameObject,
		Name = Slot.Key + ".petrify",
		Duration = Property( "PetrifyDuration", 3f ),
		Stunned = true,
	};

	public override void End()
	{
		DeadlockHero.StopEffect( ref warning );
		DeadlockHero.StopEffect( ref body );
		if ( mark.IsValid() )
			mark.Destroy();
		mark = null;
	}
}
