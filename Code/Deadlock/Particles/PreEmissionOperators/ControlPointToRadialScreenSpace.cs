using System;
using System.Numerics;

namespace Deadlock.Particles.PreEmissionOperators;

using Vector3 = System.Numerics.Vector3;

/// <summary>Writes a control point's angular position around the view axis and its facing cosine.</summary>
/// <seealso href="https://github.com/ValveResourceFormat/ValveResourceFormat/blob/14b8229806b43a24b90991f3e65165de608e3433/ValveResourceFormat/Particles/PreEmissionOperators/ControlPointToRadialScreenSpace.cs"/>
internal sealed class ControlPointToRadialScreenSpace : ParticleFunctionPreEmissionOperator
{
    private readonly int source;
    private readonly int angleOutput;
    private readonly int component;
    private readonly int directionOutput;

    public ControlPointToRadialScreenSpace(ParticleDefinitionParser parse) : base(parse)
    {
        source = parse.Int32("m_nCPIn", 0);
        angleOutput = parse.Int32("m_nCPOut", 1);
        component = parse.Int32("m_nCPOutField", 0);
        directionOutput = parse.Int32("m_nCPSSPosOut", 4);
    }

    public override void Operate(ref ParticleSystemState state, float frameTime)
    {
        if (source is < 0 or >= 64 || component < 0)
            return;

        // In Source coordinates the camera looks along X, with Y left and Z up. Transforming the
        // offset once also accounts for roll. The radial direction is independent of the FOV.
        var offset = state.GetControlPoint(source).Position - state.CameraPosition;
        // Quaternion transforms can leave a tiny residual even for a zero offset. Normalizing
        // that residual would send an at-eye control point to the edge of the screen.
        var local = offset == Vector3.Zero ? Vector3.Zero : Vector3.Transform(offset, Quaternion.Conjugate(state.CameraRotation));
        var distance = local.Length();
        if (!float.IsFinite(distance))
            return;

        var radius = MathF.Sqrt(local.Y * local.Y + local.Z * local.Z);
        var onAxis = radius <= distance * 1e-6f;
        if (component <= 2 && angleOutput is >= 0 and < 64)
            state.SetControlPointValueComponent(angleOutput, component, onAxis ? 0f : MathF.Atan2(local.Z, local.Y));

        if (directionOutput is >= 0 and < 64)
        {
            var left = onAxis ? 0f : local.Y / radius * 10f;
            var up = onAxis ? 0f : local.Z / radius * 10f;
            state.SetControlPointValue(directionOutput, new Vector3(left, up, distance > 0f ? local.X / distance : 0f));
        }
    }
}
