using System;

namespace Sandbox.Mounting.Deadlock;

public sealed partial class DeadlockMount
{
	private Lazy<Dictionary<string, KVObject>> _mapSoundEvents;
	internal Dictionary<string, KVObject> MapSoundEvents => _mapSoundEvents.Value;

	internal global::Deadlock.DeadlockMapAudioSource LoadParticleSound( string eventName )
		=> MapLoader.FindParticleSound( this, eventName );

	internal const string VoiceEvents = "soundevents/vo/generated_vo_misc.vsndevts_c";
	internal const string ShopCall = "shopkeeper_hotdog_call_out_";
	internal const string ShopClose = "shopkeeper_hotdog_close_shop_";
	internal static readonly (string Category, string Bank)[] ShopPurchases =
		[("Weapon", "gun"), ("Vitality", "armor"), ("Spirit", "tech")];
	internal static string PurchasePrefix( string bank, bool seasonal ) =>
		$"shopkeeper_hotdog_{(seasonal ? "seasonal_" : "")}buy_{bank}_";
	private static readonly string[] PurchasePrefixes = ShopPurchases.SelectMany( entry =>
		new[] { PurchasePrefix( entry.Bank, false ), PurchasePrefix( entry.Bank, true ) } ).ToArray();
	internal const string Headline = "newscaster_headline_";

