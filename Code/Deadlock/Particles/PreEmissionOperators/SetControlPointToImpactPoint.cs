using System;
using System.Numerics;
namespace Deadlock.Particles.PreEmissionOperators
{
    using Vector2 = System.Numerics.Vector2;
    using Vector3 = System.Numerics.Vector3;
    using Vector4 = System.Numerics.Vector4;

    /// <summary>
    /// Drops a control point onto the world below another one by tracing along a direction, which is
    /// how a ground decal or an impact effect finds the surface under an entity. The trace runs at most
    /// once per <c>m_flUpdateRate</c> seconds, so the ground is not probed every frame.
    /// </summary>
    /// <remarks>
    /// The collision group, the trace set and the water flag are not read: the mount traces one world
    /// with no groups or contents to filter by. <c>m_bTraceToClosestSurface</c> (fanning out in the
    /// cardinal directions on a miss) is not read either, and no Deadlock system sets it.
    /// </remarks>
    /// <seealso href="https://s2v.app/SchemaExplorer/cs2/particles/C_OP_SetControlPointToImpactPoint">C_OP_SetControlPointToImpactPoint</seealso>
    class SetControlPointToImpactPoint : ParticleFunctionPreEmissionOperator
    {
        private readonly int outputControlPoint = 1;
        private readonly int inputControlPoint = 1;
        private readonly float updateRate = 0.5f;
        private readonly INumberProvider traceLength = new LiteralNumberProvider(1024f);
        private readonly float startOffset;
        private readonly float offset;
        private readonly Vector3 traceDirection = -Vector3.UnitZ;
        private readonly bool setToEndpoint;

        private float sinceLastTrace;

        public SetControlPointToImpactPoint(ParticleDefinitionParser parse) : base(parse)
        {
            outputControlPoint = parse.Int32("m_nCPOut", outputControlPoint);
            inputControlPoint = parse.Int32("m_nCPIn", inputControlPoint);
            updateRate = parse.Float("m_flUpdateRate", updateRate);
            traceLength = parse.NumberProvider("m_flTraceLength", traceLength);
            startOffset = parse.Float("m_flStartOffset", startOffset);
            offset = parse.Float("m_flOffset", offset);
            traceDirection = parse.Vector3("m_vecTraceDir", traceDirection);
            setToEndpoint = parse.Boolean("m_bSetToEndpoint", setToEndpoint);
        }

        public override void Reset()
        {
            sinceLastTrace = 0f;
        }

        public override void Operate(ref ParticleSystemState particleSystemState, float frameTime)
        {
            sinceLastTrace += frameTime;

            if (sinceLastTrace < updateRate)
            {
                return;
            }

            sinceLastTrace = 0f;

            var collision = particleSystemState.Collision;

            if (!collision.HasGeometry)
            {
                return;
            }

            var direction = traceDirection == Vector3.Zero ? -Vector3.UnitZ : MathUtils.SafeNormalize(traceDirection);
            var start = particleSystemState.GetControlPoint(inputControlPoint).Position + (direction * startOffset);
            var end = start + (direction * traceLength.NextNumber(particleSystemState));

            if (!collision.TraceRay(start, end, out var hitPosition, out _, out _))
            {
                if (!setToEndpoint)
                {
                    return;
                }

                hitPosition = end;
            }

            particleSystemState.SetControlPointValue(outputControlPoint, hitPosition + (direction * offset));
        }
    }
}
