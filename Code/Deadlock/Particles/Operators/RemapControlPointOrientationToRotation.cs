using System;
using System.Numerics;
namespace Deadlock.Particles.Operators
{
    using Vector2 = System.Numerics.Vector2;
    using Vector3 = System.Numerics.Vector3;
    using Vector4 = System.Numerics.Vector4;

    /// <summary>
    /// Turns one axis of a control point's frame into a rotation angle on the particle and blends the
    /// field toward it. The angle is read in the plane the output field spins in: yaw from the XY
    /// plane, pitch from the direction's height over its horizontal length, and roll from the XY
    /// swapped, so a card can follow the control point's facing.
    /// </summary>
    /// <seealso href="https://s2v.app/SchemaExplorer/cs2/particles/C_OP_RemapControlPointOrientationToRotation">C_OP_RemapControlPointOrientationToRotation</seealso>
    class RemapControlPointOrientationToRotation : ParticleFunctionOperator
    {
        private readonly int controlPoint;
        private readonly ParticleField outputField = ParticleField.Roll;
        private readonly float offsetRotation;
        private readonly ParticleControlPointAxis component = ParticleControlPointAxis.PARTICLE_CP_AXIS_Y;

        public RemapControlPointOrientationToRotation(ParticleDefinitionParser parse) : base(parse)
        {
            controlPoint = parse.Int32("m_nCP", controlPoint);
            outputField = parse.ParticleField("m_nFieldOutput", outputField);
            offsetRotation = parse.Float("m_flOffsetRot", offsetRotation);
            component = parse.Enum("m_nComponent", component);
        }

        public override void Operate(ParticleCollection particles, float frameTime, ParticleSystemState particleSystemState, float strength)
        {
            var axis = Vector3.Transform(UnitAxis(component), particleSystemState.GetControlPoint(controlPoint).GetRotation());
            var horizontal = MathF.Sqrt((axis.X * axis.X) + (axis.Y * axis.Y));
            var angle = outputField switch
            {
                ParticleField.Pitch => MathF.Atan2(axis.Z, horizontal),
                ParticleField.Yaw => MathF.Atan2(axis.Y, axis.X),
                _ => MathF.Atan2(axis.X, axis.Y),
            } + float.DegreesToRadians(offsetRotation);

            foreach (ref var particle in particles.Current)
            {
                var current = particle.GetScalar(outputField);
                var change = MathF.IEEERemainder(angle - current, MathF.Tau);
                particle.SetScalar(outputField, current + (change * strength));
            }
        }

        private static Vector3 UnitAxis(ParticleControlPointAxis axis) => axis switch
        {
            ParticleControlPointAxis.PARTICLE_CP_AXIS_X => new Vector3(1f, 0f, 0f),
            ParticleControlPointAxis.PARTICLE_CP_AXIS_Y => new Vector3(0f, 1f, 0f),
            ParticleControlPointAxis.PARTICLE_CP_AXIS_Z => new Vector3(0f, 0f, 1f),
            ParticleControlPointAxis.PARTICLE_CP_AXIS_NEGATIVE_X => new Vector3(-1f, 0f, 0f),
            ParticleControlPointAxis.PARTICLE_CP_AXIS_NEGATIVE_Y => new Vector3(0f, -1f, 0f),
            _ => new Vector3(0f, 0f, -1f),
        };
    }
}
