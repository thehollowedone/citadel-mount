namespace Deadlock;

/// <summary>A map viewpoint. Modes opt in to rendering without replacing the player's camera.</summary>
[Hide]
public sealed class DeadlockPointCamera : Component
{
	[Property] public bool Vertical { get; set; }
	[Property] public float FieldOfView { get; set; }
	[Property] public float Near { get; set; }
	[Property] public float Far { get; set; }
	/// <summary>Width divided by height for the feed target. Zero follows the screen.</summary>
	[Property] public float Aspect { get; set; }

	private GameObject mount;
	private CameraComponent lens;

	/// <summary>Get the shared local camera, initially disabled. The mode owns its render target and enable state.</summary>
	public CameraComponent GetLens()
	{
		if ( !Active || Application.IsDedicatedServer ) return null;
		if ( lens.IsValid() ) return lens;

		if ( !mount.IsValid() )
			mount = new GameObject( GameObject, true, "Local lens" ) { NetworkMode = NetworkMode.Never };
		lens = mount.Components.Create<CameraComponent>( false );
		lens.IsMainCamera = false;
		lens.FovAxis = Vertical ? CameraComponent.Axis.Vertical : CameraComponent.Axis.Horizontal;
		lens.FieldOfView = FieldOfView;
		lens.ZNear = Near;
		lens.ZFar = Far;
		lens.PostProcessAnchor = mount;
		lens.EnablePostProcessing = true;
		return lens;
	}

	protected override void OnDisabled()
	{
		if ( mount.IsValid() ) mount.Destroy();
		mount = null;
		lens = null;
	}
}
