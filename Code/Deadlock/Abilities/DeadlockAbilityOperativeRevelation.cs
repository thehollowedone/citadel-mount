using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// Operative's Revelation (operative_revelation): the relic stands an aura on the hero for AbilityDuration (6), reaching
/// Radius (15m). Enemies inside it are slowed by SlowPercent (20) and their ground dash shortened by
/// GroundDashReductionPercent (18), renewed on the entry's TickRate (0.25); an enemy that faces the hero - inside
/// MaxCameraAngleForSeeing (180), the hemisphere it can be seen from - also takes DPS (50) a second, and one that keeps
/// its eyes on the hero for TimeBeforeCursed (2) is cursed for CurseDuration (3): the entry's own
/// modifier_glitch_debuff, which disables the state mask's DISARMED and SILENCED. The relic costs the hero its own
/// speed while it stands: ChannelMoveSpeed (4.2m) caps the run.
/// </summary>
public sealed class DeadlockAbilityOperativeRevelation : DeadlockAbility
{
	private readonly Dictionary<GameObject, float> watching = [];
	private readonly List<GameObject> spent = [];
	private readonly List<GameObject> watched = [];
	private DeadlockParticleEffect aura;
	private float left;
	private float carry;

	public DeadlockAbilityOperativeRevelation( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	private float Radius => Property( "Radius", 15f * DeadlockHeroData.UnitsPerMeter );

	private float Interval => MathF.Max( Property( "TickRate", 0.25f ), 0.05f );

	/// <summary>The entry's ChannelMoveSpeed under the relic, the same cap a channel's window carries.</summary>
	public override float MoveSpeedBonus
	{
		get
		{
			var cap = Property( "ChannelMoveSpeed", -1f );
			return cap < 0f ? 0f : MathF.Min( 0f, cap - (Hero.Data.MaxMoveSpeed + Hero.GearMoveSpeed) );
		}
	}

	/// <summary>How long the aura has run, for whatever HUD wants it; the relic is a plain length, not a channel.</summary>
	internal override (string Name, float Elapsed, float Total, bool Channeling)? CastProgress => null;

	public override bool Cast( SceneTraceResult aim )
	{
		var left = Property( "AbilityDuration", 6f );
		if ( left <= 0f || Radius <= 0f ) return false;

		this.left = left;
		carry = 0f;
		watching.Clear();
		aura = Play( Slot.Data?.GetSubCollection( "m_CasterModifier" )?.GetStringProperty( "m_ShieldParticle" ),
			Hero.WorldPosition, Hero.WorldRotation, true );
		PlaySound( Slot.Data?.GetSubCollection( "m_CasterModifier" )?.GetStringProperty( "m_sStartSound" ) );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		left -= dt;
		if ( left <= 0f )
		{
			Finish();
			return;
		}

		carry -= dt;
		if ( carry > 0f ) return;
		carry = Interval;
		Sweep();
	}

	private void Sweep()
	{
		var centre = Hero.WorldPosition;
		spent.Clear();
		watched.Clear();
		watched.AddRange( watching.Keys );

		foreach ( var unit in Hero.Scene.FindInPhysics( new Sphere( centre, Radius ) ) )
		{
			if ( !unit.IsValid() || unit == Hero.GameObject || Hero.GameObject.IsDescendant( unit ) ) continue;
			if ( unit.GetComponentInParent<Component.IDamageable>() is not { } hurt || !IsEnemy( unit ) ) continue;

			DeadlockStatus.Apply( unit, Weight );
			if ( !Looking( unit, centre ) ) continue;

			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = unit.WorldPosition, Damage = Scaled( "DPS", Property( "DPS", 50f ) ) * Interval };
			hit.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( unit, hit );
			hurt.OnDamage( hit );
			Hero.NotifyAbilityHit( unit, hit.Damage );

			watching[unit] = watching.TryGetValue( unit, out var seen ) ? seen + Interval : Interval;
			if ( watching[unit] >= Property( "TimeBeforeCursed", 2f ) )
			{
				DeadlockStatus.Apply( unit, Curse );
				watching[unit] = 0f;
			}
			spent.Add( unit );
		}

		// A body that stopped looking counts down again; one that left the aura is forgotten.
		foreach ( var unit in watched )
			if ( !spent.Contains( unit ) )
				watching[unit] = MathF.Max( 0f, watching[unit] - Interval );
	}

	/// <summary>
	/// Whether the enemy has the hero in front of it: the direction it faces against the direction to the hero, inside
	/// the hemisphere MaxCameraAngleForSeeing (180) allows. A body with no facing of its own reads as facing the hero.
	/// </summary>
	private static bool Looking( GameObject unit, Vector3 centre )
	{
		var to = (centre - unit.WorldPosition).WithZ( 0f );
		var facing = unit.WorldRotation.Forward.WithZ( 0f );
		if ( to.Length < 1f || facing.Length < 0.01f ) return false;
		return Vector3.Dot( facing.Normal, to.Normal ) > 0f;
	}

	private DeadlockStatusSpec Weight => new()
	{
		Attacker = Hero.GameObject,
		Name = Slot.Key,
		Duration = Interval * 1.5f,
		SlowPercent = Property( "SlowPercent", 20f ),
		DashScalePercent = Property( "GroundDashReductionPercent", -18f ),
	};

	private DeadlockStatusSpec Curse => new()
	{
		Attacker = Hero.GameObject,
		Name = Slot.Key + ".curse",
		Duration = Property( "CurseDuration", 3f ),
		Disarmed = true,
		Silenced = true,
		Particle = Slot.Data?.GetSubCollection( "m_CasterModifier" )?.GetSubCollection( "m_AuraModifier" )
			?.GetSubCollection( "m_modifierProvidedByAura" )?.GetSubCollection( "m_DebuffModifier" )
			?.GetStringProperty( "m_DebuffParticle" ),
	};

	public override void End()
	{
		PlaySound( Slot.Data?.GetSubCollection( "m_CasterModifier" )?.GetStringProperty( "m_sExpiredSound" ) );
		DeadlockHero.StopEffect( ref aura );
		watching.Clear();
	}
}
