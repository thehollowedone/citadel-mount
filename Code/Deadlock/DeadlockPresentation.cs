using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// Which of the mount's own presentation layers draw. Add one to any object in the scene and clear what another
/// addon owns, and the mount stops drawing that layer instead of drawing it alongside. With none in the scene every
/// layer draws, which is the game's own behaviour.
/// </summary>
[Title( "Deadlock Presentation" ), Category( "Deadlock" ), Icon( "visibility" )]
public sealed class DeadlockPresentation : Component
{
	/// <summary>The blood the mount sheds: the game's Blood decal group and the spray its flesh surfaces name.</summary>
	[Property] public bool Blood { get; set; } = true;

	/// <summary>The particles a landed hit plays where it struck.</summary>
	[Property] public bool HitEffects { get; set; } = true;

	/// <summary>The parts a death leaves, which the Jar of the Dead collects.</summary>
	[Property] public bool Remains { get; set; } = true;

	/// <summary>The mount's screen chrome: ability row, vitals, status strip, kill feed, scoreboard, minimap.</summary>
	[Property] public bool Hud { get; set; } = true;

	// Every component that has one enabled, in the order they came: few in any scene, and a hit pays one walk.
	private static readonly List<DeadlockPresentation> owners = [];

	protected override void OnEnabled()
	{
		owners.Remove( this );
		owners.Add( this );
	}

	protected override void OnDisabled() => owners.Remove( this );

	/// <summary>Whether the mount still sheds blood in this scene.</summary>
	public static bool AllowsBlood( Scene scene ) => Allows( scene, Layer.Blood );

	/// <summary>Whether the mount still plays the particles a hit leaves.</summary>
	public static bool AllowsHitEffects( Scene scene ) => Allows( scene, Layer.HitEffects );

	/// <summary>Whether the mount still leaves the parts a death drops.</summary>
	public static bool AllowsRemains( Scene scene ) => Allows( scene, Layer.Remains );

	/// <summary>Whether the mount still draws its own chrome.</summary>
	public static bool AllowsHud( Scene scene ) => Allows( scene, Layer.Hud );

	internal enum Layer
	{
		Blood,
		HitEffects,
		Remains,
		Hud,
	}

	internal bool Allows( Layer layer ) => layer switch
	{
		Layer.Blood => Blood,
		Layer.HitEffects => HitEffects,
		Layer.Remains => Remains,
		Layer.Hud => Hud,
		_ => true,
	};

	/// <summary>Whether every component in this scene leaves the layer to the mount; a stale entry is dropped.</summary>
	private static bool Allows( Scene scene, Layer layer )
	{
		if ( scene is null ) return true;

		for ( var i = owners.Count - 1; i >= 0; i-- )
		{
			var owner = owners[i];
			if ( !owner.IsValid() )
			{
				owners.RemoveAt( i );
				continue;
			}

			if ( owner.Scene != scene ) continue;
			if ( !owner.Allows( layer ) ) return false;
		}

		return true;
	}
}
