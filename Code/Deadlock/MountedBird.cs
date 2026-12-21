using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;

namespace Deadlock;

[Hide]
public sealed class MountedBird : BaseNpc
{
	public override string Faction => "wildlife";

	protected override BaseSchedule SelectSchedule()
	{
		var wander = GetSchedule<WanderSchedule>();
		wander.Radius = 260;
		return wander;
	}
}
