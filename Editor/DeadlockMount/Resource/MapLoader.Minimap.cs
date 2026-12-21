using Deadlock;
using System;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	// The minimap's own base image, as the map's overview material declares it: materials/minimap/
	// dl_midtown.vmat_c's g_tColor is panorama/images/minimap/base/minimap_midtown_mid_psd_dd4bcbf9.vtex
	// at 1024x1024. The runtime can't read a vmat, so the loader stamps the path on the boundary entity
	// the HUD reads its world rect from.
	private const string MinimapMaterial = "materials/minimap/";

	/// <summary>
	/// The minimap's world rect, from the map's citadel_minimap_boundary pair (Midtown's sit at
	/// (-10752,-10752) and (10752,10752)), plus the image those borders frame. A map that ships no
	/// pair draws no minimap and is logged as such.
	/// </summary>
	private void BindMinimap( List<(MapEntity Entity, GameObject GameObject)> entities )
	{
		var bounds = entities.Where( x => x.Entity.Classname.Equals( "citadel_minimap_boundary", StringComparison.OrdinalIgnoreCase ) )
			.Select( x => x.GameObject ).ToArray();
		if ( bounds.Length == 0 ) return;
		if ( bounds.Length != 2 )
			Log.Warning( $"{mapName}: {bounds.Length} citadel_minimap_boundary entities; a minimap needs exactly two corners." );

		var texture = MinimapTexture();
		if ( texture is null )
			Log.Warning( $"{mapName}: draws a minimap but ships no {MinimapMaterial}{mapName}.vmat with a g_tColor texture." );
		else
			foreach ( var corner in bounds )
				if ( corner.GetComponent<DeadlockEntity>() is { } entity )
					entity.KeyValues["minimap_texture"] = texture;

		int markers = entities.Count( x => x.Entity.Classname.Equals( "info_mini_map_marker", StringComparison.OrdinalIgnoreCase ) );
		if ( markers > 0 && texture is null )
			Log.Info( $"{mapName}: {markers} info_mini_map_marker entities." );
	}

	private string MinimapTexture()
	{
		var path = MinimapMaterial + mapName + ".vmat_c";
		if ( !Host.FileExists( path ) ) return null;
		try
		{
			var material = new CompiledMaterial( Host.ReadFile( path ) );
			return material.GetTexture( "g_tColor" ) is { Length: > 0 } texture ? texture : null;
		}
		catch ( System.IO.InvalidDataException e )
		{
			Log.Warning( $"{mapName}: {path} won't parse ({e.Message})." );
			return null;
		}
	}
}
