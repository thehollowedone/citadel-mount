using System;
using Sandbox.Rendering;

namespace Deadlock;

/// <summary>
/// The reticle cluster the game draws at the centre of the screen, from element_gun.vcss (the crosshair
/// element), element_charges.vcss (the stamina charges that ring it) and hud.vcss' #damage_indicator_radar,
/// with the sizes and timings the client's <c>citadel_crosshair_*</c> convars default to. The hit marker and
/// damage bearing come from <see cref="DeadlockCrosshairWatch"/>, the scene's published damage events.
/// Nothing here allocates while it draws: no lists, no scope objects, and every colour comes from the
/// stylesheet constants.
/// </summary>
internal sealed class DeadlockCrosshairHud
{
	// Arc resolution: a polyline of 24 segments reads as a circle at the arc's own thickness.
	const int ArcSegments = 24;

	// The dash serial and the stamina/health the feedback cues were built from.
	int dashes = -1;
	float lastNow, staminaBefore = -1, drainAt = -99f, drainFrom, chargeAt = -99f;
	float healthBefore = -1, damageAt = -99f, damageBearing;
	bool damageKnown, hitCrit;
	float hitAt = -99f;
	readonly DeadlockCrosshairWatch watch;

	public DeadlockCrosshairHud( Scene scene ) => watch = scene.GetSystem<DeadlockCrosshairWatch>();

	public void Draw( HudPainter hud, DeadlockHero hero, Vector2 viewport, float now )
	{
		if ( hero.Data is null || viewport.x <= 0 || viewport.y <= 0 ) return;
		lastNow = now;

		var primary = hero.Primary;
		TrackStamina( hero, now );
		TrackFeedback( hero, now );
		// A knocked-out hero draws no reticle, the way .dead collapses the HUD's alive chrome.
		if ( hero.KnockedOut ) return;

		float scale = DeadlockHudStyle.RootScale( viewport );
		var centre = new Vector2( MathF.Floor( viewport.x * .5f ) + .5f, MathF.Floor( viewport.y * .5f ) + .5f );
		DrawStaminaArc( hud, hero, centre, scale, now );
		DrawDamageBearing( hud, hero, centre, scale, now );
		DrawHitMarker( hud, centre, scale, now );
		DrawCrosshair( hud, hero, centre, scale, now, primary );
	}

	// The cone the mount fires into: the weapon's own base spread plus the bloom it has earned, which
	// already carries the decay delay and a zoomed shot's different penalty.
	float Cone( DeadlockHero hero, DeadlockHeroData.PrimaryAction primary ) => (primary?.Spread ?? 0f) + hero.Bloom;

	void TrackStamina( DeadlockHero hero, float now )
	{
		if ( hero.DashSerial != dashes )
		{
			// A dash or dash jump spent points: the arc takes the game's .draining colour and its
			// .charge_drained ring flares out from the points it took.
			if ( dashes >= 0 && staminaBefore >= 0 )
			{
				drainFrom = staminaBefore;
				drainAt = now;
			}
			dashes = hero.DashSerial;
		}
		if ( staminaBefore >= 0 && hero.Stamina < staminaBefore - .0001f ) drainAt = now;
		// Regen putting a point back is the sheet's .charging state, the one colour the ring turns on its own.
		if ( staminaBefore >= 0 && hero.Stamina > staminaBefore + .0001f ) chargeAt = now;
		staminaBefore = hero.Stamina;
	}

	void TrackFeedback( DeadlockHero hero, float now )
	{
		if ( watch is not null && watch.HitAt > hitAt && watch.HitAttacker == hero.GameObject )
		{
			hitAt = watch.HitAt;
			hitCrit = watch.HitCrit;
		}

		bool fresh = watch is not null && watch.DamageVictim == hero.GameObject && now - watch.DamageAt <= .15f;
		if ( healthBefore >= 0 && hero.Health < healthBefore - .01f )
		{
			damageAt = now;
			var source = fresh ? watch.DamageSource : RecentStatusSource( hero );
			damageKnown = source.IsValid() && source != hero.GameObject;
			if ( damageKnown ) damageBearing = Bearing( hero, source.WorldPosition );
		}
		healthBefore = hero.Health;
	}

