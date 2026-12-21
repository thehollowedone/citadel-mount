using System;
using System.Collections.Generic;
using Sandbox.Rendering;

namespace Deadlock;

/// <summary>
/// The buff and debuff strip, from hud_modifiers_icon.vcss: one 38x38 .modifier plate per live status, 5px
/// side margins, radius 3, its 32x32 icon inside a 3px white border, the plate's whole face carrying the
/// remaining share of the status in #modifier_progress' colours — buff #05A674ee, debuff #FF410D80,
/// MODIFIER_STATE_SILENCED #bc1dcaec, MODIFIER_STATE_STUNNED #ff0000ff. #DebuffModifiers rides 7 above
/// #BuffModifiers, and .hud_modifiers draws at 80%.
///
/// Every status this mount can apply gets an entry, including the silenced and disarmed ones: they were the
/// two the old text pills had no label for, and their plates are the game's own purple and red. Each plate's
/// mark is the art its sheet names — the modifier icons are vsvg the mount rasterizes — and a state the sheets
/// give no icon keeps the drawn mark the strip used before, said once when it falls back.
/// </summary>
internal sealed class DeadlockStatusStrip
{
	enum Kind { Stunned, Rooted, Silenced, Disarmed, Feared, Slowed, Burning, Healing, Vulnerable, Resist, Barrier, Empowered, Invisible }

	readonly List<(Kind Kind, float Share)> entries = [];

	public void Draw( HudPainter hud, DeadlockHero hero, Vector2 viewport, float scale )
	{
		entries.Clear();
		if ( hero.GameObject.GetComponentInParent<DeadlockStatusHost>() is { IsValid: true } host )
			foreach ( var (spec, timeLeft) in host.Snapshot() )
				entries.Add( (Read( spec ), spec.Duration > 0f ? Math.Clamp( timeLeft / spec.Duration, 0f, 1f ) : 0f ) );

		// The smoke bomb's invisibility is a state of the hero, not a status on it, and it names no window
		// length, so its plate carries no share.
		if ( hero.Stealthed ) entries.Add( (Kind.Invisible, 0f) );
		if ( entries.Count == 0 ) return;

		float row = scale * DeadlockHudStyle.ModifierStripScale;
		float plate = DeadlockHudStyle.ModifierPlate * row;
		float gap = DeadlockHudStyle.ModifierMargin * row;

		// The strip stands on the ability row's own clause: its right edge is the row's, and it grows
		// leftwards out of plate zero's slot.
		var first = DeadlockHudLayout.Plate( viewport, scale, 0 );
		float right = first.Left + DeadlockHudLayout.PlatePitch( scale ) * 4;
		float bottom = first.Top - 10 * scale;
		float buffRight = right;
		float debuffRight = right;

		foreach ( var (kind, share) in entries )
		{
			bool buff = kind is Kind.Healing or Kind.Resist or Kind.Barrier or Kind.Empowered or Kind.Invisible;
			var tint = kind switch
			{
				Kind.Silenced => DeadlockHudStyle.ModifierSilenced,
				// The modifier sheet puts the feared plate on the stunned class, and its icon with it.
				Kind.Stunned or Kind.Feared => DeadlockHudStyle.ModifierStunned,
				_ => buff ? DeadlockHudStyle.ModifierBuff : DeadlockHudStyle.ModifierDebuff
			};

			float x = buff ? buffRight : debuffRight;
			float y = buff ? bottom - plate : bottom - plate * 2 - DeadlockHudStyle.ModifierDebuffGap * row;
			var box = new Rect( x - plate, y, plate, plate );

			hud.DrawRect( box, DeadlockHudStyle.ModifierBacker, new Vector4( DeadlockHudStyle.ModifierRadius * row ) );
			if ( share > 0f )
				hud.DrawRect( new Rect( box.Left, box.Bottom - plate * share, plate, plate * share ), tint,
					new Vector4( DeadlockHudStyle.ModifierRadius * row ) );

			// .modifier_icon_clipped: the 32x32 icon on a 3px white frame.
			float border = DeadlockHudStyle.ModifierBorder * row;
			var icon = new Rect( box.Center - new Vector2( DeadlockHudStyle.ModifierIcon * row ) * .5f,
				new Vector2( DeadlockHudStyle.ModifierIcon * row ) );
			Frame( hud, icon, border, Color.White );
			Mark( hud, kind, icon.Center, icon.Width * .5f, DeadlockHudStyle.OffWhite );

			if ( buff ) buffRight -= plate + gap;
			else debuffRight -= plate + gap;
		}
	}

