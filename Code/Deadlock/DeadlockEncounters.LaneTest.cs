namespace Deadlock;

public sealed partial class DeadlockEncounters
{
	[Property] public bool SupportsLaneTest { get; set; }
	public bool LaneTestRunning => drill.IsValid();
	[Property] public string LaneStartTrigger { get; set; }
	[Property] public string LaneStopTrigger { get; set; }

	// Project the host's actual drill state so resets, timeouts and failed spawns
	// cannot leave two switches enabled or a stale stop command armed.
	public string EnabledLaneTrigger => Active && SupportsLaneTest && Training && Networking.IsHost && !Scene.IsEditor
		? (LaneTestRunning ? LaneStopTrigger : LaneStartTrigger) : null;

	public bool TryLaneTrigger( string target ) => !string.IsNullOrEmpty( target ) &&
		target == EnabledLaneTrigger && ToggleLaneTest();

	private GameObject drill;
	private float drillEnds;
	private readonly List<Spot> drillSpots = [];

	// The Hideout has paired relay commands but lacks their trigger volumes and Midtown's lane paths.
	// Use an offset from the two training anchors so the stationary targets can stay in place.
	public bool ToggleLaneTest()
	{
		if ( !Active || Scene.IsEditor || !Networking.IsHost || !Training || !SupportsLaneTest ) return false;
		if ( LaneTestRunning )
		{
			EndLaneTest();
			return true;
		}

		var markers = Spots.Where( s => s.Camp == "practice" && s.Anchor.IsValid() && s.Anchor.Active )
			.OrderBy( s => s.Slug == "bellkeeper_rival" ).Select( s => s.Anchor.WorldPosition ).ToArray();
		if ( markers.Length != 2 || active.Count > 22 ) return false;
		var axis = (markers[1] - markers[0]).WithZ( 0 );
		if ( axis.Length is < 160 or > 1200 ) return false;
		var side = Vector3.Cross( axis.Normal, Vector3.Up );
		foreach ( var distance in new[] { 96, -96, 160, -160 } )
		{
			if ( !TryPlace( markers[0] + side * distance, out var start ) ||
				!TryPlace( markers[1] + side * distance, out var end ) ) continue;
			var sweep = Scene.Trace.Box( new Vector3( 28, 28, 48 ), start + Vector3.Up * 42, end + Vector3.Up * 42 )
				.WithoutTags( "trigger" ).Run();
			if ( sweep.StartedSolid || sweep.Hit ) continue;

			drill = new GameObject( GameObject, true, "Practice lane" );
			var route = drill.Components.Create<DeadlockLaneRoutes>();
			route.Tracks.Add( new DeadlockLaneRoutes.Track
			{
				Lane = 1, NodeCount = 2,
				Points = [route.WorldTransform.PointToLocal( start ), route.WorldTransform.PointToLocal( end )]
			} );
			if ( !AddDrillActor( "trooper_ally", start, axis.Normal ) || !AddDrillActor( "trooper", end, -axis.Normal ) )
			{
				EndLaneTest();
				return false;
			}
			drillEnds = Time.Now + 60;
			return true;
		}
		return false;
	}

	private bool TryPlace( Vector3 at, out Vector3 position )
	{
		var ground = Scene.Trace.Ray( at + Vector3.Up * 48, at + Vector3.Down * 144 ).WithoutTags( "trigger" ).Run();
		position = ground.EndPosition + Vector3.Up * 2;
		if ( ground.StartedSolid || !ground.Hit || ground.Normal.z < .8f ) return false;
		var center = position + Vector3.Up * 36;
		var check = Scene.Trace.Box( new Vector3( 36, 36, 72 ), center, center + Vector3.Up ).WithoutTags( "trigger" ).Run();
		return !check.StartedSolid && !check.Hit;
	}

	private bool AddDrillActor( string slug, Vector3 at, Vector3 facing )
	{
		var anchor = new GameObject( drill, true, slug ) { WorldPosition = at, WorldRotation = Rotation.LookAt( facing ) };
		var spot = new Spot { Anchor = anchor, Camp = "lane_drill", Slug = slug };
		drillSpots.Add( spot );
		return Spawn( spot );
	}

	private void EndLaneTest()
	{
		foreach ( var spot in drillSpots )
			if ( active.Remove( spot, out var actor ) && Networking.IsHost && actor.IsValid() ) actor.Destroy();
		drillSpots.Clear();
		if ( drill.IsValid() ) drill.Destroy();
		drill = null;
	}
}
