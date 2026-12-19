using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Sandbox.Rendering;

namespace Deadlock;

/// <summary>
/// The fixed screen chrome around the world: the local hero's ability slots, the persistent souls
/// counter and the vitals cluster, at the game's authored layout. The unit bars, damage numbers and
/// the round clock draw elsewhere; this replaces DeadlockHero's ShowHud test overlay, which keeps
/// its own gate. Nothing here draws while the store menu covers the HUD, as the game does under
/// <c>.gShopOpen</c>.
/// </summary>
public sealed class DeadlockHudLayer : GameObjectSystem<DeadlockHudLayer>
{
	// hud_gold_and_ap_container: #gold_and_ap_container bottom-left, margin-left 20, margin-bottom
	// 140; #hudGoldContainer's row starts at margin-left 68; #hudCurGoldIcon 20x36 washed
	// shardColor; .CurrencyLabel 32px bold numericOracle colored shardColor; #hudGoldLabel 14px
	// uppercase offWhite at .4.
	const float SoulsLeft = 88, SoulsBottom = 140, GlyphWidth = 20, GlyphHeight = 36, SoulsFont = 32, LabelFont = 14;

	// citadel_hud_ability_button + hud_ability_icon: .button_container 120x120, radius 4 over #222;
	// #AbilityImage 88x88 radius 5; #AbilityImageCooldown dims offBlack&ee from the top;
	// .cooldownSeconds 30px bold offWhite; the key pill reads .ability_key_container's 14px font at
	// radius 2 on .dark's #333; #slot_signature_2/#slot_signature_3 raise 20px; inert
	// .abilityImageContainer opacity .25.
	const float Plate = 120, PlateGap = 110, PlateRadius = 4, PlateRaise = 20, RowBottom = 10, RowLeft = 560;
	const float IconArea = 88, CooldownFont = 30, KeyFont = 14, InertOpacity = .25f;

	// hud.css ability elements: .air_move_pip 8px circles, offWhite on a 1px #10130D ring, spent
	// pips offBlack behind a #FFEFD766 ring.
	const float ChargePip = 8, ChargeGap = 4;

	// DeadlockHero keeps its signature state private; until the one-line accessors land there, read
	// the arrays through these cached fields. The accessors this wants are, exactly:
	//   public float SignatureCooldownRemaining( int slot ) => signatureTimers[slot];
	//   public int SignatureChargesLeft( int slot ) => signatureCharges[slot];
	//   public float SignatureRechargeLeft( int slot ) => signatureRecharges[slot];
	readonly DeadlockHeroVitals vitals;
	readonly Texture soulGlyph;

	public DeadlockHudLayer( Scene scene ) : base( scene )
	{
		vitals = new DeadlockHeroVitals();
		soulGlyph = PaintSoulGlyph();
		DeadlockHudFeed.Reset();
		Listen( Stage.FinishUpdate, 0, Draw, "DeadlockHudChrome" );
	}

	void Draw()
	{
		if ( Application.IsDedicatedServer || Scene.IsEditor ) return;
		var camera = Scene.Camera;
		if ( !camera.IsValid() ) return;
		var viewport = new Vector2( Screen.Width, Screen.Height );
		if ( viewport.x <= 0 || viewport.y <= 0 ) return;
		if ( Scene.GetAllComponents<DeadlockStore>().Any( s => s.CoversHud ) ) return;
		var hero = Scene.GetAllComponents<DeadlockHero>().FirstOrDefault( h => h.Active && !h.IsProxy );
		if ( !hero.IsValid() || hero.Data is null ) return;

		float scale = DeadlockHudStyle.ChromeScale( viewport );
		var hud = camera.Hud;
		DrawAbilityRow( hud, hero, viewport, scale );
		vitals.Draw( hud, hero, viewport, scale, Time.Now );
		DrawSouls( hud, hero, viewport, scale );
		DrawStatusPills( hud, hero, viewport, scale );
		// The kill feed and scoreboard read the host's static rows: on a client they would show
		// nothing but misleading zeros, so the two wait for the replication this mount doesn't do yet.
		if ( !Networking.IsHost ) return;
		DrawKillFeed( hud, viewport, scale );
		DrawScoreboard( hud, viewport, scale );
		DrawMinimap( hud, hero, viewport, scale );
	}

