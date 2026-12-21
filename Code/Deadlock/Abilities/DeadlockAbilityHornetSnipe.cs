using System;
using Sandbox.Npcs;

namespace Deadlock;

/// <summary>
/// Vindicta's Assassinate (citadel_ability_hornet_snipe): the hero sights down the laser for TimeToFullCharge (1s)
/// and fires at full charge - a shot out to Range (1000m, so the world is what stops it) for Damage (90,
/// spirit-scaled), plus LowHealthEnemyDamageBonus (90, spirit-scaled) against a victim under
/// LowHealthEnemyThresholdPct (50) of its health, and HeadshotBonus (20) percent more when the shot lands on the
/// head box - the game's own reading of the property, the percent the carbines' shared HeadShot Bonus label
/// prints. The round's own travel trail (the weapon's m_szBulletTravelTracerParticle) is not drawn: the shot is
/// the sight, the flash at what it struck and the hit.
/// </summary>
public sealed class DeadlockAbilityHornetSnipe : DeadlockAbility
{
	private float charge;
	private bool charging;
	private DeadlockParticleEffect sight;

	public DeadlockAbilityHornetSnipe( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Scaled( "Damage", Slot.Damage ) <= 0f ) return false;

		charging = true;
		charge = Property( "TimeToFullCharge", 1f );
		sight = Play( Slot.Data?.GetStringProperty( "m_LaserSightParticleOwnerOnly" ), Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.6f),
			Rotation.From( Hero.EyeAngles ), true );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( !charging ) return;

		charge -= dt;
		if ( charge > 0f ) return;

		charging = false;
		Fire();
		Finish();
	}

	public override void End()
	{
		charging = false;
		DeadlockHero.StopEffect( ref sight );
	}

	private void Fire()
	{
		var from = Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.6f);
		var facing = Rotation.From( Hero.EyeAngles );
		var to = from + facing.Forward * Property( "Range", 1000f * DeadlockHeroData.UnitsPerMeter );

		var trace = Hero.Scene.Trace.Ray( from, to )
			.Radius( Property( "ShotRadius", 4f ) )
			.IgnoreGameObjectHierarchy( Hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag, "trigger", DeadlockHero.HurtboxTag )
			.UseHitboxes()
			.Run();

		var at = trace.Hit ? trace.EndPosition : to;
		Play( Slot.Data?.GetStringProperty( "m_AssassinateShotParticle" ), at, facing, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strHitConfirmationSound" ) );

		var target = trace.Hit && trace.GameObject.IsValid() ? trace.GameObject : null;
		if ( target is null || target.GetComponentInParent<Component.IDamageable>() is not { } victim || !IsEnemy( target ) ) return;

		var max = MaxHealthOf( target );
		var low = max > 0f && HealthOf( target ) < max * Property( "LowHealthEnemyThresholdPct", 50f ) * 0.01f;
		var damage = Scaled( "Damage", Slot.Damage ) + (low ? Scaled( "LowHealthEnemyDamageBonus", Property( "LowHealthEnemyDamageBonus" ) ) : 0f);

		// A head box pays the ability's own HeadshotBonus, the way the weapon's crit curve pays its multiplier.
		var head = trace.Hitbox?.Bone?.Name is { } bone && bone.Contains( "head", StringComparison.OrdinalIgnoreCase );
		if ( head ) damage *= 1f + Property( "HeadshotBonus" ) * .01f;

		var hit = new DamageInfo { Attacker = Hero.GameObject, Position = at, Damage = damage };
		hit.Tags.Add( "ability" );
		if ( head ) hit.Tags.Add( "crit" );
		DeadlockStatus.ScaleIncoming( target, hit );
		victim.OnDamage( hit );
		PlaySound( Slot.ImpactSound, at );
	}

	private static float HealthOf( GameObject unit )
	{
		if ( unit.GetComponentInParent<DeadlockHero>() is { Active: true } hero ) return hero.Health;
		if ( unit.GetComponentInParent<BaseNpc>() is { } npc ) return npc.Health;
		return 0f;
	}

	private static float MaxHealthOf( GameObject unit )
	{
		if ( unit.GetComponentInParent<DeadlockHero>() is { Active: true } hero ) return hero.MaxHealth;
		if ( unit.GetComponentInParent<BaseNpc>() is { } npc ) return npc.MaxHealth;
		return 0f;
	}
}
