namespace Deadlock;

/// <summary>
/// A room-sized batch of translucent artwork can contain the camera and sort
/// in front of a nearby smoke card. Draw these additive cards after the batch,
/// with the regular scene depth test and before tone mapping.
/// </summary>
[Title( "Deadlock Smoke Card" ), Category( "Deadlock" )]
public sealed partial class DeadlockSmokeCard : Component
{
	private readonly DeadlockTranslucentPass pass = new( "Deadlock Smoke Card", 0 );
	private ModelRenderer card;

	protected override void OnPreRender()
	{
		pass.Begin( Scene );
		if ( !card.IsValid() ) card = GetComponent<ModelRenderer>();
		pass.Draw( card );
	}

	protected override void OnDisabled() => pass.Detach();
}
