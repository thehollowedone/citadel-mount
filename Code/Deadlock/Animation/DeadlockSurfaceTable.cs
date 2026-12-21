using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Deadlock;

/// <summary>
/// The game's per-surface response, read from its own scripts and served as <c>mount://citadel/surfaces/table</c>:
/// what a footstep on a surface sounds like and what a bullet on it leaves. <c>surfaceproperties_game.txt</c> names
/// the sound-stack material a surface stands on, and the footstep event's <c>vsnd_files_footstep_&lt;material&gt;</c>
/// ships that material's samples; <c>surfaceproperties_impact_effects.txt</c> names the effect and the decal group a
/// bullet on the surface leaves. Both are keyed by surface property name.
/// </summary>
public sealed class DeadlockSurfaceTable : GameResource
{
	/// <summary>Each surface property's response, by the name a hit or a step reports.</summary>
	[Hide, JsonIgnore]
	public IReadOnlyDictionary<string, DeadlockSurface> Surfaces { get; set; } = new Dictionary<string, DeadlockSurface>();

	/// <summary>
	/// What a surface gives a hit or a step. A surface the game does not name takes its <c>default</c> entry, which
	/// is the response the game authors for any surface without one; null when the game names no default either.
	/// </summary>
	public DeadlockSurface Get( string name )
	{
		if ( name is { Length: > 0 } && Surfaces.TryGetValue( name, out var surface ) )
			return surface;

		return Surfaces.TryGetValue( "default", out var fallback ) ? fallback : null;
	}

	/// <summary>The mounted table, or null when the Deadlock mount isn't loaded.</summary>
	public static DeadlockSurfaceTable Load()
		=> GameResource.Load<DeadlockSurfaceTable>( DeadlockMounts.Path( "surfaces/table" ) );
}

/// <summary>
/// One surface's response: the material its footsteps are sampled from, at that material's own level, and the effect
/// and decal group a bullet on it leaves. A surface whose material ships no samples is silent rather than given
/// another material's.
/// </summary>
public sealed class DeadlockSurface
{
	/// <summary>The surface property name this response belongs to.</summary>
	public string Name { get; init; } = "";

	/// <summary>The sound-stack material the surface stands on (<c>soundstackmaterial</c>), inherited when it names none.</summary>
	public string Material { get; init; } = "";

	/// <summary>The material's footstep samples, as mounted sound paths; empty when the game ships none for it.</summary>
	public string[] Footsteps { get; init; } = [];

	/// <summary>The material's level in the footstep event's stack, in decibels.</summary>
	public float FootstepDb { get; init; }

	/// <summary>The particle a bullet on this surface spawns (<c>effect</c>).</summary>
	public string ImpactEffect { get; init; }

	/// <summary>The decal group a bullet on this surface marks (<c>impactDecalName</c>).</summary>
	public string ImpactDecal { get; init; }
}
