using Deadlock;
using System;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	private static void BindEntityAttachment( MapEntity entity, GameObject child, GameObject parent )
	{
		if ( !entity.GetBool( "useLocalOffset" ) || entity.GetString( "parentAttachmentName" ) is not { Length: > 0 } name ||
			parent.GetComponent<SkinnedModelRenderer>() is not { } skin )
			return;

		var origin = entity.GetVector( "local.origin", 3, [0, 0, 0] );
		var angles = entity.GetVector( "local.angles", 3, [0, 0, 0] );
		var scales = entity.GetVector( "local.scales", 3, [1, 1, 1] );
		var follow = child.Components.Create<DeadlockMapAttachment>();
		follow.ParentRenderer = skin;
		follow.AttachmentName = name;
		follow.Offset = new Transform( new Vector3( origin[0], origin[1], origin[2] ),
			Rotation.From( angles[0], angles[1], angles[2] ), new Vector3( scales[0], scales[1], scales[2] ) );
	}

	private Model LoadEntityModel( MapEntity entity, string path, DeadlockMount mount )
	{
		if ( path is "models/particle/fireworks_null.vmdl" or "models/architecture/arch_hotel_uptown_01/arch_hotel_elevator_door_01.vmdl" ||
			(entity.Classname == "destroyable_building" && path == "models/npc/shrine_sapphire/shrine_sapphire.vmdl") ||
			!string.IsNullOrWhiteSpace( entity.GetString( "StartingAnim" ) ) ||
			!string.IsNullOrWhiteSpace( entity.GetString( "IdleAnim" ) ) )
		{
			if ( mount.LoadLegacyAnimatedModel( path, TextureLevel ) is { IsError: false } animated &&
				animated.TryGetData<DeadlockLegacySequences>( out _ ) )
				return animated;
		}

		return string.IsNullOrWhiteSpace( path ) ? null : mount.LoadModel( CompiledWorld.NormalizePath( path ), TextureLevel );
	}

	private static void ApplyEntitySequence( MapEntity entity, ModelRenderer renderer )
	{
		if ( renderer is not SkinnedModelRenderer skin ||
			!skin.Model.TryGetData<DeadlockLegacySequences>( out var sequences ) )
			return;

		// The shrine stores its idle on the model. Neither map instance sets IdleAnim.
		if ( entity.Classname == "destroyable_building" && string.IsNullOrWhiteSpace( entity.GetString( "StartingAnim" ) ) &&
			string.IsNullOrWhiteSpace( entity.GetString( "IdleAnim" ) ) && sequences.Clips.Any( c => c.Name == "idle" ) )
		{
			skin.UseAnimGraph = false;
			skin.Sequence.Name = "idle";
			skin.Sequence.Looping = true;
			return;
		}

		// Empty StartingAnim is common even on actors with an explicit seated idle.
		foreach ( var prefix in new[] { "Starting", "Idle" } )
		{
			var name = entity.GetString( prefix + "Anim" );
			if ( string.IsNullOrWhiteSpace( name ) )
				continue;

			var clip = sequences.Clips.FirstOrDefault( x => name.Equals( x.Name, StringComparison.OrdinalIgnoreCase ) );
			// The winter cooldown button still refers to the old, shorter name in the map.
			if ( clip is null && name == "button_punched_off" )
				clip = sequences.Clips.FirstOrDefault( x => x.Name == "hideout_button_cooldowns_punched_off" );
			if ( clip is null )
				continue;

			skin.UseAnimGraph = false;
			skin.Sequence.Name = clip.Name;
			skin.Sequence.Looping = entity.GetString( prefix + "AnimationLoopMode" ) switch
			{
				"ANIM_LOOP_MODE_LOOPING" => true,
				"ANIM_LOOP_MODE_NOT_LOOPING" => false,
				_ => clip.Looping
			};
			if ( entity.GetBool( "randomizecycle" ) )
				skin.GameObject.Components.Create<DeadlockRandomCycle>();
			return;
		}
	}
}
