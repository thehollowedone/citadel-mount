using Sandbox.ModelEditor.Nodes;
using System;

namespace Sandbox.Mounting.Deadlock;

internal static class MountedBreakable
{
	private const string ContainerFolder = "models/props_gameplay/item_container_breakable/";
	private const string Container = ContainerFolder + "item_container.vmdl";

	internal static IEnumerable<(string Slug, string Title, string ModelPath)> Catalog { get; } =
	[
		("wooden_crate", "Wooden Crate", "models/items/item_crate.vmdl"),
		("tough_crate", "Tough Crate", "models/items/item_crate_tough_2.vmdl"),
		("holiday_crate", "Holiday Crate", "models/items/item_crate_tough_christmas.vmdl"),
		("item_container", "Item Container", Container),
		("large_vase", "Large Vase", "models/props_gameplay/vase_large/vase_large.vmdl"),
		("giftbox", "Gift Box", ContainerFolder + "xmas_giftbox.vmdl"),
		("giftbox_02", "Gift Box 2", ContainerFolder + "xmas_giftbox02.vmdl"),
		("giftbox_03", "Gift Box 3", ContainerFolder + "xmas_giftbox03.vmdl"),
	];

	private static readonly HashSet<string> Supported = new( Catalog.Select( x => x.ModelPath ), StringComparer.OrdinalIgnoreCase );

	internal static bool Supports( string path ) => Supported.Contains( path );

	// Native Prop handles damage, ownership and break events. Each client creates its own short-lived debris.
	internal static void AddModelData( ModelBuilder builder, DeadlockMount mount, CompiledModel model )
	{
		if ( !Supports( model.Name ) )
			return;

		// All eight gameplay subclasses use one health point, including the vase.
		builder.WithData( new ModelPropData { Health = 1 } );
		var text = model.Data.GetObject( "m_modelInfo" )?.GetString( "m_keyValueText" );
		var pieces = BreakablePieces.Read( model.Name, text, mount.FileExists )
			.Select( path => new ModelBreakPiece
			{
				PieceName = System.IO.Path.GetFileNameWithoutExtension( path ),
				Model = $"mount://{mount.Ident}/{path}",
				CollisionTags = "debris",
				IsClientOnly = true,
				RandomSpawnChance = 1,
				FadeTime = model.Name == Container ? 1 : 2,
			} ).ToArray();
		if ( pieces.Length > 0 )
			builder.WithData( pieces );
	}

	internal static void Build( string title, string modelPath )
	{
		if ( !Supports( modelPath ) || Model.Load( $"mount://deadlock/{modelPath}" ) is not { IsValid: true, IsError: false } model
			|| model.Physics is not { Parts.Count: > 0 } )
			throw new InvalidOperationException( $"Cannot create {title} from {modelPath}." );

		var root = new GameObject( false, title );
		var prop = root.Components.Create<Prop>();
		prop.Model = model;
		prop.Health = 1;
		prop.StartAsleep = true;
		root.Enabled = true;
	}
}
