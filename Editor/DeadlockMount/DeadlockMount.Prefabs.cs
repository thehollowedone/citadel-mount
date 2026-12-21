using System;
using System.IO;
using Deadlock;

namespace Sandbox.Mounting.Deadlock;

public sealed partial class DeadlockMount
{
	private void RegisterPrefabs( MountContext context )
	{
		var paths = new HashSet<string>( StringComparer.OrdinalIgnoreCase );

		void Add( MountContext context, string path, string title, string tag, Action build, string preview = null, string description = null )
		{
			// The particle family mirrors the game's own folders, which sometimes land on the same path.
			if ( !paths.Add( path ) )
				return;

			var loader = new MountedPrefab( title, build, preview, description );
			if ( tag is not null )
				loader.Tags.Add( tag );
			context.Add( ResourceType.PrefabFile, path, loader );
		}

		foreach ( var item in MountedFocus.Catalog.Where( x => FileExists( x.ModelPath + "_c" ) ) )
		{
			Add( context, $"presentation/{item.Slug}_view", item.Title, null, () => item.BuildModel( true ), null, item.Description );
			Add( context, $"presentation/{item.Slug}_world", item.Title, null, () => item.BuildModel( false ), null, item.Description );
			Add( context, $"entities/weapons/{item.Slug}", item.Title, "weapon", item.Build, null, item.Description );
		}

		foreach ( var npc in MountedNpc.Catalog.Where( x => FileExists( x.ModelPath + "_c" ) ) )
			Add( context, $"entities/npcs/{npc.Slug}", npc.Title, "npc", () => MountedNpc.Build( this, npc ), null, npc.Description );

		foreach ( var unit in Neutrals() )
			Add( context, $"entities/npcs/{unit.Slug}", unit.Title, "npc", () => MountedPlant.Build( this, unit ),
				global::Deadlock.DeadlockMounts.Path( unit.ModelPath ),
				"Camp creep: fights anything that comes into its tether, for the gold its camp pays out." );

		// The map's own objectives: the same targets, hulls and brains the lane maps place.
		foreach ( var structure in MountedStructures.Catalog )
			Add( context, $"entities/structures/{structure.Slug}", structure.Title, "npc",
				() => MountedStructures.Build( this, structure ), null, structure.Description );

		foreach ( var prop in MountedBreakable.Catalog( this ) )
			Add( context, $"entities/breakables/{prop.Slug}", prop.Title, "item", () => MountedBreakable.Build( prop.Title, prop.ModelPath ),
				null, "Breaks into the model's own pieces the first time it is hit." );

		foreach ( var car in MountedVehicle.Catalog.Where( x => FileExists( x.ModelPath + "_c" ) ) )
			Add( context, $"entities/vehicles/{car.Slug}", car.Title, "item", () => MountedVehicle.Build( car ),
				global::Deadlock.DeadlockMounts.Path( car.ModelPath ),
				$"Drive it: Use at the driver's seat, then W/A/S/D. {car.Mass:0} kg on its own wheels." );

		// Playable heroes: one entry each, tagged so the spawn menu's NPC section lists them. The catalog is the
		// cheap part of GetHeroes (no model reads); the build validates the rest on first spawn. The model stands
		// in for the thumbnail: a hero prefab fills its renderer only once played.
		foreach ( var hero in HeroCatalog() )
			Add( context, $"entities/heroes/{hero.Name["hero_".Length..]}", hero.Title, "npc",
				() => BuildHero( hero.Name, hero.Title ), global::Deadlock.DeadlockMounts.Path( hero.Model ),
				$"Play as {hero.Title}: press Use on it. Deadlock's gun, abilities, dash and melee, its own HUD; hold Use to eject." );

		// Every particle system the VPKs carry, one prefab each, under the folder the system sits in: the mount
		// plays any of them, so the menu lists all of them.
		foreach ( var system in ParticleFiles() )
			Add( context, $"entities/particles/{ParticlePrefabPath( system )}", ParticleTitle( system ), "particle",
				() => BuildParticle( system ) );

		RegisterBinds();
	}

	/// <summary>The particle systems the VPKs carry, by their own path without the compiled suffix.</summary>
	private IEnumerable<string> ParticleFiles()
	{
		lock ( _files )
			return [.. _files.Keys.Where( x => x.EndsWith( ".vpcf_c", StringComparison.OrdinalIgnoreCase ) ).Select( x => x[..^2] )];
	}

	/// <summary>A particle system's prefab path: its path inside <c>particles/</c>, so the menu's folders match the game's.</summary>
	private static string ParticlePrefabPath( string path )
		=> path.StartsWith( "particles/", StringComparison.OrdinalIgnoreCase ) ? path["particles/".Length..] : path;

