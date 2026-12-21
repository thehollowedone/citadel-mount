using System;

namespace Deadlock;

/// <summary>
/// Kali's Whirling Blade (ability_kali_dust_storm): a thrown blade that lands and stands a dust storm for
/// AbilityDuration (5), reaching Radius (3.5m). The storm hunts the nearest enemy within TrackingDistance (15m),
/// crossing at TornadoSpeed (600) and easing in at CloseRangeSpeed (80) once it is on them, and rides
/// DistanceAboveGround (2m) over the floor. Every TickRate (0.25) it deals DPS (50) to what it covers and leaves
/// the aura's debuff - SlowPercent (16), FireRateSlow (20) and GroundDashReductionPercent (-26) - for
/// DebuffDuration (3). The game's step-up probe (ClimbHeight, OpenHeight, DropDownRate) and the split angle
/// (SplitAngle) belong to its terrain and multi-blade handling; the storm here follows the floor it is over.
/// </summary>
public sealed class DeadlockAbilityDustStorm : DeadlockAbilityProjectile
{
	private GameObject storm;
	private DeadlockParticleEffect aura;
	private Vector3 center;
	private float remaining;
	private float carry;
	private float ran;
	private bool landed;

	public DeadlockAbilityDustStorm( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Whirling Blade";

	// The blade's own trail is the storm's particle, which the entry also uses as its thrown trail.
	protected override string ThrowParticle
		=> Slot.Data?.GetSubCollection( "m_GrenadeTrailModifier" )?.GetStringProperty( "m_strParticleStatusEffect" );

	// The blade's own sweep radius, from the entry: 20 units.
	protected override float ThrowRadius => MathF.Max( Property( "ThrownObjectRadius", 20f ), 8f );

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		landed = true;
		center = at;
		remaining = Property( "AbilityDuration", 5f );
		carry = 0f;
		ran = 0f;

		storm = new GameObject( true, "Dust Storm" );
		storm.WorldPosition = center;
		aura = Play( Slot.Data?.GetSubCollection( "m_DustStormAura" )?.GetStringProperty( "m_strParticleStatusEffect" ),
			center, Rotation.Identity, false, parent: storm );

		// The thrown blade is spent the moment the storm stands: the storm is the cast from here.
		if ( projectile.IsValid() )
			projectile.Destroy();
		projectile = null;
	}

	public override void Tick( float dt )
	{
		if ( !landed )
		{
			base.Tick( dt );
			return;
		}

		if ( !storm.IsValid() )
		{
			Finish();
			return;
		}

		ran += dt;
		remaining -= dt;
		if ( remaining <= 0f )
		{
			Finish();
			return;
		}

		Drift( dt );

		carry -= dt;
		if ( carry > 0f ) return;
		carry = MathF.Max( Property( "TickRate", 0.25f ), 0.05f );
		Storm();
	}

	// The hunt: the nearest enemy the storm can track, crossed at its travel speed and eased into at the close one.
	private void Drift( float dt )
	{
		var radius = Property( "Radius", 3.5f * DeadlockHeroData.UnitsPerMeter );
		var reach = Property( "TrackingDistance", 15f * DeadlockHeroData.UnitsPerMeter );
		var prey = Nearest( reach );

		if ( prey.IsValid() )
		{
			var to = (prey.WorldPosition - storm.WorldPosition).WithZ( 0f );
			if ( to.Length > 1f )
			{
				// Inside its own reach the storm crowds the victim instead of running past them.
				var speed = to.Length <= radius + Hero.Radius ? Property( "CloseRangeSpeed", 80f ) : Property( "TornadoSpeed", 600f );
				storm.WorldPosition += to.Normal * MathF.Min( speed * dt, to.Length );
			}
		}

		// The storm rides a fixed height over the floor it is crossing, so a drop or a wall foot changes its line.
		var ground = Hero.Scene.Trace.Ray( storm.WorldPosition + Vector3.Up * 400f, storm.WorldPosition - Vector3.Up * 800f )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();
		var floor = ground.Hit ? ground.EndPosition.z : storm.WorldPosition.z;
		storm.WorldPosition = storm.WorldPosition.WithZ( MathF.Max( floor + Property( "DistanceAboveGround", 2f * DeadlockHeroData.UnitsPerMeter ),
			floor + 8f ) );
		storm.WorldRotation = Rotation.FromYaw( ran * 720f );
	}

	private void Storm()
	{
		var radius = Property( "Radius", 3.5f * DeadlockHeroData.UnitsPerMeter );
		var tick = MathF.Max( Property( "TickRate", 0.25f ), 0.05f );
		DamageArea( storm.WorldPosition, radius, Scaled( "DPS", Property( "DPS", 50f ) ) * tick, 0f, Cloud );
	}

	// The aura's own debuff: the two slows the entry names and the dash it shortens, for the debuff's own length.
	private DeadlockStatusSpec Cloud
	{
		get
		{
			var debuff = Slot.Data?.GetSubCollection( "m_DustStormAura" )?.GetSubCollection( "m_modifierProvidedByAura" )
				?.GetSubCollection( "m_DebuffModifier" );
			return new DeadlockStatusSpec
			{
				Attacker = Hero.GameObject,
				Name = Slot.Key,
				Duration = Property( "DebuffDuration", 3f ),
				SlowPercent = Property( "SlowPercent" ),
				FireRatePercent = -Property( "FireRateSlow" ),
				DashScalePercent = Property( "GroundDashReductionPercent" ),
				Particle = debuff?.GetStringProperty( "m_strParticleEffect" ),
			};
		}
	}

	private GameObject Nearest( float reach )
	{
		GameObject best = null;
		var closest = reach;
		foreach ( var unit in Hero.Scene.FindInPhysics( new Sphere( storm.WorldPosition, reach ) ) )
		{
			if ( !unit.IsValid() || unit == Hero.GameObject || Hero.GameObject.IsDescendant( unit ) ) continue;
			if ( unit.GetComponentInParent<Component.IDamageable>() is null || !IsEnemy( unit ) ) continue;

			var distance = (unit.WorldPosition - storm.WorldPosition).Length;
			if ( distance >= closest ) continue;
			closest = distance;
			best = unit;
		}
		return best;
	}

	public override void End()
	{
		PlaySound( Slot.Data?.GetSubCollection( "m_DustStormAura" )?.GetStringProperty( "m_sEndSound" ),
			storm.IsValid() ? storm.WorldPosition : Hero.WorldPosition );
		DeadlockHero.StopEffect( ref aura );
		if ( storm.IsValid() )
			storm.Destroy();
		storm = null;
		landed = false;
		base.End();
	}
}
