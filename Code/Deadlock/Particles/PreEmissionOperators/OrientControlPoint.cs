namespace Deadlock.Particles.PreEmissionOperators;

internal sealed class OrientControlPoint : ParticleFunctionPreEmissionOperator
{
    private readonly int input, output;

    public OrientControlPoint(ParticleDefinitionParser parse) : base(parse)
    {
        input = parse.Int32("m_nInputCP", 1);
        output = parse.Int32("m_nOutputCP", 0);
    }

    public override void Operate(ref ParticleSystemState state, float frameTime)
    {
        if (input is < 0 or >= 64 || output is < 0 or >= 64) return;
        var direction = state.GetControlPoint(input).Position;
        if (state.DirectionControlPoint != input)
            direction -= state.GetControlPoint(output).Position;
        var length = direction.LengthSquared();
        if (float.IsFinite(length) && length > 1e-10f)
            state.SetControlPointOrientation(output, direction / System.MathF.Sqrt(length));
    }
}
