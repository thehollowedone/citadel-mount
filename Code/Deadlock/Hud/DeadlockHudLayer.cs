using System;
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
	static readonly FieldInfo Timers = typeof( DeadlockHero ).GetField( "signatureTimers", BindingFlags.Instance | BindingFlags.NonPublic );
	static readonly FieldInfo Charges = typeof( DeadlockHero ).GetField( "signatureCharges", BindingFlags.Instance | BindingFlags.NonPublic );
	static readonly FieldInfo Recharges = typeof( DeadlockHero ).GetField( "signatureRecharges", BindingFlags.Instance | BindingFlags.NonPublic );

	readonly DeadlockHeroVitals vitals;
	readonly Texture soulGlyph;

	public DeadlockHudLayer( Scene scene ) : base( scene )
	{
		vitals = new DeadlockHeroVitals();
		soulGlyph = PaintSoulGlyph();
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
	}

	void DrawAbilityRow( HudPainter hud, DeadlockHero hero, Vector2 viewport, float scale )
	{
		var signatures = hero.Data.Signatures;
		var timers = Timers?.GetValue( hero ) as float[];
		var charges = Charges?.GetValue( hero ) as int[];
		var recharges = Recharges?.GetValue( hero ) as float[];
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

			float remaining = timers is not null && i < timers.Length ? timers[i] : 0;
			int chargeCount = charges is not null && i < charges.Length ? charges[i] : 1;
			float rechargeLeft = recharges is not null && i < recharges.Length ? recharges[i] : 0;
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
