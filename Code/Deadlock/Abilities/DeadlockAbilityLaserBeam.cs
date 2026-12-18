using System;

namespace Deadlock;

/// <summary>
/// Bebop's Laser Beam (citadel_ability_bebop_laser_beam): a channeled beam the game's own length (BeamLength 70m)
/// and width (BeamWidth 2.9m) that the wall ends, ticking the game's DPS (160, spirit-scaled) every Interval (0.1)
/// onto every unit along the line and holding each for SlowPercent (20) over SlowTargetDuration (0.5), wearing the
/// game's own beam and hit particles. The hero crawls at ChannelMoveSpeed (1.8m/s) while it holds. The game lets
/// the cast button end the channel early; nothing here reads the hero's buttons, so it runs its length unless a
/// stun or a knockout breaks it.
/// </summary>
public sealed class DeadlockAbilityLaserBeam : DeadlockAbilityChannel
{
	private DeadlockParticleEffect beam;
	private GameObject beamEnd;
	private Vector3 direction;
	private float tickCarry;

	public DeadlockAbilityLaserBeam( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override bool Begin( SceneTraceResult aim )
	{
		if ( Property( "DPS" ) <= 0f || Property( "BeamLength" ) <= 0f ) return false;
		var particle = Slot.Data?.GetStringProperty( "m_BeamParticle" );
		if ( string.IsNullOrWhiteSpace( particle ) ) return false;

		direction = Rotation.From( Hero.EyeAngles ).Forward;
		tickCarry = 0f;
		beam = Play( particle, Hero.WorldPosition, Rotation.LookAt( direction ), true );
		if ( !beam.IsValid() ) return false;
		beamEnd = beam.ControlPoints.Count > 1 ? beam.ControlPoints[1] : null;
		PlaySound( Slot.Data?.GetStringProperty( "m_strLaserStartSound" ), Hero.WorldPosition );

		// The game channels its own loop action, which the cast action gives way to.
		Hero.Trigger( Slot.Data?.GetStringProperty( "m_strAG2ChannelingAction" ) ?? Slot.CastAction );
		return true;
	}

	protected override void ChannelTick( float dt )
	{
		if ( !beam.IsValid() )
		{
			Finish();
			return;
		}

		// The beam follows the look, the way the game's own swings.
		direction = Rotation.From( Hero.EyeAngles ).Forward;
		var from = Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.8f);
		var reach = from + direction * Property( "BeamLength" );
		var wall = Hero.Scene.Trace.Ray( from, reach )
			.IgnoreGameObjectHierarchy( Hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();
		var end = wall.Hit ? wall.EndPosition : reach;
		if ( beamEnd.IsValid() )
			beamEnd.WorldPosition = end;

		tickCarry -= dt;
		if ( tickCarry > 0f ) return;
		tickCarry = MathF.Max( Property( "Interval", 0.1f ), 0.05f );
		Sweep( from, end );
	}

	/// <summary>One tick of the beam: the game's DPS and slow on everything along the line it covers.</summary>
	private void Sweep( Vector3 from, Vector3 end )
	{
		var damage = Scaled( "DPS", Property( "DPS" ) ) * tickCarry;
		var width = Property( "BeamWidth", 2.9f * DeadlockHeroData.UnitsPerMeter ) * 0.5f + Hero.Radius;
		var hitParticle = Slot.Data?.GetStringProperty( "m_BeamHitParticle" );
		var facing = Rotation.LookAt( direction );

		foreach ( var target in Hero.Scene.FindInPhysics( new BBox( Vector3.Min( from, end ) - Vector3.One * 64f, Vector3.Max( from, end ) + Vector3.One * 64f ) ) )
		{
			if ( !target.IsValid() || target == Hero.GameObject || target.IsDescendant( Hero.GameObject ) ) continue;
			if ( target.GetComponentInParent<Component.IDamageable>() is not { } victim ) continue;
			// The beam rides at the hero's chest; a unit's middle is what the game's width catches.
			if ( DeadlockAbility.SegmentDistance( target.WorldPosition + Vector3.Up * 32f, from, end ) > width ) continue;

			if ( damage > 0f )
			{
				var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = damage };
				hit.Tags.Add( "ability" );
				DeadlockStatus.ScaleIncoming( target, hit );
				victim.OnDamage( hit );
				if ( !string.IsNullOrWhiteSpace( hitParticle ) )
					Play( hitParticle, target.WorldPosition, facing, false );
			}
			DeadlockStatus.Apply( target, new DeadlockStatusSpec
			{
				Attacker = Hero.GameObject,
				Name = Slot.Key,
				Duration = Property( "SlowTargetDuration", 0.5f ),
				SlowPercent = Property( "SlowPercent", 20f ),
				Particle = Slot.Data?.GetSubCollection( "m_RestrictionModifier" )?.GetStringProperty( "m_strParticleEffect" ),
			} );
		}
	}

	public override void End()
	{
		DeadlockHero.StopEffect( ref beam );
		beamEnd = null;
		PlaySound( Slot.Data?.GetStringProperty( "m_strLaserEndSound" ), Hero.WorldPosition );
	}
}
