using System;
using System.IO;
using Deadlock;

namespace Sandbox.Mounting.Deadlock;

public sealed partial class DeadlockMount
{
	private void RegisterPrefabs( MountContext context )
	{
		static void Add( MountContext context, string path, string title, string tag, Action build, string preview = null )
		{
			var loader = new MountedPrefab( title, build, preview );
			if ( tag is not null )
				loader.Tags.Add( tag );
			context.Add( ResourceType.PrefabFile, path, loader );
		}

		foreach ( var item in MountedFocus.Catalog.Where( x => FileExists( x.ModelPath + "_c" ) ) )
		{
			Add( context, $"presentation/{item.Slug}_view", item.Title, null, () => item.BuildModel( true ) );
			Add( context, $"presentation/{item.Slug}_world", item.Title, null, () => item.BuildModel( false ) );
			Add( context, $"entities/weapons/{item.Slug}", item.Title, "weapon", item.Build );
		}

		foreach ( var npc in MountedNpc.Catalog.Where( x => FileExists( x.ModelPath + "_c" ) ) )
			Add( context, $"entities/npcs/{npc.Slug}", npc.Title, "npc", () => MountedNpc.Build( this, npc.Slug, npc.Title, npc.ModelPath, npc.Friendly ) );

		foreach ( var creature in MountedPlant.Catalog.Where( x => FileExists( x.ModelPath + "_c" ) ) )
			Add( context, $"entities/npcs/{creature.Slug}", creature.Title, "npc", () => MountedPlant.Build( this, creature.Title, creature.ModelPath ) );

		foreach ( var prop in MountedBreakable.Catalog.Where( x => FileExists( x.ModelPath + "_c" ) ) )
			Add( context, $"entities/breakables/{prop.Slug}", prop.Title, "item", () => MountedBreakable.Build( prop.Title, prop.ModelPath ) );

		foreach ( var car in MountedVehicle.Catalog.Where( x => FileExists( x.ModelPath + "_c" ) ) )
			Add( context, $"entities/vehicles/{car.Slug}", car.Title, "item", () => MountedVehicle.Build( car.Title, car.ModelPath ), global::Deadlock.DeadlockMounts.Path( car.ModelPath ) );

		// Playable heroes: one entry each, tagged so the spawn menu's NPC section lists them. The catalog is the
		// cheap part of GetHeroes (no model reads); the build validates the rest on first spawn.
		foreach ( var hero in HeroCatalog() )
			Add( context, $"entities/heroes/{hero.Name["hero_".Length..]}", hero.Title, "npc",
				() => BuildHero( hero.Name, hero.Title ), global::Deadlock.DeadlockMounts.Path( hero.Model ) );

		RegisterBinds();
	}

	/// <summary>
	/// The playable heroes, by VData name, with the model each one needs - the same filter GetHeroes applies,
	/// minus reading every model for its animation graph, which waits until a hero is built.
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

				if ( Inherited( "m_bDisabled" ) is true )
					continue;

				if ( Inherited( "m_eHeroDevelopmentState" ) is not ("EHeroDevState_Release" or "EHeroDevState_PreRelease") )
					continue;

				if ( Inherited( "m_strModelName" ) is not string model || !FileExists( model + "_c" ) )
					continue;

				list.Add( (name, titles.GetValueOrDefault( name ) ?? name["hero_".Length..], model) );
			}
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
		{
			Log.Warning( $"Couldn't list Deadlock's heroes for the spawn menu: {e.Message}" );
		}

		return list;
	}

	private static void BuildHero( string name, string title )
	{
		// The heroes list has validated the model and its animation graph by now; a hero that dropped out of it
		// fails the build instead of spawning a placeholder.
		var choice = Current?.GetHeroes().FirstOrDefault( x => x.Name == name );
		if ( choice is null )
			throw new InvalidOperationException( $"Deadlock hero '{name}' is not playable." );

		var root = new GameObject( false, title );
		root.Tags.Add( "npc" );

		var hero = root.Components.Create<DeadlockHero>();
		hero.Hero = name;
		hero.StartAtSpawnPoint = false;
		hero.ShowHud = true;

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
	private sealed class MountedPrefab( string title, Action build, string preview ) : ResourceLoader<DeadlockMount>
	{
		private PrefabFile prefab;

		protected override object Load()
		{
			EnsureGameTypes();
			var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title );
			if ( preview is not null )
				builder.WithMetadata( "PreviewModel", preview );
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
