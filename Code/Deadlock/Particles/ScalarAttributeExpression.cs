#nullable enable annotations

using System;
using System.Numerics;

namespace Deadlock.Particles
{
    using Vector3 = System.Numerics.Vector3;

    // The same expression can populate a field during spawn and drive a live attribute later.
    sealed class ScalarAttributeExpression
    {
        public ParticleField Output { get; }
        private readonly INumberProvider first = new LiteralNumberProvider(1f);
        private readonly INumberProvider second = new LiteralNumberProvider(0f);
        private readonly ScalarExpressionType expression = ScalarExpressionType.SCALAR_EXPRESSION_ADD;
        private readonly ParticleSetMethod method = ParticleSetMethod.PARTICLE_SET_REPLACE_VALUE;
        private readonly AttributeMapping? outputRemap;

        public ScalarAttributeExpression(ParticleDefinitionParser parse)
        {
            Output = parse.ParticleField("m_nOutputField", ParticleField.Radius);
            first = parse.NumberProvider("m_flInput1", first);
            second = parse.NumberProvider("m_flInput2", second);
            expression = parse.Enum<ScalarExpressionType>("m_nExpression", expression);
            method = parse.Enum<ParticleSetMethod>("m_nSetMethod", method);

            if (parse.Data.GetSubCollection("m_flOutputRemap") is { IsCollection: true } remap)
            {
                outputRemap = new AttributeMapping(parse.Nested(remap));
            }
        }

        public void Apply(ref Particle particle, ParticleCollection particles, ParticleSystemState state, float strength, bool spawn)
        {
            var value1 = first.NextNumber(ref particle, state);
            var value2 = second.NextNumber(ref particle, state);

            var output = expression switch
            {
                ScalarExpressionType.SCALAR_EXPRESSION_UNINITIALIZED
                    => 0f,
                ScalarExpressionType.SCALAR_EXPRESSION_ADD
                    => value1 + value2,
                ScalarExpressionType.SCALAR_EXPRESSION_SUBTRACT
                    => value1 - value2,
                ScalarExpressionType.SCALAR_EXPRESSION_MUL
                    => value1 * value2,
                ScalarExpressionType.SCALAR_EXPRESSION_DIVIDE
                    => value2 == 0f ? 0f : value1 / value2,
                ScalarExpressionType.SCALAR_EXPRESSION_INPUT_1
                    => value1,
                ScalarExpressionType.SCALAR_EXPRESSION_MIN
                    => Math.Min(value1, value2),
                ScalarExpressionType.SCALAR_EXPRESSION_MAX
                    => Math.Max(value1, value2),
                ScalarExpressionType.SCALAR_EXPRESSION_MOD // new in CS2
                    => (float)(value1 % value2),
                ScalarExpressionType.SCALAR_EXPRESSION_EQUAL
                    => value1 == value2 ? 1f : 0f,
                ScalarExpressionType.SCALAR_EXPRESSION_GT
                    => value1 > value2 ? 1f : 0f,
                ScalarExpressionType.SCALAR_EXPRESSION_LT
                    => value1 < value2 ? 1f : 0f,
                _ => throw new NotImplementedException($"Unrecognized scalar expression type ({expression})")
            };

            // Strength scales arithmetic results before the set method; comparisons stay 0/1
            if (expression is not (ScalarExpressionType.SCALAR_EXPRESSION_EQUAL
                or ScalarExpressionType.SCALAR_EXPRESSION_GT
                or ScalarExpressionType.SCALAR_EXPRESSION_LT))
            {
                output *= strength;
            }

            if (outputRemap != null)
            {
                output = outputRemap.ApplyMapping(output);
            }

            var target = spawn
                ? particle.ModifyScalarBySetMethodAtSpawn(particles, Output, output, method)
                : particle.ModifyScalarBySetMethod(particles, Output, output, method);
            particle.SetScalar(Output, target);
        }
    }
}
