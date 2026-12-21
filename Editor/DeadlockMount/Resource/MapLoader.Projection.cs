using Deadlock;
using System;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	// The Watch canvas is merged into the world mesh. It has no named entity to trace
	// and the dynamic projector has no atlas shadow in the map's lighting data.
	private readonly List<(Vector3 A, Vector3 B, Vector3 C)> _projectionSurfaces = [];

	private void CollectProjectionSurfaces( AggregateChunk chunk, List<(Vector3 A, Vector3 B, Vector3 C)> panels )
	{
		if ( !mapName.Equals( "dl_hideout", StringComparison.OrdinalIgnoreCase ) ||
			!string.Equals( chunk.Material, "models/hideout/materials/hideout_vertex_color.vmat", StringComparison.OrdinalIgnoreCase ) )
			return;

		// Keep only broad, upright panels. Discard the frame, trim and tripod.
		for ( var i = 0; i + 2 < chunk.Indices.Count; i += 3 )
		{
			var a = chunk.Vertices[chunk.Indices[i]].Position;
			var b = chunk.Vertices[chunk.Indices[i + 1]].Position;
			var c = chunk.Vertices[chunk.Indices[i + 2]].Position;
			var normal = Vector3.Cross( b - a, c - a );
			if ( normal.Length > 1024 && MathF.Abs( normal.Normal.z ) < 0.1f )
				panels.Add( (a, b, c) );
		}
	}

	private DeadlockBarnLight ConfigureProjection( MapEntity entity, GameObject source, DeadlockBarnLight face )
	{
		var path = entity.GetString( "lightcookie" );
		var size = ReadVector( entity, "size_params", 0 );
		if ( size.x <= 0 || size.y <= 0 || size.z <= 0 )
			return face;

		// The native spot lights fog and Sandbox props. Use the wider half-angle
		// for its square cookie. The mounted materials use the exact off-axis frustum.
		if ( source.Components.Get<SpotLight>() is { } spot && Host.LoadTexture( path ) is { IsValid: true } texture )
		{
			spot.Cookie = texture;
			spot.ConeOuter = MathF.Atan( MathF.Max( size.x, size.y ) * size.z ) * (180f / MathF.PI);
			spot.ConeInner = spot.ConeOuter;
		}

		if ( face.ShadowRect.z > 0 || entity.GetInt( "castshadows", 1 ) == 0 ||
			!path.Equals( "materials/effects/lightcookies/hideout_projector_watch_00.vtex", StringComparison.OrdinalIgnoreCase ) )
			return face;

		var transform = ReadTransform( entity );
		var origin = transform.Position;
		var forward = transform.Rotation.Forward;
		var nearest = entity.GetFloat( "range", 512 );
		var axis = Vector3.Zero;
		foreach ( var (a, b, c) in _projectionSurfaces )
		{
			var n = Vector3.Cross( b - a, c - a ).Normal;
			var cosine = Vector3.Dot( n, forward );
			if ( MathF.Abs( cosine ) < 0.9f )
				continue;

			var t = Vector3.Dot( a - origin, n ) / cosine;
			if ( t <= 0 || t >= nearest )
				continue;

			var hit = origin + forward * t;
			if ( Vector3.Dot( n, Vector3.Cross( b - a, hit - a ) ) < 0 ||
				Vector3.Dot( n, Vector3.Cross( c - b, hit - b ) ) < 0 ||
				Vector3.Dot( n, Vector3.Cross( a - c, hit - c ) ) < 0 )
				continue;

			axis = cosine > 0 ? n : -n;
			nearest = t;
		}

		// Shorten the depth axis of the compiled influence box. Keep its two
		// lateral planes and the optical projection unchanged. Allow one unit
		// of depth bias for the canvas backing. Keep the original if unmatched.
		if ( MathF.Abs( Vector3.Dot( axis, ((Vector3)face.Illumination1).Normal ) ) > 0.99f )
		{
			var span = nearest * Vector3.Dot( axis, forward ) + 1f;
			var row = axis * (2f / span);
			face.Illumination1 = new Vector4( row, -Vector3.Dot( row, origin ) - 1f );

			if ( source.Components.Get<SpotLight>() is { FogMode: Light.FogInfluence.Enabled } lamp && lamp.FogStrength > 0 )
			{
				var shaft = source.Components.Create<DeadlockProjectorShaft>( false );
				shaft.Distance = nearest;
				shaft.Radius = nearest * MathF.Min( size.x, size.y ) * size.z;
				shaft.Enabled = true;
			}
		}

		return face;
	}
}
