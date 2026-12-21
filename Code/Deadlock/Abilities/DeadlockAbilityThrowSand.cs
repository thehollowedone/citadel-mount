using System;

namespace Deadlock;

/// <summary>
/// Mo &amp; Krill's Throw Sand (ability_throw_sand): a blast of sand thrown HeightOffGround (20) above the ground that
/// runs AbilityCastRange (25m) along the aim, widening from InitialWidth (5m) by GrowthPerMeter (0.5m) a meter, and
/// hits everything it passes over for Damage (35). What it catches carries the game's own debuff modifier
/// (m_DebuffModifier) for AbilityDuration (2.5): disarmed, and slowed by SlowPercent (0, 28 once upgraded). The game's
/// wall of sand it leaves behind is not built.
/// </summary>
public sealed class DeadlockAbilityThrowSand : DeadlockAbility
{
	public DeadlockAbilityThrowSand( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		var range = Property( "AbilityCastRange", 25f * DeadlockHeroData.UnitsPerMeter );
		var damage = Property( "Damage" );
		if ( range <= 0f || damage <= 0f ) return false;

		var facing = Rotation.FromYaw( Hero.EyeAngles.yaw );
		var forward = facing.Forward;
		var across = facing.Right;
		var from = Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.5f + Property( "HeightOffGround", 20f ));

		PlaySound( Slot.Data?.GetStringProperty( "m_strCastDelaySound" ) );
		Hero.Trigger( Slot.CastAction );

		var debuff = Debuff();

		foreach ( var target in Hero.Scene.FindInPhysics( new Sphere( Hero.WorldPosition, range + 64f ) ) )
		{
			if ( !target.IsValid() || target == Hero.GameObject || Hero.GameObject.IsDescendant( target ) ) continue;
			if ( target.GetComponentInParent<Component.IDamageable>() is not { } victim ) continue;
			if ( !IsEnemy( target ) ) continue;

			var to = target.WorldPosition + Vector3.Up * 32f - from;
			var along = Vector3.Dot( to, forward );
			if ( along < 0f || along > range ) continue;

			// The blast widens as it travels, so the width that matters is the one at the unit's own distance.
			var half = (Property( "InitialWidth", 5f * DeadlockHeroData.UnitsPerMeter )
				+ Property( "GrowthPerMeter", 0.5f * DeadlockHeroData.UnitsPerMeter ) * (along / DeadlockHeroData.UnitsPerMeter)) * 0.5f;
			if ( MathF.Abs( Vector3.Dot( to, across ) ) > half ) continue;

			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = damage };
			hit.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( target, hit );
			victim.OnDamage( hit );
			DeadlockStatus.Apply( target, debuff );
		}

		PlaySound( Slot.Data?.GetStringProperty( "m_strHitConfirmationSound" ) );
		Finish();
		return true;
	}

	// The game's debuff modifier on what the sand catches: a disarm (MODIFIER_STATE_DISARMED) with the upgraded
	// slow riding it, wearing the modifier's own particle.
	private DeadlockStatusSpec Debuff()
	{
		var modifier = Slot.Data?.GetSubCollection( "m_DebuffModifier" );
		return new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = modifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
			Duration = Property( "AbilityDuration" ),
			Disarmed = true,
			SlowPercent = Property( "SlowPercent" ),
			Particle = modifier?.GetStringProperty( "m_DebuffParticle" )
		};
	}
}
