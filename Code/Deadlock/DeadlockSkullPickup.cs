using System;
using System.Linq;

namespace Deadlock;

/// <summary>
/// A part a death leaves where the Jar of the Dead's caster killed it, whatever landed the kill:
/// ability_necro_hauntingskull's own resource pickup. Its entry names
/// the drop counts by what died (PickupsPerDeath 1, PickupsPerNeutralTrooperDeath 3, PickupsPerHeroDeath 5,
/// PickupsPerBossDeath 5), the pool they pay into (ResourcePerPickup 10 of ResourceCost 120), the radius the caster
/// collects one from (ResourceRadius 40m) and the health a collection is worth (HealPerPickup, 0 until its first
/// tier pays 5). The entry names no model for the part, so it wears the skull the ability itself names
/// (m_SkullModel), and plays the receipt particle it names (m_ResourceGainedParticle, m_HeroResourceGainedParticle).
/// </summary>
[Hide]
public sealed partial class DeadlockSkullPickup : Component
{
	public DeadlockHero Owner { get; set; }

	/// <summary>What collecting it pays: the entry's ResourcePerPickup at the rank the slot is trained to.</summary>
	public float Parts { get; set; }

	/// <summary>Health collecting it restores (HealPerPickup, with the spirit its first tier adds).</summary>
	public float Heal { get; set; }

	/// <summary>The pool's size (ResourceCost), carried so the pool is right even if the part lands first.</summary>
	public float Cap { get; set; }

	/// <summary>How close the caster must come to collect it (ResourceRadius).</summary>
	public float CollectRadius { get; set; } = 40f * DeadlockHeroData.UnitsPerMeter;

	/// <summary>What the collection looks like where the part stood and on the caster.</summary>
	public string GainedParticle { get; set; }
	public string CasterParticle { get; set; }

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost ) return;
		// The entry names no life for a part, only the skulls' SkullLifetime, so it stands until it is collected. A
		// knockout leaves it standing for the respawn.
		if ( !Owner.IsValid() || Owner.KnockedOut ) return;
		if ( Owner.WorldPosition.DistanceSquared( WorldPosition ) > CollectRadius * CollectRadius ) return;
		Collect();
	}

	private void Collect()
	{
		if ( DeadlockSkullParts.On( Owner ) is { } pool )
			pool.Gain( Parts, Cap );
		if ( Heal > 0f )
			Owner.Heal( Heal );
		if ( GainedParticle is { Length: > 0 } )
			Owner.PlayEffect( GainedParticle, WorldPosition, Rotation.Identity, false );
		if ( CasterParticle is { Length: > 0 } )
			Owner.PlayEffect( CasterParticle, Owner.WorldPosition + Vector3.Up * 32f, Rotation.Identity, false );
		GameObject.Destroy();
	}

	/// <summary>
	/// Drops what a death leaves at the body that died. Every body the caster's Jar of the Dead can be paid for
	/// reports its own death (a hero's health intake, <see cref="DeadlockHero.ReportKill"/> for the rest), so this
	/// is the one road a part takes and the count reads the body's class while it is still in the scene.
	/// </summary>
	internal static void Drop( DeadlockHero caster, GameObject victim )
	{
		if ( !Networking.IsHost || !caster.IsValid() || !victim.IsValid() ) return;
		// The parts are the mount's own shreds of the dead; an addon that owns what a death leaves keeps them.
		if ( !DeadlockPresentation.AllowsRemains( caster.Scene ) ) return;

		var slot = caster.Data?.Signatures?.FirstOrDefault( s => s is not null && s.Key == DeadlockSkullParts.JarKey );
		if ( slot is null || !caster.SignatureTrained( caster.SlotIndexOf( slot ) ) ) return;

		var count = (int)MathF.Round( Pickups( slot, victim ) );
		if ( count <= 0 ) return;

		var rank = Math.Max( 1, caster.SignatureLevel( caster.SlotIndexOf( slot ) ) );
		var at = victim.WorldPosition + Vector3.Up * 24f;
		var bodyModel = slot.Data?.GetStringProperty( "m_SkullModel" );
		var scale = slot.Data?.GetFloatProperty( "m_flSkullScale", 1f ) ?? 1f;
		var parts = Ranked( slot, rank, "ResourcePerPickup", 10f );
		var cap = Ranked( slot, rank, "ResourceCost", 120f );
		var heal = Ranked( slot, rank, "HealPerPickup" ) + caster.TechPower *
			slot.UpgradedScale( "HealPerPickup", DeadlockHeroData.StatScale( slot.Data, "HealPerPickup" ), rank );
		var radius = Ranked( slot, rank, "ResourceRadius", 40f * DeadlockHeroData.UnitsPerMeter );
		var gained = slot.Data?.GetStringProperty( "m_ResourceGainedParticle" );
		var onCaster = slot.Data?.GetStringProperty( "m_HeroResourceGainedParticle" );

		for ( var i = 0; i < count; i++ )
		{
			var part = new GameObject( true, "Skull Part" );
			part.WorldPosition = at;
			if ( !string.IsNullOrWhiteSpace( bodyModel ) )
			{
				var renderer = part.Components.Create<ModelRenderer>();
				renderer.Model = Sandbox.Model.Load( DeadlockMounts.Path( bodyModel ) );
				if ( scale > 0f ) renderer.WorldScale = Vector3.One * scale;
			}

			var pickup = part.Components.Create<DeadlockSkullPickup>();
			pickup.Owner = caster;
			pickup.Parts = parts;
			pickup.Heal = heal;
			pickup.Cap = cap;
			pickup.CollectRadius = radius;
			pickup.GainedParticle = gained;
			pickup.CasterParticle = onCaster;
		}
	}

	/// <summary>
	/// How many a death leaves, as the entry divides the classes: a hero pays PickupsPerHeroDeath (5), a pit boss
	/// PickupsPerBossDeath (5), a neutral trooper - the camp's own unit, npc_units' neutral_trooper_* - pays
	/// PickupsPerNeutralTrooperDeath (3) and anything else PickupsPerDeath (1). The four divide a death rather than
	/// stacking on it.
	/// </summary>
	private static float Pickups( DeadlockHeroData.Slot slot, GameObject victim )
	{
		if ( victim.GetComponentInParent<DeadlockHero>() is not null )
			return Number( slot, "PickupsPerHeroDeath", 5f );
		if ( victim.GetComponentInParent<DeadlockMidboss>() is not null ||
			victim.GetComponentInParent<DeadlockPracticeTarget>() is { Midboss: not null } )
			return Number( slot, "PickupsPerBossDeath", 5f );
		if ( victim.GetComponentInParent<MountedPlantNpc>() is not null )
			return Number( slot, "PickupsPerNeutralTrooperDeath", 3f );
		return Number( slot, "PickupsPerDeath", 1f );
	}

	private static float Number( DeadlockHeroData.Slot slot, string name, float fallback )
		=> DeadlockHeroData.AbilityProperty( slot.Data, name, fallback );

	private static float Ranked( DeadlockHeroData.Slot slot, int rank, string name, float fallback = 0f )
		=> slot.Upgraded( name, Number( slot, name, fallback ), rank );
}
