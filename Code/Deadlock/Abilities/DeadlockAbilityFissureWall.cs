using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// McGinnis' Fissure Wall (citadel_ability_fissure_wall): a line of the game's own wall spikes (8 segments, the
/// game's impact radius apart) rising along the aim one TimeBetweenSegments (0.035) after another. Each burst
/// damages what it catches in WallImpactRange (5m) for the game's damage (60, spirit-scaled) and everything in
/// reach stays slowed (16 for 2.5s) while the wall stands its duration (6). The game's wall physically blocks
/// movement and flings what it erupts under; nothing here blocks, the damage and the slow are what the statuses
/// carry.
/// </summary>
public sealed class DeadlockAbilityFissureWall : DeadlockAbility
{
	private GameObject root;
	private Vector3 direction;
	private float spacing;
	private float left;
	private float segmentCarry;
	private float slowCarry;
	private readonly List<GameObject> segments = [];

	public DeadlockAbilityFissureWall( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "NumWallSegments" ) <= 0 || string.IsNullOrWhiteSpace( SpikeParticle ) ) return false;

		var across = (aim.EndPosition - Hero.WorldPosition).WithZ( 0f );
		if ( across.Length < 16f ) return false;
		direction = across.Normal;

		// The segments rise the game's impact radius apart, the line never longer than the cast's own reach.
		spacing = MathF.Min( ImpactRange, Slot.Range / SegmentCount );

		root = new GameObject( true, "Fissure Wall" );
		root.WorldPosition = Hero.WorldPosition;
		left = Slot.Duration;
		segmentCarry = 0f;
		slowCarry = 0f;
		PlaySound( CastSound, Hero.WorldPosition );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( root is null || !root.IsValid() )
		{
			Finish();
			return;
		}

		left -= dt;
		if ( left <= 0f )
		{
			Finish();
			return;
		}

		// The segments rise one after another, the game's own time apart.
		if ( segments.Count < SegmentCount )
		{
			segmentCarry -= dt;
			if ( segmentCarry <= 0f )
			{
				segmentCarry = MathF.Max( Property( "TimeBetweenSegments", 0.035f ), 0.005f );
				Rise( segments.Count );
			}
		}

		// The wall keeps everything in reach slowed while it stands, re-applied on the game's aura cadence.
		slowCarry -= dt;
		if ( slowCarry > 0f ) return;
		slowCarry = 0.5f;
		foreach ( var segment in segments )
			if ( segment.IsValid() )
				StatusArea( segment.WorldPosition, ImpactRange, Slow );
	}

	public override void End()
	{
		segments.Clear();
		if ( root.IsValid() )
		{
			PlaySound( RemoveSound, root.WorldPosition );
			root.Destroy();
		}
		root = null;
	}

	private void Rise( int index )
	{
		var at = Hero.WorldPosition + direction * (spacing * (index + 0.5f));
		var drop = Hero.Scene.Trace.Ray( at + Vector3.Up * 64f, at - Vector3.Up * 128f )
			.IgnoreGameObjectHierarchy( Hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();
		if ( drop.Hit && !drop.StartedSolid )
			at = drop.EndPosition;

		var segment = new GameObject( true, "Wall" );
		segment.SetParent( root, false );
		segment.WorldPosition = at;
		segments.Add( segment );
		Play( SpikeParticle, at, Rotation.LookAt( direction ), false, parent: segment );
		Play( DebrisParticle, at, Rotation.LookAt( direction ), false );

		// The game's fissure bursts as each segment comes up, its damage and slow on what it catches.
		DamageArea( at, ImpactRange, Scaled( "Damage", Slot.Damage ), status: Slow );
	}

	private int SegmentCount => Math.Max( 1, (int)Property( "NumWallSegments", 8f ) );

	private float ImpactRange => Property( "WallImpactRange", 5f * DeadlockHeroData.UnitsPerMeter );

	private DeadlockStatusSpec Slow => new()
	{
		Attacker = Hero.GameObject,
		Name = Slot.Key,
		Duration = Property( "SlowDuration", 2.5f ),
		SlowPercent = Property( "SlowPercent", 16f ),
	};

	private string SpikeParticle => Slot.Data?.GetSubCollection( "m_WallModifier" )?.GetStringProperty( "m_SpikeParticle" );

	private string DebrisParticle => Slot.Data?.GetSubCollection( "m_WallModifier" )?.GetStringProperty( "m_DebrisParticle" );

	private string CastSound => Slot.Data?.GetStringProperty( "m_strCastSound" );

	private string RemoveSound => Slot.Data?.GetStringProperty( "m_strWallRemoveSound" );
}
