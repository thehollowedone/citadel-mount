using System;
using System.Runtime.InteropServices;

namespace Deadlock.Particles.Renderers;

using Vec = System.Numerics.Vector3;

/// <summary>Midtown's endgame wax drips. Nearby drops share a surface and the mounted opaque wax material.</summary>
internal sealed class RenderBlobs : ParticleFunctionRenderer
{
	private const string Wax = "models/props_endgame/amber_hand_candles/materials/amber_hand_wax_drip.vmat";
	private readonly Material _wax;
	private readonly INumberProvider _width, _cutoff, _radius;
	private readonly BlobSurface _surface = new();
	private GpuBuffer<BlobSurface.Vertex> _vertices;
	private GpuBuffer<uint> _indices;

	public static RenderBlobs TryCreate( ParticleDefinitionParser parse )
	{
		// Other blob materials include translucent and refractive effects that need a different pass.
		if ( !string.Equals( parse.Data.GetStringProperty( "m_hMaterial" )?.Replace( '\\', '/' ), Wax, StringComparison.OrdinalIgnoreCase ) )
			return null;
		var material = Sandbox.Material.Load( DeadlockMounts.Path( Wax ) );
		return material.IsValid() && material.Shader?.ResourcePath is "shaders/deadlock/pbr.shader" or "shaders/deadlock_pbr.shader" or "shaders/deadlock_hero.shader"
			? new RenderBlobs( parse, material ) : null;
	}

	private RenderBlobs( ParticleDefinitionParser parse, Material wax ) : base( parse )
	{
		_wax = wax;
		Pass = ParticleRenderPass.Opaque;
		_width = parse.NumberProvider( "m_cubeWidth", new LiteralNumberProvider( 1 ) );
		_cutoff = parse.NumberProvider( "m_cutoffRadius", new LiteralNumberProvider( 6 ) );
		_radius = parse.NumberProvider( "m_renderRadius", new LiteralNumberProvider( 1 ) );
	}

	public override void Act( ParticleCollection particles, ParticleSystemState state )
	{
		_surface.Clear();
		if ( particles.Count == 0 || Application.IsDedicatedServer )
			return;

		var origin = state.GetControlPoint( 0 ).Position;
		foreach ( ref var particle in particles.Current )
		{
			if ( particle.Alpha > 0 )
				_surface.Add( particle.Position - origin, particle.Radius * _radius.NextNumber( ref particle, state ),
					_cutoff.NextNumber( ref particle, state ) );
		}

		_surface.Build( origin, _width.NextNumber( state ) );
		if ( _surface.IndexCount == 0 )
			return;

		_vertices ??= new( _surface.Vertices.Length, GpuBuffer.UsageFlags.Vertex, "Deadlock wax vertices" );
		_indices ??= new( _surface.Indices.Length, GpuBuffer.UsageFlags.Index, "Deadlock wax indices" );
		_vertices.SetData( _surface.Vertices.AsSpan( 0, _surface.VertexCount ) );
		_indices.SetData( _surface.Indices.AsSpan( 0, _surface.IndexCount ) );
	}

	public override void Draw( ParticleCollection particles, ParticleSystemState state, in ParticleView view )
	{
		if ( _surface.IndexCount > 0 )
			Graphics.Draw( _vertices, _indices, _wax, 0, _surface.IndexCount, Attributes );
	}

	public override void Hide() => _surface.Clear();

	public override void Dispose()
	{
		Hide();
		_vertices?.Dispose();
		_indices?.Dispose();
		_vertices = null;
		_indices = null;
		base.Dispose();
	}
}

/// <summary>Surface nets on a small grid aligned to control point zero. One vertex per cell cut by the wax.</summary>
internal sealed class BlobSurface
{
	private const int Side = 28;
	private const int Plane = Side * Side;
	private readonly float[] _field = new float[Plane * Side];
	private readonly int[] _cells = new int[Plane * Side];
	private readonly Drop[] _drops = new Drop[32];
	private int _count;

