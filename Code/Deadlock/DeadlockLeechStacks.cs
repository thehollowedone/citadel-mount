using System;
using System.Linq;

namespace Deadlock;

/// <summary>
/// The leech stacks the Nurse carries. ability_nurse_leech_therapy pays RegenPerLeechPickup (0.6) of health a second
/// and FireRatePerLeechPickup (5) percent of fire rate for each one, up to MaxLeechBonusStacks (10, 18 once its third
/// tier has been bought), SpiritPowerPerLeechStack (0, then 4 at its second tier) of spirit, and costs her
/// StacksLostOnDeathPercent (25) of them on a death. Its own register of the same stacks,
/// modifier_nurse_leech_therapy_stack_bonus, is MODIFIER_ATTRIBUTE_PERMANENT and names no particle.
/// <para>
/// StacksLostOnDeathPercent (25) is the rule, not the entry's other death key: LeechStacksKeptOnDeathPercent (50)
/// contradicts the ability's own text, which takes 25% of the stacks on death, and is 50 either way against the
/// game's table of 1 lost at 1-5 stacks and 4 at 14-18 (a quarter, floored).
/// </para>
/// </summary>
[Hide]
public sealed partial class DeadlockLeechStacks : Component
{
	// The slot the stacks belong to, by the key scripts/abilities.vdata gives it.
	private const string AbilityKey = "ability_nurse_leech_therapy";

	// The fire rate rides the hero's weapon buffs, refreshed every update the stacks stand.
	private const string BuffName = "nurse.leech";

	public DeadlockHero Owner { get; set; }

	[Sync( SyncFlags.FromHost )] public int Stacks { get; private set; }

	/// <summary>Health a second one stack pays (RegenPerLeechPickup).</summary>
	public float Regen { get; set; }

	/// <summary>Fire rate a stack adds, in percent (FireRatePerLeechPickup).</summary>
	public float FireRate { get; set; }

	/// <summary>The most she can hold at once (MaxLeechBonusStacks).</summary>
	public int Cap { get; set; } = 10;

	/// <summary>The share of the stacks a death costs (StacksLostOnDeathPercent).</summary>
	public float LostOnDeath { get; set; } = 25f;

	/// <summary>Spirit a stack adds, at the rank the slot is trained to (SpiritPowerPerLeechStack).</summary>
	public float SpiritPerStack { get; private set; }

	/// <summary>The spirit the stacks add: what the hero's TechPower reads.</summary>
	public float SpiritPower => Stacks * SpiritPerStack;

	private bool wasDown;
	private int spiritRank = -1;

	/// <summary>The stacks a hero carries, or zero, for the readers that ride them.</summary>
	public static int Count( DeadlockHero hero )
		=> hero.IsValid() && hero.GameObject.IsValid() ? hero.GameObject.GetComponent<DeadlockLeechStacks>()?.Stacks ?? 0 : 0;

	/// <summary>The spirit a pawn's leech stacks add, or zero.</summary>
	public static float Spirit( GameObject pawn )
		=> pawn.IsValid() ? pawn.GetComponent<DeadlockLeechStacks>()?.SpiritPower ?? 0f : 0f;

	/// <summary>The stacks this hero carries, made on the first leech she picks up.</summary>
	internal static DeadlockLeechStacks On( DeadlockHero hero, float regen, float fireRate, int cap, float lostOnDeath )
	{
		if ( !hero.IsValid() || !hero.GameObject.IsValid() ) return null;

		var stacks = hero.GameObject.GetComponent<DeadlockLeechStacks>();
		if ( stacks is null )
		{
			if ( !Networking.IsHost ) return null;
			stacks = hero.GameObject.Components.Create<DeadlockLeechStacks>();
			stacks.Owner = hero;
		}

		stacks.Regen = regen;
		stacks.FireRate = fireRate;
		stacks.Cap = Math.Max( 1, cap );
		stacks.LostOnDeath = lostOnDeath;
		return stacks;
	}

	/// <summary>One leech picked up, up to the cap.</summary>
	internal void Gain( int count )
	{
		if ( !Networking.IsHost || count <= 0 ) return;
		Stacks = Math.Clamp( Stacks + count, 0, Math.Max( 1, Cap ) );
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || !Owner.IsValid() ) return;

		ReadSpirit();

		if ( Owner.KnockedOut != wasDown )
		{
			wasDown = Owner.KnockedOut;
			if ( wasDown && Stacks > 0 )
				Stacks -= (int)MathF.Floor( Stacks * Math.Clamp( LostOnDeath, 0f, 100f ) * .01f );
		}

		if ( Stacks <= 0 )
		{
			Owner.RemoveWeaponBuff( BuffName );
			return;
		}

		if ( !Owner.KnockedOut )
			Owner.Heal( Regen * Stacks * Time.Delta );
		Owner.AddWeaponBuff( BuffName, .25f, fireRate: FireRate * Stacks );
	}

	// SpiritPowerPerLeechStack's value moves with the slot's rank, so it is re-read when the rank does.
	private void ReadSpirit()
	{
		var slot = Owner.Data?.Signatures?.FirstOrDefault( s => s is not null && s.Key == AbilityKey );
		if ( slot is null )
		{
			spiritRank = -1;
			SpiritPerStack = 0f;
			return;
		}

		var rank = Owner.SignatureLevel( Owner.SlotIndexOf( slot ) );
		if ( rank == spiritRank ) return;
		spiritRank = rank;
		SpiritPerStack = slot.Upgraded( "SpiritPowerPerLeechStack",
			DeadlockHeroData.AbilityProperty( slot.Data, "SpiritPowerPerLeechStack", 0f ), rank );
	}
}
