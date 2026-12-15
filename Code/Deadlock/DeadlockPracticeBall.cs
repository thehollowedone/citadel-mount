using System;

namespace Deadlock;

/// <summary>A local, host-controlled practice ball. Count one apex per launched arc.</summary>
[Hide]
public sealed partial class DeadlockPracticeBall : Component, Component.IDamageable
{
	[Property] public GameObject Home { get; set; }
	[Property] public GameObject CollisionRoot { get; set; }
	[Property] public BBox PlayBounds { get; set; }
	[Property] public float Radius { get; set; }
	[Property] public float TouchRadius { get; set; }
	[Property] public int Threshold { get; set; }
	[Property] public float ForceScale { get; set; }
	[Property] public float BumpScale { get; set; }
	[Property] public float MinimumBump { get; set; }
	[Property] public string Ambient { get; set; }
	[Property] public string Apex { get; set; }
	[Property] public string Landing { get; set; }
	[Property] public string Explosion { get; set; }
	[Property] public DeadlockMapAudioSource Shatter { get; set; }
	[Property] public DeadlockMapAudioSource Kick { get; set; }
	[Property] public DeadlockMapAudioSource Arc { get; set; }
	[Sync( SyncFlags.FromHost )] public int Streak { get; private set; }
	[Sync( SyncFlags.FromHost )] public int Best { get; private set; }
	public bool InRun => Streak >= Threshold;
	private Rigidbody body;
	public Vector3 Speed => body.IsValid() ? body.Velocity : Vector3.Zero;
	private bool launched, held;
	private bool ascending;
	private float wait, age, flashTime;
	private TextRenderer score;
	private int shown = -1;
	private GameObject flash;
	private GameObject rays;
	private Stage current;
	private float? stageRetry;
	private DeadlockParticleEffect ambientLight;
	private SoundHandle voice;
	[Property] public ModelRenderer Skin { get; set; }
	[Property] public List<Stage> Stages { get; set; } = [];

	public sealed class Stage
	{
		[Property] public int Count { get; set; }
		[Property] public string Group { get; set; }
		[Property] public string MaterialPath { get; set; }
		[Property] public string Rays { get; set; }
		[Property] public Vector3? ParticleColor { get; set; }
		[Property] public Vector4[] Tint { get; set; }
		[Property] public Vector3? Emission { get; set; }
		[Property] public Vector3? Edge { get; set; }
		[Property] public float? Exponent { get; set; }
		internal Material Instance;
	}

	private void RefreshStage()
	{
		stageRetry = null;
		var stage = Stages.LastOrDefault( item => Streak >= item.Count );
		if ( stage is null || !Skin.IsValid() || (stage == current && stage.Instance is { IsValid: true }) ) return;
		if ( stage.Instance is not { IsValid: true } )
		{
			stageRetry = Time.Now + .25f;
			if ( Material.Load( stage.MaterialPath ) is not { IsValid: true } original ) return;
			var copy = original.CreateCopy( $"PracticeBall_{stage.Count}" );
			if ( copy is not { IsValid: true } ) return;
			if ( stage.Tint is { Length: 3 } rows )
			{
				copy.Set( "g_vColorTintR", rows[0] );
				copy.Set( "g_vColorTintG", rows[1] );
				copy.Set( "g_vColorTintB", rows[2] );
			}
			if ( stage.Emission is { } tint ) copy.Set( "g_vSelfIllumTint", tint );
			if ( stage.Edge is { } edge ) copy.Set( "g_vSelfIllumFresnelTint", edge );
			if ( stage.Exponent is { } power ) copy.Set( "g_flSelfIllumFresnelExponent", power );
			stage.Instance = copy;
			stageRetry = null;
		}
		// Publish the skin, tint and light together once the material is ready.
		Skin.MaterialGroup = stage.Group;
		Skin.MaterialOverride = stage.Instance;
		current = stage;
		if ( ambientLight.IsValid() && stage.ParticleColor is { } color )
		{
			// The winter omni light samples CP3 directly in normalized RGB.
			ambientLight.ControlPointValues = [new DeadlockControlPointValue { ControlPoint = 3, Value = color }];
			ambientLight.Play();
		}
		if ( rays.IsValid() ) rays.Destroy();
		if ( !string.IsNullOrEmpty( stage.Rays ) )
		{
			rays = new GameObject( GameObject, true, "Streak rays" );
			PlayFx( rays, stage.Rays );
		}
	}

