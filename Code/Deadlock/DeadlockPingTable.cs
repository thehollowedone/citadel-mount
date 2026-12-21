using System;
using System.Collections.Generic;
using System.Text;

namespace Deadlock;

/// <summary>
/// The game's ping wheel as <c>scripts/ping_wheel_messages.vdata_c</c> declares it: every message's
/// option id, its label token, its icon, which of the ping markers it asks for and which of the four ping
/// sounds it plays. <see cref="Ring"/> is the wheel the player sees: the entries the file marks as
/// comms-wheel bindable, in the file's own option order, up to the eight slots the settings screen offers
/// (<c>citadel_settings_ping_wheel_slot1</c> through <c>slot8</c> in <c>citadel_main_english.txt</c>).
/// </summary>
/// <remarks>
/// A message with a <c>m_vecSubnavMessageNames</c> list is a second ring (Defend Lane, Push Lane, the
/// guardians and walkers); the mount's wheel is the one ring, so those parents stay off it and the names
/// they list are read by nothing yet.
/// <para>
/// The strings table is not in the VPK: <c>citadel_main_english.txt</c> is a loose file beside it, so the
/// label reads as the token's own tail, the way <c>DeadlockObjectivePanel</c> already names a unit
/// ("walker_unit" over an unreachable table).
/// </para>
/// </remarks>
internal static class DeadlockPingTable
{
	/// <summary>The eight slots the game's settings screen offers, <c>citadel_settings_ping_wheel_slot1..8</c>.</summary>
	internal const int Slots = 8;

	internal sealed record Message( int OptionId, string Name, string Concept, string Label, string Icon,
		string Marker, string Sound, bool Wheel );

	// ping_wheel_messages.vdata_c, 166 entries; the ring is the first eight top-level ones.
	private static readonly List<Message> all = [];
	private static readonly Message[] ring = new Message[Slots];
	private static bool loaded;

	/// <summary>The wheel's slots, north first, clockwise. Empty when the mount holds no ping VData.</summary>
	internal static IReadOnlyList<Message> Ring()
	{
		Ensure();
		return ring;
	}

	/// <summary>A message by its entry name, for the name a ping carries across the wire.</summary>
	internal static Message Find( string name )
	{
		Ensure();
		foreach ( var message in all )
			if ( string.Equals( message.Name, name, StringComparison.OrdinalIgnoreCase ) )
				return message;
		return null;
	}

	private static void Ensure()
	{
		if ( loaded )
			return;
		loaded = true;

		var data = DeadlockVData.Find( "scripts/ping_wheel_messages.vdata" )?.Data;
		if ( data is null )
		{
			Log.Warning( "Ping wheel: the mount serves no scripts/ping_wheel_messages.vdata, so mouse3 has no wheel." );
			return;
		}

		foreach ( var key in data.Keys )
		{
			if ( data[key] is not { IsCollection: true } entry )
				continue;
			// A parent ring lists its own children by name; the mount's wheel is one ring deep.
			if ( entry.ContainsKey( "m_vecSubnavMessageNames" ) )
				continue;

			all.Add( new Message(
				entry.GetInt32Property( "m_unPingWheelOptionID" ),
				key,
				entry.GetStringProperty( "m_ePingConcept", "" ),
				Label( entry.GetStringProperty( "m_strCommsWheelLabelToken" ) ),
				Icon( entry.GetStringProperty( "m_strIcon" ) ),
				entry.GetStringProperty( "m_ePingMarkerInfo", "k_EPingMarkerInfo_ShowMarkerAndSound" ),
				SoundEvent( entry.GetStringProperty( "m_ePingWheelSoundType", "CITADEL_PING_WHEEL_SOUND_NONE" ) ),
				entry.GetBooleanProperty( "m_bCommsWheelBindable" ) ) );
		}

		// The ring is the wheel-bindable entries in the file's own option order, which is the order the
		// settings screen lists them in.
		all.Sort( static ( a, b ) => a.OptionId.CompareTo( b.OptionId ) );
		var slot = 0;
		foreach ( var message in all )
		{
			if ( slot >= ring.Length )
				break;
			if ( message.Wheel )
				ring[slot++] = message;
		}

		if ( slot == 0 )
			Log.Warning( "Ping wheel: ping_wheel_messages.vdata names no comms-wheel message, so mouse3 has no wheel." );
	}

	/// <summary>Whether the message puts a marker in the world: the two marker values and <c>OnlyShowMarker</c>.</summary>
	internal static bool ShowsMarker( Message message ) => message?.Marker is
		"k_EPingMarkerInfo_ShowMarkerAndSound" or "k_EPingMarkerInfo_ShowMarkerOnSender" or "k_EPingMarkerInfo_OnlyShowMarker";

