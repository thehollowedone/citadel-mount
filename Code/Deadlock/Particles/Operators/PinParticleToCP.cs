using System;
using System.Numerics;
namespace Deadlock.Particles.Operators
{
    using Vector2 = System.Numerics.Vector2;
    using Vector3 = System.Numerics.Vector3;
    using Vector4 = System.Numerics.Vector4;

    /// <summary>
    /// Holds one particle of the collection on a control point plus an offset, which is how a rope or
    /// tether keeps its ends on two moving points while the particles between them stay where the path
    /// initializer put them. The particle is moved rather than frozen: its previous position travels
    /// with it, so the pin adds no velocity of its own.
    /// </summary>
    /// <remarks>
    /// <c>m_bRetainInitialVelocity</c> is not read. It only suppresses the velocity the engine would
    /// otherwise derive from the pin, and this pin moves the previous position alongside the current
    /// one, so there is none to suppress.
    /// </remarks>
    /// <seealso href="https://s2v.app/SchemaExplorer/cs2/particles/C_OP_PinParticleToCP">C_OP_PinParticleToCP</seealso>
    class PinParticleToCP : ParticleFunctionOperator
    {
        private readonly int controlPoint;
        private readonly IVectorProvider offset = new LiteralVectorProvider(Vector3.Zero);
        private readonly bool offsetLocal = true;
        private readonly ParticleSelection selection = ParticleSelection.PARTICLE_SELECTION_FIRST;
        private readonly INumberProvider particleNumber = new LiteralNumberProvider(0f);
        private readonly INumberProvider interpolation = new LiteralNumberProvider(1f);
        private readonly ParticlePinDistance breakType = ParticlePinDistance.PARTICLE_PIN_DISTANCE_NONE;
        private readonly INumberProvider breakDistance = new LiteralNumberProvider(0f);
        private readonly INumberProvider breakSpeed = new LiteralNumberProvider(0f);
        private readonly INumberProvider breakAge = new LiteralNumberProvider(0f);
        private readonly int breakControlPoint;
        private readonly int breakControlPoint2;
        private readonly INumberProvider breakValue = new LiteralNumberProvider(0f);

        /// <summary>A broken pin stays broken until the system restarts.</summary>
        private bool broken;

        public PinParticleToCP(ParticleDefinitionParser parse) : base(parse)
        {
            controlPoint = parse.Int32("m_nControlPointNumber", controlPoint);
            offset = parse.VectorProvider("m_vecOffset", offset);
            offsetLocal = parse.Boolean("m_bOffsetLocal", offsetLocal);
            selection = parse.Enum("m_nParticleSelection", selection);
            particleNumber = parse.NumberProvider("m_nParticleNumber", particleNumber);
            interpolation = parse.NumberProvider("m_flInterpolation", interpolation);
            breakType = parse.Enum("m_nPinBreakType", breakType);
            breakDistance = parse.NumberProvider("m_flBreakDistance", breakDistance);
            breakSpeed = parse.NumberProvider("m_flBreakSpeed", breakSpeed);
            breakAge = parse.NumberProvider("m_flAge", breakAge);
            breakControlPoint = parse.Int32("m_nBreakControlPointNumber", -1);
            breakControlPoint2 = parse.Int32("m_nBreakControlPointNumber2", -1);
            breakValue = parse.NumberProvider("m_flBreakValue", breakValue);
        }

        public override void Reset()
        {
            broken = false;
        }

        public override void Operate(ParticleCollection particles, float frameTime, ParticleSystemState particleSystemState, float strength)
        {
            var count = particles.Count;

            if (broken || count == 0)
            {
                return;
            }

            var index = SelectedIndex(particles, particleSystemState);

            if (index < 0 || index >= count)
            {
                return;
            }

            ref var particle = ref particles.Current[index];
            var point = particleSystemState.GetControlPoint(controlPoint);
            var localOffset = offset.NextVector(ref particle, particleSystemState);
            var target = point.Position + (offsetLocal ? Vector3.Transform(localOffset, point.GetRotation()) : localOffset);

            if (HasBroken(ref particle, particles, particleSystemState))
            {
                broken = true;
                return;
            }

            var weight = MathUtils.Saturate(interpolation.NextNumber(ref particle, particleSystemState) * strength);

            if (weight <= 0f)
            {
                return;
            }

            var move = (target - particle.Position) * weight;
            particle.Position += move;
            particle.PositionPrevious += move;
        }

