using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox.Rendering;

namespace Deadlock;

/// <summary>
/// The local hero's ability row, from hud_ability_icon.vcss: four .button_container plates of 120x120
/// on a 110 pitch (margin 0 -5px), slots 2 and 3 lifted by the 20px margin their ids carry, an 88x88
/// radius-5 icon inside each, the cooling_down mask over the icon's top, the .cooldown_timer number,
/// the #charges_container badge and the .ability_key_container pill. #hud_signature runs at ui-scale
/// 90%, so the row draws at <see cref="DeadlockHudLayout.PlateScale"/>. The mounts art is the game's own
/// ability frames, washed the way the stylesheet washes them.
/// </summary>
internal sealed class DeadlockAbilityRow
{
	// #AbilitiesContainer carries no geometry in the stylesheet — the game positions it from the
	// abilityOffsetX/abilityOffsetY defines in code — but #hud_signature's own declarations say where
	// the row sits in the cluster: horizontal-align center, vertical-align bottom. DeadlockHudLayout
	// carries those into screen rects.

	// Nothing here reads the stylesheet's .not_trained or #AbilityUpgradePips until the hero has ranks to
	// carry; both are drawn below from SignatureLevel/CanTrainSignature/CanUpgradeSignature.
	static readonly Dictionary<string, Texture> Icons = [];
	readonly float[] readyAt = [float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity];
	readonly bool[] cooling = new bool[4];

	// The four slots' bindings, named once: the action name is what the origin lookup takes, and the label the
	// cap draws is that origin uppercased. Both are rebuilt only when a slot's binding moves.
	static readonly string[] Bindings = ["Slot1", "Slot2", "Slot3", "Slot4"];
	readonly string[] keyOrigins = new string[4];
	readonly string[] keyLabels = new string[4];

	string KeyLabel( int slot )
	{
		var origin = Input.GetButtonOrigin( Bindings[slot] ) ?? Bindings[slot];
		if ( !string.Equals( origin, keyOrigins[slot], StringComparison.Ordinal ) )
		{
			keyOrigins[slot] = origin;
			keyLabels[slot] = origin.ToUpperInvariant();
		}
		return keyLabels[slot];
	}

	static Texture Cached( string path )
	{
		if ( Icons.TryGetValue( path, out var cached ) ) return cached;
		Icons[path] = Texture.Load( path, false );
		return Icons[path] is { IsValid: true, IsError: false } ? Icons[path] : null;
	}

	// The slot's m_strAbilityImage names a file://{images} hud ability; the mount serves the same art
	// as a panorama vtex. Cached per path; a missing one stays null.
	static Texture AbilityIcon( string source )
	{
		const string prefix = "file://{images}/hud/abilities/";
		if ( !source.StartsWith( prefix, StringComparison.Ordinal ) ) return null;
		return Cached( DeadlockMounts.Path( $"panorama/images/hud/abilities/{source[prefix.Length..][..^4]}_psd.vtex" ) );
	}

	// .ability_bg: the frame the plate is washed with keybindBGColor. CitadelAbilityIcon.Tier0 through
	// Tier3 carry one frame each (ability_frame_passive_0 to _3), and an ability's tier is the rank it has
	// bought past its first, so the frame is the slot's rank made visible. Loaded on the first draw: the
	// layer builds this row while the scene is built, where the assets may not be mounted yet.
	static Texture[] plateArt;

	static Texture[] PlateArt => plateArt ??= [.. Enumerable.Range( 0, 4 ).Select( tier =>
		Cached( DeadlockMounts.Path( $"panorama/images/hud/core/ability_frame_passive_{tier}_psd.vtex" ) ) )];

	/// <summary>
	/// One tint for the glyph, carrying both the wash its state gives it and that state's opacity: offBlack
	/// at 0.95 for a trained ready slot, offBlack&30 dimmed to .cooling_down's 0.6 while it waits, white at
	/// 0.05 for a slot with no rank, and white at full while the slot can take a point.
	/// </summary>
	static Color IconTint( bool available, bool trained, bool trainable )
	{
		if ( trainable ) return Color.White;
		if ( !trained ) return Color.White.WithAlpha( DeadlockHudStyle.AbilityUntrainedOpacity );
		if ( !available ) return DeadlockHudStyle.OffBlack.WithAlpha( DeadlockHudStyle.AbilityNotReadyWash * DeadlockHudStyle.AbilityColdImage );
		return DeadlockHudStyle.OffBlack.WithAlpha( DeadlockHudStyle.AbilityImageOpacity );
	}

