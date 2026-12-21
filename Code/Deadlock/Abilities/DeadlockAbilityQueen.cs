using System;

namespace Deadlock;

/// <summary>
/// The Chessmaster's Queen (ability_chessmaster_queen): the queen comes down on the aimed ground within AbilityCastRange
/// (30m) after m_flInitialTileDelay (1.2), warned by the game's own area warning and its warning cue, for Damage (120,
/// spirit-scaled) out to Radius (4m) with StunDuration (1.25) on what it lands on, then keeps burning the ground it took
/// for DPS (50, spirit-scaled) while AuraLingerDuration (0.15) lasts, wearing the game's slam, impact and post-impact
/// particles and its slam and impact cues. The game's lifts, its tiles stepping outward and the extra moves the piece
/// gets ride shapes this package doesn't carry.
/// </summary>
public sealed class DeadlockAbilityQueen : DeadlockAbility
{
	private Vector3 at;
	private float delay;
	private float linger;
	private float carry;
	private bool landed;

	public DeadlockAbilityQueen( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "Damage" ) <= 0f || Property( "Radius" ) <= 0f ) return false;

		var across = (aim.EndPosition - Hero.WorldPosition).WithZ( 0f );
		var reach = Property( "AbilityCastRange", 30f * DeadlockHeroData.UnitsPerMeter );
		at = across.Length > reach && across.Length > 1f ? Hero.WorldPosition + across.Normal * reach : aim.EndPosition;

		delay = DataFloat( "m_flInitialTileDelay", 1.2f );
		linger = Property( "AuraLingerDuration", 0.15f );
		carry = 0f;
		landed = false;

		Play( Slot.Data?.GetStringProperty( "m_AreaWarningEffect" ), at, Rotation.Identity, false );
		Play( Slot.Data?.GetStringProperty( "m_TilePreviewParticle" ), at, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strAOEWarningSound" ), at );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastDelaySound" ) );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( !landed )
		{
			delay -= dt;
			if ( delay > 0f ) return;

			landed = true;
			Land();
			if ( linger <= 0f ) Finish();
			return;
		}

		linger -= dt;
		carry -= dt;
		if ( carry <= 0f )
		{
			carry = MathF.Max( Property( "DPSTickInterval", 0.5f ), 0.05f );
			StatusArea( at, Property( "Radius", 4f * DeadlockHeroData.UnitsPerMeter ), new DeadlockStatusSpec
			{
				Attacker = Hero.GameObject,
				Name = Slot.Key,
				Duration = carry * 1.5f,
				DamagePerSecond = Scaled( "DPS", Property( "DPS" ) ),
				TickInterval = carry,
			} );
		}

		if ( linger <= 0f ) Finish();
	}

	private void Land()
	{
		var stun = new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Key,
			Duration = Property( "StunDuration", 1.25f ),
			Stunned = true,
			SlowPercent = Property( "SlowPercent" ),
		};

		Play( Slot.Data?.GetStringProperty( "m_AOEExplodeParticle" ), at, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strSlamSound" ), at );
		PlaySound( Slot.Data?.GetStringProperty( "m_AOEExplodeSound" ), at );
		Play( Slot.Data?.GetStringProperty( "m_PostExplodeParticle" ), at, Rotation.Identity, false );

		DamageArea( at, Property( "Radius", 4f * DeadlockHeroData.UnitsPerMeter ),
			Scaled( "Damage", Property( "Damage" ) ), Property( "Height", 10f * DeadlockHeroData.UnitsPerMeter ), stun );
		PlaySound( Slot.Data?.GetStringProperty( "m_strHitConfirmationSound" ), at );
	}

	/// <summary>A number the ability keeps outside its properties, as the game writes it on the ability itself.</summary>
	private float DataFloat( string name, float fallback ) => Slot.Data?.GetFloatProperty( name, fallback ) ?? fallback;

}
