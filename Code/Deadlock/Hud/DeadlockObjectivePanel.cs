using System;
using System.Collections.Generic;
using Sandbox.Rendering;

namespace Deadlock;

/// <summary>
/// The objective the local hero is fighting, from hud_objective_health.vcss: a 400x75 panel 40 below the
/// top of the HUD band (700x100 for a patron), #name's 22px uppercase oracle title over a 10px black
/// shadow, the 16px .HealthBars row with its black #healthbar_background at radius 3, the 16px
/// #BackdoorProtection shield and label while the objective is protected, the 6x16 gold
/// #roar_threshold_marker at the health the objective's own roar threshold sits at, and #transformingLabel
/// once a patron has transformed.
///
/// Which objective shows is the client's own rule: damage to it inside
/// <c>citadel_hud_objective_health_idle_timeout</c>, the hero within <c>_t1_max_range</c>,
/// <c>_t2_max_range</c> or <c>_lane_max_range</c> of it, and its class inside
/// <c>citadel_hud_objective_health_enabled</c>'s level. The panel is the enemy's: its bar washes
/// colorEnemy, a friendly one offWhite and a neutral one shardColor.
///
/// The panel's bullet-shield bar has nothing to draw: no objective in scripts/npc_units.vdata carries a
/// shield pool (the walker's and guardian's m_InvulModifier is the protection dome, the target's own
/// Shield collider), so .HasBulletShield never comes true here.
/// </summary>
internal sealed class DeadlockObjectivePanel
{
	// citadel_hud_objective_health_idle_timeout, at its registered default.
	const float IdleTimeout = 7f;
	// citadel_hud_objective_health_enabled, registered as 2: "1=Shrines, Patron, Midboss. 2=T1s and T2s.
	// 3=Barracks", so the patron's plate shows, a walker's shows, and a barracks boss' waits for the
	// third level.
	const int Enabled = 2;
	// citadel_hud_objective_health_t1_max_range / _t2_max_range / _lane_max_range.
	const float Tier1Range = 1900f, Tier2Range = 2500f, LaneRange = 1000f;

	sealed class Watch
	{
		public float Seen, At = -999f;
	}

	// Damage lands on an objective without publishing an event this HUD sees, so the panel watches the
	// target's own DamageTaken move.
	readonly Dictionary<DeadlockPracticeTarget, Watch> watches = [];
	DeadlockSceneList<DeadlockPracticeTarget> targets;