	// The closest honest direction on a hit the scene does not publish: the source of a status applied in
	// the last two seconds (a stun, a slow, a burn all name their attacker).
	static GameObject RecentStatusSource( DeadlockHero hero )
	{
		var host = hero.GameObject.GetComponentInParent<DeadlockStatusHost>();
		if ( !host.IsValid() ) return null;
		foreach ( var (spec, timeLeft) in host.Snapshot() )
		{
			var source = spec.Attacker;
			if ( !source.IsValid() || source == hero.GameObject ) continue;
			if ( spec.Duration - timeLeft > 2f ) continue;
			if ( spec.DamagePerSecond <= 0 && spec.DamageTakenPercent == 0 && spec.SlowPercent <= 0 && !spec.Stunned && !spec.Root ) continue;
			return source;
		}
		return null;
	}

	// Screen bearing of a world point from the hero's eyes: 0 straight ahead, positive to the right.
	static float Bearing( DeadlockHero hero, Vector3 at )
	{
		var look = hero.EyeAngles.ToRotation();
		var to = at - hero.WorldPosition;
		return MathF.Atan2( Vector3.Dot( to, look.Right ), Vector3.Dot( to, look.Forward ) );
	}

	/// <summary>
	/// element_charges.vcss: .charge_fg's 125px circle at elementBGColor behind .charge_bg's 123px 4px
	/// black, the sheet's 0.5 opacity inside #charges_container's 0.8. The ring is drawn as the half under
	/// the reticle — from three o'clock to nine through six — and split into one slice per stamina point,
	/// because the game gives each point its own .charge: a slice holds the point's own share of stamina,
	/// so the ring drains a slice at a time as dashes spend points and refills them as regen ticks back. Its
	/// colour is the point's state — white at rest, .draining's rgb(235,89,44) while a point is going, and
	/// .charging's rgb(255,238,0) while one is coming back. It shows while a point is missing (the game's
	/// .active gate, which the C++ sets) plus the second the refill settles, and a point's loss flares the
	/// .charge_drained red ring like the 'stam_drained' keyframes.
	/// </summary>
	void DrawStaminaArc( HudPainter hud, DeadlockHero hero, Vector2 centre, float scale, float now )
	{
		float points = MathF.Max( 1f, hero.Data.Stamina + hero.GearStamina + hero.BridgeStat( "MODIFIER_VALUE_STAMINA" ) );
		float stamina = Math.Clamp( hero.Stamina, 0f, points );
		float share = stamina / points;
		float age = now - drainAt;
		float alpha = DeadlockHudStyle.StaminaArcOpacity * (share >= 1f ? Math.Clamp( 1f - (age - 1.2f) / .3f, 0f, 1f ) : 1f);
		if ( alpha <= 0 ) return;

		Arc( hud, centre, DeadlockHudStyle.StaminaBackerDiameter * .5f * scale,
			DeadlockHudStyle.StaminaBackerThickness * scale, Color.Black.WithAlpha( alpha ), 0f, MathF.PI );
		var colour = (age < .35f ? DeadlockHudStyle.StaminaDraining
			: now - chargeAt < .35f ? DeadlockHudStyle.StaminaCharging : DeadlockHudStyle.StaminaArc).WithAlpha( alpha );
		// A pool of a fractional point still has that point's slice to draw, so the slices are the
		// points rounded up and both the sweep and the start come from that count.
		int slices = Math.Max( 1, (int)MathF.Ceiling( points ) );
		float sweep = DeadlockHudStyle.StaminaSliceSweep( slices );
		for ( int i = 0; i < slices; i++ )
		{
			float filled = DeadlockHudStyle.StaminaFill( stamina, i );
			if ( filled <= 0 ) continue;
			float from = DeadlockHudStyle.StaminaSliceStart( points, i );
			Arc( hud, centre, DeadlockHudStyle.StaminaArcDiameter * .5f * scale,
				DeadlockHudStyle.StaminaArcThickness * scale, colour, from, from + sweep * filled );
		}

		float flare = age / 1f;
		if ( drainFrom > stamina && flare is >= 0 and < 1 )
		{
			// 'stam_drained': opacity 1 to 0 while the ring grows to 1.25 of its size.
			float grow = 1f + .25f * flare;
			Arc( hud, centre, DeadlockHudStyle.StaminaArcDiameter * .5f * scale * grow,
				DeadlockHudStyle.StaminaArcThickness * scale,
				DeadlockHudStyle.StaminaDrained.WithAlpha( 1f - flare ), 0f, MathF.PI );
		}
	}

