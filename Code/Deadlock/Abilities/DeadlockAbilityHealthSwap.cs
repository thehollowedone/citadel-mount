using System;

namespace Deadlock;

/// <summary>
/// Ghost's Blood Exchange (ability_health_swap): swaps health percentages with one enemy hero in the targeting cone
/// (90) within AbilityCastRange (5.5m). Neither side is left under its floor - EnemyMinHealthPct for the victim,
/// MinHealthTakenPct for Ghost, both 30 - and the cast needs MinDiffToCast (10) of a percentage between the two
/// before it fires at all; the victim is slowed EnemySlowPct (56) for the AbilityDuration (0.25) the exchange holds.
/// The game's silence radius and its own buff carry zeros at level one.
/// </summary>
public sealed class DeadlockAbilityHealthSwap : DeadlockAbility
{
	public DeadlockAbilityHealthSwap( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		var victim = UnitTarget( aim, Property( "AbilityCastRange", 5.5f * DeadlockHeroData.UnitsPerMeter ),
			Slot.Data?.GetFloatProperty( "m_flTargetingConeAngle", 90f ) ?? 90f );
		if ( victim is null ) return false;

		if ( victim == Hero.GameObject || !IsEnemy( victim ) ) return false;
		if ( victim.GetComponentInParent<DeadlockHero>() is not { } other || other.KnockedOut || Hero.KnockedOut ) return false;
		if ( Hero.MaxHealth <= 0f || other.MaxHealth <= 0f ) return false;

		var mine = Hero.Health / Hero.MaxHealth;
		var theirs = other.Health / other.MaxHealth;
		if ( MathF.Abs( mine - theirs ) < Property( "MinDiffToCast", 0.1f ) ) return false;

		var held = Slot.Duration;
		var exchange = SwapModifier;

		Play( exchange?.GetStringProperty( "m_BloodExchangeParticle" ), Hero.WorldPosition, Hero.WorldRotation, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastDelaySound" ) );
		PlaySound( Slot.Data?.GetStringProperty( "m_strHitConfirmationSound" ), other.WorldPosition );
		Hero.Trigger( Slot.CastAction );

		// Each side takes the other's share, held at its own floor.
		TakePercent( other, MathF.Max( mine, Property( "EnemyMinHealthPct", 30f ) * 0.01f ) );
		TakePercent( Hero, MathF.Max( theirs, Property( "MinHealthTakenPct", 30f ) * 0.01f ) );

		DeadlockStatus.Apply( other.GameObject, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = exchange?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
			Duration = MathF.Max( held, Property( "PostCastHoldTime", 0.2f ) ),
			SlowPercent = Property( "EnemySlowPct", 56f ),
		} );

		Finish();
		return true;
	}

	/// <summary>
	/// Puts a hero at a share of its health. Heal takes the rise; a fall is the hero's own damage intake, so the
	/// hit is sized for the tech resist and amplification it will be scaled by on the way in - the swap moves a
	/// share of health, not a hit.
	/// </summary>
	private void TakePercent( DeadlockHero hero, float percent )
	{
		var target = Math.Clamp( percent, 0f, 1f ) * hero.MaxHealth;
		var delta = target - hero.Health;
		if ( delta > 0f )
		{
			hero.Heal( delta );
			return;
		}
		if ( delta >= 0f ) return;

		// The intake it will meet: the gear's tech resist and the hero's own starting one (Lash's 10, Synth's -15).
		var scale = MathF.Max( (1f - Math.Clamp( hero.GearTechResist + (hero.Data?.TechResist ?? 0f), -100f, 90f ) * 0.01f) *
			DeadlockStatus.DamageTakenScale( hero.GameObject ), 0.05f );
		var hit = new DamageInfo
		{
			Attacker = Hero.GameObject,
			Position = hero.WorldPosition,
			Damage = -delta / scale,
		};
		hit.Tags.Add( "ability" );
		((Component.IDamageable)hero).OnDamage( hit );
	}

	private KVObject SwapModifier => Slot.Data?.GetSubCollection( "m_SwapModifier" );
}
