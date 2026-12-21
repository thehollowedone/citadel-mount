using System;
using System.IO;

namespace Sandbox.Mounting.Deadlock;

public sealed partial class DeadlockMount
{
	private Lazy<Dictionary<string, KVObject>> _mapSoundEvents;
	internal Dictionary<string, KVObject> MapSoundEvents => _mapSoundEvents.Value;

	internal global::Deadlock.DeadlockMapAudioSource LoadParticleSound( string eventName )
		=> MapLoader.FindParticleSound( this, eventName );

	internal const string VoiceEvents = "soundevents/vo/generated_vo_misc.vsndevts_c";
	internal const string ShopCall = "shopkeeper_hotdog_call_out_";
	internal const string ShopClose = "shopkeeper_hotdog_close_shop_";
	internal static readonly (string Category, string Bank)[] ShopPurchases =
		[("Weapon", "gun"), ("Vitality", "armor"), ("Spirit", "tech")];
	internal static string PurchasePrefix( string bank, bool seasonal ) =>
		$"shopkeeper_hotdog_{(seasonal ? "seasonal_" : "")}buy_{bank}_";
	private static readonly string[] PurchasePrefixes = ShopPurchases.SelectMany( entry =>
		new[] { PurchasePrefix( entry.Bank, false ), PurchasePrefix( entry.Bank, true ) } ).ToArray();
	internal const string Headline = "newscaster_headline_";

