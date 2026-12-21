using System;
using System.Numerics;

namespace Deadlock.Particles.Operators;

using Vector3 = System.Numerics.Vector3;

internal readonly record struct ParticleBonePose(object Renderer, object Bone, Matrix4x4 World);

/// <summary>Carry particle positions with a skinned control point's hitbox or bone.</summary>
internal sealed class LockToBone : ParticleFunctionOperator
{
    private readonly int controlPoint;
    private readonly bool useBones, rigid;
    private readonly float fadeStart, fadeEnd, jumpDistance, previousScale;
    private readonly ParticleField output, outputPrevious;

    private readonly record struct Sample(ParticleBonePose Pose, Matrix4x4 Delta, bool Moved, bool Jumped);
    private Dictionary<int, Sample?> previous = new(), current = new();

    public LockToBone(ParticleDefinitionParser parse) : base(parse)
    {
        controlPoint = parse.Int32("m_nControlPointNumber");
        if (parse.Data.GetSubCollection("m_modelInput") is { IsCollection: true } model)
        {
            controlPoint = model.GetStringProperty("m_nType", "PM_TYPE_CONTROL_POINT") == "PM_TYPE_CONTROL_POINT"
                ? parse.Nested(model).Int32("m_nControlPoint") : -1;
        }
        else if (parse.Data.GetSubCollection("m_transformInput") is { IsCollection: true } transform
            && transform.GetStringProperty("m_nType", "") == "PT_TYPE_CONTROL_POINT")
        {
            controlPoint = parse.Nested(transform).Int32("m_nControlPoint");
        }

        useBones = parse.Boolean("m_bUseBones");
        rigid = parse.Boolean("m_bRigid");
        fadeStart = parse.Float("m_flLifeTimeFadeStart");
        fadeEnd = parse.Float("m_flLifeTimeFadeEnd");
        jumpDistance = parse.Float("m_flJumpThreshold", 100f);
        previousScale = parse.Float("m_flPrevPosScale", 1f);
        output = parse.ParticleField("m_nFieldOutput", ParticleField.Position);
        outputPrevious = parse.ParticleField("m_nFieldOutputPrev", ParticleField.PositionPrevious);
    }

    public override void Reset()
    {
        previous.Clear();
        current.Clear();
    }

    public override void Operate(ParticleCollection particles, float frameTime, ParticleSystemState state, float strength)
    {
        if (controlPoint is < 0 or >= 64 || particles.Count == 0)
        {
            Reset();
            return;
        }

        // One lookup per distinct index per step. Missing poses must invalidate history too.
        var source = state.GetControlPoint(controlPoint).BoundModel;
        (previous, current) = (current, previous);
        current.Clear();
        foreach (ref var particle in particles.Current)
        {
            var index = particle.HitboxIndex;
            if (index < 0)
                continue;
            if (!current.TryGetValue(index, out var sample))
            {
                sample = Prepare(index, source is null ? state.BonePose?.Invoke(controlPoint, index, useBones) : source.Pose(index, useBones));
                current[index] = sample;
            }
            // Unbound map effects, including Midtown's four barrel fires, keep moving freely.
            if (sample is not { } frame || (!rigid && !frame.Moved))
                continue;

            var weight = Math.Clamp(strength, 0f, 1f);
            if (fadeEnd > fadeStart && !frame.Jumped)
                weight *= Math.Clamp((fadeEnd - particle.NormalizedAge) / (fadeEnd - fadeStart), 0f, 1f);
            if (!rigid && frameTime > 0f && !frame.Jumped)
                weight *= Math.Clamp(particle.Age / frameTime, 0f, 1f);
            if (!(weight > 0f))
                continue;

            var position = particle.GetVector(output);
            var prior = particle.GetVector(outputPrevious);
            var target = rigid ? Vector3.Transform(particle.HitboxOffsetPosition, frame.Pose.World)
                : Vector3.Transform(position, frame.Delta);
            var priorTarget = rigid ? target : Vector3.Transform(prior, frame.Delta);
            var next = Vector3.Lerp(position, target, weight);
            var nextPrior = Vector3.Lerp(prior, priorTarget, weight * (frame.Jumped ? 1f : previousScale));
            if (!float.IsFinite(next.LengthSquared()) || !float.IsFinite(nextPrior.LengthSquared()))
                continue;
            particle.SetVector(output, next);
            particle.SetVector(outputPrevious, nextPrior);
        }
    }

    private Sample? Prepare(int index, ParticleBonePose? source)
    {
        if (source is not { } pose || !float.IsFinite(pose.World.Translation.LengthSquared())
            || !float.IsFinite(pose.World.GetDeterminant()))
            return null;

        if (!previous.TryGetValue(index, out var cached) || cached is not { } old
            || !ReferenceEquals(old.Pose.Renderer, pose.Renderer) || !ReferenceEquals(old.Pose.Bone, pose.Bone)
            || old.Pose.World == pose.World || !Matrix4x4.Invert(old.Pose.World, out var inverse))
            return new Sample(pose, Matrix4x4.Identity, false, false);

        var displacement = Vector3.DistanceSquared(old.Pose.World.Translation, pose.World.Translation);
        var jump = jumpDistance > 0 && displacement > jumpDistance * jumpDistance;
        return new Sample(pose, inverse * pose.World, true, jump);
    }
}
