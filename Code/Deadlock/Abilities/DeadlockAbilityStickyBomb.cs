using System;

namespace Deadlock;

/// <summary>
/// Bebop's Sticky Bomb (citadel_ability_sticky_bomb): a lob that latches onto the first unit it flies near (the
/// game's trigger radius) or the world it touches, ticks its fuse (FuseTime 3.5) and bursts for the game's damage
/// (85, spirit-scaled) in its Radius (8m), wearing the attached modifier's own bomb and explode particles. Bebop
/// takes his SelfDamagePercent (20) share of the blast when he is caught in it. The game's diminish-on-repeat-hit
/// and its ally move-speed buff only carry values through upgrades, none of which this mount applies.
/// </summary>
public sealed class DeadlockAbilityStickyBomb : DeadlockAbilityProjectile
{
	public DeadlockAbilityStickyBomb( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Sticky Bomb";

	protected override bool Sticks => true;

	protected override float FuseTime => Property( "FuseTime", Property( "AbilityDuration", 3.5f ) );

	// The projectile infos' m_particle is the throw's warning preview; the cast particle is the bomb itself.
	protected override string ThrowParticle => Slot.Data?.GetStringProperty( "m_CastBombParticle" ) ?? base.ThrowParticle;

	public override void Tick( float dt )
	{
		// The bomb latches onto the first unit it flies past, the game's own trigger radius.
		if ( !Stuck )
			TryAttachNear( TriggerRadius );
		base.Tick( dt );
	}

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		Play( AttachedModifier?.GetStringProperty( "m_ExplodeParticle" ), at, Rotation.Identity, false );
		PlaySound( AttachedModifier?.GetStringProperty( "m_strExplodeSound" ), at );

		// The blast takes the game's self-damage percent off Bebop too when he is caught in it.
		var damage = Scaled( "Damage", Slot.Damage );
		var self = damage * Property( "SelfDamagePercent" ) * 0.01f;
		if ( self > 0f && (Hero.WorldPosition - at).Length <= BlastRadius + Hero.Radius )
			((Component.IDamageable)Hero).OnDamage( new DamageInfo { Attacker = Hero.GameObject, Position = at, Damage = self } );

		DamageArea( at, BlastRadius, damage );
		Finish();
	}

	private float BlastRadius => Property( "Radius", 8f * DeadlockHeroData.UnitsPerMeter );

	private float TriggerRadius => Slot.Data?.GetSubCollection( "m_mapProjectileInfos" )?.GetSubCollection( "primary" )?.GetFloatProperty( "m_flTriggerRadius", 0f ) ?? 0f;

	private KVObject AttachedModifier => Slot.Data?.GetSubCollection( "m_BombAttachedModifier" );
}
