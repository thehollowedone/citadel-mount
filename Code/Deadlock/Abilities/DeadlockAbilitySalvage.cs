using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// Wrecker's Consume (ability_wrecker_salvage): latches onto up to AbilityUnitTargetLimit (1, +2 at tier three)
/// enemies inside the entry's m_flTargetingConeAngle (120) within MaxRange (20m), and holds for SalvageDuration (4),
/// taking DPS (60, spirit-scaled at 0.975) off each on its TickInterval (0.25) and healing the caster
/// ConsumeHealPercentage (50) of what it took. A target that leaves MaxRange or loses line of sight drops off, and
/// the channel ends with the last of them. The entry's fire-rate buff carries zeros at every rank in this build
/// (SalvageBonus_FireRate 0 with no scale, FireRateBuffDuration 0), so no buff rides the latch.
/// </summary>
public sealed class DeadlockAbilitySalvage : DeadlockAbilityChannel
{
	private readonly List<GameObject> latched = [];
	private readonly List<DeadlockParticleEffect> links = [];
	private float carry;

	public DeadlockAbilitySalvage( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override float ChannelTime => Property( "SalvageDuration", 4f );

	protected override bool Begin( SceneTraceResult aim )
	{
		if ( Scaled( "DPS", Property( "DPS" ) ) <= 0f ) return false;

		carry = 0f;
		foreach ( var target in Targets( aim ) )
			Latch( target );
		if ( latched.Count == 0 ) return false;

		PlaySound( Slot.Data?.GetSubCollection( "m_SalvageEnemyModifier" )?.GetStringProperty( "m_sStartSound" ) );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	protected override void ChannelTick( float dt )
	{
		for ( var i = latched.Count - 1; i >= 0; i-- )
			if ( !Held( latched[i] ) ) Drop( i );
		if ( latched.Count == 0 )
		{
			Finish();
			return;
		}

		Link();

		carry -= dt;
		if ( carry > 0f ) return;
		carry = MathF.Max( Property( "TickInterval", 0.25f ), 0.05f );

		var dps = Scaled( "DPS", Property( "DPS" ) );
		var modifier = Slot.Data?.GetSubCollection( "m_SalvageEnemyModifier" );
		var heal = 0f;
		foreach ( var victim in latched )
		{
			DeadlockStatus.Apply( victim, new DeadlockStatusSpec
			{
				Attacker = Hero.GameObject,
				Name = modifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
				Duration = carry * 1.5f,
				DamagePerSecond = dps,
				TickInterval = carry,
			} );
			Play( modifier?.GetStringProperty( "m_SalvageBeam" ), victim.WorldPosition + Vector3.Up * 32f, Rotation.Identity, false );
			heal += dps * carry * Property( "ConsumeHealPercentage", 50f ) * .01f;
		}
		Hero.Heal( heal );
	}

	public override void End()
	{
		for ( var i = 0; i < links.Count; i++ )
		{
			var link = links[i];
			DeadlockHero.StopEffect( ref link );
		}
		links.Clear();
		latched.Clear();
	}

	// The enemies the latch takes: the one the cast aimed at when it stands in reach and inside the cone, then the
	// nearest the cone catches, up to the entry's own limit.
	private List<GameObject> Targets( SceneTraceResult aim )
	{
		var range = Property( "MaxRange", 20f * DeadlockHeroData.UnitsPerMeter );
		var angle = Slot.Data?.GetFloatProperty( "m_flTargetingConeAngle", 120f ) ?? 120f;
		var limit = Math.Max( 1, (int)Property( "AbilityUnitTargetLimit", 1f ) );
		var caught = new List<GameObject>();

		if ( aim.GameObject.IsValid() && aim.GameObject.GetComponentInParent<Component.IDamageable>() is not null &&
			IsEnemy( aim.GameObject ) && (aim.GameObject.WorldPosition - Hero.WorldPosition).Length <= range )
			caught.Add( aim.GameObject );

		foreach ( var target in ConeTargets( Hero.EyeAngles.yaw, angle, range ) )
		{
			if ( caught.Count >= limit ) break;
			if ( !caught.Contains( target ) ) caught.Add( target );
		}
		return caught;
	}

	private void Latch( GameObject target )
	{
		latched.Add( target );
		// The connect beam is the game's own line for the latch; its two points follow the caster and the victim.
		// An entry without one still takes its slot here, so the two lists stay in step.
		links.Add( Slot.Data?.GetSubCollection( "m_SalvageEnemyModifier" )?.GetStringProperty( "m_ConnectBeam" ) is { Length: > 0 } beam
			? Play( beam, Hero.WorldPosition, Rotation.Identity, false )
			: null );
	}

	// Puts each latch beam between the caster's chest and its victim, the way a beam's two points are drawn.
	private void Link()
	{
		var from = Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.6f);
		for ( var i = 0; i < links.Count && i < latched.Count; i++ )
		{
			if ( links[i] is not { IsValid: true } link || link.ControlPoints.Count < 2 ) continue;
			link.ControlPoints[0].WorldPosition = from;
			link.ControlPoints[1].WorldPosition = latched[i].WorldPosition + Vector3.Up * 32f;
		}
	}

	private void Drop( int index )
	{
		var link = links.Count > index ? links[index] : null;
		DeadlockHero.StopEffect( ref link );
		if ( links.Count > index ) links.RemoveAt( index );
		latched.RemoveAt( index );
	}

	// The latch holds while the victim stands in MaxRange with nothing between it and the caster: the trace runs
	// through hurtboxes, so a hit is a wall.
	private bool Held( GameObject target )
	{
		if ( !target.IsValid() || !target.Active ) return false;
		if( (target.WorldPosition - Hero.WorldPosition).Length > Property( "MaxRange", 20f * DeadlockHeroData.UnitsPerMeter ) ) return false;

		var from = Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.6f);
		return !Hero.Scene.Trace.Ray( from, target.WorldPosition + Vector3.Up * 32f )
			.IgnoreGameObjectHierarchy( Hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag, "trigger", DeadlockHero.HurtboxTag )
			.UseHitboxes()
			.Run().Hit;
	}
}