	/// <summary>The name a particle system goes by in the menu: its file name, in words.</summary>
	private static string ParticleTitle( string path )
	{
		var name = path[(path.LastIndexOf( '/' ) + 1)..];
		var words = name.Split( '_' );
		for ( var i = 0; i < words.Length; i++ )
			if ( words[i].Length > 0 )
				words[i] = char.ToUpperInvariant( words[i][0] ) + words[i][1..];

		return string.Join( ' ', words );
	}

	private static void BuildParticle( string path )
	{
		if ( DeadlockParticleSystem.Load( path ) is not { } system )
			throw new InvalidOperationException( $"Deadlock's particle system '{path}' could not be read." );

		var root = new GameObject( false, ParticleTitle( path ) );
		var effect = root.Components.Create<DeadlockParticleEffect>();
		effect.Particle = system;
		effect.StartActive = true;
		root.Enabled = true;
	}

	/// <summary>
	/// Every hero the game's data carries that has a body in its content, by VData name: the released roster,
	/// the pre-release and disabled entries, and the development names that stand on the generic body. A hero
	/// whose model the game doesn't ship is named in the log and left out. No model is read here, so this stays
	/// cheap enough to run while the mount loads.
	/// </summary>
	private List<(string Name, string Title, string Model)> HeroCatalog()
	{
		var list = new List<(string Name, string Title, string Model)>();

		try
		{
			var titles = ReadHeroTitles();
			var data = new ResourceFile( ReadFile( "scripts/heroes.vdata_c" ) ).ReadKeyValues( "DATA" );

			foreach ( var name in data.Keys.Where( x => x.StartsWith( "hero_", StringComparison.Ordinal ) ) )
			{
				object Inherited( string key )
				{
					var entry = data.GetObject( name );
					for ( var depth = 0; entry is not null && depth < 8; depth++ )
					{
						if ( entry.ContainsKey( key ) )
							return entry[key];

						entry = entry.GetString( "_base" ) is { } baseName ? data.GetObject( baseName ) : null;
					}

					return null;
				}

				// The data's own mark for an entry that is not a hero: the abstract base every hero inherits.
				// Read on the entry itself, since every hero inherits that flag from the base.
				if ( data.GetObject( name )?.GetString( "_not_pickable" ) is { Length: > 0 } )
					continue;

				var title = titles.GetValueOrDefault( name ) ?? name["hero_".Length..];
				if ( Inherited( "m_strModelName" ) is not string model )
					continue;

				if ( !FileExists( model + "_c" ) )
				{
					Log.Info( $"Deadlock hero '{title}' ({name}) names {model}, which this build doesn't ship; not listed." );
					continue;
				}

				list.Add( (name, title, model) );
			}
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
		{
			Log.Warning( $"Couldn't list Deadlock's heroes for the spawn menu: {e.Message}" );
		}

		list.Sort( ( a, b ) => string.Compare( a.Title, b.Title, StringComparison.OrdinalIgnoreCase ) );
		return list;
	}

	private static void BuildHero( string name, string title )
	{
		var root = new GameObject( false, title );
		root.Tags.Add( "npc" );
		// A hero body, not a structure: the lane's landing probes skip "unit" so a pawn standing on a drop
		// point does not stand in for blocked ground, while every objective the mount spawns stays solid.
		root.Tags.Add( "unit" );

		var hero = root.Components.Create<DeadlockHero>();
		hero.Hero = name;
		hero.StartAtSpawnPoint = false;

		// A trigger hull the use trace can find, at the hero's own standing size; the character controller the
		// hero builds on start does the real collision.
		var hull = root.Components.Create<CapsuleCollider>();
		hull.IsTrigger = true;
		hull.Radius = 16f;
		hull.Start = Vector3.Up * 16f;
		hull.End = Vector3.Up * (72f - 16f);

		root.Components.Create<HeroPossession>();

		root.Enabled = true;
	}

	// Sandbox reads the tags before it requests any of the models or prefab contents.
	private sealed class MountedPrefab( string title, Action build, string preview, string description ) : ResourceLoader<DeadlockMount>
	{
		private PrefabFile prefab;

		protected override object Load()
		{
			EnsureGameTypes();
			var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title );
			if ( preview is not null )
				builder.WithMetadata( "PreviewModel", preview );
			if ( description is not null )
				builder.WithMetadata( "Description", description );
			using ( builder.Scope() )
				build();
			return prefab = builder.Create();
		}

		protected override void Shutdown()
		{
			if ( prefab is not null )
				PrefabBuilder.Destroy( prefab );
			prefab = null;
		}
	}
}
