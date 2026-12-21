using System;
using System.Collections.Generic;
using Sandbox.Internal;

namespace Deadlock;

/// <summary>
/// The marks a round leaves where it lands: the game's own decal group for that surface, painted with the sheet cell
/// the group names. The engine's decal projects it onto whatever surface it covers, sized and timed by the numbers the
/// sheet carries (<c>decalScale</c> with its variation, <c>decalStartFadeTime</c> then <c>decalFadeDuration</c>), and
/// the count is capped so a long fight retires its oldest marks instead of piling up thousands.
/// </summary>
public static class DeadlockDecals
{
	/// <summary>
	/// How many marks the scene keeps. A group holds 20 seconds before a 5 second fade, so one shooter at ten rounds a
	/// second keeps 250 alive by itself; this covers that and lets a crowd's oldest marks go first rather than
	/// growing without bound.
	/// </summary>
	private const int MaxMarks = 256;

	/// <summary>
	/// The game's group for blood: <c>scripts/surfaceproperties_impact_effects.txt</c> gives the flesh and npc_trooper
	/// surfaces this group and a blood spray, so a mark in it is what another addon's own blood would double.
	/// </summary>
	public const string BloodGroup = "Blood";

	private static readonly List<Decal> marks = new();
	private static readonly Random random = new();

	/// <summary>
	/// Stamps a decal group where a hit landed, standing out of the surface along <paramref name="normal"/>. A group
	/// the game doesn't ship, or a name the game leaves empty, leaves nothing behind.
	/// </summary>
	public static void Stamp( string groupName, Vector3 point, Vector3 normal, Scene scene = null )
	{
		if ( string.IsNullOrWhiteSpace( groupName ) || normal.LengthSquared < .5f )
			return;

		// A presentation switch that suppresses the blood layer takes its marks with it.
		if ( groupName == BloodGroup && !DeadlockPresentation.AllowsBlood( scene ?? Game.ActiveScene ) )
			return;

		var option = DeadlockDecalCatalog.Load()?.Get( groupName )?.Pick( random );
		if ( option?.Definition is not { IsValid: true } definition )
			return;

		marks.RemoveAll( mark => !mark.IsValid() );
		if ( marks.Count >= MaxMarks )
		{
			if ( marks[0].IsValid() )
				marks[0].GameObject.Destroy();
			marks.RemoveAt( 0 );
		}

		var scale = option.Scale * (1f + ((float)random.NextDouble() * 2f - 1f) * option.Variation);
		var mark = new GameObject( true, "Impact decal" );
		mark.NetworkMode = NetworkMode.Never;
		mark.WorldPosition = point;
		mark.WorldRotation = Facing( normal );

		var decal = mark.Components.Create<Decal>();
		decal.Decals = [definition];
		decal.SheetSequence = true;
		decal.SequenceId = option.SequenceId;
		decal.Size = new Vector2( scale, scale );
		decal.Depth = scale;
		decal.Transient = true;
		// A group whose art has an up keeps it; a splatter takes the roll the component picks for itself.
		if ( option.GravityAligned )
			decal.Rotation = 0f;
		marks.Add( decal );

		mark.Components.Create<DeadlockDecalMark>().Setup( decal, option );
	}

	/// <summary>
	/// A decal's placement on a surface. The engine projects the decal along the transform's forward axis scaled to
	/// its depth, so forward goes into the surface and the transform's up becomes the texture's up. A floor or a
	/// ceiling has no up to stand on, so it takes the forward axis instead.
	/// </summary>
	private static Rotation Facing( Vector3 normal )
	{
		var up = MathF.Abs( Vector3.Dot( normal, Vector3.Up ) ) > .99f ? Vector3.Forward : Vector3.Up;
		return Rotation.LookAt( -normal.Normal, up );
	}
}

/// <summary>
/// Holds one stamped decal for as long as its sheet says: full for <c>decalStartFadeTime</c>, fading over
/// <c>decalFadeDuration</c>, then retired. The component's own lifetime is left unset, so this is the one clock.
/// </summary>
public sealed partial class DeadlockDecalMark : Component
{
	private Decal decal;
	private float fadeAt, fadeTime, age;

	internal void Setup( Decal target, DeadlockDecalOption option )
	{
		decal = target;
		fadeAt = option.StartFadeTime;
		fadeTime = option.FadeDuration;
	}

	protected override void OnUpdate()
	{
		if ( !decal.IsValid() )
		{
			GameObject.Destroy();
			return;
		}

		age += Time.Delta;
		var faded = fadeTime > 0 ? (age - fadeAt) / fadeTime : age >= fadeAt ? 1f : 0f;
		if ( faded >= 1f )
		{
			GameObject.Destroy();
			return;
		}

		if ( faded > 0f )
			decal.ColorTint = new Color( 1f, 1f, 1f, 1f - faded );
	}
}

// The standalone package build needs the update marker spelled out; the s&box compiler inserts it itself.
public sealed partial class DeadlockDecalMark : IUpdateSubscriber { }
