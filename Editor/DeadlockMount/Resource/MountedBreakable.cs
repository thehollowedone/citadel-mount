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
		("crystal_crate", "Crystal Crate", "models/items/crystal_crate.vmdl"),
		("pumpkin", "Pumpkin", "models/props/pumpkin_a.vmdl"),
		("pumpkin_02", "Pumpkin 2", "models/props/pumpkin_b.vmdl"),
		("pumpkin_03", "Pumpkin 3", "models/props/pumpkin_c.vmdl"),
		("pumpkin_04", "Pumpkin 4", "models/props/pumpkin_d.vmdl"),
		("candy_cauldron", "Candy Cauldron", "models/props_gameplay/halloween/halloween_cauldron/halloween_cauldron.vmdl"),
	];

	private static readonly HashSet<string> Supported = new( Catalog.Select( x => x.ModelPath ), StringComparer.OrdinalIgnoreCase );

	// Pieces a supported breakable lists, remembered as the parent models import. Their bodies fly
	// apart at break speed, so they stay light enough not to shake the camera.
	private static readonly HashSet<string> Pieces = new( StringComparer.OrdinalIgnoreCase );

	internal static bool Supports( string path ) => Supported.Contains( path );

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

	// Native Prop handles damage, ownership and break events. Each client creates its own short-lived debris.
	internal static void AddModelData( ModelBuilder builder, DeadlockMount mount, CompiledModel model )
	{
		if ( !Supports( model.Name ) )
			return;

		// All eight gameplay subclasses use one health point, including the vase.
		builder.WithData( new ModelPropData { Health = 1 } );
		var text = model.Data.GetObject( "m_modelInfo" )?.GetString( "m_keyValueText" );
		var pieces = BreakablePieces.Read( model.Name, text, mount.FileExists );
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
		prop.Health = 1;
		prop.StartAsleep = true;
		root.Enabled = true;
	}
}
