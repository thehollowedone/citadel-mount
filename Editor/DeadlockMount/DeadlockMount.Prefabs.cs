using System;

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
