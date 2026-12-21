using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Sandbox.Rendering;

namespace Deadlock;

/// <summary>
/// The fixed screen chrome around the world: the local hero's ability slots, the persistent souls counter
/// and the vitals cluster, at the game's authored layout. The unit bars, damage numbers and the round clock
/// draw elsewhere, and nothing here draws while the store menu covers the HUD, as the game does under
/// <c>.gShopOpen</c>.
/// </summary>
public sealed class DeadlockHudLayer : GameObjectSystem<DeadlockHudLayer>, Component.IDamageable.IEvents
{
	// hud_gold_and_ap_container: #gold_and_ap_container bottom-left, margin-left 20, margin-bottom
	// 140 at its own ui-scale 100%; #hudGoldContainer's row starts at margin-left 68; #hudCurGoldIcon
	// 20x36 washed shardColor; .CurrencyLabel 32px bold numericOracle colored shardColor;
	// #hudGoldLabel 14px uppercase offWhite at .4. DeadlockHudLayout carries the counter's rects.
	const float SoulsFont = 32, LabelFont = 14, GlyphWidth = 20, GlyphHeight = 36;

	// The status strip rides above the ability row, which DeadlockHudLayout places (see
	// DeadlockAbilityRow for the plate metrics).

	readonly DeadlockHeroVitals vitals;
	readonly DeadlockHeroShields shields = new();
	readonly DeadlockPlayerLevel level = new();
	readonly DeadlockAbilityRow abilities = new();
	readonly DeadlockWeaponClip clip = new();
	readonly DeadlockCastBar cast = new();
	readonly DeadlockStatusStrip statuses = new();
	readonly DeadlockUnitIndicators indicators = new();
	readonly DeadlockObjectivePanel objective = new();
	readonly DeadlockScopeOverlay scope = new();
	readonly DeadlockCrosshairHud crosshair;

	// Two scenes alive at once each own a glyph, so neither may reuse the other's texture name.
	static int glyphSerial;

	Texture soulGlyph;
	bool glyphTried;
	string soulsText;
	int soulsShown;
	string soulsLabel;
	// The store's own wording, which the uppercased label above was made from.
	string soulsSource;

	// The chrome asks for the same handful of types every frame; membership is cached, state is read live.
	readonly DeadlockSceneList<DeadlockHero> heroes;
	readonly DeadlockSceneList<PlayerController> players;
	readonly DeadlockSceneList<HeroPossession> possessable;
	readonly DeadlockSceneList<DeadlockStore> stores;
	readonly DeadlockSceneList<DeadlockLaneRoutes> rounds;
	readonly DeadlockSceneList<DeadlockMapTrigger> shopTriggers;
	readonly DeadlockSceneList<DeadlockPracticeTarget> targets;
	readonly DeadlockSceneList<DeadlockMidboss> pits;
	readonly DeadlockSceneList<DeadlockItemCrate> crates;
	readonly DeadlockSceneList<MountedLaneTrooper> troopers;
	readonly DeadlockSceneList<DeadlockEntity> entities;

	public DeadlockHudLayer( Scene scene ) : base( scene )
	{
		vitals = new DeadlockHeroVitals();
		crosshair = new DeadlockCrosshairHud( scene );
		heroes = new( scene );
		players = new( scene, .25f );
		possessable = new( scene, .25f );
		stores = new( scene );
		rounds = new( scene );
		shopTriggers = new( scene );
		targets = new( scene );
		pits = new( scene );
		crates = new( scene );
		troopers = new( scene, .25f );
		entities = new( scene, 1f );
		DeadlockHudFeed.Reset();
		Listen( Stage.FinishUpdate, 0, Draw, "DeadlockHudChrome" );
	}

	// Every texture this layer owns goes with the scene that made it, so a session that builds one scene
	// after another does not stack them up.
	public override void Dispose()
	{
		vitals.Release();
		level.Release();
		soulGlyph?.Dispose();
		soulGlyph = null;
		base.Dispose();
	}

	void Draw()
	{
		if ( Application.IsDedicatedServer || Scene.IsEditor ) return;
		// Another addon drawing the screen - a character studio's own panels, a HUD of its own - takes the chrome
		// with it, so the mount does not draw over it.
		if ( !DeadlockPresentation.AllowsHud( Scene ) ) return;
		var camera = Scene.Camera;
		if ( !camera.IsValid() ) return;
		var viewport = new Vector2( Screen.Width, Screen.Height );
		if ( viewport.x <= 0 || viewport.y <= 0 ) return;

		using var cost = DeadlockFrameCost.Measure( DeadlockFrameCost.Scope.Hud );

		var stores = this.stores.Items;
		for ( var i = 0; i < stores.Count; i++ )
			if ( stores[i].IsValid() && stores[i].CoversHud ) return;
		var hero = LocalHero();
		if ( !hero.IsValid() || hero.Data is null )
		{
			DrawOnboarding();
			return;
		}

		float scale = DeadlockHudStyle.ChromeScale( viewport );
		var hud = camera.Hud;
		// #scope sits first in the game's alive HUD, so its mask darkens the world under everything else.
		scope.Draw( hud, hero, viewport );
		crosshair.Draw( hud, hero, viewport, Time.Now );
		abilities.Draw( hud, hero, viewport, scale, Time.Now );
		vitals.Draw( hud, hero, viewport, scale, Time.Now );
		shields.Draw( hud, hero, viewport, scale );
		clip.Draw( hud, hero, viewport, scale, Time.Now );
		DrawSouls( hud, hero, viewport );
		level.Draw( hud, hero, viewport );
		cast.Draw( hud, hero, viewport, scale );
		DrawMoveRefusal( hero );
		statuses.Draw( hud, hero, viewport, scale );
		indicators.Draw( hud, hero, viewport, scale );
		objective.Draw( hud, hero, viewport, scale, Time.Now );
		DrawDamageReport( hud, hero, viewport, scale );
		DeadlockRespawnTimer.Draw( hud, hero, viewport, scale );
		DrawAnnouncements( hud, viewport, scale );
		// The feed and the scoreboard read the published kills and the published wallet; the minimap
		// draws replicated transforms, so all three draw on every machine.
		DrawKillFeed( hud, viewport, scale );
		DrawScoreboard( hud, viewport, scale );
		// The ability tooltip rides over the scoreboard it is revealed by (.wants_scoreboard), so it draws last.
		abilities.DrawTooltip( hud, hero, viewport, scale );
		DrawMinimap( hud, hero, viewport, scale );
	}

