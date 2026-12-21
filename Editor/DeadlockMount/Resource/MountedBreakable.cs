using Sandbox.ModelEditor.Nodes;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Sandbox.Mounting.Deadlock;

internal static class MountedBreakable
{
	private const string Container = "models/props_gameplay/item_container_breakable/item_container.vmdl";

	// Names the mount's own code spawns by: DeadlockPracticeTarget drops the gift box, so its prefab keeps
	// the slug it had. Everything else goes by its model's file name.
	private static readonly Dictionary<string, string> Slugs = new( StringComparer.OrdinalIgnoreCase )
	{
		["models/props_gameplay/item_container_breakable/xmas_giftbox.vmdl"] = "giftbox",
	};

	// The game names a breakable's class on every entry, whether the key carries the "_prop" segment or not:
	// the jar, lion, sake barrel, two wooden crates and the item container sit beside the prop-named ones.
	private const string BreakableClass = "citadel_breakable_prop";

	// A model is breakable because it says what it breaks into: its compiled key values list the pieces.
	// That keeps the two entries of the game's breakable class that carry none - the Chinatown bell, which
	// plays a hit sequence, and the punchable troll - as props. Read once per model, when something asks.
	private static HashSet<string> models;
	private static readonly Dictionary<string, bool> broken = new( StringComparer.OrdinalIgnoreCase );
	private static readonly object modelsGate = new();

	// Pieces a breakable lists, remembered as the parent models import. Their bodies fly
	// apart at break speed, so they stay light enough not to shake the camera.
	private static readonly HashSet<string> Pieces = new( StringComparer.OrdinalIgnoreCase );

	internal static bool Supports( string path ) => Supports( DeadlockMount.Current, path );

	internal static bool Supports( DeadlockMount mount, string path )
	{
		if ( mount is null || string.IsNullOrEmpty( path ) ) return false;
		var known = Models( mount );
		lock ( known )
			if ( known.Contains( path ) ) return true;

		// A model outside the data breaks into what its own key values list, or it doesn't break.
		lock ( broken )
		{
			if ( !broken.TryGetValue( path, out var breaks ) )
				broken[path] = breaks = BreakablePieces.Read( path, Text( mount, path ), mount.FileExists ).Count > 0;
			return breaks;
		}
	}

	/// <summary>
	/// Whether the mount has to import a model's embedded clips: only a breakable whose entry names a hit sequence
	/// plays one, and every other prop holds still. Entries that share a model agree on the name, so the first in
	/// name order answers for the map's own unspecified entities too.
	/// </summary>
	internal static bool HasSequence( DeadlockMount mount, string compiledPath )
	{
		if ( mount is null || compiledPath is not { Length: > 5 } || !compiledPath.EndsWith( "_c", StringComparison.Ordinal ) )
			return false;
		return Entry( mount, compiledPath[..^2] )?.GetString( "m_strHitSequenceName" ) is { Length: > 0 };
	}

	/// <summary>
	/// Every breakable the game ships, by the model it breaks into: the VData entries of its breakable class,
	/// and the models outside that data whose own key values list their pieces. The title is the entry's key
	/// without the class prefix, which is the only name the game gives a breakable.
	/// </summary>
	internal static IEnumerable<(string Slug, string Title, string ModelPath)> Catalog( DeadlockMount mount )
	{
		var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var list = new List<(string Slug, string Title, string ModelPath)>();

		foreach ( var name in mount.VDataNames() )
		{
			var data = mount.GetVData( name );
			if ( data?.GetString( "_class" ) is not { } kind || !kind.StartsWith( BreakableClass, StringComparison.Ordinal ) ) continue;
			if ( data.GetString( "m_hModel" ) is not { Length: > 0 } model ) continue;
			if ( !Supports( mount, model ) || !seen.Add( model ) ) continue;
			list.Add( (Slug( model ), Title( name ), model) );
		}

		// Models the game ships as breakables without a VData entry naming them.
		foreach ( var model in new[]{ "models/items/crystal_crate.vmdl" } )
			if ( Supports( mount, model ) && seen.Add( model ) )
				list.Add( (Slug( model ), Title( "crystal_crate" ), model) );

		list.Sort( ( a, b ) => string.Compare( a.Title, b.Title, StringComparison.OrdinalIgnoreCase ) );
		return list;
	}

