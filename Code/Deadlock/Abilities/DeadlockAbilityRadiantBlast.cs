using System;

namespace Deadlock;

/// <summary>
/// The Unicorn's Radiant Blast (ability_unicorn_radiantblast): a cone (TargetingConeAngle 70) out to AbilityCastRange
/// (10m) that deals FlareDamage (40, spirit-scaled) at once and leaves Damage (15) burning every TickRate (0.5) for
/// AbilityDuration (8), healing the caster AbilityLifestealPercentHero (18) of what the flare does to heroes. The
/// extra sweep behind the caster (m_flHitConeAngleExtra 30) and the range the flare gains with the caster's speed
/// (m_flRangeScaleIncreaseMax 1.25) are left out: one cone, the numbers above.
/// </summary>
public sealed class DeadlockAbilityRadiantBlast : DeadlockAbility
{
	public DeadlockAbilityRadiantBlast( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		var flare = Scaled( "FlareDamage", Property( "FlareDamage" ) );
		var angle = Property( "TargetingConeAngle", 70f );
		if ( flare <= 0f || angle <= 0f ) return false;

		var facing = Hero.EyeAngles.yaw;
		var range = Property( "AbilityCastRange", 10f * DeadlockHeroData.UnitsPerMeter );
		var tickRate = MathF.Max( Property( "TickRate", 0.5f ), 0.05f );
		var burn = new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Key,
			Duration = Property( "AbilityDuration", 8f ),
			DamagePerSecond = Scaled( "Damage", Property( "Damage" ) ) / tickRate,
			TickInterval = tickRate,
			Particle = Slot.Data?.GetStringProperty( "m_HitParticle" ),
		};
		var lifesteal = Property( "AbilityLifestealPercentHero", 18f ) * 0.01f;

		Play( Slot.CastParticle, Hero.WorldPosition, Rotation.FromYaw( facing ), false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastDelaySound" ) );

		var healed = 0f;
		foreach ( var target in ConeTargets( facing, angle, range ) )
		{
			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = flare };
			hit.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( target, hit );
			target.GetComponentInParent<Component.IDamageable>().OnDamage( hit );
			DeadlockStatus.Apply( target, burn );
			Play( Slot.Data?.GetStringProperty( "m_HitParticle" ), target.WorldPosition, Rotation.FromYaw( facing ), false );
			if ( target.GetComponentInParent<DeadlockHero>() is { Active: true } )
				healed += flare * lifesteal;
		}

		if ( healed > 0f )
			Hero.Heal( healed );
		PlaySound( Slot.Data?.GetStringProperty( "m_strHitSound" ) );
		Finish();
		return true;
	}
}