	// deadlock_vertexinput.hlsl expects an octahedral normal, vertex colour, tint, and the no-lightmap sentinel.
	[StructLayout( LayoutKind.Sequential )]
	public struct Vertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.TexCoord( 6 )] public uint TangentFrame;
		[VertexLayout.TexCoord( 0 )] public Vector2 UV;
		[VertexLayout.TexCoord( 1 )] public Vector2 UV2;
		[VertexLayout.Color( 0 )] public Color32 Color;
		[VertexLayout.Color( 1 )] public Color32 Tint;
		[VertexLayout.TexCoord( 3 )] public uint Lightmap;
		[VertexLayout.Color( 2 )] public Color32 Blend;
	}

	public readonly Vertex[] Vertices = new Vertex[4096];
	public readonly uint[] Indices = new uint[24576];
	public int VertexCount { get; private set; }
	public int IndexCount { get; private set; }

	private readonly record struct Drop( Vec Center, float Radius, float CutoffSquared, float Weight );

	public void Clear() => _count = VertexCount = IndexCount = 0;

	public void Add( Vec center, float radius, float cutoff )
	{
		if ( _count >= _drops.Length || !(center.LengthSquared() <= 256 * 256) ||
			!float.IsFinite( radius ) || radius <= 0 || !float.IsFinite( cutoff ) || cutoff < 0.1f )
			return;

		cutoff = MathF.Min( cutoff, 16 );
		radius = MathF.Min( radius, 0.9f * cutoff );
		// Shift the inverse-square field to zero at the cutoff. A single drop crosses 1 at its radius.
		var c2 = cutoff * cutoff;
		var r2 = radius * radius;
		_drops[_count++] = new( center, radius, c2, r2 * c2 / (c2 - r2) );
	}

	public void Build( Vec origin, float width )
	{
		VertexCount = IndexCount = 0;
		if ( _count == 0 || !float.IsFinite( width ) || !float.IsFinite( origin.LengthSquared() ) )
			return;

		var min = new Vec( float.PositiveInfinity );
		var max = new Vec( float.NegativeInfinity );
		var largest = 0f;
		var reach = MathF.Sqrt( _count );
		foreach ( var drop in _drops.AsSpan( 0, _count ) )
		{
			// Beyond radius * sqrt(count) every contribution is below 1/count.
			var extent = new Vec( MathF.Min( MathF.Sqrt( drop.CutoffSquared ), reach * drop.Radius ) );
			largest = MathF.Max( largest, drop.Radius );
			min = Vec.Min( min, drop.Center - extent );
			max = Vec.Max( max, drop.Center + extent );
		}

		// Resolve small drops as they grow. For separated drops, fit the grid with an empty border.
		var size = max - min;
		width = MathF.Min( width, largest * 0.75f );
		width = MathF.Max( Math.Clamp( width, 0.25f, 4 ), MathF.Max( size.X, MathF.Max( size.Y, size.Z ) ) / (Side - 4) );
		var lower = min / width;
		var start = (new Vec( MathF.Floor( lower.X ), MathF.Floor( lower.Y ), MathF.Floor( lower.Z ) ) - Vec.One) * width;
		var upper = (max - start) / width;
		var end = Vec.Min( new Vec( MathF.Ceiling( upper.X ), MathF.Ceiling( upper.Y ), MathF.Ceiling( upper.Z ) ) + Vec.One, new Vec( Side - 1 ) );
		for ( var z = 0; z <= end.Z; z++ )
		for ( var y = 0; y <= end.Y; y++ )
		for ( var x = 0; x <= end.X; x++ )
		{
			var point = start + new Vec( x, y, z ) * width;
			var value = -1f;
			foreach ( var drop in _drops.AsSpan( 0, _count ) )
			{
				var d2 = Vec.DistanceSquared( point, drop.Center );
				if ( d2 < drop.CutoffSquared )
					value += drop.Weight * (1 / MathF.Max( d2, 0.0001f ) - 1 / drop.CutoffSquared);
			}
			_field[x + y * Side + z * Plane] = value;
		}

		for ( var z = 0; z < end.Z; z++ )
		for ( var y = 0; y < end.Y; y++ )
		for ( var x = 0; x < end.X; x++ )
		{
			var i = x + y * Side + z * Plane;
			var inside = _field[i] >= 0;
			if ( (_field[i + 1] >= 0) == inside && (_field[i + Side] >= 0) == inside && (_field[i + Side + 1] >= 0) == inside &&
				(_field[i + Plane] >= 0) == inside && (_field[i + Plane + 1] >= 0) == inside &&
				(_field[i + Plane + Side] >= 0) == inside && (_field[i + Plane + Side + 1] >= 0) == inside )
				continue;

			// The plate normally has four or five live drops. Drop the frame instead of drawing a partial mesh.
			if ( VertexCount == Vertices.Length || IndexCount + 18 > Indices.Length )
			{
				VertexCount = IndexCount = 0;
				return;
			}
			var local = start + (new Vec( x, y, z ) + CrossingAverage( i )) * width;
			_cells[i] = VertexCount;
			Vertices[VertexCount++] = MakeVertex( local, origin );

			// Each crossing edge is shared by four cells. Its other three cells precede this one in traversal.
			if ( (_field[i + 1] >= 0) != inside && y > 0 && z > 0 )
				Quad( i, Side, Plane, inside );
			if ( (_field[i + Side] >= 0) != inside && z > 0 && x > 0 )
				Quad( i, Plane, 1, inside );
			if ( (_field[i + Plane] >= 0) != inside && x > 0 && y > 0 )
				Quad( i, 1, Side, inside );
		}
	}

	private Vec CrossingAverage( int cell )
	{
		var sum = Vec.Zero;
		var count = 0;
		for ( var a = 0; a <= 1; a++ )
		for ( var b = 0; b <= 1; b++ )
		{
			Cross( cell + a * Side + b * Plane, 1, new Vec( 0, a, b ), Vec.UnitX );
			Cross( cell + a * Plane + b, Side, new Vec( b, 0, a ), Vec.UnitY );
			Cross( cell + a + b * Side, Plane, new Vec( a, b, 0 ), Vec.UnitZ );
		}
		return sum / count;

		void Cross( int i, int stride, Vec corner, Vec axis )
		{
			var from = _field[i];
			var to = _field[i + stride];
			if ( (from >= 0) == (to >= 0) )
				return;
			sum += corner + axis * (from / (from - to));
			count++;
		}
	}

	private void Quad( int i, int a, int b, bool inside )
	{
		if ( !inside )
			(a, b) = (b, a);
		Indices[IndexCount++] = (uint)_cells[i];
		Indices[IndexCount++] = (uint)_cells[i - a];
		Indices[IndexCount++] = (uint)_cells[i - a - b];
		Indices[IndexCount++] = (uint)_cells[i];
		Indices[IndexCount++] = (uint)_cells[i - a - b];
		Indices[IndexCount++] = (uint)_cells[i - b];
	}

	private Vertex MakeVertex( Vec local, Vec origin )
	{
		var normal = Vec.Zero;
		foreach ( var drop in _drops.AsSpan( 0, _count ) )
		{
			var delta = local - drop.Center;
			var d2 = MathF.Max( delta.LengthSquared(), 0.0001f );
			if ( d2 < drop.CutoffSquared )
				normal += delta * (drop.Weight / (d2 * d2));
		}

		// Use the shader's reference tangent (angle zero). Fold the lower hemisphere onto the octahedron.
		var length = MathF.Abs( normal.X ) + MathF.Abs( normal.Y ) + MathF.Abs( normal.Z );
		normal = length > 0 ? normal / length : Vec.UnitZ;
		var x = normal.X;
		var y = normal.Y;
		if ( normal.Z < 0 )
			(x, y) = (MathF.CopySign( 1 - MathF.Abs( y ), x ), MathF.CopySign( 1 - MathF.Abs( x ), y ));
		var uv = new Vector2( 0.5f + local.X / 16, 0.5f + local.Y / 16 );
		return new Vertex
		{
			Position = origin + local,
			TangentFrame = 1u | ((uint)MathF.Round( (x + 1) * 511.5f ) << 12) | ((uint)MathF.Round( (y + 1) * 511.5f ) << 22),
			UV = uv,
			UV2 = uv,
			Color = new Color32( 255, 255, 255, 255 ),
			Tint = new Color32( 255, 255, 255, 255 ),
			Lightmap = uint.MaxValue,
		};
	}
}
