using Deadlock.Particles.Utils;

namespace Deadlock.Particles.Initializers;

sealed class InitFromParentKilled(ParticleDefinitionParser parse) : ParticleFunctionInitializer(parse)
{
    private readonly ParticleField attribute = parse.ParticleField("m_nAttributeToCopy", ParticleField.Position);

    public override ulong WrittenFields => FieldMask(attribute);

    public override bool SetsPreviousPosition(ParticleSystemState state)
        => attribute == ParticleField.PositionPrevious && state.ParentSystem?.Data?.Deaths?.Count > state.KilledParentIndex;

    public override Particle Initialize(ref Particle particle, ParticleCollection particles, ParticleSystemState state)
    {
        var deaths = state.ParentSystem?.Data?.Deaths;
        if (deaths == null || state.KilledParentIndex >= deaths.Count)
            return particle;

        var source = deaths[state.KilledParentIndex];
        if (attribute.FieldType() == "vector")
            particle.SetVector(attribute, source.GetVector(attribute));
        else
            particle.SetScalar(attribute, source.GetScalar(attribute));
        return particle;
    }
}
