using System;

namespace Deadlock;

/// <summary>
/// Vindicta's Stake (citadel_ability_hornet_chain): the stake flies at the game's own projectile speed (984) and
/// pins the first enemy within its CaptureRadius (9m) of where it lands for Damage (40, spirit-scaled), holding the
/// game's chain between the two for ChainDuration (1.75) and slowing the chained body by SlowPercent (40). The game
/// also drags the chained body toward the stake (EnemyDragSpeed 1000) and disarms it on an upgrade; nothing here
/// carries another body, so the chain is its slow, its link and the particle the victim wears.
/// </summary>
public sealed class DeadlockAbilityHornetChain : DeadlockAbilityProjectile
{
	private GameObject chained;
	private float left;
	private bool pinned;

	public DeadlockAbilityHornetChain( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Stake";

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		Play( Slot.ImpactParticle, at, Rotation.Identity, false );
		PlaySound( Slot.ImpactSound, at );

		chained = Nearest( at, Property( "CaptureRadius", 9f * DeadlockHeroData.UnitsPerMeter ) );
		if ( chained is null )
		{
			Finish();
			return;
		}

		var hit = new DamageInfo { Attacker = Hero.GameObject, Position = chained.WorldPosition, Damage = Scaled( "Damage", Slot.Damage ) };
		hit.Tags.Add( "ability" );
		DeadlockStatus.ScaleIncoming( chained, hit );
		chained.GetComponentInParent<Component.IDamageable>().OnDamage( hit );
		DeadlockStatus.Apply( chained, Slow );

		Play( LinkParticle, chained.WorldPosition + Vector3.Up * 32f, Rotation.LookAt( chained.WorldPosition - at ), true );
		PlaySound( ChainStartSound, at );
		left = Property( "ChainDuration", 1.75f );
		pinned = true;
	}

	public override void Tick( float dt )
	{
		if ( !pinned )
		{
			base.Tick( dt );
			return;
		}

		left -= dt;
		if ( !chained.IsValid() || left <= 0f )
			Finish();
	}

	public override void End()
	{
		if ( chained.IsValid() )
			PlaySound( ChainEndSound, chained.WorldPosition );
		chained = null;
		pinned = false;
		base.End();
	}

	/// <summary>The nearest enemy body the stake can reach, or null when nothing is in reach.</summary>
	private GameObject Nearest( Vector3 at, float reach )
	{
		GameObject best = null;
		var closest = float.MaxValue;
		foreach ( var target in Hero.Scene.FindInPhysics( new Sphere( at, reach ) ) )
		{
			if ( !target.IsValid() || target == Hero.GameObject || Hero.GameObject.IsDescendant( target ) ) continue;
			if ( target.GetComponentInParent<Component.IDamageable>() is null || !IsEnemy( target ) ) continue;

			var distance = (target.WorldPosition - at).Length;
			if ( distance >= closest || distance > reach ) continue;
			closest = distance;
			best = target;
		}
		return best;
	}

	private DeadlockStatusSpec Slow => new()
	{
		Attacker = Hero.GameObject,
		Name = ChainModifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
		Duration = Property( "ChainDuration", 1.75f ),
		SlowPercent = Property( "SlowPercent", 40f ),
		Particle = ChainModifier?.GetStringProperty( "m_strParticleEffect" ),
	};

	private KVObject ChainModifier => Slot.Data?.GetSubCollection( "m_ChainModifier" );

	private string LinkParticle => ChainModifier?.GetStringProperty( "m_LinkEffect" );

	private string ChainStartSound => ChainModifier?.GetStringProperty( "m_sStartSound" );

	private string ChainEndSound => ChainModifier?.GetStringProperty( "m_sExpiredSound" );
}