	// Every hero hit reaches the feed and the damage report from here: the intake publishes each accepted
	// hit and the tags say which weapon family landed it. An objective's hit is the tracked player stat
	// objective_damage instead, credited to the hero that landed it and published on the scoreboard sheet;
	// the pit boss is a neutral, not an objective.
	void Component.IDamageable.IEvents.OnDamaged( Component.IDamageable.DamageEvent e )
	{
		if ( !Networking.IsHost || e.Victim is null ) return;
		if ( e.Victim.GetComponent<DeadlockPracticeTarget>() is { } target && target.Match is { RoundLive: true } )
		{
			if ( !target.Midboss.IsValid() ) DeadlockHudFeed.ObjectiveHit( e.Instigator, e.AcceptedDamage );
			return;
		}
		if ( !e.Victim.GetComponentInParent<DeadlockHero>().IsValid() ) return;
		var tags = e.DamageInfo?.Tags;
		DeadlockHudFeed.NoteHit( e.Victim, e.Instigator, e.AcceptedDamage,
			tags?.Has( "melee" ) == true,
			tags?.Has( "ability" ) == true || tags?.Has( "spirit" ) == true,
			tags?.Has( "status" ) == true );
	}

	// The neutral camps are BaseNpc units, not lane troopers, so their deaths reach the feed here. Heroes
	// and lane troopers report their own.
	void Component.IDamageable.IEvents.OnDied( Component.IDamageable.DeathEvent e )
	{
		if ( !Networking.IsHost || e.Victim is null || !e.Victim.GetComponentInParent<MountedPlantNpc>().IsValid() ) return;
		DeadlockHudFeed.CreatureDeath( e.Victim, e.DamageInfo?.Attacker, Time.Now );
	}

	// CitadelHudInfoFeed: each row carries the killer's wash and the victim's, the killing blow badged
	// on the victim's plate and the assists listed beneath it. An objective or a boss falls with no
	// killer named, so its row is the victim alone, washed by the team that took it, with the lane.
	void DrawKillFeed( HudPainter hud, Vector2 viewport, float scale )
	{
		var feed = Scene.GetSystem<DeadlockHudFeedSync>();
		if ( feed is null ) return;

		float right = DeadlockHudLayout.Band( viewport ).Right - 24 * scale;
		float y = 24 * scale;
		var recent = feed.Recent;
		// Newest first, by index: Reverse() over the feed allocates a buffer and an iterator a frame.
		for ( var i = recent.Count - 1; i >= 0; i-- )
		{
			var entry = recent[i];
			float age = Time.Now - entry.At;
			if ( age > 6f ) continue;
			float alpha = age > 4.5f ? 1f - (age - 4.5f) / 1.5f : 1f;
			if ( alpha <= 0 ) continue;

			float height = 24 * scale;
			// The row's plates, measured once each: the killer's name, the arrow between them, the victim's.
			bool hasKiller = entry.Killer is not null;
			var killer = hasKiller
				? new TextRendering.Scope( entry.Killer, PlateText( entry.KillerTeam, alpha ), 15 * scale, "Inter", 600 )
				: default;
			var arrow = hasKiller
				? new TextRendering.Scope( "\u25B8", DeadlockHudStyle.OffWhite.WithAlpha( alpha * .8f ), 15 * scale, "Inter", 700 )
				: default;
			int stood = entry.Killer is null ? entry.KillerTeam : entry.VictimTeam;
			var victim = new TextRendering.Scope( entry.Victim, PlateText( stood, alpha ), 15 * scale, "Inter", 600 );

			float killerWidth = hasKiller ? killer.Measure().x : 0;
			float arrowWidth = hasKiller ? arrow.Measure().x : 0;
			float victimWidth = victim.Measure().x;

			float width = 18 * scale + victimWidth + 14 * scale;
			if ( hasKiller ) width += killerWidth + 14 * scale + arrowWidth + 14 * scale;
			width += entry.Lane is null ? 0 : 44 * scale;
			width += entry.Blow == DeadlockHudFeed.Blow.None ? 0 : 20 * scale;

			var rect = new Rect( right - width, y, width, height );
			hud.DrawRect( rect, DeadlockHudStyle.ClockBackground.WithAlpha( ClockBackgroundAlpha * alpha ), new Vector4( 3 * scale ) );

			float x = rect.Left + 9 * scale;
			if ( hasKiller )
			{
				x = DrawPlate( hud, in killer, killerWidth, entry.KillerTeam, x, y, height, scale, alpha );
				x = DrawPlate( hud, in arrow, arrowWidth, 0, x, y, height, scale, alpha );
			}
			DrawPlate( hud, in victim, victimWidth, stood, x, y, height, scale, alpha );

			if ( entry.Lane is not null )
				hud.DrawText( entry.Lane, 10 * scale, DeadlockHudStyle.OffWhite.WithAlpha( alpha * .5f ),
					new Vector2( rect.Right - 42 * scale, y + height * .5f ), TextFlag.LeftCenter );
			if ( entry.Blow != DeadlockHudFeed.Blow.None )
				DrawKillingBlow( hud, entry.Blow, new Vector2( rect.Right - 14 * scale, y + height * .5f ), scale, alpha );

			if ( entry.Assists is not null )
			{
				hud.DrawText( entry.AssistLine, 10 * scale, DeadlockHudStyle.OffWhite.WithAlpha( alpha * .45f ),
					new Vector2( right - 4 * scale, y + height - 1 * scale ), TextFlag.RightCenter );
				y += 12 * scale;
			}
			y += height + 4 * scale;
		}
	}

	// One name plate of a feed row, washed by its team; returns the x the next plate starts at.
	static float DrawPlate( HudPainter hud, in TextRendering.Scope scope, float textWidth, int team, float x, float y,
		float height, float scale, float alpha )
	{
		var plate = new Rect( x, y + 3 * scale, textWidth + 10 * scale, height - 6 * scale );
		if ( team is 2 or 3 ) hud.DrawRect( plate, TeamTint( team, alpha * .85f ), new Vector4( 2 * scale ) );
		hud.DrawText( scope, plate, TextFlag.Center );
		return plate.Right + 6 * scale;
	}

	// A plate washed in a team's colour carries its text the way .team_1/.team_2 .personaName do:
	// offBlack on Amber's gold, offWhite on Sapphire's blue.
	static Color PlateText( int team, float alpha ) => team == 2 || team == 1
		? DeadlockHudStyle.OffBlack.WithAlpha( alpha )
		: DeadlockHudStyle.OffWhite.WithAlpha( alpha );

	// The game badges a kill with the killing ability's or item's own icon. The mount's ability damage
	// carries only its family ("ability"/"melee"/"status" tags), so the badge is the game's
	// kill_feed_crosshair for a weapon kill and its killing_blow art for every other family.
	Texture crosshairBadge, killingBlowBadge;

