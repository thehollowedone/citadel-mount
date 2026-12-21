using System;
using System.Collections.Generic;

namespace Deadlock.Animation;

/// <summary>
/// The game's animation-tag sound tables: <c>scripts/tagged_sounds/&lt;unit&gt;_anim_sounds.vdata_c</c>, 54 of them,
/// each a <c>CTaggedSound_t</c> whose keys are animation tags and whose <c>m_soundEvent</c> names the event that tag
/// plays. A clip carries only the tag (<see cref="TaggedSoundEvent"/>), so an event name is never in the animation
/// data itself; the mount reads the tables from the VPK and this holds them for the animator.
/// </summary>
public static class DeadlockTaggedSounds
{
	// Table name ("abrams", "walker") to its tags. Read once by the mount; empty until then.
	private static Dictionary<string, Dictionary<string, string>> tables = new( StringComparer.OrdinalIgnoreCase );

	// Model path without its extension to the table its clips resolve through, for the units whose table is not
	// named after their model folder (Abrams' sound events live in inferno.vsndevts, so "infernus_anim_sounds").
	private static Dictionary<string, string> models = new( StringComparer.OrdinalIgnoreCase );

	// One log line per tag a table does not name: a step that plays nothing is named once, not every step.
	private static readonly HashSet<string> reported = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// Filled by the mount while it is loaded: reads every table and maps each hero model to its own. Called on the
	/// first tag that needs one, so a mount with no animation playing pays nothing for the tables.
	/// </summary>
	internal static Action Loader;

	/// <summary>How many tags those tables name, across all of them.</summary>
	internal static int TagCount
	{
		get
		{
			var count = 0;
			foreach ( var entries in tables.Values )
				count += entries.Count;
			return count;
		}
	}

	/// <summary>
	/// Replaces the tables and the model mapping, and forgets what it already reported.
	/// </summary>
	internal static void Set( Dictionary<string, Dictionary<string, string>> byTable, Dictionary<string, string> byModel )
	{
		tables = byTable;
		models = byModel;
		reported.Clear();
	}

	private static void EnsureLoaded()
	{
		if ( tables.Count > 0 || Loader is not { } load )
			return;

		// One attempt per mount: a table that fails to read must not be reread on every footstep.
		Loader = null;
		load();
	}

	/// <summary>
	/// Plays the event a unit's table names for the clip's tag, and under a footfall the sample of the surface the
	/// step landed on.
	/// </summary>
	public static void Play( TaggedSoundEvent tagged, SkinnedModelRenderer renderer )
	{
		if ( !renderer.IsValid() || tagged is null )
			return;

		if ( tagged.Relevance == EventRelevance.ServerOnly && !Networking.IsHost )
			return;

		EnsureLoaded();

		var at = At( tagged, renderer );
		// A footfall is one step made of two layers, so the surface layer rides the body sample rather than
		// playing on its own.
		if ( PlayBody( tagged, renderer, at ) is { Length: > 0 } body && DeadlockFootsteps.IsFootfall( tagged.Tag ) )
			DeadlockFootsteps.Play( tagged.Tag, body, renderer, at );
	}

	/// <summary>
	/// The body layer: the event a unit's table names for the clip's tag. A model with no table, a tag its table
	/// does not name, an empty entry, or an event the mounted sound events do not play is named in one log line and
	/// plays nothing rather than silently. Returns the event it played, or null.
	/// </summary>
	private static string PlayBody( TaggedSoundEvent tagged, SkinnedModelRenderer renderer, Vector3 at )
	{
		var model = renderer.Model;
		var table = TableFor( model );
		if ( table is null )
		{
			Drop( model, tagged.Tag, "the game ships no tagged sound table for this model" );
			return null;
		}

		if ( !tables.TryGetValue( table, out var entries ) || !entries.TryGetValue( tagged.Tag, out var eventName ) )
		{
			Drop( model, tagged.Tag, $"{table}_anim_sounds does not name it" );
			return null;
		}

		if ( string.IsNullOrWhiteSpace( eventName ) )
		{
			Drop( model, tagged.Tag, $"{table}_anim_sounds names an empty sound event for it" );
			return null;
		}

		// The table names an event the game itself may not ship; a table entry pointing at nothing is named once
		// rather than left as a footfall with no sound.
		if ( DeadlockMapAudio.PlayEvent( eventName, renderer.GameObject, at, report: false ) is null )
		{
			Drop( model, tagged.Tag, $"{table}_anim_sounds names '{eventName}', which the mounted sound events do not play" );
			return null;
		}

		return eventName;
	}

	/// <summary>
	/// The table a model's clips resolve their tags through, or null when the game ships none for it.
	/// </summary>
	internal static string TableFor( Model model )
	{
		var path = Normalize( model?.Name );
		if ( path.Length == 0 )
			return null;

		if ( models.TryGetValue( path, out var mapped ) )
			return mapped;

		// The unit tables are named after the unit, and the model folder usually says which one it is:
		// models/props_endgame/t3_watcher/t3_watcher_amber.vmdl is watcher_amber_anim_sounds. The longest name wins,
		// so a shambler takes the shambler's table rather than the summomer's.
		var leaf = path[(path.LastIndexOf( '/' ) + 1)..];
		string matched = null;
		foreach ( var candidate in tables.Keys )
		{
			if ( leaf != candidate && !leaf.EndsWith( "_" + candidate, StringComparison.Ordinal ) &&
				!leaf.StartsWith( candidate + "_", StringComparison.Ordinal ) )
				continue;

			if ( matched is null || candidate.Length > matched.Length )
				matched = candidate;
		}

		if ( matched is null )
			return null;

		models[path] = matched;
		return matched;
	}

	// The animation event names an attachment only for the one position type that carries a name; every other
	// type sits at the body, which for a mounted character is the renderer's own transform.
	private static Vector3 At( TaggedSoundEvent tagged, SkinnedModelRenderer renderer )
		=> tagged.Position == SoundEvent.PositionType.EntityAttachment && !string.IsNullOrEmpty( tagged.AttachmentName ) &&
			renderer.GetAttachment( tagged.AttachmentName ) is { } point
				? point.Position
				: renderer.WorldTransform.Position;

	private static string Normalize( string path )
	{
		if ( string.IsNullOrEmpty( path ) )
			return string.Empty;

		path = path.Replace( '\\', '/' ).ToLowerInvariant();
		// A mounted model carries the mount's prefix (mount://citadel/models/...); tables are keyed on the path the
		// game itself uses.
		if ( path.IndexOf( "models/", StringComparison.Ordinal ) is var models and > 0 )
			path = path[models..];
		return path.EndsWith( ".vmdl", StringComparison.Ordinal ) ? path[..^".vmdl".Length] : path;
	}

	private static void Drop( Model model, string tag, string reason )
	{
		var modelName = model?.Name ?? "an unbound model";
		if ( reported.Add( $"{modelName}|{tag}" ) )
			Log.Warning( $"Deadlock audio: animation tag '{tag}' on {modelName} is dropped: {reason}." );
	}
}
