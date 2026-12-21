using System;
using Deadlock.Particles.Renderers;
using Sandbox.Npcs;

namespace Deadlock;

public sealed partial class DeadlockSnowSurface
{
	// Camera-local, non-colliding geometry. Keep static samples and change only
	// the vertex colours on tiles with recent footprints. No atlas per map.
	private const int Cell = 4, Grid = 72, Pitch = Grid + 1, TileSize = Grid * Cell, Radius = 3, Horizon = 10;
	private const int FarGrid = 9, FarVertices = (FarGrid + 1) * (FarGrid + 1);
	private readonly Stack<Tile> farPool = [];
	private readonly Dictionary<(int X, int Y), Tile> tiles = [];
	private readonly List<(int X, int Y)> retired = [];
	private readonly List<(int X, int Y)> pending = [];
	private readonly Stack<Tile> reusable = [];
	private readonly uint[] triangles = new uint[Grid * Grid * 6];
	// Shared scratch space for the ray samples of the tile currently being built.
	private const int SampleStep = 4, SamplePitch = Grid / SampleStep + 1;
	private readonly Vector3[] groundNormals = new Vector3[SamplePitch * SamplePitch];
	private (int X, int Y)? previousCenter;
	private float nextTracks;
	private readonly Dictionary<GameObject, (Vector3 Last, float Remaining, bool Left)> strides = [];
	private readonly HashSet<GameObject> walking = [];
	private readonly List<GameObject> stopped = [];
	private Material powder;
	private RenderAttributes parameters;

	private sealed class Tile( bool distant )
	{
		internal readonly DeadlockParticleVertex[] Vertices = new DeadlockParticleVertex[distant ? FarVertices : Pitch * Pitch];
		internal readonly float[] Cover = new float[distant ? FarVertices : Pitch * Pitch];
		// Allocate track storage only on detailed tiles with impressions.
		internal float[] Cleared, Depth;
		internal ushort[] Tracked;
		internal int TrackCount;

		internal void Track( int index, float until, float depth )
		{
			if ( Tracked == null )
			{
				Cleared = new float[Vertices.Length];
				Depth = new float[Vertices.Length];
				Tracked = new ushort[Vertices.Length];
			}
			if ( Cleared[index] == 0 ) Tracked[TrackCount++] = (ushort)index;
			Cleared[index] = until;
			Depth[index] = depth;
		}

		internal void ResetTracks()
		{
			while ( TrackCount > 0 ) Cleared[Tracked[--TrackCount]] = 0;
		}
		internal SceneCustomObject Object;
		internal GpuBuffer<DeadlockParticleVertex> Buffer;
		internal GpuBuffer<uint> Indices;
		internal int Count;
		internal bool Distant => distant;

		internal void Dispose()
		{
			Object?.Delete();
			Buffer?.Dispose();
			Indices?.Dispose();
		}
	}

	private void ReleasePowder()
	{
		ReleaseFall();
		foreach ( var tile in tiles.Values ) tile.Dispose();
		foreach ( var tile in reusable ) tile.Dispose();
		foreach ( var tile in farPool ) tile.Dispose();
		farPool.Clear();
		tiles.Clear();
		strides.Clear();
		walking.Clear();
		stopped.Clear();
		history.Clear();
		reusable.Clear();
		retired.Clear();
		pending.Clear();
		previousCenter = null;
		parameters = null;
		powder = null;
		nextTracks = 0;
	}

	private static int At( float coordinate ) => (int)MathF.Floor( coordinate / TileSize );

	private static bool ContinuousHeight( float a, float b, float c ) =>
		Math.Max( a, Math.Max( b, c ) ) - Math.Min( a, Math.Min( b, c ) ) <= 11;

	private void UpdatePowder()
	{
		if ( !Scene.Camera.IsValid() || (!Outdoor && (!Volume.IsValid() || !Volume.Active || !Volume.IsTrigger)) )
		{
			if ( tiles.Count > 0 ) ReleasePowder();
			return;
		}
		UpdateField( Scene.Camera.WorldPosition );
		if ( Outdoor ) UpdateFall( Scene.Camera.WorldPosition, Scene.Camera.WorldRotation );
		else if ( fallObject != null ) ReleaseFall();
	}

