using System;

namespace Deadlock;

/// <summary>
/// Carries the host's kill feed across the wire: the rows DeadlockHudFeed collects, each account's kill,
/// death and assist counts, and a host serial counting the rows pushed so far. A client stamps the rows
/// it has not seen with its own Time.Now, so the fade follows the local clock rather than the host's.
/// </summary>
internal sealed class DeadlockHudFeedSync : GameObjectSystem<DeadlockHudFeedSync>
{
	/// <summary>A feed row as this machine draws it, stamped when this machine first saw it.</summary>
	public sealed record Row( DeadlockHudFeed.Kind Kind, string Killer, int KillerTeam, string Victim, int VictimTeam,
		DeadlockHudFeed.Blow Blow, string Assists, string Lane, float At )
	{
		private string assistLine;

		/// <summary>
		/// The assists line as the feed draws it, built once per row: a row lives six seconds and the HUD
		/// would otherwise compose it every frame it shows.
		/// </summary>
		public string AssistLine => Assists is null ? null : assistLine ??= "with " + Assists;
	}

	// The host's rows, oldest first, encoded as tab-separated fields so the payload is one plain string.
	[Sync( SyncFlags.FromHost )] public NetList<string> Feed { get; private set; } = new();
	[Sync( SyncFlags.FromHost )] public NetDictionary<Guid, int> Kills { get; private set; } = new();
	[Sync( SyncFlags.FromHost )] public NetDictionary<Guid, int> Deaths { get; private set; } = new();
	[Sync( SyncFlags.FromHost )] public NetDictionary<Guid, int> Assists { get; private set; } = new();
	[Sync( SyncFlags.FromHost )] public int Pushed { get; private set; }

	private const int Keep = 6;
	private const float Fade = 6f;
	private readonly List<Row> recent = [];
	private object published;
	private int publishedCount;
	private int seen;

	public DeadlockHudFeedSync( Scene scene ) : base( scene )
	{
		// Before the HUD draws this frame, so a row the host just logged is on screen the same frame.
		Listen( Stage.FinishUpdate, -1, Collect, "DeadlockHudFeedSync" );
	}

	public IReadOnlyList<Row> Recent => recent;

	/// <summary>A pawn's kill, death and assist counts, counted on its account so a respawn keeps them.</summary>
	public (int Kills, int Deaths, int Assists) Score( GameObject pawn )
	{
		if ( !pawn.IsValid() ) return (0, 0, 0);
		var id = DeadlockSoulLedger.Account( pawn );
		return (Kills.TryGetValue( id, out int kills ) ? kills : 0,
			Deaths.TryGetValue( id, out int deaths ) ? deaths : 0,
			Assists.TryGetValue( id, out int assists ) ? assists : 0);
	}

	private void Collect()
	{
		if ( Scene.IsEditor ) return;
		if ( Networking.IsHost ) Publish();
		Decode();
	}

	// The host republishes the feed on the frame a row lands and not otherwise: the feed's own serial
	// also bumps for accepted hits, which the sheet does not count.
	private void Publish()
	{
		var source = DeadlockHudFeed.Recent;
		object last = source.Count > 0 ? source[^1] : null;
		if ( ReferenceEquals( last, published ) ) return;

		int tail = -1;
		for ( int i = source.Count - 1; i >= 0 && tail < 0; i-- )
			if ( ReferenceEquals( source[i], published ) ) tail = i;
		// A row that aged out of the host's window is not new; anything the host appended is.
		int appended = tail >= 0 ? source.Count - 1 - tail : Math.Max( 1, source.Count - publishedCount );
		Feed.Clear();
		foreach ( var entry in source ) Feed.Add( Encode( entry ) );

		Kills.Clear();
		Deaths.Clear();
		Assists.Clear();
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
		{
			if ( !hero.IsValid() || !hero.Active ) continue;
			var (kills, deaths, assists) = DeadlockHudFeed.Score( hero.GameObject );
			var id = DeadlockSoulLedger.Account( hero.GameObject );
			if ( kills > 0 ) Kills[id] = kills;
			if ( deaths > 0 ) Deaths[id] = deaths;
			if ( assists > 0 ) Assists[id] = assists;
		}

		published = last;
		publishedCount = source.Count;
		Pushed += appended;
	}

	// One path on every machine: a row is drawn from the moment this machine first sees it, and both the
	// row limit and the fade are the local clock's.
	private void Decode()
	{
		float now = Time.Now;
		if ( Pushed > seen )
		{
			int fresh = Math.Min( Pushed - seen, Feed.Count );
			for ( int i = Feed.Count - fresh; i < Feed.Count; i++ )
				if ( Read( Feed[i], now ) is { } row ) recent.Add( row );
			seen = Pushed;
		}
		if ( recent.Count > Keep ) recent.RemoveRange( 0, recent.Count - Keep );
		// Indexed from the end: a capturing predicate builds a closure on every frame the HUD draws.
		for ( var i = recent.Count - 1; i >= 0; i-- )
			if ( now - recent[i].At > Fade ) recent.RemoveAt( i );
	}

	private static string Encode( DeadlockHudFeed.Entry entry ) => string.Join( '\t',
		(int)entry.Kind, entry.Killer, entry.KillerTeam, entry.Victim, entry.VictimTeam, (int)entry.Blow,
		entry.Assists, entry.Lane );

	private static Row Read( string encoded, float at )
	{
		var field = encoded?.Split( '\t' );
		if ( field is not { Length: 8 } || !int.TryParse( field[0], out int kind ) ||
			!int.TryParse( field[2], out int killerTeam ) || !int.TryParse( field[4], out int victimTeam ) ||
			!int.TryParse( field[5], out int blow ) ) return null;
		return new Row( (DeadlockHudFeed.Kind)kind, Text( field[1] ), killerTeam, field[3], victimTeam,
			(DeadlockHudFeed.Blow)blow, Text( field[6] ), Text( field[7] ), at );
	}

	private static string Text( string field ) => field is { Length: > 0 } ? field : null;
}