	/// <summary>
	/// hud.vcss' #damage_indicator_radar — 800px at ui-scale 50%, so a 400px ring around the reticle — with
	/// the .damage_arrow_icon's colorEnemy wash and its 0.6s pulse. A known source draws a wedge at that
	/// radius on its bearing; a hit with no published source pulses the whole ring.
	/// </summary>
	void DrawDamageBearing( HudPainter hud, DeadlockHero hero, Vector2 centre, float scale, float now )
	{
		float age = now - damageAt;
		if ( age < 0 || age >= DeadlockHudStyle.DamageIndicatorTime ) return;
		float fade = 1f - age / DeadlockHudStyle.DamageIndicatorTime;
		float pulse = .5f + .5f * MathF.Cos( age / DeadlockHudStyle.DamageIndicatorPulse * MathF.PI * 2 );
		var color = DeadlockHudStyle.Enemy.WithAlpha( (.35f + .45f * pulse) * fade );
		float radius = DeadlockHudStyle.DamageRadarDiameter * .5f * scale;
		float half = DeadlockHudStyle.DamageIndicatorArc * MathF.PI;
		if ( damageKnown )
			// A bearing runs clockwise from straight ahead; straight ahead is a quarter turn up the ring.
			Arc( hud, centre, radius, DeadlockHudStyle.DamageIndicatorWidth * scale, color,
				damageBearing - half, damageBearing + half, -MathF.PI * .5f );
		else
			Arc( hud, centre, radius, DeadlockHudStyle.DamageIndicatorWidth * scale,
				color.WithAlpha( color.a * .5f ), 0f, MathF.PI * 2f );
	}

	/// <summary>
	/// #hit_markers: four 20x2 bars, each turned 45 degrees and set 40px out on both axes, which lands
	/// them at the top, right, bottom and left of a 200px box, 56.6px from the middle. hitMarkerColor
	/// white, or hitMarkerCritColor yellow over its 10px red shadow while another 0.1s of it is left.
	/// </summary>
	void DrawHitMarker( HudPainter hud, Vector2 centre, float scale, float now )
	{
		float age = now - hitAt;
		if ( age < 0 || age >= DeadlockHudStyle.HitMarkerTime ) return;
		float length = DeadlockHudStyle.HitMarkerLength * scale;
		float width = DeadlockHudStyle.HitMarkerThickness * scale;
		float reach = DeadlockHudStyle.HitMarkerReach * scale;
		var color = hitCrit ? DeadlockHudStyle.HitMarkerCrit : DeadlockHudStyle.HitMarker;
		for ( int i = 0; i < 4; i++ )
		{
			float quarter = i * MathF.PI * .5f;
			var at = centre + new Vector2( MathF.Cos( quarter ), MathF.Sin( quarter ) ) * reach;
			float tilt = quarter + MathF.PI * .25f;
			var along = new Vector2( MathF.Cos( tilt ), MathF.Sin( tilt ) ) * (length * .5f);
			if ( hitCrit )
				hud.DrawLine( at - along * 1.6f, at + along * 1.6f, DeadlockHudStyle.HitMarkerGlow * scale,
					DeadlockHudStyle.HitMarkerCritGlow.WithAlpha( .35f ), new Vector4( 1, 1, 1, 1 ) );
			hud.DrawLine( at - along, at + along, width, color, new Vector4( 1, 1, 1, 1 ) );
		}
	}