	private void UpdateField( Vector3 eye )
	{
		if ( !float.IsFinite( eye.LengthSquared ) ) return;
		var center = (X: At( eye.x ), Y: At( eye.y ));
		int range = Outdoor ? Horizon : Radius;
		int Ring( (int X, int Y) key ) => Math.Max( Math.Abs( key.X - center.X ), Math.Abs( key.Y - center.Y ) );
		if ( previousCenter != center )
		{
			previousCenter = center;
			retired.Clear();
			foreach ( var key in tiles.Keys )
				if ( Ring( key ) > range ) retired.Add( key );
			foreach ( var key in retired )
			{
				var tile = tiles[key];
				if ( tile.Object != null ) tile.Object.RenderingEnabled = false;
				tiles.Remove( key );
				(tile.Distant ? farPool : reusable).Push( tile );
			}
			pending.Clear();
			int detailed = 0;
			foreach ( var tile in tiles.Values )
				if ( !tile.Distant ) detailed++;
			for ( int ring = range; ring >= 0; ring-- )
			for ( int y = -ring; y <= ring; y++ )
			for ( int x = -ring; x <= ring; x++ )
			{
				if ( Math.Max( Math.Abs( x ), Math.Abs( y ) ) != ring ) continue;
				var key = (center.X + x, center.Y + y);
				if ( !tiles.TryGetValue( key, out var current ) || current.Distant != (ring > Radius) ) pending.Add( key );
			}
			// Fast camera movement can repeatedly interrupt the upgrade queue.
			// Free excess fine meshes before allocating more of them.
			if ( detailed > 63 )
			{
				retired.Clear();
				foreach ( var key in tiles.Keys )
					if ( !tiles[key].Distant && Ring( key ) > Radius ) retired.Add( key );
				foreach ( var key in retired )
				{
					pending.Remove( key );
					pending.Add( key );
				}
			}
		}

		// One detailed patch or three distant patches per frame.
		for ( int budget = 0; budget < 3 && pending.Count > 0; budget++ )
		{
			var key = pending[^1];
			pending.RemoveAt( pending.Count - 1 );
			bool distant = Ring( key ) > Radius;
			var pool = distant ? farPool : reusable;
			var tile = pool.Count > 0 ? pool.Pop() : new Tile( distant );
			// Keep the old surface visible until its replacement is ready. Removing
			// a whole ring first left bare strips whenever the camera crossed a tile.
			BuildTile( key.X, key.Y, tile );
			if ( tiles.TryGetValue( key, out var old ) )
			{
				if ( old.Object != null ) old.Object.RenderingEnabled = false;
				(old.Distant ? farPool : reusable).Push( old );
			}
			tiles[key] = tile;
			if ( !distant ) break;
		}
		if ( Time.Now < nextTracks ) return;
		nextTracks = Time.Now + .05f;
		walking.Clear();
		foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
			if ( pc.Active && pc.IsOnGround && pc.Body.IsValid() && !pc.Body.Tags.Has( "noclip" ) )
				Footprints( pc.GameObject );
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
			if ( hero.Active && !hero.KnockedOut && hero.Controller.IsValid() && hero.Controller.IsOnGround )
				Footprints( hero.GameObject );
		foreach ( var npc in Scene.GetAllComponents<BaseNpc>() )
			if ( npc.Active && npc.Health > 0 ) Footprints( npc.GameObject );
		stopped.Clear();
		foreach ( var pawn in strides.Keys )
			if ( !walking.Contains( pawn ) ) stopped.Add( pawn );
		foreach ( var pawn in stopped ) strides.Remove( pawn );
		foreach ( var body in Scene.GetAllComponents<Rigidbody>() )
		{
			if ( !body.Active || !body.MotionEnabled || body.Sleeping || body.Tags.Has( "noclip" ) ||
				!tiles.ContainsKey( (At( body.WorldPosition.x ), At( body.WorldPosition.y )) ) ||
				body.GetComponentInParent<PlayerController>().IsValid() || body.GetComponentInParent<BaseNpc>().IsValid() ||
				body.GetComponent<Collider>() is not { Active: true, IsTrigger: false } collider ) continue;
			// Suspension holds the chassis above the ground. Clear the two
			// wheel tracks instead of erasing snow under the whole car.
			if ( body.GetComponent<MountedVehicleRig>() is { Active: true } car )
			{
				for ( int axle = -1; axle <= 1; axle += 2 )
				for ( int side = -1; side <= 1; side += 2 )
					Stamp( car.WorldTransform.PointToWorld( new Vector3( axle * car.HalfWheelbase, side * car.HalfTrack, 0 ) ), 18 );
				continue;
			}
			var size = collider.LocalBounds.Size * collider.WorldScale;
			// FindClosestPoint can report the centre for a rolling sphere.
			// Its world-space support point is directly below the centre.
			var bottom = collider is SphereCollider sphere
				? sphere.WorldTransform.PointToWorld( sphere.Center ) + Vector3.Down * (MathF.Abs( size.z ) * .5f)
				: collider.FindClosestPoint( body.WorldPosition + Vector3.Down * 256 );
			Stamp( bottom, Math.Clamp( Math.Max( size.x, size.y ) * .5f, 15, 64 ) );
		}
		foreach ( var tile in tiles.Values )
		{
			if ( tile.Count == 0 || tile.TrackCount == 0 ) continue;
			bool dirty = false;
			for ( int slot = tile.TrackCount - 1; slot >= 0; --slot )
			{
				int i = tile.Tracked[slot];
				float amount = 1 - Removed( tile.Cleared[i], tile.Depth[i], Time.Now );
				if ( amount >= 1 )
				{
					tile.Cleared[i] = 0;
					tile.Tracked[slot] = tile.Tracked[--tile.TrackCount];
				}
				float alpha = tile.Cover[i] * amount;
				if ( tile.Vertices[i].Color.w == alpha ) continue;
				tile.Vertices[i].Color.w = alpha;
				dirty = true;
			}
			if ( dirty ) tile.Buffer.SetData( tile.Vertices.AsSpan() );
		}
	}

