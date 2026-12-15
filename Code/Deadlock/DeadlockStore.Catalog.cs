namespace Deadlock;

public sealed partial class DeadlockStore
{
	// Hideout previews the full list. Midtown purchases require an implemented effect.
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
		[Property] public Dictionary<string, float> Bonuses { get; set; } = [];
	}
}
