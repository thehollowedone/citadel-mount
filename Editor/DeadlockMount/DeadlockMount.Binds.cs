using System;

namespace Sandbox.Mounting.Deadlock;

public sealed partial class DeadlockMount
{
	// These live in the mount's assembly because that is where the engine registers convars from while a mount is
	// mounted, and their names are shared with every game - hence the citadel_ prefix. Values are read live each
	// possession, so a console rebind needs no restart. A value is either an input action name (the host game's own
	// rebind settings then keep applying) or raw keys joined by '+', such as "k" or "mouse4".
	[ConVar( "citadel_bind_jump", ConVarFlags.Saved, Help = "Hero verb while possessed. An action name, or keys joined by '+'. Empty reads the host game's own Jump action." )]
	public static string BindJump { get; set; } = "";

	[ConVar( "citadel_bind_dash", ConVarFlags.Saved, Help = "Hero dash while possessed. Empty reads the host game's Run action." )]
	public static string BindDash { get; set; } = "";

	[ConVar( "citadel_bind_duck", ConVarFlags.Saved, Help = "Hero crouch and slide while possessed. Empty reads the host game's Duck action." )]
	public static string BindDuck { get; set; } = "";

	[ConVar( "citadel_bind_attack", ConVarFlags.Saved, Help = "Hero primary and secondary fire while possessed. Empty reads the host game's attack1 and attack2 actions." )]
	public static string BindAttack { get; set; } = "";

	[ConVar( "citadel_bind_primary", ConVarFlags.Saved, Help = "Hero's held primary fire while possessed. Empty reads the host game's attack1 action." )]
	public static string BindPrimary { get; set; } = "";

	[ConVar( "citadel_bind_melee", ConVarFlags.Saved, Help = "Hero melee (and its parry) while possessed. Empty reads a project Melee action, else the host game's attack2." )]
	public static string BindMelee { get; set; } = "";

	[ConVar( "citadel_bind_reload", ConVarFlags.Saved, Help = "Hero reload while possessed. Empty reads the host game's Reload action." )]
	public static string BindReload { get; set; } = "";

	[ConVar( "citadel_bind_use", ConVarFlags.Saved, Help = "Hero interact while possessed; also the held key that ejects. Empty reads the host game's Use action." )]
	public static string BindUse { get; set; } = "";

	[ConVar( "citadel_bind_zoom", ConVarFlags.Saved, Help = "Hero weapon zoom while possessed. The host games have no Zoom action, so name keys to use it, e.g. citadel_bind_zoom mouse4." )]
	public static string BindZoom { get; set; } = "";

	[ConVar( "citadel_bind_ability1", ConVarFlags.Saved, Help = "Hero ability 1 while possessed. Empty reads the host game's Slot1 action." )]
	public static string BindAbility1 { get; set; } = "";

	[ConVar( "citadel_bind_ability2", ConVarFlags.Saved, Help = "Hero ability 2 while possessed. Empty reads the host game's Slot2 action." )]
	public static string BindAbility2 { get; set; } = "";

	[ConVar( "citadel_bind_ability3", ConVarFlags.Saved, Help = "Hero ability 3 while possessed. Empty reads the host game's Slot3 action." )]
	public static string BindAbility3 { get; set; } = "";

	[ConVar( "citadel_bind_ability4", ConVarFlags.Saved, Help = "Hero ability 4 (the ultimate) while possessed. Empty reads the host game's Slot4 action." )]
	public static string BindAbility4 { get; set; } = "";

	[ConVar( "citadel_bind_item1", ConVarFlags.Saved, Help = "Item active 1 while possessed. Unbound until this names an action or keys, e.g. citadel_bind_item1 z." )]
	public static string BindItem1 { get; set; } = "";

	[ConVar( "citadel_bind_item2", ConVarFlags.Saved, Help = "Item active 2 while possessed. Unbound until this names an action or keys." )]
	public static string BindItem2 { get; set; } = "";

	[ConVar( "citadel_bind_item3", ConVarFlags.Saved, Help = "Item active 3 while possessed. Unbound until this names an action or keys." )]
	public static string BindItem3 { get; set; } = "";

	[ConVar( "citadel_bind_item4", ConVarFlags.Saved, Help = "Item active 4 while possessed. Unbound until this names an action or keys." )]
	public static string BindItem4 { get; set; } = "";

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
			"citadel_bind_eject" => BindEject,
			_ => null,
		};
	}
}