	public void Draw( HudPainter hud, DeadlockHero hero, Vector2 viewport, float scale, float now )
	{
		var signatures = hero.Data.Signatures;
		float row = DeadlockHudLayout.PlateScale( scale );
		// The slot whose cast a resource pool pays for, if the hero has one: its bar draws under the row.
		int poolSlot = -1;

		for ( int i = 0; i < 4; i++ )
		{
			var skill = signatures is { Count: 4 } ? signatures[i] : null;
			var plateRect = DeadlockHudLayout.Plate( viewport, scale, i );
			var iconRect = DeadlockHudLayout.PlateIcon( plateRect, scale );

			// AbilityChargesConditionally quarters a pool that ResourceCost sizes; the quarters are not casts the
			// row can count off, so a pooled slot reads its pool for readiness - the same Full the hero's own
			// readiness reads - and none of the charge machinery.
			bool pooled = skill is not null && Pooled( skill );
			var pool = pooled ? DeadlockSkullParts.Of( hero ) : null;

			float remaining = hero.SignatureCooldownRemaining( i );
			int chargeCount = hero.SignatureChargesLeft( i );
			float rechargeLeft = hero.SignatureRechargeLeft( i );
			bool charged = hero.SignatureCharged( i );
			// The cooldown and a live repeat are separate gates, and the press takes the repeat first, so a slot
			// whose running cast still answers its key draws ready with the sweep left on it.
			bool repeating = skill is not null && hero.SignatureRepeats( i );
			// A slot the mount cannot cast has no clock to sweep and no charge to count, so it draws unavailable in
			// the words the tooltip and the refusal use rather than as a slot that is merely waiting.
			bool unavailable = hero.SignatureUnavailable( i );
			bool onCooldown = skill is not null && !unavailable && !hero.SignatureReady( i );
			bool available = !unavailable && (!onCooldown || repeating);
			// A drained charged slot sweeps on its charge interval; every other slot on its cooldown. A pool pays
			// a cast outright, so it sweeps nothing and its bar carries the wait.
			float sweepLeft = unavailable || pooled ? 0f : charged ? (chargeCount <= 0 ? rechargeLeft : 0) : remaining;
			float sweepTotal = charged ? hero.SignatureChargeGap( i ) : skill is null ? 0 : hero.SignatureCooldown( i );
			if ( cooling[i] && !onCooldown ) readyAt[i] = now;
			cooling[i] = onCooldown;
			if ( pooled && poolSlot < 0 && hero.SignatureLevel( i ) > 0 ) poolSlot = i;

			float flash = DeadlockHudStyle.ReadyFlash( now - readyAt[i] );
			var art = flash > 0 ? plateRect.Grow( plateRect.Width * (DeadlockHudStyle.AbilityFlashPeak - 1) * .5f * flash ) : plateRect;

			// The slot's rank: an untrained slot is Tier0.not_trained, a trained one draws its own tier's
			// frame, and either can offer the next rank while the hero holds the unlock or the points. A slot the
			// hero's data binds no ability in, or one the mount has no cast for, is no ability at all: it draws cold,
			// with the untrained icon and the key pill's dimmed letter, and it never pulses for a point.
			int level = hero.SignatureLevel( i );
			bool trained = !unavailable && (skill is null || level > 0);
			var frame = PlateArt[Math.Clamp( level - 1, 0, PlateArt.Length - 1 )];
			bool trainable = hero.CanTrainSignature( i ) || hero.CanUpgradeSignature( i );

			// .ability_upgrade_available .ability_bg: IconClickable washes the frame toward deadlockGreen and
			// out to 1.03 once a second, which is what the game shows a player who has a point to spend.
			float pulse = trainable ? DeadlockHudStyle.TrainablePulse( now ) : 0f;
			var frameRect = pulse > 0
				? art.Grow( art.Width * (DeadlockHudStyle.AbilityTrainablePeak - 1) * .5f * pulse ) : art;
			var wash = available ? DeadlockHudStyle.KeybindPlate : Color.Black;
			if ( pulse > 0 ) wash = Color.Lerp( wash, DeadlockHudStyle.AbilityTrainable, pulse );

			// .ability_not_ready .ability_bg drops the plate to 0.05; .cooling_down .ability_ring washes
			// it black; CitadelAbilityIcon.Tier0.not_trained leaves it at 0.1. Without the frame art the
			// plate is the #222 the older button sheet carries.
			float plateAlpha = available ? 1f : DeadlockHudStyle.AbilityColdPlate;
			if ( !trained ) plateAlpha = MathF.Min( plateAlpha, DeadlockHudStyle.AbilityUntrainedPlate );
			if ( frame is not null )
				hud.DrawTexture( frame, frameRect, wash.WithAlpha( plateAlpha ) );
			else
				hud.DrawRect( frameRect, new Color( 2f / 15f, 2f / 15f, 2f / 15f, plateAlpha ), new Vector4( 4 * row ) );

			// .ability_image: the hero's own art, a white glyph (the hud's ability_*_psd.vtex carry no colour
			// of their own), washed offBlack over the plate. .not_trained washes it white at 0.05,
			// .ability_not_ready offBlack&30, .ability_upgradable white at 1, .cooling_down 0.6.
			var icon = skill?.Data?.GetStringProperty( "m_strAbilityImage" ) is { } image ? AbilityIcon( image ) : null;
			if ( icon is not null )
			{
				var shown = trained ? iconRect : new Rect( iconRect.Center.x - iconRect.Width * .5f,
					iconRect.Center.y - iconRect.Height * DeadlockHudStyle.AbilityUntrainedImage * .5f,
					iconRect.Width, iconRect.Height * DeadlockHudStyle.AbilityUntrainedImage );
				hud.DrawTexture( icon, shown, IconTint( available, trained, trainable ) );
			}

			// #AbilityUpgradePips: a 12x3 bar per rank the slot can reach, lit up to the rank it has.
			// .not_trained collapses the row, so only a trained slot carries one.
			if ( skill is not null && level > 0 )
			{
				var pipRadius = new Vector4( DeadlockHudStyle.AbilityPipHeight * .5f * row );
				for ( var rank = 0; rank < hero.SignatureMaxLevel( i ); rank++ )
					hud.DrawRect( DeadlockHudLayout.PlatePip( plateRect, scale, rank ),
						rank < level ? DeadlockHudStyle.AbilityPipReached : DeadlockHudStyle.AbilityPipLocked, pipRadius );
			}

			// .cooling_down #cooldown_mask: offBlack&ee at 0.90 over the icon, its height the remaining
			// share of the cooldown, wiped from the icon's top down.
			if ( skill is not null && sweepLeft > 0 )
			{
				float mask = DeadlockHudStyle.CooldownMask( sweepLeft, sweepTotal );
				if ( mask > 0 )
					hud.DrawRect( new Rect( iconRect.Left, iconRect.Top, iconRect.Width, iconRect.Height * mask ),
						DeadlockHudStyle.AbilityMask.WithAlpha( 238f / 255f * DeadlockHudStyle.AbilityMaskOpacity ),
						new Vector4( DeadlockHudStyle.AbilityIconRadius * row ) );
				// .cooldown_timer 32px bold offWhite with its 6.0 offBlack spread.
				Outlined( hud, DeadlockHudText.Number( (int)MathF.Ceiling( sweepLeft ) ), DeadlockHudStyle.AbilityCooldownFont * row,
					DeadlockHudStyle.OffWhite, DeadlockHudStyle.OffBlack,
					DeadlockHudStyle.AbilityCooldownSpread * row, iconRect, 800 );
			}

			// #charges_container: the 23px round badge at the icon's top-left with #charges' 18px count.
			if ( charged )
			{
				float badge = DeadlockHudStyle.AbilityChargeBadge * row;
				// .cooling_down #charges_container washes the gradient grey, which is a half multiply.
				var badgeColor = Color.Lerp( DeadlockHudStyle.AbilityChargeTop, DeadlockHudStyle.AbilityChargeBottom, .5f );
				if ( !available ) badgeColor = new Color( badgeColor.r * .5f, badgeColor.g * .5f, badgeColor.b * .5f, badgeColor.a );
				var badgeCenter = new Vector2( plateRect.Left + badge * .5f, plateRect.Top + badge * .5f );
				hud.DrawCircle( badgeCenter, new Vector2( badge ), badgeColor );
				Outlined( hud, DeadlockHudText.Number( Math.Max( 0, chargeCount ) ), DeadlockHudStyle.AbilityChargeFont * row,
					DeadlockHudStyle.OffWhite, DeadlockHudStyle.OffBlack.WithAlpha( .565f ), 1.5f * row,
					new Rect( badgeCenter - new Vector2( badge ), new Vector2( badge ) ), 800 );
			}

			// AbilityCooldownEndChanged: the plate washes spiritBrightColor&F0 over the 0.5s flare.
			if ( flash > 0 )
				hud.DrawRect( art, DeadlockHudStyle.AbilityReadyFlash.WithAlpha( DeadlockHudStyle.AbilityReadyFlash.a * flash ),
					new Vector4( 4 * row ) );

			// .ability_key_container: 24x18 at radius 2 on its #dedede wash, the 14px bold offBlack&ee
			// .ability_key letter inside, 5px above the plate's bottom edge. .ability_not_ready drops
			// it to 0.2, .not_trained to 0.4.
			string key = KeyLabel( i );
			// A slot the mount cannot cast takes the not-ready letter rather than the untrained one's promise of a point.
			float alphaKey = unavailable ? DeadlockHudStyle.AbilityKeyNotReady
				: skill is null || !trained ? .4f : available ? 1f : DeadlockHudStyle.AbilityKeyNotReady;
			var keyScope = new TextRendering.Scope( key, DeadlockHudStyle.AbilityKeyText.WithAlpha( alphaKey ),
				DeadlockHudStyle.AbilityKeyFont * row, "Inter", 700 );
			float pillWidth = MathF.Max( DeadlockHudStyle.AbilityKeyWidth * row, keyScope.Measure().x + 8 * row );
			float pillHeight = DeadlockHudStyle.AbilityKeyHeight * row;
			var pillRect = new Rect( plateRect.Center.x - pillWidth * .5f,
				plateRect.Bottom - DeadlockHudStyle.AbilityKeyBottom * row - pillHeight, pillWidth, pillHeight );
			hud.DrawRect( pillRect, DeadlockHudStyle.AbilityKeyPlate.WithAlpha( alphaKey ),
				new Vector4( DeadlockHudStyle.AbilityKeyRadius * row ) );
			hud.DrawText( keyScope, pillRect, TextFlag.Center );

			// The entry's button hint for a live repeat (the lunge's attacks_left "Recast"), in the key pill's own
			// treatment, under the plate on the side the entry gives its hints. The hint states words only; the
			// count it is about belongs to the cast's modifier and draws at the HUD's centre, below.
			var repeat = skill is not null ? hero.SignatureRepeatHint( i ) : null;
			if ( repeat is { } hint && RepeatLabel( skill, hint.Context ) is { Length: > 0 } label )
			{
				var hintScope = new TextRendering.Scope( label, DeadlockHudStyle.AbilityKeyText,
					DeadlockHudStyle.AbilityKeyFont * row, "Inter", 700 );
				var hintRect = DeadlockHudLayout.PlateHint( plateRect, scale, hintScope.Measure().x + 8 * row );
				hud.DrawRect( hintRect, DeadlockHudStyle.AbilityKeyPlate, new Vector4( DeadlockHudStyle.AbilityKeyRadius * row ) );
				hud.DrawText( hintScope, hintRect, TextFlag.Center );
			}
		}
		if ( poolSlot >= 0 )
			DrawPool( hud, hero, viewport, scale, signatures[poolSlot] );
		if ( CentreModifierOf( hero ) is { } modifier )
			DrawCentre( hud, viewport, scale, modifier );
	}

