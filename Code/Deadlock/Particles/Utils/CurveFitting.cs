using System;
using System.Numerics;

namespace Deadlock.Particles.Utils
{
    using Vector2 = System.Numerics.Vector2;
    using Vector3 = System.Numerics.Vector3;
    using Vector4 = System.Numerics.Vector4;

    class SplineCurve
    {
        public float a { get; set; }
        public float b { get; set; }
        public float c { get; set; }
        public float d { get; set; }
        public Vector2 Start { get; set; }
        public Vector2 End { get; set; }

        public float Evaluate(float x)
        {
            // Coefficients are relative to the segment start
            var t = x - Start.X;
            return a + t * (b + t * (c + t * d));
        }

        public bool IsInCurve(float x)
        {
            return x >= Start.X && x <= End.X;
        }
    }
    internal static class CurveFitting
    {
        public static SplineCurve GetCoefficients(CurvePoint p0, CurvePoint p1)
        {
            // Hermite coefficients in the input's own units. A linear handle follows
            // the chord, even when the opposite handle has an explicit slope.
            var width = p1.X - p0.X;
            if (width <= 0f)
                return new SplineCurve { Start = p0.Pos, End = p1.Pos, a = p1.Y };

            var chord = (p1.Y - p0.Y) / width;
            static bool UsesSlope(CurvePoint.TangentType type) => type is CurvePoint.TangentType.Spline
                or CurvePoint.TangentType.Mirror or CurvePoint.TangentType.Free;
            var start = UsesSlope(p0.OutgoingTangent) ? p0.SlopeOutgoing : chord;
            var end = UsesSlope(p1.IncomingTangent) ? p1.SlopeIncoming : chord;
            return new SplineCurve
            {
                Start = p0.Pos,
                End = p1.Pos,
                a = p0.Y,
                b = start,
                c = (2f * (chord - start) + (chord - end)) / width,
                d = ((start - chord) + (end - chord)) / (width * width),
            };
        }
    }
    internal class CurvePoint
    {
        /// <summary>
        /// Tangent interpolation modes for curve control points.
        /// </summary>
        public enum TangentType
        {
            /// <summary>Linear interpolation between adjacent control points.</summary>
            Linear,
            /// <summary>Cubic spline interpolation.</summary>
            Spline,
            /// <summary>Linear tangent with independent incoming and outgoing slopes.</summary>
            Free,
            /// <summary>Tangent mirrors its opposite handle.</summary>
            Mirror,
            /// <summary>Sine-wave tangent interpolation.</summary>
            Sine
        };
        public static TangentType GetTangentType(string value)
        {
            return value switch
            {
                "CURVE_TANGENT_LINEAR" => TangentType.Linear,
                "CURVE_TANGENT_SPLINE" => TangentType.Spline,
                "CURVE_TANGENT_FREE" => TangentType.Free,
                "CURVE_TANGENT_MIRROR" => TangentType.Mirror,
                "CURVE_TANGENT_SINE" => TangentType.Sine,
                // Unknown tangent modes interpolate linearly.
                _ => TangentType.Linear,
            };
        }

        public float SlopeIncoming { get; set; }
        public float SlopeOutgoing { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
        public TangentType IncomingTangent { get; set; }
        public TangentType OutgoingTangent { get; set; }
        public Vector2 Pos => new(X, Y);
    }

    /// <summary>
    /// A piecewise curve used in particle systems' dynamic parameters.
    /// </summary>
    public class PiecewiseCurve
    {
        private readonly Vector2 curveDomainMin;
        private readonly Vector2 curveDomainMax;
        private readonly SplineCurve[] curveSegments;
        private readonly bool isLooped;

        /// <summary>Gets the lowest input (X) and output (Y) the curve is defined over.</summary>
        public Vector2 DomainMin => curveDomainMin;

        /// <summary>Gets the highest input (X) and output (Y) the curve is defined over.</summary>
        public Vector2 DomainMax => curveDomainMax;

        /// <summary>
        /// Reads a piecewise curve from its compiled data.
        /// </summary>
        /// <param name="curveInfo">The curve data.</param>
        /// <param name="isLooped">Whether evaluation wraps around the curve's domain.</param>
        public PiecewiseCurve(KVObject curveInfo, bool isLooped)
        {
            this.isLooped = isLooped;

            var domainMin = curveInfo.GetFloatArray("m_vDomainMins");
            var domainMax = curveInfo.GetFloatArray("m_vDomainMaxs");

            curveDomainMin = new Vector2(domainMin[0], domainMin[1]);
            curveDomainMax = new Vector2(domainMax[0], domainMax[1]);

            // Older definitions omit some tangent records. Keep the keys and use linear handles there.
            var splines = curveInfo.GetArray("m_spline");
            var tangents = curveInfo.ContainsKey("m_tangents") ? curveInfo.GetArray("m_tangents") : [];
            var pointCount = splines.Count;

            var CurvePoints = new CurvePoint[pointCount];

            for (var i = 0; i < pointCount; i++)
            {
                var tangent = i < tangents.Count ? tangents[i] : null;
                CurvePoints[i] = new CurvePoint
                {
                    X = splines[i].GetFloatProperty("x"),
                    Y = splines[i].GetFloatProperty("y"),
                    IncomingTangent = CurvePoint.GetTangentType(tangent?.GetStringProperty("m_nIncomingTangent")),
                    OutgoingTangent = CurvePoint.GetTangentType(tangent?.GetStringProperty("m_nOutgoingTangent")),
                    SlopeIncoming = splines[i].GetFloatProperty("m_flSlopeIncoming"),
                    SlopeOutgoing = splines[i].GetFloatProperty("m_flSlopeOutgoing"),
                };
            }

            curveSegments = new SplineCurve[Math.Max(0, pointCount - 1)];

            for (var i = 0; i < CurvePoints.Length - 1; i++)
            {
                curveSegments[i] = CurveFitting.GetCoefficients(CurvePoints[i], CurvePoints[i + 1]);
            }
        }
        private float ClampToDomainSpace(float value)
        {
            var min = curveDomainMin.X;
            var max = curveDomainMax.X;

            if (isLooped && max > min)
            {
                // Wrap value past min-max range
                return MathUtils.Wrap(value, min, max);
            }
            else
            {
                // Clamp to edges
                return MathF.Min(MathF.Max(value, min), max);
            }
        }

        private float ClampToDomainRange(float value)
        {
            // Inverted domain bounds resolve through successive min and max, not an exception
            return MathF.Min(MathF.Max(value, curveDomainMin.Y), curveDomainMax.Y);
        }

        /// <summary>
        /// Evaluates the curve at the given input value.
        /// </summary>
        public float Evaluate(float value)
        {
            if (curveSegments.Length == 0)
            {
                return 0f;
            }

            value = ClampToDomainSpace(value);

            // If coordinate is on/before the first point
            if (value <= curveSegments[0].Start.X)
            {
                return ClampToDomainRange(curveSegments[0].Start.Y);
            }
            // If coordinate is on/after the last point
            else if (value >= curveSegments[^1].End.X)
            {
                return ClampToDomainRange(curveSegments[^1].End.Y);
            }
            // If coordinate is on or between two points
            else
            {
                // Find the two points that we want to interpolate between
                for (var i = 0; i < curveSegments.Length; i++)
                {
                    // If the coordinate is in between two points (the biggie!)
                    if (curveSegments[i].IsInCurve(value))
                    {
                        value = curveSegments[i].Evaluate(value);

                        return ClampToDomainRange(value);
                    }
                }

                // I guess we just return the last point?
                return ClampToDomainRange(curveSegments[^1].End.Y);
            }
        }
    }
}
