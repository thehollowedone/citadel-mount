using Sandbox.Npcs;

namespace Deadlock;

/// <summary>
/// Picks a lane trooper's brain at network spawn. Map deployments hand out a lane or a post and keep
/// the lane controller; spawns a player made from the spawn menu or a saved scene get the sandbox brain.
/// </summary>
[Hide]
public sealed class MountedNpcMode : Component
{
	[Property] public BaseCombatNpc SandboxBrain { get; set; }

	protected override void OnStart()
	{
		if ( Scene.IsEditor || !Networking.IsHost || !SandboxBrain.IsValid() || SandboxBrain.Enabled ) return;
		if ( GetComponent<MountedLaneTrooper>( true ) is not { } unit ) return;
		// The Hideout's practice drill also spawns unassigned troopers, so unassigned
		// alone is not the menu: only the spawner tags player-made spawns removable.
		if ( unit.LaneTeam != 0 || unit.EscortSource.IsValid() || !GameObject.Tags.Has( "removable" ) ) return;
		GetComponent<MountedTrooperMedic>( true )?.Destroy();
		unit.Destroy();
		SandboxBrain.Enabled = true;
	}
}
