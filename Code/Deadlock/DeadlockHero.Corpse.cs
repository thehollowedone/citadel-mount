using System;

namespace Deadlock;

public sealed partial class DeadlockHero
{
	/// <summary>The body this hero left where it fell: this machine's own copy, never networked.</summary>
	private GameObject corpse;

	/// <summary>
	/// Keeps the corpse this machine draws in step with the knockout: a body on the ground from the hit that put the
	/// hero down until the respawn puts the hero back at its spawn. Every machine makes its own from the same synced
	/// health, so the corpse is local work rather than networked state.
	/// </summary>
	private void UpdateCorpse()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer ) return;
		if ( KnockedOut )
		{
			if ( !corpse.IsValid() ) corpse = LeaveCorpse();
			return;
		}

		if ( corpse.IsValid() ) corpse.Destroy();
		corpse = null;
		if ( body.IsValid() ) body.GameObject.Enabled = true;
	}

	/// <summary>
	/// The hero's own body left as a ragdoll where it stood, or null when the model carries no ragdoll to simulate.
	/// The live body is hidden for as long as the corpse exists, so the two are never drawn at once.
	/// </summary>
	private GameObject LeaveCorpse()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer ) return null;
		if ( !body.IsValid() || body.Model is not { IsValid: true } model ) return null;

		// A model with no ragdoll parts has nothing to simulate; the body stays where it fell instead.
		if ( (model.Physics?.Parts?.Count ?? 0) < 2 ) return null;

		var left = new GameObject( true, "Corpse" );
		left.NetworkMode = NetworkMode.Never;
		left.Tags.Add( "ragdoll" );
		left.WorldTransform = body.WorldTransform;

		var renderer = left.Components.Create<SkinnedModelRenderer>();
		renderer.CopyFrom( body );
		renderer.UseAnimGraph = false;

		// The skeleton the physics drives is the body's own: the pose it died in, which is what the ragdoll falls from.
		var physics = left.Components.Create<ModelPhysics>();
		physics.Model = model;
		physics.Renderer = renderer;
		physics.CopyBonesFrom( body, true );

		body.GameObject.Enabled = false;
		return left;
	}

	/// <summary>A hero taken out of the scene does not leave its corpse standing in it.</summary>
	protected override void OnDisabled()
	{
		if ( corpse.IsValid() ) corpse.Destroy();
		corpse = null;
	}
}
