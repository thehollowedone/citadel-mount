namespace Deadlock.Particles.Operators;

// Each trail reads the same CP number from its own state. Sending all points to
// every child would put every trail on the first spark.
sealed class SetPerChildControlPoint(ParticleDefinitionParser parse) : ParticleFunctionOperator(parse)
{
    private readonly int group = parse.Int32("m_nChildGroupID", 0);
    private readonly int first = parse.Int32("m_nFirstControlPoint", 0);
    private readonly int count = parse.Int32("m_nNumControlPoints", 1);
    private readonly bool useLiveCount = parse.Boolean("m_bNumBasedOnParticleCount", false);
    private readonly List<ParticleSystemState> children = [];

    public override void Operate(ParticleCollection particles, float frameTime, ParticleSystemState state, float strength)
    {
        children.Clear();
        state.Data?.CollectChildStatesInGroup(group, children);
        var limit = System.Math.Min(children.Count, particles.Count);
        if (!useLiveCount) limit = System.Math.Min(limit, count);
        for (int i = 0; i < limit; i++)
            children[i].OverrideControlPoint(first).Position = particles.Current[i].Position;
    }
}