	void DrawKillingBlow( HudPainter hud, DeadlockHudFeed.Blow blow, Vector2 centre, float scale, float alpha )
	{
		if ( blow == DeadlockHudFeed.Blow.Weapon )
		{
			crosshairBadge ??= Texture.Load( DeadlockMounts.Path( "panorama/images/hud/kill_feed_crosshair_png.vtex" ), false );
			if ( crosshairBadge is { IsValid: true, IsError: false } )
				hud.DrawTexture( crosshairBadge, new Rect( centre - new Vector2( 6, 6 ) * scale, new Vector2( 12, 12 ) * scale ),
					DeadlockHudStyle.OffWhite.WithAlpha( alpha ) );
			return;
		}
		killingBlowBadge ??= Texture.Load( DeadlockMounts.Path( "panorama/images/hud/text_images/killing_blow/killing_blow_english_png.vtex" ), false );
		if ( killingBlowBadge is { IsValid: true, IsError: false } )
			hud.DrawTexture( killingBlowBadge, new Rect( centre - new Vector2( 14, 6 ) * scale, new Vector2( 28, 12 ) * scale ),
				DeadlockHudStyle.OffWhite.WithAlpha( alpha ) );
	}

	// citadel_hud_top_bar's panels sit on #00000090.
	const float ClockBackgroundAlpha = 144f / 255f;

	// The HUD's teams are the round's 2 (Amber) and 3 (Sapphire); 1 is the free play default.
	static Color TeamTint( int team, float alpha ) => team switch
	{
		2 => DeadlockHudStyle.Team1.WithAlpha( alpha ),
		3 => DeadlockHudStyle.Team2.WithAlpha( alpha ),
		1 => DeadlockHudStyle.Team2.WithAlpha( alpha ),
		_ => DeadlockHudStyle.OffWhite.WithAlpha( alpha * .8f ),
	};

	sealed record ScoreRow( GameObject Hero, string Name, int Team, int Kills, int Deaths, int Assists,
		int Souls, int Worth, int Level, string[] Items, int ObjectiveDamage );

	readonly List<ScoreRow> scoreRows = [];
	string sheetKey;

	static int Number( string text ) => int.TryParse( text, out var value ) ? value : 0;

	// The round publishes the sheet — one line per hero: pawn id, team, souls, level, item keys, then the
	// tracked player stats it can source as key=value pairs — because souls, net worth, objective damage and
	// the item list only exist on the host. The counts are read from the pairs where the table names them, so
	// the columns stay the game's, and fall back to the feed's synced ones.
	List<ScoreRow> ReadSheet( DeadlockLaneRoutes round, DeadlockHudFeedSync feed )
	{
		var lines = round.HudSheet;
		string key = string.Join( '\n', lines );
		if ( key == sheetKey ) return scoreRows;
		sheetKey = key;
		scoreRows.Clear();

		var heroes = this.heroes.Items;
		foreach ( var line in lines )
		{
			var fields = line.Split( '|' );
			if ( fields.Length < 6 || !Guid.TryParse( fields[0], out var id ) ) continue;
			DeadlockHero hero = null;
			for ( var i = 0; i < heroes.Count; i++ )
				if ( heroes[i].IsValid() && heroes[i].GameObject.Id == id ) { hero = heroes[i]; break; }
			if ( !hero.IsValid() || hero.Data is null ) continue;
			string name = hero.Data.Name.StartsWith( "hero_", StringComparison.OrdinalIgnoreCase ) ? hero.Data.Name[5..] : hero.Data.Name;
			var (kills, deaths, assists) = feed.Score( hero.GameObject );
			var stats = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
			foreach ( var pair in fields[5].Split( ',', StringSplitOptions.RemoveEmptyEntries ) )
			{
				int at = pair.IndexOf( '=' );
				if ( at > 0 ) stats[pair[..at]] = Number( pair[(at + 1)..] );
			}
			scoreRows.Add( new ScoreRow( hero.GameObject, name, Number( fields[1] ),
				stats.GetValueOrDefault( "kills", kills ), stats.GetValueOrDefault( "deaths", deaths ),
				stats.GetValueOrDefault( "assists", assists ), Number( fields[2] ),
				stats.GetValueOrDefault( "net_worth" ), Number( fields[3] ),
				fields[4].Split( ',', StringSplitOptions.RemoveEmptyEntries ),
				stats.GetValueOrDefault( "objective_damage" ) ) );
		}

		// Sorted once with the sheet, so drawing it per frame orders nothing.
		scoreRows.Sort( static ( a, b ) =>
		{
			int byTeam = a.Team.CompareTo( b.Team );
			return byTeam != 0 ? byTeam : StringComparer.OrdinalIgnoreCase.Compare( a.Name, b.Name );
		} );
		return scoreRows;
	}

