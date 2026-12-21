using System;

namespace Deadlock;

/// <summary>
/// Ratking's Royal Pestments (ability_ratking_ratarmor): RatCount (7) rats come up around the hero for the ability's
/// AbilityDuration (6) and eat a share of what hits him - the game's shield is MaxHealthPct (15) of his health,
/// which a cast can't hold, so the armour carries the same share as a cut to the damage he takes - with the armour's
/// own particle and its rats' noise.
/// <para>
/// A bullet that lands while the armour holds is deflected back at its attacker on ReturnFireChance (15, 35 from
/// tier two) percent of hits, for BulletDamageReflectedPct (100) of what it dealt, and each hit the armour absorbs
/// spends one of the rats: its blocked-damage sound, its impact particle, and the knock-off sound of the rat that
/// went. MaxDamagePerHit (0, 250 from tier three) caps what a single hit takes off the body wearing the armour:
/// the status carries it, and every intake that takes damage reads it - the hero's own in DeadlockHero.Health.cs,
/// any other body's through the status host.
/// </para>
/// </summary>
public sealed class DeadlockAbilityRatArmor : DeadlockAbility
{
	private float left;
	private int rats;

	public DeadlockAbilityRatArmor( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		var share = Property( "MaxHealthPct", 15f );
		if ( share <= 0f || Slot.Duration <= 0f ) return false;

		left = Slot.Duration;
		rats = Math.Max( 0, (int)Property( "RatCount", 7f ) );
		DeadlockStatus.Apply( Hero.GameObject, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Armor?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
			Duration = left,
			DamageTakenPercent = -Math.Clamp( share, 0f, 90f ),
			DamageCapPerHit = Property( "MaxDamagePerHit" ),
			Particle = Armor?.GetStringProperty( "m_strParticleEffect" ),
		} );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		left -= dt;
		if ( left <= 0f )
			Finish();
	}

	// What the armour takes it blocks, and what comes at it as a bullet it may send back.
	internal override void OnDamaged( float damage, DamageInfo hit )
	{
		if ( left <= 0f || damage <= 0f || hit is null ) return;

		Play( Armor?.GetStringProperty( "m_ImpactParticle" ), hit.Position, Rotation.Identity, false );
		PlaySound( Armor?.GetStringProperty( "m_strBlockedDamageSound" ) );
		if ( rats > 0 )
		{
			rats--;
			PlaySound( Armor?.GetStringProperty( "m_strKnockoffArmorSound" ) );
		}

		var attacker = hit.Attacker;
		if ( hit.Tags.Has( "melee" ) || hit.Tags.Has( "spirit" ) || hit.Tags.Has( "ability" ) || hit.Tags.Has( "status" ) ) return;
		if ( !attacker.IsValid() || attacker == Hero.GameObject || !IsEnemy( attacker ) ) return;

		var chance = Property( "ReturnFireChance", 15f );
		if ( chance <= 0f || Random.Shared.NextSingle() * 100f >= chance ) return;

		var back = damage * Property( "BulletDamageReflectedPct", 100f ) * .01f;
		if ( back <= 0f || attacker.GetComponentInParent<Component.IDamageable>() is not { } receiver ) return;

		PlaySound( Armor?.GetStringProperty( "m_strHitProcSound" ), attacker.WorldPosition );
		var shot = new DamageInfo { Attacker = Hero.GameObject, Position = attacker.WorldPosition, Damage = back };
		shot.Tags.Add( "ability" );
		shot.Tags.Add( DeadlockItemActives.SecondaryTag );
		DeadlockStatus.ScaleIncoming( attacker, shot );
		receiver.OnDamage( shot );
	}

	public override void End()
	{
		left = 0f;
		rats = 0;
		Play( Armor?.GetStringProperty( "m_KnockoffParticle" ), Hero.WorldPosition, Rotation.Identity, false );
		PlaySound( Armor?.GetStringProperty( "m_sExpiredSound" ) );
	}

	private KVObject Armor => Slot.Data?.GetSubCollection( "m_RatArmorModifier" );
}
