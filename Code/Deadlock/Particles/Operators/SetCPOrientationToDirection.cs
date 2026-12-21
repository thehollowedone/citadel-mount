using System;
using System.Numerics;
namespace Deadlock.Particles.Operators
{
    using Vector2 = System.Numerics.Vector2;
    using Vector3 = System.Numerics.Vector3;
    using Vector4 = System.Numerics.Vector4;

    /// <summary>
    /// Points a control point's forward axis from itself toward another control point, which keeps a
    /// beam or a carded effect on a control point facing the thing it is drawn between.
    /// </summary>
    /// <seealso href="https://s2v.app/SchemaExplorer/cs2/particles/C_OP_SetCPOrientationToDirection">C_OP_SetCPOrientationToDirection</seealso>
    class SetCPOrientationToDirection : ParticleFunctionOperator
    {
        private readonly int inputControlPoint;
        private readonly int outputControlPoint;

        public SetCPOrientationToDirection(ParticleDefinitionParser parse) : base(parse)
        {
            inputControlPoint = parse.Int32("m_nInputControlPoint", inputControlPoint);
            outputControlPoint = parse.Int32("m_nOutputControlPoint", outputControlPoint);
        }

        public override void Operate(ParticleCollection particles, float frameTime, ParticleSystemState particleSystemState, float strength)
        {
            var origin = particleSystemState.GetControlPoint(outputControlPoint).Position;
            var direction = particleSystemState.GetControlPoint(inputControlPoint).Position - origin;

            // Two control points on top of each other leave the old facing in place.
            if (direction == Vector3.Zero)
            {
                return;
            }

            particleSystemState.SetControlPointOrientation(outputControlPoint, MathUtils.SafeNormalize(direction));
        }
    }
}