	public void Draw( HudPainter hud, DeadlockHero hero, Vector2 viewport, float scale, float now )
	{
		var target = Select( hero, now );
		if ( target is null ) return;

		string kind = ClassOf( target, out float roar );
		bool titan = kind == "npc_boss_tier3";
		var panel = DeadlockHudLayout.Objective( viewport, titan );
		float root = DeadlockHudStyle.RootScale( viewport );

		string name = UnitName( kind );
		var titleStyle = new TextRendering.Scope( name, DeadlockHudStyle.OffWhite, DeadlockHudStyle.ObjectiveNameFont * root, "Inter", 700 );
		var titleRect = new Rect( panel.Left, panel.Top, panel.Width, DeadlockHudStyle.ObjectiveNameFont * root * 1.5f );
		hud.DrawText( new TextRendering.Scope( name, new Color( 0, 0, 0, .55f ), DeadlockHudStyle.ObjectiveNameFont * root, "Inter", 700 ),
			new Rect( titleRect.Position + new Vector2( 0, 1 * root ), titleRect.Size ), TextFlag.Center );
		hud.DrawText( titleStyle, titleRect, TextFlag.Center );

		// .HealthBars: 16 tall, inset 5 from the panel's sides and above its bottom.
		float inset = DeadlockHudStyle.ObjectiveBarsInset * root;
		var bars = new Rect( panel.Left + inset, panel.Bottom - inset - DeadlockHudStyle.ObjectiveBarsHeight * root,
			panel.Width - inset * 2, DeadlockHudStyle.ObjectiveBarsHeight * root );
		hud.DrawRect( bars, Color.Black, new Vector4( DeadlockHudStyle.ObjectiveBarRadius * root ) );

		float total = MathF.Max( 1f, target.TotalHealth );
		float remaining = Math.Clamp( total - target.DamageTaken, 0f, total );
		var tint = RelationTint( hero, target );
		if ( remaining > 0f )
			hud.DrawRect( new Rect( bars.Left, bars.Top, bars.Width * remaining / total, bars.Height ), tint,
				new Vector4( DeadlockHudStyle.ObjectiveBarRadius * root ) );

		// #roar_threshold_marker: the gold line and its label at the health the walker's own ability
		// unlocks at. Only a walker carries one in the unit data.
		if ( roar > 0f )
		{
			float at = bars.Left + bars.Width * Math.Clamp( roar, 0f, 1f );
			hud.DrawRect( new Rect( at - DeadlockHudStyle.RoarLineWidth * root * .5f, bars.Top - bars.Height * (DeadlockHudStyle.RoarLineScale - 1f) * .5f,
				DeadlockHudStyle.RoarLineWidth * root, bars.Height * DeadlockHudStyle.RoarLineScale ), DeadlockHudStyle.Gold );
			var roarStyle = new TextRendering.Scope( "ROAR", DeadlockHudStyle.Gold, DeadlockHudStyle.RoarLabelFont * root, "Inter", 700 );
			hud.DrawText( roarStyle, new Rect( at - DeadlockHudStyle.RoarMarkerWidth * root * .5f,
				bars.Top - DeadlockHudStyle.RoarLabelGap * root - DeadlockHudStyle.RoarLabelFont * root * 1.3f,
				DeadlockHudStyle.RoarMarkerWidth * root, DeadlockHudStyle.RoarLabelFont * root * 1.3f ), TextFlag.Center );
		}

		// #BackdoorProtection: the shield icon beside its label at 0.2 opacity.
		if ( target.Protected() )
		{
			float icon = DeadlockHudStyle.BackdoorIcon * root;
			var labelStyle = new TextRendering.Scope( "BACKDOOR PROTECTION", DeadlockHudStyle.OffWhite.WithAlpha( DeadlockHudStyle.BackdoorLabelAlpha ),
				DeadlockHudStyle.BackdoorFont * root, "Inter", 700 );
			float width = labelStyle.Measure().x + icon + DeadlockHudStyle.BackdoorFont * root;
			float left = panel.Center.x - width * .5f;
			float y = panel.Bottom - inset - icon - 2 * root;
			hud.DrawRect( new Rect( left, y, icon, icon ), DeadlockHudStyle.BackdoorShield );
			hud.DrawText( labelStyle, new Rect( left + icon + DeadlockHudStyle.BackdoorFont * root, y, width - icon, icon ), TextFlag.LeftCenter );
		}

		// #transformingLabel: the phase a patron has taken, while it holds it.
		if ( titan && target.PhaseTwo )
			hud.DrawText( new TextRendering.Scope( "PHASE 2", Color.White, DeadlockHudStyle.TransformFont * root, "Inter", 700 ),
				new Rect( panel.Left, panel.Center.y, panel.Width, DeadlockHudStyle.TransformFont * root * 1.4f ), TextFlag.Center );
	}

	Color RelationTint( DeadlockHero hero, DeadlockPracticeTarget target )
	{
		int heroTeam = DeadlockLaneRoutes.TeamFor( hero.GameObject );
		int team = target.DefendingTeam;
		if ( team is not (2 or 3) || heroTeam is not (2 or 3) ) return DeadlockHudStyle.ObjectiveNeutral;
		return team == heroTeam ? DeadlockHudStyle.ObjectiveFriend : DeadlockHudStyle.Enemy;
	}