	/// <summary>Whether the marker sits on the player who called it out rather than at the aimed point.</summary>
	internal static bool OnSender( Message message ) => message?.Marker == "k_EPingMarkerInfo_ShowMarkerOnSender";

	/// <summary>Whether the message plays one of the ping sounds; a chat line names no sound and plays none.</summary>
	internal static bool PlaysSound( Message message ) => message?.Sound is not null && message.Marker is not
		("k_EPingMarkerInfo_HideMarkerAndSound" or "k_EPingMarkerInfo_OnlyShowMarker" or "k_EPingMarkerInfo_OnlyMiniMap");

	/// <summary>
	/// The four ping sounds, named by the enum whose five values the client registers in this order:
	/// NONE, MAP_PING, ATTACK, DEFEND, WARNING. The events are <c>soundevents/ui.vsndevts_c</c>'s own ping
	/// cue names.
	/// </summary>
	private static string SoundEvent( string type ) => type switch
	{
		"CITADEL_PING_WHEEL_SOUND_MAP_PING" => "UI.MapPing",
		"CITADEL_PING_WHEEL_SOUND_ATTACK" => "UI.MapPing_Attack",
		"CITADEL_PING_WHEEL_SOUND_DEFEND" => "UI.MapPing_Defend",
		"CITADEL_PING_WHEEL_SOUND_WARNING" => "UI.MapPing_Warning",
		_ => null
	};

	/// <summary>
	/// The wash a ping draws in. `map_ping_panel.vcss` defines one per ping animation — Going #749bff, Watch
	/// #ffb803, Attack #ff5353, Defend #9ef29d — and `ping_targets.vdata_c` gives each of those its concept
	/// (Attack Here, Help, Defend Here, Heading Here). The sound family a message names is the same family:
	/// Attack Here carries ATTACK, Defend Here DEFEND, Help WARNING and Going In MAP_PING, so the sound
	/// type is what picks the wash. A message with no sound is a chat line and draws in the HUD's offWhite.
	/// </summary>
	internal static Color Wash( Message message ) => message?.Sound switch
	{
		"UI.MapPing" => GoingWash,
		"UI.MapPing_Attack" => AttackWash,
		"UI.MapPing_Defend" => DefendWash,
		"UI.MapPing_Warning" => WatchWash,
		_ => DeadlockHudStyle.OffWhite
	};

	internal static readonly Color AttackWash = new( 1f, 83f / 255f, 83f / 255f ); // PingWashAttackColor #ff5353
	internal static readonly Color GoingWash = new( 116f / 255f, 155f / 255f, 1f ); // PingWashGoingColor #749bff
	internal static readonly Color DefendWash = new( 158f / 255f, 242f / 255f, 157f / 255f ); // PingWashDefendColor #9ef29d
	internal static readonly Color WatchWash = new( 1f, 184f / 255f, 3f / 255f ); // PingWashWatchColor #ffb803

	// file://{images}/hud/ping/ping_icon_going_in.svg -> panorama/images/hud/ping/ping_icon_going_in.svg.
	// The mount serves a .vsvg under its own extension and a .png as its compiled .vtex.
	private static string Icon( string token )
	{
		const string prefix = "file://{images}/";
		if ( string.IsNullOrEmpty( token ) || !token.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) )
			return null;

		var path = token[prefix.Length..];
		if ( path.EndsWith( ".png", StringComparison.OrdinalIgnoreCase ) )
			path = $"{path[..^4]}_png.vtex";
		return $"panorama/images/{path}";
	}

	// "#citadel_chatwheel_label_GoingIn" -> "GOING IN". The HUD labels uppercase; the tail is the game's
	// own key, which is all the mount has.
	private static string Label( string token )
	{
		if ( string.IsNullOrEmpty( token ) )
			return "";

		var tail = token.TrimStart( '#' );
		foreach ( var prefix in new[] { "citadel_chatwheel_label_", "citadel_chatwheel_message_", "citadel_chatwheel_", "ping_" } )
		{
			if ( !tail.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) )
				continue;
			tail = tail[prefix.Length..];
			break;
		}

		var words = new StringBuilder( tail.Length + 4 );
		for ( var i = 0; i < tail.Length; i++ )
		{
			char c = tail[i];
			if ( c == '_' )
			{
				if ( words.Length > 0 && words[^1] != ' ' ) words.Append( ' ' );
				continue;
			}
			// A hump inside a word ("GoingIn") is where the label's next word starts.
			if ( i > 0 && char.IsUpper( c ) && char.IsLower( tail[i - 1] ) && words.Length > 0 && words[^1] != ' ' )
				words.Append( ' ' );
			words.Append( char.ToUpperInvariant( c ) );
		}

		return words.ToString().Trim();
	}
}
