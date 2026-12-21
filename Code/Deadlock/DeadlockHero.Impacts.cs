using System;
using Sandbox.Internal;

namespace Deadlock;

/// <summary>
/// What a hero's bullets leave behind: the trail from the muzzle to where each round ends, the impact its surface
/// gives it, the whiz a round makes going past a listener, and the confirm the shooter's own screen gets for a hit.
/// </summary>
public sealed partial class DeadlockHero
{
	/// <summary>
	/// Whether this machine's own screen looks through this hero: not one a possessor on another machine drives, and
	/// not a bot the host only watches — the same test <see cref="OnUpdate"/> drives the camera and the HUD by.
	/// </summary>
	private bool ViewedLocally => possession?.IsPossessed != true && bot is not { Active: true, BotEnabled: true };

	/// <summary>Where this hero's eyes are: where its shots start and where a round going past it is heard.</summary>
	private Vector3 EyePosition => WorldPosition + Vector3.Up * MathX.Lerp( CameraHeight, CameraCrouchingHeight, crouchFraction );

	/// <summary>
	/// One round's trail: the weapon's tracer particle rides the round from the muzzle to where it ended, at the
	/// weapon's own bullet speed, so the streak it draws covers the path the round took. A charged round carries its
	/// own trail and speed (m_szChargedBulletTravelTracerParticle); a shot without one carries the weapon's.
	/// </summary>
	private void PlayBulletTracer( DeadlockHeroData.PrimaryAction primary, Vector3 muzzle, Vector3 end, Rotation along,
		float speed, string ownTracer = null )
	{
		var tracer = !string.IsNullOrWhiteSpace( ownTracer ) ? ownTracer
			: ViewedLocally && !string.IsNullOrWhiteSpace( primary.SelfTracerParticle ) ? primary.SelfTracerParticle : primary.TracerParticle;
		if ( string.IsNullOrWhiteSpace( tracer ) )
			return;

		var anchor = new GameObject( true, "Bullet tracer" );
		anchor.WorldPosition = muzzle;
		anchor.WorldRotation = along;
		var car = anchor.Components.Create<DeadlockBulletTracer>();
		car.From = muzzle;
		car.To = end;
		car.Speed = speed > 0f ? speed : primary.BulletSpeed;
		// Control point 1 rides the round too, so a tracer that reads it sees the bullet rather than the sky.
		car.Effect = PlayEffect( tracer, muzzle, along, false, new Transform( muzzle, along ), parent: anchor );
	}

	/// <summary>
	/// What a round leaves where it lands: the particles the surface and the weapon give it, and the decal the
	/// surface leaves, both facing back the way the surface does so sparks and blood come off it. Three tables
	/// answer in order — the weapon's own per-surface entry (m_mapImpactEffects), the game's surface response
	/// (scripts/surfaceproperties_impact_effects.txt), and the weapon's default entry — so wood keeps the weapon's
	/// Impact.Wood while flesh, whose weapon entry names a blood particle and no decal, takes the surface's Blood.
	/// A surface entry that names an empty sound is the game's own silence and keeps it; one that names none takes
	/// the weapon's, because the default entry names "Default.BulletImpact", an event this build doesn't ship.
	/// </summary>
	private void PlayBulletImpact( DeadlockHeroData.PrimaryAction primary, SceneTraceResult trace )
	{
		// The map's sky ends a round's flight but gives it nothing to strike.
		if ( trace.HasTag( "sky" ) || trace.HasTag( "citadel_skyclip" ) )
			return;

		var at = trace.EndPosition;
		var facing = Rotation.LookAt( -trace.Normal );
		var surface = SurfaceName( trace );

		primary.ImpactEffects.TryGetValue( "default", out var fallback );
		var exact = surface is not null && primary.ImpactEffects.TryGetValue( surface, out var found ) ? found : null;

		var particle = exact?.Particle;
		var decal = exact?.Decal;

		// The surface script answers where the weapon's own entry leaves a field out, and the weapon's default entry
		// answers where neither names one.
		if ( string.IsNullOrWhiteSpace( particle ) || string.IsNullOrWhiteSpace( decal ) )
		{
			var response = DeadlockSurfaceTable.Load()?.Get( surface );
			particle = Named( particle, response?.ImpactEffect );
			decal = Named( decal, response?.ImpactDecal );
		}

		particle = Named( particle, fallback?.Particle );
		decal = Named( decal, fallback?.Decal );

		// The game's flesh surfaces name the Blood group, which is the blood another addon would also draw; any other
		// mark is an impact effect. A layer another addon owns is simply not drawn here.
		bool blood = decal == DeadlockDecals.BloodGroup;
		bool bloodAllowed = DeadlockPresentation.AllowsBlood( Scene );
		bool effectsAllowed = DeadlockPresentation.AllowsHitEffects( Scene );
		if ( blood ? !bloodAllowed : !effectsAllowed ) particle = null;
		if ( blood && !bloodAllowed ) decal = null;

		if ( !string.IsNullOrWhiteSpace( particle ) )
			PlayEffect( particle, at, facing, false );
		if ( effectsAllowed && !string.IsNullOrWhiteSpace( primary.ImpactParticle ) && primary.ImpactParticle != particle )
			PlayEffect( primary.ImpactParticle, at, facing, false );

		DeadlockMapAudio.PlayEvent( exact?.Sound ?? primary.ImpactSound, at );

		DeadlockDecals.Stamp( decal, at, trace.Normal );
	}

