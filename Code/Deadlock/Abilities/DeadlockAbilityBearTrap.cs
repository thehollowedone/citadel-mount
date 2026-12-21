using System;

namespace Deadlock;

/// <summary>
/// The Priest's Bear Trap (priest_beartrap): the trap is thrown at the game's own projectile speed (900, lifted 200)
/// and, once it lands, arms after ArmTime (0.5) and waits Lifetime (30) for an enemy to come within Radius (2m). The
/// first one that does takes Damage (80, spirit-scaled) and is caught where it stands for ImmobilizeDuration (1.25),
/// wearing the armed, burst and expire particles and the game's own arm, trip and expire sounds. The game's Reveal
/// and stamina costs on its victims ride states this package's statuses don't carry.
/// </summary>
public sealed class DeadlockAbilityBearTrap : DeadlockAbilityProjectile
{
	private Vector3 at;
	private float arm;
	private float life;
	private bool landed;
	private bool armed;
	private DeadlockParticleEffect armedEffect;
	private DeadlockSoundVoice armedHum;

	public DeadlockAbilityBearTrap( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Bear Trap";

	// The trap carries no payload in flight; what it does, it does once it is on the ground and armed.
	protected override bool HasPayload => Property( "Radius" ) > 0f;

	protected override float LifeTime => 3f;

	public override void Tick( float dt )
	{
		if ( landed )
		{
			TrapTick( dt );
			return;
		}

		base.Tick( dt );
	}

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		this.at = at;
		landed = true;
		arm = Property( "ArmTime", 0.5f );
		life = Property( "Lifetime", 30f );

		PlaySound( Slot.Data?.GetStringProperty( "m_strProjBounceSound" ), at );
		if ( projectile.IsValid() ) projectile.Destroy();
		DeadlockHero.StopEffect( ref trail );
	}

	private void TrapTick( float dt )
	{
		life -= dt;
		if ( life <= 0f )
		{
			PlaySound( Slot.Data?.GetStringProperty( "m_strExpiredSound" ), at );
			Finish();
			return;
		}

		if ( !armed )
		{
			arm -= dt;
			if ( arm > 0f ) return;

			// Armed: the trap shows what it is waiting for, and holds its ready hum until it springs.
			armed = true;
			armedEffect = Play( Slot.Data?.GetStringProperty( "m_ArmedParticle" ), at, Rotation.Identity, false );
			armedHum = Loop( Slot.Data?.GetStringProperty( "m_strProjArmedLoopSound" ), at );
			PlaySound( Slot.Data?.GetStringProperty( "m_strArmSound" ), at );
			return;
		}

		var radius = Property( "Radius", 2f * DeadlockHeroData.UnitsPerMeter );
		foreach ( var unit in Hero.Scene.FindInPhysics( new Sphere( at, radius ) ) )
		{
			if ( !unit.IsValid() || unit == Hero.GameObject || Hero.GameObject.IsDescendant( unit ) ) continue;
			if ( unit.GetComponentInParent<Component.IDamageable>() is not { } victim ) continue;
			if ( !IsEnemy( unit ) ) continue;

			var damage = Scaled( "Damage", Property( "Damage" ) );
			if ( damage > 0f )
			{
				var hit = new DamageInfo { Attacker = Hero.GameObject, Position = unit.WorldPosition, Damage = damage };
				hit.Tags.Add( "ability" );
				DeadlockStatus.ScaleIncoming( unit, hit );
				victim.OnDamage( hit );
			}

			DeadlockStatus.Apply( unit, new DeadlockStatusSpec
			{
				Attacker = Hero.GameObject,
				Name = Slot.Key,
				Duration = Property( "ImmobilizeDuration", 1.25f ),
				Root = true,
			} );

			Play( Slot.Data?.GetStringProperty( "m_ExplodeParticle" ), at, Rotation.Identity, false );
			PlaySound( Slot.Data?.GetStringProperty( "m_strHitConfirmationSound" ), at );
			PlaySound( Slot.Data?.GetStringProperty( "m_strDestroyedSound" ), at );
			Finish();
			return;
		}
	}

	public override void End()
	{
		DeadlockHero.StopEffect( ref armedEffect );
		armedHum?.Stop();
		armedHum = null;
		landed = armed = false;
		arm = 0f;
		life = 0f;
	}
}