	// The first slot whose live cast names a centre modifier, with the modifier's own token and count.
	static (string Name, int Count)? CentreModifierOf( DeadlockHero hero )
	{
		for ( int i = 0; i < 4; i++ )
			if ( hero.SignatureCentreModifier( i ) is { } found ) return found;
		return null;
	}

	// #status_bars: 850 wide, 240 tall, vertical-align bottom with a 120px margin, flow-children down, so its
	// first child sits at the container's top - where #hud_modifiers' centre entries draw.
	const float StatusBarsHeight = 240, StatusBarsBottom = 120;

	// The words a centre modifier's token resolves to, resolved once per token the way the pool's label is.
	static readonly Dictionary<string, string> CentreLabels = new( StringComparer.Ordinal );

	/// <summary>
	/// A modifier an ability puts at the HUD's centre, drawn from the entry's own block: the localisation token it
	/// names over the count the cast reports, in the key pill's treatment, which is the mount's one plate for a
	/// line of words. The mount has no other surface for a modifier that is not a status.
	/// </summary>
	void DrawCentre( HudPainter hud, Vector2 viewport, float scale, (string Name, int Count) modifier )
	{
		if ( !CentreLabels.TryGetValue( modifier.Name, out var words ) )
			CentreLabels[modifier.Name] = words = DeadlockLocalization.Say( modifier.Name ) ?? "";
		if ( words.Length == 0 ) return;

		float row = DeadlockHudLayout.PlateScale( scale );
		var band = DeadlockHudLayout.Band( viewport );
		var scope = new TextRendering.Scope( $"{words.ToUpperInvariant()} ×{modifier.Count}", DeadlockHudStyle.AbilityKeyText,
			DeadlockHudStyle.AbilityKeyFont * row, "Inter", 700 );
		float width = scope.Measure().x + 8 * row;
		var rect = new Rect( band.Center.x - width * .5f,
			viewport.y - (StatusBarsBottom + StatusBarsHeight) * DeadlockHudStyle.RootScale( viewport ),
			width, DeadlockHudStyle.AbilityKeyHeight * row );
		hud.DrawRect( rect, DeadlockHudStyle.AbilityKeyPlate, new Vector4( DeadlockHudStyle.AbilityKeyRadius * row ) );
		hud.DrawText( scope, rect, TextFlag.Center );
	}

