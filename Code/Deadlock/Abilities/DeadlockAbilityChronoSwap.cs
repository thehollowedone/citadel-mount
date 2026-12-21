using System;

namespace Deadlock;

/// <summary>
/// Chrono's Paradoxical Swap (citadel_ability_chrono_swap): the hero changes places with the enemy hero it aimed at,
/// within AbilityCastRange (25m), both of them taking SwapDamage (150, spirit-scaled) and the victim held for
/// InitialFreezeTime (0.25), wearing the game's own swap particle at both ends and its cast and hit sounds. The
/// combat barrier the caster keeps and the extra targets a later upgrade swaps ride stats and casts this mount
/// doesn't carry.
/// </summary>
public sealed class DeadlockAbilityChronoSwap : DeadlockAbility
{
	public DeadlockAbilityChronoSwap( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		var range = Property( "AbilityCastRange", 25f * DeadlockHeroData.UnitsPerMeter );
		var target = AimedUnit( aim.EndPosition, MathF.Max( range, 1f ) );
		if ( target is null || (target.WorldPosition - Hero.WorldPosition).Length > range ) return false;

		var mine = Hero.WorldPosition;
		var theirs = target.WorldPosition;

		Hero.WorldPosition = theirs;
		Hero.Controller.Velocity = Vector3.Zero;
		Hero.Transform.ClearInterpolation();
		target.WorldPosition = mine;
		if ( target.GetComponentInParent<DeadlockHero>() is { Controller: { } controller } swapped )
		{
			controller.Velocity = Vector3.Zero;
			swapped.Transform.ClearInterpolation();
		}

		var particle = Slot.Data?.GetStringProperty( "m_MultiSwapEffect" ) ?? Slot.CastParticle;
		Play( particle, mine + Vector3.Up * 32f, Rotation.Identity, false );
		Play( particle, theirs + Vector3.Up * 32f, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastSound" ), mine );
		PlaySound( Slot.Data?.GetStringProperty( "m_strHitConfirmationSound" ), theirs );

		var damage = Scaled( "SwapDamage", Property( "SwapDamage", 150f ) );
		Hurt( target, damage );
		((Component.IDamageable)Hero).OnDamage( new DamageInfo { Attacker = target, Position = mine, Damage = damage } );

		DeadlockStatus.Apply( target, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Key,
			Duration = Property( "InitialFreezeTime", 0.25f ),
			Stunned = true,
		} );

		Hero.Trigger( Slot.CastAction );
		Finish();
		return true;
	}

	private void Hurt( GameObject target, float damage )
	{
		if ( target.GetComponentInParent<Component.IDamageable>() is not { } victim ) return;
		var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = damage };
		hit.Tags.Add( "ability" );
		DeadlockStatus.ScaleIncoming( target, hit );
		victim.OnDamage( hit );
	}
}
