using Deadlock.Particles.Utils;

namespace Deadlock.Particles.Operators
{
    internal readonly record struct ModelPoint(int Index, System.Numerics.Vector3 Position, System.Numerics.Vector3 Offset);
}

namespace Deadlock.Particles.Initializers
{
    using Vector3 = System.Numerics.Vector3;

    internal sealed class CreateOnModel : ParticleFunctionInitializer
    {
        private readonly int point;
        private readonly bool bones;
        private readonly IVectorProvider scale;

        public CreateOnModel(ParticleDefinitionParser parse) : base(parse)
        {
            point = parse.Int32("m_nControlPointNumber");
            if (parse.Data.GetSubCollection("m_modelInput") is { IsCollection: true } model)
                point = model.GetStringProperty("m_nType", "PM_TYPE_CONTROL_POINT") == "PM_TYPE_CONTROL_POINT"
                    ? parse.Nested(model).Int32("m_nControlPoint") : -1;
            bones = parse.Boolean("m_bUseBones");
            scale = parse.VectorProvider("m_vecHitBoxScale", new LiteralVectorProvider(Vector3.One));
        }

        public override ulong WrittenFields => FieldMask(ParticleField.Position) | FieldMask(ParticleField.PositionPrevious)
            | FieldMask(ParticleField.HitboxIndex) | FieldMask(ParticleField.HitboxOffsetPosition);

        public override Particle Initialize(ref Particle particle, ParticleCollection particles, ParticleSystemState state)
        {
            if (point is < 0 or >= 64) return particle;
            var extent = scale.NextVector(ref particle, state);
            var sample = state.GetControlPoint(point).BoundModel is { } source
                ? source.Sample(particle.UniqueParticleId, bones, extent)
                : state.ModelPoint?.Invoke(point, particle.UniqueParticleId, bones, extent);
            if (sample is not { } result) return particle;
            particle.Position = particle.PositionPrevious = result.Position;
            particle.HitboxIndex = result.Index;
            particle.HitboxOffsetPosition = result.Offset;
            return particle;
        }
    }
}