	// The effect a spec carries, in the order the game's states outrank each other: a stun holds
	// everything, then the two denial states the strip had no entry for before, then movement, damage,
	// the damage-taken pair and what the status gives rather than takes.
	static Kind Read( DeadlockStatusSpec spec )
	{
		if ( spec.Stunned ) return Kind.Stunned;
		if ( spec.Silenced ) return Kind.Silenced;
		if ( spec.Disarmed ) return Kind.Disarmed;
		if ( spec.Root ) return Kind.Rooted;
		// A fear outranks a slow: it takes the whole body's travel, not a share of its speed.
		if ( spec.Flee ) return Kind.Feared;
		if ( spec.SlowPercent > 0f ) return Kind.Slowed;
		if ( spec.DamagePerSecond > 0f ) return Kind.Burning;
		if ( spec.DamageTakenPercent > 0f ) return Kind.Vulnerable;
		if ( spec.HealPerSecond > 0f ) return Kind.Healing;
		if ( spec.Barrier > 0f ) return Kind.Barrier;
		if ( spec.DamageTakenPercent < 0f ) return Kind.Resist;
		return Kind.Empowered;
	}

	static void Frame( HudPainter hud, Rect rect, float width, Color color )
	{
		hud.DrawRect( new Rect( rect.Left, rect.Top, rect.Width, width ), color );
		hud.DrawRect( new Rect( rect.Left, rect.Bottom - width, rect.Width, width ), color );
		hud.DrawRect( new Rect( rect.Left, rect.Top, width, rect.Height ), color );
		hud.DrawRect( new Rect( rect.Right - width, rect.Top, width, rect.Height ), color );
	}

	// The marks: the sheet's own art where it ships one, and the drawn mark where it does not. hud_modifiers_icon
	// .vcss binds .slowed to icon_slow.vsvg, .immobilized to icon_immobilized.vsvg, .silence_proc and
	// .silence_buildup to icon_emp.vsvg, .afterburn_dot and .flame_dash_burn to icon_burn.vsvg,
	// .bullet_armor_reduction to icon_bullet_armor_down.vsvg, .disarm and .disarm_proc to the tech tree's
	// disarm plate, and element_gun.vcss gives the stun icon_stun.vsvg; icon_invisible.vsvg is the sheet's own
	// invisibility mark. A buff carries the art of the ability that granted it and has no plate of its own here,
	// so those keep the drawn mark and say so once.
	static string IconPath( Kind kind ) => kind switch
	{
		Kind.Stunned => "panorama/images/hud/modifiers/icon_stun.vsvg",
		Kind.Feared => "panorama/images/hud/modifiers/icon_stun.vsvg",
		Kind.Rooted => "panorama/images/hud/modifiers/icon_immobilized.vsvg",
		Kind.Silenced => "panorama/images/hud/modifiers/icon_emp.vsvg",
		Kind.Disarmed => "panorama/images/upgrades/mods_tech/disarm_psd.vtex",
		Kind.Slowed => "panorama/images/hud/modifiers/icon_slow.vsvg",
		Kind.Burning => "panorama/images/hud/modifiers/icon_burn.vsvg",
		Kind.Vulnerable => "panorama/images/hud/modifiers/icon_bullet_armor_down.vsvg",
		Kind.Invisible => "panorama/images/hud/modifiers/icon_invisible.vsvg",
		_ => null
	};

	static readonly Dictionary<Kind, Texture> Art = [];
	static readonly HashSet<Kind> NoArt = [];

	/// <summary>The mark the sheets name for a state, loaded once; null when they name none or it is not installed.</summary>
	static Texture MarkArt( Kind kind )
	{
		if ( Art.TryGetValue( kind, out var cached ) ) return cached;
		if ( NoArt.Contains( kind ) ) return null;

		var path = IconPath( kind );
		if ( path is null )
			Log.Warning( $"Status strip: the modifier sheets name no icon for the {kind} state, so its plate keeps the drawn mark." );
		else if ( Texture.Load( DeadlockMounts.Path( path ), false ) is { IsValid: true, IsError: false } texture )
			return Art[kind] = texture;
		else
			Log.Warning( $"Status strip: the install has no {path}, so the {kind} plate keeps the drawn mark." );

		NoArt.Add( kind );
		return null;
	}

