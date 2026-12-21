using Deadlock;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	private void BuildBases( List<(MapEntity Entity, GameObject GameObject)> entities )
	{
		if ( mapName != "dl_midtown" ) return;
		var boss = Host.GetVData( "npc_boss_tier3" );
		var generator = Host.GetVData( "destroyable_building" )?.GetObject( "m_PowerGenerator" );

		static GameObject Follow( DeadlockPracticeTarget target, string name, Vector3 fallback )
		{
			var anchor = new GameObject( target.GameObject, true, name );
			anchor.LocalPosition = fallback;
			if ( target.Body is SkinnedModelRenderer skin )
			{
				var follow = anchor.Components.Create<DeadlockMapAttachment>();
				follow.ParentRenderer = skin;
				follow.AttachmentName = name;
			}
			return anchor;
		}

		static void Show( GameObject parent, string path, params GameObject[] points )
		{
			if ( string.IsNullOrEmpty( path ) || DeadlockParticleSystem.Load( path ) is not { Definition: not null } system ) return;
			var fx = parent.Components.Create<DeadlockParticleEffect>( false );
			fx.Particle = system;
			fx.ControlPoints = points.ToList();
			fx.Enabled = true;
		}

		foreach ( var (entity, go) in entities )
		{
			if ( entity.Classname != "npc_boss_tier3" || go.GetComponent<DeadlockPracticeTarget>() is not { } patron ) continue;
			int team = entity.GetInt( "teamnumber" );
			if ( team is not (2 or 3) ) continue;
			string prefix = team == 2 ? "m_Amber" : "m_Sapph";
			var effigy = patron.ObjectiveAmbient = new GameObject( go, true, "Patron effigy" );
			if ( boss?.GetString( prefix + "EffigyModel" ) is { Length: > 0 } path && LoadModel( path ) is { IsError: false } model )
			{
				effigy.Components.Create<ModelRenderer>().Model = model;
				AddPassComponents( effigy, model );
			}
			Show( effigy, boss?.GetObject( "m_EffigyModifier" )?.GetString( prefix + "EffigyEffect" ) );
			var end = Follow( patron, "attach_hitloc", patron.Body.Model.Bounds.Center );
			foreach ( var (source, building) in entities )
			{
				if ( source.Classname != "destroyable_building" || source.GetInt( "teamnumber" ) != team ||
					building.GetComponent<DeadlockPracticeTarget>() is not { } shrine ) continue;
				var anchor = shrine.ObjectiveAmbient = new GameObject( building, true, "Shrine channel" );
				var center = shrine.Body.Model.Bounds.Center;
				var start = Follow( shrine, "shrine_shield_source_fx", center );
				string beam = generator?.GetString( prefix + "EffectToTitan" );
				if ( team == 2 )
				{
					Show( anchor, beam, start, end, Follow( shrine, "attach_speaker_right", center ),
						Follow( shrine, "attach_speaker_left", center ), Follow( shrine, "attach_speaker_top", center ) );
					Show( anchor, "particles/npc/shrine/shrine_amber_ambient_glyph.vpcf", start );
				}
				else
				{
					Show( anchor, beam, start, end );
					Show( anchor, "particles/npc/shrine/shrine_sapphire_ambient_smoke.vpcf", Follow( shrine, "attach_book_ambient", center ) );
				}
			}
		}
	}
}