	// The game's buff bar rides above the ability row: one pill per live status on the local hero,
	// the effect named the way the status specs name them, with the seconds left.
	void DrawStatusPills( HudPainter hud, DeadlockHero hero, Vector2 viewport, float scale )
	{
		var host = hero.GameObject.GetComponentInParent<DeadlockStatusHost>();
		if ( !host.IsValid() ) return;

		float x = (RowLeft - 30) * scale;
		float y = viewport.y - (RowBottom + Plate + 34) * scale;
		foreach ( var (spec, timeLeft) in host.Snapshot() )
		{
			string label = StatusLabel( spec );
			if ( label is null ) continue;

			var scope = new TextRendering.Scope( $"{label} {timeLeft:0.#}", DeadlockHudStyle.OffWhite, 13 * scale, "Inter", 600 );
			float width = scope.Measure().x + 14 * scale;
			var rect = new Rect( x - width, y, width, 22 * scale );
			hud.DrawRect( rect, DeadlockHudStyle.ClockBackground, new Vector4( 3 * scale ) );
			hud.DrawText( scope, rect, TextFlag.Center );
			x -= width + 6 * scale;
		}
	}

	static string StatusLabel( DeadlockStatusSpec spec )
	{
		if ( spec.Stunned ) return "Stunned";
		if ( spec.Root ) return "Rooted";
		if ( spec.SlowPercent > 0f ) return $"Slowed {spec.SlowPercent:0}%";
		if ( spec.HealPerSecond > 0f ) return "Healing";
		if ( spec.DamagePerSecond > 0f ) return "Burning";
		if ( spec.DamageTakenPercent != 0f ) return spec.DamageTakenPercent > 0f
			? $"Vulnerable +{spec.DamageTakenPercent:0}%"
			: $"Resist {-spec.DamageTakenPercent:0}%";
		return null;
	}

	// The kill feed: the last few hero-involved kills, top right, each fading over its last second
	// and a half, names tinted by the team the round knows (neutral gray in free play).
	void DrawKillFeed( HudPainter hud, Vector2 viewport, float scale )
	{
		float y = 24 * scale;
		foreach ( var entry in DeadlockHudFeed.Recent.Reverse() )
		{
			float age = Time.Now - entry.At;
			if ( age > 6f ) continue;
			float alpha = age > 4.5f ? 1f - (age - 4.5f) / 1.5f : 1f;

			var killerScope = new TextRendering.Scope( entry.Killer, TeamTint( entry.KillerTeam, alpha ), 15 * scale, "Inter", 600 );
			var victimScope = new TextRendering.Scope( entry.Victim, TeamTint( entry.VictimTeam, alpha ), 15 * scale, "Inter", 600 );
			var markScope = new TextRendering.Scope( "\u25B8", DeadlockHudStyle.OffWhite.WithAlpha( alpha ), 15 * scale, "Inter", 700 );
			float width = killerScope.Measure().x + victimScope.Measure().x + markScope.Measure().x + 26 * scale;
			var rect = new Rect( viewport.x - (24 + width) * scale, y, width, 24 * scale );
			hud.DrawRect( rect, DeadlockHudStyle.ClockBackground.WithAlpha( ClockBackgroundAlpha * alpha ), new Vector4( 3 * scale ) );

			float x = rect.Left + 10 * scale;
			hud.DrawText( killerScope, new Rect( x, y, killerScope.Measure().x, rect.Height ), TextFlag.LeftCenter );
			x += killerScope.Measure().x + 8 * scale;
			hud.DrawText( markScope, new Rect( x, y, markScope.Measure().x, rect.Height ), TextFlag.LeftCenter );
			x += markScope.Measure().x + 8 * scale;
			hud.DrawText( victimScope, new Rect( x, y, victimScope.Measure().x, rect.Height ), TextFlag.LeftCenter );
			y += 28 * scale;
		}
	}

	// citadel_hud_top_bar's panels sit on #00000090.
	const float ClockBackgroundAlpha = 144f / 255f;

	static Color TeamTint( int team, float alpha ) => team switch
	{
		2 => DeadlockHudStyle.Team1.WithAlpha( alpha ),
		1 => DeadlockHudStyle.Team2.WithAlpha( alpha ),
		_ => DeadlockHudStyle.OffWhite.WithAlpha( alpha * .8f ),
	};

