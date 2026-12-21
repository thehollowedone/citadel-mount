namespace Deadlock;

/// <summary>Midtown shop presentation. The host mode owns availability and item limits.</summary>
public sealed class DeadlockDealer : Component
{
	[Property] public GameObject Items { get; set; }
	[Property] public GameObject ClosedSign { get; set; }
	[Property] public GameObject Shutter { get; set; }
	[Property] public GameObject Glow { get; set; }
	[Property] public ModelCollider Volume { get; set; }
	public bool Open => Active && Items.IsValid() && Items.Enabled && Glow.IsValid() && Glow.Enabled &&
		Shutter.IsValid() && !Shutter.Enabled && ClosedSign.IsValid() && !ClosedSign.Enabled;

	public void OnItemLimitChanged() => SetAvailable( true );

	internal void SetAvailable( bool available )
	{
		if ( !Networking.IsHost || (available && !Active) || !Items.IsValid() || !ClosedSign.IsValid() ||
			!Shutter.IsValid() || !Glow.IsValid() ) return;
		Shutter.Enabled = ClosedSign.Enabled = !available;
		Items.Enabled = Glow.Enabled = available;
	}
}