	internal static bool IsShopVoice( string name ) =>
		name.StartsWith( ShopCall, StringComparison.OrdinalIgnoreCase ) ||
		name.StartsWith( ShopClose, StringComparison.OrdinalIgnoreCase ) ||
		PurchasePrefixes.Any( prefix => name.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) );

	internal static bool IsMapSound( string file ) =>
		file.EndsWith( ".vsnd_c", StringComparison.OrdinalIgnoreCase ) &&
		(file.StartsWith( "sounds/ambient/", StringComparison.OrdinalIgnoreCase ) ||
		 file.StartsWith( "sounds/ambience/", StringComparison.OrdinalIgnoreCase ) ||
		 file.StartsWith( "sounds/npc/neutrals/vaults/", StringComparison.OrdinalIgnoreCase ) ||
		 // Lane troopers fight the whole round and the two heroes' casts name their events in VData.
		 file.StartsWith( "sounds/npc/trooper/", StringComparison.OrdinalIgnoreCase ) ||
		 // The midboss is the Tier1 guardian: its beam, deaths and melee all live here.
		 file.StartsWith( "sounds/npc/tier1boss/", StringComparison.OrdinalIgnoreCase ) ||
		 file.StartsWith( "sounds/abilities/abrams/", StringComparison.OrdinalIgnoreCase ) ||
		 file.StartsWith( "sounds/abilities/kelvin/", StringComparison.OrdinalIgnoreCase ) ||
		 file.StartsWith( "sounds/abilities/gigawatt/", StringComparison.OrdinalIgnoreCase ) ||
		 file.StartsWith( "sounds/abilities/warden/", StringComparison.OrdinalIgnoreCase ) ||
		 file.StartsWith( "sounds/abilities/bebop/", StringComparison.OrdinalIgnoreCase ) ||
		 file.StartsWith( "sounds/abilities/forge/", StringComparison.OrdinalIgnoreCase ) ||
		 file.StartsWith( "sounds/abilities/haze/", StringComparison.OrdinalIgnoreCase ) ||
		 file.StartsWith( "sounds/abilities/inferno/", StringComparison.OrdinalIgnoreCase ) ||
		 file.StartsWith( "sounds/abilities/lash/", StringComparison.OrdinalIgnoreCase ) ||
		 file.StartsWith( "sounds/world/vault/", StringComparison.OrdinalIgnoreCase ) ||
		 file.StartsWith( "sounds/mods/weapon/lucky/lucky_proc_", StringComparison.OrdinalIgnoreCase ) ||
		 file.Equals( "sounds/mods/weapon/active_reload/item_active_reload_window_entered.vsnd_c", StringComparison.OrdinalIgnoreCase ) ||
		 file.StartsWith( "sounds/music/", StringComparison.OrdinalIgnoreCase ) ||
		 file.StartsWith( "sounds/ui/ui_shop_", StringComparison.OrdinalIgnoreCase ) ||
		 file.StartsWith( "sounds/vo/newscaster/" + Headline, StringComparison.OrdinalIgnoreCase ) ||
		 file.StartsWith( "sounds/gameplay/orbs/xp_orb_hit_", StringComparison.OrdinalIgnoreCase ) ||
		 // Every hit-indicator send sound, lethal and not: the damage numbers play these by path.
		 file.StartsWith( "sounds/hit_indicators/damage_send_", StringComparison.OrdinalIgnoreCase ) ||
		 file.StartsWith( "sounds/physics/bullet_impacts/hit_shield_", StringComparison.OrdinalIgnoreCase ) ||
		 file.Equals( "sounds/player/healing_overtime_start.vsnd_c", StringComparison.OrdinalIgnoreCase ) ||
		 (file.StartsWith( "sounds/vo/shopkeeper/", StringComparison.OrdinalIgnoreCase ) &&
		  IsShopVoice( file["sounds/vo/shopkeeper/".Length..] )) ||
		 file.StartsWith( "sounds/seasonal/winter/model_train/", StringComparison.OrdinalIgnoreCase ) ||
		 file.StartsWith( "sounds/player/movement/shared/surface_sweeteners/hard_impact/footstep_hard_snow_", StringComparison.OrdinalIgnoreCase ) ||
		 file.StartsWith( "sounds/gameplay/hideout_ball/", StringComparison.OrdinalIgnoreCase ) ||
		 file.StartsWith( "sounds/world/breakables/pottery/glass_pottery_large_break", StringComparison.OrdinalIgnoreCase ) ||
		 file.StartsWith( "sounds/gameplay/powerups/", StringComparison.OrdinalIgnoreCase ) ||
		 file.StartsWith( "sounds/world/powerup/", StringComparison.OrdinalIgnoreCase ) ||
		 file.StartsWith( "sounds/world/basketball/", StringComparison.OrdinalIgnoreCase ) ||
		 file.StartsWith( "sounds/world/teleport/", StringComparison.OrdinalIgnoreCase ) ||
		 file.Equals( "sounds/gameplay/chinatown_bell_ring_01.vsnd_c", StringComparison.OrdinalIgnoreCase ) ||
		 // The midboss reward's pickup shatter; the event itself is in the mounted gameplay file.
		 file.Equals( "sounds/gameplay/rejuv_shatter.vsnd_c", StringComparison.OrdinalIgnoreCase ) ||
		 file.Equals( "sounds/abilities/dynamo/dynamo_a3_heal_loop.vsnd_c", StringComparison.OrdinalIgnoreCase ) ||
		 file.StartsWith( "sounds/abilities/ratking/ratking_nibble_", StringComparison.OrdinalIgnoreCase ) ||
		 file.StartsWith( "sounds/abilities/drifter/a4/drifter_darkness_aura_enter_", StringComparison.OrdinalIgnoreCase ) ||
		 file.StartsWith( "sounds/gameplay/obscured/", StringComparison.OrdinalIgnoreCase ));

	private void RegisterAudio( MountContext context )
	{
		// Both scene entities and particle renderers read the same event definitions.
		_mapSoundEvents = new( () => MapLoader.ReadSoundEvents( this ) );
		// Game code asks for cues by event name. Reading Current at call time ties the answer
		// to the live mount, so after a shutdown the hook resolves to nothing stale.
		global::Deadlock.DeadlockMapAudio.ResolveEvent = name => Current is { } host ? MapLoader.FindParticleSound( host, name ) : null;
		foreach ( var file in _files.Keys.Where( IsMapSound ) )
			context.Add( ResourceType.Sound, file[..^2], new MapSoundLoader( file ) );
	}

	internal IEnumerable<string> MapSoundEventFiles() => _files.Keys.Where( file =>
		file.EndsWith( ".vsndevts_c", StringComparison.OrdinalIgnoreCase ) &&
		(file.StartsWith( "soundevents/ambience/", StringComparison.OrdinalIgnoreCase ) ||
		 file.StartsWith( "soundevents/base/", StringComparison.OrdinalIgnoreCase ) ||
		 file.Equals( "soundevents/world_ambient_emitters.vsndevts_c", StringComparison.OrdinalIgnoreCase ) ||
		 file.Equals( "soundevents/hero/dynamo.vsndevts_c", StringComparison.OrdinalIgnoreCase ) ||
		 file.Equals( "soundevents/hero/abrams.vsndevts_c", StringComparison.OrdinalIgnoreCase ) ||
		 file.Equals( "soundevents/hero/kelvin.vsndevts_c", StringComparison.OrdinalIgnoreCase ) ||
		 file.Equals( "soundevents/hero/gigawatt.vsndevts_c", StringComparison.OrdinalIgnoreCase ) ||
		 file.Equals( "soundevents/hero/warden.vsndevts_c", StringComparison.OrdinalIgnoreCase ) ||
		 file.Equals( "soundevents/hero/bebop.vsndevts_c", StringComparison.OrdinalIgnoreCase ) ||
		 file.Equals( "soundevents/hero/forge.vsndevts_c", StringComparison.OrdinalIgnoreCase ) ||
		 file.Equals( "soundevents/hero/haze.vsndevts_c", StringComparison.OrdinalIgnoreCase ) ||
		 file.Equals( "soundevents/hero/inferno.vsndevts_c", StringComparison.OrdinalIgnoreCase ) ||
		 file.Equals( "soundevents/hero/lash.vsndevts_c", StringComparison.OrdinalIgnoreCase ) ||
		 file.Equals( "soundevents/npc/troopers.vsndevts_c", StringComparison.OrdinalIgnoreCase ) ||
		 // The midboss (npc_super_neutral) beams with the Tier1 guardian's sound.
		 file.Equals( "soundevents/npc/guardians.vsndevts_c", StringComparison.OrdinalIgnoreCase ) ||
		 file.Equals( "soundevents/npc/neut_vaults.vsndevts_c", StringComparison.OrdinalIgnoreCase ) ||
		 file.Equals( "soundevents/npc/neut_bugs.vsndevts_c", StringComparison.OrdinalIgnoreCase ) ||
		 file.Equals( "soundevents/world.vsndevts_c", StringComparison.OrdinalIgnoreCase ) ||
		 file.Equals( "soundevents/breakables.vsndevts_c", StringComparison.OrdinalIgnoreCase ) ||
		 file.Equals( "soundevents/player.vsndevts_c", StringComparison.OrdinalIgnoreCase ) ||
		 file.Equals( "soundevents/hero/_shared.vsndevts_c", StringComparison.OrdinalIgnoreCase ) ||
		 file.Equals( "soundevents/powerups.vsndevts_c", StringComparison.OrdinalIgnoreCase ) ||
		 file.Equals( "soundevents/music.vsndevts_c", StringComparison.OrdinalIgnoreCase ) ||
		 file.Equals( "soundevents/ui.vsndevts_c", StringComparison.OrdinalIgnoreCase ) ||
		 file.Equals( VoiceEvents, StringComparison.OrdinalIgnoreCase ) ||
		 file.Equals( "soundevents/gameplay.vsndevts_c", StringComparison.OrdinalIgnoreCase )) );
}
