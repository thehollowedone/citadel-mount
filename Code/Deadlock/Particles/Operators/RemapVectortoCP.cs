using System;
using System.Numerics;
namespace Deadlock.Particles.Operators
{
    using Vector2 = System.Numerics.Vector2;
    using Vector3 = System.Numerics.Vector3;
    using Vector4 = System.Numerics.Vector4;

    /// <summary>
    /// Copies one particle's vector attribute into a control point's position, so whatever a child
    /// system hangs on that control point lands where the particle is.
    /// </summary>
    /// <seealso href="https://s2v.app/SchemaExplorer/cs2/particles/C_OP_RemapVectortoCP">C_OP_RemapVectortoCP</seealso>
    class RemapVectortoCP : ParticleFunctionOperator
    {
        private readonly int outputControlPoint = -1;
        private readonly ParticleField inputField = ParticleField.Position;
        private readonly int particleNumber;

        public RemapVectortoCP(ParticleDefinitionParser parse) : base(parse)
        {
            outputControlPoint = parse.Int32("m_nOutControlPointNumber", outputControlPoint);
            inputField = parse.ParticleField("m_nFieldInput", inputField);
            particleNumber = parse.Int32("m_nParticleNumber", particleNumber);
        }

        public override void Operate(ParticleCollection particles, float frameTime, ParticleSystemState particleSystemState, float strength)
        {
            if (outputControlPoint < 0 || particles.Count == 0)
            {
                return;
            }

            // A negative number counts back from the newest particle.
            var index = particleNumber < 0 ? particles.Count + particleNumber : particleNumber;

            if (index < 0 || index >= particles.Count)
            {
                return;
            }

            ref var particle = ref particles.Current[index];
            particleSystemState.SetControlPointValue(outputControlPoint, particle.GetVector(inputField));
        }
    }
}
