using System;
using System.Collections.Generic;

namespace Deadlock;

public sealed partial class DeadlockEncounters
{
	/// <summary>
	/// The overhead bars as world-space billboards: one pooled SpriteRenderer per drawn unit, its plate
	/// texture repainted only when the bar's content changes. A sprite is translucent but depth-tested, so
	/// the scene - walls and the first-person viewmodel included - occludes it per pixel. That replaces the
	/// old screen-space camera.Hud rects, which hid a whole bar whenever one of two center/top raycasts was
	/// blocked and made bars pop and flicker; the raycasts are gone and no bar is binary-hidden any more.
	/// </summary>
	sealed class UnitBarPlates
	{
		internal const int MaxPlates = 24;
		// World size of a plate CSS pixel, tuned so the 79px bar matches the game's plates at ui-scale 100%.
		const float WorldPerPixel = 0.36f;
		// The plate fades toward the draw distance; a fully hidden one costs only its depth test.
		const float FadeStart = 1200, FadeEnd = 2400;
		// Stylesheet timings: critical scale/brightness pulse over 0.3s, the damage wiggle's rotateZ
		// 0->-3->0 per 0.2s, and the numeric chip that appears 1.5s after a hit.
		const float CriticalFraction = 0.3f, PulsePeriod = 0.3f, WigglePeriod = 0.2f, WiggleTime = 0.4f;
		const float ChipDrain = 0.6f, ValueDelay = 1.5f, ValueFadeIn = 0.3f, ValueHold = 2f, ValueFadeOut = 0.3f;

		sealed class Plate
		{
			public GameObject Object;
			public SpriteRenderer Sprite;
			public Texture Texture;
			public UnitBarPlate.Art Art;
			public bool Painted;
		}

		// Per-unit presentation state that outlives a frame: the health the last hit removed and when.
		sealed class State
		{
			public float Health, Chip, DamagedAt;
			public string ValueText;
			public int ValueFor = int.MinValue;
		}

		readonly DeadlockEncounters owner;
		readonly GameObject parent;
		readonly List<Plate> plates = [];
		readonly Dictionary<GameObject, State> states = [];
		readonly Dictionary<string, Texture> campIcons = [];

		public UnitBarPlates( DeadlockEncounters owner )
		{
			this.owner = owner;
			parent = owner.GameObject;
		}

		public int Draw( CameraComponent camera, int viewer, List<HealthTag> tags, int drawn )
		{
			PruneStates();
			// A YOnly billboard stays upright and yaws with the camera, so its x axis is the camera's
			// horizontal right. Straight-up views are degenerate; fall back to the world axis.
			var right = camera.WorldRotation * Vector3.Right;
			right.z = 0;
			right = right.LengthSquared < 0.001f ? Vector3.Right : right.Normal;
			float now = Time.Now;
			int used = 0;
			for ( int i = 0; i < drawn; i++ )
			{
				var tag = tags[i];
				var art = BuildArt( tag, GetState( tag ), viewer, now );
				var plate = GetPlate( used++ );
				if ( art.Animating || !art.Equals( plate.Art ) || !plate.Painted )
				{
					UnitBarPlate.Paint( plate.Texture, art );
					plate.Art = art;
					plate.Painted = true;
				}
				Place( plate, tag, in art, right );
			}
			for ( int i = used; i < plates.Count; i++ )
				plates[i].Object.Enabled = false;
			return used;
		}

		public void Hide()
		{
			foreach ( var plate in plates )
				plate.Object.Enabled = false;
		}

		public void Destroy()
		{
			Hide();
			foreach ( var plate in plates )
			{
				if ( plate.Object.IsValid() ) plate.Object.Destroy();
				plate.Texture?.Dispose();
			}
			plates.Clear();
			foreach ( var icon in campIcons.Values )
				icon?.Dispose();
			campIcons.Clear();
			states.Clear();
		}

		void PruneStates()
		{
			if ( states.Count == 0 ) return;
			List<GameObject> dead = null;
			foreach ( var actor in states.Keys )
				if ( !actor.IsValid() ) (dead ??= []).Add( actor );
			if ( dead == null ) return;
			foreach ( var actor in dead ) states.Remove( actor );
		}

		State GetState( HealthTag tag )
		{
			if ( states.TryGetValue( tag.Actor, out var state ) ) return state;
			return states[tag.Actor] = new State { Health = tag.Health, DamagedAt = float.NegativeInfinity };
		}

