using System;
using System.Numerics;
namespace Deadlock.Particles.Operators
{
    using Vector2 = System.Numerics.Vector2;
    using Vector3 = System.Numerics.Vector3;
    using Vector4 = System.Numerics.Vector4;

    /// <summary>
    /// Turns a particle around its own axis to face the horizontal bearing of a direction input,
    /// which is the particle's velocity unless the author picks another vector.
    /// </summary>
    /// <seealso href="https://s2v.app/SchemaExplorer/cs2/particles/C_OP_OrientTo2dDirection">C_OP_OrientTo2dDirection</seealso>
    class OrientTo2dDirection : ParticleFunctionOperator
    {
        private readonly IVectorProvider directionInput = new ParticleVelocityVectorProvider();
        private readonly float rotationOffset;
        private readonly float spinStrength = 1f;
        private readonly ParticleField outputField = ParticleField.Roll;

        public OrientTo2dDirection(ParticleDefinitionParser parse) : base(parse)
        {
            directionInput = parse.VectorProvider("m_vecInput", directionInput);
            rotationOffset = parse.Float("m_flRotOffset", rotationOffset) * (MathF.PI / 180f);
            spinStrength = parse.Float("m_flSpinStrength", spinStrength);
            outputField = parse.ParticleField("m_nFieldOutput", outputField);
        }

        public override void Operate(ParticleCollection particles, float frameTime, ParticleSystemState particleSystemState, float strength)
        {
            var weight = strength * spinStrength;

            foreach (ref var particle in particles.Current)
            {
                var direction = directionInput.NextVector(ref particle, particleSystemState);

                // A particle that is not moving has no bearing to turn to.
                if (direction.X == 0f && direction.Y == 0f)
                {
                    continue;
                }

                var target = MathF.Atan2(direction.Y, direction.X) + rotationOffset;
                var current = particle.GetScalar(outputField);
                particle.SetScalar(outputField, current + (MathF.IEEERemainder(target - current, MathF.Tau) * weight));
            }
        }
    }
}