	// The Jar of the Dead's conditional charge: its AbilityCharges quarter the ResourceCost pool it pays a cast
	// from, so they are quarters of a bar rather than casts the row can count off.
	static bool Pooled( DeadlockHeroData.Slot skill ) => skill.Key == DeadlockSkullParts.JarKey;

	// The pool's label is the game's, resolved once: a per-frame Line() runs the markup rules every draw.
	static string poolLabel;
	static string PoolLabel => poolLabel ??= (DeadlockLocalization.Line( "PartCollectionRequired_label" ) ?? "").ToUpperInvariant();

	// A repeat hint's words come from the ability's own button hint for the context its cast reports, resolved
	// once per ability and context, uppercased the way the plate's key cap is.
	static readonly Dictionary<string, string> RepeatLabels = new( StringComparer.Ordinal );

	static string RepeatLabel( DeadlockHeroData.Slot skill, string context )
	{
		var key = $"{skill.Key}|{context}";
		if ( RepeatLabels.TryGetValue( key, out var known ) ) return known;

		string label = "";
		foreach ( var hint in Children( Child( skill.Data, "m_HUDPanel" ), "m_vecButtonHints" ) )
			if ( string.Equals( hint.GetStringProperty( "m_strContext" ), context, StringComparison.Ordinal ) )
				label = DeadlockLocalization.Line( hint.GetStringProperty( "m_strLocToken" ) ) ?? "";
		RepeatLabels[key] = label = label.ToUpperInvariant();
		return label;
	}

