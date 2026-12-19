using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// Lash's Flog (ability_lash_flog): a whipcrack that hits the units in the game's cone (TargetingConeAngle 40) out
/// to its cast range (20m) for the game's damage (65, spirit-scaled), up to the game's own target limit (30), and
/// bleeds each hit back into Lash: HealPctVsHeroes (40) of the damage against heroes, HealPctVsNonHeroes (16)
/// against the rest, wearing the game's own cast, impact and leech particles.
/// </summary>
public sealed class DeadlockAbilityFlog : DeadlockAbility
{
	public DeadlockAbilityFlog( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Slot.Damage <= 0f || Slot.Range <= 0f ) return false;

		var across = (aim.EndPosition - Hero.WorldPosition).WithZ( 0f );
		if ( across.Length < 16f ) return false;

		var facing = DeadlockHero.YawOf( across );
		var half = Property( "TargetingConeAngle", 40f ) * 0.5f;
		Play( CastParticle, Hero.WorldPosition, Rotation.FromYaw( facing ), false );

		// The game's whip takes the nearest units inside its cone, to its own target limit.
		var damage = Scaled( "Damage", Slot.Damage );
		var healed = 0f;
		var hits = 0;
		foreach ( var target in Hero.Scene.FindInPhysics( new Sphere( Hero.WorldPosition, Slot.Range + 64f ) ) )
		{
			if ( hits >= TargetLimit ) break;
			if ( !target.IsValid() || target == Hero.GameObject || target.IsDescendant( Hero.GameObject ) ) continue;
			if ( target.GetComponentInParent<Component.IDamageable>() is not { } victim ) continue;
			if ( !IsEnemy( target ) ) continue;

			var toVictim = (target.WorldPosition + Vector3.Up * 32f) - (Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.6f));
			if ( toVictim.Length > Slot.Range + 64f ) continue;
			if ( MathF.Abs( MathX.DeltaDegrees( DeadlockHero.YawOf( toVictim ), facing ) ) > half ) continue;

			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = damage };
			hit.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( target, hit );
			victim.OnDamage( hit );
			healed += damage * (target.GetComponentInParent<DeadlockHero>() is { Active: true } ? HealVsHeroes : HealVsOthers) * 0.01f;
			Play( Slot.ImpactParticle, target.WorldPosition, Rotation.FromYaw( facing ), false );
			hits++;
		}

		if ( healed > 0f )
		{
			Hero.Heal( healed );
			Play( LeechParticle, Hero.WorldPosition, Rotation.FromYaw( facing ), false );
		}
		PlaySound( HitConfirmSound, Hero.WorldPosition );
		Finish();
		return true;
	}

	public override void Tick( float dt ) { }

	private int TargetLimit => Math.Max( 1, (int)Property( "AbilityUnitTargetLimit", 30f ) );

	private float HealVsHeroes => Property( "HealPctVsHeroes", 40f );

	private float HealVsOthers => Property( "HealPctVsNonHeroes", 16f );

	private string CastParticle => Slot.Data?.GetStringProperty( "m_FlogParticle" );

	private string LeechParticle => Slot.Data?.GetStringProperty( "m_FlogLifeLeachParticle" );

	private string HitConfirmSound => Slot.Data?.GetStringProperty( "m_strHitConfirmSound" );
}