	// The scoreboard: hold Tab. One row per hero pawn, both teams, kill/death counts from the
	// feed's ledger and the soul balance the ledger exposes on this machine.
	void DrawScoreboard( HudPainter hud, Vector2 viewport, float scale )
	{
		if ( !Input.Keyboard.Down( "Tab" ) ) return;

		var heroes = Scene.GetAllComponents<DeadlockHero>().Where( h => h.Active && h.Data is not null ).ToList();
		if ( heroes.Count == 0 ) return;

		float width = 460 * scale;
		float rowHeight = 30 * scale;
		float height = (66 + heroes.Count * (rowHeight + 4)) * scale;
		var panel = new Rect( (viewport.x - width) * .5f, (viewport.y - height) * .5f, width, height );
		hud.DrawRect( panel, DeadlockHudStyle.OffBlack.WithAlpha( .88f ), new Vector4( 6 * scale ) );

		var ledger = Scene.GetSystem<DeadlockSoulLedger>();
		var title = new TextRendering.Scope( "SCOREBOARD", DeadlockHudStyle.OffWhite, 17 * scale, "Inter", 700 );
		hud.DrawText( title, new Rect( panel.Left + 18 * scale, panel.Top + 12 * scale, width - 36 * scale, 24 * scale ), TextFlag.LeftCenter );

		hud.DrawText( new TextRendering.Scope( "K / D", DeadlockHudStyle.OffWhite.WithAlpha( .35f ), 11 * scale, "Inter", 500 ),
			new Rect( panel.Left + width * .55f, panel.Top + 34 * scale, width * .2f, 14 * scale ), TextFlag.LeftCenter );
		hud.DrawText( new TextRendering.Scope( "SOULS", DeadlockHudStyle.OffWhite.WithAlpha( .35f ), 11 * scale, "Inter", 500 ),
			new Rect( panel.Left + width - 130 * scale, panel.Top + 34 * scale, 100 * scale, 14 * scale ), TextFlag.RightCenter );

		float y = panel.Top + 52 * scale;
		foreach ( var group in heroes.OrderBy( h => DeadlockLaneRoutes.TeamFor( h.GameObject ) ).ThenBy( h => h.GameObject.Id ) )
		{
			int team = DeadlockLaneRoutes.TeamFor( group.GameObject );
			var tint = TeamTint( team, 1f );
			var (kills, deaths) = DeadlockHudFeed.Score( group.GameObject );
			string name = group.Data.Name.StartsWith( "hero_", StringComparison.OrdinalIgnoreCase ) ? group.Data.Name[5..] : group.Data.Name;
			int souls = ledger is not null ? ledger.Balance( group.GameObject ) : 0;

			var nameScope = new TextRendering.Scope( name, tint, 15 * scale, "Inter", 600 );
			var scoreScope = new TextRendering.Scope( $"{kills} / {deaths}", DeadlockHudStyle.OffWhite, 15 * scale, "Inter", 500 );
			var soulScope = new TextRendering.Scope( souls > 0 ? $"{souls:N0}" : "-", DeadlockHudStyle.Shard, 15 * scale, "Inter", 500 );
			hud.DrawRect( new Rect( panel.Left + 12 * scale, y, width - 24 * scale, rowHeight ), DeadlockHudStyle.ClockBackground.WithAlpha( ClockBackgroundAlpha * .6f ), new Vector4( 3 * scale ) );
			hud.DrawText( nameScope, new Rect( panel.Left + 26 * scale, y, width * .5f, rowHeight ), TextFlag.LeftCenter );
			hud.DrawText( scoreScope, new Rect( panel.Left + width * .55f, y, width * .2f, rowHeight ), TextFlag.LeftCenter );
			hud.DrawText( soulScope, new Rect( panel.Left + width - 130 * scale, y, 100 * scale, rowHeight ), TextFlag.RightCenter );
			y += rowHeight + 4 * scale;
		}
	}

	// The slot's m_strAbilityImage names a file://{images} hud ability; the mount serves the same art
	// as a panorama vtex. Cached per path; a missing one stays null.
	static readonly Dictionary<string, Texture> AbilityIcons = [];