	/// <summary>
	/// The jar's pool, drawn as hud_ability_resource draws an ability resource: the .resource_container bar over
	/// the ability row, the game's own label for the pool across it and the parts over the cap at its right edge.
	/// </summary>
	void DrawPool( HudPainter hud, DeadlockHero hero, Vector2 viewport, float scale, DeadlockHeroData.Slot slot )
	{
		var bar = DeadlockHudLayout.PoolBar( viewport, scale );
		float row = DeadlockHudLayout.PlateScale( scale );
		var pool = DeadlockSkullParts.Of( hero );
		float cap = pool is { Cap: > 0f } ? pool.Cap : DeadlockHeroData.AbilityProperty( slot.Data, "ResourceCost", 0f );
		float parts = pool is null ? 0f : pool.Parts;
		float share = cap > 0f ? Math.Clamp( parts / cap, 0f, 1f ) : 0f;

		float radius = bar.Height * .5f;
		float border = DeadlockHudStyle.PoolBorderWidth * row;
		const float opacity = DeadlockHudStyle.PoolOpacity;
		hud.DrawRect( bar.Grow( border ), DeadlockHudStyle.PoolBorder.WithAlpha( DeadlockHudStyle.PoolBorder.a * opacity ),
			new Vector4( radius + border ) );
		hud.DrawRect( bar, DeadlockHudStyle.PoolBacker.WithAlpha( opacity ), new Vector4( radius ) );
		if ( share > 0f )
			hud.DrawRect( new Rect( bar.Left, bar.Top, bar.Width * share, bar.Height ),
				DeadlockHudStyle.PoolFill.WithAlpha( opacity ), new Vector4( radius ) );

		if ( PoolLabel.Length > 0 )
			Outlined( hud, PoolLabel, DeadlockHudStyle.PoolLabelFont * row,
				DeadlockHudStyle.OffWhite.WithAlpha( DeadlockHudStyle.PoolLabelOpacity * opacity ), DeadlockHudStyle.OffBlack,
				DeadlockHudStyle.PoolLabelShadow * row, bar, 600 );

		// The parts read as the game's ability_resource_int / ability_resource_max, at #resource_available_visible's
		// right edge where a pool's count is drawn.
		string text = $"{(int)parts} / {(int)cap}";
		float size = DeadlockHudStyle.PoolCountFont * row;
		var count = new TextRendering.Scope( text, DeadlockHudStyle.PoolCount.WithAlpha( opacity ), size, "Inter", 600 );
		var edge = new TextRendering.Scope( text, DeadlockHudStyle.OffBlack.WithAlpha( .565f * opacity ), size, "Inter", 600 );
		float width = count.Measure().x;
		var label = new Rect( bar.Right - DeadlockHudStyle.PoolCountInset * row - width, bar.Top, width, bar.Height );
		for ( var i = 0; i < Spread4.Length; i++ )
			hud.DrawText( edge, label.Center + Spread4[i] * DeadlockHudStyle.PoolLabelShadow * row, TextFlag.Center );
		hud.DrawText( count, label, TextFlag.Center );
	}

