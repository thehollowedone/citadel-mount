using System;

namespace Deadlock;

/// <summary>
/// Trapper's Spider Shield (ability_trapper_spidershield): the barrier goes on the friendly hero the aim picked within
/// AbilityCastRange (45m) inside the game's 60 degree targeting cone, or on the caster when nothing is under the
/// reticle (ALLOW_SELF_CAST). It takes CombatBarrier (200, spirit-scaled at 2.046) of damage before its health for
/// AbilityDuration (5), and while it holds it pulses every TickRate (1): every enemy within Radius (5m) of the warded
/// hero takes DPS (30, spirit-scaled at 0.651) and is slowed SlowPercent (24) for DebuffDuration (0.5).
/// </summary>
public sealed class DeadlockAbilitySpiderShield : DeadlockAbility
{
	private float life;
	private float carry;
	private GameObject ward;
	private DeadlockParticleEffect ring;
	private DeadlockSoundVoice hum;

	public DeadlockAbilitySpiderShield( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		var range = Property( "AbilityCastRange", 45f * DeadlockHeroData.UnitsPerMeter );
		var duration = Property( "AbilityDuration", 5f );
		var barrier = Property( "CombatBarrier", 200f );
		if ( range <= 0f || duration <= 0f || barrier <= 0f ) return false;

		var ally = AllyTarget( aim, range, ConeAngle );
		if ( ally is null )
		{
			if ( Slot.Data?.GetStringProperty( "m_AbilityBehaviorsBits" )?.Contains( "ALLOW_SELF_CAST" ) != true ) return false;
			ally = Hero.GameObject;
		}

		DeadlockStatus.Apply( ally, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = BuffModifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
			Duration = duration,
			Barrier = Scaled( "CombatBarrier", barrier ),
			Particle = BuffModifier?.GetStringProperty( "m_strParticleStatusEffect" ) ?? BuffModifier?.GetStringProperty( "m_BuffParticle" ),
		} );

		ward = ally;
		life = duration;
		carry = 0f;
		ring = Play( BuffModifier?.GetStringProperty( "m_RadiusParticle" ), ally.WorldPosition, Rotation.Identity, false );
		hum = Loop( BuffModifier?.GetStringProperty( "m_sAmbientLoopingSound" ), ally, ally.WorldPosition );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastSound" ), ally, ally.WorldPosition );
		PlaySound( BuffModifier?.GetStringProperty( "m_sStartSound" ), ally, ally.WorldPosition );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		life -= dt;
		if ( life <= 0f || !ward.IsValid() )
		{
			Finish();
			return;
		}

		carry -= dt;
		if ( carry > 0f ) return;
		var interval = MathF.Max( Property( "TickRate", 1f ), 0.05f );
		carry = interval;

		// The shield's pulse goes out from the warded hero, wherever it has moved to: DPS for the interval between pulses.
		DamageArea( ward.WorldPosition, Radius, Scaled( "DPS", Property( "DPS", 30f ) ) * interval, status: Pulse );
		Play( BuffModifier?.GetStringProperty( "m_PulseParticle" ), ward.WorldPosition, Rotation.Identity, false );
	}

	public override void End()
	{
		DeadlockHero.StopEffect( ref ring );
		hum?.Stop();
		hum = null;
		if ( ward.IsValid() )
			PlaySound( BuffModifier?.GetStringProperty( "m_sExpiredSound" ), ward.WorldPosition );
		ward = null;
	}

	private float Radius => Property( "Radius", 5f * DeadlockHeroData.UnitsPerMeter );

	private float ConeAngle => Slot.Data?.GetFloatProperty( "m_flTargetingConeAngle", 60f ) ?? 60f;

	private DeadlockStatusSpec Pulse => new()
	{
		Attacker = Hero.GameObject,
		Name = BuffModifier?.GetSubCollection( "m_PulseDebuffModifier" )?.GetStringProperty( "_my_subclass_name", Slot.Key + ".pulse" ) ?? Slot.Key + ".pulse",
		Duration = Property( "DebuffDuration", 0.5f ),
		SlowPercent = Property( "SlowPercent", 24f ),
	};

	private KVObject BuffModifier => Slot.Data?.GetSubCollection( "m_BuffModifier" );
}
