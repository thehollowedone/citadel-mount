using Deadlock.Particles.Operators;
using BoneMatrix = System.Numerics.Matrix4x4;
using Quaternion = System.Numerics.Quaternion;

namespace Deadlock;

public sealed partial class DeadlockParticleEffect
{
	private ModelPoint? ResolveModelPoint( int point, int seed, bool useBones, System.Numerics.Vector3 sample )
	{
		if ( point is < 0 or >= 64 ) return null;
		var target = point < ControlPoints.Count ? ControlPoints[point] : null;
		if ( !target.IsValid() && point == 0 ) target = GameObject;
		if ( !target.IsValid() ) return null;
		var skin = target.GetComponent<SkinnedModelRenderer>() ?? target.GetComponentInChildren<SkinnedModelRenderer>();
		if ( !skin.IsValid() || skin.Model is not { IsValid: true, IsError: false } model ) return null;
		var boxes = useBones ? null : model.HitboxSet?.All;
		int count = boxes is { Count: > 0 } ? boxes.Count : model.Bones.AllBones.Count;
		if ( count == 0 ) return null;
		var index = (seed & int.MaxValue) % count;
		var box = boxes is { Count: > 0 } ? boxes[index] : null;
		var bone = box is not null ? box.Bone : model.Bones.AllBones[index];
		if ( bone is null || !skin.TryGetBoneTransform( bone, out var pose ) ) return null;
		var offset = SampleOffset( box, sample );
		return new ModelPoint( index, pose.PointToWorld( offset ), offset );
	}

	internal static Vector3 SampleOffset( HitboxSet.Box box, System.Numerics.Vector3 sample )
	{
		var offset = Vector3.Zero;
		if ( box is HitboxSet.Box hit )
		{
			var center = hit.Shape switch
			{
				BBox bounds => bounds.Center,
				Capsule capsule => (capsule.CenterA + capsule.CenterB) * .5f,
				Cone cone => (cone.CenterA + cone.CenterB) * .5f,
				Sphere sphere => sphere.Center,
				_ => Vector3.Zero
			};
			offset = center + (hit.RandomPointInside - center) * (Vector3)sample;
		}
		return offset;
	}

	private ParticleBonePose? ResolveBonePose( int point, int index, bool useBones )
	{
		if ( point is < 0 or >= 64 || index < 0 )
			return null;

		var target = point < ControlPoints.Count ? ControlPoints[point] : null;
		if ( !target.IsValid() && point == 0 )
			target = GameObject;
		if ( !target.IsValid() )
			return null;

		// NPCs often keep their renderer on a body child. Don't search unrelated scene objects.
		var skin = target.GetComponent<SkinnedModelRenderer>() ?? target.GetComponentInChildren<SkinnedModelRenderer>();
		if ( !skin.IsValid() || skin.Model is not { IsValid: true, IsError: false } model )
			return null;

		var boxes = useBones ? null : model.HitboxSet?.All;
		var bones = model.Bones.AllBones;
		var bone = boxes is { Count: > 0 }
			? (index < boxes.Count ? boxes[index].Bone : null)
			: (index < bones.Count ? bones[index] : null);
		if ( bone is null || !skin.TryGetBoneTransform( bone, out var pose ) )
			return null;

		return BonePose( skin, bone, pose );
	}

	internal static ParticleBonePose BonePose( object skin, object bone, Transform pose )
	{
		var q = pose.Rotation;
		var transform = BoneMatrix.CreateScale( pose.Scale ) * BoneMatrix.CreateFromQuaternion( new Quaternion( q.x, q.y, q.z, q.w ) )
			* BoneMatrix.CreateTranslation( pose.Position );
		return new ParticleBonePose( skin, bone, transform );
	}
}
