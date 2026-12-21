using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// Kali's Oscilloblade (citadel_ability_kali_spinning_blade): the blade leaves the hand at the projectile infos'
/// m_flSpeed (1400) along the aim for ProjectileFlyOutTime (0.6), then turns and comes home over
/// ProjectileFlyReturnTime (1.0). The out leg is that fixed time at 1400, about 21m, so AbilityCastRange (50m) is the
/// game's targeting limit rather than the distance the blade covers. Everything it passes within the infos'
/// m_flTriggerRadius (50) takes Damage (120, spirit-scaled at 0.609336), and a victim can be cut again once
/// TechCleaveExpireTime (0.2) has passed. The first tier's SlowPercent (24) over SlowDuration (4) leaves the slow
/// modifier's own particle on whoever it cuts. Catching the blade pays CooldownReductionOnCatch seconds off the
/// slot's cooldown and each hit pays CooldownReductionOnHit (the third tier makes it 7); both are 0 until bought.
/// The blade's world response (MinReflectionDOTResult, MinReflectionZ, ReflectionSpeedFactor) and its NoClipDuration
/// ride the game's collision probe, which this cast does not simulate: the blade flies straight out and homes back,
/// and the world cannot stop it.
/// </summary>
public sealed class DeadlockAbilitySpinningBlade : DeadlockAbility
{
	private GameObject blade;
	private DeadlockParticleEffect tracer;
	private DeadlockParticleEffect indicator;
	private readonly Dictionary<GameObject, float> warned = [];
	private readonly List<GameObject> lapsed = [];
	private Vector3 heading;
	private Vector3 released;
	private Vector3 diverted;
	private float speed;
	private float triggerRadius;
	private float outTime;
	private float returnTime;
	private float outDistance;
	private float ran;
	private float backDistance;
	private bool returning;

	public DeadlockAbilitySpinningBlade( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	private KVObject Infos => Slot.Data?.GetSubCollection( "m_mapProjectileInfos" )?.GetSubCollection( "primary" );

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "Damage" ) <= 0f ) return false;

		var from = Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.7f);
		var across = aim.EndPosition - from;
		if ( across.Length < 16f ) return false;

		speed = MathF.Max( Infos?.GetFloatProperty( "m_flSpeed", 1400f ) ?? 1400f, 100f );
		triggerRadius = MathF.Max( Infos?.GetFloatProperty( "m_flTriggerRadius", 50f ) ?? 50f, 8f );
		outTime = MathF.Max( Property( "ProjectileFlyOutTime", 0.6f ), 0.05f );
		returnTime = MathF.Max( Property( "ProjectileFlyReturnTime", 1.0f ), 0.05f );
		outDistance = speed * outTime;
		heading = across.Normal;
		released = from;
		ran = 0f;
		returning = false;
		warned.Clear();

		blade = new GameObject( true, "Oscilloblade" );
		blade.WorldPosition = from;
		tracer = Play( Infos?.GetStringProperty( "m_particle" ), from, Rotation.LookAt( heading ), false, parent: blade );
		indicator = Play( Slot.Data?.GetStringProperty( "m_CatchIndicator" ), Hero.WorldPosition, Rotation.Identity, true );
		PlaySound( Slot.Data?.GetStringProperty( "m_strThrowSound" ), from );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( !blade.IsValid() )
		{
			Finish();
			return;
		}

		ran += dt;
		if ( !returning && ran >= outTime )
		{
			returning = true;
			diverted = blade.WorldPosition;
			backDistance = (diverted - Hero.WorldPosition).Length;
			PlaySound( Slot.Data?.GetStringProperty( "m_strReturnSound" ), blade.WorldPosition );
		}

		blade.WorldPosition = returning ? Home( dt ) : released + heading * (speed * ran);
		blade.WorldRotation = Rotation.LookAt( returning ? (Hero.WorldPosition - blade.WorldPosition).Normal : heading ) *
			Rotation.FromRoll( ran * 1440f );
		Cut();

		// Caught: the caster's own hands take it back and the slot's cooldown shortens by the catch's cut.
		if ( returning && (blade.WorldPosition - Hero.WorldPosition).Length < 96f )
		{
			Play( Slot.Data?.GetStringProperty( "m_CatchParticle" ), Hero.WorldPosition, Rotation.Identity, false );
			PlaySound( Slot.Data?.GetStringProperty( "m_strCatchSound" ) );
			Pay( "CooldownReductionOnCatch" );
			Finish();
		}
	}

	// The way back: the blade holds the line it turned on and closes the rest on the caster, so a caster who walks
	// through its return still catches it.
	private Vector3 Home( float dt )
	{
		var toHero = Hero.WorldPosition - blade.WorldPosition;
		var step = MathF.Max( backDistance / returnTime, 100f ) * dt;
		if ( toHero.Length <= step ) return Hero.WorldPosition;
		return blade.WorldPosition + toHero.Normal * step;
	}

	// What the blade cuts this update: one hit per victim per TechCleaveExpireTime.
	private void Cut()
	{
		var damage = Scaled( "Damage", Property( "Damage", 120f ) ) * Hero.ResourceDamageScale;
		foreach ( var target in Hero.Scene.FindInPhysics( new Sphere( blade.WorldPosition, triggerRadius ) ) )
		{
			if ( !target.IsValid() || target == Hero.GameObject || Hero.GameObject.IsDescendant( target ) ) continue;
			if ( target.GetComponentInParent<Component.IDamageable>() is not { } victim || !IsEnemy( target ) ) continue;
			if ( warned.TryGetValue( target, out var at ) && ran - at < MathF.Max( Property( "TechCleaveExpireTime", 0.2f ), 0.05f ) ) continue;

			warned[target] = ran;
			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = damage };
			hit.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( target, hit );
			victim.OnDamage( hit );
			Hero.NotifyAbilityHit( target, damage );
			PlaySound( Slot.Data?.GetStringProperty( "m_strHitSound" ), target.WorldPosition );
			Pay( "CooldownReductionOnHit" );
			DeadlockStatus.Apply( target, Slow );
		}

		// A body that left the scene makes its own entry unusable, and a casting hero keeps its list small.
		lapsed.Clear();
		foreach ( var (target, at) in warned )
			if ( !target.IsValid() || ran - at > MathF.Max( Property( "TechCleaveExpireTime", 0.2f ), 0.05f ) )
				lapsed.Add( target );
		foreach ( var target in lapsed ) warned.Remove( target );
	}

	private DeadlockStatusSpec Slow => new()
	{
		Attacker = Hero.GameObject,
		Name = Slot.Key,
		Duration = Property( "SlowDuration" ),
		SlowPercent = Property( "SlowPercent" ),
		Particle = Slot.Data?.GetSubCollection( "m_DebuffModifier" )?.GetStringProperty( "m_strParticleEffect" ),
	};

	// A cut's payback: the seconds the entry names come off the whole cooldown the slot runs at this rank.
	private void Pay( string name )
	{
		var seconds = Property( name );
		if ( seconds <= 0f ) return;
		Hero.RefundChannelCooldown( Slot, seconds / MathF.Max( Slot.Cooldown, 1f ) );
	}

	public override void End()
	{
		if ( blade.IsValid() )
			blade.Destroy();
		blade = null;
		DeadlockHero.StopEffect( ref tracer );
		DeadlockHero.StopEffect( ref indicator );
		warned.Clear();
	}
}