	// The scoreboard: hold Tab. The game's columns, from citadel_hud_top_bar's detail view: hero and
	// level (#HeroLevelLabel 12px in its ring), kills/deaths/assists (.PlayerStat 14px, deaths
	// offWhite&4c, assists offWhite&99), objective damage (Citadel_Scoreboard_Obj_Damage), souls, net
	// worth and the item icons (CitadelModIcon 20x20). Objective damage is tracked_stats_player's
	// objective_damage and net worth its net_worth; the header carries the game's own label.
	void DrawScoreboard( HudPainter hud, Vector2 viewport, float scale )
	{
		if ( !Input.Keyboard.Down( "Tab" ) ) return;
		var round = ActiveRound();
		var feed = Scene.GetSystem<DeadlockHudFeedSync>();
		// .connectedToHideout hides the scoreboard: it only means anything in a round, or on its result.
		if ( round is null || feed is null || (!round.RoundLive && round.Winner == 0) ) return;
		var rows = ReadSheet( round, feed );
		if ( rows.Count == 0 ) return;

		float width = 820 * scale;
		float rowHeight = 30 * scale;
		float height = (80 + rows.Count * (rowHeight + 4)) * scale;
		var panel = new Rect( (viewport.x - width) * .5f, (viewport.y - height) * .5f, width, height );
		hud.DrawRect( panel, DeadlockHudStyle.OffBlack.WithAlpha( .9f ), new Vector4( 6 * scale ) );
		hud.DrawText( new TextRendering.Scope( "SCOREBOARD", DeadlockHudStyle.OffWhite, 17 * scale, "Inter", 700 ),
			new Rect( panel.Left + 18 * scale, panel.Top + 12 * scale, width - 36 * scale, 24 * scale ), TextFlag.LeftCenter );
		DrawTeamKills( hud, panel, scale );

		// The row label reads "Obj Dmg:" in the game's table; the header drops the colon like the others.
		string objHeader = "OBJ DMG";
		var stores = this.stores.Items;
		for ( var i = 0; i < stores.Count; i++ )
			if ( stores[i].IsValid() && stores[i].ObjDamageLabel is { Length: > 0 } label )
			{
				objHeader = label.TrimEnd( ':', ' ' ).ToUpperInvariant();
				break;
			}

		(string Text, float At, float Span, TextFlag Flag)[] headers =
		[
			("HERO", 26 * scale, 190 * scale, TextFlag.LeftCenter),
			("LVL", 220 * scale, 30 * scale, TextFlag.LeftCenter),
			("K / D / A", 256 * scale, 96 * scale, TextFlag.LeftCenter),
			(objHeader, 370 * scale, 130 * scale, TextFlag.RightCenter),
			("SOULS", 510 * scale, 70 * scale, TextFlag.RightCenter),
			("NET", 596 * scale, 64 * scale, TextFlag.RightCenter),
			("ITEMS", width - 152 * scale, 132 * scale, TextFlag.RightCenter),
		];
		foreach ( var header in headers )
			hud.DrawText( new TextRendering.Scope( header.Text, DeadlockHudStyle.OffWhite.WithAlpha( .35f ), 10 * scale, "Inter", 700 ),
				new Rect( panel.Left + header.At, panel.Top + 44 * scale, header.Span, 14 * scale ), header.Flag );

		float y = panel.Top + 64 * scale;
		foreach ( var row in rows )
		{
			var tint = TeamTint( row.Team, 1f );
			hud.DrawRect( new Rect( panel.Left + 12 * scale, y, width - 24 * scale, rowHeight ),
				DeadlockHudStyle.ClockBackground.WithAlpha( ClockBackgroundAlpha * .6f ), new Vector4( 3 * scale ) );
			hud.DrawRect( new Rect( panel.Left + 12 * scale, y, 3 * scale, rowHeight ), tint, new Vector4( 1 * scale ) );

			hud.DrawText( new TextRendering.Scope( row.Name, tint, 15 * scale, "Inter", 600 ),
				new Rect( panel.Left + 26 * scale, y, 190 * scale, rowHeight ), TextFlag.LeftCenter );
			hud.DrawText( new TextRendering.Scope( row.Level.ToString(), DeadlockHudStyle.OffWhite, 14 * scale, "Inter", 700 ),
				new Rect( panel.Left + 220 * scale, y, 30 * scale, rowHeight ), TextFlag.LeftCenter );

			float x = panel.Left + 256 * scale;
			x = Stat( hud, row.Kills.ToString(), DeadlockHudStyle.OffWhite, x, y, rowHeight, scale );
			x = Stat( hud, "/", DeadlockHudStyle.OffWhite.WithAlpha( .3f ), x, y, rowHeight, scale );
			x = Stat( hud, row.Deaths.ToString(), DeadlockHudStyle.OffWhite.WithAlpha( .3f ), x, y, rowHeight, scale );
			x = Stat( hud, "/", DeadlockHudStyle.OffWhite.WithAlpha( .3f ), x, y, rowHeight, scale );
			Stat( hud, row.Assists.ToString(), DeadlockHudStyle.OffWhite.WithAlpha( .6f ), x, y, rowHeight, scale );

			hud.DrawText( new TextRendering.Scope( row.ObjectiveDamage.ToString( "N0" ), DeadlockHudStyle.OffWhite.WithAlpha( .7f ), 14 * scale, "Inter", 600 ),
				new Rect( panel.Left + 370 * scale, y, 130 * scale, rowHeight ), TextFlag.RightCenter );
			hud.DrawText( new TextRendering.Scope( row.Souls.ToString( "N0" ), DeadlockHudStyle.Shard, 14 * scale, "Inter", 600 ),
				new Rect( panel.Left + 510 * scale, y, 70 * scale, rowHeight ), TextFlag.RightCenter );
			hud.DrawText( new TextRendering.Scope( row.Worth.ToString( "N0" ), DeadlockHudStyle.OffWhite, 14 * scale, "Inter", 600 ),
				new Rect( panel.Left + 596 * scale, y, 64 * scale, rowHeight ), TextFlag.RightCenter );

			DrawItemIcons( hud, row.Items, new Rect( panel.Left + width - 152 * scale, y, 132 * scale, rowHeight ), scale );
			y += rowHeight + 4 * scale;
		}
	}

	// The sheet's team row: .KillsAndAbilityPointsContainer's .TeamKills, which .wants_scoreboard shows —
	// the friendly total, the #Citadel_Scoreboard_TeamKills label, the enemy total, at .ScoreRow's 159x40
	// and .ScoreNumbers' 50/60/50 split. The .TeamAbilityPoints row under it ships collapsed
	// (.TeamAbilityPoints{visibility: collapse}) and no tracked-stat table carries an ability-point key,
	// so the kills row is the whole header.
	void DrawTeamKills( HudPainter hud, Rect panel, float scale )
	{
		int listener = ListenerTeam();
		if ( listener is not (2 or 3) ) return;
		// .KillsLabel is offWhite washed #00000044, in sansMono; s&box's core fonts have no mono face.
		var number = Color.Lerp( DeadlockHudStyle.OffWhite, DeadlockHudStyle.OffBlack, 68f / 255f );
		float row = 159 * scale, cell = 50 * scale, name = 60 * scale, band = 22 * scale;
		float left = panel.Left + panel.Width * .5f - row * .5f;
		float top = panel.Top + 42 * scale - band;
		hud.DrawText( new TextRendering.Scope( TeamKills( listener ).ToString(), number, 15 * scale, "Inter", 700 ),
			new Rect( left, top, cell, band ), TextFlag.Center );
		hud.DrawText( new TextRendering.Scope( "KILLS", DeadlockHudStyle.OffWhite.WithAlpha( .7f ), 12 * scale, "Inter", 600 ),
			new Rect( left + cell, top, name, band ), TextFlag.Center );
		hud.DrawText( new TextRendering.Scope( TeamKills( 5 - listener ).ToString(), number, 15 * scale, "Inter", 700 ),
			new Rect( left + cell + name, top, cell, band ), TextFlag.RightCenter );
	}

	// tracked_stats_team's team_kills is k_eTeamTrackedStatImpl_PlayerAggregate over the player table's
	// kills (k_eTrackedStatAggregate_Sum), so a side's figure is the sheet's own kills column totalled.
	int TeamKills( int team )
	{
		int total = 0;
		foreach ( var row in scoreRows )
			if ( row.Team == team ) total += row.Kills;
		return total;
	}

	static float Stat( HudPainter hud, string text, Color color, float x, float y, float height, float scale )
	{
		var scope = new TextRendering.Scope( text, color, 14 * scale, "Inter", 600 );
		float width = scope.Measure().x;
		hud.DrawText( scope, new Rect( x, y, width, height ), TextFlag.LeftCenter );
		return x + width + 4 * scale;
	}

	readonly Dictionary<string, Texture> itemArt = [];

