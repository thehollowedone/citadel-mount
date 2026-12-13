using Deadlock;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	// Bind only the bell prefab's immediate, repeatable inputs. No Pulse graph is executed.
	private void BuildTowerBell( List<(MapEntity Entity, GameObject GameObject)> entities )
	{
		if ( mapName != "dl_midtown" ) return;
		foreach ( var (graph, _) in entities )
		{
			if ( graph.Classname != "point_pulse" ||
				graph.GetString( "graph_def" ) != "pulse/maps/prefabs/gameplay/bell_tower.vpulse" ||
				graph.GetString( "_entname_fixup_prefix" ) is not { Length: > 0 } prefix ||
				graph.TargetName != prefix + "chinatown_bell_pulse" ) continue;

			var bell = entities.FirstOrDefault( x => x.Entity.Classname == "prop_dynamic" &&
				x.Entity.TargetName == prefix + "chinatown_bell_prop" &&
				x.Entity.GetString( "model" ) == "models/architecture/arch_chinatown_01/chinatown_bell_large_01.vmdl" ).GameObject;
			if ( !bell.IsValid() || FindParticleSound( Host, "ChinatownBell.Ring" ) is not { } sound ) continue;

			bool Connects( MapEntity source, string output ) => source.Connections.Any( wire =>
				wire.Target == graph.TargetName && wire.Output == output && wire.Input == "InputRingBell" &&
				string.IsNullOrEmpty( wire.Parameter ) && wire.Delay == 0 && wire.TimesToFire == -1 );
			var props = entities.Where( x => x.Entity.Classname == "citadel_breakable_prop" && Connects( x.Entity, "OnKilled" ) )
				.Select( x => x.GameObject.GetComponent<Prop>( true ) ).Where( p => p.IsValid() ).ToArray();
			var vaults = entities.Where( x => x.Entity.Classname == "info_neutral_trooper_spawn" && Connects( x.Entity, "OnNeutralTakeDamage" ) )
				.Select( x => x.GameObject.GetComponent<DeadlockPracticeTarget>( true ) ).Where( p => p.IsValid() && p.Vault ).ToArray();
			if ( props.Length + vaults.Length == 0 ) continue;
			sound.Anchor = bell;
			sound.OcclusionEnabled = false;
			var receiver = bell.Components.Create<DeadlockTowerBell>();
			receiver.Sound = sound;
			receiver.Breakables = props;
			receiver.Vaults = vaults;
			receiver.Renderer = bell.GetComponent<SkinnedModelRenderer>( true );
		}
	}
}
