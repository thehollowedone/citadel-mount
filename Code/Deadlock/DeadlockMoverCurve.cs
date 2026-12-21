using System;

namespace Deadlock;

/// <summary>
/// One speed profile from scripts/mover.vdata_c (generic_data_type CFuncMoverVData): <c>m_startCurve</c> is how
/// quickly a mover goes from its current speed to its max speed, <c>m_stopCurve</c> how quickly it goes from its
/// current speed to stopped. Both are curves of the speed fraction against normalized time.
/// </summary>
public sealed class DeadlockMoverCurve
{
	public enum Tangent
	{
		Linear,
		Spline,
		Free,
		Mirror,
		Sine,
		Flat,
	}

	public sealed class Key
	{
		[Property] public float X { get; set; }
		[Property] public float Y { get; set; }
		[Property] public float SlopeIn { get; set; }
		[Property] public float SlopeOut { get; set; }
		[Property] public Tangent TangentIn { get; set; }
		[Property] public Tangent TangentOut { get; set; }
	}

	/// <summary>The VData entry this came from, so the log and a test can name it.</summary>
	[Property] public string Entry { get; set; }

	[Property] public List<Key> Keys { get; set; } = [];

	[Property] public float DomainMin { get; set; }

	[Property] public float DomainMax { get; set; } = 1;

	/// <summary>
	/// The curve at <paramref name="fraction"/> of its trip, 0 at the start and 1 at the end of the ramp.
	/// </summary>
	public float Evaluate( float fraction )
	{
		if ( Keys.Count == 0 )
			return fraction;

		if ( Keys.Count == 1 )
			return Keys[0].Y;

		var span = DomainMax - DomainMin;
		var x = span > 0 ? DomainMin + Math.Clamp( fraction, 0f, 1f ) * span : Keys[0].X;

		for ( int i = 1; i < Keys.Count; i++ )
		{
			var a = Keys[i - 1];
			var b = Keys[i];
			var width = b.X - a.X;
			if ( width <= 0 )
				return b.Y;

			if ( x > b.X )
				continue;

			var u = Math.Clamp( (x - a.X) / width, 0f, 1f );
			if ( a.TangentOut == Tangent.Linear && b.TangentIn == Tangent.Linear )
				return a.Y + (b.Y - a.Y) * u;

			// The file carries each key's resolved slope, which is the tangent the mover uses for SPLINE,
			// FREE and MIRROR; FLAT pins it level.
			var slopeIn = a.TangentOut == Tangent.Flat ? 0 : a.SlopeOut;
			var slopeOut = b.TangentIn == Tangent.Flat ? 0 : b.SlopeIn;
			var u2 = u * u;
			var u3 = u2 * u;
			return (2 * u3 - 3 * u2 + 1) * a.Y + (u3 - 2 * u2 + u) * width * slopeIn +
				(-2 * u3 + 3 * u2) * b.Y + (u3 - u2) * width * slopeOut;
		}

		return Keys[^1].Y;
	}
}
