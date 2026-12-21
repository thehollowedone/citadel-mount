using System;
using System.Numerics;

namespace Deadlock.Particles.Initializers
{
    using Vector2 = System.Numerics.Vector2;
    using Vector3 = System.Numerics.Vector3;
    using Vector4 = System.Numerics.Vector4;

    /// <summary>
    /// The spawn-time form of <see cref="Operators.SetAttributeToScalarExpression"/>: the same
    /// expression evaluated once, as the particle is created.
    /// </summary>
    /// <seealso href="https://s2v.app/SchemaExplorer/cs2/particles/C_INIT_SetAttributeToScalarExpression">C_INIT_SetAttributeToScalarExpression</seealso>
    class SetAttributeToScalarExpression(ParticleDefinitionParser parse) : ParticleFunctionInitializer(parse)
    {
        private readonly ScalarAttributeExpression expression = new(parse);

        public override ulong WrittenFields => FieldMask(expression.Output);

        public override Particle Initialize(ref Particle particle, ParticleCollection particles, ParticleSystemState particleSystemState)
        {
            expression.Apply(ref particle, particles, particleSystemState, GetOperatorRunStrength(particleSystemState), spawn: true);

            return particle;
        }
    }
}
