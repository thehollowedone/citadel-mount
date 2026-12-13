using Deadlock.Particles.Operators;

namespace Deadlock.Particles.Renderers;

// Keep identity separate from the pooled scene slot. A new particle reusing a
// slot must not inherit the previous occupant's bone movement.
internal sealed class ParticleModelBinding( int id, SceneModel instance, Model model )
{
    public bool Matches( int particleId, SceneModel body ) => id == particleId && instance == body;

    public ModelPoint? Sample( int seed, bool useBones, System.Numerics.Vector3 extent )
    {
        if ( !instance.IsValid() ) return null;
        var boxes = useBones ? null : model.HitboxSet?.All;
        int count = boxes is { Count: > 0 } ? boxes.Count : model.Bones.AllBones.Count;
        if ( count == 0 ) return null;
        var index = (seed & int.MaxValue) % count;
        var box = boxes is { Count: > 0 } ? boxes[index] : null;
        var bone = box is null ? model.Bones.AllBones[index] : box.Bone;
        if ( bone is null ) return null;
        var offset = DeadlockParticleEffect.SampleOffset( box, extent );
        var pose = instance.GetBoneWorldTransform( bone.Index );
        return new ModelPoint( index, pose.PointToWorld( offset ), offset );
    }

    public ParticleBonePose? Pose( int index, bool useBones )
    {
        if ( !instance.IsValid() || index < 0 ) return null;
        var boxes = useBones ? null : model.HitboxSet?.All;
        var bones = model.Bones.AllBones;
        var bone = boxes is { Count: > 0 } ? (index < boxes.Count ? boxes[index].Bone : null)
            : (index < bones.Count ? bones[index] : null);
        if ( bone is null ) return null;
        return DeadlockParticleEffect.BonePose( this, bone, instance.GetBoneWorldTransform( bone.Index ) );
    }
}
