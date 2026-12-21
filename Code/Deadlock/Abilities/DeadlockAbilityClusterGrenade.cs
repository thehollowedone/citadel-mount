using System;

namespace Deadlock;

/// <summary>
/// Nano's Cluster Grenade (citadel_ability_nano_clustergrenade): a cluster of GrenadeCount (4) grenades lobbed at the
/// game's own projectile speed and gravity, bursting Radius (3m) round where it lands for Damage (45, spirit-scaled
/// at 0.644) a grenade. Every grenade after the first on the same victim takes MultiHitPenaltyPercentage (65) off
/// what the one before it did, so standing in the whole cluster is not four full blasts. The flight is the leading
/// grenade's: the other three land with it (the game throws them TimeBetweenGrenades apart on one path,
/// GrenadeAngleVariance 0.08 degrees wide), and the melee-resist cut the game's upgraded debuff leaves is not built.
/// </summary>
public sealed class DeadlockAbilityClusterGrenade : DeadlockAbilityProjectile
{
	public DeadlockAbilityClusterGrenade( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Cluster Grenade";

	// The grenade bursts where its life runs out or what it hits, and the fuse is that life.
	protected override float LifeTime => Property( "Lifetime", .75f );

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		var radius = Property( "Radius", 3f * DeadlockHeroData.UnitsPerMeter );
		var damage = Scaled( "Damage", Property( "Damage", 45f ) );
		var grenades = Math.Max( 1, (int)Property( "GrenadeCount", 4f ) );
		var penalty = Math.Clamp( Property( "MultiHitPenaltyPercentage", 65f ), 0f, 100f ) * .01f;

		Play( Slot.Data?.GetStringProperty( "m_ExplodeParticle" ), at, Rotation.Identity, false );
		DeadlockMapAudio.PlayEvent( Slot.Data?.GetSubCollection( "m_mapProjectileInfos" )?.GetSubCollection( "primary" )
			?.GetStringProperty( "m_DetonateSound" ), at );

		if ( radius > 0f && damage > 0f )
		{
			foreach ( var target in Hero.Scene.FindInPhysics( new Sphere( at, radius ) ) )
			{
				if ( !target.IsValid() || target == Hero.GameObject || Hero.GameObject.IsDescendant( target ) ) continue;
				if ( target.GetComponentInParent<Component.IDamageable>() is not { } receiver ) continue;
				if ( !IsEnemy( target ) ) continue;

				var hit = damage;
				for ( var i = 0; i < grenades && hit > 0f; i++ )
				{
					var info = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = hit };
					info.Tags.Add( "ability" );
					DeadlockStatus.ScaleIncoming( target, info );
					receiver.OnDamage( info );
					hit *= 1f - penalty;
				}
			}
		}

		Finish();
	}
}
