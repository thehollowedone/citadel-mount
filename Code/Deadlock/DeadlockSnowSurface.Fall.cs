using System;
using Deadlock.Particles.Renderers;

namespace Deadlock;

public sealed partial class DeadlockSnowSurface
{
	// Each near tile has six by six columns. Sample the same exposed surface
	// used for accumulation, independent of how much a footprint has removed.
	private const int MaxFall = (Radius * 2 + 1) * (Radius * 2 + 1) * 36;
	private SceneCustomObject fallObject;
	private DeadlockParticleVertex[] fallData;
	private GpuBuffer<DeadlockParticleVertex> fallBuffer;
	private GpuBuffer<uint> fallIndices;
	private int fallCount;

	private void ReleaseFall()
	{
		fallObject?.Delete();
		fallObject = null;
		fallBuffer?.Dispose();
		fallBuffer = null;
		fallIndices?.Dispose();
		fallIndices = null;
		fallData = null;
		fallCount = 0;
	}

	private void UpdateFall( Vector3 eye, Rotation facing )
	{
		fallCount = 0;
		if ( fallObject != null ) fallObject.RenderingEnabled = false;
		if ( !powder.IsValid() || !float.IsFinite( eye.LengthSquared ) ) return;
		fallData ??= new DeadlockParticleVertex[MaxFall * 5];
		var now = Time.Now;
		for ( int y = At( eye.y ) - Radius; y <= At( eye.y ) + Radius; y++ )
		for ( int x = At( eye.x ) - Radius; x <= At( eye.x ) + Radius; x++ )
		{
			if ( !tiles.TryGetValue( (x,y), out var tile ) || tile.Distant || tile.Count == 0 ) continue;
			for ( int j = 4; j < Grid; j += 12 )
			for ( int i = 4; i < Grid; i += 12 )
			{
				int index = j * Pitch + i;
				if ( tile.Cover[index] <= 0 ) continue;
				var floor = tile.Vertices[index].Position;
				if ( floor.z > eye.z + 384 ) continue;
				uint seed = unchecked( (uint)(x * Grid + i) * 73856093u ^ (uint)(y * Grid + j) * 19349663u );
				seed ^= seed >> 16;
				seed = unchecked( seed * 2654435761u );
				float speed = 42 + (seed & 31);
				float phase = (seed >> 8 & 65535) / 65536f;
				float z = phase * 768 - now * speed;
				z -= 768 * MathF.Floor( (z - eye.z + 384) / 768 );
				float height = z - floor.z;
				if ( height <= 0 ) continue;
				float sway = phase * 37 + now * .83f;
				var pos = new Vector3( floor.x + MathF.Sin( sway ) * 7, floor.y + MathF.Cos( sway * 1.3f ) * 7, z );
				var offset = pos - eye;
				if ( Vector3.Dot( facing.Forward, offset ) <= 2 ) continue;
				float distance = offset.Length;
				float alpha = Math.Clamp( (distance - 12) / 40, 0, 1 ) * Math.Clamp( (840 - distance) / 220, 0, 1 )
					* Math.Clamp( (384 - MathF.Abs( z - eye.z )) / 64, 0, 1 ) * Math.Clamp( height / 12, 0, 1 );
				if ( alpha <= 0 ) continue;
				float size = .65f + (seed >> 24) * .005f;
				var right = facing.Right * size;
				var up = facing.Up * (size * 1.2f);
				int k = fallCount++ * 5;
				var v = new DeadlockParticleVertex { Position = pos, LightingPosition = new Vector4( pos, 1 ), Color = new Vector4( .85f, .93f, 1, alpha ) };
				fallData[k] = v;
				v.Color = new Vector4( .85f, .93f, 1, 0 );
				v.Position = pos + right; fallData[k+1] = v;
				v.Position = pos + up; fallData[k+2] = v;
				v.Position = pos - right; fallData[k+3] = v;
				v.Position = pos - up; fallData[k+4] = v;
			}
		}
		if ( fallCount == 0 ) return;
		if ( fallObject == null )
		{
			var indices = new uint[MaxFall * 12];
			for ( int n = 0; n < MaxFall; n++ )
			for ( int side = 0; side < 4; side++ )
			{
				int k = n * 12 + side * 3;
				indices[k] = (uint)(5*n);
				indices[k+1] = (uint)(5*n + 1 + side);
				indices[k+2] = (uint)(5*n + 1 + (side+1)%4);
			}
			fallBuffer = new( fallData.Length, GpuBuffer.UsageFlags.Vertex, "Falling snow" );
			fallIndices = new( indices.Length, GpuBuffer.UsageFlags.Index, "Snow columns" );
			fallIndices.SetData( indices.AsSpan() );
			var attributes = new RenderAttributes();
			attributes.Set( "LayerCount", 0 );
			attributes.Set( "BlendMode", 0 );
			attributes.Set( "GammaCorrectVertexColors", 0 );
			attributes.Set( "DiffuseAmount", .45f );
			attributes.Set( "SelfIllumAmount", .55f );
			fallObject = new SceneCustomObject( Scene.SceneWorld )
			{
				RenderOverride = _ =>
				{
					if ( Graphics.LayerType == SceneLayerType.Translucent && fallCount > 0 && powder.IsValid() )
						Graphics.Draw( fallBuffer, fallIndices, powder, 0, fallCount * 12, attributes );
				}
			};
			fallObject.Flags.CastShadows = false;
			fallObject.Flags.IsOpaque = false;
			fallObject.Flags.IsTranslucent = true;
		}
		fallBuffer.SetData( fallData.AsSpan( 0, fallCount * 5 ) );
		fallObject.Bounds = new BBox( eye - Vector3.One * 844, eye + Vector3.One * 844 );
		fallObject.RenderingEnabled = true;
	}
}