	static Texture AbilityIcon( string source )
	{
		const string prefix = "file://{images}/hud/abilities/";
		if ( !source.StartsWith( prefix, StringComparison.Ordinal ) ) return null;
		var path = DeadlockMounts.Path( $"panorama/images/hud/abilities/{source[prefix.Length..][..^4]}_psd.vtex" );
		if ( AbilityIcons.TryGetValue( path, out var cached ) ) return cached;
		AbilityIcons[path] = Texture.Load( path, false );
		return AbilityIcons[path] is { IsValid: true, IsError: false } ? AbilityIcons[path] : null;
	}

	// The minimap: the game's own overview image with live dots over it. The world→image mapping comes
	// from the lanes' own extents, which is why only the lanes map draws one.
	Texture minimapOverview;
	Vector3 minimapMins, minimapMaxs;

	void DrawMinimap( HudPainter hud, DeadlockHero hero, Vector2 viewport, float scale )
	{
		var routes = Scene.GetAllComponents<DeadlockLaneRoutes>().FirstOrDefault( r => r.Active );
		if ( !routes.IsValid() || routes.Tracks.Count == 0 ) return;

		if ( minimapMins == Vector3.Zero )
		{
			var mins = new Vector3( float.MaxValue );
			var maxs = new Vector3( float.MinValue );
			foreach ( var track in routes.Tracks )
				foreach ( var point in track.Points )
				{
					mins = Vector3.Min( mins, point );
					maxs = Vector3.Max( maxs, point );
				}
			minimapMins = mins - new Vector3( 240, 0, 240 );
			minimapMaxs = maxs + new Vector3( 240, 0, 240 );
			minimapOverview = Texture.Load( DeadlockMounts.Path( "panorama/images/overviews/2bases_2lanes_tga.vtex" ), false );
		}
		if ( minimapOverview is not { IsValid: true, IsError: false } ) return;

		var size = 210 * scale;
		var panel = new Rect( viewport.x - size - 24 * scale, viewport.y - size - 140 * scale, size, size );
		hud.DrawRect( panel, DeadlockHudStyle.ClockBackground.WithAlpha( .8f ), new Vector4( 6 * scale ) );
		hud.DrawTexture( minimapOverview, panel );

		Vector2 At( Vector3 world )
		{
			var u = (world.x - minimapMins.x) / (minimapMaxs.x - minimapMins.x);
			var v = (world.z - minimapMins.z) / (minimapMaxs.z - minimapMins.z);
			return new Vector2( panel.Left + u * panel.Width, panel.Top + v * panel.Height );
		}

		foreach ( var trooper in Scene.GetAllComponents<MountedLaneTrooper>() )
		{
			if ( !trooper.IsValid() || !trooper.Active ) continue;
			var dot = At( trooper.WorldPosition );
			if ( dot.x < panel.Left || dot.x > panel.Right || dot.y < panel.Top || dot.y > panel.Bottom ) continue;
			var team = DeadlockLaneRoutes.TeamFor( trooper.GameObject );
			hud.DrawCircle( dot, new Vector2( 2 * scale ), team == ListenerTeam() ? DeadlockHudStyle.OffWhite : DeadlockHudStyle.OffBlack );
		}
		foreach ( var other in Scene.GetAllComponents<DeadlockHero>() )
		{
			if ( !other.IsValid() || !other.Active || other.KnockedOut ) continue;
			var dot = At( other.WorldPosition );
			if ( dot.x < panel.Left || dot.x > panel.Right || dot.y < panel.Top || dot.y > panel.Bottom ) continue;
			var team = DeadlockLaneRoutes.TeamFor( other.GameObject );
			var radius = (other == hero ? 4.5f : 3.5f) * scale;
			hud.DrawCircle( dot, new Vector2( radius ), DeadlockHudStyle.OffBlack );
			hud.DrawCircle( dot, new Vector2( radius * (other == hero ? .8f : .65f) ),
				team == ListenerTeam() ? DeadlockHudStyle.OffWhite : new Color( .85f, .3f, .3f ) );
		}
	}

	int ListenerTeam()
	{
		var local = Scene.GetAllComponents<DeadlockHero>().FirstOrDefault( h => h.Active && !h.IsProxy );
		return local is null ? 0 : DeadlockLaneRoutes.TeamFor( local.GameObject );
	}