	void DrawItemIcons( HudPainter hud, string[] keys, Rect rect, float scale )
	{
		if ( keys.Length == 0 ) return;
		var stores = this.stores.Items;
		var store = stores.Count > 0 ? stores[0] : null;
		float size = 20 * scale;
		float x = rect.Right;
		for ( int i = 0; i < keys.Length && i < 6; i++ )
		{
			var art = ItemArt( store, keys[i] );
			x -= size + 2 * scale;
			var at = new Rect( new Vector2( x, rect.Top + (rect.Height - size) * .5f ), new Vector2( size, size ) );
			if ( art is { IsValid: true, IsError: false } ) hud.DrawTexture( art, at );
			else hud.DrawRect( at, DeadlockHudStyle.OffWhite.WithAlpha( .12f ), new Vector4( 2 * scale ) );
		}
	}

	Texture ItemArt( DeadlockStore store, string key )
	{
		if ( itemArt.TryGetValue( key, out var cached ) ) return cached;
		var listing = store.IsValid() ? store.ShopItems.FirstOrDefault( l => l.Key == key ) : null;
		var texture = listing?.IconPath is { Length: > 0 } path ? Texture.Load( path, false ) : null;
		itemArt[key] = texture;
		return texture;
	}

	// The damage report: hud_damage_report.vcss_c keeps it on the right under the top bar
	// (margin-top 250px, 350px wide) and shows it while the local hero is dead, which is the respawn
	// window. Each attacker gets the game's bars: weapon (weaponDamageBarColor #af731d) and ability
	// (abilityDamageBarColor #8A55B3), melee in the weapon family, status damage as pure (grey).
	static readonly Color WeaponBar = new( 175f / 255f, 115f / 255f, 29f / 255f );
	static readonly Color AbilityBar = new( 138f / 255f, 85f / 255f, 179f / 255f );
	static readonly Color PureBar = new( 128f / 255f, 128f / 255f, 128f / 255f );

	// One family's share of a damage bar, laid on from the running x.
	static void Segment( HudPainter hud, Rect track, float span, float total, float amount, Color color, ref float x )
	{
		if ( amount <= 0 ) return;
		float part = span * amount / total;
		hud.DrawRect( new Rect( new Vector2( x, track.Top ), new Vector2( part, track.Height ) ), color );
		x += part;
	}

	void DrawDamageReport( HudPainter hud, DeadlockHero hero, Vector2 viewport, float scale )
	{
		if ( !hero.KnockedOut )
		{
			DeadlockHudFeed.Forgive( hero.GameObject );
			return;
		}
		var rows = DeadlockHudFeed.Taken( hero.GameObject );
		if ( rows.Count == 0 ) return;

		float width = 350 * scale;
		float header = 34 * scale;
		float rowHeight = 26 * scale;
		float footer = 28 * scale;
		float height = header + rows.Count * rowHeight + footer + 8 * scale;
		var panel = new Rect( DeadlockHudLayout.Band( viewport ).Right - width, 250 * scale, width, height );
		hud.DrawRect( panel, new Color( 30f / 255f, 38f / 255f, 22f / 255f, 170f / 255f ), new Vector4( 5 * scale ) );
		hud.DrawRect( new Rect( panel.Position, new Vector2( width, header ) ),
			new Color( 16f / 255f, 19f / 255f, 13f / 255f, 144f / 255f ), new Vector4( 5 * scale ) );
		hud.DrawText( new TextRendering.Scope( "DAMAGE REPORT", DeadlockHudStyle.OffWhite, 15 * scale, "Inter", 700 ),
			new Rect( panel.Left + 12 * scale, panel.Top, width - 24 * scale, header ), TextFlag.LeftCenter );

		float heaviest = 1;
		foreach ( var row in rows ) heaviest = MathF.Max( heaviest, row.Total );

		float y = panel.Top + header + 4 * scale;
		foreach ( var row in rows )
		{
			var name = new TextRendering.Scope( row.Name,
				row.Killing == DeadlockHudFeed.Blow.None ? DeadlockHudStyle.OffWhite.WithAlpha( .7f ) : DeadlockHudStyle.OffWhite,
				13 * scale, "Inter", 600 );
			hud.DrawText( name, new Rect( panel.Left + 12 * scale, y, width * .45f, rowHeight ), TextFlag.LeftCenter );

			float barLeft = panel.Left + width * .45f;
			float barWidth = width * .35f;
			var track = new Rect( new Vector2( barLeft, y + rowHeight * .5f - 5 * scale ), new Vector2( barWidth, 10 * scale ) );
			hud.DrawRect( track, DeadlockHudStyle.OffBlack.WithAlpha( .7f ), new Vector4( 2 * scale ) );
			float span = barWidth * row.Total / heaviest;
			float x = track.Left;
			Segment( hud, track, span, row.Total, row.Weapon + row.Melee, WeaponBar, ref x );
			Segment( hud, track, span, row.Total, row.Ability, AbilityBar, ref x );
			Segment( hud, track, span, row.Total, row.Status, PureBar, ref x );

			hud.DrawText( new TextRendering.Scope( $"{row.Total:N0}", DeadlockHudStyle.OffWhite, 13 * scale, "Inter", 700 ),
				new Rect( panel.Left + width - 70 * scale, y, 58 * scale, rowHeight ), TextFlag.RightCenter );
			y += rowHeight;
		}

		float total = 0;
		foreach ( var row in rows ) total += row.Total;
		hud.DrawText( new TextRendering.Scope( "Total Damage:", DeadlockHudStyle.OffWhite.WithAlpha( .5f ), 13 * scale, "Inter", 600 ),
			new Rect( panel.Left + 12 * scale, panel.Bottom - footer, width * .5f, footer ), TextFlag.LeftCenter );
		hud.DrawText( new TextRendering.Scope( $"{total:N0}", DeadlockHudStyle.OffWhite, 15 * scale, "Inter", 700 ),
			new Rect( panel.Left + width - 70 * scale, panel.Bottom - footer, 58 * scale, footer ), TextFlag.RightCenter );
	}

	// CitadelHudGameAnnouncements: one centre banner per event on #ToastManager's 250px top margin,
	// the title 50px uppercase offWhite over an 8px offBlack shadow, rotated -4deg, its description
	// 18px bold at .7 below.
	const float BannerLife = 4f;
	readonly List<(string Title, string Detail, float Shown)> banners = [];
	int heardAnnouncement;

	static string PatronName( int team ) => team == 3 ? "The Archmother" : "The Hidden King";

