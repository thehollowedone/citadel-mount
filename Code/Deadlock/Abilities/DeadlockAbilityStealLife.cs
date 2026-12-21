using System;

namespace Deadlock;

/// <summary>
/// The Vampire Bat's Steal Life (ability_vampirebat_steallife): a rake across the game's cone (TargetingConeAngle
/// 60) out to AbilityCastRange (10m) that deals Damage (60, spirit-scaled) plus MissingHealthDamagePercentage (6)
/// of what each victim has already lost. The game heals its caster RakeHealPerKill (25) for a victim the rake
/// finishes; nothing here reads back who died of a hit, so that heal is the one part left out.
/// </summary>
public sealed class DeadlockAbilityStealLife : DeadlockAbility
{
	public DeadlockAbilityStealLife( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "Damage" ) <= 0f || Property( "TargetingConeAngle" ) <= 0f ) return false;

		var facing = Hero.EyeAngles.yaw;
		var range = Property( "AbilityCastRange", 10f * DeadlockHeroData.UnitsPerMeter );
		var damage = Scaled( "Damage", Property( "Damage" ) );
		var missing = Property( "MissingHealthDamagePercentage" ) * 0.01f;

		Play( Slot.Data?.GetStringProperty( "m_ShootParticle" ), Hero.WorldPosition, Rotation.FromYaw( facing ), false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strSlashSound" ) );

		foreach ( var target in ConeTargets( facing, Property( "TargetingConeAngle", 60f ), range ) )
		{
			// The percentage rides what the victim has already lost, which only a victim with a health of its own
			// can report; a body without one takes the flat rake.
			var taken = damage;
			if ( target.GetComponentInParent<DeadlockHero>() is { Active: true } victim && missing > 0f )
				taken += MathF.Max( 0f, victim.MaxHealth - victim.Health ) * missing;

			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = taken };
			hit.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( target, hit );
			target.GetComponentInParent<Component.IDamageable>().OnDamage( hit );
			Play( Slot.Data?.GetStringProperty( "m_DamageTargetParticle" ), target.WorldPosition, Rotation.FromYaw( facing ), false );
		}

		PlaySound( Slot.Data?.GetStringProperty( "m_strHitConfirmSound" ) );
		Finish();
		return true;
	}
}