	void DrawAbilityRow( HudPainter hud, DeadlockHero hero, Vector2 viewport, float scale )
	{
		var signatures = hero.Data.Signatures;
		float reduction = (hero.GearCooldownReduction + hero.BridgeStat( "MODIFIER_VALUE_COOLDOWN_REDUCTION_PERCENTAGE" )) * .01f;

		for ( int i = 0; i < 4; i++ )
		{
			var skill = signatures is { Count: 4 } ? signatures[i] : null;
			float raise = i is 1 or 2 ? PlateRaise * scale : 0;
			var plateRect = new Rect( (RowLeft + i * PlateGap) * scale,
				viewport.y - (RowBottom + Plate) * scale - raise, Plate * scale, Plate * scale );
			var iconRect = new Rect( plateRect.Center - new Vector2( IconArea, IconArea ) * .5f * scale,
				new Vector2( IconArea, IconArea ) * scale );

			// CitadelHudAbilityButton's #222 plate at radius 4; an inert slot dims to the game's .25.
			hud.DrawRect( plateRect, new Color( 2f / 15f, 2f / 15f, 2f / 15f ), new Vector4( PlateRadius * scale ) );
			hud.DrawRect( iconRect, skill is null ? DeadlockHudStyle.OffWhite.WithAlpha( InertOpacity * .25f )
				: DeadlockHudStyle.OffWhite.WithAlpha( .22f ), new Vector4( 5 * scale ) );
			// #AbilityImage: the game's own art over the plate, when the mount serves it.
			if ( skill?.Data?.GetStringProperty( "m_strAbilityImage" ) is { } image && AbilityIcon( image ) is { } icon )
				hud.DrawTexture( icon, iconRect );

			float remaining = hero.SignatureCooldownRemaining( i );
			int chargeCount = hero.SignatureChargesLeft( i );
			float rechargeLeft = hero.SignatureRechargeLeft( i );
			if ( skill is not null && remaining > 0 )
			{
				// #AbilityImageCooldown: the offBlack&ee dim runs the cooldown down from the icon's top.
				float total = MathF.Max( .01f, skill.Cooldown * (1 - reduction) );
				float fraction = Math.Clamp( remaining / total, 0, 1 );
				hud.DrawRect( new Rect( iconRect.Left, iconRect.Top, iconRect.Width, iconRect.Height * fraction ),
					DeadlockHudStyle.OffBlack.WithAlpha( 234f / 255f ) );
				hud.DrawText( MathF.Ceiling( remaining ).ToString( "0" ), CooldownFont * scale, DeadlockHudStyle.OffWhite,
					iconRect, TextFlag.Center );
			}
			if ( skill is { Charges: > 1 } )
			{
				// One pip per charge over the plate: available pips solid offWhite, the recharging one
				// growing in, spent ones offBlack behind a faint offWhite ring.
				float recharge = 1 - Math.Clamp( rechargeLeft / MathF.Max( .01f, skill.ChargeInterval ), 0, 1 );
				float rowWidth = (skill.Charges * ChargePip + (skill.Charges - 1) * ChargeGap) * scale;
				for ( int c = 0; c < skill.Charges; c++ )
				{
					var center = new Vector2( plateRect.Left + (plateRect.Width - rowWidth) * .5f
						+ (c * (ChargePip + ChargeGap) + ChargePip * .5f) * scale, plateRect.Top - ChargePip * scale );
					float radius = ChargePip * .5f * scale;
					hud.DrawCircle( center, new Vector2( radius ), DeadlockHudStyle.OffBlack.WithAlpha( .6f ) );
					if ( c < chargeCount )
					{
						float filled = c + 1 < chargeCount ? 1f : recharge;
						hud.DrawCircle( center, new Vector2( MathF.Max( 0, radius * (filled * .8f + .2f) ) ), DeadlockHudStyle.OffWhite );
					}
					else
					{
						hud.DrawCircle( center, new Vector2( radius - 1 ), DeadlockHudStyle.OffWhite.WithAlpha( .4f ) );
						hud.DrawCircle( center, new Vector2( radius - 2 ), DeadlockHudStyle.OffBlack.WithAlpha( .6f ) );
					}
				}
			}
			string key = (Input.GetButtonOrigin( $"Slot{i + 1}" ) ?? $"Slot{i + 1}").ToUpperInvariant();
			var keyScope = new TextRendering.Scope( key, new Color( .8f, .8f, .8f ), KeyFont * scale, "Inter", 700 );
			float pillWidth = keyScope.Measure().x + 12 * scale;
			var pillRect = new Rect( plateRect.Center.x - pillWidth * .5f, plateRect.Bottom - (KeyFont + 9) * scale,
				pillWidth, (KeyFont + 7) * scale );
			hud.DrawRect( pillRect, new Color( .2f, .2f, .2f ), new Vector4( 2 * scale ) );
			hud.DrawText( keyScope, pillRect, TextFlag.Center );
		}
	}

