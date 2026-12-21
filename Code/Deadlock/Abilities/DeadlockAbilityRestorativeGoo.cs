using System;

namespace Deadlock;

/// <summary>
/// Viscous' The Cube (viscous_restorative_goo): the hero cubes itself after the game's AbilityCastDelay (0.1), healing
/// BonusHealthRegen (40, spirit-scaled) a second over AbilityDuration (3) through the health-over-time the status
/// system carries, and shoving everything within PushBackRadius (50) away at PushBackForce (250), wearing the goo's
/// own start and modifier particles. The game can cube an ally too and the cube shrugs off melee, bullets and slides;
/// the cast takes the caster alone and the status carries the heal, not the cube's resistances.
/// </summary>
public sealed class DeadlockAbilityRestorativeGoo : DeadlockAbility
{
	private float pending;
	private DeadlockParticleEffect goo;

	public DeadlockAbilityRestorativeGoo( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	// The entry names a friendly hero, but the goo is the caster's own: no body to require.
	internal override bool TargetsUnit => false;

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "BonusHealthRegen" ) <= 0f || Slot.Duration <= 0f ) return false;

		pending = Property( "AbilityCastDelay", 0.1f );
		goo = Play( Slot.Data?.GetStringProperty( "m_RestorativeGooSelfParticle" ), Hero.WorldPosition, Rotation.Identity, true );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		pending -= dt;
		if ( pending > 0f ) return;
		pending = float.MaxValue;

		var push = Property( "PushBackForce" );
		var reach = Property( "PushBackRadius" );
		if ( push > 0f && reach > 0f )
		{
			foreach ( var unit in Hero.Scene.FindInPhysics( new Sphere( Hero.WorldPosition, reach + Hero.Radius ) ) )
			{
				if ( !unit.IsValid() || unit == Hero.GameObject || Hero.GameObject.IsDescendant( unit ) ) continue;
				if ( unit.GetComponentInParent<Component.IDamageable>() is null || !IsEnemy( unit ) ) continue;
				var away = (unit.WorldPosition - Hero.WorldPosition).WithZ( 0f );
				Toss( unit, (away.Length > 1f ? away.Normal : Vector3.Zero) * push );
			}
		}

		DeadlockStatus.Apply( Hero.GameObject, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Data?.GetSubCollection( "m_RestorativeGooModifier" )?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
			Duration = Slot.Duration,
			HealPerSecond = Scaled( "BonusHealthRegen", Property( "BonusHealthRegen" ) ),
			Particle = Slot.Data?.GetSubCollection( "m_RestorativeGooModifier" )?.GetStringProperty( "m_strParticleEffect" ),
		} );
		Finish();
	}

	public override void End() => DeadlockHero.StopEffect( ref goo );
}
