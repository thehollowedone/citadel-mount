using System;

namespace Deadlock.Particles.Operators;

/// <summary>Turns a particle relative to the control point in the world XY plane.</summary>
/// <seealso href="https://s2v.app/SchemaExplorer/deadlock/particles/C_OP_Orient2DRelToCP"/>
internal sealed class Orient2DRelToCP : ParticleFunctionOperator
{
    private readonly int controlPoint;
    private readonly ParticleField output;
    private readonly float offset;
    private readonly float spin;

    public Orient2DRelToCP(ParticleDefinitionParser parse) : base(parse)
    {
        controlPoint = parse.Int32("m_nCP", 0);
        output = parse.ParticleField("m_nFieldOutput", ParticleField.Roll);
        offset = parse.Float("m_flRotOffset", 0f) * (MathF.PI / 180f);
        spin = parse.Float("m_flSpinStrength", 1f);
    }

    public override void Operate(ParticleCollection particles, float frameTime, ParticleSystemState particleSystemState, float strength)
    {
        var origin = particleSystemState.GetControlPoint(controlPoint).Position;
        foreach (ref var particle in particles.Current)
        {
            var delta = particle.Position - origin;
            // A ray directly above its control point has no horizontal bearing.
            if (delta.X == 0f && delta.Y == 0f)
                continue;

            var target = MathF.Atan2(delta.Y, delta.X) * spin + offset;
            var current = particle.GetScalar(output);
            var change = MathF.IEEERemainder(target - current, MathF.Tau);
            particle.SetScalar(output, current + change * strength);
        }
    }
}
