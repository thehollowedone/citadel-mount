using System;
using System.Numerics;
namespace Deadlock.Particles
{
    using Vector2 = System.Numerics.Vector2;
    using Vector3 = System.Numerics.Vector3;
    using Vector4 = System.Numerics.Vector4;

    /// <summary>
    /// What a control point's orientation is set from when an operator copies particles onto it.
    /// </summary>
    /// <seealso href="https://s2v.app/SchemaExplorer/cs2/particles/ParticleOrientationSetMode_t">ParticleOrientationSetMode_t</seealso>
    public enum ParticleOrientationSetMode
    {
        /// <summary>Leave the control point's orientation alone.</summary>
        PARTICLE_ORIENTATION_SET_NONE = -1,
        /// <summary>Point the control point along the particle's velocity.</summary>
        PARTICLE_ORIENTATION_SET_FROM_VELOCITY = 0,
        /// <summary>Point the control point along the particle's normal.</summary>
        PARTICLE_ORIENTATION_SET_FROM_NORMAL = 1,
    }
}
