using System;

namespace Deadlock;

/// <summary>
/// Shiv's Killing Blow (citadel_ability_shiv_killing_blow): the hero leaps at the enemy hero it aimed at, within
/// AbilityCastRange (12m) inside the targeting cone (20 degrees), crossing MoveSpeedToTarget (30m a second) no
/// slower than MinTimeToTarget (0.5), and cuts it for Damage (200). A victim already under EnemyHealthPercent (18) of
/// its health is executed outright, and an execute refills the hero's rage the way the game's does
/// (BonusAbilityResource, the whole bar). The ultimate's passive - what rage pays while it is full, and what its
/// decay takes back - is the hero's own resource (<see cref="DeadlockHero.ResourceValue"/>); the damage buff a kill
/// grants (BuffDamage 8) and the recast window ride verbs this package doesn't carry, and a trooper, whose health
/// this mount doesn't expose, takes the cut without the execute.
/// </summary>
public sealed class DeadlockAbilityKillingBlow : DeadlockAbility
{
	private GameObject target;
	private float flight;
	private float elapsed;

	public DeadlockAbilityKillingBlow( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool ClaimsMovement => true;

	public override bool Cast( SceneTraceResult aim )
	{
		// The game takes what stands in the cone it shows, nearest first.
		var range = Property( "AbilityCastRange", 12f * DeadlockHeroData.UnitsPerMeter );
		var caught = ConeTargets( Hero.EyeAngles.yaw, Slot.Data?.GetFloatProperty( "m_flTargetingConeAngle", 20f ) ?? 20f, range, 1 );
		if ( caught.Count == 0 ) return false;

		target = caught[0];
		var distance = (target.WorldPosition - Hero.WorldPosition).WithZ( 0f ).Length;
		flight = MathF.Max( distance / MathF.Max( Property( "MoveSpeedToTarget", 30f * DeadlockHeroData.UnitsPerMeter ), 1f ),
			Property( "MinTimeToTarget", 0.5f ) );
		elapsed = 0f;

		// The model's "ultimate" set is the skin the strike is worn with.
		Hero.SetBodyVariant( "ultimate" );
		Play( Slot.Data?.GetStringProperty( "m_KillingBlowCastParticle" ), Hero.WorldPosition, Rotation.FromYaw( Hero.EyeAngles.yaw ), false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastDelaySound" ) );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Move( float dt )
	{
		elapsed += dt;
		if ( !target.IsValid() )
		{
			Strike( null );
			return;
		}

		var to = target.WorldPosition - Hero.WorldPosition;
		if ( to.Length <= 96f || elapsed >= flight + 0.5f )
		{
			Strike( target );
			return;
		}

		var controller = Hero.Controller;
		controller.Velocity = to.WithZ( 0f ).Normal * MathF.Max( to.Length / MathF.Max( flight, 0.05f ), 1f );
		controller.Move();
	}

	public override void End()
	{
		target = null;
		elapsed = 0f;
		Hero.SetBodyVariant( "" );
	}

	private void Strike( GameObject victim )
	{
		Play( Slot.Data?.GetStringProperty( "m_AttackParticle" ), Hero.WorldPosition, Rotation.FromYaw( Hero.EyeAngles.yaw ), false );

		if ( victim.IsValid() && victim.GetComponentInParent<Component.IDamageable>() is { } receiver )
		{
			var damage = Property( "Damage", 200f );
			if ( victim.GetComponentInParent<DeadlockHero>() is { MaxHealth: > 0f } hero &&
				hero.Health <= hero.MaxHealth * Property( "EnemyHealthPercent", 18f ) * 0.01f )
			{
				damage = MathF.Max( damage, hero.Health );
				Hero.FillResource();
			}

			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = victim.WorldPosition, Damage = damage };
			hit.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( victim, hit );
			receiver.OnDamage( hit );
			Play( Slot.Data?.GetStringProperty( "m_ImpactParticle" ), victim.WorldPosition, Rotation.Identity, false );
			PlaySound( Slot.Data?.GetStringProperty( "m_strHitConfirmationSound" ), victim.WorldPosition );
		}

		Finish();
	}
}
