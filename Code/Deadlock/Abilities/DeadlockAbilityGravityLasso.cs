using System;

namespace Deadlock;

/// <summary>
/// Astro's Gravity Lasso (ability_gravity_lasso): the enemy nearest the aim, within AbilityCastRange (20m), is caught
/// and dragged after the caster for AbilityDuration (2.25) - pulled toward a point FollowDistance (60) ahead of the
/// hero, no faster than the game's damping lets it chase - wearing the lasso's own beam and target effects, and takes
/// Damage (80, spirit-scaled) when the hold ends. The game's spring-damped drag (m_ePullModel, DampingFactor 8) and
/// the lift it gives are approximated with a spring toward that point; a lane trooper is dragged on its carry, which
/// holds its brain while it moves.
/// </summary>
public sealed class DeadlockAbilityGravityLasso : DeadlockAbility
{
	private GameObject target;
	private float left;
	private DeadlockParticleEffect lasso;

	public DeadlockAbilityGravityLasso( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		var range = Property( "AbilityCastRange", 20f * DeadlockHeroData.UnitsPerMeter );
		var caught = AimedUnit( aim.EndPosition, MathF.Max( range, 1f ) );
		if ( caught is null || (caught.WorldPosition - Hero.WorldPosition).Length > range ) return false;

		target = caught;
		left = Slot.Duration;

		PlaySound( Slot.Data?.GetStringProperty( "m_strCastSound" ) );
		PlaySound( Slot.Data?.GetStringProperty( "m_strHitConfirmationSound" ), caught.WorldPosition );
		lasso = Play( LastoTarget?.GetStringProperty( "m_LassoEffect" ), caught.WorldPosition, Rotation.Identity, false, null, caught );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( !target.IsValid() )
		{
			Finish();
			return;
		}

		left -= dt;
		if ( left <= 0f )
		{
			Slam();
			return;
		}

		// The drag: a spring toward the point the lasso holds the victim at, damped by how far it has to travel.
		var anchor = Hero.WorldPosition + Rotation.From( Hero.EyeAngles ).Forward * Property( "FollowDistance", 60f ) + Vector3.Up * 64f;
		var pull = anchor - target.WorldPosition;
		var damping = Slot.Data?.GetSubCollection( "m_GravityLassoTarget" )?.GetFloatProperty( "m_flDampingFactor", 8f ) ?? 8f;
		Toss( target, pull * MathF.Max( damping, 0.1f ) );
	}

	public override void End()
	{
		DeadlockHero.StopEffect( ref lasso );
		target = null;
	}

	private void Slam()
	{
		var victim = target;
		left = float.MaxValue;

		if ( victim.IsValid() && victim.GetComponentInParent<Component.IDamageable>() is { } receiver )
		{
			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = victim.WorldPosition, Damage = Scaled( "Damage", Property( "Damage", 80f ) ) };
			hit.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( victim, hit );
			receiver.OnDamage( hit );
		}

		var body = victim.IsValid() ? victim : Hero.GameObject;
		PlaySound( LastoTarget?.GetStringProperty( "m_sExpiredSound" ), body, body.WorldPosition );
		Finish();
	}

	private KVObject LastoTarget => Slot.Data?.GetSubCollection( "m_GravityLassoTarget" );
}
