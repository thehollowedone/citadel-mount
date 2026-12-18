namespace Deadlock;

/// <summary>
/// The mount's identity in s&box's mounted games list. s&box keeps only the first mount that claims an ident and
/// drops any later one, and s&box's own Source 2 mount ships a Deadlock entry under <c>deadlock</c>, so this mount
/// registers as <c>citadel</c> instead and the two can stay enabled side by side: theirs gives s&box Deadlock's
/// content, this one turns it into the game.
/// </summary>
public static class DeadlockMounts
{
	public const string Ident = "citadel";

	/// <summary>The prefix of every resource path the mount serves, e.g. <c>mount://citadel/maps/dl_midtown.scene</c>.</summary>
	public const string PathPrefix = $"mount://{Ident}/";

	/// <summary>A mounted resource by its path inside the mount, e.g. <c>models/heroes/abrams.vmdl</c>.</summary>
	public static string Path( string resourcePath ) => string.Concat( PathPrefix, resourcePath );

	/// <summary>A mounted map's scene, e.g. <c>mount://citadel/maps/dl_midtown.scene</c> for <c>dl_midtown</c>.</summary>
	public static string MapScene( string mapName ) => Path( $"maps/{mapName}.scene" );
}
