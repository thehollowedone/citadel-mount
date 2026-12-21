using System;

namespace Deadlock;

/// <summary>
/// Fathom's Breach (fathom_breach): the hero throws himself along the aim at the ability's projectile speed (1000) with
/// the projectile's own lift (m_flUpSpeed 100) under its gravity (m_flGravityScale 1.4), and on touching down bursts
/// for Damage (80, spirit-scaled) in ExplosionRadius (6m), knocking what it caught into the air at TossSpeed (350). The
/// aim only sets the heading: the leap keeps the speed the entry gives it, so a press aimed short still carries the
/// whole throw. m_flTriggerRadius (5) and WallImpactLookAheadDistance (100) size the game's projectile body against
/// walls; here the hero's own body does the travelling.
/// </summary>
public sealed class DeadlockAbilityFathomBreach : DeadlockAbility
{
	private Vector3 across;
	private float up;
	private float life;
	private bool airborne;
	private bool landed;

	public DeadlockAbilityFathomBreach( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool ClaimsMovement => !landed;

	private KVObject Projectile => Slot.Data?.GetSubCollection( "m_mapProjectileInfos" )?.GetSubCollection( "primary" );

	private float ThrowSpeed => MathF.Max( Projectile?.GetFloatProperty( "m_flSpeed", 1000f ) ?? 1000f, 100f );

	private float UpSpeed => Projectile?.GetFloatProperty( "m_flUpSpeed", 0f ) ?? 0f;

	private float GravityScale => Projectile?.GetFloatProperty( "m_flGravityScale", 1f ) ?? 1f;

	public override bool Cast( SceneTraceResult aim )
	{
		var flat = (aim.EndPosition - Hero.WorldPosition).WithZ( 0f );
		if ( flat.Length < 16f ) return Hero.NoteCastRefusal( "breach-close" );

		across = flat.Normal * ThrowSpeed;
		up = UpSpeed;
		life = 3f;
		airborne = false;
		landed = false;
		Hero.Launch( across, up );
		Play( Slot.Data?.GetStringProperty( "m_LeapParticle" ), Hero.WorldPosition, Rotation.LookAt( across.Normal ), true );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Move( float dt )
	{
		if ( landed ) return;
		var controller = Hero.Controller;

		// The projectile's own fall, from the moment it leaves: the throw's lift bleeds off at the entry's gravity.
		up -= Hero.EffectiveGravity * GravityScale * dt;
		controller.Velocity = across.WithZ( up );
		controller.Move();

		if ( !controller.IsOnGround )
		{
			airborne = true;
			return;
		}
		if ( airborne ) Land();
	}

	public override void Tick( float dt )
	{
		if ( landed ) return;
		life -= dt;
		if ( life > 0f ) return;
		Land();
	}

	private void Land()
	{
		landed = true;
		var at = Hero.WorldPosition;
		var radius = Property( "ExplosionRadius", 6f * DeadlockHeroData.UnitsPerMeter );
		DamageArea( at, radius, Scaled( "Damage", Slot.Damage ) );
		KnockUp( at, radius );
		Play( Slot.ImpactParticle ?? Slot.Data?.GetStringProperty( "m_ExplosionParticle" ), at, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strExplodeSound" ), at );
		Finish();
	}

	// The knock-up the burst leaves on what it caught: straight up at the entry's own TossSpeed.
	private void KnockUp( Vector3 center, float radius )
	{
		var speed = Property( "TossSpeed", 350f );
		if ( speed <= 0f ) return;

		foreach ( var target in Hero.Scene.FindInPhysics( new Sphere( center, radius ) ) )
		{
			if ( !target.IsValid() || target == Hero.GameObject || Hero.GameObject.IsDescendant( target ) ) continue;
			if ( target.GetComponentInParent<Component.IDamageable>() is null || !IsEnemy( target ) ) continue;
			Toss( target, Vector3.Up * speed );
		}
	}
}
