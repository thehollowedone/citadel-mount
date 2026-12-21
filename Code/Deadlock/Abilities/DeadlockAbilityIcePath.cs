using System;

namespace Deadlock;

/// <summary>
/// Kelvin's Ice Path (ability_icepath): freezes the ground along the aim into a road of the game's own path tiles
/// (the body model of its modifier in the game's VData) that speeds the hero up for as long as they walk it, under
/// the modifier's own ambient loop, which ends with the road's own expiry sound. In the game too its modifier only
/// buffs the units standing on it (no SlowPercent or SlowDuration in its VData, none in its tooltip), so there is
/// nothing to apply to enemies on it.
/// </summary>
public sealed class DeadlockAbilityIcePath : DeadlockAbility
{
	// The road is tiles of the game's body model. Sixty-four of them at IcePathInterval (0.5 m) is 1260 units of
	// road against a 4950 unit aim, so the cap is a scene guard and a longer aim lays tiles only to it.
	private const int MaxShards = 64;

	private readonly List<GameObject> shards = [];
	private GameObject root;
	private float life;
	private bool onPath;

	public DeadlockAbilityIcePath( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		var body = BodyModel;
		if ( string.IsNullOrWhiteSpace( body ) ) return false;

		var start = Hero.WorldPosition;
		var across = (aim.EndPosition - start).WithZ( 0f );
		if ( across.Length < 16f ) return false;

		// The game lays its shards this far apart, close enough to make one continuous road.
		var spacing = MathF.Max( Property( "IcePathInterval" ) * DeadlockHeroData.UnitsPerMeter, 8f );
		var model = Model.Load( DeadlockMounts.Path( body ) );
		var yaw = DeadlockHero.YawOf( across.Normal );
		var groundParticle = GroundParticle;

		root = new GameObject( true, "Ice Path" );
		root.WorldPosition = start;

		for ( var distance = spacing * 0.5f; distance < across.Length && shards.Count < MaxShards; distance += spacing )
		{
			// Each shard drops onto the floor, so the road follows the ground down slopes.
			var at = start + across.Normal * distance;
			var drop = Hero.Scene.Trace.Ray( at + Vector3.Up * 48f, at - Vector3.Up * 96f )
				.IgnoreGameObjectHierarchy( Hero.GameObject )
				.WithoutTags( DeadlockHero.PassableTag, "trigger" )
				.Run();
			if ( !drop.Hit || drop.StartedSolid ) continue;

			var shard = new GameObject( true, "Ice" );
			shard.SetParent( root, false );
			shard.WorldPosition = drop.EndPosition + Vector3.Up;
			shard.WorldRotation = Rotation.FromYaw( yaw );
			shard.Components.Create<ModelRenderer>().Model = model;
			shards.Add( shard );

			// The game's ground thinker every few tiles is enough of the frost sparkle.
			if ( groundParticle is not null && shards.Count % 4 == 1 )
				Play( groundParticle, drop.EndPosition, Rotation.FromYaw( yaw ), false );
		}

		if ( shards.Count == 0 )
		{
			root.Destroy();
			root = null;
			return false;
		}

		life = Property( "IcePathAuraDuration", Slot.Duration );
		Loop( AmbientLoop, Hero.WorldPosition );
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

		life -= dt;
		if ( life <= 0f )
		{
			PlaySound( ExpiredSound);
			Finish();
			return;
		}

		// The hero on its own road runs faster, out to the game's shard radius.
		var reach = Property( "IcePathShardRadius", 1.2f * DeadlockHeroData.UnitsPerMeter ) + Hero.Radius;
		var feet = Hero.WorldPosition;
		onPath = false;
		foreach ( var shard in shards )
		{
			if ( !shard.IsValid() ) continue;
			if ( (shard.WorldPosition - feet).WithZ( 0f ).Length > reach || MathF.Abs( shard.WorldPosition.z - feet.z ) > 96f )
				continue;
			onPath = true;
			return;
		}
	}

	public override float MoveSpeedBonus => onPath ? Property( "MoveSpeedBonus", 2f * DeadlockHeroData.UnitsPerMeter ) : 0f;
	public override float SprintSpeedBonus => onPath ? Property( "SprintSpeedBonus", 2f * DeadlockHeroData.UnitsPerMeter ) : 0f;

	public override void End()
	{
		onPath = false;
		shards.Clear();
		if ( root.IsValid() )
			root.Destroy();
		root = null;
	}

	private string BodyModel => Slot.Data?.GetSubCollection( "m_IcePathModifier" )?.GetStringProperty( "m_BodyModel" );
	private string GroundParticle => Slot.Data?.GetSubCollection( "m_IcePathModifier" )?.GetStringProperty( "m_GroundParticle" );
	private string AmbientLoop => Slot.Data?.GetSubCollection( "m_IcePathModifier" )?.GetStringProperty( "m_sAmbientLoopingSound" );
	private string ExpiredSound => Slot.Data?.GetSubCollection( "m_IcePathModifier" )?.GetStringProperty( "m_sExpiredSound" );
}