	private bool OnPowder( Vector3 feet )
	{
		int x = At( feet.x ), y = At( feet.y );
		if ( !tiles.TryGetValue( (x,y), out var tile ) || tile.Distant || tile.Count == 0 ) return false;
		int col = Math.Clamp( (int)MathF.Round( (feet.x - x * TileSize) / Cell ), 0, Grid );
		int row = Math.Clamp( (int)MathF.Round( (feet.y - y * TileSize) / Cell ), 0, Grid );
		int index = row * Pitch + col;
		return tile.Cover[index] > 0 && MathF.Abs( tile.Vertices[index].Position.z - feet.z ) <= 10;
	}

	private void Footprints( GameObject pawn )
	{
		var feet = pawn.WorldPosition;
		if ( !OnPowder( feet ) || !walking.Add( pawn ) ) return;
		if ( !strides.TryGetValue( pawn, out var stride ) || stride.Last.DistanceSquared( feet ) > 128 * 128 )
		{
			Stamp( feet, 13 );
			strides[pawn] = (feet, 17, true);
			return;
		}
		var delta = feet - stride.Last;
		var distance = delta.WithZ( 0 ).Length;
		if ( distance < .1f ) return;
		var forward = delta.WithZ( 0 ) / distance;
		var side = new Vector3( -forward.y, forward.x, 0 );
		float step = stride.Remaining;
		for ( ; step <= distance; step += 26 )
		{
			var heel = stride.Last + delta * (step / distance) + side * (stride.Left ? 5 : -5);
			Stamp( heel, 7 );
			Stamp( heel + forward * 6, 8 );
			stride.Left = !stride.Left;
		}
		strides[pawn] = (feet, step - distance, stride.Left);
	}

	internal void Carve( Vector3 point, float radius, SnowCarver profile, float angle )
	{
		if ( tiles.Count == 0 || radius is not (> 0 and <= 512) || !float.IsFinite( angle ) ||
			profile.Depth is not (> 0 and <= 1) ) return;
		Stamp( point, radius, profile, angle );
	}

	// Procedural masks for the mounted stencil families. A partial impression
	// cannot fill in an existing deeper track.
	private static float Mask( string stencil, Vector3 delta, float radius, float angle )
	{
		float d = MathF.Sqrt( delta.x * delta.x + delta.y * delta.y ) / radius;
		if ( stencil == "materials/dev/snow/snow_round.vtex" ) return Math.Clamp( (1 - d) * 5, 0, 1 );
		if ( stencil == "materials/dev/snow/snow_impact_soft.vtex" ) return 1 - d * d * (3 - 2 * d);
		float a = MathF.Atan2( delta.y, delta.x ) - angle;
		float edge = stencil switch
		{
			"materials/dev/snow/snow_star.vtex" => .73f + .27f * MathF.Cos( 5 * a ),
			"materials/dev/snow/snow_impact_cone.vtex" => Math.Clamp( 2 * MathF.Cos( a ) - 1, 0, 1 ),
			"materials/dev/snow/snow_impact_viper.vtex" => .75f + .25f * MathF.Cos( 2 * a ),
			_ => .86f + .08f * MathF.Cos( 7 * a ) + .06f * MathF.Cos( 13 * a )
		};
		return Math.Clamp( (edge - d) * 4, 0, 1 );
	}

