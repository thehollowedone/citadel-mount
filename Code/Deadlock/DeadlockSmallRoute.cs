namespace Deadlock;

/// <summary>Local presentation of small_route.vpulse. Custom controllers opt in with the deadlock_tiny tag.</summary>
[Hide]
public sealed partial class DeadlockSmallRoute : Component
{
	public sealed class Entrance
	{
		[Property] public GameObject Trigger { get; set; }
		[Property] public GameObject Brush { get; set; }
		[Property] public List<GameObject> Faces { get; set; } = [];
		[Property] public float Radius { get; set; }
		[Property] public bool AllowAnyone { get; set; }
		[Property] public bool AllowTiny { get; set; }

		// The Pulse inputs name the fake wall state. InputOpen enables the grates, InputClose hides them.
		internal void SetOpen( bool open )
		{
			foreach ( var face in Faces )
				if ( face.IsValid() && face.Enabled != open ) face.Enabled = open;
		}
	}

	[Property] public List<Entrance> Entrances { get; set; } = [];
	private readonly List<GameObject> players = [];

	protected override void OnUpdate()
	{
		players.Clear();
		foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
			if ( pc.Active && !pc.IsProxy ) players.Add( pc.GameObject );
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
			if ( hero.Active && !hero.IsProxy ) players.Add( hero.GameObject );
		foreach ( var entrance in Entrances )
		{
			bool open = false;
			if ( entrance.Trigger.IsValid() && entrance.Trigger.Active )
			{
				foreach ( var player in players )
				{
					if ( !entrance.AllowAnyone && !(entrance.AllowTiny && player.Tags.Has( "deadlock_tiny" )) ) continue;
					if ( player.WorldPosition.DistanceSquared( entrance.Trigger.WorldPosition ) > entrance.Radius * entrance.Radius ) continue;
					open = true;
					break;
				}
			}
			entrance.SetOpen( open );
		}
	}

	protected override void OnDisabled()
	{
		players.Clear();
		foreach ( var entrance in Entrances ) entrance.SetOpen( false );
	}
}