		UnitBarPlate.Art BuildArt( HealthTag tag, State state, int viewer, float now )
		{
			var style = owner.StyleFor( tag.Role );
			var ticks = style;
			// health_total_lg bars: unit_status_v2 gives them 1.5px majors and 1px minors, but MapLoader
			// doesn't parse those selectors, so supply the game's values while its fallback is 2px for both.
			if ( tag.Reward <= 0 && tag.Maximum >= owner.LargeHealthThreshold )
			{
				ticks = owner.StyleFor( "health_total_lg" );
				if ( ticks.MajorWidth == 2 && ticks.MinorWidth == 2 )
					ticks = ticks with { MajorWidth = 1.5f, MinorWidth = 1 };
			}
			float fill = Math.Clamp( tag.Health / tag.Maximum, 0, 1 );
			if ( tag.Health < state.Health - 0.01f )
			{
				state.Chip = Math.Clamp( state.Health / tag.Maximum, 0, 1 );
				state.DamagedAt = now;
			}
			else if ( tag.Health > state.Health )
			{
				state.Chip = 0;
			}
			state.Health = tag.Health;

			// The lagging chip drains from the health edge the last hit removed; the wiggle turns the whole
			// plate 0->-3->0 degrees per 0.2s; the numeric chip appears 1.5s after a hit, as styled.
			float chip = state.Chip > 0 && state.Chip > fill
				? MathX.Lerp( state.Chip, fill, Math.Clamp( (now - state.DamagedAt) / ChipDrain, 0, 1 ) ) : fill;
			if ( chip - fill < 0.002f ) chip = fill;
			bool critical = tag.Reward <= 0 && fill <= CriticalFraction;
			float pulse = critical ? .5f - .5f * MathF.Cos( now / PulsePeriod * MathF.PI * 2 ) : 0;
			bool wiggles = tag.Reward <= 0 && tag.Role is not ( "boss_tier1" or "boss_tier2" or "building" );
			float wiggle = wiggles && now - state.DamagedAt < WiggleTime
				? Triangle( (now - state.DamagedAt) % WigglePeriod / WigglePeriod ) * -3f : 0;
			float shown = now - state.DamagedAt;
			float valueAlpha = shown < ValueDelay ? 0
				: shown < ValueDelay + ValueFadeIn ? (shown - ValueDelay) / ValueFadeIn
				: shown < ValueDelay + ValueFadeIn + ValueHold ? 1
				: shown < ValueDelay + ValueFadeIn + ValueHold + ValueFadeOut
					? 1 - (shown - ValueDelay - ValueFadeIn - ValueHold) / ValueFadeOut : 0;

			TeamStyle( tag, viewer, out var backer, out var fillColor, out var tickColor, out var deltaColor,
				out var nameColor, out var valueColor );
			Texture icon = null;
			float bountyFont = 0, pillScale = 0;
			if ( tag.Bounty > 0 && owner.UnitVisibility.GetValueOrDefault( ".team_neutral #NeutralBounty" ) )
			{
				pillScale = owner.UnitSizes.GetValueOrDefault( "#NeutralBounty:ui-scale", 70f ) * .01f;
				bountyFont = owner.UnitSizes.GetValueOrDefault( "#NeutralBounty Label:font-size", 24f ) * pillScale;
				icon = CampIcon( tag.Role );
			}
			// The chip's text follows the health, not the frame: a bar that shows it is repainted every
			// frame while it is showing, and a number formatted per frame is garbage per frame.
			if ( tag.Reward <= 0 && valueAlpha > 0 )
			{
				int hitPoints = (int)MathF.Round( Math.Max( tag.Health, 0 ) );
				if ( state.ValueFor != hitPoints )
				{
					state.ValueFor = hitPoints;
					state.ValueText = hitPoints.ToString();
				}
			}
			return new UnitBarPlate.Art
			{
				Name = tag.Name,
				Value = tag.Reward <= 0 && valueAlpha > 0 ? state.ValueText : null,
				Icon = icon,
				Bounty = tag.Bounty,
				Reward = tag.Reward,
				Fill = fill,
				Chip = chip,
				Maximum = tag.Maximum,
				TickStep = tag.Maximum > 5000 ? 1000 : tag.Maximum > 1500 ? 500 : 100,
				ValueAlpha = valueAlpha,
				Wiggle = wiggle,
				Pulse = pulse,
				Critical = critical,
				Font = style.Font,
				BountyFont = bountyFont,
				PillScale = pillScale,
				TickMajor = ticks.MajorWidth,
				TickMinor = ticks.MinorWidth,
				TickMinorHeight = ticks.MinorHeight,
				Backer = backer,
				FillColor = fillColor,
				TickColor = tickColor,
				DeltaColor = deltaColor,
				NameColor = nameColor,
				ValueColor = valueColor,
				BorderColor = critical ? UnitBarPlate.CriticalBorder : UnitBarPlate.OffBlack,
				Named = style.Named,
				Pip = tag.Role == "player",
				Boss = tag.Role is "boss_tier1" or "boss_tier2" or "building",
				Animating = critical || wiggle != 0 || chip != fill || valueAlpha is > 0 and < 1,
				Scale = style.Scale
			};
		}

		static float Triangle( float t ) => t < .5f ? t * 2 : (1 - t) * 2;

