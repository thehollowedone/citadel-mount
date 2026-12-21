using System;

namespace Deadlock;

/// <summary>
/// One hit or death of a mount body, published the way the engine's own damageables publish it, so a listener written
/// for a player or an NPC answers a hero, a structure or a critter without knowing the mount exists. The order is the
/// engine's: a hit is announced before it lands and may be changed or cancelled, lands, is announced again settled,
/// and a death is announced before it commits and again after.
/// </summary>
internal static class DeadlockDamage
{
	/// <summary>
	/// The hit as it arrives, before it lands. Listeners may lower <c>AcceptedDamage</c>, re-aim the instigator, or
	/// cancel the hit; the caller reads all three off the returned event and does nothing else with the incoming info.
	/// A hit the body refuses anyway - a shield, a reform, a pool past its end - is published already cancelled, the
	/// way a blocked hit on a player is, so a listener still sees it.
	/// </summary>
	internal static Component.IDamageable.DamageEvent Damaging( GameObject victim, DamageInfo hit, float accepted,
		bool cancelled = false )
	{
		var published = new Component.IDamageable.DamageEvent
		{
			Victim = victim,
			DamageInfo = hit,
			Instigator = hit?.Attacker,
			AcceptedDamage = accepted,
			Cancelled = cancelled
		};

		victim?.Scene?.RunEvent( (Component.IDamageable.IEvents x) => x.OnDamaging( published ) );
		return published;
	}

	/// <summary>The hit as it landed: what the body lost after its own mitigation, and who gets the credit.</summary>
	internal static void Damaged( GameObject victim, DamageInfo hit, GameObject instigator, float accepted )
	{
		var published = new Component.IDamageable.DamageEvent
		{
			Victim = victim,
			DamageInfo = hit,
			Instigator = instigator,
			AcceptedDamage = accepted
		};

		victim?.Scene?.RunEvent( (Component.IDamageable.IEvents x) => x.OnDamaged( published ) );
	}

	/// <summary>
	/// A death about to commit. The caller restores at least one health when the event comes back cancelled, and
	/// leaves no corpse when <c>CreateRagdoll</c> was cleared.
	/// </summary>
	internal static Component.IDamageable.DyingEvent Dying( GameObject victim, DamageInfo hit, GameObject instigator )
	{
		var published = new Component.IDamageable.DyingEvent
		{
			Victim = victim,
			DamageInfo = hit,
			Instigator = instigator,
			CreateRagdoll = true
		};

		victim?.Scene?.RunEvent( (Component.IDamageable.IEvents x) => x.OnDying( published ) );
		return published;
	}

	/// <summary>A committed death, with the corpse it left or null when it left none.</summary>
	internal static void Died( GameObject victim, DamageInfo hit, GameObject instigator, GameObject ragdoll )
	{
		var published = new Component.IDamageable.DeathEvent
		{
			Victim = victim,
			DamageInfo = hit,
			Instigator = instigator,
			Ragdoll = ragdoll
		};

		victim?.Scene?.RunEvent( (Component.IDamageable.IEvents x) => x.OnDied( published ) );
	}

	/// <summary>
	/// The damage family on the stock vocabulary a listener already reads: <c>bullet</c> for weapon fire, <c>melee</c>
	/// for a strike, <c>explosion</c> for a blast, <c>fire</c> and <c>burn</c> for burning, and <c>head</c> for a hit
	/// on a head box. The mount's own tags - <c>spirit</c>, <c>ability</c>, <c>status</c>, <c>heavy</c> - are the
	/// families' riders and stay as they are.
	/// </summary>
	internal static void Tag( DamageInfo hit, string family )
	{
		if ( hit is null || string.IsNullOrWhiteSpace( family ) )
			return;

		hit.Tags.Add( family );
		if ( family == "fire" )
			hit.Tags.Add( "burn" );
	}
}