	protected override void OnStart()
	{
		if ( Scene.IsEditor || !Home.IsValid() ) return;
		body = GetComponent<Rigidbody>();
		if ( Networking.IsHost && Free() )
		{
			// The map marker sits high above the rug. Keep it intact for map I/O.
			var start = Home.WorldPosition;
			var floor = Scene.Trace.Sphere( Radius, start, start + Vector3.Down * 800 )
				.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player" ).Run();
			if ( floor.Hit && !floor.StartedSolid && floor.Normal.z > .8f )
			{
				Home = new GameObject( Home, true, "Practice ball rest" );
				Home.WorldPosition = floor.EndPosition + Vector3.Up * .25f;
				WorldPosition = Home.WorldPosition;
			}
		}
		var label = new GameObject( GameObject, true, "Streak" );
		label.LocalPosition = Vector3.Up * (Radius + 14);
		label.LocalScale = Vector3.One * 0.4f;
		score = label.Components.Create<TextRenderer>();
		score.Billboard = TextRenderer.BillboardMode.Always;
		score.Enabled = false;
		ambientLight = PlayFx( GameObject, Ambient );
		RefreshStage();
	}

	private static DeadlockParticleEffect PlayFx( GameObject go, string path )
	{
		if ( string.IsNullOrEmpty( path ) || DeadlockParticleSystem.Load( path ) is not { } fx ) return null;
		var effect = go.Components.Create<DeadlockParticleEffect>( false );
		effect.Particle = fx;
		effect.Enabled = true;
		return effect;
	}

	private void Burst( string path )
	{
		if ( flash.IsValid() ) flash.Destroy();
		flash = new GameObject( Home, true, "Practice effect" );
		flash.WorldPosition = WorldPosition;
		PlayFx( flash, path );
		flashTime = 2;
	}

