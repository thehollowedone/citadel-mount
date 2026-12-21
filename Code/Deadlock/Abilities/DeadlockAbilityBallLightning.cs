using System;

namespace Deadlock;

/// <summary>
/// Seven's Ball Lightning (citadel_ability_lightning_ball): a thrown ball that rides the ground at the game's own
/// speed (1700, no gravity), zapping everything in its ShockRadius (4.25m) every TickRate (0.1) for the game's DPS
/// (75, spirit-scaled), each zap wearing the zap modifier's own particle for MinShockDuration (0.5). It bursts at
/// the end of its MaxLifetime (5) with the game's own explode effect. The game's ball rolls along the world; this
/// one rides the floor beneath it and flies through what stands in the way.
/// </summary>
public sealed class DeadlockAbilityBallLightning : DeadlockAbilityProjectile
{
	private float zapCarry;

	public DeadlockAbilityBallLightning( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Ball Lightning";

	// The ball throws no damage payload; its DPS aura is the cast.
	protected override bool HasPayload => Property( "DPS" ) > 0f;

	protected override bool PassThroughWorld => true;

	// The ball flies through what it passes, units included; only its lifetime ends it.
	protected override bool DetonatesOnUnit => false;

	protected override float LifeTime => Property( "MaxLifetime", 5f );

	public override void Tick( float dt )
	{
		base.Tick( dt );
		if ( Finished || !projectile.IsValid() ) return;

		// The ball rides the ground: it drops onto the floor under it so the zap sweeps the field, not the sky.
		var at = projectile.WorldPosition;
		var floor = Hero.Scene.Trace.Ray( at + Vector3.Up * 32f, at - Vector3.Up * 128f )
			.IgnoreGameObjectHierarchy( Hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();
		if ( floor.Hit && !floor.StartedSolid )
			projectile.WorldPosition = at.WithZ( floor.EndPosition.z );

		zapCarry -= dt;
		if ( zapCarry > 0f ) return;
		zapCarry = MathF.Max( Property( "TickRate", 0.1f ), 0.05f );

		var hitAny = false;
		foreach ( var target in Hero.Scene.FindInPhysics( new Sphere( projectile.WorldPosition, ShockRadius ) ) )
		{
			if ( !target.IsValid() || target == Hero.GameObject || Hero.GameObject.IsDescendant( target ) ) continue;
			if ( target.GetComponentInParent<Component.IDamageable>() is not { } victim ) continue;
			if ( !IsEnemy( target ) ) continue;

			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = Scaled( "DPS", Property( "DPS" ) ) * zapCarry };
			hit.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( target, hit );
			victim.OnDamage( hit );
			DeadlockStatus.Apply( target, Zap );
			hitAny = true;
		}
		if ( hitAny )
			PlaySound( ZapSound, projectile.WorldPosition );
	}

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		Play( ExplodeParticle, at, Rotation.Identity, false );
		PlaySound( ExplodeSound, at );
		Finish();
	}

	private float ShockRadius => Property( "ShockRadius", 4.25f * DeadlockHeroData.UnitsPerMeter );

	private KVObject ZapModifier => Slot.Data?.GetSubCollection( "m_ZapModifier" );

	private DeadlockStatusSpec Zap => new()
	{
		Attacker = Hero.GameObject,
		Name = ZapModifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
		Duration = Property( "MinShockDuration", 0.5f ),
		Particle = ZapModifier?.GetStringProperty( "m_ZapParticle" ),
	};

	private string ZapSound => Slot.Data?.GetStringProperty( "m_strHitSound" );

	private string ExplodeParticle => Slot.Data?.GetStringProperty( "m_ExplodeParticle" );

	private string ExplodeSound => Slot.Data?.GetStringProperty( "m_strExplodeSound" );
}
