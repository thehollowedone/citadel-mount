#nullable enable annotations

using System;
using System.Numerics;
namespace Deadlock.Particles.Operators
{
    using Vector2 = System.Numerics.Vector2;
    using Vector3 = System.Numerics.Vector3;
    using Vector4 = System.Numerics.Vector4;

    /// <summary>
    /// Writes the direction from each particle to a control point into a vector attribute, optionally
    /// normalized and rotated about an axis, weighted per particle by a strength attribute.
    /// </summary>
    /// <seealso href="https://s2v.app/SchemaExplorer/cs2/particles/C_OP_RemapDirectionToCPToVector">C_OP_RemapDirectionToCPToVector</seealso>
    class RemapDirectionToCPToVector : ParticleFunctionOperator
    {
        private readonly int controlPoint;
        private readonly ParticleField outputField = ParticleField.Normal;
        private readonly float scale = 1f;
        private readonly bool normalize;
        private readonly ParticleField strengthField = ParticleField.NoneDisabled;

        /// <summary>The offset rotation as a world-space rotation, built once since both fields are constants.</summary>
        private readonly Quaternion? offsetRotation;

        public RemapDirectionToCPToVector(ParticleDefinitionParser parse) : base(parse)
        {
            controlPoint = parse.Int32("m_nCP", controlPoint);
            outputField = parse.ParticleField("m_nFieldOutput", outputField);
            scale = parse.Float("m_flScale", scale);
            var offsetAxis = parse.Vector3("m_vecOffsetAxis", Vector3.Zero);
            normalize = parse.Boolean("m_bNormalize", normalize);
            strengthField = parse.ParticleField("m_nFieldStrength", strengthField);

            var degrees = parse.Float("m_flOffsetRot", 0f);

            if (degrees != 0f && offsetAxis != Vector3.Zero)
            {
                offsetRotation = Quaternion.CreateFromAxisAngle(MathUtils.SafeNormalize(offsetAxis), float.DegreesToRadians(degrees));
            }
        }

        public override void Operate(ParticleCollection particles, float frameTime, ParticleSystemState particleSystemState, float strength)
        {
            var origin = particleSystemState.GetControlPoint(controlPoint).Position;

            foreach (ref var particle in particles.Current)
            {
                var direction = origin - particle.Position;

                if (normalize)
                {
                    direction = MathUtils.SafeNormalize(direction);
                }

                direction *= scale;

                if (offsetRotation is { } rotation)
                {
                    direction = Vector3.Transform(direction, rotation);
                }

                var weight = strength;

                if (strengthField != ParticleField.NoneDisabled)
                {
                    weight *= particle.GetScalar(strengthField);
                }

                var current = particle.GetVector(outputField);
                particle.SetVector(outputField, current + ((direction - current) * weight));
            }
        }
    }
}
