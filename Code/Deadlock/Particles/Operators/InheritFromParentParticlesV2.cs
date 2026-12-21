using System;
using Deadlock.Particles.Utils;

namespace Deadlock.Particles.Operators
{
    using Vector3 = System.Numerics.Vector3;

    sealed class InheritFromParentParticlesV2 : ParticleFunctionOperator
    {
        private readonly ParticleField field;
        private readonly float scale;
        private readonly bool vector;

        public InheritFromParentParticlesV2(ParticleDefinitionParser parse) : base(parse)
        {
            field = parse.ParticleField("m_nFieldOutput", ParticleField.Radius);
            scale = parse.Float("m_flScale", 1f);
            vector = field.FieldType() == "vector";
        }

        public override void Operate(ParticleCollection particles, float frameTime, ParticleSystemState state, float strength)
        {
            if (state.ParentSystem?.Data is not { } data || strength <= 0f) return;
            var parents = data.CurrentParticles;
            if (parents.IsEmpty) return;

            var weight = MathUtils.Saturate(strength);
            foreach (ref var child in particles.Current)
            {
                var id = child.ParentParticleId;
                if (id == -1) continue;
                var index = child.ParentParticleIndex;
                if ((uint)index >= (uint)parents.Length || parents[index].ParticleId != id)
                {
                    // Pruning preserves birth order. Recover the birth counter using
                    // this collection's seed offset. A reused slot is a different parent.
                    var birth = unchecked(id - (parents[0].ParticleId - parents[0].UniqueParticleId));
                    int low = 0, high = parents.Length;
                    while (low < high)
                    {
                        int mid = low + (high - low) / 2;
                        if (parents[mid].UniqueParticleId < birth) low = mid + 1;
                        else high = mid;
                    }
                    if (low == parents.Length || parents[low].ParticleId != id) continue;
                    index = low;
                    if (child.ParentParticleIndex >= 0) child.ParentParticleIndex = index;
                }

                ref var parent = ref parents[index];
                if (vector)
                {
                    var target = parent.GetVector(field) * scale;
                    if (field is ParticleField.Color or ParticleField.GlowRgb)
                        target = Vector3.Clamp(target, Vector3.Zero, Vector3.One);
                    child.SetVector(field, Vector3.Lerp(child.GetVector(field), target, weight));
                }
                else
                {
                    var target = parent.GetScalar(field) * scale;
                    if (field is ParticleField.Alpha or ParticleField.AlphaAlternate)
                        target = MathUtils.Saturate(target);
                    var current = child.GetScalar(field);
                    child.SetScalar(field, current + (target - current) * weight);
                }
            }
        }
    }
}