	/// <summary>A label with the css text-shadow spread the stylesheet gives it, drawn as four offsets.</summary>
	static void Outlined( HudPainter hud, string text, float size, Color color, Color edge, float spread,
		Rect rect, int weight )
	{
		var outline = new TextRendering.Scope( text, edge, size, "Inter", weight );
		// Indexed: a Select over the spread builds an iterator on every cooldown a slot draws.
		for ( var i = 0; i < Spread4.Length; i++ )
			hud.DrawText( outline, rect.Center + Spread4[i] * spread, TextFlag.Center );
		hud.DrawText( new TextRendering.Scope( text, color, size, "Inter", weight ), rect, TextFlag.Center );
	}

	// The ability tooltip: citadel_tooltip_ability_details.vxml holds an AbilityDetailsPanel and a
	// CitadelAbilityUpgradeList, and its stylesheet reveals both under .wants_scoreboard - the scoreboard hold is
	// what frees the cursor in the game, so that is when a plate can be hovered. The panel draws the token the
	// slot's own m_AbilityTooltipDetails names (#citadel_ability_hook_desc), the properties each of its blocks
	// names, and the upgrade tiers' own <ability>_t<N>_desc lines; the game's key hint closes it. The HUD layer
	// calls this after the scoreboard, which is what the game's tooltip sits over.
	internal void DrawTooltip( HudPainter hud, DeadlockHero hero, Vector2 viewport, float scale )
	{
		if ( !Input.Keyboard.Down( "Tab" ) )
			return;

		var pointer = Mouse.Position;
		int slot = -1;
		for ( var i = 0; i < 4; i++ )
			if ( DeadlockHudLayout.Plate( viewport, scale, i ).IsInside( pointer ) )
			{
				slot = i;
				break;
			}

		if ( slot < 0 || BuildTip( hero, slot ) is not { } tip )
			return;

		float width = DeadlockHudStyle.TooltipWidth * scale;
		float inset = DeadlockHudStyle.TooltipPadding * scale;
		float inner = width - inset * 2;
		var lines = new List<Line>();

		void Add( string text, float size, int weight, Color color, float gap, float indent = 0 )
		{
			foreach ( var wrapped in Wrap( text, inner - indent, size * scale, weight ) )
				lines.Add( new Line( wrapped, size * scale, weight, color, gap, indent ) );
		}

		Add( tip.Name, DeadlockHudStyle.TooltipNameFont, 700, DeadlockHudStyle.OffWhite, DeadlockHudStyle.TooltipNameGap );
		Add( tip.RankLabel, DeadlockHudStyle.TooltipLevelFont, 700, DeadlockHudStyle.TooltipLevel, DeadlockHudStyle.TooltipNameGap );
		// #BasicPropertiesContainer's right-wrap flow: the header attributes side by side, as many to a row as fit.
		if ( tip.Numbers.Count > 0 )
			Add( string.Join( "     ", tip.Numbers.Select( number => $"{number.Value}  {number.Label}" ) ),
				DeadlockHudStyle.TooltipPropertyNameFont, 600, DeadlockHudStyle.TooltipSilver, DeadlockHudStyle.TooltipBlockGap );
		foreach ( var (title, text) in tip.Sections )
		{
			if ( !string.IsNullOrEmpty( title ) )
				Add( title, DeadlockHudStyle.TooltipBodyFont, 600, DeadlockHudStyle.TooltipSilver, DeadlockHudStyle.TooltipBlockGap );
			Add( text, DeadlockHudStyle.TooltipBodyFont, 500, DeadlockHudStyle.TooltipSilver, DeadlockHudStyle.TooltipBlockGap );
		}

		if ( tip.Tiers.Count > 0 )
			foreach ( var (text, points, owned) in tip.Tiers )
				Add( owned ? $"\u2713 {text}" : $"{points}  {text}", DeadlockHudStyle.TooltipTierFont, 600,
					owned ? DeadlockHudStyle.AbilityTrainable : DeadlockHudStyle.OffWhite.WithAlpha( .6f ), 3 );

		if ( !string.IsNullOrEmpty( tip.Hint ) )
			Add( tip.Hint, DeadlockHudStyle.TooltipHintFont, 600, DeadlockHudStyle.OffWhite.WithAlpha( .8f ), DeadlockHudStyle.TooltipHintPadY );

		float height = inset * 2;
		for ( var i = 0; i < lines.Count; i++ )
			height += lines[i].Size * DeadlockHudStyle.TooltipBodyLine + (i == 0 ? 0 : lines[i].Gap * scale);

		var plate = DeadlockHudLayout.Plate( viewport, scale, slot );
		var anchor = plate.Center.x - width * .5f;
		float left = Math.Clamp( anchor, 8 * scale, Math.Max( 8 * scale, viewport.x - width - 8 * scale ) );
		float top = Math.Max( 8 * scale, plate.Top - 12 * scale - height );
		var panel = new Rect( left, top, width, height );
		hud.DrawRect( panel, DeadlockHudStyle.OffBlack.WithAlpha( .94f ), new Vector4( 4 * scale ) );

		float y = top + inset;
		for ( var i = 0; i < lines.Count; i++ )
		{
			var line = lines[i];
			if ( i > 0 )
				y += line.Gap * scale;
			hud.DrawText( new TextRendering.Scope( line.Text, line.Color, line.Size, "Inter", line.Weight ),
				new Rect( left + inset + line.Indent, y, inner - line.Indent, line.Size * DeadlockHudStyle.TooltipBodyLine ), TextFlag.LeftTop );
			y += line.Size * DeadlockHudStyle.TooltipBodyLine;
		}
	}

