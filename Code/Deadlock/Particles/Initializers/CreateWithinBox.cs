using System;
using System.Numerics;
using Deadlock.Particles.Utils;

namespace Deadlock.Particles.Initializers
{
    using Vector2 = System.Numerics.Vector2;
    using Vector3 = System.Numerics.Vector3;
    using Vector4 = System.Numerics.Vector4;

    /// <summary>
    /// Samples a box relative to a control point. Local boxes rotate with the point.
    /// </summary>
    /// <seealso href="https://s2v.app/SchemaExplorer/cs2/particles/C_INIT_CreateWithinBox">C_INIT_CreateWithinBox</seealso>
    class CreateWithinBox : ParticleFunctionInitializer
    {
        private readonly IVectorProvider min = new LiteralVectorProvider(Vector3.Zero);
        private readonly IVectorProvider max = new LiteralVectorProvider(Vector3.Zero);

        private readonly int controlPointNumber;
        private readonly bool localSpace;
        private readonly RangeSampler rangeSampler;

        public CreateWithinBox(ParticleDefinitionParser parse) : base(parse)
        {
            min = parse.VectorProvider("m_vecMin", min);
            max = parse.VectorProvider("m_vecMax", max);
            controlPointNumber = parse.Int32("m_nControlPointNumber", controlPointNumber);
            localSpace = parse.Boolean("m_bLocalSpace");
            rangeSampler = RangeSampler.Parse(parse);
        }

        public override ulong WrittenFields => FieldMask(ParticleField.Position) | FieldMask(ParticleField.PositionPrevious);

        public override Particle Initialize(ref Particle particle, ParticleCollection particles, ParticleSystemState particleSystemState)
        {
            var posMin = min.NextVector(ref particle, particleSystemState);
            var posMax = max.NextVector(ref particle, particleSystemState);

            var position = rangeSampler.NextVectorBetween(ref particle, particleSystemState, posMin, posMax);

            var point = particleSystemState.GetControlPoint(controlPointNumber);
            if (localSpace)
            {
                position = Vector3.Transform(position, point.GetRotation());
            }

            particle.Position = point.Position + position;

            return particle;
        }
    }
}