	private void Cue( DeadlockMapAudioSource source )
	{
		if ( source?.Tracks is not { Length: > 0 } ) return;
		var tracks = source.Tracks.Select( SoundFile.Load ).Where( x => x is { IsValid: true } ).ToList();
		if ( tracks.Count == 0 ) return;
		voice?.Stop( 0.05f );
		// The winter Arc event raises the pitch on consecutive notes and caps at 35 increments.
		float pitch = source == Arc ? 1 + 0.04f * Math.Clamp( Streak - 1, 0, 35 ) : 1;
		voice = DeadlockMapAudio.Play( source, tracks, WorldPosition, source.Volume, 0, pitch );
		if ( voice is not null ) voice.DistanceAttenuation = true;
	}

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Active || !Networking.IsHost || Scene.IsEditor || !hit.Attacker.IsValid() ||
			hit.Tags.Has( "crush" ) || hit.Tags.Has( "fall" ) ||
			!float.IsFinite( hit.Damage ) || hit.Damage <= 0 || wait > 0 || !Free() || Grabbed() ) return;
		var away = (WorldPosition - hit.Attacker.WorldPosition).WithZ( 0 ).Normal;
		if ( !float.IsFinite( away.LengthSquared ) ) return;
		if ( hit.Tags.Has( "melee" ) )
		{
			Launch( away * 75f + Vector3.Up * 510f );
			return;
		}
		var force = Math.Clamp( hit.Damage * ForceScale, 350, 640 );
		Launch( away * (force * 0.45f) + Vector3.Up * force );
	}

	private void Launch( Vector3 velocity )
	{
		body.Sleeping = false;
		body.Velocity = velocity;
		launched = true;
		ascending = true;
		wait = 0.12f;
		age = 0;
		Cue( Kick );
	}

	protected override void OnUpdate()
	{
		if ( Scene.IsEditor || !Home.IsValid() ) return;
		if ( score.IsValid() && Streak > 0 ) score.WorldPosition = WorldPosition + Vector3.Up * (Radius + 14);
		if ( shown != Streak || stageRetry <= Time.Now || (stageRetry is null && current?.Instance is { IsValid: false }) )
			RefreshStage();
		if ( score.IsValid() && shown != Streak )
		{
			shown = Streak;
			score.Enabled = Streak > 0;
			score.TextScope = new TextRendering.Scope( $"×{Streak}", InRun ? Color.Yellow : Color.White, 32 );
		}
		if ( !Networking.IsHost ) return;
		var dt = Math.Clamp( Time.Delta, 0, 0.1f );
		if ( flash.IsValid() && (flashTime -= dt) <= 0 ) flash.Destroy();
		wait -= dt;
		if ( !body.IsValid() ) return;
		if ( !Free() || Grabbed() )
		{
			held = true;
			ascending = launched = false;
			Streak = 0;
			age = 0;
			return;
		}
		if ( OutsideWorld( CollisionRoot, PlayBounds, WorldPosition, Radius ) )
		{
			ReturnHome();
			return;
		}
		if ( held )
		{
			held = false;
			launched = true;
			wait = .12f;
		}
		if ( wait <= 0 )
		{
			foreach ( var player in Scene.GetAllComponents<PlayerController>() )
			{
				if ( !player.Active ) continue;
				var delta = WorldPosition - player.WorldPosition;
				if ( delta.z < -Radius || delta.z > player.BodyHeight * player.WorldScale.z + Radius ||
					delta.WithZ( 0 ).LengthSquared > TouchRadius * TouchRadius ) continue;
				var v = player.Velocity.WithZ( 0 );
				var force = Vector3.Dot( v, delta.WithZ( 0 ).Normal );
				if ( force < MinimumBump ) continue;
				Launch( v * BumpScale + Vector3.Up * Math.Clamp( force, 260, 440 ) );
				break;
			}
		}

		if ( !launched ) return;
		age += dt;
		if ( Speed.z <= 0 && age > .12f )
		{
			var floor = Scene.Trace.Sphere( Radius * .95f, WorldPosition, WorldPosition + Vector3.Down * (Radius * .05f + 2) )
				.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player" ).Run();
			if ( floor.Hit && floor.Normal.z > .55f )
			{
				if ( InRun )
				{
					// The burst is parented to the map, so the impact stays where the run ended.
					Burst( Landing );
					if ( Explosion != Landing ) PlayFx( flash, Explosion );
					Cue( Shatter );
					ReturnHome();
					return;
				}
				Streak = 0;
				ascending = launched = false;
				return;
			}
		}
		if ( ascending && Speed.z <= 0 )
		{
			ascending = false;
			Streak++;
			Best = Math.Max( Streak, Best );
			Cue( Arc );
			Burst( Apex );
		}
	}

	// Both balls use the imported collision model's local bounds, even on transformed maps.
	internal static bool OutsideWorld( GameObject root, BBox bounds, Vector3 position, float radius )
	{
		if ( !root.IsValid() || bounds.Size.LengthSquared <= 0 ) return false;
		var p = root.WorldTransform.PointToLocal( position );
		var margin = Vector3.One * (radius + 16f);
		var min = bounds.Mins - margin;
		var max = bounds.Maxs + margin;
		return !float.IsFinite( p.LengthSquared ) || p.x < min.x || p.x > max.x ||
			p.y < min.y || p.y > max.y || p.z < min.z || p.z > max.z;
	}

	private bool Free() => body.IsValid() && body.MotionEnabled && !body.IsProxy;

	// The map shares a root with other props. Compare the exact held object.
	private bool Grabbed() => IsHeld( GameObject );

	internal static bool IsHeld( GameObject ball )
	{
		var gun = Game.TypeLibrary.GetType<Component>( "Physgun" );
		if ( gun?.GetProperty( "_state" ) is not { } state ) return false;
		foreach ( var tool in ball.Scene.GetAllComponents( gun.TargetType ) )
		{
			if ( !tool.Active || state.GetValue( tool ) is not { } grab ) continue;
			var type = Game.TypeLibrary.GetType( grab.GetType() );
			if ( type?.GetProperty( "GameObject" )?.GetValue( grab ) is GameObject target && target == ball
				&& (type.GetProperty( "Active" )?.GetValue( grab ) is true || type.GetProperty( "Pulling" )?.GetValue( grab ) is true) )
				return true;
		}
		return false;
	}

	public void ReturnHome()
	{
		if ( !Home.IsValid() || !Networking.IsHost || !Free() || Grabbed() ) return;
		WorldPosition = Home.WorldPosition;
		Transform.ClearInterpolation();
		Streak = 0;
		body.Velocity = body.AngularVelocity = Vector3.Zero;
		body.Sleeping = false;
		held = launched = false;
		ascending = false;
		age = 0;
		wait = 0.15f;
	}

	protected override void OnDisabled()
	{
		if ( rays.IsValid() ) rays.Destroy();
		current = null;
		shown = -1;
		if ( flash.IsValid() ) flash.Destroy();
		voice?.Stop( 0 );
	}
}