		// unit_status_v2's cascade, keyed by how the unit relates to the viewer: friend, enemy, the
		// spectated team1/team2 washes, team_neutral, then the stylesheet's default backer.
		void TeamStyle( HealthTag tag, int viewer, out Color backer, out Color fill, out Color tick,
			out Color delta, out Color name, out Color value )
		{
			int team = tag.Team;
			bool live = viewer is 2 or 3;
			if ( live && team == viewer )
				( backer, fill, tick, delta, name, value ) = ( UnitBarPlate.BackerFriend, UnitBarPlate.FillFriend,
					UnitBarPlate.TickFriend, UnitBarPlate.DeltaFriend, UnitBarPlate.NameFriend, UnitBarPlate.OffWhite );
			else if ( live && team == 5 - viewer )
				( backer, fill, tick, delta, name, value ) = ( UnitBarPlate.OffBlack, UnitBarPlate.FillEnemy,
					UnitBarPlate.TickEnemy, UnitBarPlate.DeltaEnemy, UnitBarPlate.NameEnemy, UnitBarPlate.ValueEnemy );
			else if ( team == 2 )
				( backer, fill, tick, delta, name, value ) = ( UnitBarPlate.BackerTeam1, UnitBarPlate.FillTeam1,
					UnitBarPlate.TickTeam1, UnitBarPlate.DeltaTeam, UnitBarPlate.NameFriend, UnitBarPlate.OffWhite );
			else if ( team == 3 )
				( backer, fill, tick, delta, name, value ) = ( UnitBarPlate.BackerTeam2, UnitBarPlate.FillTeam2,
					UnitBarPlate.TickTeam2, UnitBarPlate.DeltaTeam, UnitBarPlate.NameFriend, UnitBarPlate.OffWhite );
			else if ( team == 0 )
				( backer, fill, tick, delta, name, value ) = ( UnitBarPlate.OffBlack, UnitBarPlate.FillNeutral,
					UnitBarPlate.TickFriend, UnitBarPlate.DeltaNeutral, UnitBarPlate.NameNeutral, UnitBarPlate.ValueNeutral );
			else
				( backer, fill, tick, delta, name, value ) = ( new Color( .263f, .047f, .047f ), UnitBarPlate.FillFriend,
					UnitBarPlate.TickFriend, UnitBarPlate.DeltaFriend, UnitBarPlate.NameFriend, UnitBarPlate.OffWhite );
		}

		Texture CampIcon( string role )
		{
			if ( campIcons.TryGetValue( role, out var cached ) ) return cached;
			if ( owner.CampIcons.TryGetValue( role, out var path ) &&
				path.StartsWith( DeadlockMounts.PathPrefix + "panorama/images/", StringComparison.Ordinal ) && !path.Contains( ".." ) )
				cached = Texture.Load( path, false ) is { IsValid: true, IsError: false } texture ? texture : null;
			return campIcons[role] = cached;
		}

		Plate GetPlate( int index )
		{
			if ( index < plates.Count ) return plates[index];
			var texture = Texture.CreateRenderTarget( $"Unit Bar {index}", ImageFormat.RGBA8888,
				new Vector2( UnitBarPlate.PlateWidth * UnitBarPlate.TextureScale,
					UnitBarPlate.PlateHeight * UnitBarPlate.TextureScale ) );
			var obj = new GameObject( true, $"Unit Bar {index}" );
			obj.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.Hidden;
			obj.SetParent( parent, false );
			var sprite = obj.Components.Create<SpriteRenderer>();
			// The obsolete Texture setter is a stub that binds nothing; only the sprite resource draws.
			sprite.Sprite = Sprite.FromTexture( texture );
			sprite.Billboard = SpriteRenderer.BillboardMode.YOnly;
			sprite.IsSorted = true;
			sprite.Shadows = false;
			sprite.Lighting = false;
			sprite.Opaque = false;
			sprite.FogStrength = 0f;
			var plate = new Plate { Object = obj, Sprite = sprite, Texture = texture };
			plates.Add( plate );
			return plate;
		}

		// The billboard centers its texture at the object's position; the anchor line (the block's bottom,
		// at the unit's head top) and the bar's center column land there through these offsets.
		void Place( Plate plate, HealthTag tag, in UnitBarPlate.Art art, Vector3 right )
		{
			float pulse = art.Critical ? 1.1f + .05f * art.Pulse : 1;
			float wpp = WorldPerPixel * art.Scale * pulse;
			float alpha = 1f;
			float distance = MathF.Sqrt( tag.DistanceSquared );
			if ( distance > FadeStart && FadeEnd > FadeStart )
				alpha = 1 - .55f * Math.Clamp( (distance - FadeStart) / (FadeEnd - FadeStart), 0, 1 );
			plate.Object.WorldPosition = tag.Top
				- right * (UnitBarPlate.BarCenterOffsetX * wpp)
				+ Vector3.Up * (UnitBarPlate.AnchorOffsetY( in art ) * wpp);
			plate.Sprite.Size = new Vector2( UnitBarPlate.PlateWidth * wpp, UnitBarPlate.PlateHeight * wpp );
			plate.Sprite.Color = Color.White.WithAlpha( alpha );
			plate.Object.Enabled = true;
		}
	}
}
