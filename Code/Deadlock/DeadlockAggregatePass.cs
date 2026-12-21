namespace Deadlock;

/// <summary>Apply runtime material copies after the mounted scene has been deserialized.</summary>
[Hide]
public sealed class DeadlockAggregatePass : Component, Component.ExecuteInEditor
{
	[Property] public bool BloomLayer { get; set; }

	protected override void OnStart()
	{
		if ( GetComponent<ModelRenderer>() is not { } renderer ) return;
		for ( var slot = 0; slot < renderer.Materials.Count; slot++ )
		{
			var original = renderer.Materials.GetOriginal( slot );
			var copy = BloomLayer ? DeadlockBloomLayer.BloomOf( original ) : DeadlockNprOutline.OutlineOf( original );
			if ( copy is null )
			{
				renderer.Enabled = false;
				Log.Warning( $"Missing {GameObject.Name} material on {GameObject.Parent?.Name}, slot {slot}." );
				return;
			}
			renderer.Materials.SetOverride( slot, copy );
		}
	}
}
