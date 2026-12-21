using System;

namespace Deadlock;

/// <summary>
/// Forge's Rocket Barrage (citadel_ability_rocket_barrage): a barrage for AbilityDuration (8) that fires
/// GrenadesPerSecond (6) rockets a second at the aimed point - no closer than MinDistance (8.5m), no further than
/// AbilityCastRange (36m) - starting at an interval of IntervalRampUpStart (0.35) and winding up over
/// IntervalRampUpTime (0.3) to the full rate. Each rocket flies at the projectile infos' 3500 speed and its UpSpeed
/// (450), spreading inside MaxSpread (5) and bursting where it lands for DamagePerRocket (21, spirit-scaled) in
/// ExplosionRadius (4.5m), flat rather than falling off. The game steers each rocket onto the aim for its first
/// 0.3s; this throws them straight, so a moving aim spreads them.
/// </summary>
public sealed class DeadlockAbilityRocketBarrage : DeadlockAbilityVolley
{
	private float time;
	private float next;
	private Vector3 target;
	private DeadlockParticleEffect ambient;

	public DeadlockAbilityRocketBarrage( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Slot.Duration <= 0f || Scaled( "DamagePerRocket", Property( "DamagePerRocket" ) ) <= 0f ) return false;

		var range = Property( "AbilityCastRange", 36f * DeadlockHeroData.UnitsPerMeter );
		var across = (aim.EndPosition - Hero.WorldPosition).WithZ( 0f );
		var distance = Math.Clamp( across.Length, Property( "MinDistance", 8.5f * DeadlockHeroData.UnitsPerMeter ), range );
		target = Hero.WorldPosition + (across.Length > 1f ? across.Normal : Hero.WorldRotation.Forward) * distance;

		time = 0f;
		next = 0f;
		ambient = Play( BarrageModifier?.GetStringProperty( "m_RocketLaunchAmbientParticle" ), Hero.WorldPosition, Hero.WorldRotation, true );
		Loop( Slot.Data?.GetStringProperty( "m_strBarrageLoop" ), Hero.WorldPosition );
		PlaySound( Slot.Data?.GetStringProperty( "m_strBarrageSound" ) );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		time += dt;
		next -= dt;

		// Once the barrage is over its rockets still fly on to where they land.
		if ( time < Slot.Duration && !Hero.KnockedOut )
		{
			while ( next <= 0f )
			{
				next += Interval;
				Fire();
			}
		}

		StepFlights( dt );
		if ( time >= Slot.Duration && !InFlight )
			Finish();
	}

	public override void End()
	{
		DeadlockHero.StopEffect( ref ambient );
		base.End();
	}

	/// <summary>The game's own ramp: the first rockets go at the slow interval, winding up to the full rate.</summary>
	private float Interval
	{
		get
		{
			var full = 1f / MathF.Max( Property( "GrenadesPerSecond", 6f ), 0.1f );
			var start = MathF.Max( Property( "IntervalRampUpStart", 0.35f ), full );
			var ramp = MathF.Max( Property( "IntervalRampUpTime", 0.3f ), 0.01f );
			return MathX.Lerp( start, full, Math.Clamp( time / ramp, 0f, 1f ) );
		}
	}

	private void Fire()
	{
		var from = Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.7f);
		var across = target - from;
		if ( across.Length < 16f ) return;

		var info = Slot.Data?.GetSubCollection( "m_mapProjectileInfos" )?.GetSubCollection( "primary" );
		var speed = info?.GetFloatProperty( "m_flSpeed", 3500f ) ?? 3500f;
		var up = info?.GetFloatProperty( "m_flUpSpeed", 450f ) ?? 450f;

		// The rockets leave inside the game's spread, a wider fan on the flat than in pitch.
		var spread = Property( "MaxSpread", 5f );
		var direction = Rotation.FromYaw( Game.Random.Float( -spread, spread ) ) *
			(Rotation.FromPitch( Game.Random.Float( -spread * 0.25f, spread * 0.25f ) ) * across.Normal);
		var velocity = direction * speed + Vector3.Up * up;

		Launch( "Rocket", from, velocity, MathF.Max( info?.GetFloatProperty( "m_flTriggerRadius", 3f ) ?? 3f, 1f ),
			MathF.Max( info?.GetFloatProperty( "m_flPhysicsRadius", 1.5f ) ?? 1.5f, 1f ),
			Property( "DetonateTimer", 5f ), Hero.EffectiveGravity * (info?.GetFloatProperty( "m_flGravityScale", 1f ) ?? 1f),
			info?.GetStringProperty( "m_particle" ) ?? BarrageModifier?.GetStringProperty( "m_RocketLaunchParticle" ) );
		PlaySound( BarrageModifier?.GetStringProperty( "m_strFireSound" ), from );
	}

	protected override void Land( Flight flight, SceneTraceResult trace, Vector3 at )
	{
		Play( BarrageModifier?.GetStringProperty( "m_ImpactParticle" ), at, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strExplodeSound" ), at );
		DamageArea( at, Property( "ExplosionRadius", 4.5f * DeadlockHeroData.UnitsPerMeter ),
			Scaled( "DamagePerRocket", Property( "DamagePerRocket" ) ) );
	}

	private KVObject BarrageModifier => Slot.Data?.GetSubCollection( "m_BarrageModifier" );
}
