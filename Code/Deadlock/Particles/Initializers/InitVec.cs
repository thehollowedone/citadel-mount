using System;
using System.Numerics;
namespace Deadlock.Particles.Initializers
{
    using Vector2 = System.Numerics.Vector2;
    using Vector3 = System.Numerics.Vector3;
    using Vector4 = System.Numerics.Vector4;

    /// <summary>
    /// Sets a vector particle attribute to a value provided by a vector input. The target field and
    /// the input value are both configurable.
    /// </summary>
    /// <seealso href="https://s2v.app/SchemaExplorer/cs2/particles/C_INIT_InitVec">C_INIT_InitVec</seealso>
    class InitVec : ParticleFunctionInitializer
    {
        private readonly ParticleField outputField = ParticleField.Color;
        private readonly IVectorProvider inputValue = new LiteralVectorProvider(Vector3.Zero);
        private readonly bool writePreviousPosition;

        public InitVec(ParticleDefinitionParser parse) : base(parse)
        {
            outputField = parse.ParticleField("m_nOutputField", outputField);
            inputValue = parse.VectorProvider("m_InputValue", inputValue);
            writePreviousPosition = parse.Boolean("m_bWritePreviousPosition", writePreviousPosition);
        }

        public override ulong WrittenFields => writePreviousPosition && outputField == ParticleField.Position
            ? FieldMask(ParticleField.Position) | FieldMask(ParticleField.PositionPrevious)
            : FieldMask(outputField);

        public override bool SetsPreviousPosition(ParticleSystemState state) => outputField == ParticleField.PositionPrevious
            || (writePreviousPosition && outputField == ParticleField.Position);

        public override Particle Initialize(ref Particle particle, ParticleCollection particles, ParticleSystemState particleSystemState)
        {
            particle.SetVector(outputField, inputValue.NextVector(ref particle, particleSystemState));
            if (writePreviousPosition && outputField == ParticleField.Position)
                particle.PositionPrevious = particle.Position;

            return particle;
        }
    }
}
