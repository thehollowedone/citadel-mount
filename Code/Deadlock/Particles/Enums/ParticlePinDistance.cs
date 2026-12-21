using System;
using System.Numerics;
namespace Deadlock.Particles
{
    using Vector2 = System.Numerics.Vector2;
    using Vector3 = System.Numerics.Vector3;
    using Vector4 = System.Numerics.Vector4;

    /// <summary>
    /// What a pinned particle is measured against to decide it has broken away.
    /// </summary>
    /// <seealso href="https://s2v.app/SchemaExplorer/cs2/particles/ParticlePinDistance_t">ParticlePinDistance_t</seealso>
    public enum ParticlePinDistance
    {
        /// <summary>Never break.</summary>
        PARTICLE_PIN_DISTANCE_NONE = -1,
        /// <summary>Distance to the particle beside it in emission order.</summary>
        PARTICLE_PIN_DISTANCE_NEIGHBOR = 0,
        /// <summary>Distance to the farthest particle in the collection.</summary>
        PARTICLE_PIN_DISTANCE_FARTHEST = 1,
        /// <summary>Distance to the oldest particle.</summary>
        PARTICLE_PIN_DISTANCE_FIRST = 2,
        /// <summary>Distance to the newest particle.</summary>
        PARTICLE_PIN_DISTANCE_LAST = 3,
        /// <summary>Distance to the collection's centre, control point 0.</summary>
        PARTICLE_PIN_DISTANCE_CENTER = 5,
        /// <summary>Distance to a control point.</summary>
        PARTICLE_PIN_DISTANCE_CP = 6,
        /// <summary>Distance to whichever of two control points is closer.</summary>
        PARTICLE_PIN_DISTANCE_CP_PAIR_EITHER = 7,
        /// <summary>Distance to both control points counted together.</summary>
        PARTICLE_PIN_DISTANCE_CP_PAIR_BOTH = 8,
        /// <summary>The particle's speed.</summary>
        PARTICLE_PIN_SPEED = 9,
        /// <summary>How long the collection has been running.</summary>
        PARTICLE_PIN_COLLECTION_AGE = 10,
        /// <summary>A break value at or above one.</summary>
        PARTICLE_PIN_FLOAT_VALUE = 11,
    }
}
