using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// Kelvin's Ice Beam (ability_icebeam): a channeled line of frost the game's own length (PathLength 25) and width
/// (PathWidth 1.1) that the wall ends, ticking the game's DPS (45, spirit-scaled) every TickRate (0.1) onto every
/// unit along the line, and slowing each victim the longer the beam holds it: the game's slow builds from
/// MinEffectivenessPercent (25) of MaxSlowPercent (16) up to the full slow over IceBeamBuildupProcDuration (2) of
/// continuous contact, and its application lasts SlowDuration (0.6), stretching to MaxSlowTime (2.5) at full
/// buildup, wearing the buildup modifier's own particle. The hero pays ChannelSlowPercent (8) off its run while
/// the beam holds. The game lets the cast button end the channel early; nothing here reads the hero's buttons, so
/// it runs its length unless a stun or a knockout breaks it.
/// </summary>
public sealed class DeadlockAbilityIceBeam : DeadlockAbilityChannel
{
	private DeadlockParticleEffect beam;
	private GameObject beamEnd;
	private Vector3 direction;
	private float tickCarry;
	// How long the beam has held each victim, building its slow. A victim out of the line this tick loses its
	// buildup; the slow it already carries fades on its own.
	private readonly Dictionary<GameObject, float> buildup = [];
	private readonly List<GameObject> struck = [];

	public DeadlockAbilityIceBeam( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override bool Begin( SceneTraceResult aim )
	{
		if ( Property( "DPS" ) <= 0f || Property( "PathLength" ) <= 0f ) return false;
		var particle = Slot.Data?.GetStringProperty( "m_BeamParticle" );
		if ( string.IsNullOrWhiteSpace( particle ) ) return false;

		direction = Rotation.From( Hero.EyeAngles ).Forward;
		tickCarry = 0f;
		beam = Play( particle, Hero.WorldPosition, Rotation.LookAt( direction ), true );
		if ( !beam.IsValid() ) return false;
		beamEnd = beam.ControlPoints.Count > 1 ? beam.ControlPoints[1] : null;

		PlaySound( Slot.Data?.GetStringProperty( "m_BeamStartSound" ) );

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

		// The beam follows the look: the game's own beam swings with the aim.
		direction = Rotation.From( Hero.EyeAngles ).Forward;
		var from = Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.8f);
		var reach = from + direction * Property( "PathLength" );
		var wall = Hero.Scene.Trace.Ray( from, reach )
			.IgnoreGameObjectHierarchy( Hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();
		var end = wall.Hit ? wall.EndPosition : reach;
		if ( beamEnd.IsValid() )
			beamEnd.WorldPosition = end;

		tickCarry -= dt;
		if ( tickCarry > 0f ) return;
		tickCarry = MathF.Max( Property( "TickRate", 0.1f ), 0.05f );
		Sweep( from, end );
	}

	/// <summary>One tick of the beam: the game's DPS and building slow on everything along the line it covers.</summary>
	private void Sweep( Vector3 from, Vector3 end )
	{
		var damage = Scaled( "DPS", Property( "DPS" ) ) * tickCarry;
		var width = Property( "PathWidth", 1.1f * DeadlockHeroData.UnitsPerMeter ) * 0.5f + Hero.Radius;
		var hitParticle = Slot.Data?.GetStringProperty( "m_HitParticle" );
		var facing = Rotation.LookAt( direction );

		struck.Clear();
		foreach ( var target in Hero.Scene.FindInPhysics( new BBox( Vector3.Min( from, end ) - Vector3.One * 64f, Vector3.Max( from, end ) + Vector3.One * 64f ) ) )
		{
			if ( !target.IsValid() || target == Hero.GameObject || Hero.GameObject.IsDescendant( target ) ) continue;
			if ( target.GetComponentInParent<Component.IDamageable>() is not { } victim ) continue;
			if ( !IsEnemy( target ) ) continue;
			// The beam rides at the hero's chest; a unit's middle is what the game's width catches.
			if ( SegmentDistance( target.WorldPosition + Vector3.Up * 32f, from, end ) > width ) continue;

			struck.Add( target );
			buildup[target] = buildup.GetValueOrDefault( target ) + tickCarry;

			if ( damage > 0f )
			{
				var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = damage };
				hit.Tags.Add( "ability" );
				DeadlockStatus.ScaleIncoming( target, hit );
				victim.OnDamage( hit );
				if ( !string.IsNullOrWhiteSpace( hitParticle ) )
					Play( hitParticle, target.WorldPosition, facing, false );
			}
			DeadlockStatus.Apply( target, SlowSpec( target ) );
		}

		foreach ( var held in buildup.Keys.ToArray() )
			if ( !struck.Contains( held ) || !held.IsValid() )
				buildup.Remove( held );
	}

	/// <summary>The game's buildup slow: percent and application length both climb with the contact so far.</summary>
	private DeadlockStatusSpec SlowSpec( GameObject victim )
	{
		var max = Property( "MaxSlowPercent" );
		var ramp = Math.Clamp( buildup.GetValueOrDefault( victim ) /
			MathF.Max( Property( "IceBeamBuildupProcDuration", 2f ), 0.01f ), 0f, 1f );
		return new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Key,
			Duration = MathX.Lerp( Property( "SlowDuration", 0.6f ), Property( "MaxSlowTime", 2.5f ), ramp ),
			SlowPercent = MathX.Lerp( max * Property( "MinEffectivenessPercent", 0f ) * 0.01f, max, ramp ),
			Particle = Slot.Data?.GetSubCollection( "m_BuildupModifier" )?.GetStringProperty( "m_strParticleEffect" ),
		};
	}

	public override void End()
	{
		// The beam's own stop cue belongs to a beam that was up, not to the cleanup of one that never started.
		if ( beam.IsValid() )
			PlaySound( Slot.Data?.GetStringProperty( "m_BeamStopSound" ) );
		DeadlockHero.StopEffect( ref beam );
		beamEnd = null;
		buildup.Clear();
	}
}
