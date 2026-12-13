using Deadlock;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	private void BuildVents( GameObject root, List<(MapEntity Entity, GameObject GameObject)> entities )
	{
		var cover = new List<Collider>();
		var steam = new List<Collider>();
		var plumes = entities.Where( x => x.Entity.Classname == "info_particle_system" &&
			x.Entity.GetString( "effect_name" ) == "particles/environment/street_steam_02.vpcf" &&
			x.Entity.GetBool( "start_active" ) ).Select( x => x.GameObject.WorldPosition ).ToArray();
		foreach ( var (entity, go) in entities )
		{
			if ( entity.Classname is not ("citadel_invis_volume" or "citadel_obscured_volume") ||
				entity.GetBool( "StartDisabled" ) || !string.IsNullOrEmpty( entity.GetString( "filtername" ) ) ||
				go.GetComponent<ModelCollider>( true ) is not { IsTrigger: true } brush ) continue;
			var key = entity.GetString( "modifier_name" );
			// Midtown's unnamed brushes are authored around street steam. Don't infer a
			// modifier for arbitrary invisibility volumes elsewhere.
			if ( entity.Classname == "citadel_invis_volume" && (key == "modifier_invis_bush" ||
				(string.IsNullOrEmpty( key ) && plumes.Any( p => p.DistanceSquared( go.WorldPosition ) <= 64 * 64 ))) )
				cover.Add( brush );
			if ( entity.Classname == "citadel_obscured_volume" && key == "modifier_obscured_by_steam" )
				steam.Add( brush );
		}
		if ( cover.Count == 0 && steam.Count == 0 ) return;
		var vents = root.Components.Create<DeadlockVents>();
		static float Stat( KVObject data, string name, float fallback = 0 ) =>
			(data.GetArray( "m_vecScriptValues" ) ?? []).OfType<KVObject>()
				.FirstOrDefault( entry => entry.GetString( "m_eModifierValue" ) == name )?.GetFloat( "m_value", fallback ) ?? fallback;
		if ( Host.GetVData( "modifier_invis_bush" ) is { } bush && bush.GetString( "m_eDebuffType" ) == "MODIFIER_DEBUFF_NO" )
		{
			vents.Cover = cover;
			vents.HideTime = bush.GetFloat( "m_flHideDuration" );
			vents.Linger = bush.GetFloat( "m_flLingerDuration" );
			vents.RevealTime = bush.GetFloat( "m_flRevealDuration" );
			vents.Regen = Stat( bush, "MODIFIER_VALUE_HEALTH_REGEN_PER_SECOND" );
			vents.RegenPercent = Stat( bush, "MODIFIER_VALUE_REGEN_MAX_HEALTH_PERCENT_PER_SECOND" );
			vents.StaminaPercent = Stat( bush, "MODIFIER_VALUE_STAMINA_REGEN_PER_SECOND_PERCENTAGE" );
			vents.Enter = FindParticleSound( Host, bush.GetString( "m_sStartSound", "" ) );
			vents.Exit = FindParticleSound( Host, bush.GetString( "m_sExpiredSound", "" ) );
		}
		if ( Host.GetVData( "modifier_obscured_by_steam" ) is { } hazard &&
			hazard.GetString( "m_eDebuffType" ) == "MODIFIER_DEBUFF_ENEMY_TEAM_ONLY" )
		{
			vents.Steam = steam;
			vents.PauseRecovery = hazard.GetString( "m_nEnabledStateMask" ) == "MODIFIER_STATE_STAMINA_REGEN_PAUSED";
			vents.GravityFactor = Stat( hazard, "MODIFIER_VALUE_GRAVITY_SCALE", 1 );
			vents.SteamHide = hazard.GetFloat( "m_flHideDuration" );
			vents.SteamReveal = hazard.GetFloat( "m_flRevealDuration" );
		}
	}
}
