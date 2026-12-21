using Deadlock;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	private void BuildRegeneration( List<(MapEntity Entity, GameObject GameObject)> entities )
	{
		if ( mapName is not ("dl_hideout" or "dl_midtown") ) return;
		foreach ( var (entity, brush) in entities )
		{
			if ( entity.Classname != "func_regenerate" || (entity.GetInt( "spawnflags" ) & 1) == 0 ||
				!string.IsNullOrEmpty( entity.GetString( "filtername" ) ) ||
				entity.GetInt( "teamnumber" ) is not (2 or 3) ||
				brush.GetComponent<ModelCollider>( true ) is not { IsTrigger: true } volume ) continue;

			// Both bases are friendly to the unteamed Sandbox player, as for the practice defences.
			brush.Components.Create<DeadlockRegenerationZone>().Volume = volume;
		}
	}
}
