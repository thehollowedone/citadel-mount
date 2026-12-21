using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Deadlock;

/// <summary>
/// Pings as every peer sees them: the host appends one per call-out and this system hands each machine the
/// rows its own team is meant to see. A row carries the wheel message's own entry name, the world point the
/// call-out marks, the team that made it and the hero that did, so a marker on the sender can find its hero
/// on any peer. The rows age out after the ping's own duration, `map_ping_panel.vcss`'
/// <c>@define pingAnimationDuration: 4.5</c>.
/// </summary>
/// <remarks>
/// The host stamps each row with the serial it was published under, and each machine stamps a row it has not
/// seen before with its own <c>Time.Now</c>: the host's clock is not the other machines' clock, so the fade
/// has to run on the clock that draws it. Recipients follow the message's own <c>m_eRecipientsType</c>: the
/// game's default is <c>k_ECitadelRecipients_GlobalFriendlyTeam</c>, so a row raised by a team is filtered to
/// that team here and a row raised with no team (free play) reaches everyone.
/// </remarks>
internal sealed class DeadlockPingRelay : GameObjectSystem<DeadlockPingRelay>
{
	/// <summary>A ping as this machine draws it: the round's message and point, stamped when it arrived.</summary>
	public sealed record Ping( int Seq, string Message, Vector3 Point, int Team, Guid Sender, float At );

	/// <summary>How long a ping's marker stays, in seconds: the stylesheet's own <c>pingAnimationDuration</c>.</summary>
	internal const float Lifetime = 4.5f;

	[Sync( SyncFlags.FromHost )] public NetList<string> Rows { get; private set; } = new();
	[Sync( SyncFlags.FromHost )] public int Serial { get; private set; }

	private readonly List<Ping> live = [];
	private readonly List<Ping> authored = [];
	private readonly Dictionary<int, float> stamped = [];
	private int published = -1;

	public DeadlockPingRelay( Scene scene ) : base( scene )
	{
		// Before the HUD draws, so the ping a host just raised is on screen the same frame.
		Listen( Stage.FinishUpdate, -1, Collect, "DeadlockPingRelay" );
	}

	/// <summary>The pings this machine shows, oldest first.</summary>
	internal IReadOnlyList<Ping> Live => live;

	/// <summary>
	/// Adds a ping for everyone the message names. Host only: the caller has already resolved the message
	/// and traced the point, and every peer reads the row back through <see cref="Rows"/>.
	/// </summary>
	internal void Publish( string messageName, Vector3 point, int team, Guid sender )
	{
		if ( !Networking.IsHost || Scene.IsEditor || string.IsNullOrWhiteSpace( messageName ) || !Finite( point ) )
			return;

		var now = Time.Now;
		authored.RemoveAll( x => now - x.At > Lifetime );
		var ping = new Ping( ++Serial, messageName, point, team, sender, now );
		authored.Add( ping );
		Rewrite( now );

		if ( Visible( ping, ViewerTeam( Scene ) ) )
			Announce( ping );
	}

	/// <summary>The message's own ping sound, played where the call-out marks: <c>UI.MapPing</c> and its three siblings.</summary>
	private static void Announce( Ping ping )
	{
		var message = DeadlockPingTable.Find( ping.Message );
		if ( message is null || !DeadlockPingTable.PlaysSound( message ) )
			return;
		DeadlockMapAudio.PlayEvent( message.Sound, ping.Point );
	}

	private void Rewrite( float now )
	{
		Rows.Clear();
		foreach ( var ping in authored )
			Rows.Add( Encode( ping ) );

		live.Clear();
		live.AddRange( authored );
		published = Serial;
	}

	private void Collect()
	{
		if ( Scene.IsEditor )
			return;

		float now = Time.Now;
		if ( Networking.IsHost )
		{
			// The host trims on its own clock, and rewrites the rows so a client that joined late sees the
			// same set everyone else does.
			if ( authored.RemoveAll( x => now - x.At > Lifetime ) > 0 || published != Serial )
				Rewrite( now );
			return;
		}

		int viewer = ViewerTeam( Scene );
		live.Clear();
		foreach ( var row in Rows )
		{
			if ( Decode( row ) is not { } ping || !Visible( ping, viewer ) ) continue;
			if ( !stamped.TryGetValue( ping.Seq, out float at ) )
			{
				stamped[ping.Seq] = at = now;
				Announce( ping );
			}
			if ( now - at > Lifetime ) continue;
			live.Add( ping with { At = at } );
		}

		// Drop the stamps of rows the host has let go of, so the table cannot grow without bound.
		if ( stamped.Count > Rows.Count + 16 )
			foreach ( var seq in new List<int>( stamped.Keys ) )
				if ( live.TrueForAll( x => x.Seq != seq ) ) stamped.Remove( seq );

		live.Sort( static ( a, b ) => a.Seq.CompareTo( b.Seq ) );
	}

	/// <summary>Whether a ping is for this machine: its sender's team, or everyone when there is no team.</summary>
	internal static bool Visible( Ping ping, int viewer )
		=> ping.Team is not (2 or 3) || viewer is not (2 or 3) || ping.Team == viewer;

	/// <summary>The team this machine plays for, read off the hero it possesses, or 0 when it possesses none.</summary>
	internal static int ViewerTeam( Scene scene )
	{
		foreach ( var possession in scene.GetAllComponents<HeroPossession>() )
		{
			if ( !possession.IsPossessed || possession.Possessor is not { } pawn )
				continue;
			if ( (pawn.Network.Owner ?? Connection.Local) != Connection.Local )
				continue;
			return DeadlockLaneRoutes.TeamFor( possession.GameObject );
		}

		foreach ( var hero in scene.GetAllComponents<DeadlockHero>() )
			if ( hero.IsValid() && hero.Active && hero.IsLocalPlayerPawn )
				return DeadlockLaneRoutes.TeamFor( hero.GameObject );

		return 0;
	}

	private static string Encode( Ping ping ) => string.Join( '\t',
		ping.Seq.ToString( CultureInfo.InvariantCulture ),
		ping.Message,
		ping.Point.x.ToString( "F3", CultureInfo.InvariantCulture ),
		ping.Point.y.ToString( "F3", CultureInfo.InvariantCulture ),
		ping.Point.z.ToString( "F3", CultureInfo.InvariantCulture ),
		ping.Team.ToString( CultureInfo.InvariantCulture ),
		ping.Sender.ToString( "N" ) );

	private static Ping Decode( string row )
	{
		if ( string.IsNullOrEmpty( row ) ) return null;
		var fields = row.Split( '\t' );
		if ( fields.Length != 7 ||
			!int.TryParse( fields[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int seq ) ||
			!float.TryParse( fields[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float x ) ||
			!float.TryParse( fields[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float y ) ||
			!float.TryParse( fields[4], NumberStyles.Float, CultureInfo.InvariantCulture, out float z ) ||
			!int.TryParse( fields[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out int team ) )
			return null;

		var point = new Vector3( x, y, z );
		if ( !Finite( point ) ) return null;
		return new Ping( seq, fields[1], point, team, Guid.TryParse( fields[6], out var sender ) ? sender : Guid.Empty, 0 );
	}

	private static bool Finite( Vector3 point )
		=> float.IsFinite( point.x ) && float.IsFinite( point.y ) && float.IsFinite( point.z );
}
