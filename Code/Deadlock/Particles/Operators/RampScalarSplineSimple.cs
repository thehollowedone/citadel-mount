using System;
using System.Numerics;
using Deadlock.Particles.Utils;
namespace Deadlock.Particles.Operators
{
    using Vector2 = System.Numerics.Vector2;
    using Vector3 = System.Numerics.Vector3;
    using Vector4 = System.Numerics.Vector4;

    /// <summary>
    /// Ramps a scalar particle attribute by a constant rate over a normalized-age window, eased the
    /// same way <see cref="RampScalarSpline"/> eases its random rate.
    /// </summary>
    /// <seealso href="https://s2v.app/SchemaExplorer/cs2/particles/C_OP_RampScalarSplineSimple">C_OP_RampScalarSplineSimple</seealso>
    class RampScalarSplineSimple : ParticleFunctionOperator
    {
        private readonly float rate;
        private readonly float startTime;
        private readonly float endTime = 1f;
        private readonly bool easeOut;
        private readonly ParticleField field = ParticleField.Radius;

        private readonly float clampMin;
        private readonly float clampMax;

        public RampScalarSplineSimple(ParticleDefinitionParser parse) : base(parse)
        {
            rate = parse.Float("m_Rate", rate);
            startTime = parse.Float("m_flStartTime", startTime);
            endTime = parse.Float("m_flEndTime", endTime);
            easeOut = parse.Boolean("m_bEaseOut", easeOut);
            field = parse.ParticleField("m_nField", field);

            (clampMin, clampMax) = field.SetFloatRange();
        }

        public override void Operate(ParticleCollection particles, float frameTime, ParticleSystemState particleSystemState, float strength)
        {
            foreach (ref var particle in particles.Current)
            {
                var age = particle.NormalizedAge;

                if (age < startTime || age >= endTime)
                {
                    continue;
                }

                var weight = RampScalarSpline.SplineWeight((age - startTime) / MathF.Max(endTime - startTime, 1e-6f), 0.5f, easeOut);
                var value = particle.GetScalar(field) + (rate * weight * frameTime * strength);

                particle.SetScalar(field, Math.Clamp(value, clampMin, clampMax));
            }
        }
    }
}