	// The live enemy objective the hero hurt most recently inside the idle timeout and stands inside the
	// range of, so a walker falls away when the hero walks off and a patron takes over when the hero reaches
	// it. A tier-one objective draws no panel at all (the stylesheet collapses .objective.is_active.is_tier1
	// outside street brawl).
	DeadlockPracticeTarget Select( DeadlockHero hero, float now )
	{
		int heroTeam = DeadlockLaneRoutes.TeamFor( hero.GameObject );
		if ( heroTeam is not (2 or 3) ) return null;

		DeadlockPracticeTarget best = null;
		float bestAt = float.NegativeInfinity;
		targets ??= new( hero.Scene );
		var objectives = targets.Items;
		for ( var i = 0; i < objectives.Count; i++ )
		{
			var target = objectives[i];
			if ( !target.IsValid() || !target.Active ) continue;
			string kind = ClassOf( target, out _ );
			if ( kind is null or "npc_boss_tier1" || !Covered( kind ) ) continue;
			if ( target.DefendingTeam == heroTeam || target.DamageTaken >= target.TotalHealth ) continue;

			if ( !watches.TryGetValue( target, out var watch ) )
				watches[target] = watch = new Watch { Seen = target.DamageTaken };
			if ( target.DamageTaken > watch.Seen )
				watch.At = now;
			watch.Seen = target.DamageTaken;

			if ( now - watch.At > IdleTimeout || watch.At <= bestAt ) continue;
			if ( (target.WorldPosition - hero.WorldPosition).Length > RangeFor( kind ) ) continue;
			bestAt = watch.At;
			best = target;
		}
		return best;
	}

	// The panel's own class, from the map entity's classname (info_super_trooper_spawn is a walker, the
	// way the objective's stage table reads it). Null: an objective the HUD's own tiers do not cover.
	static string ClassOf( DeadlockPracticeTarget target, out float roar )
	{
		roar = 0f;
		var classname = target.GetComponent<DeadlockEntity>()?.Classname;
		var kind = classname switch
		{
			"info_super_trooper_spawn" => "npc_boss_tier1",
			"npc_boss_tier1" => "npc_boss_tier1",
			"npc_boss_tier2" => "npc_boss_tier2",
			"npc_boss_tier3" => "npc_boss_tier3",
			"npc_barrack_boss" => "npc_barrack_boss",
			_ => null
		};
		if ( kind == "npc_boss_tier2" ) roar = RoarThreshold( kind );
		return kind;
	}

	// The enabled level a class needs to be drawn at all.
	static bool Covered( string kind ) => kind switch
	{
		"npc_boss_tier3" => Enabled >= 1,
		"npc_boss_tier2" => Enabled >= 2,
		"npc_barrack_boss" => Enabled >= 3,
		_ => false
	};

	static float RangeFor( string kind ) => kind switch
	{
		"npc_boss_tier1" => Tier1Range,
		"npc_boss_tier2" => Tier2Range,
		_ => LaneRange
	};

	// The unit's own name key and roar threshold from scripts/npc_units.vdata, read once per class.
	static readonly Dictionary<string, (string Name, float Roar)> Units = [];

	static (string Name, float Roar) UnitFor( string kind )
	{
		if ( Units.TryGetValue( kind, out var cached ) ) return cached;
		var unit = DeadlockVData.Find( "scripts/npc_units.vdata" )?.Get( kind );
		string token = unit?.GetStringProperty( "m_sLocUnitName" ) ?? kind;
		// "walker_unit" is the localization key's tail; the strings table is not in the VPK, so the key
		// itself reads as the name.
		string name = token.Replace( "_unit", "", StringComparison.OrdinalIgnoreCase ).Replace( '_', ' ' ).ToUpperInvariant();
		float roar = Math.Clamp( unit?.GetFloatProperty( "m_flAoeWaveHealthThreshold", 0f ) ?? 0f, 0f, 1f );
		return Units[kind] = (name, roar);
	}

	static string UnitName( string kind ) => UnitFor( kind ).Name;

	static float RoarThreshold( string kind ) => UnitFor( kind ).Roar;
}
