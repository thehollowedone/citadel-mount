using System;
using Deadlock;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	private void BuildFireworks( GameObject root, List<(MapEntity Entity, GameObject GameObject)> entities, Dictionary<string, GameObject> byName )
	{
		if ( mapName is not ("dl_hideout" or "dl_midtown") ) return;
		var show = root.Components.Create<DeadlockFireworks>();
		foreach ( var (e, go) in entities )
		{
			if ( e.Classname != "citadel_new_years_fireworks" ) continue;
			var data = Host.GetVData( e.GetString( "subclass_name" ) );
			if ( data is null ) continue;
			if ( e.GetString( "SoundName" ) is { Length: > 0 } sound )
				show.Bed = FindParticleSound( Host, sound );

			var delay = e.GetFloat( "ShowDelaySeconds", 0 );
			var duration = e.GetFloat( "ShowDurationSeconds", data.GetFloat( "m_unShowDurationSeconds", 0 ) );
			var min = e.GetFloat( "FireworkIntervalMin", data.GetFloat( "m_flFireworkIntervalMin", 2 ) );
			var max = e.GetFloat( "FireworkIntervalMax", data.GetFloat( "m_flFireworkIntervalMax", 6 ) );
			if ( !float.IsFinite( delay + duration + min + max ) || duration <= 0 || min <= 0 || max < min ) continue;
			var paths = Enumerable.Range( 1, 8 ).Select( i => e.GetString( $"FireworkParticle{i}" ) )
				.Where( p => !string.IsNullOrEmpty( p ) ).ToList();
			if ( paths.Count == 0 )
				paths.AddRange( data.GetObjects( "m_vecRandomParticles" ).Select( p => p.GetString( "m_Particle" ) ) );
			// Every particle the map names, whatever it is: the archive is the only filter.
			var effects = paths.Where( p => !string.IsNullOrWhiteSpace( p ) && Host.FileExists( p + "_c" ) ).ToArray();
			if ( paths.Count > 0 )
				show.Cues.Add( new() { Anchor = go, Delay = delay, Duration = duration, Min = min, Max = max, Effects = effects } );

			foreach ( var entry in data.GetObjects( "m_vecChoreography" ) )
			{
				var name = entry.GetString( "m_strAnimationTarget" ) ?? "";
				int prefix = name.IndexOf( "fireworks_chinatown_", StringComparison.Ordinal );
				if ( prefix < 0 || !byName.TryGetValue( "[PR#]" + name[prefix..], out var anchor ) ) continue;
				var time = entry.GetFloat( "m_flTime", -1 );
				if ( time is >= 0 and <= 180 )
					show.Cues.Add( new() { Anchor = anchor, Delay = time, Duration = .25f, Min = 1, Max = 1, Clip = entry.GetString( "m_strAnimationName" ) } );
			}
		}
		show.Boom = FindParticleSound( Host, "Seasonal.NyeCelebrate.Fireworks.BoomMed" );
		foreach ( var (e, go) in entities )
		{
			if ( e.Classname != "citadel_hideout_button" || e.GetString( "interact_loc_string" ) != "#Citadel_Hideout_XmasGlobeEarned_Temp" ) continue;
			if ( !go.GetComponent<Collider>().IsValid() && go.GetComponent<ModelRenderer>() is { Model: { } model } )
			{
				var shape = go.Components.Create<BoxCollider>();
				shape.Static = true;
				shape.Center = model.Bounds.Center;
				shape.Scale = model.Bounds.Size;
			}
			var button = go.Components.Create<DeadlockShowButton>();
			button.Show = show;
			button.Distance = e.GetFloat( "interact_distance", 148 );
		}
	}
}
