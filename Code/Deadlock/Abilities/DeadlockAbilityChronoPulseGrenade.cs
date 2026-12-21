using System;

namespace Deadlock;

/// <summary>
/// Chrono's Pulse Grenade (citadel_ability_chrono_pulse_grenade): a grenade thrown at the game's own projectile
/// speed whose ring, once it lands, pulses every PulseInterval (0.8) for AbilityDuration (3.2) - PulseDamage (35,
/// spirit-scaled) in its Radius (5.5m), slowing what it catches by SlowPercent (20) for MovementSlowDuration (0.2).
/// The game widens the ring by RadiusIncreasePerPulse (1m) a pulse; this one keeps the first radius.
/// </summary>
public sealed class DeadlockAbilityChronoPulseGrenade : DeadlockAbilityProjectile
{
	private Vector3 center;
	private float remaining;
	private float carry;

	public DeadlockAbilityChronoPulseGrenade( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Time Bomb";

	// The grenade's damage is its ring's pulses, not a payload in the throw.
	protected override bool HasPayload => Property( "PulseDamage" ) > 0f;

	public override void Tick( float dt )
	{
		if ( remaining <= 0f )
		{
			base.Tick( dt );
			return;
		}

		remaining -= dt;
		carry -= dt;
		if ( carry <= 0f )
		{
			carry = MathF.Max( Property( "PulseInterval", 0.8f ), 0.05f );
			Pulse();
		}
		if ( remaining <= 0f ) Finish();
	}

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		center = at;
		remaining = Property( "AbilityDuration", 3.2f );
		carry = 0f;
		Play( Slot.Data?.GetSubCollection( "m_PulseAreaModifier" )?.GetStringProperty( "m_strParticleEffect" ), at, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetSubCollection( "m_PulseAreaModifier" )?.GetStringProperty( "m_strArmingSound" ), at );

		// The ring is what the grenade leaves; the throw is spent.
		if ( projectile.IsValid() ) projectile.Destroy();
		DeadlockHero.StopEffect( ref trail );
	}

	private void Pulse()
	{
		var damage = Scaled( "PulseDamage", Property( "PulseDamage", 35f ) );
		var radius = Property( "Radius", 5.5f * DeadlockHeroData.UnitsPerMeter );
		var slow = new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = SlowModifier?.GetStringProperty( "_my_subclass_name", Slot.Key + ".slow" ) ?? Slot.Key + ".slow",
			Duration = Property( "MovementSlowDuration", 0.2f ),
			SlowPercent = Property( "SlowPercent", 20f ),
		};

		foreach ( var unit in Hero.Scene.FindInPhysics( new Sphere( center, radius ) ) )
		{
			if ( !unit.IsValid() || unit == Hero.GameObject || Hero.GameObject.IsDescendant( unit ) ) continue;
			if ( unit.GetComponentInParent<Component.IDamageable>() is not { } victim ) continue;
			if ( !IsEnemy( unit ) ) continue;

			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = unit.WorldPosition, Damage = damage };
			hit.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( unit, hit );
			victim.OnDamage( hit );
			DeadlockStatus.Apply( unit, slow );
		}

		PlaySound( Slot.Data?.GetSubCollection( "m_PulseAreaModifier" )?.GetStringProperty( "m_strHitSound" ), center );
	}

	private KVObject SlowModifier => Slot.Data?.GetSubCollection( "m_PulseAreaModifier" )?.GetSubCollection( "m_SlowModifier" );
}
