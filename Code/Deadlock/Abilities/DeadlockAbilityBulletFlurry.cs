using System;

namespace Deadlock;

/// <summary>
/// Haze's Bullet Flurry (ability_bullet_flurry): a channel of AbilityDuration (3.5) after AbilityCastDelay (0.4) in which
/// the caster keeps firing on his own at anything within Radius (16m), one target a tick, each round landing for the
/// weapon's own bullet damage plus WeaponDamageBonus (7) at BonusFireRate (25) percent more shots a second, wearing the
/// game's channel and cast particles. The EvasionPercent (30) the flurry gives him rides no dodge this package has.
/// </summary>
public sealed class DeadlockAbilityBulletFlurry : DeadlockAbilityChannel
{
	private float carry;
	private DeadlockParticleEffect flurry;

	public DeadlockAbilityBulletFlurry( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override float ChannelTime => Property( "AbilityDuration", 3.5f );

	protected override bool Begin( SceneTraceResult aim )
	{
		if ( Property( "Radius" ) <= 0f || Hero.Primary is null ) return false;

		carry = MathF.Max( Property( "AbilityCastDelay", 0.4f ), 0f );
		flurry = Play( Slot.Data?.GetStringProperty( "m_ChannelParticle" ), Hero.WorldPosition, Rotation.FromYaw( Hero.EyeAngles.yaw ), true );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastDelaySound" ) );
		Hero.Trigger( Slot.Data?.GetStringProperty( "m_strAG2ChannelingAction" ) ?? Slot.CastAction );
		return true;
	}

	protected override void ChannelTick( float dt )
	{
		carry -= dt;
		if ( carry > 0f ) return;

		// The rounds come at the weapon's own cycle, sped up by the flurry's fire rate bonus.
		var cycle = Hero.Primary.Interval / (1f + Property( "BonusFireRate", 25f ) * 0.01f);
		carry = MathF.Max( cycle, 0.02f );
		Fire( MathF.Max( Property( "TargetsPerTick", 1f ), 1f ) );
	}

	private void Fire( float targets )
	{
		var radius = Property( "Radius", 16f * DeadlockHeroData.UnitsPerMeter );
		var damage = Hero.Primary.Damage + Property( "WeaponDamageBonus" );
		var from = Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.7f);

		var fired = 0;
		foreach ( var unit in Hero.Scene.FindInPhysics( new Sphere( Hero.WorldPosition, radius ) ) )
		{
			if ( fired >= targets ) break;
			if ( !unit.IsValid() || unit == Hero.GameObject || Hero.GameObject.IsDescendant( unit ) ) continue;
			if ( unit.GetComponentInParent<Component.IDamageable>() is not { } victim ) continue;
			if ( !IsEnemy( unit ) ) continue;

			var to = unit.WorldPosition + Vector3.Up * 32f;
			var wall = Hero.Scene.Trace.Ray( from, to )
				.IgnoreGameObjectHierarchy( Hero.GameObject )
				.WithoutTags( DeadlockHero.PassableTag, "trigger" )
				.Run();
			if ( wall.Hit && !wall.GameObject.IsValid() ) continue;

			var at = wall.Hit ? wall.EndPosition : to;
			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = at, Damage = damage };
			hit.Tags.Add( "bullet" );
			DeadlockStatus.ScaleIncoming( unit, hit );
			victim.OnDamage( hit );
			Play( Hero.Primary.Flash, at, Rotation.LookAt( to - from ), false );
			fired++;
		}
	}

	public override void End() => DeadlockHero.StopEffect( ref flurry );
}
