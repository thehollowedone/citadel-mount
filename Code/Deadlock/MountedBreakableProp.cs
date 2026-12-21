using System;
using System.Collections.Generic;
using System.Linq;

namespace Deadlock;

/// <summary>
/// One pickup a breakable's deck holds: the entry's own name, what its draw is worth against the others, and the
/// modifier values the pickup pays - the stats its entry names and what its modifier makes each of them.
/// </summary>
public sealed class DeadlockPowerupLoot
{
	[Property] public string Pickup { get; set; }
	[Property] public float Weight { get; set; }
	[Property] public string[] Stats { get; set; } = [];
	[Property] public float[] Amounts { get; set; } = [];
	[Property] public string GainedSound { get; set; }

	/// <summary>Whether the entry said what taking it pays; a pickup that names no stat can be dealt but pays nothing.</summary>
	internal bool Pays => Stats.Length > 0 && Stats.Length == Amounts.Length;
}

/// <summary>One band of a breakable's powerup deck: the match minute it opens at and the pickups it deals from.</summary>
public sealed class DeadlockPowerupDeck
{
	[Property] public int Minute { get; set; }
	[Property] public DeadlockPowerupLoot[] Pickups { get; set; } = [];
}

/// <summary>
/// What the entry that names a breakable prop's model says about it: the cue and the effect each kind of hit plays,
/// the channels it takes damage from, the speed its pieces leave at and the cue that plays when it appears.
/// </summary>
[Hide]
public sealed partial class MountedBreakableProp : Component
{
	/// <summary>m_sBreakSound: the game's own break cue, over the surface's generic one.</summary>
	[Property] public string BreakSound { get; set; }

	/// <summary>m_sMeleeDamageSound: what a strike that lands on it is heard as.</summary>
	[Property] public string ImpactSound { get; set; }

	/// <summary>m_sOtherDamageSound: the same for a bullet or an ability. Below the break so it stays readable.</summary>
	[Property] public string OtherImpactSound { get; set; }

	/// <summary>m_sMeleeRejectSound: a strike from a channel the entry refuses.</summary>
	[Property] public string RejectSound { get; set; }

	/// <summary>m_OtherRejectSound.</summary>
	[Property] public string OtherRejectSound { get; set; }

	/// <summary>m_sSpawnSound, played when the prop appears after a break rather than with the map.</summary>
	[Property] public string SpawnSound { get; set; }

	/// <summary>m_sAmbientSound: a loop the prop hums for as long as it stands.</summary>
	[Property] public string AmbientSound { get; set; }

	[Property] public bool DamagedByBullets { get; set; } = true;
	[Property] public bool DamagedByMelee { get; set; } = true;
	[Property] public bool DamagedByAbilities { get; set; } = true;

	/// <summary>m_bDamagedBySlide: a body that runs into it breaks it.</summary>
	[Property] public bool DamagedBySlide { get; set; } = true;

	/// <summary>m_breakParticle: the effect the break throws, played in the scene so it outlives the prop.</summary>
	[Property] public string BreakParticle { get; set; }

	/// <summary>m_ambientParticle: a child effect left running for as long as the prop stands.</summary>
	[Property] public string AmbientParticle { get; set; }

	/// <summary>
	/// m_strHitSequenceName: the embedded clip a hit plays. The mount imports a breakable's own clips only when an
	/// entry names one, so the model carries the clip exactly when this is set.
	/// </summary>
	[Property] public string HitSequence { get; set; }

	/// <summary>m_bHeavyMeleeOnly: a light swing is refused.</summary>
	[Property] public bool HeavyMeleeOnly { get; set; }

	/// <summary>m_bDamagedByPlayersOnly.</summary>
	[Property] public bool PlayersOnly { get; set; }

	/// <summary>m_flBreakDebrisSpeed, units a second the pieces leave the break at.</summary>
	[Property] public float DebrisSpeed { get; set; }

	/// <summary>Whether this prop appeared after a break: the map's own props are laid down with it, silently.</summary>
	[Property] public bool AnnounceOnStart { get; set; }

	/// <summary>m_flPowerupDropChance: the percent chance a break rolls loot. The bell, the troll and the base ship 0 and never roll.</summary>
	[Property] public float DropChance { get; set; }

	/// <summary>m_mapPickupChances: what a won roll can pay, by pickup name.</summary>
	[Property] public string[] LootPickups { get; set; } = [];

	/// <summary>Their weights, in the same order: a zero-weight pickup is listed where the entry ships it but can never be drawn.</summary>
	[Property] public float[] LootWeights { get; set; } = [];

	/// <summary>
	/// m_BreakablePowerupLootParams in generic_data: the bands a winning roll deals its deck from, one per match
	/// minute they open at. citadel_breakable_item_container is the breakable whose entry carries them.
	/// </summary>
	[Property] public DeadlockPowerupDeck[] PowerupDecks { get; set; } = [];

