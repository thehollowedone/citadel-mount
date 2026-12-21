using System;

namespace Deadlock;

/// <summary>
/// Inferno's Incendiary (ability_incendiary_projectile): a napalm flask thrown at the projectile infos' 3500 speed
/// that lays a burning strip where it lands, running from the impact out to AbilityCastRange (20m) and widening
/// GrowthPerMeter (0.475m) a metre from InitialWidth (1.5m). Standing in it takes Damage (40, spirit-scaled) a
/// second for DebuffDuration (8), applied every TickRate (0.5), and slows SlowPercent (28) for SlowDuration (4).
/// The game's wave travels out from the impact; this lays the whole strip at once. The 16% the caster's own hits
/// gain on a burning victim rides a per-attacker modifier value the status host doesn't split.
/// </summary>
public sealed class DeadlockAbilityIncendiary : DeadlockAbilityProjectile
{
	private bool burning;
	private Vector3 origin;
	private Vector3 direction;
	private float length;
	private float life;
	private float carry;

	public DeadlockAbilityIncendiary( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Napalm";

	protected override bool HasPayload => true;

	public override void Tick( float dt )
	{
		if ( !burning )
		{
			base.Tick( dt );
			return;
		}

		life -= dt;
		if ( life <= 0f || Hero.KnockedOut )
		{
			Finish();
			return;
		}

		carry -= dt;
		if ( carry > 0f ) return;
		carry = MathF.Max( Property( "TickRate", 0.5f ), 0.05f );
		Burn();
	}

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		PlaySound( Slot.Data?.GetStringProperty( "m_strHitConfirmationSound" ), at );

		// The strip runs on from the impact the way the throw was heading, at the game's own reach.
		var across = (at - Hero.WorldPosition).WithZ( 0f );
		direction = across.Length > 1f ? across.Normal : Rotation.FromYaw( Hero.EyeAngles.yaw ).Forward;
		origin = at;
		length = Property( "AbilityCastRange", 20f * DeadlockHeroData.UnitsPerMeter );
		life = Property( "DebuffDuration", 8f );
		carry = 0f;
		burning = true;

		Play( SprayParticle, at, Rotation.LookAt( direction ), false );
		if ( projectile.IsValid() )
			projectile.Destroy();
	}

	/// <summary>One tick of the strip: everything standing along it takes the napalm and the slow.</summary>
	private void Burn()
	{
		var end = origin + direction * length;
		var half = (Property( "InitialWidth", 1.5f * DeadlockHeroData.UnitsPerMeter ) + Property( "GrowthPerMeter", 0.475f * DeadlockHeroData.UnitsPerMeter ) * length) * 0.5f;
		var box = new BBox( Vector3.Min( origin, end ) - Vector3.One * (half + 64f), Vector3.Max( origin, end ) + Vector3.One * (half + 64f) );
		var napalm = BurnSpec;
		var slow = SlowSpec;

		foreach ( var target in Hero.Scene.FindInPhysics( box ) )
		{
			if ( !target.IsValid() || target == Hero.GameObject || Hero.GameObject.IsDescendant( target ) ) continue;
			if ( target.GetComponentInParent<Component.IDamageable>() is null ) continue;
			if ( !IsEnemy( target ) ) continue;

			var point = target.WorldPosition + Vector3.Up * 32f;
			var along = Math.Clamp( Vector3.Dot( point - origin, direction ), 0f, length );
			var across = point - (origin + direction * along);
			var reach = (Property( "InitialWidth", 1.5f * DeadlockHeroData.UnitsPerMeter ) +
				Property( "GrowthPerMeter", 0.475f * DeadlockHeroData.UnitsPerMeter ) * along) * 0.5f + Hero.Radius;
			if ( across.Length > reach ) continue;

			DeadlockStatus.Apply( target, napalm );
			DeadlockStatus.Apply( target, slow );
		}
	}

	private DeadlockStatusSpec BurnSpec => new()
	{
		Attacker = Hero.GameObject,
		Name = DebuffModifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
		Duration = Property( "DebuffDuration", 8f ),
		DamagePerSecond = Scaled( "Damage", Property( "Damage" ) ),
		TickInterval = MathF.Max( Property( "TickRate", 0.5f ), 0.05f ),
		Particle = DebuffModifier?.GetStringProperty( "m_strParticleEffect" ),
	};

	private DeadlockStatusSpec SlowSpec => new()
	{
		Attacker = Hero.GameObject,
		Name = SlowModifier?.GetStringProperty( "_my_subclass_name", Slot.Key + ".slow" ) ?? Slot.Key + ".slow",
		Duration = Property( "SlowDuration", 4f ),
		SlowPercent = Property( "SlowPercent", 28f ),
		Particle = SlowModifier?.GetStringProperty( "m_strParticleEffect" ),
	};

	// The wave's own spray, the modifier the thrown flask carries onto what it lands on.
	private string SprayParticle => Slot.Data?.GetSubCollection( "m_mapProjectileInfos" )?.GetSubCollection( "primary" )?
		.GetSubCollection( "m_AutoProjectileModifier" )?.GetStringProperty( "m_strParticleEffect" );

	private KVObject DebuffModifier => Slot.Data?.GetSubCollection( "m_DebuffModifier" );

	private KVObject SlowModifier => Slot.Data?.GetSubCollection( "m_SlowModifier" );
}
