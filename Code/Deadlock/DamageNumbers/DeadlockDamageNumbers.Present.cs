using System;
using System.Collections.Generic;
using System.Globalization;

namespace Deadlock;

/// <summary>Presentation half: the per-machine column of numbers over each tracked target, their
/// occlusion ray, and the killer's own lethal confirm.</summary>
public sealed partial class DeadlockDamageNumbers : GameObjectSystem<DeadlockDamageNumbers>
{
	// Palette and timing from the game's own panorama styles: weapon orange #FFA826, ink offBlack
	// #10130D, the damage-impact bar #FF5656, shard green #99FFD6, and its .32s overshoot pop.
	private static readonly Color WeaponOrange = new( 1, .659f, .149f );
	private static readonly Color Ink = new( .063f, .075f, .051f, .95f );
	private static readonly Color Chalk = new( 1, 1, 1 );
	private static readonly Color BarRed = new( 1, .337f, .337f );
	private static readonly Color Shard = new( .6f, 1, .839f );

	private const float PopTime = .32f;
	private const float RiseTime = .45f;
	private const float Rise = 34f;
	private const float SparkTime = .18f;
	private const int PerColumn = 5;
	private const int Cap = 26;
	private const int RayBudget = 12;

	private DeadlockMapAudioSource LethalCue => lethal ??= new DeadlockMapAudioSource
	{
		// The six lethal confirms the mount's audio allowlist already serves.
		Tracks = Enumerable.Range( 1, 6 ).Select( i => DeadlockMounts.Path( $"sounds/hit_indicators/damage_send_lethal_0{i}.vsnd" ) ).ToArray(),
		Volume = .85f,
		PitchMin = .94f,
		PitchMax = 1.06f,
		Spatial = true,
		OcclusionEnabled = false,
		Radius = 1400
	};

	private readonly record struct Style( Color Tint, float Font, float Line, float Life, float Outline, float Range, int Weight, bool Bar, bool Spark, string Prefix );

	private static Style StyleOf( DamageKind kind ) => kind switch
	{
		DamageKind.Crit => new( Chalk, 42, 48, 1.2f, 2.3f, 2600, 900, true, true, "" ),
		DamageKind.Heal => new( Shard, 25, 30, .95f, 1.7f, 1500, 850, false, false, "+" ),
		DamageKind.Shield => new( Chalk, 25, 30, .95f, 1.7f, 1500, 850, false, false, "+" ),
		_ => new( WeaponOrange, 27, 32, .95f, 1.7f, 1800, 850, false, true, "" )
	};

	private sealed class Column
	{
		public GameObject Anchor;
		public Vector3 Point, Frozen;
		public readonly List<Entry> Entries = [];
	}

	private sealed class Entry
	{
		public DamageKind Kind;
		public string Text;
		public float Born, Life, Spin, Slot;
	}

	private void PollChannels()
	{
		for ( int i = 0; i < tracked.Count; i++ )
		{
			var t = tracked[i];
			if ( t.Channel is not Component { IsValid: true, Active: true } ) continue;
			int damage = t.Channel.DamageSeq;
			if ( damage != t.DamageSeq )
			{
				t.DamageSeq = damage;
				Spawn( t, t.Channel.Kind, t.Channel.DamageAmount );
			}
			int heal = t.Channel.HealSeq;
			if ( heal != t.HealSeq )
			{
				t.HealSeq = heal;
				Spawn( t, DamageKind.Heal, t.Channel.HealAmount );
			}
			int lethal = t.Channel.LethalSeq;
			if ( lethal != t.LethalSeq )
			{
				t.LethalSeq = lethal;
				PlayLethal( t, t.Channel.LethalKiller );
			}
		}
	}

	private void Spawn( Tracked t, DamageKind kind, float amount )
	{
		if ( !(amount > 0) || t.Channel is not { } channel ) return;
		var column = t.Column;
		if ( column is null || column.Anchor != channel.Anchor )
			t.Column = column = new Column { Anchor = channel.Anchor };
		var entries = column.Entries;
		if ( entries.Count >= PerColumn )
		{
			var oldest = entries[0];
			oldest.Life = MathF.Min( oldest.Life, Time.Now - oldest.Born + .16f );
		}
		if ( CountEntries() >= Cap )
		{
			// The board is full: retire the globally oldest number quickly instead of stacking higher.
			float born = float.MaxValue;
			Column fullest = null;
			for ( int i = 0; i < tracked.Count; i++ )
			{
				var other = tracked[i].Column;
				if ( other is { Entries.Count: > 0 } && other.Entries[0].Born < born )
				{
					born = other.Entries[0].Born;
					fullest = other;
				}
			}
			var trim = fullest?.Entries;
			if ( trim is { Count: > 0 } )
				trim[0].Life = MathF.Min( trim[0].Life, Time.Now - trim[0].Born + .12f );
		}
		var style = StyleOf( kind );
		entries.Add( new Entry
		{
			Kind = kind,
			Text = style.Prefix + MathF.Round( amount ).ToString( CultureInfo.InvariantCulture ),
			Born = Time.Now,
			Life = style.Life,
			Spin = Random.Shared.NextSingle() * MathF.PI * 2
		} );
	}