	internal static bool IsShopVoice( string name ) =>
		name.StartsWith( ShopCall, StringComparison.OrdinalIgnoreCase ) ||
		name.StartsWith( ShopClose, StringComparison.OrdinalIgnoreCase ) ||
		PurchasePrefixes.Any( prefix => name.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) );

		/// <summary>
	/// Every sound the game ships. There is no whitelist: a file the mount cannot decode is named when something
	/// plays it, and a sound the mount refuses to register is one a hero, a weapon or a map loses silently.
	/// </summary>
	internal static bool IsMapSound( string file ) => file.EndsWith( ".vsnd_c", StringComparison.OrdinalIgnoreCase );

	private void RegisterAudio( MountContext context )
	{
		// Both scene entities and particle renderers read the same event definitions.
		_mapSoundEvents = new( () =>
		{
			// The first cue is where every sound event in the game is parsed: the load line times it when a map is
			// loading, and it gets a line of its own otherwise.
			var clock = System.Diagnostics.Stopwatch.StartNew();
			var events = MapLoader.ReadSoundEvents( this );
			var milliseconds = clock.ElapsedMilliseconds;
			var reported = false;
			foreach ( var loader in _mapLoaders.Values )
				reported |= loader.MarkFirstCue( events.Count, milliseconds );
			if ( !reported )
				Log.Info( $"Deadlock audio: first cue parsed {events.Count} sound events in {milliseconds} ms, " +
					$"managed heap {GC.GetTotalMemory( false ) / 1048576} MiB." );
			return events;
		} );
		// Game code asks for cues by event name. Reading Current at call time ties the answer
		// to the live mount, so after a shutdown the hook resolves to nothing stale.
		global::Deadlock.DeadlockMapAudio.ResolveEvent = name => Current is { } host ? MapLoader.FindParticleSound( host, name ) : null;
		// A clip's CNmTaggedSoundEvent names only an animation tag, so the tables that turn a tag into an event are
		// read the first time a unit plays one, the same way the first cue parses the sound events.
		global::Deadlock.Animation.DeadlockTaggedSounds.Loader = () =>
		{
			if ( Current is { } host ) host.RegisterTaggedSounds();
		};
		foreach ( var file in _files.Keys.Where( IsMapSound ) )
			context.Add( ResourceType.Sound, file[..^2], new MapSoundLoader( file ) );
	}

	/// <summary>
	/// Reads the animation-tag sound tables: <c>scripts/tagged_sounds/*_anim_sounds.vdata_c</c>, one per unit, a
	/// <c>CTaggedSound_t</c> whose keys are animation tags (<c>footstep</c>, <c>jumpland</c>, <c>reload_mid</c>) and
	/// whose <c>m_soundEvent</c> names the event each tag plays. Nothing else in the game's content names those.
	/// </summary>
	private void RegisterTaggedSounds()
	{
		const string directory = "scripts/tagged_sounds/";
		const string suffix = "_anim_sounds.vdata_c";

		var tables = new Dictionary<string, Dictionary<string, string>>( StringComparer.OrdinalIgnoreCase );
		foreach ( var path in _files.Keys.Where( file => file.StartsWith( directory, StringComparison.OrdinalIgnoreCase ) &&
			file.EndsWith( ".vdata_c", StringComparison.OrdinalIgnoreCase ) ).OrderBy( file => file, StringComparer.Ordinal ) )
		{
			var name = path[directory.Length..];
			if ( name.EndsWith( suffix, StringComparison.OrdinalIgnoreCase ) )
				name = name[..^suffix.Length];
			try
			{
				if ( new ResourceFile( ReadFile( path ) ).ReadKeyValues( "DATA" ) is not { } data )
					throw new InvalidDataException( "no DATA block" );
				if ( data.GetString( "generic_data_type" ) != "CTaggedSound_t" )
					throw new InvalidDataException( $"generic_data_type is '{data.GetString( "generic_data_type", "" )}'" );

				var entries = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
				foreach ( var tag in data.Keys )
					if ( data[tag] is KVObject entry && entry.GetString( "m_soundEvent" ) is { } sound )
						entries[tag] = sound;
				tables[name] = entries;
			}
			catch ( Exception e ) when ( e is InvalidDataException or IOException or NotSupportedException )
			{
				Log.Warning( $"Deadlock audio: tagged sound table '{path}' is dropped: {e.Message}" );
			}
		}

		var mapped = ReadHeroTaggedSounds( tables );
		global::Deadlock.Animation.DeadlockTaggedSounds.Set( tables, mapped );
		var tags = global::Deadlock.Animation.DeadlockTaggedSounds.TagCount;
		Log.Info( $"Deadlock audio: read {tables.Count} animation-tag sound tables naming {tags} tags " +
			$"for {mapped.Count} hero models." );
	}

	/// <summary>
	/// The table each hero model's animation tags resolve through. A table is named after its hero but a model
	/// carries the hero's codename (Paradox is chrono, Grey Talon is archer), so a model its folder does not name is
	/// joined by the hero's title to the table's own footstep event, which the game names after the hero.
	/// </summary>
	private Dictionary<string, string> ReadHeroTaggedSounds( Dictionary<string, Dictionary<string, string>> tables )
	{
		var byModel = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		if ( !FileExists( "scripts/heroes.vdata_c" ) )
			return byModel;

		var prefixes = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var (table, entries) in tables )
			if ( entries.GetValueOrDefault( "footstep" ) is { Length: > 0 } sound && sound.IndexOf( '.' ) is var dot and > 0 )
				prefixes.TryAdd( Alphanumeric( sound[..dot] ), table );

		KVObject data;
		try
		{
			data = new ResourceFile( ReadFile( "scripts/heroes.vdata_c" ) ).ReadKeyValues( "DATA" );
		}
		catch ( Exception e ) when ( e is InvalidDataException or IOException or NotSupportedException )
		{
			Log.Warning( $"Deadlock audio: couldn't read heroes.vdata for the tagged sound tables: {e.Message}" );
			return byModel;
		}
		if ( data is null || prefixes.Count == 0 )
			return byModel;

		foreach ( var key in data.Keys.Where( x => x.StartsWith( "hero_", StringComparison.Ordinal ) ) )
		{
			object Inherited( string property )
			{
				var entry = data.GetObject( key );
				for ( var depth = 0; entry is not null && depth < 8; depth++ )
				{
					if ( entry.ContainsKey( property ) )
						return entry[property];
					entry = entry.GetString( "_base" ) is { } baseName ? data.GetObject( baseName ) : null;
				}
				return null;
			}

			if ( Inherited( "m_strModelName" ) is not string model )
				continue;

			if ( prefixes.TryGetValue( Alphanumeric( HeroTitle( key ) ), out var table ) )
				byModel[ModelKey( model )] = table;
		}

		return byModel;
	}

	private static string Alphanumeric( string text ) =>
		string.IsNullOrEmpty( text ) ? "" : new string( text.Where( char.IsLetterOrDigit ).ToArray() );

	// The same key the animator resolves a renderer's model by.
	private static string ModelKey( string path )
	{
		path = path.Replace( '\\', '/' ).ToLowerInvariant();
		return path.EndsWith( ".vmdl", StringComparison.Ordinal ) ? path[..^".vmdl".Length] : path;
	}

	/// <summary>Every sound event file the game ships, read whole: nothing that parses is dropped.</summary>
	internal IEnumerable<string> MapSoundEventFiles() => _files.Keys.Where( file =>
		file.EndsWith( ".vsndevts_c", StringComparison.OrdinalIgnoreCase ) );
}
