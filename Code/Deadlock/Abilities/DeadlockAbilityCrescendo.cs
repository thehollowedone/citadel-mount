using System;

namespace Deadlock;

/// <summary>
/// Cadence's ultimate (cadence_ability_crescendo): a channel of AbilityChannelTime (3) that holds the hero still
/// (ChannelMoveSpeed 0m) and plays its aura over Radius (12m), taking the weapon and the ability keys and the footing
/// of everything enemy inside - the state the entry's modifier_cadence_crescendo_in_aoe holds them in, read as far as
/// this package's statuses reach (DISARMED, SILENCED and COMMAND_RESTRICTED; its INVULNERABLE and
/// MELEE_DISABLED_DEBUFF have no state here). The last beat strikes what stands in the aura for Damage (120,
/// spirit-scaled) and leaves it taking BulletResist (-20) more bullet damage for DebuffDuration (6), the
/// post-aura modifier the entry names.
/// </summary>
public sealed class DeadlockAbilityCrescendo : DeadlockAbilityChannel
{
	private float carry;
	private float elapsed;
	private DeadlockParticleEffect aura;

	public DeadlockAbilityCrescendo( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override float ChannelTime => Property( "AbilityChannelTime", 3f );

	protected override bool Begin( SceneTraceResult aim )
	{
		if ( Property( "Radius" ) <= 0f || Property( "Damage" ) <= 0f || ChannelTime <= 0f ) return false;

		carry = 0f;
		elapsed = 0f;
		aura = Play( Slot.Data?.GetSubCollection( "m_CrescendoAOEModifier" )?.GetStringProperty( "m_AuraParticle" ),
			Hero.WorldPosition, Rotation.Identity, true );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	protected override void ChannelTick( float dt )
	{
		elapsed += dt;
		if ( elapsed + dt >= ChannelTime )
		{
			Finale();
			return;
		}

		carry -= dt;
		if ( carry > 0f ) return;
		carry = 0.25f;

		var held = new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Key,
			Duration = 0.4f,
			Silenced = true,
			Disarmed = true,
			Root = true,
			Particle = InAuraModifier?.GetStringProperty( "m_strParticleEffect" ),
		};

		foreach ( var unit in Hero.Scene.FindInPhysics( new Sphere( Hero.WorldPosition, Radius ) ) )
			if ( unit.IsValid() && unit != Hero.GameObject && !Hero.GameObject.IsDescendant( unit ) &&
				unit.GetComponentInParent<Component.IDamageable>() is not null && IsEnemy( unit ) )
				DeadlockStatus.Apply( unit, held );
	}

	public override void End() => DeadlockHero.StopEffect( ref aura );

	private void Finale()
	{
		var shred = new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = PostAuraModifier?.GetStringProperty( "_my_subclass_name" ) ?? Slot.Key,
			Duration = Property( "DebuffDuration", 6f ),
			// The entry gives BulletResist as -20: a lighter armour on the victim is 20 per cent more bullet damage taken.
			BulletDamageTakenPercent = MathF.Max( 0f, -Property( "BulletResist", -20f ) ),
		};

		DamageArea( Hero.WorldPosition, Radius, Scaled( "Damage", Property( "Damage" ) ), status: shred );
	}

	private float Radius => Property( "Radius", 12f * DeadlockHeroData.UnitsPerMeter );

	private KVObject InAuraModifier
		=> Slot.Data?.GetSubCollection( "m_CrescendoAOEModifier" )?.GetSubCollection( "m_modifierProvidedByAura" );

	private KVObject PostAuraModifier => InAuraModifier?.GetSubCollection( "m_PostAOEModifier" );
}