	private int CountEntries()
	{
		int live = 0;
		for ( int i = 0; i < tracked.Count; i++ )
			live += tracked[i].Column?.Entries.Count ?? 0;
		return live;
	}

	private void Retire()
	{
		float now = Time.Now;
		for ( int i = tracked.Count - 1; i >= 0; i-- )
		{
			var t = tracked[i];
			if ( t.Channel is not Component { IsValid: true } )
			{
				tracked.RemoveAt( i );
				continue;
			}
			var entries = t.Column?.Entries;
			if ( entries is null ) continue;
			for ( int e = entries.Count - 1; e >= 0; e-- )
				if ( now - entries[e].Born >= entries[e].Life )
					entries.RemoveAt( e );
		}
	}

	private void Draw( CameraComponent camera, Vector2 viewport )
	{
		float scale = Math.Clamp( viewport.y / 1080f, .8f, 2f );
		var eye = camera.WorldPosition;
		int rays = RayBudget;
		float now = Time.Now;
		for ( int i = 0; i < tracked.Count; i++ )
		{
			var column = tracked[i].Column;
			if ( column is not { Entries.Count: > 0 } ) continue;
			if ( column.Anchor.IsValid() ) column.Frozen = column.Point = HeadPoint( column.Anchor );
			else column.Point = column.Frozen;
			float range = 0;
			for ( int e = 0; e < column.Entries.Count; e++ )
			{
				float candidate = StyleOf( column.Entries[e].Kind ).Range;
				if ( candidate > range ) range = candidate;
			}
			var offset = column.Point - eye;
			if ( offset.LengthSquared > range * range ) continue;
			var screen = camera.PointToScreenNormal( column.Point, out var behind ) * viewport;
			if ( behind || screen.x < -180 || screen.x > viewport.x + 180 || screen.y < -640 || screen.y > viewport.y + 160 )
				continue;
			// One sightline per column, the health bars' own blocked check. Past the budget the rest
			// draw anyway: a brief number matters less than a vanishing one.
			if ( rays > 0 )
			{
				rays--;
				if ( Blocked( column.Anchor, eye, column.Point ) ) continue;
			}
			DrawColumn( camera, column, screen, scale, now );
		}
	}

	private void DrawColumn( CameraComponent camera, Column column, Vector2 baseScreen, float scale, float now )
	{
		var canvas = camera.Hud;
		float slotStep = Math.Clamp( Time.Delta * 14, 0, 1 );
		var entries = column.Entries;
		for ( int i = 0; i < entries.Count; i++ )
		{
			var entry = entries[i];
			float age = now - entry.Born;
			float fadeStart = entry.Life * .65f;
			float alpha = age < fadeStart ? 1 : 1 - (age - fadeStart) / (entry.Life - fadeStart);
			if ( alpha <= 0 ) continue;
			entry.Slot = MathX.Lerp( entry.Slot, i, slotStep );
			var style = StyleOf( entry.Kind );
			float pop = .55f + .45f * EaseOutBack( Math.Clamp( age / PopTime, 0, 1 ) );
			float rise = Rise * scale * EaseOutCubic( Math.Clamp( age / RiseTime, 0, 1 ) );
			var at = baseScreen + new Vector2( 0, -(entry.Slot * style.Line * scale + rise) );
			float size = style.Font * scale * pop;
			var fill = new TextRendering.Scope( entry.Text, Fade( style.Tint, alpha ), size, "Inter", style.Weight );
			if ( style.Spark && age < SparkTime )
			{
				float spark = age / SparkTime;
				float reach = (7 + 13 * spark) * scale;
				for ( int ray = 0; ray < 5; ray++ )
				{
					float angle = entry.Spin + ray * MathF.PI * 2 / 5;
					var direction = new Vector2( MathF.Cos( angle ), MathF.Sin( angle ) );
					canvas.DrawLine( at + direction * 3 * scale, at + direction * reach, 2.4f * scale, Fade( style.Tint, (1 - spark) * .85f * alpha ), default );
				}
			}
			if ( style.Bar )
			{
				// The game's tilted red bar chunk, drawn as a thick line so the angle stays exact.
				float length = MathF.Max( fill.Measure().x + 26 * scale, 48 * scale );
				var direction = new Vector2( .99f, -.139f );
				var from = at - direction * length * .5f;
				var to = at + direction * length * .5f;
				canvas.DrawLine( from, to, size * .52f + 3.4f * scale, Fade( Ink, alpha ), default );
				canvas.DrawLine( from, to, size * .52f, Fade( BarRed, .92f * alpha ), default );
			}
			float outline = style.Outline * scale * pop;
			var ink = new TextRendering.Scope( entry.Text, Fade( Ink, alpha ), size, "Inter", style.Weight );
			canvas.DrawText( ink, at + new Vector2( outline, 0 ), TextFlag.Center );
			canvas.DrawText( ink, at - new Vector2( outline, 0 ), TextFlag.Center );
			canvas.DrawText( ink, at + new Vector2( 0, outline ), TextFlag.Center );
			canvas.DrawText( ink, at - new Vector2( 0, outline ), TextFlag.Center );
			float corner = outline * .71f;
			canvas.DrawText( ink, at + new Vector2( corner, corner ), TextFlag.Center );
			canvas.DrawText( ink, at + new Vector2( -corner, corner ), TextFlag.Center );
			canvas.DrawText( ink, at + new Vector2( corner, -corner ), TextFlag.Center );
			canvas.DrawText( ink, at + new Vector2( -corner, -corner ), TextFlag.Center );
			canvas.DrawText( fill, at, TextFlag.Center );
		}
	}