	/// <summary>m_iLootListDeckSize: how many pickups a dealt deck holds.</summary>
	[Property] public int PowerupDeckSize { get; set; }

	/// <summary>m_sBreakRollFailSound: the cue a lost roll plays.</summary>
	[Property] public string RollFailSound { get; set; }

	/// <summary>m_breakRollFailParticle: the same, where the prop broke.</summary>
	[Property] public string RollFailParticle { get; set; }

	/// <summary>The pawn whose hit took the last of the prop's health, which the break pays.</summary>
	internal GameObject Breaker { get; private set; }

	private Prop prop;
	private DeadlockSoundVoice ambient;
	private GameObject ambientParticle;
	private SkinnedModelRenderer skin;

	protected override void OnStart()
	{
		prop = GetComponent<Prop>();
		if ( prop.IsValid() )
		{
			prop.OnPropTakeDamage += Taken;
			prop.OnPropBreak += Broke;
			prop.OnGibsCreated += Scatter;
		}

		if ( AnnounceOnStart && !string.IsNullOrEmpty( SpawnSound ) )
			DeadlockMapAudio.PlayEvent( SpawnSound, WorldPosition );

		if ( !string.IsNullOrEmpty( AmbientSound ) )
			ambient = DeadlockMapAudio.PlayEventLoop( AmbientSound, WorldPosition );

		// The cauldron's steam: a child, so it is placed with the prop and dies with it.
		if ( !Application.IsDedicatedServer && DeadlockParticleSystem.Load( AmbientParticle ) is { } standing )
		{
			ambientParticle = new GameObject( GameObject, false, "Ambient effect" );
			ambientParticle.NetworkMode = NetworkMode.Never;
			ambientParticle.Components.Create<DeadlockParticleEffect>().Particle = standing;
			ambientParticle.Enabled = true;
		}
	}

	protected override void OnDestroy()
	{
		if ( prop.IsValid() )
		{
			prop.OnPropTakeDamage -= Taken;
			prop.OnPropBreak -= Broke;
			prop.OnGibsCreated -= Scatter;
		}
		ambient?.Stop();
		if ( ambientParticle.IsValid() ) ambientParticle.Destroy();
	}

	/// <summary>
	/// The same behaviour on the prop a break respawns: the entry is not readable from gameplay code, so the baked
	/// values travel with the break. A respawned prop is one that appeared, so it announces itself.
	/// </summary>
	internal void CopyTo( MountedBreakableProp other )
	{
		if ( other is null ) return;
		other.BreakSound = BreakSound;
		other.ImpactSound = ImpactSound;
		other.OtherImpactSound = OtherImpactSound;
		other.RejectSound = RejectSound;
		other.OtherRejectSound = OtherRejectSound;
		other.SpawnSound = SpawnSound;
		other.AmbientSound = AmbientSound;
		other.DamagedByBullets = DamagedByBullets;
		other.DamagedByMelee = DamagedByMelee;
		other.DamagedByAbilities = DamagedByAbilities;
		other.DamagedBySlide = DamagedBySlide;
		other.HeavyMeleeOnly = HeavyMeleeOnly;
		other.PlayersOnly = PlayersOnly;
		other.DebrisSpeed = DebrisSpeed;
		other.AnnounceOnStart = true;
		other.DropChance = DropChance;
		other.LootPickups = LootPickups;
		other.LootWeights = LootWeights;
		other.PowerupDecks = PowerupDecks;
		other.PowerupDeckSize = PowerupDeckSize;
		other.RollFailSound = RollFailSound;
		other.RollFailParticle = RollFailParticle;
		other.BreakParticle = BreakParticle;
		other.AmbientParticle = AmbientParticle;
		other.HitSequence = HitSequence;
	}

	/// <summary>One draw from the entry's own weights, or null when every weight it ships is zero.</summary>
	internal string Draw()
	{
		float total = 0;
		foreach ( var weight in LootWeights )
			if ( weight > 0 )
				total += weight;
		if ( !(total > 0) ) return null;

		var roll = Random.Shared.NextSingle() * total;
		for ( int i = 0; i < LootPickups.Length && i < LootWeights.Length; i++ )
		{
			if ( !(LootWeights[i] > 0) ) continue;
			if ( (roll -= LootWeights[i]) < 0 ) return LootPickups[i];
		}
		return null;
	}

	/// <summary>The band a match minute deals from: the highest one the minute has reached, or null.</summary>
	internal DeadlockPowerupDeck PowerupDeckAt( int minute )
	{
		DeadlockPowerupDeck reached = null;
		foreach ( var deck in PowerupDecks )
			if ( deck is { Pickups.Length: > 0 } && deck.Minute <= minute && (reached is null || deck.Minute > reached.Minute) )
				reached = deck;
		return reached;
	}