        private int SelectedIndex(ParticleCollection particles, ParticleSystemState particleSystemState)
        {
            switch (selection)
            {
                case ParticleSelection.PARTICLE_SELECTION_LAST:
                    return particles.Count - 1;
                case ParticleSelection.PARTICLE_SELECTION_NUMBER:
                {
                    // A negative number counts back from the newest particle; the draw is
                    // collection-wide, so the default particle stands in for it.
                    var number = (int)particleNumber.NextNumber(particleSystemState);
                    return number < 0 ? particles.Count + number : number;
                }
                default:
                    return 0;
            }
        }

        private bool HasBroken(ref Particle particle, ParticleCollection particles, ParticleSystemState particleSystemState)
        {
            switch (breakType)
            {
                case ParticlePinDistance.PARTICLE_PIN_SPEED:
                    return particle.Velocity.Length() >= breakSpeed.NextNumber(ref particle, particleSystemState);
                case ParticlePinDistance.PARTICLE_PIN_COLLECTION_AGE:
                    return particleSystemState.Age >= breakAge.NextNumber(ref particle, particleSystemState);
                case ParticlePinDistance.PARTICLE_PIN_FLOAT_VALUE:
                    return breakValue.NextNumber(ref particle, particleSystemState) >= 1f;
                case ParticlePinDistance.PARTICLE_PIN_DISTANCE_NONE:
                    return false;
                default:
                {
                    var limit = breakDistance.NextNumber(ref particle, particleSystemState);
                    return PointsDistance(particle, particles, particleSystemState) >= limit;
                }
            }
        }

        /// <summary>How far the pinned particle is from the thing the authored break type names.</summary>
        private float PointsDistance(in Particle particle, ParticleCollection particles, ParticleSystemState particleSystemState)
        {
            switch (breakType)
            {
                case ParticlePinDistance.PARTICLE_PIN_DISTANCE_NEIGHBOR:
                {
                    var neighbor = particle.Index + 1 < particles.Count ? particle.Index + 1 : particle.Index - 1;
                    return neighbor >= 0 && neighbor < particles.Count && neighbor != particle.Index
                        ? Vector3.Distance(particle.Position, particles.Current[neighbor].Position)
                        : 0f;
                }
                case ParticlePinDistance.PARTICLE_PIN_DISTANCE_FARTHEST:
                {
                    var farthest = 0f;
                    foreach (var other in particles.Current)
                    {
                        farthest = MathF.Max(farthest, Vector3.Distance(particle.Position, other.Position));
                    }

                    return farthest;
                }
                case ParticlePinDistance.PARTICLE_PIN_DISTANCE_FIRST:
                    return Vector3.Distance(particle.Position, particles.Current[0].Position);
                case ParticlePinDistance.PARTICLE_PIN_DISTANCE_LAST:
                    return Vector3.Distance(particle.Position, particles.Current[particles.Count - 1].Position);
                case ParticlePinDistance.PARTICLE_PIN_DISTANCE_CENTER:
                    return Vector3.Distance(particle.Position, particleSystemState.GetControlPoint(0).Position);
                case ParticlePinDistance.PARTICLE_PIN_DISTANCE_CP:
                    return Vector3.Distance(particle.Position, particleSystemState.GetControlPoint(breakControlPoint).Position);
                case ParticlePinDistance.PARTICLE_PIN_DISTANCE_CP_PAIR_EITHER:
                {
                    var first = Vector3.Distance(particle.Position, particleSystemState.GetControlPoint(breakControlPoint).Position);
                    var second = Vector3.Distance(particle.Position, particleSystemState.GetControlPoint(breakControlPoint2).Position);
                    return MathF.Min(first, second);
                }
                case ParticlePinDistance.PARTICLE_PIN_DISTANCE_CP_PAIR_BOTH:
                {
                    var first = Vector3.Distance(particle.Position, particleSystemState.GetControlPoint(breakControlPoint).Position);
                    var second = Vector3.Distance(particle.Position, particleSystemState.GetControlPoint(breakControlPoint2).Position);
                    return MathF.Max(first, second);
                }
                default:
                    return 0f;
            }
        }
    }
}
