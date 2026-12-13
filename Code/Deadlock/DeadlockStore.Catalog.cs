namespace Deadlock;

public sealed partial class DeadlockStore
{
	// This list can describe items the mode cannot equip. Purchase authorization
	// always goes through the host's separate Catalog and TryBuy path.
	[Property] public List<Listing> ShopItems { get; set; } = [];

	public sealed class Listing
	{
		[Property] public string Key { get; set; }
		[Property] public string Title { get; set; }
		[Property] public string Category { get; set; }
		[Property] public string IconPath { get; set; }
		[Property] public string Description { get; set; } = "";
		[Property] public string Activation { get; set; }
		[Property] public string[] Components { get; set; } = [];
		[Property] public string[] Upgrades { get; set; } = [];
		[Property] public string[] Stats { get; set; } = [];
		[Property] public int Tier { get; set; }
		[Property] public int Price { get; set; }
		[Property] public bool Active { get; set; }
		[Property] public bool Supported { get; set; }
	}
}