	/// <summary>
	/// The crosshair itself, at the element's 100% scale: .crosshair__blackcircle's 7px halo,
	/// .crosshair__dotborder's ring at <c>citadel_crosshair_dot_outline_opacity</c> and .crosshair__dot's
	/// <c>citadel_crosshair_dot_size</c> circle at <c>citadel_crosshair_dot_opacity</c>. The game has two
	/// states and the stylesheet hides each while the other draws: an unzoomed shot draws .crosshair__arc's
	/// four 15x4 bars behind a 1px border at <c>cppArcDefaultOffset</c> plus the cone in degrees times
	/// <c>crosshair_spread_scale</c>, their border red while a hit marker is up, the way
	/// <c>.show_hit_marker .crosshair__arc</c> recolours it; a zoomed shot draws .crosshair__pip's four
	/// squares at <c>cppPipDefaultOffset</c> instead.
	/// </summary>
	void DrawCrosshair( HudPainter hud, DeadlockHero hero, Vector2 centre, float scale, float now, DeadlockHeroData.PrimaryAction primary )
	{
		float gap = CrosshairArcGap( hero, primary );
		bool marking = now - hitAt >= 0 && now - hitAt < DeadlockHudStyle.HitMarkerTime;

		if ( hero.ZoomHeld )
		{
			DrawPips( hud, centre, gap, scale );
		}
		else
		{
			DrawArms( hud, centre, gap, scale, marking ? DeadlockHudStyle.Enemy : Color.Black );
		}

		hud.DrawCircle( centre, new Vector2( DeadlockHudStyle.CrosshairBlackCircle * scale ),
			DeadlockHudStyle.CrosshairBlackCircleColor );
		hud.DrawCircle( centre, new Vector2( DeadlockHudStyle.CrosshairDotOutline * scale ),
			Color.Black.WithAlpha( DeadlockHudStyle.CrosshairDotOutlineOpacity ) );
		hud.DrawCircle( centre, new Vector2( DeadlockHudStyle.CrosshairDotSize * scale ),
			Color.White.WithAlpha( DeadlockHudStyle.CrosshairDotOpacity ) );
	}

	/// <summary>The reticle's spread: <c>cppArcDefaultOffset</c> plus the cone the mount fires into.</summary>
	float CrosshairArcGap( DeadlockHero hero, DeadlockHeroData.PrimaryAction primary ) =>
		DeadlockHudStyle.CrosshairArcGap + Cone( hero, primary ) * DeadlockHudStyle.CrosshairSpreadScale;

	/// <summary>
	/// .crosshair__arc in the unzoomed state: four 15x4 bars. Each bar's inner edge is the gap from the middle
	/// and its length runs outward from there; the border is the same bar one pixel larger on every side,
	/// drawn underneath.
	/// </summary>
	static void DrawArms( HudPainter hud, Vector2 centre, float gap, float scale, Color border )
	{
		float length = DeadlockHudStyle.CrosshairArcLength;
		float thick = DeadlockHudStyle.CrosshairArcThickness;
		float edge = DeadlockHudStyle.CrosshairArcBorder;

		for ( int i = 0; i < 4; i++ )
		{
			bool horizontal = i is 0 or 2;
			bool negative = i is 0 or 3;
			var fill = horizontal ? new Vector2( length, thick ) * scale : new Vector2( thick, length ) * scale;
			var outer = fill + new Vector2( edge, edge ) * (2 * scale);
			float reach = gap * scale;
			var inner = horizontal
				? new Vector2( centre.x - outer.x * .5f, negative ? centre.y - reach - outer.y : centre.y + reach )
				: new Vector2( negative ? centre.x - reach - outer.x : centre.x + reach, centre.y - outer.y * .5f );
			hud.DrawRect( new Rect( inner, outer ), border );
			var body = horizontal
				? new Vector2( centre.x - fill.x * .5f, negative ? centre.y - reach - fill.y : centre.y + reach )
				: new Vector2( negative ? centre.x - reach - fill.x : centre.x + reach, centre.y - fill.y * .5f );
			hud.DrawRect( new Rect( body, fill ), DeadlockHudStyle.CrosshairArcColor );
		}
	}

