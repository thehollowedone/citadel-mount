namespace Deadlock;

/// <summary>Composite dedicated doorway veils over the scene before ice and smoke.</summary>
[Hide]
public sealed partial class DeadlockVeil : Component, Component.ExecuteInEditor
{
	[Property] public List<ModelRenderer> Veils { get; set; } = [];
	private readonly DeadlockTranslucentPass pass = new( "Deadlock Veils", -2, copyFrame: true );

	protected override void OnPreRender()
	{
		pass.Begin( Scene );
		foreach ( var veil in Veils ) pass.Draw( veil );
	}

	protected override void OnDisabled() => pass.Detach();
}
