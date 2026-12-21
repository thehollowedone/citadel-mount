using System;
using System.Numerics;
using Deadlock.Particles.Utils;
namespace Deadlock.Particles.Operators
{
    using Vector2 = System.Numerics.Vector2;
    using Vector3 = System.Numerics.Vector3;
    using Vector4 = System.Numerics.Vector4;

    /// <summary>
    /// Ramps a scalar particle attribute by a per-particle random rate that eases in over a
    /// per-particle random time window, clamped to the output field's valid range.
    /// </summary>
    /// <remarks>
    /// The rate curve is the operator's shape: it rises to its peak in the middle of the window and
    /// falls back to nothing at either end, skewed by <c>m_flBias</c> (0.5 being the identity). With
    /// <c>m_bEaseOut</c> the whole rate is paid out from the window's start instead, easing away to
    /// nothing at its end.
    /// </remarks>
    /// <seealso href="https://s2v.app/SchemaExplorer/cs2/particles/C_OP_RampScalarSpline">C_OP_RampScalarSpline</seealso>
    class RampScalarSpline : ParticleFunctionOperator
    {
        /// <summary>Table offsets separating this operator's rate, start time and end time draws.</summary>
        private const int RateOffset = 0;
        private const int StartTimeOffset = 11;
        private const int EndTimeOffset = 12;

        private readonly float rateMin;
        private readonly float rateMax;
        private readonly float startTimeMin;
        private readonly float startTimeMax;
        private readonly float endTimeMin = 1f;
        private readonly float endTimeMax = 1f;
        private readonly float bias = 0.5f;
        private readonly bool proportional = true;
        private readonly bool easeOut;
        private readonly ParticleField field = ParticleField.Radius;

        private readonly float clampMin;
        private readonly float clampMax;

        public RampScalarSpline(ParticleDefinitionParser parse) : base(parse)
        {
            rateMin = parse.Float("m_RateMin", rateMin);
            rateMax = parse.Float("m_RateMax", rateMax);
            startTimeMin = parse.Float("m_flStartTime_min", startTimeMin);
            startTimeMax = parse.Float("m_flStartTime_max", startTimeMax);
            endTimeMin = parse.Float("m_flEndTime_min", endTimeMin);
            endTimeMax = parse.Float("m_flEndTime_max", endTimeMax);
            bias = parse.Float("m_flBias", bias);
            proportional = parse.Boolean("m_bProportionalOp", proportional);
            easeOut = parse.Boolean("m_bEaseOut", easeOut);
            field = parse.ParticleField("m_nField", field);

            (clampMin, clampMax) = field.SetFloatRange();
        }

        public override void Operate(ParticleCollection particles, float frameTime, ParticleSystemState particleSystemState, float strength)
        {
            foreach (ref var particle in particles.Current)
            {
                if (particle.Lifetime <= 0f)
                {
                    continue;
                }

                var time = proportional ? particle.NormalizedAge : particle.Age;
                var startTime = particleSystemState.Random.ForParticleBetween(particle.ParticleId, StartTimeOffset, startTimeMin, startTimeMax);
                var endTime = particleSystemState.Random.ForParticleBetween(particle.ParticleId, EndTimeOffset, endTimeMin, endTimeMax);

                if (time < startTime || time >= endTime)
                {
                    continue;
                }

                var rate = particleSystemState.Random.ForParticleBetween(particle.ParticleId, RateOffset, rateMin, rateMax);
                var weight = SplineWeight((time - startTime) / MathF.Max(endTime - startTime, 1e-6f), bias, easeOut);
                var value = particle.GetScalar(field) + (rate * weight * frameTime * strength);

                particle.SetScalar(field, Math.Clamp(value, clampMin, clampMax));
            }
        }

        /// <summary>The rate as a share of its authored value at <paramref name="progress"/> through the window.</summary>
        internal static float SplineWeight(float progress, float bias, bool easeOut)
        {
            var eased = ParticleMath.Bias(MathUtils.Saturate(progress), bias);

            return easeOut
                ? 1f - eased
                : MathF.Sin(MathF.PI * eased);
        }
    }
}
