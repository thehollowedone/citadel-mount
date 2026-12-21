using System;

namespace Deadlock;

public sealed partial class DeadlockHero
{
	// Haze's smoke bomb and Veil Walker's veil both grant stealth this way: invisible for the ability's own duration,
	// seen out to SpottedRadius, fading in over InvisFadeToDuration and revealed for RevealOnDamageDuration by a hit.
	private float stealthUntil, stealthFadingUntil, stealthRevealUntil, stealthSpottedUntil;
	private float stealthSpottedRadius, stealthRevealDuration, stealthSpottedDuration;
	private DeadlockParticleEffect stealthEffect;

	// The move speed the invisibility carries, as its own grant so the hero's run reads it like any other buff.
	private const string StealthMoveBuff = "stealth";

	/// <summary>Whether the hero is invisible right now (a smoke bomb or a veil).</summary>
	public bool Stealthed => Time.Now < stealthUntil;

	/// <summary>Seconds of invisibility left, for the HUD's own indication.</summary>
	public float StealthRemaining => Stealthed ? stealthUntil - Time.Now : 0f;

	/// <summary>
	/// Turns the hero invisible for <paramref name="duration"/> seconds. Enemy senses lose it everywhere but inside
	/// <paramref name="spottedRadius"/> (the VData's SpottedRadius), a hit finds it again for
	/// <paramref name="revealDuration"/> (RevealOnDamageDuration, the smoke bomb's does not break on damage), an
	/// observer that came inside the radius keeps it in sight for <paramref name="revealOnSpottedDuration"/>
	/// (RevealOnSpottedDuration) after it leaves, and the first <paramref name="fade"/> seconds are the game's fade to
	/// invisible, when it can still be picked out. <paramref name="moveSpeed"/> is InvisMoveSpeedMod, the run the
	/// invisibility adds while it holds (6 m/s on a Veil Walker at its own tier 2).
	/// </summary>
	internal void BeginStealth( float duration, float spottedRadius, float fade, float revealDuration,
		float revealOnSpottedDuration, float moveSpeed, string particle )
	{
		if ( !Networking.IsHost || !Active || !float.IsFinite( duration ) || duration <= 0f ) return;

		stealthUntil = Time.Now + duration;
		stealthFadingUntil = Time.Now + MathF.Max( 0f, fade );
		stealthSpottedRadius = MathF.Max( 0f, spottedRadius );
		stealthRevealDuration = MathF.Max( 0f, revealDuration );
		stealthSpottedDuration = MathF.Max( 0f, revealOnSpottedDuration );
		stealthSpottedUntil = 0f;
		if ( float.IsFinite( moveSpeed ) && moveSpeed > 0f )
			AddMoveBuff( StealthMoveBuff, duration, moveSpeed, 0f );
		else
			RemoveMoveBuff( StealthMoveBuff );

		StopEffect( ref stealthEffect );
		// The model's "smoke" set is the head and the head smoke drawn see-through, which is the state itself.
		SetBodyVariant( "smoke" );
		if ( !string.IsNullOrWhiteSpace( particle ) )
			stealthEffect = PlayEffect( particle, WorldPosition, WorldRotation, true );
	}

	internal void EndStealth()
	{
		stealthUntil = stealthFadingUntil = stealthRevealUntil = stealthSpottedUntil = 0f;
		stealthSpottedRadius = 0f;
		RemoveMoveBuff( StealthMoveBuff );

		SetBodyVariant( "" );
		StopEffect( ref stealthEffect );
	}

	/// <summary>A hit taken while invisible finds the hero again, for the ability's RevealOnDamageDuration.</summary>
	private void RevealOnDamage()
	{
		if ( !Stealthed || stealthRevealDuration <= 0f ) return;
		stealthRevealUntil = Time.Now + stealthRevealDuration;
	}

	/// <summary>
	/// Whether <paramref name="observer"/> can pick the hero out: everything sees it while it is visible, inside the
	/// fade, inside the spotted radius, or for as long as a hit has it revealed.
	/// </summary>
	internal bool SpottedBy( GameObject observer )
	{
		if ( !Stealthed ) return true;
		if ( Time.Now < stealthFadingUntil || Time.Now < stealthRevealUntil ) return true;
		// A body an observer has already found stays found for RevealOnSpottedDuration after it leaves the radius.
		if ( Time.Now < stealthSpottedUntil ) return true;
		if ( !observer.IsValid() ) return false;
		if ( observer.WorldPosition.DistanceSquared( WorldPosition ) > stealthSpottedRadius * stealthSpottedRadius ) return false;
		stealthSpottedUntil = Time.Now + stealthSpottedDuration;
		return true;
	}

	private void TickStealth()
	{
		if ( stealthUntil != 0f && Time.Now >= stealthUntil ) EndStealth();
	}

	/// <summary>
	/// Whether the world's sight loses track of a pawn: hidden in a vent's steam, or a hero inside its stealth's
	/// spotted radius. Every NPC brain asks this before it picks or keeps a target.
	/// </summary>
	internal static bool HiddenFrom( GameObject pawn, GameObject observer )
	{
		if ( !pawn.IsValid() ) return false;
		if ( DeadlockVents.HiddenFrom( pawn, observer ) ) return true;
		return pawn.GetComponentInParent<DeadlockHero>() is { } hero && !hero.SpottedBy( observer );
	}
}
