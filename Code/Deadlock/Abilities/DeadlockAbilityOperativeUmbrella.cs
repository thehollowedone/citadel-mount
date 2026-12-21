using System;

namespace Deadlock;

/// <summary>
/// Operative's Umbrella Maneuver (operative_umbrella_maneuver): the gust throws the hero backwards at BackwardsVelocity
/// (13m a second) and up at UpImpulse (15m), and TimeBeforeProjectileLaunch (1.25) later the umbrella fires the charge it
/// took the ride to wind - one round down the aim at the weapon's bullet speed (8000) under its gravity (0.3), bursting
/// for Damage (100, spirit-scaled) in ExplodeRadius (5m). ActivateTime (0.2) is the umbrella's own opening beat before the
/// gust; the entry's air-hang modifier (m_flFallSpeed 10) and its FallSpeedMax (60m) and AirSpeedMax (150m) limits are
/// the game's air-movement rules, which this package's hero runs on its own.
/// </summary>
public sealed class DeadlockAbilityOperativeUmbrella : DeadlockAbility
{
	private enum Step { None, Hanging, Shot }

	private Step step;
	private float wait;
	private Vector3 aimPoint;
	private GameObject shot;
	private DeadlockParticleEffect tracer;
	private Vector3 velocity;
	private float life;

	public DeadlockAbilityOperativeUmbrella( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	private KVObject WeaponInfo => Slot.Data?.GetSubCollection( "m_mapWeaponInfos" )?.GetSubCollection( "primary" );

	public override bool Cast( SceneTraceResult aim )
	{
		var back = (Hero.WorldPosition - aim.EndPosition).WithZ( 0f );
		var heading = back.Length > 64f ? back.Normal : Rotation.FromYaw( Hero.EyeAngles.yaw ).Backward;

		aimPoint = aim.EndPosition;
		step = Step.Hanging;
		wait = MathF.Max( Property( "TimeBeforeProjectileLaunch", 1.25f ) - Property( "ActivateTime", 0.2f ), 0f );
		shot = null;

		Hero.Launch( heading * Property( "BackwardsVelocity" ), Property( "UpImpulse" ) );
		Play( Slot.Data?.GetStringProperty( "m_LaunchParticle" ), Hero.WorldPosition, Rotation.LookAt( heading ), false );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( step == Step.Hanging )
		{
			wait -= dt;
			if ( wait > 0f ) return;
			Fire();
			return;
		}

		if ( step != Step.Shot ) return;
		if ( !shot.IsValid() )
		{
			Finish();
			return;
		}

		life -= dt;
		var from = shot.WorldPosition;
		velocity = velocity.WithZ( velocity.z - Hero.EffectiveGravity * (WeaponInfo?.GetFloatProperty( "m_flBulletGravityScale", 1f ) ?? 1f) * dt );
		var to = from + velocity * dt;

		var trace = Hero.Scene.Trace.Ray( from, to ).Radius( WeaponInfo?.GetFloatProperty( "m_flBulletRadius", 24f ) ?? 24f )
			.IgnoreGameObjectHierarchy( Hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();
		shot.WorldPosition = trace.Hit ? trace.EndPosition : to;

		if ( trace.Hit || life <= 0f || to.z < -500f )
		{
			Burst( shot.WorldPosition );
			return;
		}
	}

	private void Fire()
	{
		var from = Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.7f);
		var across = (aimPoint - from).Length > 16f ? aimPoint - from : Rotation.From( Hero.EyeAngles ).Forward * 512f;

		shot = new GameObject( true, "Umbrella Shot" );
		shot.WorldPosition = from;
		velocity = across.Normal * MathF.Max( WeaponInfo?.GetFloatProperty( "m_flBulletSpeed", 8000f ) ?? 8000f, 100f );
		life = 2f;
		step = Step.Shot;

		Play( Slot.Data?.GetStringProperty( "m_ShootParticle" ), from, Rotation.LookAt( across.Normal ), false );
		PlaySound( Slot.CastSound, from );
		tracer = Play( WeaponInfo?.GetStringProperty( "m_szBulletTravelTracerParticle" ), from,
			Rotation.LookAt( across.Normal ), false, parent: shot );
	}

	private void Burst( Vector3 at )
	{
		DamageArea( at, Property( "ExplodeRadius", 5f * DeadlockHeroData.UnitsPerMeter ), Scaled( "Damage", Slot.Damage ) );
		Play( Slot.Data?.GetStringProperty( "m_ExplodeParticle" ), at, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_ExplodeSound" ) ?? Slot.ImpactSound, at );
		Finish();
	}

	public override void End()
	{
		if ( shot.IsValid() )
			shot.Destroy();
		shot = null;
		DeadlockHero.StopEffect( ref tracer );
	}
}
