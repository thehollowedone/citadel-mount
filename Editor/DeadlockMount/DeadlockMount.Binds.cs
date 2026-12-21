using System;

namespace Sandbox.Mounting.Deadlock;

public sealed partial class DeadlockMount
{
	// These live in the mount's assembly because that is where the engine registers convars from while a mount is
	// mounted, and their names are shared with every game - hence the citadel_ prefix. Values are read live each
	// possession, so a console rebind needs no restart. A value is either an input action name (the host game's own
	// rebind settings then keep applying) or raw keys joined by '+', such as "k" or "mouse4".
	//
	// Empty follows Deadlock's own keys, from the DEFAULT template in its cfg/citadel_keys.lst; the engine's +jump,
	// +attack and +attack2 are not in that table and keep the engine's keys. Only the verbs whose s&box action is
	// not one the sandbox needs (jump, dash, crouch, fire, reload, aim) still read that action too, which is the
	// gamepad's route to them.
	[ConVar( "citadel_bind_jump", ConVarFlags.Saved, Help = "Hero jump while possessed. Empty reads SPACE." )]
	public static string BindJump { get; set; } = "";

	[ConVar( "citadel_bind_dash", ConVarFlags.Saved, Help = "Hero dash while possessed. Empty reads SHIFT, the game's Roll." )]
	public static string BindDash { get; set; } = "";

	[ConVar( "citadel_bind_duck", ConVarFlags.Saved, Help = "Hero crouch and slide while possessed. Empty reads CTRL, the game's Crouch." )]
	public static string BindDuck { get; set; } = "";

	[ConVar( "citadel_bind_attack", ConVarFlags.Saved, Help = "Hero fire while possessed. Empty reads MOUSE1, the game's Attack." )]
	public static string BindAttack { get; set; } = "";

	[ConVar( "citadel_bind_primary", ConVarFlags.Saved, Help = "Hero's held fire while possessed. Empty reads MOUSE1." )]
	public static string BindPrimary { get; set; } = "";

	[ConVar( "citadel_bind_melee", ConVarFlags.Saved, Help = "Hero melee while possessed; hold it for heavy. Empty reads Q, the game's melee." )]
	public static string BindMelee { get; set; } = "";

	[ConVar( "citadel_bind_parry", ConVarFlags.Saved, Help = "Hero parry, and the throw of a carried urn, while possessed. Empty reads F, the game's HeldItem." )]
	public static string BindParry { get; set; } = "";

	[ConVar( "citadel_bind_reload", ConVarFlags.Saved, Help = "Hero reload while possessed. Empty reads R, the game's Reload." )]
	public static string BindReload { get; set; } = "";

	[ConVar( "citadel_bind_use", ConVarFlags.Saved, Help = "Hero interact while possessed, and the held key that ejects. Empty reads E, the game's interact." )]
	public static string BindUse { get; set; } = "";

	[ConVar( "citadel_bind_zoom", ConVarFlags.Saved, Help = "Hero aim down sights. Empty reads MOUSE2, the game's ADS." )]
	public static string BindZoom { get; set; } = "";

	[ConVar( "citadel_bind_ability1", ConVarFlags.Saved, Help = "Hero ability 1 while possessed. Empty reads 1, the game's first ability." )]
	public static string BindAbility1 { get; set; } = "";

	[ConVar( "citadel_bind_ability2", ConVarFlags.Saved, Help = "Hero ability 2 while possessed. Empty reads 2." )]
	public static string BindAbility2 { get; set; } = "";

	[ConVar( "citadel_bind_ability3", ConVarFlags.Saved, Help = "Hero ability 3 while possessed. Empty reads 3." )]
	public static string BindAbility3 { get; set; } = "";

	[ConVar( "citadel_bind_ability4", ConVarFlags.Saved, Help = "Hero ability 4 (the ultimate) while possessed. Empty reads 4." )]
	public static string BindAbility4 { get; set; } = "";

	[ConVar( "citadel_bind_item1", ConVarFlags.Saved, Help = "Item active 1 while possessed. Empty reads Z, the game's first item." )]
	public static string BindItem1 { get; set; } = "";

	[ConVar( "citadel_bind_item2", ConVarFlags.Saved, Help = "Item active 2 while possessed. Empty reads X." )]
	public static string BindItem2 { get; set; } = "";

	[ConVar( "citadel_bind_item3", ConVarFlags.Saved, Help = "Item active 3 while possessed. Empty reads C." )]
	public static string BindItem3 { get; set; } = "";

	[ConVar( "citadel_bind_item4", ConVarFlags.Saved, Help = "Item active 4 while possessed. Empty reads V." )]
	public static string BindItem4 { get; set; } = "";

	[ConVar( "citadel_bind_upgrade1", ConVarFlags.Saved, Help = "Trains ability 1, or buys its next rank, while possessed. Empty reads ALT+1, the game's AbilityUpgrade1." )]
	public static string BindUpgrade1 { get; set; } = "";

	[ConVar( "citadel_bind_upgrade2", ConVarFlags.Saved, Help = "Trains ability 2, or buys its next rank, while possessed. Empty reads ALT+2." )]
	public static string BindUpgrade2 { get; set; } = "";

	[ConVar( "citadel_bind_upgrade3", ConVarFlags.Saved, Help = "Trains ability 3, or buys its next rank, while possessed. Empty reads ALT+3." )]
	public static string BindUpgrade3 { get; set; } = "";

	[ConVar( "citadel_bind_upgrade4", ConVarFlags.Saved, Help = "Trains ability 4 (the ultimate), or buys its next rank, while possessed. Empty reads ALT+4." )]
	public static string BindUpgrade4 { get; set; } = "";

	[ConVar( "citadel_bind_eject", ConVarFlags.Saved, Help = "Press to leave a possessed hero. Empty means only the held-use eject works." )]
	public static string BindEject { get; set; } = "";

	/// <summary>
	/// Hands the bind convars to the hero's input layer. The hero code runs in whichever game mounted this, and
	/// cannot reference the mount assembly, so it reads through this delegate like it reads the hero list.
	/// </summary>
	private void RegisterBinds()
	{
		global::Deadlock.HeroBinds.Read = name => name switch
		{
			"citadel_bind_jump" => BindJump,
			"citadel_bind_dash" => BindDash,
			"citadel_bind_duck" => BindDuck,
			"citadel_bind_attack" => BindAttack,
			"citadel_bind_primary" => BindPrimary,
			"citadel_bind_melee" => BindMelee,
			"citadel_bind_parry" => BindParry,
			"citadel_bind_reload" => BindReload,
			"citadel_bind_use" => BindUse,
			"citadel_bind_zoom" => BindZoom,
			"citadel_bind_ability1" => BindAbility1,
			"citadel_bind_ability2" => BindAbility2,
			"citadel_bind_ability3" => BindAbility3,
			"citadel_bind_ability4" => BindAbility4,
			"citadel_bind_item1" => BindItem1,
			"citadel_bind_item2" => BindItem2,
			"citadel_bind_item3" => BindItem3,
			"citadel_bind_item4" => BindItem4,
			"citadel_bind_upgrade1" => BindUpgrade1,
			"citadel_bind_upgrade2" => BindUpgrade2,
			"citadel_bind_upgrade3" => BindUpgrade3,
			"citadel_bind_upgrade4" => BindUpgrade4,
			"citadel_bind_eject" => BindEject,
			_ => null,
		};
	}
}
