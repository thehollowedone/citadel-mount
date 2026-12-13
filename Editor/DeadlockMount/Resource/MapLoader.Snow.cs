using Deadlock;
using System;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	private void BuildSnow( GameObject root, List<(MapEntity Entity, GameObject GameObject)> entities )
	{
		// Hideout has its own modifier brush. Only the winter Midtown sky gets
		// outdoor accumulation, independent of the optional fireworks show.
		if ( mapName != "dl_midtown" || !entities.Any( e => e.Entity.Classname == "env_sky" &&
			string.Equals( e.Entity.GetString( "skyname" ), "materials/skybox/dl_midtown_winter_01.vmat", StringComparison.OrdinalIgnoreCase ) ) ) return;
		var field = root.Components.Create<DeadlockSnowSurface>();
		field.Outdoor = true;
		if ( Host.GetVData( "modifier_hideout_snow_run" ) is { } snow )
		{
			field.Effect = snow.GetString( "m_strParticleEffect", "" );
			field.Step = FindParticleSound( Host, snow.GetString( "m_FootstepAdditional", "" ) );
		}
	}
}