	private bool Blocked( GameObject actor, Vector3 eye, Vector3 point )
	{
		var ray = Scene.Trace.Ray( eye, point ).WithoutTags( "trigger" );
		if ( actor.IsValid() ) ray = ray.IgnoreGameObjectHierarchy( actor );
		var hit = ray.Run();
		// Only exempt the body containing the camera. In third person the same body can
		// obscure the target even when the target is visible.
		if ( hit.StartedSolid && hit.GameObject.IsValid() )
		{
			var pawn = hit.GameObject.GetComponentInParent<PlayerController>()?.GameObject
				?? hit.GameObject.GetComponentInParent<DeadlockHero>()?.GameObject;
			if ( pawn.IsValid() || hit.GameObject.Tags.Has( "player" ) )
				hit = Scene.Trace.Ray( eye, point ).WithoutTags( "trigger" )
					.IgnoreGameObjectHierarchy( pawn ?? hit.GameObject ).Run();
		}
		return hit.Hit || hit.StartedSolid;
	}

	internal static Vector3 HeadPoint( GameObject target )
	{
		var body = target.GetComponentInChildren<ModelRenderer>();
		if ( body.IsValid() && body.Model is { } model )
		{
			var center = body.WorldTransform.PointToWorld( model.Bounds.Center );
			// The health bars' own anchor: the rendered model's top, not the collider.
			if ( body.SceneObject is { } obj && obj.Bounds.Size.z > 0 )
				return center.WithZ( obj.Bounds.Maxs.z + 10 );
			return center + Vector3.Up * (model.Bounds.Size.z * body.WorldScale.z * .5f + 10);
		}
		return target.WorldPosition + Vector3.Up * 48;
	}

	private void PlayLethal( Tracked t, GameObject killer )
	{
		// The confirm belongs to the killer's machine, like the game's own hit feedback.
		if ( !IsLocalPawn( killer ) ) return;
		var anchor = t.Channel.Anchor;
		if ( !anchor.IsValid() ) return;
		var handle = DeadlockMapAudio.PlayAt( LethalCue, HeadPoint( anchor ) );
		if ( handle is not null ) handle.DistanceAttenuation = true;
	}

	private static bool IsLocalPawn( GameObject pawn )
	{
		if ( !pawn.IsValid() ) return false;
		if ( pawn.GetComponentInParent<DeadlockHero>() is { IsProxy: false } hero &&
			hero.Camera.IsValid() && hero.Camera == hero.Scene.Camera ) return true;
		return pawn.GetComponentInParent<PlayerController>() is { IsProxy: false, Active: true };
	}

	private static Color Fade( Color color, float alpha ) => new( color.r, color.g, color.b, color.a * alpha );

	private static float EaseOutBack( float t )
	{
		const float c1 = 1.70158f, c3 = c1 + 1;
		float x = t - 1;
		return 1 + c3 * x * x * x + c1 * x * x;
	}

	private static float EaseOutCubic( float t )
	{
		float inverse = 1 - t;
		return 1 - inverse * inverse * inverse;
	}
}