	private static HashSet<string> Models( DeadlockMount mount )
	{
		lock ( modelsGate )
		{
			if ( models is not null ) return models;

			var found = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			foreach ( var name in mount.VDataNames() )
			{
				var data = mount.GetVData( name );
				if ( data?.GetString( "_class" ) is not { } kind || !kind.StartsWith( BreakableClass, StringComparison.Ordinal ) ) continue;
				if ( data.GetString( "m_hModel" ) is not { Length: > 0 } model ) continue;
				// The bell sign and the punchable troll answer no damage channel at all: they play a hit
				// sequence and take a punch, and neither breaks.
				if ( !data.GetBool( "m_bDamagedByBullets" ) && !data.GetBool( "m_bDamagedByMelee" ) &&
					!data.GetBool( "m_bDamagedByAbilities" ) && !data.GetBool( "m_bDamagedBySlide" ) &&
					!data.GetBool( "m_bBreakOnDodgeTouch" ) ) continue;
				if ( mount.FileExists( model + "_c" ) ) found.Add( model );
			}

			// Models the data doesn't name that the mount knows break: the crystal crate's own text lists
			// twenty-four pieces.
			foreach ( var model in new[]{ "models/items/crystal_crate.vmdl" } )
				if ( mount.FileExists( model + "_c" ) ) found.Add( model );

			return models = found;
		}
	}

