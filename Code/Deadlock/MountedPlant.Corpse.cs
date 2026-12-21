namespace Deadlock;

/// <summary>
/// The body a camp unit leaves where it fell. It carries the ground the unit spawned on, so the next body the camp
/// puts there clears it: the moment the hero's corpse goes, when its own body is standing again.
/// </summary>
[Hide]
public sealed class MountedCampCorpse : Component
{
	internal Vector3 Home { get; set; }
}

public sealed partial class MountedPlantNpc
{
	private GameObject corpse;

	/// <summary>
	/// The body this machine draws where the unit fell, made from the one it was drawn with and gone once the camp
	/// stands there again. Never networked: each machine makes its own from the death the host broadcasts.
	/// </summary>
	private void LeaveCorpse()
	{
		if ( corpse.IsValid() || Scene.IsEditor || Application.IsDedicatedServer ) return;
		if ( !Renderer.IsValid() || Renderer.Model is not { IsValid: true } model ) return;

		var left = new GameObject( true, "Corpse" );
		left.NetworkMode = NetworkMode.Never;
		left.Tags.Add( "ragdoll" );
		// The unit's own transform carries the tier's scale, so the copy falls at the size it was drawn at.
		left.WorldTransform = Renderer.WorldTransform;

		var renderer = left.Components.Create<SkinnedModelRenderer>();
		renderer.CopyFrom( Renderer );
		renderer.UseAnimGraph = false;

		// A model with no ragdoll parts has nothing to simulate; the copy still lies where the unit fell.
		if ( (model.Physics?.Parts?.Count ?? 0) >= 2 )
		{
			var physics = left.Components.Create<ModelPhysics>();
			physics.Model = model;
			physics.Renderer = renderer;
			physics.CopyBonesFrom( Renderer, true );
		}

		var mark = left.Components.Create<MountedCampCorpse>();
		mark.Home = home;
		corpse = left;
	}

	// The death path asks the unit for the body it leaves. Leaving the unit's own object as a ragdoll would hold
	// its spawn slot, because the encounter frees a camp when its actor is destroyed, so the corpse is its own body.
	protected override GameObject CreateRagdoll()
	{
		LeaveCorpse();
		return corpse.IsValid() ? corpse : null;
	}

	// The death already reaches every machine; this is where each leaves its own body. What is sent is the cue,
	// never the corpse.
	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void CampCorpse() => LeaveCorpse();

	// Both spawns stand on the same anchor, so the camp's own body returning is what puts its corpse out.
	private void ClearReplacedCorpse()
	{
		foreach ( var mark in Scene.GetAllComponents<MountedCampCorpse>() )
			if ( mark.IsValid() && (mark.Home - home).LengthSquared < 1f ) mark.GameObject.Destroy();
	}
}
