using System;
using NVector3 = System.Numerics.Vector3;

namespace Sandbox.Mounting.Deadlock;

/// <summary>
/// Physical masses for the mounted models, from their real size: Source units are inches, so a model's
/// volume in cubic units converts straight to cubic metres, and each surface class carries the effective
/// density of what that kind of object is actually made of — a wooden crate ships empty air and slats,
/// a machine is a shell over its frame, a creature is mostly empty space inside its own bounds.
/// </summary>
internal static class MountedMass
{
	private const float CubicUnitsPerCubicMetre = 39.37f * 39.37f * 39.37f;

	/// <summary>
	/// Kilograms per cubic metre of enclosed shape volume, and how much of a bounding box that class of
	/// object fills (the fill a creature silhouette leaves is far under the fill a crate fills), by the
	/// surface class the shape carries.
	/// </summary>
	private static readonly (string Match, float Density, float BoundsFill)[] Densities =
	[
		("wood", 90f, 0.75f), ("ladder", 90f, 0.75f),
		("cardboard", 40f, 0.75f), ("paper", 40f, 0.75f),
		("plastic", 120f, 0.75f),
		("rubber", 200f, 0.75f), ("tire", 200f, 0.75f),
		("glass", 80f, 0.75f), ("window", 80f, 0.75f),
		("ceramic", 90f, 0.75f), ("porcelain", 90f, 0.75f), ("pottery", 90f, 0.75f), ("marble", 90f, 0.75f), ("tile", 90f, 0.75f),
		("metal", 160f, 0.75f), ("grate", 160f, 0.75f), ("chain", 160f, 0.75f), ("canister", 160f, 0.75f), ("weapon", 160f, 0.75f),
		("flesh", 1000f, 0.03f), ("player", 1000f, 0.03f), ("trooper", 1000f, 0.03f), ("npc", 1000f, 0.03f),
		("dirt", 1600f, 0.75f), ("mud", 1600f, 0.75f), ("sand", 1600f, 0.75f), ("gravel", 1600f, 0.75f), ("clay", 1600f, 0.75f),
		("fabric", 100f, 0.75f), ("carpet", 100f, 0.75f),
		("grass", 120f, 0.06f), ("foliage", 120f, 0.06f),
		("water", 1000f, 1f),
		("default", 120f, 0.75f),
	];

	private static (float Density, float BoundsFill) Material( string surface )
	{
		foreach ( var (match, density, fill) in Densities )
		{
			if ( surface?.Contains( match, StringComparison.OrdinalIgnoreCase ) != true )
				continue;

			return (density, fill);
		}

		return (120f, 0.75f);
	}

	/// <summary>
	/// A mass for one physics body, from the volume its shapes actually enclose. Hulls stand in as their
	/// bounding box, which the shape cooks down from; meshes and primitives are exact.
	/// </summary>
	private static Vector3 ToPoint( NVector3 point ) => new( point.X, point.Y, point.Z );

	/// <summary>A mass for a model of these bounds, as its surface class is built.</summary>
	public static float ForBounds( BBox bounds, string surface ) =>
		Kilograms( bounds.Size.x * bounds.Size.y * bounds.Size.z / CubicUnitsPerCubicMetre * Material( surface ).BoundsFill, surface );

	public static float ForShapes( PhysicsPart part, string surface )
	{
		float volume = 0;

		foreach ( var sphere in part.Spheres )
			volume += 4f / 3f * MathF.PI * sphere.Radius * sphere.Radius * sphere.Radius;

		foreach ( var capsule in part.Capsules )
		{
			var a = ToPoint( capsule.CenterA );
			var b = ToPoint( capsule.CenterB );
			var length = (b - a).Length;
			var r = capsule.Radius;
			volume += MathF.PI * r * r * (length + 4f / 3f * r);
		}

		foreach ( var hull in part.Hulls )
		{
			var min = new NVector3( float.MaxValue, float.MaxValue, float.MaxValue );
			var max = new NVector3( float.MinValue, float.MinValue, float.MinValue );
			foreach ( var point in hull.Points )
			{
				min = NVector3.Min( min, point );
				max = NVector3.Max( max, point );
			}

			// Hulls stand in for everything from a slab to a thin vase wall; their bounding box over
			// counts for both, so it takes a conservative share.
			if ( max.X > min.X && max.Y > min.Y && max.Z > min.Z )
				volume += (max.X - min.X) * (max.Y - min.Y) * (max.Z - min.Z) * 0.35f;
		}

		foreach ( var mesh in part.Meshes )
		{
			// The mesh can only enclose what its own bounds hold; the divergence fan from the origin
			// overcounts over open or non-convex shells, so it stands when the signed sum agrees with it
			// (a closed mesh) and clamps to the bounds when it doesn't.
			var min = new NVector3( float.MaxValue, float.MaxValue, float.MaxValue );
			var max = new NVector3( float.MinValue, float.MinValue, float.MinValue );
			foreach ( var point in mesh.Vertices )
			{
				min = NVector3.Min( min, point );
				max = NVector3.Max( max, point );
			}

			var box = (max.X - min.X) * (max.Y - min.Y) * (max.Z - min.Z);
			float closed = 0, spread = 0;
			for ( var i = 0; i + 2 < mesh.Indices.Length; i += 3 )
			{
				var a = mesh.Vertices[mesh.Indices[i]];
				var b = mesh.Vertices[mesh.Indices[i + 1]];
				var c = mesh.Vertices[mesh.Indices[i + 2]];
				spread += MathF.Abs( NVector3.Dot( a, NVector3.Cross( b, c ) ) ) / 6f;
				closed += NVector3.Dot( a, NVector3.Cross( b, c ) ) / 6f;
			}

			volume += Math.Clamp( Math.Max( Math.Abs( closed ), Math.Min( spread, box ) ), 0f, box );
		}

		return Kilograms( volume / CubicUnitsPerCubicMetre, surface );
	}

	/// <summary>The mass of so many cubic metres of a surface class, clamped to what physics stays sane with.</summary>
	public static float Kilograms( float cubicMetres, string surface )
	{
		if ( !float.IsFinite( cubicMetres ) || cubicMetres <= 0 )
			return 1f;

		return Math.Clamp( cubicMetres * Material( surface ).Density, 0.4f, 20000f );
	}
}
