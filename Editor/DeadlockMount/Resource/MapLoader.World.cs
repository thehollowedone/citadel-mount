using Deadlock;
using System;
using System.IO;
using System.Threading.Tasks;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	private PreparedWorld _prepared;

	// Retain placement records only until scene construction. Fragment data and intermediate
	// mesh lists can be released as soon as the final cell models have been built.
	private sealed class PreparedWorld( CompiledWorld world )
	{
		public readonly CompiledWorld World = world;
		public readonly List<(WorldSceneObject[] Objects, WorldMaterialOverride[] Overrides)> Placements = [];
		public PreparedCells Cells;
		public readonly List<(string[] Tags, Model Model)> Collision = [];
		public List<MapEntity> Entities;

		/// <summary>
		/// Drops what the world build consumed: the placed objects and the cell models the scene now owns.
		/// </summary>
		public void ReleaseGeometry()
		{
			Placements.Clear();
			Cells = null;
		}

		/// <summary>
		/// Drops what the collision and entity builds consumed. The models stay alive through the scene's colliders.
		/// </summary>
		public void ReleaseDecoded()
		{
			Collision.Clear();
			Entities = null;
		}
	}

	private sealed class PreparedCells( List<(Vector3 A, Vector3 B, Vector3 C)> panels )
	{
		public readonly List<(Vector3 A, Vector3 B, Vector3 C)> Panels = panels;
		public readonly List<(WorldCell Cell, string Name, Model Base, Model Outline, Model Bloom)> Models = [];
	}

	private IEnumerable<CompiledWorldNode> ReadNodes( DeadlockMount mount, CompiledWorld world )
	{
		foreach ( var prefix in world.NodePrefixes )
		{
			var path = prefix + ".vwnod_c";
			if ( !mount.FileExists( path ) )
			{
				Log.Warning( $"{mapName}: world node '{prefix}' is missing." );
				continue;
			}

			var node = new CompiledWorldNode( mount.ReadFile( path ) );
			foreach ( var (feature, count) in node.Unsupported )
				Log.Warning( $"{mapName}: {count} {feature} aren't placed yet." );
			yield return node;
		}
	}

	private void BuildWorld( CompiledWorld world, PreparedWorld prepared )
	{
		var root = new GameObject( true, "World" );
		void Place( WorldSceneObject[] objects, WorldMaterialOverride[] materials )
		{
			var overrides = materials.ToLookup( x => x.SceneObject );
			foreach ( var obj in objects )
				AddSceneObject( root, obj, [.. overrides[obj.Index]] );
		}

		if ( prepared is not null )
		{
			foreach ( var (objects, materials) in prepared.Placements ) Place( objects, materials );
			AddAggregates( root, prepared.Cells );
			return;
		}

		var aggregates = new List<WorldAggregate>();
		foreach ( var node in ReadNodes( Host, world ) )
		{
			Place( node.SceneObjects, node.MaterialOverrides );
			aggregates.AddRange( node.Aggregates );
		}
		var upload = UploadAggregates( Host, aggregates, null ).GetAwaiter().GetResult();
		var cells = BuildCells( upload, aggregates, null ).GetAwaiter().GetResult();
		// The cell models own the geometry from here; the meshes and fragments the build read are done with.
		upload = null;
		aggregates.Clear();
		AddAggregates( root, cells );
	}

	// Build native models on the main thread in deterministic cell order. Do not publish
	// any models to the loader's lifetime list until the scene consumes this entire batch.
	private async Task<PreparedCells> BuildCells( UploadedCells upload, List<WorldAggregate> aggregates, Func<bool> active )
	{
		var ready = new PreparedCells( upload.Panels );
		var timer = System.Diagnostics.Stopwatch.StartNew();
		// Take the keys rather than the entries so each cell's meshes are released as soon as its model exists,
		// instead of every cell's meshes lasting until the last cell is built.
		var order = upload.cells.Keys.OrderBy( x => (x.Z, x.Y, x.X, x.LodAggregate, x.NoShadows, x.Overlay) ).ToArray();
		foreach ( var cell in order )
		{
			if ( active is not null && timer.ElapsedMilliseconds >= 12 )
			{
				await Task.Delay( 1 );
				if ( !active() ) return null;
				timer.Restart();
			}
			upload.cells.Remove( cell, out var meshes );
			var hasOutline = upload.outlines.Remove( cell, out var edges );
			var hasBloom = upload.blooms.Remove( cell, out var glow );
			var name = (cell.X == int.MaxValue ? $"large_{cell.Y}_{cell.Z}" : $"cell_{cell.X}_{cell.Y}_{cell.Z}")
				+ (cell.NoShadows ? "_noshadows" : "") + (cell.LodAggregate >= 0 ? $"_lod{cell.LodAggregate}" : "")
				+ (cell.Overlay ? "_overlay" : "");
			var path = $"maps/{mapName}/aggregates/{name}";
			var bounds = upload.bounds[cell];
			var model = BuildCellModel( path, cell, meshes, bounds, aggregates );
			if ( model is null ) continue;
			var outline = hasOutline ? BuildCellModel( path + "_outline", cell, edges, bounds, aggregates ) : null;
			var bloom = hasBloom ? BuildCellModel( path + "_bloom", cell, glow, bounds, aggregates ) : null;
			ready.Models.Add( (cell, name, model, outline, bloom) );
		}
		return ready;
	}

	private void AddAggregates( GameObject root, PreparedCells ready )
	{
		_projectionSurfaces.AddRange( ready.Panels );
		var cellRoot = new GameObject( true, "Aggregates" );
		cellRoot.SetParent( root, false );
		foreach ( var (cell, name, model, outline, bloom) in ready.Models )
		{
			_models.Add( model );
			var gameObject = new GameObject( true, name );
			gameObject.SetParent( cellRoot, false );

			var renderer = gameObject.Components.Create<ModelRenderer>();
			renderer.Model = model;
			if ( cell.Overlay )
				gameObject.Components.Create<DeadlockOverlayPass>();

			if ( cell.NoShadows )
				renderer.RenderType = ModelRenderer.ShadowRenderType.Off;

			if ( outline is not null )
			{
				_models.Add( outline );
				AddPassRenderer( gameObject, "NPR Outline", outline, false );
			}
			if ( bloom is not null )
			{
				_models.Add( bloom );
				AddPassRenderer( gameObject, "Bloom Layer", bloom, true );
			}
		}
	}

	private sealed class UploadedCells
	{
		public readonly Dictionary<WorldCell, List<(Mesh Mesh, uint LodMask)>> cells = [];
		public readonly Dictionary<WorldCell, List<(Mesh Mesh, uint LodMask)>> outlines = [];
		public readonly Dictionary<WorldCell, List<(Mesh Mesh, uint LodMask)>> blooms = [];
		public readonly Dictionary<WorldCell, BBox> bounds = [];
		public readonly List<(Vector3 A, Vector3 B, Vector3 C)> Panels = [];
	}

	private async Task<UploadedCells> UploadAggregates( DeadlockMount mount, List<WorldAggregate> aggregates, Func<bool> active )
	{
		var upload = new UploadedCells();
		var timer = System.Diagnostics.Stopwatch.StartNew();
		var failures = new System.Collections.Concurrent.ConcurrentQueue<string>();
		// A few finished aggregates waiting for upload at most: readers wait rather than pile them up in memory.
		using var cancel = new System.Threading.CancellationTokenSource();
		using var results = new System.Collections.Concurrent.BlockingCollection<List<AggregateChunk>>( 1 );

		var reading = System.Threading.Tasks.Task.Run( () =>
		{
			try
			{
				// Mesh slots and translucent draw order must not depend on worker completion order.
				for ( var index = 0; index < aggregates.Count; index++ )
				{
					if ( cancel.IsCancellationRequested ) return;
					var aggregate = aggregates[index];
					try
					{
						var path = aggregate.Model + "_c";
						if ( !mount.FileExists( path ) )
						{
							failures.Enqueue( $"aggregate model '{aggregate.Model}' is missing." );
							continue;
						}

						var importer = new ModelImporter( mount, new CompiledModel( mount.ReadFile( path ) ), aggregate.Model, TextureLevel );
						results.Add( importer.ReadAggregate( aggregate, index ), cancel.Token );
					}
					catch ( OperationCanceledException ) when ( cancel.IsCancellationRequested )
					{
						return;
					}
					catch ( Exception e )
					{
						failures.Enqueue( $"aggregate '{aggregate.Model}' failed: {e.Message}" );
					}
				}
			}
			finally
			{
				results.CompleteAdding();
			}
		} );

		// Meshes are created here, on the main thread, as the readers finish aggregates.
		try
		{
			while ( !results.IsCompleted )
			{
				if ( !results.TryTake( out var chunks, active is null ? -1 : 1 ) )
				{
					if ( active is null ) continue;
					await Task.Delay( 1 );
					if ( !active() ) return null;
					timer.Restart();
					continue;
				}
				foreach ( var chunk in chunks )
				{
					if ( active is not null && timer.ElapsedMilliseconds >= 12 )
					{
						await Task.Delay( 1 );
						if ( !active() ) return null;
						timer.Restart();
					}
					if ( chunk.Indices.Count == 0 )
						continue;

					Mesh mesh;
					try
					{
						mesh = ModelImporter.CreateChunkMesh( mount, chunk, TextureLevel );
					}
					catch ( Exception e )
					{
						// Keep consuming, or the readers would block on a full queue.
						failures.Enqueue( $"geometry with '{chunk.Material}' failed to upload: {e.Message}" );
						continue;
					}

					// Flush decals need their own translucent draw and tight culling bounds,
					// independent of which opaque aggregate finishes decoding first.
					var material = mount.LoadMaterial( chunk.Material, TextureLevel );
					if ( MaterialImporter.IsRoadPaint( chunk.Material ) ||
						string.Equals( material?.Shader?.ResourcePath, MaterialImporter.OverlayShader, StringComparison.OrdinalIgnoreCase ) )
						chunk.Cell = chunk.Cell with { Overlay = true };

					if ( !upload.cells.TryGetValue( chunk.Cell, out var meshes ) )
						upload.cells[chunk.Cell] = meshes = [];

					meshes.Add( (mesh, chunk.LodMask) );
					CollectProjectionSurfaces( chunk, upload.Panels );
					upload.bounds[chunk.Cell] = upload.bounds.TryGetValue( chunk.Cell, out var cellBounds ) ? cellBounds.AddBBox( chunk.Bounds ) : chunk.Bounds;

					// Match the base LOD and vertex streams without uploading the geometry again.
					if ( DeadlockNprOutline.OutlineOf( material ) is not null )
						AddPassMesh( upload.outlines, chunk, mesh );
					if ( DeadlockBloomLayer.BloomOf( material ) is not null )
						AddPassMesh( upload.blooms, chunk, mesh );
				}
			}
		}
		finally
		{
			// Unblock a producer waiting on the single queue slot before disposing it.
			cancel.Cancel();
			if ( active is null ) reading.GetAwaiter().GetResult();
			else await reading;
		}

		foreach ( var failure in failures )
			Log.Warning( $"{mapName}: {failure}" );
		return upload;
	}

	private static void AddPassMesh( Dictionary<WorldCell, List<(Mesh Mesh, uint LodMask)>> pass, AggregateChunk chunk, Mesh mesh )
	{
		if ( !pass.TryGetValue( chunk.Cell, out var meshes ) )
			pass[chunk.Cell] = meshes = [];
		meshes.Add( (mesh, chunk.LodMask) );
	}

	private static void AddPassRenderer( GameObject cell, string name, Model model, bool bloomLayer )
	{
		var passObject = new GameObject( true, name );
		passObject.SetParent( cell, false );

		var renderer = passObject.Components.Create<ModelRenderer>();
		renderer.Model = model;
		passObject.Components.Create<DeadlockAggregatePass>().BloomLayer = bloomLayer;
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;

		if ( bloomLayer )
		{
			renderer.RenderOptions.Game = false;
			renderer.RenderOptions.Bloom = true;
		}
	}

	/// <summary>
	/// A cell's meshes as one model, each on the levels of detail its fragments are in.
	/// </summary>
	private static Model BuildCellModel( string name, WorldCell cell, List<(Mesh Mesh, uint LodMask)> meshes, BBox bounds, List<WorldAggregate> aggregates )
	{
		var builder = Model.Builder.WithName( name );

		// A setup's switch distances apply to the levels its fragments are in.
		if ( cell.LodAggregate >= 0 && aggregates[cell.LodAggregate].LodSetups is [var setup, ..] )
		{
			for ( var lod = 1; lod < setup.SwitchDistances.Length && lod < ModelImporter.MaxLods; lod++ )
				builder.WithLodDistance( lod, setup.SwitchDistances[lod] );
		}

		foreach ( var (mesh, lodMask) in meshes )
		{
			if ( lodMask == 0 )
			{
				builder.AddMesh( mesh );
				continue;
			}

			for ( var lod = 0; lod < ModelImporter.MaxLods; lod++ )
			{
				if ( (lodMask & (1u << lod)) != 0 )
					builder.AddMesh( mesh, lod );
			}
		}

		builder.WithViewBounds( bounds );

		var model = builder.Create();
		if ( model is null || model.IsError )
			return null;

		return model;
	}

	private void AddSceneObject( GameObject root, WorldSceneObject sceneObject, WorldMaterialOverride[] overrides )
	{
		if ( LoadModel( sceneObject.Model ) is not { } model )
		{
			// Some maps place models that didn't ship with the game; say so once per model.
			if ( !string.IsNullOrEmpty( sceneObject.Model ) && _missingModels.Add( sceneObject.Model ) )
				Log.Warning( $"{mapName}: scene object model '{sceneObject.Model}' isn't in the game's content." );

			return;
		}

		var gameObject = new GameObject( true, System.IO.Path.GetFileNameWithoutExtension( sceneObject.Model ) );
		gameObject.SetParent( root, false );
		gameObject.WorldTransform = ToTransform( sceneObject.Transform );

		var renderer = gameObject.Components.Create<ModelRenderer>();
		renderer.Model = model;

		// A zero alpha means no tint was set.
		if ( sceneObject.TintColor is { Length: 4 } tint && tint[3] != 0 )
			renderer.Tint = new Color( tint[0], tint[1], tint[2], tint[3] );

		if ( !string.IsNullOrEmpty( sceneObject.Skin ) )
			renderer.MaterialGroup = sceneObject.Skin;

		if ( (sceneObject.Flags & ObjectTypeFlags.NoShadows) != 0 )
			renderer.RenderType = ModelRenderer.ShadowRenderType.Off;

		if ( sceneObject.LodOverride >= 0 )
			renderer.LodOverride = sceneObject.LodOverride;

		ApplyMaterialOverrides( renderer, sceneObject, overrides );
		ApplyEntityRandom( renderer );

		// Only move dedicated ice meshes. Frames and opaque trim stay in their normal passes.
		if ( sceneObject.Model.Contains( "hideout_winter_frosted_", StringComparison.OrdinalIgnoreCase ) &&
			renderer.Materials.Count > 0 && Enumerable.Range( 0, renderer.Materials.Count ).All( slot =>
				(renderer.MaterialOverride ?? renderer.Materials.GetOverride( slot ) ?? renderer.Materials.GetOriginal( slot ))?.GetVector4( "g_flWindowFrost" ).x > 0 ) )
		{
			var frost = root.GetComponent<DeadlockWindowFrost>() ?? root.Components.Create<DeadlockWindowFrost>();
			frost.Panes.Add( renderer );
			renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		}

		if ( sceneObject.Model == "models/hideout/chimney_smoke_card_a.vmdl" )
			gameObject.Components.Create<DeadlockSmokeCard>();

		if ( sceneObject.Model.EndsWith( "_mt_cosmic_veil.vmdl", StringComparison.OrdinalIgnoreCase ) ||
			sceneObject.Model.EndsWith( "_mt_cosmic_veil_doublesided.vmdl", StringComparison.OrdinalIgnoreCase ) )
		{
			var pass = root.GetComponent<DeadlockVeil>() ?? root.Components.Create<DeadlockVeil>();
			pass.Veils.Add( renderer );
			renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		}

		AddPassComponents( gameObject, model );
	}

	/// <summary>
	/// Deadlock NPR Outline and Deadlock Bloom Layer, for models with materials that outline or bloom by an amount.
	/// </summary>
	private static void AddPassComponents( GameObject gameObject, Model model )
	{
		if ( DeadlockNprOutline.HasOutline( model ) )
			gameObject.Components.Create<DeadlockNprOutline>();

		if ( DeadlockBloomLayer.HasBloom( model ) )
			gameObject.Components.Create<DeadlockBloomLayer>();
	}

	/// <summary>
	/// Gives the object its own copies of the materials whose expressions read $ent_random (sign letters glowing
	/// unevenly), run with a random value of its own: from where it stands, so it's the same every load.
	/// </summary>
	private static void ApplyEntityRandom( ModelRenderer renderer )
	{
		var p = renderer.WorldPosition;
		var wave = MathF.Sin( p.x * 12.9898f + p.y * 78.233f + p.z * 37.719f ) * 43758.5453f;
		var random = wave - MathF.Floor( wave );

		for ( var slot = 0; slot < renderer.Materials.Count; slot++ )
		{
			var material = renderer.Materials.GetOverride( slot ) ?? renderer.Materials.GetOriginal( slot );
			if ( DeadlockMaterialExpressions.HasPerEntity( material ) )
				renderer.Materials.SetOverride( slot, DeadlockMaterialExpressions.ForEntity( material, random ) );
		}
	}

	/// <summary>
	/// Replaces the materials the world node overrides on this object. s&amp;box overrides a model's material
	/// slots, so an overridden draw call's material changes wherever the model uses that material.
	/// </summary>
	private void ApplyMaterialOverrides( ModelRenderer renderer, WorldSceneObject sceneObject, WorldMaterialOverride[] overrides )
	{
		if ( overrides.Length == 0 )
			return;

		if ( overrides.FirstOrDefault( x => x.IsWholeModel ) is { } whole )
		{
			renderer.MaterialOverride = Host.LoadMaterial( whole.Material, TextureLevel );
			return;
		}

		var compiled = new CompiledModel( Host.ReadFile( sceneObject.Model + "_c" ) );

		foreach ( var materialOverride in overrides )
		{
			var mesh = compiled.Meshes.FirstOrDefault( x => x.MeshIndex == materialOverride.SubSceneObject );
			var drawCall = mesh?.DrawCalls.ElementAtOrDefault( (int)materialOverride.DrawCall );
			if ( drawCall is null )
				continue;

			var original = Host.LoadMaterial( drawCall.Material, TextureLevel );
			for ( var slot = 0; slot < renderer.Materials.Count; slot++ )
			{
				if ( renderer.Materials.GetOriginal( slot ) == original )
					renderer.Materials.SetOverride( slot, Host.LoadMaterial( materialOverride.Material, TextureLevel ) );
			}
		}
	}
}
