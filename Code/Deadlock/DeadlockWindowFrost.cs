namespace Deadlock;

/// <summary>Composite the ice after exterior translucent surfaces, before smoke and tone mapping.</summary>
[Hide]
public sealed partial class DeadlockWindowFrost : Component
{
	[Property] public List<ModelRenderer> Panes { get; set; } = [];
	private readonly DeadlockTranslucentPass pass = new( "Deadlock Window Frost", -1 );

	protected override void OnPreRender()
	{
		pass.Begin( Scene );
		foreach ( var pane in Panes ) pass.Draw( pane );
	}

	protected override void OnDisabled() => pass.Detach();
}