	private void Stamp( Vector3 point, float radius, SnowCarver profile = null, float angle = 0 )
	{
		if ( !float.IsFinite( point.LengthSquared ) ) return;
		for ( int y = At( point.y - radius ); y <= At( point.y + radius ); y++ )
		for ( int x = At( point.x - radius ); x <= At( point.x + radius ); x++ )
		{
			if ( !tiles.TryGetValue( (x,y), out var tile ) || tile.Distant || tile.Count == 0 ) continue;
			int left = Math.Max( 0, (int)MathF.Floor( (point.x - radius - x * TileSize) / Cell ) );
			int top = Math.Max( 0, (int)MathF.Floor( (point.y - radius - y * TileSize) / Cell ) );
			int right = Math.Min( Grid, (int)MathF.Ceiling( (point.x + radius - x * TileSize) / Cell ) );
			int bottom = Math.Min( Grid, (int)MathF.Ceiling( (point.y + radius - y * TileSize) / Cell ) );
			for ( int row = top; row <= bottom; row++ )
			for ( int col = left; col <= right; col++ )
			{
				int index = row * Pitch + col;
				if ( tile.Cover[index] <= 0 ) continue;
				var delta = point - tile.Vertices[index].Position;
				if ( MathF.Abs( delta.z ) > 10 || delta.WithZ( 0 ).LengthSquared > radius * radius ) continue;
				float depth = profile == null ? Math.Clamp( (radius - delta.WithZ( 0 ).Length) / (radius * .44f), 0, 1 ) : profile.Depth * Mask( profile.Stencil, delta, radius, angle );
				if ( depth <= 0 || (tile.Cleared != null && depth < Removed( tile.Cleared[index], tile.Depth[index], Time.Now )) ) continue;
				float until = Time.Now + RefillDelay + RefillTime;
				tile.Track( index, until, depth );
				Remember( x * Grid + col, y * Grid + row, tile.Vertices[index].Position.z, until, depth, Time.Now );
			}
		}
	}

	// Anchor drift variations to the ground so adjacent and revisited tiles
	// agree at shared corners, without repeating bands on long streets.
	private static float Drift( float x, float y )
	{
		static float Sample( int i, int j )
		{
			uint h = unchecked( (uint)i * 73856093u ^ (uint)j * 19349663u );
			h = unchecked( (h ^ (h >> 16)) * 0x7feb352du );
			return (h & 65535u) / 65535f;
		}
		int a = (int)MathF.Floor( x ), b = (int)MathF.Floor( y );
		float u = x - a, v = y - b;
		u *= u * (3 - 2 * u);
		v *= v * (3 - 2 * v);
		return float.Lerp( float.Lerp( Sample( a, b ), Sample( a + 1, b ), u ),
			float.Lerp( Sample( a, b + 1 ), Sample( a + 1, b + 1 ), u ), v );
	}

	private static readonly string[] Excluded = ["trigger", "playerclip", "npcclip", "sky", "player", "npc"];

	/// <summary>
	/// How much of the layer survives where the brush ends: full in the middle, nothing at the
	/// volume's sides, so the snow thins into the ground it sits on.
	/// </summary>
	private float Rim( Vector3 at )
	{
		if ( !Volume.IsValid() ) return 1;
		var bounds = Volume.LocalBounds;
		var center = Volume.WorldTransform.PointToWorld( bounds.Center );
		float edge = MathF.Min( bounds.Size.x * .5f - MathF.Abs( at.x - center.x ),
			bounds.Size.y * .5f - MathF.Abs( at.y - center.y ) );
		return Math.Clamp( edge / 320f, 0, 1 );
	}

