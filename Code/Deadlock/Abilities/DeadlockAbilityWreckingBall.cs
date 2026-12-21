using System;

namespace Deadlock;

/// <summary>
/// Wrecker's Wrecking Ball (citadel_ability_wrecker_bouldergrenade): the scrap forms in the caster's hands for
/// AbilityChannelTime (1.2) - the entry marks that window CANNOT_CANCEL_DURING_CHANNEL and caps the caster's run at
/// ChannelMoveSpeed (2.5m/s) through it - then flies at the projectile infos' speed (2000) with their up speed (20)
/// and gravity (1). The first enemy it touches takes Damage (150, spirit-scaled at 1.302) and the StunDuration (1)
/// stun; everything else within Radius (7m) of the impact takes ExplosionDamage (80, spirit-scaled at 0.744). The
/// blast throws what it catches ExplosionPushForce (1200) away.
/// </summary>
public sealed class DeadlockAbilityWreckingBall : DeadlockAbilityProjectile
{
	private float forming;
	private float stateCarry;
	private SceneTraceResult throwAim;
	private DeadlockParticleEffect ball;

	public DeadlockAbilityWreckingBall( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Wrecking Ball";

	protected override float LifeTime => Property( "AbilityDuration", 6f );

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "Damage" ) <= 0f ) return false;

		// The ball is formed before it is thrown, so the press starts the wind-up and the flight begins at its end.
		forming = Property( "AbilityChannelTime" );
		if ( forming <= 0f ) return base.Cast( aim );

		throwAim = aim;
		stateCarry = 0f;
		ball = Hero.PlayEffect( Slot.Data?.GetStringProperty( "m_SummonParticle" ), Hero.WorldPosition, Rotation.Identity, true,
			attachment: Slot.Data?.GetStringProperty( "m_SummonParticleAttachment" ) );
		PlaySound( Slot.Data?.GetStringProperty( "m_strChannelSound" ) );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( forming <= 0f )
		{
			base.Tick( dt );
			return;
		}

		// The entry's interrupting state (MODIFIER_STATE_STUNNED) breaks the wind-up, which the player cannot cancel.
		if ( Hero.KnockedOut || DeadlockStatus.IsStunned( Hero.GameObject ) )
		{
			DeadlockHero.StopEffect( ref ball );
			Finish();
			return;
		}

		forming -= dt;
		// The entry's channel mask (BUSY_WITH_ACTION) holds the caster through the wind-up, refreshed so a window
		// that ends takes the state with it instead of holding it for a length it never ran.
		stateCarry -= dt;
		if ( stateCarry <= 0f )
		{
			stateCarry = 0.25f;
			HoldCastStates( "m_bitsChannelEnabledStateMask", 0.3f );
		}
		if ( forming > 0f ) return;

		DeadlockHero.StopEffect( ref ball );
		base.Cast( throwAim );
	}

	public override float MoveSpeedBonus
	{
		get
		{
			if ( forming <= 0f ) return 0f;
			var run = Hero.Data.MaxMoveSpeed + Hero.GearMoveSpeed;
			var cap = Property( "ChannelMoveSpeed", -1f );
			return cap >= 0f ? MathF.Min( 0f, cap - run ) : 0f;
		}
	}

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		var radius = Property( "Radius", 7f * DeadlockHeroData.UnitsPerMeter );
		var damage = Scaled( "Damage", Property( "Damage" ) ) * Hero.ResourceDamageScale;
		var splash = Scaled( "ExplosionDamage", Property( "ExplosionDamage" ) ) * Hero.ResourceDamageScale;
		var push = Property( "ExplosionPushForce" );
		var struck = trace.GameObject.IsValid() ? trace.GameObject.GetComponentInParent<Component.IDamageable>() : null;

		Play( Slot.Data?.GetStringProperty( "m_ExplodeParticle" ), at, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strHitConfirmationSound" ), at );

		var stun = StunAtRank();
		foreach ( var target in Hero.Scene.FindInPhysics( new Sphere( at, radius ) ) )
		{
			if ( !target.IsValid() || target == Hero.GameObject || Hero.GameObject.IsDescendant( target ) ) continue;
			if ( target.GetComponentInParent<Component.IDamageable>() is not { } receiver ) continue;
			if ( !IsEnemy( target ) ) continue;

			// The ball's own victim takes the ball's damage and stun; the rest of the blast takes the reduced damage.
			var direct = struck is not null && receiver == struck;
			var amount = direct ? damage : splash;
			if ( amount > 0f )
			{
				var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = amount };
				hit.Tags.Add( "ability" );
				DeadlockDamage.Tag( hit, "explosion" );
				DeadlockStatus.ScaleIncoming( target, hit );
				receiver.OnDamage( hit );
				Hero.NotifyAbilityHit( target, amount );
			}
			if ( direct )
				DeadlockStatus.Apply( target, stun );

			var away = (target.WorldPosition - at).WithZ( 0f );
			if ( push > 0f && away.Length > 1f )
				Toss( target, away.Normal * push + Vector3.Up * (push * .25f) );
		}
		Finish();
	}

	public override void End()
	{
		DeadlockHero.StopEffect( ref ball );
		base.End();
	}
}