	void DrawAnnouncements( HudPainter hud, Vector2 viewport, float scale )
	{
		ListenAnnouncement();
		if ( banners.Count == 0 ) return;

		float centre = viewport.x * .5f;
		float y = 250 * scale;
		for ( int i = banners.Count - 1; i >= 0; i-- )
		{
			var (title, detail, shown) = banners[i];
			float age = Time.Now - shown;
			if ( age > BannerLife ) { banners.RemoveAt( i ); continue; }
			float alpha = age < .4f ? age / .4f : age > BannerLife - .4f ? (BannerLife - age) / .4f : 1f;

			var scope = new TextRendering.Scope( title, DeadlockHudStyle.OffWhite.WithAlpha( alpha ), 50 * scale, "Inter", 800 );
			var shadow = new TextRendering.Scope( title, DeadlockHudStyle.OffBlack.WithAlpha( alpha * .8f ), 50 * scale, "Inter", 800 );
			float width = scope.Measure().x;
			var rect = new Rect( new Vector2( centre - width * .5f, y ), new Vector2( width, 60 * scale ) );
			hud.DrawText( shadow, new Rect( rect.Position + new Vector2( 0, 8 * scale ), rect.Size ), TextFlag.Left );
			hud.DrawText( scope, rect, TextFlag.Left );
			y += 62 * scale;

			if ( detail is not null )
			{
				var sub = new TextRendering.Scope( detail, DeadlockHudStyle.OffWhite.WithAlpha( alpha * .7f ), 18 * scale, "Inter", 700 );
				float subWidth = sub.Measure().x;
				hud.DrawText( sub, new Rect( new Vector2( centre - subWidth * .5f, y ), new Vector2( subWidth, 22 * scale ) ), TextFlag.Left );
				y += 26 * scale;
			}
			y += 8 * scale;
		}
	}

	// The round announces with a serial, so a client enqueues each event once and writes its own text.
	void ListenAnnouncement()
	{
		var round = ActiveRound();
		if ( round is null || round.Announcement == 0 ) return;
		int serial = round.Announcement >> 16;
		if ( serial == heardAnnouncement ) return;
		heardAnnouncement = serial;

		int kind = round.Announcement & 0xFF;
		int detail = (round.Announcement >> 8) & 0xFF;
		int team = detail & 3;
		switch ( (DeadlockLaneRoutes.Banner)kind )
		{
			case DeadlockLaneRoutes.Banner.Midboss:
				banners.Add( ("Mid-Boss", null, Time.Now) );
				break;
			case DeadlockLaneRoutes.Banner.Rejuvenation:
				banners.Add( ("Rejuvenator", PatronName( team ), Time.Now) );
				break;
			case DeadlockLaneRoutes.Banner.FlexSlot:
				banners.Add( ("Extra Slot Unlocked", FlexText( (detail >> 4) & 0xF ), Time.Now) );
				break;
			case DeadlockLaneRoutes.Banner.UrnCarried:
				banners.Add( ("Soul Urn", "Picked Up!", Time.Now) );
				break;
			case DeadlockLaneRoutes.Banner.UrnDelivered:
				banners.Add( ("Soul Urn", "Returned!", Time.Now) );
				break;
		}
	}

	// Citadel_FlexSlotUnlockedSlot02..04: one extra item slot per enemy walker the team has taken down.
	static string FlexText( int slot ) => slot switch
	{
		2 => "One enemy Walker down: an extra item slot is open",
		3 => "Two enemy Walkers down: an extra item slot is open",
		4 => "Every enemy Walker down: an extra item slot is open",
		_ => null,
	};

	// The minimap: the map's own overview image with live dots over it. The world→image mapping is the
	// game's: a map that draws one ships a pair of citadel_minimap_boundary entities whose origins are the
	// image rect's world corners, and hud_minimap maps +y to image up. dl_midtown's pair sits at
	// (-10752,-10752) and (10752,10752); dl_hideout ships none and draws none. The loader stamps the map's
	// own overview texture on the boundary, from materials/minimap/<map>.vmat's g_tColor.
	readonly record struct MapRect( float MinX, float MinY, float SpanX, float SpanY );

	MapRect mapRect;
	string mapArt;
	Texture minimapOverview;
	bool mapScanned;

	MapRect? ScanMinimap()
	{
		if ( !mapScanned )
		{
			float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
			var entities = this.entities.Items;
			for ( var i = 0; i < entities.Count; i++ )
			{
				var entity = entities[i];
				if ( !entity.IsValid() || !entity.Active || !entity.Classname.Equals( "citadel_minimap_boundary", StringComparison.OrdinalIgnoreCase ) ) continue;
				var at = entity.WorldPosition;
				minX = MathF.Min( minX, at.x );
				minY = MathF.Min( minY, at.y );
				maxX = MathF.Max( maxX, at.x );
				maxY = MathF.Max( maxY, at.y );
				if ( mapArt is null && entity.Get( "minimap_texture" ) is { Length: > 0 } path ) mapArt = path;
			}
			if ( maxX <= minX || maxY <= minY ) return null;
			mapRect = new MapRect( minX, minY, maxX - minX, maxY - minY );
			mapScanned = true;
		}
		return mapRect;
	}

	Texture minimapShop, minimapBoss, minimapCrate;

	static Texture MinimapArt( string path, ref Texture cache )
	{
		cache ??= Texture.Load( DeadlockMounts.Path( path ), false );
		return cache is { IsValid: true, IsError: false } ? cache : null;
	}

