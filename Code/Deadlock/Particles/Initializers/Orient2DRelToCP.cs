using System;
using System.Numerics;
namespace Deadlock.Particles.Initializers
{
    using Vector2 = System.Numerics.Vector2;
    using Vector3 = System.Numerics.Vector3;
    using Vector4 = System.Numerics.Vector4;

    /// <summary>
    /// Turns a spawned particle around its own axis to face the horizontal bearing from its control
    /// point, which is the spawn-time twin of <see cref="Operators.Orient2DRelToCP"/>.
    /// </summary>
    /// <seealso href="https://s2v.app/SchemaExplorer/cs2/particles/C_INIT_Orient2DRelToCP">C_INIT_Orient2DRelToCP</seealso>
    class Orient2DRelToCP : ParticleFunctionInitializer
    {
        private readonly int controlPoint;
        private readonly ParticleField outputField = ParticleField.Roll;
        private readonly float rotationOffset;

        public Orient2DRelToCP(ParticleDefinitionParser parse) : base(parse)
        {
            controlPoint = parse.Int32("m_nCP", controlPoint);
            outputField = parse.ParticleField("m_nFieldOutput", outputField);
            rotationOffset = parse.Float("m_flRotOffset", rotationOffset) * (MathF.PI / 180f);
        }

        public override ulong WrittenFields => FieldMask(outputField);

        public override Particle Initialize(ref Particle particle, ParticleCollection particles, ParticleSystemState particleSystemState)
        {
            var origin = particleSystemState.GetControlPoint(controlPoint).Position;
            var delta = particle.Position - origin;

            // A particle directly above its control point has no horizontal bearing.
            if (delta.X == 0f && delta.Y == 0f)
            {
                return particle;
            }

            var target = MathF.Atan2(delta.Y, delta.X) + rotationOffset;
            var current = particle.GetScalar(outputField);
            particle.SetScalar(outputField, current + MathF.IEEERemainder(target - current, MathF.Tau));

            return particle;
        }
    }
}
