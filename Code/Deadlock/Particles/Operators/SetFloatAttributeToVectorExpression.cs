#nullable enable annotations

using System;
using System.Numerics;
namespace Deadlock.Particles.Operators
{
    using Vector2 = System.Numerics.Vector2;
    using Vector3 = System.Numerics.Vector3;
    using Vector4 = System.Numerics.Vector4;

    /// <summary>
    /// Evaluates a scalar expression on two vector inputs and writes the result to a scalar attribute,
    /// which is how a distance or a dot product between a particle and a control point reaches a field
    /// an operator or renderer can read.
    /// </summary>
    /// <remarks>
    /// VECTOR_FLOAT_EXPRESSION_INPUT1_NOISE writes zero: the noise sampler is not reachable from an
    /// operator here, and no Deadlock system uses that expression.
    /// </remarks>
    /// <seealso href="https://s2v.app/SchemaExplorer/cs2/particles/C_OP_SetFloatAttributeToVectorExpression">C_OP_SetFloatAttributeToVectorExpression</seealso>
    class SetFloatAttributeToVectorExpression : ParticleFunctionOperator
    {
        private readonly VectorFloatExpression expression = VectorFloatExpression.VECTOR_FLOAT_EXPRESSION_DOTPRODUCT;
        private readonly VectorAttributeExpression.Input input1;
        private readonly VectorAttributeExpression.Input input2;
        private readonly ParticleField outputField = ParticleField.Radius;
        private readonly ParticleSetMethod setMethod = ParticleSetMethod.PARTICLE_SET_REPLACE_VALUE;
        private readonly AttributeMapping? outputRemap;

        public SetFloatAttributeToVectorExpression(ParticleDefinitionParser parse) : base(parse)
        {
            expression = parse.Enum("m_nExpression", expression);
            input1 = new VectorAttributeExpression.Input(parse, "m_vInput1");
            input2 = new VectorAttributeExpression.Input(parse, "m_vInput2");
            outputField = parse.ParticleField("m_nOutputField", outputField);
            setMethod = parse.Enum<ParticleSetMethod>("m_nSetMethod", setMethod);

            if (parse.Data.GetSubCollection("m_flOutputRemap") is { IsCollection: true } remap)
            {
                outputRemap = new AttributeMapping(parse.Nested(remap));
            }
        }

        public override void Operate(ParticleCollection particles, float frameTime, ParticleSystemState particleSystemState, float strength)
        {
            foreach (ref var particle in particles.Current)
            {
                var value1 = input1.Read(ref particle, particles, particleSystemState, spawn: false);
                var value2 = input2.Read(ref particle, particles, particleSystemState, spawn: false);

                var output = expression switch
                {
                    VectorFloatExpression.VECTOR_FLOAT_EXPRESSION_UNINITIALIZED => 0f,
                    VectorFloatExpression.VECTOR_FLOAT_EXPRESSION_DOTPRODUCT => Vector3.Dot(value1, value2),
                    VectorFloatExpression.VECTOR_FLOAT_EXPRESSION_DISTANCE => Vector3.Distance(value1, value2),
                    VectorFloatExpression.VECTOR_FLOAT_EXPRESSION_DISTANCESQR => Vector3.DistanceSquared(value1, value2),
                    VectorFloatExpression.VECTOR_FLOAT_EXPRESSION_INPUT1_LENGTH => value1.Length(),
                    VectorFloatExpression.VECTOR_FLOAT_EXPRESSION_INPUT1_LENGTHSQR => value1.LengthSquared(),
                    _ => 0f,
                };

                output *= strength;

                if (outputRemap != null)
                {
                    output = outputRemap.ApplyMapping(output);
                }

                particle.SetScalar(outputField, particle.ModifyScalarBySetMethod(particles, outputField, output, setMethod));
            }
        }
    }
}
