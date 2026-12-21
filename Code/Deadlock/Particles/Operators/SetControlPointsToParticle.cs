using System;
using System.Numerics;
namespace Deadlock.Particles.Operators
{
    using Vector2 = System.Numerics.Vector2;
    using Vector3 = System.Numerics.Vector3;
    using Vector4 = System.Numerics.Vector4;

    /// <summary>
    /// Copies a run of particles onto a run of control points, one each, so child systems can hang
    /// per-particle work off them. Each control point takes the particle's position and, when asked,
    /// an orientation from the particle's velocity or normal.
    /// </summary>
    /// <remarks>
    /// <c>m_nChildGroupID</c> and <c>m_nSetParent</c> are not read: control points are shared by the
    /// whole tree in this runtime, so there is no per-group set of them to address, and every writer
    /// lands on the root either way.
    /// </remarks>
    /// <seealso href="https://s2v.app/SchemaExplorer/cs2/particles/C_OP_SetControlPointsToParticle">C_OP_SetControlPointsToParticle</seealso>
    class SetControlPointsToParticle : ParticleFunctionOperator
    {
        private readonly int firstControlPoint;
        private readonly int numControlPoints = 1;
        private readonly int firstSourcePoint;
        private readonly bool reverse;
        private readonly bool setOrientation;
        private readonly ParticleOrientationSetMode orientationMode = ParticleOrientationSetMode.PARTICLE_ORIENTATION_SET_FROM_VELOCITY;

        public SetControlPointsToParticle(ParticleDefinitionParser parse) : base(parse)
        {
            firstControlPoint = parse.Int32("m_nFirstControlPoint", firstControlPoint);
            numControlPoints = parse.Int32("m_nNumControlPoints", numControlPoints);
            firstSourcePoint = parse.Int32("m_nFirstSourcePoint", firstSourcePoint);
            reverse = parse.Boolean("m_bReverse", reverse);
            setOrientation = parse.Boolean("m_bSetOrientation", setOrientation);
            orientationMode = parse.Enum("m_nOrientationMode", orientationMode);
        }

        public override void Operate(ParticleCollection particles, float frameTime, ParticleSystemState particleSystemState, float strength)
        {
            var count = particles.Count;

            for (var i = 0; i < numControlPoints; i++)
            {
                var source = reverse ? firstSourcePoint + numControlPoints - 1 - i : firstSourcePoint + i;

                if (source < 0 || source >= count)
                {
                    continue;
                }

                ref var particle = ref particles.Current[source];
                var controlPoint = firstControlPoint + i;

                particleSystemState.SetControlPointValue(controlPoint, particle.Position);

                if (!setOrientation)
                {
                    continue;
                }

                var direction = orientationMode switch
                {
                    ParticleOrientationSetMode.PARTICLE_ORIENTATION_SET_FROM_NORMAL => particle.Normal,
                    ParticleOrientationSetMode.PARTICLE_ORIENTATION_SET_FROM_VELOCITY => particle.Velocity,
                    _ => Vector3.Zero,
                };

                if (direction != Vector3.Zero)
                {
                    particleSystemState.SetControlPointOrientation(controlPoint, MathUtils.SafeNormalize(direction));
                }
            }
        }
    }
}