	static void Mark( HudPainter hud, Kind kind, Vector2 centre, float radius, Color color )
	{
		if ( MarkArt( kind ) is { } art )
		{
			// .modifier_icon draws its art at background-size 32px 32px, stretched over the plate's face.
			hud.DrawTexture( art, new Rect( centre - new Vector2( radius ), new Vector2( radius * 2 ) ), color );
			return;
		}

		var caps = new Vector4( 1, 1, 1, 1 );
		float r = radius * .62f;
		switch ( kind )
		{
			case Kind.Stunned:
				// A bolt down the middle, the shape a stun reads as.
				hud.DrawLine( centre + new Vector2( r * .35f, -r ), centre + new Vector2( -r * .25f, 0 ), radius * .22f, color, caps );
				hud.DrawLine( centre + new Vector2( -r * .25f, 0 ), centre + new Vector2( r * .2f, r * .1f ), radius * .22f, color, caps );
				hud.DrawLine( centre + new Vector2( r * .2f, r * .1f ), centre + new Vector2( -r * .35f, r ), radius * .22f, color, caps );
				break;
			case Kind.Silenced:
				// A speech mark struck through: what a silence says.
				hud.DrawLine( centre + new Vector2( -r * .7f, -r * .5f ), centre + new Vector2( -r * .7f, r * .6f ), radius * .16f, color, caps );
				hud.DrawLine( centre + new Vector2( -r * .7f, -r * .5f ), centre + new Vector2( r * .6f, -r * .5f ), radius * .16f, color, caps );
				hud.DrawLine( centre + new Vector2( -r, r * .55f ), centre + new Vector2( r, -r * .75f ), radius * .16f, color, caps );
				break;
			case Kind.Disarmed:
				// The crossed weapon: two strokes over a hilt.
				hud.DrawLine( centre + new Vector2( -r, -r * .7f ), centre + new Vector2( r, r * .7f ), radius * .2f, color, caps );
				hud.DrawLine( centre + new Vector2( r, -r * .7f ), centre + new Vector2( -r, r * .7f ), radius * .2f, color, caps );
				break;
			case Kind.Rooted:
				// A pin: the post and the ground it holds.
				hud.DrawLine( centre + new Vector2( 0, -r ), centre + new Vector2( 0, r * .55f ), radius * .18f, color, caps );
				hud.DrawRect( new Rect( centre + new Vector2( -r * .8f, r * .55f ), new Vector2( r * 1.6f, radius * .16f ) ), color );
				break;
			case Kind.Slowed:
				// Two wave strokes, the sheet's icon_slow.
				for ( int i = -1; i <= 1; i += 2 )
					hud.DrawLine( centre + new Vector2( -r, r * .35f * i ), centre + new Vector2( r, r * .35f * i ), radius * .16f, color, caps );
				break;
			case Kind.Burning:
				// The burn's flame: a widening pair of strokes off a base.
				hud.DrawLine( centre + new Vector2( 0, -r ), centre + new Vector2( -r * .5f, r * .6f ), radius * .2f, color, caps );
				hud.DrawLine( centre + new Vector2( 0, -r ), centre + new Vector2( r * .5f, r * .6f ), radius * .2f, color, caps );
				hud.DrawLine( centre + new Vector2( -r * .5f, r * .6f ), centre + new Vector2( r * .5f, r * .6f ), radius * .2f, color, caps );
				break;
			case Kind.Healing:
				hud.DrawRect( new Rect( centre + new Vector2( -radius * .12f, -r ), new Vector2( radius * .24f, r * 2 ) ), color );
				hud.DrawRect( new Rect( centre + new Vector2( -r, -radius * .12f ), new Vector2( r * 2, radius * .24f ) ), color );
				break;
			case Kind.Vulnerable:
				hud.DrawLine( centre + new Vector2( -r * .6f, -r * .6f ), centre + new Vector2( 0, 0 ), radius * .18f, color, caps );
				hud.DrawLine( centre + new Vector2( r * .6f, -r * .6f ), centre + new Vector2( 0, 0 ), radius * .18f, color, caps );
				hud.DrawRect( new Rect( centre + new Vector2( -radius * .14f, 0 ), new Vector2( radius * .28f, r ) ), color );
				break;
			case Kind.Resist:
			case Kind.Barrier:
				// The shield: a plate with its point at the bottom.
				hud.DrawRect( new Rect( centre + new Vector2( -r * .8f, -r * .8f ), new Vector2( r * 1.6f, r * 1.1f ) ), color );
				hud.DrawLine( centre + new Vector2( -r * .8f, r * .3f ), centre + new Vector2( 0, r ), radius * .18f, color, caps );
				hud.DrawLine( centre + new Vector2( r * .8f, r * .3f ), centre + new Vector2( 0, r ), radius * .18f, color, caps );
				break;
			case Kind.Invisible:
				// The sheet's icon_invisible: a body fading into the dark under a slash.
				for ( int i = 0; i < 3; i++ )
					hud.DrawRect( new Rect( centre + new Vector2( -r * (1f - i * .2f), -r * .55f + i * r * .5f ),
						new Vector2( r * 2 * (1f - i * .2f), radius * .13f ) ), color.WithAlpha( color.a * (1f - i * .28f) ) );
				hud.DrawLine( centre + new Vector2( -r, r * .8f ), centre + new Vector2( r, -r * .8f ), radius * .16f, color, caps );
				break;
			default:
				// An arrow up: what a buff reads as.
				hud.DrawLine( centre + new Vector2( 0, r ), centre + new Vector2( 0, -r * .7f ), radius * .2f, color, caps );
				hud.DrawLine( centre + new Vector2( -r * .6f, -r * .1f ), centre + new Vector2( 0, -r * .8f ), radius * .2f, color, caps );
				hud.DrawLine( centre + new Vector2( r * .6f, -r * .1f ), centre + new Vector2( 0, -r * .8f ), radius * .2f, color, caps );
				break;
		}
	}
}