	void DrawMinimap( HudPainter hud, DeadlockHero hero, Vector2 viewport, float scale )
	{
		if ( ScanMinimap() is not { } bounds ) return;

		// A map draws a minimap only when the loader found both its corners and its overview art; no
		// other map's image is substituted for it.
		if ( mapArt is null ) return;
		if ( minimapOverview is null )
			minimapOverview = Texture.Load( DeadlockMounts.Path( mapArt ), false );
		if ( minimapOverview is not { IsValid: true, IsError: false } ) return;

		float size = 210 * scale;
		var panel = new Rect( DeadlockHudLayout.Band( viewport ).Right - size - 24 * scale, viewport.y - size - 140 * scale, size, size );
		hud.DrawRect( panel, DeadlockHudStyle.ClockBackground.WithAlpha( .8f ), new Vector4( 6 * scale ) );
		hud.DrawTexture( minimapOverview, panel );

		// Static and taking their inputs: a capturing local function allocates a closure a frame.
		static Vector2 At( Vector3 world, in MapRect bounds, Rect panel )
		{
			var u = (world.x - bounds.MinX) / bounds.SpanX;
			var v = (bounds.MinY + bounds.SpanY - world.y) / bounds.SpanY;
			return new Vector2( panel.Left + u * panel.Width, panel.Top + v * panel.Height );
		}
		static bool Inside( Vector2 dot, Rect panel ) =>
			dot.x >= panel.Left && dot.x <= panel.Right && dot.y >= panel.Top && dot.y <= panel.Bottom;

		int mine = ListenerTeam();

		// The map's own point-of-interest markers (info_mini_map_marker), each map's shops and its
		// objectives, then the one crate and the one boss that can be standing.
		var entities = this.entities.Items;
		for ( var i = 0; i < entities.Count; i++ )
		{
			var marker = entities[i];
			if ( !marker.IsValid() || !marker.Active || !marker.Classname.Equals( "info_mini_map_marker", StringComparison.OrdinalIgnoreCase ) ) continue;
			var dot = At( marker.WorldPosition, in bounds, panel );
			if ( Inside( dot, panel ) ) hud.DrawCircle( dot, new Vector2( 3 * scale ), DeadlockHudStyle.OffWhite.WithAlpha( .35f ) );
		}

		var shopArt = MinimapArt( "panorama/images/minimap/minimap_shop_psd.vtex", ref minimapShop );
		var shops = shopTriggers.Items;
		for ( var i = 0; i < shops.Count; i++ )
		{
			var shop = shops[i];
			if ( !shop.IsValid() || !shop.Active || !shop.IsShop ) continue;
			var dot = At( shop.WorldPosition, in bounds, panel );
			if ( !Inside( dot, panel ) ) continue;
			if ( shopArt is not null ) hud.DrawTexture( shopArt, new Rect( dot - new Vector2( 6, 6 ) * scale, new Vector2( 12, 12 ) * scale ) );
			else hud.DrawCircle( dot, new Vector2( 3 * scale ), DeadlockHudStyle.OffWhite.WithAlpha( .7f ) );
		}

		var objectives = targets.Items;
		for ( var i = 0; i < objectives.Count; i++ )
		{
			var objective = objectives[i];
			if ( !objective.IsValid() || !objective.Active || objective.DefendingTeam is not (2 or 3) || objective.Midboss.IsValid() ) continue;
			var dot = At( objective.WorldPosition, in bounds, panel );
			if ( !Inside( dot, panel ) ) continue;
			bool alive = objective.DamageTaken < objective.TotalHealth;
			hud.DrawCircle( dot, new Vector2( 4 * scale ), DeadlockHudStyle.OffBlack.WithAlpha( .8f ) );
			hud.DrawCircle( dot, new Vector2( 3 * scale ), TeamTint( objective.DefendingTeam, alive ? .9f : .25f ) );
		}

		var pits = this.pits.Items;
		for ( var i = 0; i < pits.Count; i++ )
		{
			var pit = pits[i];
			if ( !pit.IsValid() || !pit.Active || pit.Waiting ) continue;
			var dot = At( pit.WorldPosition, in bounds, panel );
			if ( !Inside( dot, panel ) ) continue;
			if ( MinimapArt( "panorama/images/minimap/super_neutral_marker_psd.vtex", ref minimapBoss ) is { } art )
				hud.DrawTexture( art, new Rect( dot - new Vector2( 10, 10 ) * scale, new Vector2( 20, 20 ) * scale ) );
		}

		var crates = this.crates.Items;
		for ( var i = 0; i < crates.Count; i++ )
		{
			var crate = crates[i];
			if ( !crate.IsValid() || !crate.Active || !crate.Spawned ) continue;
			var dot = At( crate.WorldPosition, in bounds, panel );
			if ( !Inside( dot, panel ) ) continue;
			if ( MinimapArt( "panorama/images/minimap/gold_crate_marker_psd.vtex", ref minimapCrate ) is { } art )
				hud.DrawTexture( art, new Rect( dot - new Vector2( 6, 6 ) * scale, new Vector2( 12, 12 ) * scale ) );
		}

		var troops = troopers.Items;
		for ( var i = 0; i < troops.Count; i++ )
		{
			var trooper = troops[i];
			if ( !trooper.IsValid() || !trooper.Active ) continue;
			var dot = At( trooper.WorldPosition, in bounds, panel );
			if ( !Inside( dot, panel ) ) continue;
			var team = DeadlockLaneRoutes.TeamFor( trooper.GameObject );
			hud.DrawCircle( dot, new Vector2( 2 * scale ), team == mine ? DeadlockHudStyle.OffWhite : DeadlockHudStyle.OffBlack );
		}

		var heroes = this.heroes.Items;
		for ( var i = 0; i < heroes.Count; i++ )
		{
			var other = heroes[i];
			if ( !other.IsValid() || !other.Active || other.KnockedOut ) continue;
			var dot = At( other.WorldPosition, in bounds, panel );
			if ( !Inside( dot, panel ) ) continue;
			var team = DeadlockLaneRoutes.TeamFor( other.GameObject );
			var radius = (other == hero ? 4.5f : 3.5f) * scale;
			hud.DrawCircle( dot, new Vector2( radius ), DeadlockHudStyle.OffBlack );
			hud.DrawCircle( dot, new Vector2( radius * (other == hero ? .8f : .65f) ),
				team == mine ? DeadlockHudStyle.OffWhite : new Color( .85f, .3f, .3f ) );
		}
	}

	// The scene list rescans on a cadence, so a hero that appeared inside that half second is in the scene
	// before it is in the list. An empty answer is confirmed against a fresh scan before the plate is drawn
	// without a viewer.
	DeadlockHero LocalHero()
	{
		var hero = CachedLocalHero();
		if ( hero is not null ) return hero;
		heroes.Refresh();
		return CachedLocalHero();
	}

	// The hero this machine looks through: the one a local pawn possesses, else the one standing in for this
	// machine's own keys. IsLocalPlayerPawn is set on the machine that drives a hero, so a client resolves its
	// own hero through the possession instead. Same rule as DeadlockLaneRoutes.ListenerTeam, so the chrome and
	// the round never disagree about which hero is being drawn.
	DeadlockHero CachedLocalHero()
	{
		var found = heroes.Items;
		for ( var i = 0; i < found.Count; i++ )
		{
			var hero = found[i];
			if ( !hero.IsValid() || !hero.Active ) continue;
			if ( hero.GetComponent<HeroPossession>() is { IsPossessed: true } possession )
			{
				if ( DeadlockLaneRoutes.LocalPawn( possession.Possessor ) ) return hero;
				continue;
			}
			if ( hero.IsLocalPlayerPawn ) return hero;
		}
		return null;
	}

	// A dash or a jump the hero refused for stamina answers the way a refused page press does: the prompt bar's
	// caption alone, a line under the reticle and under any live prompt, for as long as the answer stands.
	static readonly DeadlockInteractPrompt.Row[] OutOfStamina = [new( null, "Not enough stamina" )];

	void DrawMoveRefusal( DeadlockHero hero )
	{
		if ( hero.MoveRefusalTime <= 0f || hero.MoveRefusalCode != DeadlockHero.MoveRefusedStamina ) return;
		DeadlockInteractPrompt.Draw( Scene, OutOfStamina, .62f );
	}

