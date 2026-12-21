namespace Deadlock;

public sealed partial class DeadlockEncounters
{
	// Stock Sandbox eyes are 64 units above the feet. The median mounted hero head is 86.7.
	private const float PlayerScale = 1.35f;
	private static readonly Vector3 FittedScale = Vector3.One * PlayerScale;
	private readonly HashSet<PlayerController> fitted = [];
	private float nextFit;

	[Property] public bool FitSandboxPlayers { get; set; } = true;

	private void FitPlayers()
	{
		if ( Time.Now < nextFit ) return;
		nextFit = Time.Now + 0.2f;
		if ( !FitSandboxPlayers )
		{
			RestorePlayers();
			return;
		}

		fitted.RemoveWhere( pc => !pc.IsValid() );
		var player = Game.TypeLibrary.GetType<Component>( "Player" );
		if ( player is null ) return;
		foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
		{
			// Change only the owner's stock pawn. Never fight scale tools or other games' controllers.
			if ( !pc.Active || pc.IsProxy || fitted.Contains( pc ) || !pc.GameObject.Tags.Has( "player" )
				|| pc.WorldScale != Vector3.One || pc.BodyHeight != 72 || pc.EyeDistanceFromTop != 8
				|| pc.IsDucking || pc.IsClimbing || !pc.UseInputControls || !pc.Body.IsValid() || !pc.Body.MotionEnabled
				|| pc.Body.Tags.Has( "noclip" )
				|| !pc.Components.Get( player.TargetType, FindMode.Enabled | FindMode.Disabled | FindMode.InSelf ).IsValid() )
				continue;
			var width = pc.BodyRadius * PlayerScale;
			var size = new Vector3( width, width, pc.BodyHeight * PlayerScale - 2 );
			var center = pc.WorldPosition + Vector3.Up * (size.z * 0.5f + 1);
			var clearance = Scene.Trace.Box( size, center, center + Vector3.Up )
				.IgnoreGameObjectHierarchy( pc.GameObject ).WithoutTags( "trigger" ).Run();
			if ( clearance.Hit || clearance.StartedSolid ) continue;
			pc.WorldScale = FittedScale;
			fitted.Add( pc );
		}
	}

	private void RestorePlayers()
	{
		foreach ( var pc in fitted )
			if ( pc.IsValid() && !pc.IsProxy && pc.WorldScale == FittedScale )
				pc.WorldScale = Vector3.One;
		fitted.Clear();
	}
}