	/// <summary>The roll's own cue where the prop broke, so a lost roll is visible rather than silent.</summary>
	internal void PlayRollFail()
	{
		DeadlockMapAudio.PlayEvent( RollFailSound, WorldPosition );
		if ( !Application.IsDedicatedServer && DeadlockParticleSystem.Load( RollFailParticle ) is { } particle )
			Deadlock.Animation.DeadlockAnimationEffect.Play( particle, new global::Transform( WorldPosition ), null );
	}

	/// <summary>
	/// The channels the entry takes damage from. The mount's hits carry their family as a tag, so a strike reads as
	/// melee, a round as bullet and a cast as ability; anything else is a body running into the prop.
	/// </summary>
	internal bool Accepts( DamageInfo hit )
	{
		if ( hit is null ) return true;
		if ( PlayersOnly && !( hit.Attacker.IsValid() && hit.Attacker.GetComponentInParent<DeadlockHero>() is not null ) )
			return false;

		if ( hit.Tags.Has( "melee" ) )
			return DamagedByMelee && ( !HeavyMeleeOnly || hit.Tags.Has( "heavy" ) );
		if ( hit.Tags.Has( "bullet" ) ) return DamagedByBullets;
		if ( hit.Tags.Has( "ability" ) || hit.Tags.Has( "explosion" ) || hit.Tags.Has( "fire" ) || hit.Tags.Has( "spirit" ) )
			return DamagedByAbilities;
		return DamagedBySlide;
	}

	// Prop subtracts the hit's damage after this callback, so a refused hit is put back rather than cancelled: the
	// prop keeps the health it had and nothing about it moves.
	private void Taken( DamageInfo hit )
	{
		if ( !prop.IsValid() || hit is null ) return;

		if ( !Accepts( hit ) )
		{
			if ( hit.Damage > 0 ) prop.Health += hit.Damage;
			DeadlockMapAudio.PlayEvent( hit.Tags.Has( "melee" ) ? RejectSound : OtherRejectSound, hit.Position );
			PlayHitSequence();
			return;
		}

		// A refused hit keeps the prop standing, so only an accepted one names the breaker the break pays.
		Breaker = hit.Attacker;

		// An entry names both a hit and a break cue because one crate is heard as both: the hit lands, then the
		// break follows it from the prop's own break.
		DeadlockMapAudio.PlayEvent( hit.Tags.Has( "melee" ) ? ImpactSound : OtherImpactSound, hit.Position );
		PlayHitSequence();
	}

	// m_strHitSequenceName: the crates and the cauldron flinch, the bell sign swings. A refused hit is as much the
	// game's own reaction as a landed one, so both play it. Only a prop whose entry names a sequence imports its
	// model's clips, so the model's data is what rules out a clip the mount never built.
	private void PlayHitSequence()
	{
		if ( string.IsNullOrEmpty( HitSequence ) ) return;

		if ( !skin.IsValid() )
			skin = GetComponent<SkinnedModelRenderer>() ?? GetComponentInChildren<SkinnedModelRenderer>();
		if ( !skin.IsValid() || !skin.Model.IsValid() || !skin.Model.TryGetData<DeadlockLegacySequences>( out var clips ) ||
			!clips.Clips.Any( clip => clip.Name == HitSequence ) ) return;

		skin.Sequence.Name = HitSequence;
		skin.Sequence.Looping = false;
		skin.Sequence.TimeNormalized = 0;
	}

	private void Broke()
	{
		DeadlockMapAudio.PlayEvent( BreakSound, WorldPosition );

		// Rooted in the scene rather than the prop: the break destroys the prop, and this effect is what the break
		// is seen as, so it has to outlive it.
		if ( !Application.IsDedicatedServer && DeadlockParticleSystem.Load( BreakParticle ) is { } burst )
			Deadlock.Animation.DeadlockAnimationEffect.Play( burst, new global::Transform( WorldPosition ), null );
		if ( ambientParticle.IsValid() ) ambientParticle.Destroy();
	}

	// Prop's own break inherits the prop's motion and nothing else, so a standing crate's pieces would only fall.
	// The entry's debris speed is what throws them off it.
	private void Scatter( List<Gib> pieces )
	{
		if ( !(DebrisSpeed > 0) ) return;

		var centre = WorldPosition;
		foreach ( var piece in pieces )
		{
			if ( !piece.IsValid() || piece.GetComponent<Rigidbody>() is not { } body ) continue;
			var away = piece.WorldPosition - centre;
			body.Velocity += (away.Length > 0.5f ? away.Normal : Rotation.Random.Forward) * DebrisSpeed;
		}
	}
}
