using System;

namespace Deadlock;

/// <summary>
/// Kelvin's Ice Grenade (ability_ice_grenade): a lobbed projectile at the game's own bullet speed and gravity that
/// bursts on the first thing it touches, damaging everything in its blast radius and slowing it by the game's
/// SlowPercent (32) for its SlowDuration (4), wearing the game's own slow modifier particle.
/// </summary>
public sealed class DeadlockAbilityGrenade : DeadlockAbility
{
	private const float LifeTime = 3f;

	private GameObject projectile;
	private DeadlockParticleEffect trail;
	private Vector3 velocity;
	private float radius;
	private float life;

	public DeadlockAbilityGrenade( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Slot.Damage <= 0f ) return false;

		// The throw is the game's own projectile: its speed, radius and gravity, from the ability's weapon infos.
		var info = Slot.Data?.GetSubCollection( "m_mapWeaponInfos" )?.GetSubCollection( "primary" );
		var speed = MathF.Max( info?.GetFloatProperty( "m_flBulletSpeed", 1600f ) ?? 1600f, 100f );
		radius = MathF.Max( info?.GetFloatProperty( "m_flBulletRadius", 1.5f ) ?? 1.5f, 1f );

		var from = Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.7f);
		var across = aim.EndPosition - from;
		if ( across.Length < 16f ) return false;

		projectile = new GameObject( true, "Ice Grenade" );
		projectile.WorldPosition = from;
		velocity = across.Normal * speed;
		life = LifeTime;
		trail = Play( TracerParticle, from, Rotation.Identity, false, parent: projectile );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( !projectile.IsValid() )
		{
			Finish();
			return;
		}

		life -= dt;
		var from = projectile.WorldPosition;
		velocity = velocity.WithZ( velocity.z - Hero.EffectiveGravity * GravityScale * dt );
		var to = from + velocity * dt;

		var trace = Hero.Scene.Trace.Ray( from, to ).Radius( radius )
			.IgnoreGameObjectHierarchy( Hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();

		projectile.WorldPosition = trace.Hit ? trace.EndPosition : to;
		if ( !trace.Hit && life > 0f && to.z > -500f )
			return;

		Burst( trace.Hit ? trace.EndPosition : to );
	}

	public override void End()
	{
		if ( projectile.IsValid() )
			projectile.Destroy();
		projectile = null;
		DeadlockHero.StopEffect( ref trail );
	}

	private void Burst( Vector3 at )
	{
		if ( projectile.IsValid() )
			projectile.Destroy();
		projectile = null;

		Play( Slot.ImpactParticle, at, Rotation.Identity, false );
		var slow = DeadlockStatusSpec.Slow( Slot.Data, Hero.GameObject );
		slow.Particle = SlowParticle;
		DamageArea( at, Property( "Radius", 6.5f * DeadlockHeroData.UnitsPerMeter ), Slot.Damage, status: slow );
		Finish();
	}

	private float GravityScale => Slot.Data?.GetSubCollection( "m_mapWeaponInfos" )?.GetSubCollection( "primary" )?.GetFloatProperty( "m_flBulletGravityScale", 1f ) ?? 1f;

	private string TracerParticle => Slot.Data?.GetSubCollection( "m_mapWeaponInfos" )?.GetSubCollection( "primary" )?.GetStringProperty( "m_szBulletTravelTracerParticle" );

	// The slow lives on the game's own debuff modifier, whose particle the victims wear.
	private string SlowParticle => Slot.Data?.GetSubCollection( "m_IceGrenadeSlowModifier" )?.GetStringProperty( "m_strParticleEffect" );
}