	private static string Text( DeadlockMount mount, string model )
	{
		try
		{
			return new ResourceFile( mount.ReadFile( model + "_c" ) ).ReadKeyValues( "DATA" )
				?.GetObject( "m_modelInfo" )?.GetString( "m_keyValueText" );
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
		{
			Log.Warning( $"Couldn't read {model} for its break pieces: {e.Message }" );
			return null;
		}
	}

	/// <summary>The name a breakable goes by in the spawn menu: what the entry is called after its class.</summary>
	private static string Title( string key )
	{
		var name = key.StartsWith( BreakableClass, StringComparison.Ordinal ) ? key[BreakableClass.Length..].TrimStart( '_' ) : key;
		var words = new List<string>();
		foreach ( var word in name.Split( '_' ) )
		{
			if ( word.Length == 0 ) continue;
			var split = 0;
			while ( split < word.Length && !char.IsDigit( word[split] ) ) split++;
			var head = word[..split];
			if ( head.Length > 0 ) words.Add( char.ToUpperInvariant( head[0] ) + head[1..] );
			if ( split < word.Length ) words.Add( word[split..] );
		}

		return words.Count > 0 ? string.Join( ' ', words ) : key;
	}

	/// <summary>The prefab path part: the model's own file name, which is unique per model.</summary>
	private static string Slug( string model )
	{
		if ( Slugs.TryGetValue( model, out var slug ) ) return slug;

		var name = model[..^".vmdl".Length];
		return name[(name.LastIndexOf( '/' ) + 1)..];
	}

	private static readonly Dictionary<string, KVObject> entries = new( StringComparer.OrdinalIgnoreCase );

	// Models already reported as having no entry, so a map that places twenty of them says it once.
	private static readonly HashSet<string> unnamed = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// The breakable entry for a model: its cues, its damage channels, its debris speed and what its break rolls.
	/// A map entity names its own entry in <c>subclass_name</c> and that one wins, because one model can serve two
	/// entries: item_crate.vmdl is both the wooden crate's, which rolls small gold at 60, and the parade float
	/// box's, which rolls a turkey at 100. Without a name the first entry in name order answers, which is how
	/// hideout twins that share a model and its sounds resolve.
	/// </summary>
	internal static KVObject Entry( DeadlockMount mount, string modelPath, string key = null )
	{
		if ( mount is null || string.IsNullOrEmpty( modelPath ) ) return null;

		lock ( entries )
		{
			// Keyed by both, so a named entry that does not name this model never answers for it.
			var cache = key is { Length: > 0 } ? modelPath + '\n' + key : modelPath;
			if ( entries.TryGetValue( cache, out var known ) ) return known;

			KVObject found = null;
			if ( key is { Length: > 0 } && mount.GetVData( key ) is { } named &&
				named.GetString( "_class" ) is { } namedKind && namedKind.StartsWith( BreakableClass, StringComparison.Ordinal ) &&
				string.Equals( named.GetString( "m_hModel" ), modelPath, StringComparison.OrdinalIgnoreCase ) )
			{
				found = named;
			}
			else
			{
				foreach ( var name in mount.VDataNames().OrderBy( x => x, StringComparer.Ordinal ) )
				{
					var data = mount.GetVData( name );
					if ( data?.GetString( "_class" ) is not { } kind || !kind.StartsWith( BreakableClass, StringComparison.Ordinal ) ) continue;
					if ( !string.Equals( data.GetString( "m_hModel" ), modelPath, StringComparison.OrdinalIgnoreCase ) ) continue;
					found = data;
					break;
				}
			}

			return entries[cache] = found;
		}
	}

	// The class's roll cue. Only citadel_breakable_item_container spells it out in its entry; every other entry
	// takes it from here, and an entry that ships no chance never rolls far enough to play it.
	private const string RollFailSound = "Powerup.Statue.Paper.Burst";
	private const string RollFailParticle = "particles/environment/breakable_item_container.vpcf";

	// The entry roll type whose loot is the powerup deck: the item container, and the drop-powerups breakable it
	// inherits from.
	private const string PowerupRoll = "ECitadelRandomRoll_BreakablePowerupPickup";

	/// <summary>
	/// m_BreakablePowerupLootParams: the deck a winning powerup break deals from - one band per match minute it opens
	/// at, the weighted pickups in each, and the size of a deck. A pickup's own entry names the modifier values it
	/// pays through m_sModifer, so each card carries the stats it grants and what each is worth. The entries are not
	/// readable from gameplay code, and a card this cannot resolve is named here rather than dealt as nothing.
	/// </summary>
	private static void BakePowerupDeck( global::Deadlock.MountedBreakableProp rules, DeadlockMount mount )
	{
		if ( mount is null || mount.GetVData( "m_BreakablePowerupLootParams" ) is not { } loot ) return;
		rules.PowerupDeckSize = Math.Clamp( loot.GetInt32( "m_iLootListDeckSize" ), 0, 12 );
		if ( loot.GetObject( "m_mapPickupsByMatchTimeMins" ) is not { Count: > 0 } bands ) return;

		var decks = new List<global::Deadlock.DeadlockPowerupDeck>( bands.Count );
		foreach ( var key in bands.Keys )
		{
			if ( !int.TryParse( key, out int minute ) || bands.GetObject( key ) is not { } band ) continue;

			var cards = new List<global::Deadlock.DeadlockPowerupLoot>( band.Count );
			foreach ( var name in band.Keys )
			{
				var card = new global::Deadlock.DeadlockPowerupLoot { Pickup = name, Weight = Math.Max( 0f, band.GetFloat( name ) ) };
				if ( mount.GetVData( name ) is { } pickup )
				{
					card.GainedSound = pickup.GetString( "m_strGainedSound" );
					var stats = new List<string>();
					var amounts = new List<float>();
					var values = pickup.GetObject( "m_sModifer" )?.GetObjects( "m_vecScriptValues" );
					foreach ( var value in values ?? Enumerable.Empty<KVObject>() )
					{
						if ( value.GetString( "m_eModifierValue" ) is not { Length: > 0 } stat ) continue;
						stats.Add( stat );
						amounts.Add( value.GetFloat( "m_value" ) );
					}
					card.Stats = [.. stats];
					card.Amounts = [.. amounts];
				}
				if ( !card.Pays )
					Log.Info( $"{name} sits in the powerup deck and names no stat the mount can read: taking it pays nothing." );
				cards.Add( card );
			}
			decks.Add( new global::Deadlock.DeadlockPowerupDeck { Minute = minute, Pickups = [.. cards] } );
		}
		rules.PowerupDecks = [.. decks];
	}

	/// <summary>
	/// Hands the prop the entry's own behaviour. A model outside the data keeps the mount's plain break.
	/// </summary>
	internal static void Decorate( GameObject target, string modelPath, DeadlockMount mount, bool spawned = false, string key = null )
	{
		if ( Entry( mount ?? DeadlockMount.Current, modelPath, key ) is not { } data )
		{
			// A breakable the data does not describe pays the mount's fallback, so say once per model which
			// ones those are rather than leave the substitution to be inferred from a payout.
			lock ( unnamed )
				if ( unnamed.Add( modelPath ) )
					Log.Info( $"{modelPath} breaks and no breakable entry names it: it pays the mount's fallback gold." );
			return;
		}

		var rules = target.Components.GetOrCreate<global::Deadlock.MountedBreakableProp>();
		rules.BreakSound = data.GetString( "m_sBreakSound" );
		rules.ImpactSound = data.GetString( "m_sMeleeDamageSound" );
		rules.OtherImpactSound = data.GetString( "m_sOtherDamageSound" );
		rules.RejectSound = data.GetString( "m_sMeleeRejectSound" );
		rules.OtherRejectSound = data.GetString( "m_OtherRejectSound" );
		rules.SpawnSound = data.GetString( "m_sSpawnSound" );
		rules.AnnounceOnStart = spawned;
		rules.AmbientSound = data.GetString( "m_sAmbientSound" );
		rules.BreakParticle = data.GetString( "m_breakParticle" );
		rules.AmbientParticle = data.GetString( "m_ambientParticle" );
		rules.HitSequence = data.GetString( "m_strHitSequenceName" );
		rules.DamagedByBullets = data.GetBool( "m_bDamagedByBullets" );
		rules.DamagedByMelee = data.GetBool( "m_bDamagedByMelee" );
		rules.DamagedByAbilities = data.GetBool( "m_bDamagedByAbilities" );
		rules.DamagedBySlide = data.GetBool( "m_bDamagedBySlide" );
		rules.HeavyMeleeOnly = data.GetBool( "m_bHeavyMeleeOnly" );
		rules.PlayersOnly = data.GetBool( "m_bDamagedByPlayersOnly" );
		rules.DebrisSpeed = Math.Clamp( data.GetFloat( "m_flBreakDebrisSpeed" ), 0f, 1000f );
		rules.DropChance = Math.Clamp( data.GetFloat( "m_flPowerupDropChance" ), 0f, 100f );
		rules.RollFailSound = data.GetString( "m_sBreakRollFailSound", RollFailSound );
		rules.RollFailParticle = data.GetString( "m_breakRollFailParticle", RollFailParticle );
		if ( data.GetString( "m_eRollType" ) == PowerupRoll )
			BakePowerupDeck( rules, mount ?? DeadlockMount.Current );
		if ( data.GetObject( "m_mapPickupChances" ) is { Count: > 0 } chances )
		{
			var names = new List<string>( chances.Count );
			var weights = new List<float>( chances.Count );
			foreach ( var pickup in chances.Keys )
			{
				names.Add( pickup );
				weights.Add( Math.Max( 0f, chances.GetFloat( pickup ) ) );
			}
			rules.LootPickups = [.. names];
			rules.LootWeights = [.. weights];
		}
	}

	/// <summary>
	/// The time the entry itself puts a broken prop back: <c>m_flRespawnTime</c> for the entries that say their own
	/// spawn times apply (<c>m_bUseVDataSpawnTimes</c>), and nothing for the rest, whose schedule the map places.
	/// </summary>
	internal static float RespawnTime( DeadlockMount mount, string modelPath, string key = null )
	{
		var data = Entry( mount ?? DeadlockMount.Current, modelPath, key );
		if ( data is null || !data.GetBool( "m_bUseVDataSpawnTimes" ) ) return 0;
		return Math.Clamp( data.GetFloat( "m_flRespawnTime" ), 1f, 600f );
	}

	/// <summary>The health the entry gives its prop; every shipped breakable is one point.</summary>
	internal static float Health( DeadlockMount mount, string modelPath )
	{
		var data = Entry( mount ?? DeadlockMount.Current, modelPath );
		return Math.Clamp( data?.GetInt32( "m_iHealth", 1 ) ?? 1, 1, 100 );
	}

	internal static void RememberPieces( IEnumerable<string> pieces )
	{
		lock ( Pieces )
			foreach ( var piece in pieces )
				Pieces.Add( piece );
	}

	internal static bool IsPiece( string path )
	{
		lock ( Pieces )
			return Pieces.Contains( path );
	}

	internal static bool HasHolidayCrates( string map, List<MapEntity> entities ) => map switch
	{
		"dl_midtown" => entities.Any( e => e.Classname == "env_sky" &&
			string.Equals( e.GetString( "skyname" ), "materials/skybox/dl_midtown_winter_01.vmat", StringComparison.OrdinalIgnoreCase ) ),
		"dl_hideout" => entities.Any( e => e.Classname == "citadel_hideout_button" &&
			e.GetString( "model", "" ).StartsWith( "models/hideout/winter_2026_gift_", StringComparison.OrdinalIgnoreCase ) ),
		_ => false,
	};

	internal static KVObject HolidayCrate( MapEntity entity, DeadlockMount mount )
	{
		// Keep the same gift through preloading, spawning and respawning on every client.
		var key = entity.GetString( "subclass_name" ) switch
		{
			"citadel_breakable_prop_wooden_crate" => (entity.GetInt( "compile_source_id" ) % 3) switch
			{
				1 => "citadel_breakable_prop_xmaspresent02",
				2 => "citadel_breakable_prop_xmaspresent03",
				_ => "citadel_breakable_prop_xmaspresent01",
			},
			"citadel_breakable_prop_tough_crate" => "citadel_breakable_prop_tough_crate_xmaspresent",
			"citadel_breakable_prop_tough_crate_hideout" => "citadel_breakable_prop_tough_crate_xmaspresent_hideout",
			_ => null,
		};
		if ( key == null || mount.GetVData( key ) is not { } data ||
			data.GetString( "m_hModel" ) is not { Length: > 0 } path || !Supports( path ) || !mount.FileExists( path + "_c" ) )
			return null;
		return data;
	}

	/// <summary>
	/// m_angLocalRotation: the turn an entry puts on its own model on top of where the map places the prop. The four
	/// pumpkins carry 180, which faces their carved side away from the angle the map gives the entity.
	/// </summary>
	internal static float[] LocalRotation( DeadlockMount mount, MapEntity entity )
	{
		if ( mount is null || entity.GetString( "subclass_name" ) is not { Length: > 0 } subclass ) return null;
		var values = mount.GetVData( subclass )?.GetFloatArray( "m_angLocalRotation" );
		return values is { Length: 3 } && values.Any( angle => angle != 0 ) ? values : null;
	}

	// Native Prop handles damage, ownership and break events. Each client creates its own short-lived debris.
	internal static void AddModelData( ModelBuilder builder, DeadlockMount mount, CompiledModel model )
	{
		// The model's own text decides: a model that lists no pieces is a prop, whatever class asked for it.
		var text = model.Data.GetObject( "m_modelInfo" )?.GetString( "m_keyValueText" );
		var pieces = BreakablePieces.Read( model.Name, text, mount.FileExists );
		if ( pieces.Count == 0 )
			return;

		// All eight gameplay subclasses use one health point, including the vase.
		builder.WithData( new ModelPropData { Health = 1 } );
		RememberPieces( pieces );
		builder.WithData( pieces.Select( path => new ModelBreakPiece
		{
			PieceName = System.IO.Path.GetFileNameWithoutExtension( path ),
			Model = $"mount://{mount.Ident}/{path}",
			CollisionTags = "debris",
			IsClientOnly = true,
			RandomSpawnChance = 1,
			FadeTime = model.Name == Container ? 1 : 2,
		} ).ToArray() );
	}

	internal static void Build( string title, string modelPath )
	{
		if ( !Supports( modelPath ) || Model.Load( global::Deadlock.DeadlockMounts.Path( modelPath ) ) is not { IsValid: true, IsError: false } model
			|| model.Physics is not { Parts.Count: > 0 } )
			throw new InvalidOperationException( $"Cannot create {title} from {modelPath}." );

		var root = new GameObject( false, title );
		var prop = root.Components.Create<Prop>();
		prop.Model = model;
		prop.Health = Health( null, modelPath );
		prop.StartAsleep = true;
		Decorate( root, modelPath, null, spawned: true );
		root.Enabled = true;
	}
}