	readonly record struct Line( string Text, float Size, int Weight, Color Color, float Gap, float Indent );

	// Greedy wrap by measured width, the way the game's text-overflow/line-height lays a block out.
	static List<string> Wrap( string text, float width, float size, int weight )
	{
		var wrapped = new List<string>();
		if ( string.IsNullOrEmpty( text ) || size <= 0 )
			return wrapped;

		foreach ( var paragraph in text.Split( '\n' ) )
		{
			var words = paragraph.Split( ' ', StringSplitOptions.RemoveEmptyEntries );
			var line = "";
			foreach ( var word in words )
			{
				var candidate = line.Length == 0 ? word : line + " " + word;
				if ( line.Length > 0 && Measure( candidate, size, weight ) > width )
				{
					wrapped.Add( line );
					line = word;
					continue;
				}

				line = candidate;
			}

			if ( line.Length > 0 )
				wrapped.Add( line );
		}

		return wrapped;
	}

	static float Measure( string text, float size, int weight ) =>
		new TextRendering.Scope( text, Color.White, size, "Inter", weight ).Measure().x;

	// ---------------------------------------------------------------- the tooltip's content

	// The game's words for a slot at the rank the hero has it: the name the hero file gives the ability, the
	// description and property blocks its m_AbilityTooltipDetails names, and one line per upgrade tier.
	sealed class Tip
	{
		public string Name;
		public string RankLabel;
		public readonly List<(string Value, string Label)> Numbers = [];
		public readonly List<(string Title, string Text)> Sections = [];
		public readonly List<(string Text, int Points, bool Owned)> Tiers = [];
		public string Hint;
	}

	static readonly Dictionary<string, Tip> Tips = new( StringComparer.Ordinal );

