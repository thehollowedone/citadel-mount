using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// Bebop's Laser Beam (citadel_ability_bebop_laser_beam): a channeled beam the game's own length (BeamLength 70m)
/// that the wall ends, ticking the game's DPS (160, spirit-scaled) every Interval (0.1) onto every unit in the cone
/// its radii describe — BeamCloseRadius 5m at the hero tapering to BeamEndRadius 4m at the far end — and holding each
/// for SlowPercent (20) over SlowTargetDuration (0.5), wearing the game's own beam and hit particles. The hero crawls
/// at ChannelMoveSpeed (1.8m/s) while it holds. The game lets the cast button end the channel early; nothing here
/// reads the hero's buttons, so it runs its length unless a stun or a knockout breaks it.
///
/// BeamWidth (2.9m) is not the volume the beam hits in and not the width it draws: the particle the beam plays
/// (bebop_laser_beam_tube) seeds its rope radius at 30 units, so the tube it renders is at most 1.5m across and
/// narrows with age. The hits run wider than the visible beam, by the game's own radii.
/// </summary>
public sealed class DeadlockAbilityLaserBeam : DeadlockAbilityChannel
{
	private DeadlockParticleEffect beam;
	private GameObject beamEnd;
	private Vector3 direction;
	private float tickCarry;
	// Who the beam has already touched: its hit cue is an impact, so it plays as the beam finds a unit rather
	// than on every tenth of a second it keeps burning.
	private readonly HashSet<GameObject> touched = [];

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
		PlaySound( Slot.Data?.GetStringProperty( "m_strLaserStartSound" ) );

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

	/// <summary>
	/// One tick of the beam: the game's DPS and slow on everything along the line it covers. The beam is a cone whose
	/// radius runs from BeamCloseRadius at the hero to BeamEndRadius at the far end, and its close section pays
	/// BeamCloseDamagePercent, deepening to the full DPS at the far end.
	/// </summary>
	private void Sweep( Vector3 from, Vector3 end )
	{
		var tickDamage = Scaled( "DPS", Property( "DPS" ) ) * tickCarry;
		var closeRadius = Property( "BeamCloseRadius", 5f * DeadlockHeroData.UnitsPerMeter );
		var endRadius = Property( "BeamEndRadius", 4f * DeadlockHeroData.UnitsPerMeter );
		var closePercent = Property( "BeamCloseDamagePercent", 75f ) * 0.01f;
		var reach = MathF.Max( Property( "BeamLength" ), 1f );
		var hitParticle = Slot.Data?.GetStringProperty( "m_BeamHitParticle" );
		var facing = Rotation.LookAt( direction );

		foreach ( var target in Hero.Scene.FindInPhysics( new BBox( Vector3.Min( from, end ) - Vector3.One * 64f, Vector3.Max( from, end ) + Vector3.One * 64f ) ) )
		{
			if ( !target.IsValid() || target == Hero.GameObject || Hero.GameObject.IsDescendant( target ) ) continue;
			if ( target.GetComponentInParent<Component.IDamageable>() is not { } victim ) continue;
			if ( !IsEnemy( target ) ) continue;

			// The beam rides at the hero's chest; a unit's middle is what the game's radius catches. The radius and the
			// damage both follow the distance from the hero along the beam, not the length it happened to reach a wall at.
			var middle = target.WorldPosition + Vector3.Up * 32f;
			var along = Math.Clamp( Vector3.Dot( middle - from, direction ) / reach, 0f, 1f );
			if ( DeadlockAbility.SegmentDistance( middle, from, end ) > MathX.Lerp( closeRadius, endRadius, along ) + Hero.Radius ) continue;

			var damage = tickDamage * MathX.Lerp( closePercent, 1f, along );
			if ( damage > 0f )
			{
				var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = damage };
				hit.Tags.Add( "ability" );
				DeadlockStatus.ScaleIncoming( target, hit );
				victim.OnDamage( hit );
				if ( !string.IsNullOrWhiteSpace( hitParticle ) )
					Play( hitParticle, target.WorldPosition, facing, false );
			}
			if ( touched.Add( target ) )
				PlaySound( Slot.Data?.GetStringProperty( "m_strLaserHitSound" ), target.WorldPosition );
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
		touched.Clear();
		PlaySound( Slot.Data?.GetStringProperty( "m_strLaserEndSound" ) );
	}
}
