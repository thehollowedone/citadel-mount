using System;

namespace Deadlock;

/// <summary>
/// The Artist's Ink Wash (ability_artist_rollingprojectile): a roller thrown at the game's own speed (975, up 100,
/// gravity 1.3) that lands for the ink its roll has gathered - MinDamage (50, spirit-scaled) at the hand growing to
/// MaxDamage (100, spirit-scaled) after MaxDamageTime (2s) - in a splash of ExplosionRadius (15m), but only in the
/// ExplosionCone (90) degrees the roll was going, slowing what it catches by FadingSlowPercent (60) for
/// SlowDuration (2) and leaving its paint on the ground there. The game's slide it lets its own side take across the
/// paint is a movement rule this mount doesn't run.
/// </summary>
public sealed class DeadlockAbilityRollingProjectile : DeadlockAbilityProjectile
{
	private Vector3 heading;
	private float age;

	public DeadlockAbilityRollingProjectile( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Ink Roller";

	protected override bool HasPayload => true;

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		Play( Slot.Data?.GetStringProperty( "m_ConeParticle" ), at, Rotation.LookAt( heading ), false );
		Play( Slot.Data?.GetStringProperty( "m_ImpactParticle" ), at, Rotation.Identity, false );
		PlaySound( Slot.ImpactSound, at );

		if ( heading.Length < 0.1f && trace.Hit ) heading = -trace.Normal;
		var ramp = Math.Clamp( age / MathF.Max( Property( "MaxDamageTime", 2f ), 0.01f ), 0f, 1f );
		var damage = MathX.Lerp( Scaled( "MinDamage", Property( "MinDamage", 50f ) ), Scaled( "MaxDamage", Property( "MaxDamage", 100f ) ), ramp );
		var radius = Property( "ExplosionRadius", 15f * DeadlockHeroData.UnitsPerMeter );
		var half = Property( "ExplosionCone", 90f ) * 0.5f;
		var facing = DeadlockHero.YawOf( heading );
		var slow = new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Key,
			Duration = Property( "SlowDuration", 2f ),
			SlowPercent = Property( "FadingSlowPercent", 60f ),
			Particle = Slot.Data?.GetSubCollection( "m_SlowModifier" )?.GetStringProperty( "m_strParticleEffect" ),
		};

		foreach ( var target in Hero.Scene.FindInPhysics( new Sphere( at, radius ) ) )
		{
			if ( !target.IsValid() || target == Hero.GameObject || Hero.GameObject.IsDescendant( target ) ) continue;
			if ( target.GetComponentInParent<Component.IDamageable>() is not { } victim || !IsEnemy( target ) ) continue;

			var toVictim = (target.WorldPosition + Vector3.Up * 32f) - at;
			if ( MathF.Abs( MathX.DeltaDegrees( DeadlockHero.YawOf( toVictim ), facing ) ) > half ) continue;

			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = damage };
			hit.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( target, hit );
			victim.OnDamage( hit );
			DeadlockStatus.Apply( target, slow );
		}

		Play( Slot.Data?.GetSubCollection( "m_GroundAuraModifier" )?.GetSubCollection( "m_modifierProvidedByAura" )
			?.GetStringProperty( "m_SlideParticle" ), at, Rotation.LookAt( heading ), false );
		Finish();
	}

	public override void Tick( float dt )
	{
		age += dt;
		var before = projectile.IsValid() ? projectile.WorldPosition : Vector3.Zero;
		base.Tick( dt );
		if ( projectile.IsValid() && (projectile.WorldPosition - before).Length > 0.5f )
			heading = (projectile.WorldPosition - before).Normal;
	}

	protected override float LifeTime => 3f;
}
