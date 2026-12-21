using System;

namespace Deadlock;

/// <summary>
/// The Magician's Spectral Assistant (citadel_ability_turretclone): a clone of the Magician goes down at the aimed
/// ground after the game's AbilityCastDelay (0.15), within AbilityCastRange (15m), and fires at TurretBulletTargetRadius
/// (500m) inside TurretBulletTargetAngle (20) for Damage (15, spirit-scaled) a shot until its AbilityDuration (6)
/// is up. The clone is a body of its own, wearing the model the ability names (<c>m_TurretModel</c>,
/// magician_cloneturret_model) and standing until its duration runs out; the game gives it no health, so it takes no
/// hits. It keeps its leash (LeashRadius 20m: left further behind than that by the Magician, it goes with the cast),
/// and the Magician trades places with it on the next press of the same key, TotalSwaps (2) times - the game's
/// cloneturret_trigger on the trigger button.
/// </summary>
public sealed class DeadlockAbilityCloneTurret : DeadlockAbility
{
	private Vector3 at;
	private Rotation facing;
	private float delay;
	private bool placed;
	private DeadlockSentry body;
	private DeadlockSoundVoice hum;

	public DeadlockAbilityCloneTurret( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	internal override bool TakesRepeat => body.IsValid() && body.GameObject.IsValid() && body.SwapsLeft > 0;

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "Damage" ) <= 0f || Slot.Duration <= 0f ) return false;

		var ahead = (aim.EndPosition - Hero.WorldPosition).WithZ( 0f );
		var range = Property( "AbilityCastRange", 15f * DeadlockHeroData.UnitsPerMeter );
		at = ahead.Length > range ? Hero.WorldPosition + ahead.Normal * range : aim.EndPosition;
		facing = Rotation.FromYaw( Hero.EyeAngles.yaw );

		delay = Property( "AbilityCastDelay", 0.15f );
		Play( Slot.Data?.GetStringProperty( "m_previewParticle" ), at, facing, false );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( !placed )
		{
			delay -= dt;
			if ( delay > 0f ) return;
			placed = true;
			Deploy();
			return;
		}

		// The clone is gone - its duration ran out or its leash took it - and with it the cast.
		if ( !body.IsValid() || !body.GameObject.IsValid() ) Finish();
	}

	// The next press trades places with the clone, the way the game's trigger ability does: the two swap spots and
	// the clone's own cue plays at both ends. Each swap is one of the TotalSwaps the ability allows.
	internal override bool Repeat( SceneTraceResult aim )
	{
		if ( !TakesRepeat ) return false;

		var mine = Hero.WorldPosition;
		var theirs = body.WorldPosition;
		body.SwapsLeft--;

		Hero.WorldPosition = theirs;
		Hero.Controller.Velocity = Vector3.Zero;
		Hero.Transform.ClearInterpolation();
		body.WorldPosition = mine;

		var data = Slot.Data;
		var particle = data?.GetStringProperty( "m_strSwapParticle" );
		Play( particle, mine + Vector3.Up * 32f, Rotation.Identity, false );
		Play( particle, theirs + Vector3.Up * 32f, Rotation.Identity, false );
		PlaySound( data?.GetStringProperty( "m_strSwapSound" ), mine );
		PlaySound( data?.GetStringProperty( "m_strSwapCloneSound" ), theirs );
		return true;
	}

	private void Deploy()
	{
		Play( Slot.Data?.GetStringProperty( "m_strTurretParticle" ), at, facing, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strTurretLoopStartSound" ), at );
		// The clone's hum runs until the clone goes, and whichever way it goes the entry has one cue for it.
		hum = Loop( Slot.Data?.GetStringProperty( "m_strTurretLoopSound" ), at );

		var clone = new GameObject( true, "Clone" );
		clone.WorldPosition = at;
		clone.WorldRotation = facing;
		if ( Slot.Data?.GetStringProperty( "m_TurretModel" ) is { Length: > 0 } model )
			clone.Components.Create<ModelRenderer>().Model = Model.Load( DeadlockMounts.Path( model ) );

		var weapon = Slot.Data?.GetSubCollection( "m_mapWeaponInfos" )?.GetSubCollection( "primary" );
		var cycle = MathF.Max( weapon?.GetFloatProperty( "m_flCycleTime", 0.5f ) ?? 0.5f, 0.05f );

		body = clone.Components.Create<DeadlockSentry>();
		body.Owner = Hero;
		body.MaxHealth = 0f;
		body.Health = 0f;
		body.Dps = Scaled( "Damage", Property( "Damage" ) ) / cycle;
		body.AttackDelay = cycle;
		body.Range = Property( "TurretBulletTargetRadius", 500f * DeadlockHeroData.UnitsPerMeter );
		body.ConeAngle = Property( "TurretBulletTargetAngle", 20f );
		body.Lifetime = Slot.Duration;
		body.ShotSound = Slot.Data?.GetStringProperty( "m_strTurretShootSound" ) ?? weapon?.GetStringProperty( "m_strShootSound" );
		body.LeashTarget = Hero.GameObject;
		body.LeashRadius = Property( "LeashRadius", 20f * DeadlockHeroData.UnitsPerMeter );
		body.SwapsLeft = Math.Max( 0, (int)Property( "TotalSwaps", 2f ) );
		body.Ended = Ended;
	}

	/// <summary>The clone is gone: its hum stops and the entry's end cue plays where it stood.</summary>
	private void Ended( DeadlockSentry clone, DeadlockSummonEnd reason )
	{
		hum?.Stop();
		hum = null;
		PlaySound( Slot.Data?.GetStringProperty( "m_strTurretLoopEndSound" ), clone.WorldPosition );
	}
}
