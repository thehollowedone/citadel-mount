using System;

namespace Deadlock;

/// <summary>
/// Synth's Flying Cloak (synth_plasma_flux): the hero crosses to the aimed point - as far as the cloak flies in its
/// MaxLifetime (3.8) at the game's own projectile speed (590) - wearing the travel beam and the impact effects, and
/// everything within Radius (5m) of the path takes Damage (60, spirit-scaled), slowed where the cloak struck. The
/// game leaves a projectile that ticks on contact and a weapon-damage buff afterwards (WeaponDamageBonus); the travel
/// and the damage along the way are what a cast can carry, and the buff rides a weapon stat this package doesn't
/// reach.
/// </summary>
public sealed class DeadlockAbilityPlasmaFlux : DeadlockAbility
{
	private Vector3 from;
	private Vector3 to;
	private float pending;
	private bool travelled;

	public DeadlockAbilityPlasmaFlux( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "Damage" ) <= 0f ) return false;

		var reach = CloakSpeed * Property( "MaxLifetime", 3.8f );
		var across = aim.EndPosition - Hero.WorldPosition;
		if ( across.Length < 1f ) return false;

		from = Hero.WorldPosition;
		to = across.Length > reach ? Hero.WorldPosition + across.Normal * reach : aim.EndPosition;
		pending = Property( "AbilityCastDelay", 0.2f );
		travelled = false;

		Play( Slot.Data?.GetStringProperty( "m_TeleportTrailParticle" ), Vector3.Lerp( from, to, 0.5f ),
			Rotation.LookAt( (to - from).Normal ), false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastSound" ), from );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( travelled ) return;

		pending -= dt;
		if ( pending > 0f ) return;

		travelled = true;
		Hero.WorldPosition = to;
		Hero.Controller.Velocity = Vector3.Zero;
		Hero.Transform.ClearInterpolation();

		Play( Slot.Data?.GetStringProperty( "m_ImpactParticle" ), to, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strArrivedSound" ), to );
		Strike();
		Finish();
	}

	/// <summary>Everything within the cloak's radius of the line it crossed takes the damage.</summary>
	private void Strike()
	{
		var radius = Property( "Radius", 5f * DeadlockHeroData.UnitsPerMeter );
		var damage = Scaled( "Damage", Property( "Damage" ) );
		var middle = Vector3.Lerp( from, to, 0.5f );
		var reach = (to - from).Length * 0.5f + radius + Hero.Radius;

		foreach ( var unit in Hero.Scene.FindInPhysics( new Sphere( middle, reach ) ) )
		{
			if ( !unit.IsValid() || unit == Hero.GameObject || Hero.GameObject.IsDescendant( unit ) ) continue;
			if ( unit.GetComponentInParent<Component.IDamageable>() is not { } victim || !IsEnemy( unit ) ) continue;
			if ( SegmentDistance( unit.WorldPosition, from, to ) > radius + Hero.Radius ) continue;

			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = unit.WorldPosition, Damage = damage };
			hit.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( unit, hit );
			victim.OnDamage( hit );
			PlaySound( Slot.Data?.GetStringProperty( "m_strImpactSound" ), unit.WorldPosition );
		}
	}

	private float CloakSpeed => Slot.Data?.GetSubCollection( "m_mapProjectileInfos" )?.GetSubCollection( "primary" )
		?.GetFloatProperty( "m_flSpeed", 590f ) ?? 590f;
}