	private void BuildTile( int x, int y, Tile tile )
	{
		tile.Count = 0;
		tile.ResetTracks();
		Array.Clear( tile.Cover );
		float top = WorldPosition.z + 3200;
		float bottom = WorldPosition.z - 1000;
		if ( !Outdoor )
		{
			var bounds = Volume.LocalBounds;
			var center = Volume.WorldTransform.PointToWorld( bounds.Center );
			if ( MathF.Abs( center.x - (x + .5f) * TileSize ) > bounds.Size.Length + TileSize ||
				MathF.Abs( center.y - (y + .5f) * TileSize ) > bounds.Size.Length + TileSize ) return;
			top = center.z + bounds.Size.z * .5f;
			bottom = center.z - bounds.Size.z * .5f - 8;
		}
		float low = float.MaxValue, high = float.MinValue;
		int cells = tile.Distant ? FarGrid : Grid, pitch = cells + 1;
		int spacing = TileSize / cells, step = tile.Distant ? 1 : SampleStep;
		int samplePitch = cells / step + 1;
		for ( int row = 0; row <= cells; row += step )
		for ( int col = 0; col <= cells; col += step )
		{
			int index = row * pitch + col;
			var start = new Vector3( x * TileSize + col * spacing, y * TileSize + row * spacing, top );
			var trace = Scene.Trace.Ray( start, start.WithZ( bottom ) ).IgnoreDynamic().IgnoreKeyframed().WithoutTags( Excluded );
			var hit = (Outdoor ? trace.WithTag( "dlterrain" ) : trace).Run();
			if ( !hit.Hit || hit.StartedSolid || hit.Normal.z < .8f ) continue;
			var at = hit.EndPosition + Vector3.Up * .65f;
			if ( !Outdoor && Volume.FindClosestPoint( at ).DistanceSquared( at ) > 4 ) continue;
			low = Math.Min( low, at.z );
			high = Math.Max( high, at.z );
			tile.Cover[index] = 1;
			tile.Vertices[index].Position = at;
			groundNormals[row / step * samplePitch + col / step] = hit.Normal;
		}
		if ( low > high ) return;
		// Subdivide the static samples for footprints without extra physics queries.
		for ( int row = 0; row <= cells; row++ )
		for ( int col = 0; col <= cells; col++ )
		{
			int index = row * pitch + col;
			var at = tile.Vertices[index].Position;
			if ( row % step != 0 || col % step != 0 )
			{
				int a = (row - row % step) * pitch + col - col % step;
				int b = a + (col % step == 0 ? 0 : step);
				int c = a + (row % step == 0 ? 0 : step * pitch);
				int d = c + b - a;
				if ( tile.Cover[a] == 0 || tile.Cover[b] == 0 || tile.Cover[c] == 0 || tile.Cover[d] == 0 ) continue;
				float za = tile.Vertices[a].Position.z, zb = tile.Vertices[b].Position.z;
				float zc = tile.Vertices[c].Position.z, zd = tile.Vertices[d].Position.z;
				if ( Math.Max( Math.Max( za, zb ), Math.Max( zc, zd ) ) - Math.Min( Math.Min( za, zb ), Math.Min( zc, zd ) ) > 11 &&
					(!SameSlope( a, b ) || !SameSlope( a, c ) || !SameSlope( b, d ) || !SameSlope( c, d )) ) continue;
				float f = (col % step) / (float)step;
				at = new Vector3( x * TileSize + col * spacing, y * TileSize + row * spacing,
					float.Lerp( float.Lerp( za, zb, f ), float.Lerp( zc, zd, f ), (row % step) / (float)step ) );
			}
			else if ( tile.Cover[index] == 0 ) continue;
			float patch = .65f * Drift( at.x / 134, at.y / 134 ) + .35f * Drift( at.x / 36, at.y / 36 );
			float grain = Drift( at.x / 7, at.y / 7 ) - .5f;
			float cover = (Outdoor ? .48f : .32f) + patch * .32f + grain * .12f;
			// The brush stops where its volume does; thin the layer out over the last stretch
			// so the snow ends in its own edge instead of a straight cut.
			if ( !Outdoor ) cover *= Rim( at );
			tile.Cover[index] = cover;
			int gx = x * Grid + col, gy = y * Grid + row;
			if ( !tile.Distant && Recall( gx, gy, at.z, Time.Now, out var until, out var depth ) )
			{
				tile.Track( index, until, depth );
				cover *= 1 - Removed( until, depth, Time.Now );
			}
			// The grain carries into the colour: a flat white reads as paper, granular snow
			// catches the map's light unevenly across its own 4 unit cells. Steep ground holds
			// less of it, the way snow thins on a drift's flank.
			int sample = Math.Clamp( (row + step / 2) / step * samplePitch + (col + step / 2) / step, 0, groundNormals.Length - 1 );
			float slope = groundNormals[sample].z;
			float tone = (.95f + .1f * Drift( at.x / 11, at.y / 11 )) * (.86f + .14f * slope);
			tile.Vertices[index] = new DeadlockParticleVertex
			{
				Position = at, LightingPosition = new Vector4( at + Vector3.Up * 8, 1 ),
				Color = new Vector4( .82f * tone, .89f * tone, tone, cover )
			};
		}
		for ( int row = 0; row < cells; row++ )
		for ( int col = 0; col < cells; col++ )
		{
			int a = row * pitch + col;
			Triangle( a, a + 1, a + pitch + 1 );
			Triangle( a, a + pitch + 1, a + pitch );
		}
		if ( tile.Count == 0 ) return;
		if ( parameters == null )
		{
			powder = Material.FromShader( ParticleFunctionRenderer.ShaderPath );
			parameters = new RenderAttributes();
			parameters.Set( "LayerCount", 0 );
			parameters.Set( "SnowRange", (float)(TileSize * (Outdoor ? Horizon : Radius)) );
			parameters.Set( "GammaCorrectVertexColors", 0 );
			parameters.Set( "BlendMode", 0 );
			parameters.Set( "DiffuseAmount", 1f );
			parameters.Set( "SelfIllumAmount", .035f );
		}
		if ( tile.Object == null )
		{
			tile.Buffer = new GpuBuffer<DeadlockParticleVertex>( tile.Vertices.Length, GpuBuffer.UsageFlags.Vertex, "Snow surface" );
			tile.Indices = new GpuBuffer<uint>( cells * cells * 6, GpuBuffer.UsageFlags.Index, "Snow terrain" );
			tile.Object = new SceneCustomObject( Scene.SceneWorld )
			{
				RenderOverride = _ =>
				{
					if ( Graphics.LayerType == SceneLayerType.Translucent && tile.Count > 0 && powder.IsValid() )
						Graphics.Draw( tile.Buffer, tile.Indices, powder, 0, tile.Count, parameters );
				}
			};
			tile.Object.Flags.CastShadows = false;
			tile.Object.Flags.IsOpaque = false;
			tile.Object.Flags.IsTranslucent = true;
		}
		tile.Buffer.SetData( tile.Vertices.AsSpan() );
		tile.Indices.SetData( triangles.AsSpan( 0, tile.Count ) );
		tile.Object.Bounds = new BBox( new Vector3( x * TileSize, y * TileSize, low - 1 ),
			new Vector3( (x + 1) * TileSize, (y + 1) * TileSize, high + 1 ) );
		tile.Object.RenderingEnabled = true;

		// A long sample interval can span a large rise on a continuous ramp.
		// Both endpoint planes must agree, so a parallel roof cannot bridge to the street.
		bool SameSlope( int a, int b )
		{
			if ( a == b ) return true;
			int Sample( int i ) => i / pitch / step * samplePitch + i % pitch / step;
			var delta = tile.Vertices[b].Position - tile.Vertices[a].Position;
			return MathF.Abs( Vector3.Dot( groundNormals[Sample( a )], delta ) ) <= 1f &&
				MathF.Abs( Vector3.Dot( groundNormals[Sample( b )], delta ) ) <= 1f;
		}

		void Triangle( int a, int b, int c )
		{
			if ( tile.Cover[a] <= 0 || tile.Cover[b] <= 0 || tile.Cover[c] <= 0 ) return;
			float za = tile.Vertices[a].Position.z, zb = tile.Vertices[b].Position.z, zc = tile.Vertices[c].Position.z;
			if ( !ContinuousHeight( za, zb, zc ) &&
				(!tile.Distant || !SameSlope( a, b ) || !SameSlope( b, c ) || !SameSlope( c, a )) ) return;
			triangles[tile.Count++] = (uint)a;
			triangles[tile.Count++] = (uint)b;
			triangles[tile.Count++] = (uint)c;
		}
	}
}