	/// <summary>
	/// .crosshair__pip in the zoomed state: four 6x6 squares of white at their own 0.75, each inside its
	/// .crosshair__pipborder's 1px black edge at 0.85, the pip's inner edge at <c>cppPipDefaultOffset</c> plus
	/// the cone, on the same pitch the arms spread on.
	/// </summary>
	static void DrawPips( HudPainter hud, Vector2 centre, float gap, float scale )
	{
		float pip = DeadlockHudStyle.CrosshairPip * scale;
		float edge = DeadlockHudStyle.CrosshairPipBorder * scale;
		float reach = gap * scale;
		var body = DeadlockHudStyle.CrosshairArcColor.WithAlpha( DeadlockHudStyle.CrosshairPipOpacity );
		var outline = Color.Black.WithAlpha( DeadlockHudStyle.CrosshairPipBorderOpacity );

		for ( int i = 0; i < 4; i++ )
		{
			bool horizontal = i is 0 or 2;
			bool negative = i is 0 or 3;
			var at = horizontal
				? new Vector2( centre.x - pip * .5f, negative ? centre.y - reach - pip : centre.y + reach )
				: new Vector2( negative ? centre.x - reach - pip : centre.x + reach, centre.y - pip * .5f );
			hud.DrawRect( new Rect( at - new Vector2( edge ), new Vector2( pip + edge * 2 ) ), outline );
			hud.DrawRect( new Rect( at, new Vector2( pip ) ), body );
		}
	}

	/// <summary>
	/// One arc of a circle, in radians: 0 is three o'clock and a quarter turn is six o'clock, the way the
	/// screen's own y runs. <paramref name="bias"/> turns the whole arc. It is walked as a polyline,
	/// twenty-four segments to the half turn, one line per segment.
	/// </summary>
	static void Arc( HudPainter hud, Vector2 centre, float radius, float width, Color color, float start, float end, float bias = 0f )
	{
		float sweep = end - start;
		if ( radius <= 0 || MathF.Abs( sweep ) < .0001f ) return;
		int steps = Math.Max( 2, (int)MathF.Ceiling( ArcSegments * MathF.Abs( sweep ) / MathF.PI ) );
		var caps = new Vector4( 1, 1, 1, 1 );
		var from = centre + new Vector2( MathF.Cos( start + bias ), MathF.Sin( start + bias ) ) * radius;
		for ( int i = 1; i <= steps; i++ )
		{
			float at = start + sweep * i / steps + bias;
			var to = centre + new Vector2( MathF.Cos( at ), MathF.Sin( at ) ) * radius;
			hud.DrawLine( from, to, width, color, caps );
			from = to;
		}
	}
}

/// <summary>
/// The scene's published damage, for the reticle: the engine raises <see cref="Component.IDamageable.IEvents"/>
/// scene-wide for every damageable that publishes them, and this keeps the last hit a hero landed and the
/// last hit a hero took. Victims whose intake does not publish (this mount's own heroes and practice targets
/// call their damageable directly) stay quiet here.
/// </summary>
internal sealed class DeadlockCrosshairWatch : GameObjectSystem<DeadlockCrosshairWatch>, Component.IDamageable.IEvents
{
	public GameObject HitAttacker { get; private set; }
	public float HitAt { get; private set; } = -999f;
	public bool HitCrit { get; private set; }
	public GameObject DamageVictim { get; private set; }
	public GameObject DamageSource { get; private set; }
	public float DamageAt { get; private set; } = -999f;

	public DeadlockCrosshairWatch( Scene scene ) : base( scene ) { }

	void Component.IDamageable.IEvents.OnDamaged( Component.IDamageable.DamageEvent e )
	{
		if ( e.Cancelled || e.Victim is null || e.AcceptedDamage <= 0 ) return;
		var attacker = e.Instigator ?? e.DamageInfo?.Attacker;
		if ( !attacker.IsValid() || attacker == e.Victim ) return;
		var now = Time.Now;

		if ( attacker.GetComponentInParent<DeadlockHero>() is { } shooter )
		{
			HitAttacker = shooter.GameObject;
			HitAt = now;
			HitCrit = e.DamageInfo?.Tags.Has( "crit" ) == true;
		}
		if ( e.Victim.GetComponentInParent<DeadlockHero>() is { } victim )
		{
			DamageVictim = victim.GameObject;
			DamageSource = attacker;
			DamageAt = now;
		}
	}

	void Component.IDamageable.IEvents.OnDamaging( Component.IDamageable.DamageEvent e ) { }
	void Component.IDamageable.IEvents.OnDying( Component.IDamageable.DyingEvent e ) { }
	void Component.IDamageable.IEvents.OnDied( Component.IDamageable.DeathEvent e ) { }
}