	// Nothing is possessed, so none of the hero's chrome applies. One line is all this mode says about itself
	// until then: the verb this machine presses use on, or, with no hero to press it on, the menu that has one.
	void DrawOnboarding()
	{
		if ( LocalPawn() is not { } pawn ) return;
		// The hero being looked at draws this same prompt from its own pressable, and it names the hero. Two
		// bars on one anchor would draw over each other.
		if ( pawn.Hovered is HeroPossession { IsPossessed: false } ) return;
		if ( AnyHero() )
			DeadlockInteractPrompt.Draw( Scene, [new DeadlockInteractPrompt.Row( DeadlockHud.Key( pawn ), "Play as hero" )] );
		else
			DeadlockInteractPrompt.Draw( Scene, [new DeadlockInteractPrompt.Row( null, "Spawn a hero from the spawn menu" )] );
	}

	/// <summary>The pawn this machine walks, or null when it has none to walk.</summary>
	PlayerController LocalPawn()
	{
		var found = players.Items;
		for ( var i = 0; i < found.Count; i++ )
		{
			var pawn = found[i];
			if ( pawn.IsValid() && pawn.Active && !pawn.IsProxy && DeadlockLaneRoutes.LocalPawn( pawn.GameObject ) )
				return pawn;
		}
		return null;
	}

	// Whether the scene holds a hero to possess at all. A sandbox session starts with none: heroes are
	// spawned from the mount's own prefabs, which is why the line names that menu instead of a key.
	bool AnyHero()
	{
		var found = possessable.Items;
		for ( var i = 0; i < found.Count; i++ )
			if ( found[i].IsValid() && found[i].Active && !found[i].IsPossessed && found[i].GetComponent<DeadlockHero>() is { IsValid: true, Active: true } )
				return true;
		return false;
	}

	DeadlockLaneRoutes ActiveRound()
	{
		var rounds = this.rounds.Items;
		for ( var i = 0; i < rounds.Count; i++ )
			if ( rounds[i].IsValid() && rounds[i].Active ) return rounds[i];
		return null;
	}

	int ListenerTeam()
	{
		var local = LocalHero();
		return local is null ? 0 : DeadlockLaneRoutes.TeamFor( local.GameObject );
	}

	void DrawSouls( HudPainter hud, DeadlockHero hero, Vector2 viewport )
	{
		DeadlockStore store = null;
		var stores = this.stores.Items;
		for ( var i = 0; i < stores.Count; i++ )
			if ( stores[i].IsValid() && stores[i].SoulsLabel is { Length: > 0 } ) { store = stores[i]; break; }

		// The store's own split: hideout practice counts item value, a live map counts souls balance.
		// Both read the ledger's published wallet, so a client counts the same souls the host does.
		bool practice = store.IsValid() && store.GetComponent<DeadlockEncounters>() is { Training: true };
		int value = practice ? store.ItemValue( hero.GameObject )
			: Scene.GetSystem<DeadlockSoulLedger>()?.Balance( hero.GameObject ) ?? 0;

		// The counter changes on a kill, not a frame: format the value and re-case the label only when either moved.
		if ( value != soulsShown || soulsText is null )
		{
			soulsShown = value;
			soulsText = $"{value:N0}";
		}
		// The wording follows the store that publishes it, so a practice map's label replaces a round's.
		if ( store.IsValid() && store.SoulsLabel is { Length: > 0 } label && !string.Equals( label, soulsSource, StringComparison.Ordinal ) )
		{
			soulsSource = label;
			soulsLabel = label.ToUpperInvariant();
		}

		// #hudCurGoldIcon 20x36 washed shardColor beside .CurrencyLabel's 32px bold shardColor; the
		// label's text-shadow 0px 0px 0px 4.0 offBlack is a 4px spread, stood in for by eight offset
		// passes. #hudGoldLabel rides below at 14px uppercase offWhite .4. The counter is styled at the
		// stylesheet's own 100%, so it takes the HUD root's factor and not the cluster's 120%.
		float soulsScale = DeadlockHudLayout.SoulsScale( viewport );
		if ( SoulGlyph() is { IsValid: true } glyph )
			hud.DrawTexture( glyph, DeadlockHudLayout.SoulsGlyph( viewport ), DeadlockHudStyle.Shard );
		var numberRect = DeadlockHudLayout.SoulsNumber( viewport );
		float font = SoulsFont * soulsScale;
		// Two scopes for the nine passes: the string overload builds a scope per draw.
		var shadow = new TextRendering.Scope( soulsText, DeadlockHudStyle.OffBlack, font, "Inter", 700 );
		for ( int i = 0; i < 8; i++ )
		{
			float angle = i * MathF.PI * .25f;
			hud.DrawText( shadow, numberRect.Position +
				new Vector2( MathF.Cos( angle ), MathF.Sin( angle ) ) * 4 * soulsScale, TextFlag.Left );
		}
		hud.DrawText( new TextRendering.Scope( soulsText, DeadlockHudStyle.Shard, font, "Inter", 700 ),
			numberRect.Position, TextFlag.Left );
		hud.DrawText( soulsLabel ?? "SOULS", LabelFont * soulsScale,
			DeadlockHudStyle.OffWhite.WithAlpha( .4f ), DeadlockHudLayout.SoulsLabel( viewport ), TextFlag.Left );
	}

	// One soul glyph texture, painted on the first draw: the game's icon_soul.vsvg washed shardColor over the
	// dark halo its img-shadow gives the counter icon. Painting needs the render device, which a system's
	// constructor runs without; a failed paint logs once and the counter draws without its glyph.
	Texture SoulGlyph()
	{
		if ( glyphTried ) return soulGlyph;
		glyphTried = true;
		try
		{
			soulGlyph = PaintSoulGlyph( $"Soul Glyph {++glyphSerial}" );
		}
		catch ( Exception e )
		{
			Log.Warning( $"Soul glyph: the plate could not be painted, so the counter draws without it. {e.Message}" );
		}
		return soulGlyph;
	}

	static Texture PaintSoulGlyph( string name )
	{
		const int scale = 4;
		var texture = Texture.CreateRenderTarget( name, ImageFormat.RGBA8888, new Vector2( GlyphWidth, GlyphHeight ) * scale );
		using var painter = Painter.Begin( texture );
		painter.Clear( Color.Transparent );
		using ( painter.Scope() )
		{
			painter.Scale( scale );
			var middle = new Vector2( GlyphWidth, GlyphHeight ) * .5f;
			DeadlockHudStyle.SoulGlyph( painter, middle, GlyphWidth * 1.3f, GlyphHeight * 1.1f, DeadlockHudStyle.OffBlack.WithAlpha( .8f ) );
			DeadlockHudStyle.SoulGlyph( painter, middle, GlyphWidth, GlyphHeight, DeadlockHudStyle.Shard );
		}
		return texture;
	}
}
