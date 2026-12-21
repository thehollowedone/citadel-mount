using System;
using System.Numerics;
namespace Deadlock.Particles
{
    using Vector2 = System.Numerics.Vector2;
    using Vector3 = System.Numerics.Vector3;
    using Vector4 = System.Numerics.Vector4;

    /// <summary>
    /// Which particle of a collection an operator reads as its reference.
    /// </summary>
    /// <seealso href="https://s2v.app/SchemaExplorer/cs2/particles/ParticleSelection_t">ParticleSelection_t</seealso>
    public enum ParticleSelection
    {
        /// <summary>The oldest live particle, the first the collection still holds.</summary>
        PARTICLE_SELECTION_FIRST = 0,
        /// <summary>The newest live particle, the last the collection holds.</summary>
        PARTICLE_SELECTION_LAST = 1,
        /// <summary>The particle at the authored number.</summary>
        PARTICLE_SELECTION_NUMBER = 2,
    }
}
