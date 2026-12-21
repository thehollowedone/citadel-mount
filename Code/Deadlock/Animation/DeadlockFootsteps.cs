using System;
using System.Collections.Generic;

namespace Deadlock.Animation;

/// <summary>
/// The surface a footfall lands on. A clip's tagged sound is the unit's own body sample; the game mixes a sample of
/// the surface under it too, so the same clip sounds like metal on a rail and like dirt on a lane. The surface's
/// <c>soundstackmaterial</c> picks its <c>vsnd_files_footstep_&lt;material&gt;</c> layer out of the footstep event,
/// and this plays that layer under the step the animator already played.
/// </summary>
internal static class DeadlockFootsteps
{
	// One log line per surface the mount cannot give a step, not one per step.
	private static readonly HashSet<string> reported = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// Whether a clip tag means a foot on a surface. The tables name the steps <c>footstep</c> and its variants
	/// (<c>footstep_charge</c>, <c>footstep_claw</c>) and the landings <c>jumpland</c>, which the footstep event
	/// bases too.
	/// </summary>
	internal static bool IsFootfall( string tag ) =>
		tag.StartsWith( "footstep", StringComparison.OrdinalIgnoreCase ) ||
		tag.Equals( "jumpland", StringComparison.OrdinalIgnoreCase );

	/// <summary>
	/// Plays the surface under a footfall as a layer of the step <paramref name="bodyEvent"/> already played: that
	/// event's own spatialization and level, with the surface's samples in place of the body's.
	/// </summary>
	internal static void Play( string tag, string bodyEvent, SkinnedModelRenderer renderer, Vector3 at )
	{
		if ( DeadlockSurfaceTable.Load() is not { } table )
		{
			Drop( tag, "the mount serves no surface table" );
			return;
		}

		// Where no surface is under the foot there is no surface layer: a step taken in the air keeps only its body.
		if ( Ground( renderer, at ) is not { Length: > 0 } ground )
			return;

		var response = table.Get( ground );
		if ( response is not { Footsteps.Length: > 0 } surface )
		{
			Drop( $"{tag}|{ground}", $"the game ships no footstep sample for '{ground}' " +
				$"(material '{response?.Material}')" );
			return;
		}

		// The body step is named by the caller; without its cue there is no level or falloff to ride.
		if ( DeadlockMapAudio.ResolveEvent?.Invoke( bodyEvent ) is not { } body )
			return;

		DeadlockMapAudio.PlayLayer( body, surface.Footsteps, surface.FootstepDb, renderer.GameObject, at );
	}

	/// <summary>
	/// The surface property under the footfall, from the trace's material. The actor's own colliders are skipped so
	/// the trace reaches the ground the step lands on.
	/// </summary>
	private static string Ground( SkinnedModelRenderer renderer, Vector3 at )
	{
		if ( !renderer.IsValid() || renderer.Scene is null )
			return null;

		var from = at + Vector3.Up * 4f;
		var trace = renderer.Scene.Trace.Ray( from, from + Vector3.Down * 48f ).WithoutTags( "trigger" );
		if ( renderer.GameObject.IsValid() )
			trace = trace.IgnoreGameObjectHierarchy( renderer.GameObject.Root );

		var hit = trace.Run();
		// A trace that starts inside geometry reports the shape it is inside, which for a step is the actor's own.
		return hit.Hit && !hit.StartedSolid ? hit.Surface?.ResourceName : null;
	}

	private static void Drop( string key, string reason )
	{
		if ( reported.Add( key ) )
			Log.Warning( $"Deadlock audio: the surface layer under a footstep is dropped: {reason}." );
	}
}
