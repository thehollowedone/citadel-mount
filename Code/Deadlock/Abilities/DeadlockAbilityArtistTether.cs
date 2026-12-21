using System;

namespace Deadlock;

/// <summary>
/// The Artist's Still Life (ability_artist_tether): a channel of AbilityChannelTime (2.6) on an enemy hero within
/// AbilityCastRange (25m). The glyph builds on the victim at DPS (30, spirit-scaled) while the channel holds; when
/// the build-up the channel itself puts on it (BuildUpPerSecond 33 a second) reaches full, the glyph closes for
/// Damage (60, spirit-scaled) and holds the victim still for StunDuration (0.9). The line breaks past
/// TetherBreakRange (35m). The game's build-up from the Artist's own shots (BuildUpPerShot 15) and abilities reads
/// damage the mount doesn't attribute, so only the channel's own time builds it.
/// </summary>
public sealed class DeadlockAbilityArtistTether : DeadlockAbilityChannel
{
	private GameObject victim;
	private float buildup;
	private float carry;
	private bool spent;
	private DeadlockParticleEffect link;

	public DeadlockAbilityArtistTether( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override float ChannelTime => Property( "AbilityChannelTime", 2.6f );

	protected override bool Begin( SceneTraceResult aim )
	{
		if ( Property( "DPS" ) <= 0f ) return false;

		victim = Aimed( aim );
		if ( victim is null ) return false;

		buildup = 0f;
		carry = 0f;
		spent = false;
		link = Play( Slot.Data?.GetSubCollection( "m_mapProjectileInfos" )?.GetSubCollection( "primary" )?.GetStringProperty( "m_particle" ),
			victim.WorldPosition + Vector3.Up * 32f, Rotation.Identity, true );
		PlaySound( Slot.ImpactSound, victim.WorldPosition );
		Hero.Trigger( Slot.Data?.GetStringProperty( "m_strAG2ChannelingAction" ) ?? Slot.CastAction );
		return true;
	}

	protected override void ChannelTick( float dt )
	{
		if ( !victim.IsValid() || (victim.WorldPosition - Hero.WorldPosition).Length > Property( "TetherBreakRange", 35f * DeadlockHeroData.UnitsPerMeter ) )
		{
			Finish();
			return;
		}

		carry -= dt;
		if ( carry > 0f ) return;
		carry = MathF.Max( Property( "TickInterval", 0.15f ), 0.05f );

		DeadlockStatus.Apply( victim, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Key,
			Duration = carry * 1.5f,
			DamagePerSecond = Scaled( "DPS", Property( "DPS" ) ),
			TickInterval = carry,
		} );

		buildup += Property( "BuildUpPerSecond", 33f ) * carry;
		if ( spent || buildup < 100f ) return;

		spent = true;
		Close();
	}

	private void Close()
	{
		Play( Slot.ImpactParticle, victim.WorldPosition + Vector3.Up * 32f, Rotation.Identity, false );
		var hit = new DamageInfo { Attacker = Hero.GameObject, Position = victim.WorldPosition, Damage = Scaled( "Damage", Slot.Damage ) };
		hit.Tags.Add( "ability" );
		DeadlockStatus.ScaleIncoming( victim, hit );
		victim.GetComponentInParent<Component.IDamageable>().OnDamage( hit );
		DeadlockStatus.Apply( victim, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Data?.GetSubCollection( "m_StunModifier" )?.GetStringProperty( "_my_subclass_name", Slot.Key + ".stun" ) ?? Slot.Key + ".stun",
			Duration = Property( "StunDuration", 0.9f ),
			Stunned = true,
			Particle = Slot.Data?.GetSubCollection( "m_StunModifier" )?.GetStringProperty( "m_strParticleEffect" ),
		} );
	}

	public override void End()
	{
		DeadlockHero.StopEffect( ref link );
		victim = null;
	}

	/// <summary>The enemy hero the glyph goes on: what the cast aimed at, else the nearest one in reach.</summary>
	private GameObject Aimed( SceneTraceResult aim )
	{
		if ( aim.GameObject.IsValid() && aim.GameObject.GetComponentInParent<DeadlockHero>() is { Active: true } picked &&
			picked.GameObject != Hero.GameObject && IsEnemy( picked.GameObject ) )
			return picked.GameObject;

		var reach = Property( "AbilityCastRange", 25f * DeadlockHeroData.UnitsPerMeter );
		GameObject best = null;
		var closest = float.MaxValue;
		foreach ( var hero in Hero.Scene.GetAllComponents<DeadlockHero>() )
		{
			if ( !hero.Active || hero.GameObject == Hero.GameObject || !IsEnemy( hero.GameObject ) ) continue;

			var distance = (hero.WorldPosition - aim.EndPosition).WithZ( 0f ).Length;
			if ( distance > reach || distance >= closest ) continue;
			closest = distance;
			best = hero.GameObject;
		}
		return best;
	}
}