	/// <summary>The first of two names that is a name, so a table that leaves a field out falls through to the next.</summary>
	private static string Named( string first, string second ) =>
		!string.IsNullOrWhiteSpace( first ) ? first : !string.IsNullOrWhiteSpace( second ) ? second : null;

	/// <summary>
	/// A round going past a listener: heard where it comes closest to that listener's eyes, and only within the
	/// weapon's own whiz distance. The shooter never hears its own, and a volley is one cue — a weapon's whiz event is
	/// per shot, not per pellet — so this reports whether it played.
	/// </summary>
	private bool PlayBulletWhiz( DeadlockHeroData.PrimaryAction primary, Vector3 from, Vector3 to )
	{
		if ( ViewedLocally || string.IsNullOrWhiteSpace( primary.WhizSound ) || primary.WhizDistance <= 0 )
			return false;

		foreach ( var listener in Scene.GetAllComponents<DeadlockHero>() )
		{
			if ( listener == this || listener.KnockedOut || !listener.ViewedLocally )
				continue;
			var eye = listener.EyePosition;
			var closest = ClosestOnSegment( eye, from, to );
			if ( (closest - eye).Length > primary.WhizDistance )
				continue;
			DeadlockMapAudio.PlayEvent( primary.WhizSound, closest );
			return true;
		}

		return false;
	}

	/// <summary>
	/// The confirm the shooter's own screen gets for a hit it landed: the weapon's hit marker on the ear rather than
	/// on the impact, so it reads the same wherever the round landed.
	/// </summary>
	private void PlayHitConfirm( DeadlockHeroData.PrimaryAction primary, Vector3 at )
	{
		if ( !ViewedLocally || string.IsNullOrWhiteSpace( primary.LocalImpactSound ) || DeadlockMapAudio.ResolveEvent is not { } resolve )
			return;
		if ( resolve( primary.LocalImpactSound ) is not { Tracks.Length: > 0 } cue )
			return;
		if ( DeadlockMapAudio.PlayAt( cue, at ) is { } handle )
		{
			handle.SpacialBlend = 0;
			handle.DistanceAttenuation = false;
		}
	}

	/// <summary>The surface name a hit reports, matching the keys m_mapImpactEffects is written in.</summary>
	private static string SurfaceName( SceneTraceResult trace ) =>
		trace.Surface?.ResourceName is { Length: > 0 } name ? name : null;

	/// <summary>The point of a from→to segment closest to <paramref name="point"/>.</summary>
	private static Vector3 ClosestOnSegment( Vector3 point, Vector3 from, Vector3 to )
	{
		var across = to - from;
		var along = Math.Clamp( Vector3.Dot( point - from, across ) / MathF.Max( Vector3.Dot( across, across ), 1f ), 0f, 1f );
		return from + across * along;
	}
}

/// <summary>
/// Carries a round's tracer from the muzzle to where the round ended, at the weapon's own bullet speed. The mount's
/// tracer systems draw a track particle with the trail behind it, so a still anchor would only leave a glow at the
/// muzzle. The effect outlives its car by its own fade.
/// </summary>
public sealed partial class DeadlockBulletTracer : Component
{
	internal Vector3 From;
	internal Vector3 To;
	internal float Speed = 20000f;
	internal DeadlockParticleEffect Effect;
	private float travelled;

	protected override void OnUpdate()
	{
		if ( !Effect.IsValid() )
		{
			GameObject.Destroy();
			return;
		}

		var across = To - From;
		travelled += Speed * Time.Delta;
		if ( travelled >= across.Length )
		{
			Effect.GameObject.SetParent( null, true );
			GameObject.Destroy();
			return;
		}

		WorldPosition = From + across.Normal * travelled;
	}
}

// The standalone package build needs the update marker spelled out; the s&box compiler inserts it itself.
public sealed partial class DeadlockBulletTracer : IUpdateSubscriber { }
