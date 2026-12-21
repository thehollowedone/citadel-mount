using System;
using System.Numerics;
namespace Deadlock.Particles.PreEmissionOperators
{
    using Vector2 = System.Numerics.Vector2;
    using Vector3 = System.Numerics.Vector3;
    using Vector4 = System.Numerics.Vector4;

    /// <summary>
    /// Copies one component of a control point's position into a component of another, remapped
    /// through an input and an output range. With <c>m_bDerivative</c> the input is that component's
    /// velocity instead, which turns a distance into a rate.
    /// </summary>
    /// <remarks>
    /// <c>m_flInterpRate</c> is the share of the change applied per second, so the written value
    /// approaches its new target over roughly <c>1 / m_flInterpRate</c> seconds rather than snapping.
    /// </remarks>
    /// <seealso href="https://s2v.app/SchemaExplorer/cs2/particles/C_OP_RemapCPtoCP">C_OP_RemapCPtoCP</seealso>
    class RemapCPtoCP : ParticleFunctionPreEmissionOperator
    {
        private readonly int inputControlPoint;
        private readonly int outputControlPoint;
        private readonly int inputField;
        private readonly int outputField;
        private readonly float inputMin;
        private readonly float inputMax = 1f;
        private readonly float outputMin;
        private readonly float outputMax = 1f;
        private readonly bool derivative;
        private readonly float interpRate = 1f;

        private float written;
        private bool hasWritten;

        public RemapCPtoCP(ParticleDefinitionParser parse) : base(parse)
        {
            inputControlPoint = parse.Int32("m_nInputControlPoint", inputControlPoint);
            outputControlPoint = parse.Int32("m_nOutputControlPoint", outputControlPoint);
            inputField = parse.Int32("m_nInputField", inputField);
            outputField = parse.Int32("m_nOutputField", outputField);
            inputMin = parse.Float("m_flInputMin", inputMin);
            inputMax = parse.Float("m_flInputMax", inputMax);
            outputMin = parse.Float("m_flOutputMin", outputMin);
            outputMax = parse.Float("m_flOutputMax", outputMax);
            derivative = parse.Boolean("m_bDerivative", derivative);
            interpRate = parse.Float("m_flInterpRate", interpRate);
        }

        public override void Reset()
        {
            written = 0f;
            hasWritten = false;
        }

        public override void Operate(ref ParticleSystemState particleSystemState, float frameTime)
        {
            // The control point writer takes the field index unsigned and rejects anything above
            // three, and index 3 addresses a component the position vector does not have
            if (outputControlPoint < 0 || outputField < 0 || outputField > 2)
            {
                return;
            }

            var point = particleSystemState.GetControlPoint(inputControlPoint);
            var input = derivative
                ? point.Velocity.GetComponent(inputField)
                : point.Position.GetComponent(inputField);
            var target = MathUtils.RemapValClamped(input, inputMin, inputMax, outputMin, outputMax);

            if (!hasWritten || interpRate <= 0f)
            {
                written = target;
            }
            else
            {
                written += (target - written) * MathUtils.Saturate(interpRate * frameTime);
            }

            hasWritten = true;
            particleSystemState.SetControlPointValueComponent(outputControlPoint, outputField, written);
        }
    }
}
