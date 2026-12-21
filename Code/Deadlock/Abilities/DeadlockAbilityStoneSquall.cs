using System;

namespace Deadlock;

/// <summary>
/// Ivy's Kudzu Bomb (citadel_ability_tengu_urn): a bomb thrown at the game's own projectile speed that leaves its
/// squall where it lands for AbilityDuration (4), re-applying DPS (40, spirit-scaled) and SlowPercent (28) out to
/// Radius (6m) on TickRate (0.25), wearing its own aura and debuff particles. The bomb's entangle root builds up
/// over the game's own timer, which nothing here runs.
/// </summary>
public sealed class DeadlockAbilityStoneSquall : DeadlockAbilityProjectile
{
	private Vector3 center;
	private float remaining;
	private float carry;

	public DeadlockAbilityStoneSquall( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Kudzu Bomb";

	// The bomb's damage is its squall's burn, not a payload in the throw.
	protected override bool HasPayload => Property( "DPS" ) > 0f;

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
			carry = MathF.Max( Property( "TickRate", 0.25f ), 0.05f );
			Burn();
		}
		if ( remaining <= 0f ) Finish();
	}

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		center = at;
		remaining = Property( "AbilityDuration", 4f );
		carry = 0f;
		Play( Slot.Data?.GetSubCollection( "m_AuraModifier" )?.GetStringProperty( "m_strParticleEffect" ), at, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetSubCollection( "m_AuraModifier" )?.GetStringProperty( "m_sStartSound" ), at );

		// The squall is what the bomb leaves; the throw is spent.
		if ( projectile.IsValid() ) projectile.Destroy();
		DeadlockHero.StopEffect( ref trail );
	}

	private void Burn()
	{
		var burn = new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Debuff?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
			Duration = carry * 1.5f,
			DamagePerSecond = Scaled( "DPS", Property( "DPS", 40f ) ),
			SlowPercent = Property( "SlowPercent", 28f ),
			TickInterval = carry,
			Particle = Debuff?.GetStringProperty( "m_strParticleEffect" ),
		};

		foreach ( var unit in Hero.Scene.FindInPhysics( new Sphere( center, Property( "Radius", 6f * DeadlockHeroData.UnitsPerMeter ) ) ) )
		{
			if ( !unit.IsValid() || unit == Hero.GameObject || Hero.GameObject.IsDescendant( unit ) ) continue;
			if ( unit.GetComponentInParent<Component.IDamageable>() is null ) continue;
			if ( !IsEnemy( unit ) ) continue;
			DeadlockStatus.Apply( unit, burn );
		}
	}

	private KVObject Debuff => Slot.Data?.GetSubCollection( "m_AuraModifier" )?.GetSubCollection( "m_modifierProvidedByAura" );
}
