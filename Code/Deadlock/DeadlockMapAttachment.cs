namespace Deadlock;

/// <summary>Keep an entity with an explicit attachment offset on its animated parent.</summary>
[Hide]
public sealed partial class DeadlockMapAttachment : Component, Component.ExecuteInEditor
{
	[Property] public SkinnedModelRenderer ParentRenderer { get; set; }
	[Property] public string AttachmentName { get; set; }
	[Property] public Transform Offset { get; set; } = new( Vector3.Zero );

	// Track simulation ticks even without a camera, then refresh after late animation updates.
	protected override void OnUpdate() => Follow();
	protected override void OnPreRender() => Follow();

	private void Follow()
	{
		if ( ParentRenderer.IsValid() && ParentRenderer.GameObject == GameObject.Parent &&
			ParentRenderer.GetAttachment( AttachmentName ) is { } point )
			WorldTransform = point.ToWorld( Offset );
	}
}
