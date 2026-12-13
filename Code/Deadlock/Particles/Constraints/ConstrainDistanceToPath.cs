using System;
using Deadlock.Particles.Utils;

namespace Deadlock.Particles.Constraints;

// Follow the moving control-point path at each particle's own age.
sealed class ConstrainDistanceToPath : ParticleFunctionConstraint
{
    private readonly ParticlePathParameters path;
    private readonly float travel, start, middle, end;

    public ConstrainDistanceToPath(ParticleDefinitionParser parse) : base(parse)
    {
        path = new ParticlePathParameters(parse);
        travel = parse.Float("m_flTravelTime", 1f);
        start = parse.Float("m_flMaxDistance0", 0f);
        middle = parse.Float("m_flMaxDistance1", start);
        end = parse.Float("m_flMaxDistance2", middle);
    }

    public override bool ApplyConstraint(ParticleCollection particles, float frameTime, ParticleSystemState state)
    {
        var (a, b, c) = ParticlePath.CalculatePathValues(state, path, state.Age);
        var moved = false;
        foreach (ref var particle in particles.Current)
        {
            float t = travel > 0 ? Math.Clamp(particle.Age / travel, 0, 1) : 1;
            var point = ParticlePath.Evaluate(a, b, c, t);
            var offset = particle.Position - point;
            var distance = offset.LengthSquared();
            var radius = t < .5f ? start + (middle - start) * (2 * t) : middle + (end - middle) * (2 * t - 1);
            if (radius < 0 || !float.IsFinite(radius) || !float.IsFinite(distance) || distance <= radius * radius)
                continue;
            particle.Position = point + offset * (radius / MathF.Sqrt(distance));
            moved = true;
        }
        return moved;
    }
}
