using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Deadlock;

/// <summary>
/// The decal groups the game stamps, read from <c>scripts/decalgroups.vdata</c> and served as
/// <c>mount://citadel/decals/groups</c>: every group with the sheet cells it paints, so anything that names a group —
/// a weapon's <c>m_strDecal</c> per surface — gets the game's own mark. <see cref="DeadlockDecals"/> stamps them.
/// </summary>
public sealed class DeadlockDecalCatalog : GameResource
{
	/// <summary>
	/// The groups by name (<c>Impact.Concrete</c>, <c>Blood</c>, <c>Scorch</c>...), each with its weighted options.
	/// </summary>
	[Hide, JsonIgnore]
	public IReadOnlyDictionary<string, DeadlockDecalGroup> Groups { get; set; } = new Dictionary<string, DeadlockDecalGroup>();

	/// <summary>
	/// The group a name refers to, or null when the game ships none by that name.
	/// </summary>
	public DeadlockDecalGroup Get( string name )
		=> name is not null && Groups.TryGetValue( name, out var group ) ? group : null;

	/// <summary>
	/// The mounted catalog, or null when the Deadlock mount isn't loaded.
	/// </summary>
	public static DeadlockDecalCatalog Load()
		=> GameResource.Load<DeadlockDecalCatalog>( DeadlockMounts.Path( "decals/groups" ) );
}

/// <summary>
/// One decal group: the cells a hit picks between, each weighted by the group's <c>m_flProbability</c>.
/// </summary>
public sealed class DeadlockDecalGroup
{
	public DeadlockDecalOption[] Options { get; init; } = [];

	/// <summary>
	/// The option a hit paints: a weighted pick, or null when the group has none it can paint.
	/// </summary>
	public DeadlockDecalOption Pick( Random random )
	{
		if ( Options is not { Length: > 0 } )
			return null;

		var total = 0f;
		DeadlockDecalOption last = null;
		foreach ( var option in Options )
		{
			if ( option.Weight <= 0 )
				continue;

			total += option.Weight;
			last = option;
		}

		if ( last is null )
			return null;

		var roll = (float)random.NextDouble() * total;
		foreach ( var option in Options )
		{
			if ( option.Weight <= 0 )
				continue;

			if ( roll < option.Weight )
				return option;

			roll -= option.Weight;
		}

		// Rounding can leave the roll a hair past the last weight.
		return last;
	}
}

/// <summary>
/// One cell of a decal group: the sheet it paints, which sequence in that sheet it is, and the size and lifetime the
/// sheet gives that sequence (<c>decalScale</c>, <c>decalScaleVariation</c>, <c>decalStartFadeTime</c>,
/// <c>decalFadeDuration</c>).
/// </summary>
public sealed class DeadlockDecalOption
{
	/// <summary>
	/// The decal the engine draws: the group material's colour sheet, whose alpha masks the mark. The material's
	/// normal map is the game's flat default, so the mark takes the surface's own normals instead.
	/// </summary>
	public DecalDefinition Definition { get; init; }

	/// <summary>
	/// The sequence's position in the sheet, as the texture keeps its sequences.
	/// </summary>
	public uint SequenceId { get; init; }

	/// <summary>The decal's width and height in world units.</summary>
	public float Scale { get; init; }

	/// <summary>How far either way the scale may vary, as a fraction of it.</summary>
	public float Variation { get; init; }

	/// <summary>How long the decal holds before it starts to fade, in seconds.</summary>
	public float StartFadeTime { get; init; }

	/// <summary>How long the fade takes, in seconds.</summary>
	public float FadeDuration { get; init; }

	/// <summary>The group's <c>m_flProbability</c> against its siblings.</summary>
	public float Weight { get; init; } = 1f;

	/// <summary>
	/// Whether the decal's up stays with gravity, so art meant to stand upright (a chip in a wall) reads upright;
	/// a splatter turns it off and takes any roll.
	/// </summary>
	public bool GravityAligned { get; init; } = true;
}