	static Tip BuildTip( DeadlockHero hero, int slot )
	{
		var signatures = hero.Data?.Signatures;
		if ( signatures is not { Count: 4 } || signatures[slot] is not { } skill )
			return null;

		int level = hero.SignatureLevel( slot );
		int max = Math.Max( 1, hero.SignatureMaxLevel( slot ) );
		bool spendable = hero.CanTrainSignature( slot ) || hero.CanUpgradeSignature( slot );
		var key = $"{hero.Data.Name}|{skill.Key}|{level}|{max}|{(spendable ? 1 : 0)}";
		if ( Tips.TryGetValue( key, out var built ) )
			return built;

		var data = skill.Data;
		var properties = Child( data, "m_mapAbilityProperties" );
		var tip = new Tip
		{
			Name = DeadlockLocalization.Say( skill.Key ) ?? skill.Key,
			RankLabel = level > 0 ? $"{level} / {max}" : $"0 / {max}",
		};

		// #BasicPropertiesContainer: the block's own header attributes, which every ability tooltip carries.
		foreach ( var name in CommonAttributes )
			if ( Authored( properties, name ) is { } value )
				tip.Numbers.Add( (value, DeadlockLocalization.AttributeLabel( Child( properties, name )?.GetStringProperty( "m_strLocTokenOverride" ) ?? name )) );

		// AbilityDescription: the token the ability's tooltip section names, then that section's property blocks.
		foreach ( var section in Children( Child( data, "m_AbilityTooltipDetails" ), "m_vecAbilityInfoSections" ) )
		{
			if ( DeadlockLocalization.Line( section.GetStringProperty( "m_strLocString" ), name => Authored( properties, name ) ) is { Length: > 0 } text )
				tip.Sections.Add( ("", text) );

			foreach ( var block in Children( section, "m_vecAbilityPropertiesBlock" ) )
			{
				var rows = new List<string>();
				foreach ( var property in Children( block, "m_vecAbilityProperties" ) )
				{
					var name = property.GetStringProperty( "m_strImportantProperty" );
					if ( Authored( properties, name ) is not { } value ) continue;
					var source = Child( properties, name )?.GetStringProperty( "m_strLocTokenOverride" ) ?? name;
					rows.Add( $"{value}   {DeadlockLocalization.AttributeLabel( source )}" );
				}

				if ( rows.Count == 0 ) continue;
				var title = DeadlockLocalization.Line( block.GetStringProperty( "m_strPropertiesTitleLocString" ) );
				tip.Sections.Add( (title ?? "", string.Join( "\n", rows )) );
			}
		}

		// CitadelAbilityUpgradeList: each tier's own <ability>_t<N>_desc, else the properties the tier's
		// m_vecPropertyUpgrades changes, named by their citadel_attributes labels.
		var tiers = Children( data, "m_vecAbilityUpgrades" );
		for ( var tier = 0; tier < Math.Min( tiers.Count, skill.Upgrades.Count ); tier++ )
		{
			var text = DeadlockLocalization.OptionalLine( $"{skill.Key}_t{tier + 1}_desc", name => Authored( properties, name ) )
				?? Composed( tiers[tier], properties );
			if ( string.IsNullOrEmpty( text ) )
				continue;

			tip.Tiers.Add( (text, DeadlockHeroData.Slot.RankCost( tier + 2 ), level >= tier + 2) );
		}

		// The game's own key line for the panel: its hold-to-upgrade prompt while the hero has a point to spend,
		// and otherwise the hint the keybind screen gives the scoreboard hold that reveals this tooltip.
		tip.Hint = hero.SignatureUnavailable( slot )
			? "Unavailable: the mount has no cast for this ability, so it takes no points."
			: hero.CanTrainSignature( slot ) || hero.CanUpgradeSignature( slot )
				? DeadlockLocalization.Line( "Citadel_HUD_AbilityUpgradeAvailable" )
				: DeadlockLocalization.Hint( "scoreboard" );

		Tips[key] = tip;
		return tip;
	}

	// The header attributes #BasicPropertiesContainer holds, in the order the panel lists them.
	static readonly string[] CommonAttributes =
	[
		"AbilityChannelTime", "AbilityCastRange", "Radius", "AbilityDuration", "AbilityCooldown", "AbilityCharges"
	];

	// A property's authored value, e.g. "30m" or "23", or null where the ability carries none or states the
	// value that switches it off.
	static string Authored( KVObject properties, string name )
	{
		var property = Child( properties, name );
		var value = property?.GetStringProperty( "m_strValue" );
		if ( string.IsNullOrWhiteSpace( value ) || value == property.GetStringProperty( "m_strDisableValue" ) || value == "0" )
			return null;
		return value;
	}

	// A tier whose file carries no description token: the properties it changes, with the attribute labels and
	// units the game prints beside them ("30m Cast Range", "-11.5s Cooldown").
	static string Composed( KVObject tier, KVObject properties )
	{
		var rows = new List<string>();
		foreach ( var property in Children( tier, "m_vecPropertyUpgrades" ) )
		{
			var name = property.GetStringProperty( "m_strPropertyName" );
			var bonus = property.GetStringProperty( "m_strBonus" );
			if ( string.IsNullOrWhiteSpace( name ) || string.IsNullOrWhiteSpace( bonus ) )
				continue;

			var source = Child( properties, name )?.GetStringProperty( "m_strLocTokenOverride" ) ?? name;
			if ( DeadlockLocalization.AttributePostfix( source ) is { Length: > 0 } postfix && !bonus.EndsWith( postfix, StringComparison.Ordinal ) )
				bonus += postfix;

			rows.Add( $"{bonus} {DeadlockLocalization.AttributeLabel( source )}" );
		}

		return rows.Count > 0 ? string.Join( ", ", rows ) : null;
	}

	static KVObject Child( KVObject parent, string name )
		=> parent is not null && parent.TryGetValue( name, out var child ) ? child : null;

	static IReadOnlyList<KVObject> Children( KVObject parent, string name )
		=> Child( parent, name ) is { IsArray: true } array ? [.. array.Values] : [];

	static readonly Vector2[] Spread4 =
	[
		new( 1, 0 ), new( -1, 0 ), new( 0, 1 ), new( 0, -1 ),
		new( .7f, .7f ), new( -.7f, .7f ), new( .7f, -.7f ), new( -.7f, -.7f )
	];
}