	void DrawSouls( HudPainter hud, DeadlockHero hero, Vector2 viewport, float scale )
	{
		var store = Scene.GetAllComponents<DeadlockStore>().FirstOrDefault( s => s.SoulsLabel is { Length: > 0 } );
		// The store's own split: hideout practice counts item value, a live map counts souls balance.
		// Both are host-side ledger reads; a connected client's balance is not synced.
		bool practice = store.IsValid() && store.GetComponent<DeadlockEncounters>() is { Training: true };
		int value = practice ? store.ItemValue( hero.GameObject )
			: Scene.GetSystem<DeadlockSoulLedger>()?.Balance( hero.GameObject ) ?? 0;

		// #hudCurGoldIcon 20x36 washed shardColor beside .CurrencyLabel's 32px bold shardColor; the
		// label's text-shadow 0px 0px 0px 4.0 offBlack is a spread glow, stood in for by a four-way
		// offset pass. #hudGoldLabel rides below at 14px uppercase offWhite .4.
		hud.DrawTexture( soulGlyph, new Rect( SoulsLeft * scale, viewport.y - (SoulsBottom + GlyphHeight) * scale,
			GlyphWidth * scale, GlyphHeight * scale ), DeadlockHudStyle.Shard );
		var numberRect = new Rect( (SoulsLeft + GlyphWidth + 6) * scale, viewport.y - (SoulsBottom + SoulsFont * 1.2f) * scale,
			240 * scale, SoulsFont * 1.4f * scale );
		string amount = $"{value:N0}";
		foreach ( var offset in new[] { new Vector2( 2, 0 ), new Vector2( -2, 0 ), new Vector2( 0, 2 ), new Vector2( 0, -2 ) } )
			hud.DrawText( amount, SoulsFont * scale, DeadlockHudStyle.OffBlack, numberRect.Position + offset * scale, TextFlag.Left );
		hud.DrawText( amount, SoulsFont * scale, DeadlockHudStyle.Shard, numberRect.Position, TextFlag.Left );
		hud.DrawText( store.IsValid() ? store.SoulsLabel.ToUpperInvariant() : "SOULS", LabelFont * scale,
			DeadlockHudStyle.OffWhite.WithAlpha( .4f ), numberRect.Position + new Vector2( 5 * scale, SoulsFont * 1.2f * scale ), TextFlag.Left );
	}

	// One soul glyph texture, painted once: the shardColor flame with the dark halo the game's
	// img-shadow gives the counter icon. The layer lives as long as the scene, so the texture does too.
	static Texture PaintSoulGlyph()
	{
		const int scale = 4;
		var texture = Texture.CreateRenderTarget( "Soul Glyph", ImageFormat.RGBA8888, new Vector2( GlyphWidth, GlyphHeight ) * scale );
		using var painter = Painter.Begin( texture );
		painter.Clear( Color.Transparent );
		using ( painter.Scope() )
		{
			painter.Scale( scale );
			painter.Fill = DeadlockHudStyle.OffBlack.WithAlpha( .8f );
			DeadlockHudStyle.SoulGlyph( painter, new Vector2( GlyphWidth, GlyphHeight ) * .5f, GlyphWidth * 1.3f, GlyphHeight * 1.1f );
			painter.Fill = DeadlockHudStyle.Shard;
			DeadlockHudStyle.SoulGlyph( painter, new Vector2( GlyphWidth, GlyphHeight ) * .5f, GlyphWidth, GlyphHeight );
		}
		return texture;
	}
}
