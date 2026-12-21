namespace Deadlock;

/// <summary>Classify decal-only cells after the scene has recreated its renderer.</summary>
[Hide]
public sealed class DeadlockOverlayPass : Component, Component.ExecuteInEditor
{
	protected override void OnStart()
	{
		if ( GetComponent<ModelRenderer>()?.SceneObject is not { } overlay ) return;
		overlay.Flags.IsTranslucent = true;
		overlay.Flags.IsOpaque = false;
	}
}
