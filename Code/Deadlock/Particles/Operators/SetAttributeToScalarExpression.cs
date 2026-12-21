using System;
using System.Numerics;

namespace Deadlock.Particles.Operators
{
    using Vector2 = System.Numerics.Vector2;
    using Vector3 = System.Numerics.Vector3;
    using Vector4 = System.Numerics.Vector4;

    /// <summary>
    /// Evaluates a scalar expression (add, subtract, multiply, divide, min, max, mod, input passthrough,
    /// or comparisons such as equal/greater-than/less-than) on two per-particle float inputs and writes
    /// the result, mapped through the output remap, to a scalar particle attribute.
    /// </summary>
    /// <seealso href="https://s2v.app/SchemaExplorer/cs2/particles/C_OP_SetAttributeToScalarExpression">C_OP_SetAttributeToScalarExpression</seealso>
    class SetAttributeToScalarExpression(ParticleDefinitionParser parse) : ParticleFunctionOperator(parse)
    {
        private readonly ScalarAttributeExpression expression = new(parse);

        public override void Operate(ParticleCollection particles, float frameTime, ParticleSystemState particleSystemState, float strength)
        {
            foreach (ref var particle in particles.Current)
            {
                expression.Apply(ref particle, particles, particleSystemState, strength, spawn: false);
            }
        }
    }
}
