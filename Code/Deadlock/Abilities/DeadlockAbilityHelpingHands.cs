using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// The Familiar's Helping Hands (ability_familiar_helpinghands): a spirit is sent to a friendly unit the cast is
/// aimed at - a hero, a trooper, a neutral - or to the Familiar itself. The send is the ability's own projectile
/// (m_flSpeed 800), and the spirit that lands is npc_units.vdata's npc_familiar_helper, which falls in behind its host
/// at 150 units a second after m_flNewlySpawnedWaitTime (0.5). On arrival it infests its host for PlayerInfestDuration
/// (8s) or NPCInfestDuration (50s) on anything that isn't a hero, and bites whatever enemy stands in AuraRadius (10m)
/// of it for Damage (20) a TickRate (0.2). One helper arrives at the trained rank and each upgrade tier brings another
/// (HelperCount), so a host can carry four.
/// <para>
/// A hero host wears the ally's half of the ability: BonusMoveSpeed (3m/s) and TechArmorGain (12) of tech resist. A
/// trooper host wears the other half, InfestHeal (8) every InfestHealInterval (2s) and InfestDamageTakenPercent (30)
/// off what hurts it. A helper that loses its host stands for HelperDowntimeDuration (15.1) and then goes.
/// </para>
/// <para>
/// A helper calls out the first body it finds (m_strHelperFoundEnemySound), the host hears its buff land
/// (m_strHelperBuffSound), and the ring under the spirit is m_AuraInactiveParticle while its aura holds nothing and
/// m_AuraIndicatorParticle once it does.
/// </para>
/// </summary>
public sealed class DeadlockAbilityHelpingHands : DeadlockAbility
{
	private const string HelperUnit = "npc_familiar_helper";

	private readonly List<DeadlockSummon> helpers = [];

	// The helpers whose aura holds a body: what the call-out fires on and what lights the ring under them.
	private readonly HashSet<GameObject> watching = [];
	private GameObject host;
	private float left;
	private float downtime;
	private float pending;
	private float bite;
	private float healCarry;
	private float bodySpeed;
	private bool sent;
	private bool attached;
	private bool auraOn;
	private GameObject auraBody;
	private DeadlockParticleEffect aura;

	public DeadlockAbilityHelpingHands( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "Damage" ) <= 0f || Property( "AuraRadius" ) <= 0f ) return false;

		host = FriendlyUnit( aim );
		left = HostIsHero() ? Property( "PlayerInfestDuration", 8f ) : Property( "NPCInfestDuration", 50f );
		if ( left <= 0f ) return false;

		pending = Property( "AbilityCastDelay", .1f );
		bite = 0f;
		healCarry = 0f;
		sent = false;
		attached = false;
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastSound" ) );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( !sent )
		{
			pending -= dt;
			if ( pending > 0f ) return;
			Send();
			return;
		}

		if ( host.IsValid() && host.Active )
		{
			left -= dt;
			if ( left <= 0f )
			{
				Finish();
				return;
			}
			Infest( dt );
		}
		else
		{
			// With no host to ride the helpers loiter at the caster's side, and leave once their downtime is up.
			downtime -= dt;
			if ( downtime <= 0f )
			{
				Finish();
				return;
			}
			foreach ( var helper in helpers )
				if ( helper.IsValid() )
					helper.Host = Hero.GameObject;
		}

		Arrive();
		Bite( dt );
	}

	/// <summary>
	/// Drops each helper that has caught its host back to the body's own walk speed: from here it holds station on the
	/// host rather than flying to it.
	/// </summary>
	private void Arrive()
	{
		if ( !host.IsValid() || !host.Active ) return;

		foreach ( var helper in helpers )
		{
			if ( !helper.IsValid() || helper.Arrived ) continue;
			// Its station is the ring slot, not the host's origin, so the two offsets count toward the gap.
			var reach = helper.FollowDistance + helper.HoverHeight + 16f;
			if ( (helper.WorldPosition - host.WorldPosition).Length > reach ) continue;
			helper.Arrived = true;
			helper.Speed = bodySpeed;
		}
	}

	private void Send()
	{
		sent = true;
		downtime = Property( "HelperDowntimeDuration", 15.1f );
		var count = Math.Max( 1, (int)MathF.Round( Property( "HelperCount", 1f ) ) );
		var unit = DeadlockVData.Find( "scripts/npc_units.vdata" )?.Get( HelperUnit );
		var model = unit?.GetStringProperty( "m_sModelName" );
		var speed = unit?.GetFloatProperty( "m_flRunSpeed", 0f ) ?? 0f;
		if ( speed <= 0f ) speed = unit?.GetFloatProperty( "m_flWalkSpeed", 150f ) ?? 150f;
		var scale = unit?.GetFloatProperty( "m_flModelScale", 1f ) ?? 1f;

		// The send is the ability's own projectile (m_mapProjectileInfos.primary.m_flSpeed, 800): the spirit crosses
		// the cast range at that speed and only then falls in behind its host at the body's own 150.
		var launch = Slot.Data?.GetSubCollection( "m_mapProjectileInfos" )?.GetSubCollection( "primary" )
			?.GetFloatProperty( "m_flSpeed", 800f ) ?? 800f;
		var arm = Slot.Data?.GetFloatProperty( "m_flNewlySpawnedWaitTime", .5f ) ?? .5f;
		bodySpeed = speed;

		for ( var i = 0; i < count; i++ )
		{
			var body = new GameObject( true, "Familiar Helper" );
			var offset = Rotation.FromYaw( i * 360f / count ).Forward * 32f;
			body.WorldPosition = Hero.WorldPosition + offset + Vector3.Up * 48f;

			if ( !string.IsNullOrWhiteSpace( model ) )
			{
				var renderer = body.Components.Create<ModelRenderer>();
				renderer.Model = Model.Load( DeadlockMounts.Path( model ) );
				renderer.WorldScale = Vector3.One * scale;
			}

			var summon = body.Components.Create<DeadlockSummon>();
			summon.Owner = Hero;
			summon.Host = host;
			summon.Index = i;
			summon.Speed = MathF.Max( speed, launch );
			summon.FollowDistance = 72f;
			summon.HoverHeight = 48f;
			summon.ArmDelay = arm;
			helpers.Add( summon );

			if ( i == 0 )
			{
				// A freshly sent spirit has nothing in its aura yet: the ring starts in its passive form.
				auraBody = body;
				auraOn = false;
				aura = Play( Slot.Data?.GetStringProperty( "m_AuraInactiveParticle" ), body.WorldPosition, Rotation.Identity, true, parent: body );
			}
			Play( Slot.Data?.GetStringProperty( "m_HelperCreateParticle" ), body.WorldPosition, Rotation.Identity, false, parent: body );
			PlaySound( Slot.Data?.GetStringProperty( "m_strHelperSpawnSound" ), body.WorldPosition );
		}
	}

	/// <summary>What the host carries while a helper rides it.</summary>
	private void Infest( float dt )
	{
		var duration = MathF.Min( left, .5f );
		if ( !attached )
		{
			attached = true;
			PlaySound( Slot.Data?.GetStringProperty( "m_strHelperBuffSound" ), host.WorldPosition );
		}

		if ( HostIsHero() )
		{
			DeadlockStatus.Apply( host, new DeadlockStatusSpec
			{
				Attacker = Hero.GameObject,
				Name = Slot.Key,
				Duration = duration,
				MoveSpeed = Property( "BonusMoveSpeed", 3f * DeadlockHeroData.UnitsPerMeter ),
				TechResistPercent = Property( "TechArmorGain", 12f ),
				Particle = Slot.Data?.GetStringProperty( "m_InfestedHeroParticle" ),
			} );
			return;
		}

		DeadlockStatus.Apply( host, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Key,
			Duration = duration,
			DamageTakenPercent = -Property( "InfestDamageTakenPercent", 30f ),
			HealPerSecond = Scaled( "InfestHeal", Property( "InfestHeal", 8f ) ) / MathF.Max( Property( "InfestHealInterval", 2f ), .1f ),
			TickInterval = MathF.Max( Property( "InfestHealInterval", 2f ), .1f ),
			Particle = Slot.Data?.GetStringProperty( "m_InfestedParticle" ),
		} );

		healCarry -= dt;
		if ( healCarry > 0f ) return;
		healCarry = MathF.Max( Property( "InfestHealInterval", 2f ), .1f );
		Play( Slot.Data?.GetStringProperty( "m_HealParticle" ), host.WorldPosition, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strHelperHealTroopSound" ), host.WorldPosition );
	}

	/// <summary>Each helper bites one enemy in its own aura on the ability's tick.</summary>
	private void Bite( float dt )
	{
		bite -= dt;
		if ( bite > 0f ) return;
		bite = MathF.Max( Property( "TickRate", .2f ), .05f );

		var radius = Property( "AuraRadius", 10f * DeadlockHeroData.UnitsPerMeter );
		var height = Property( "AuraAttackHeight", 10f * DeadlockHeroData.UnitsPerMeter );
		var damage = Property( "Damage", 20f );

		foreach ( var helper in helpers )
		{
			if ( !helper.IsValid() || !helper.Armed ) continue;
			if ( Nearest( helper.WorldPosition, radius, height ) is not { } victim )
			{
				watching.Remove( helper.GameObject );
				continue;
			}

			// The spirit calls the body out once, when it first comes into its aura, not on every bite.
			if ( watching.Add( helper.GameObject ) )
				PlaySound( Slot.Data?.GetStringProperty( "m_strHelperFoundEnemySound" ), helper.WorldPosition );

			helper.Strike( victim, damage );
			Play( Slot.Data?.GetStringProperty( "m_DamageParticle" ), victim.WorldPosition, Rotation.Identity, false );
			PlaySound( Slot.Data?.GetStringProperty( "m_strHelperShootSound" ), victim.WorldPosition );
		}

		ShowAura( watching.Count > 0 );
	}

	/// <summary>The ring under the spirits: the hunting one while any of them holds a body, the passive one otherwise.</summary>
	private void ShowAura( bool hunting )
	{
		if ( hunting == auraOn || !auraBody.IsValid() ) return;
		auraOn = hunting;
		DeadlockHero.StopEffect( ref aura );
		aura = Play( Slot.Data?.GetStringProperty( hunting ? "m_AuraIndicatorParticle" : "m_AuraInactiveParticle" ),
			auraBody.WorldPosition, Rotation.Identity, true, parent: auraBody );
	}

	private GameObject Nearest( Vector3 from, float radius, float height )
	{
		GameObject best = null;
		var closest = float.MaxValue;
		foreach ( var unit in Hero.Scene.FindInPhysics( new Sphere( from, radius ) ) )
		{
			if ( !unit.IsValid() || unit == Hero.GameObject || Hero.GameObject.IsDescendant( unit ) ) continue;
			if ( unit.GetComponentInParent<Component.IDamageable>() is null ) continue;
			if ( height > 0f && unit.WorldPosition.z - from.z > height ) continue;
			if ( !IsEnemy( unit ) ) continue;

			var distance = (unit.WorldPosition - from).Length;
			if ( distance >= closest || distance > radius ) continue;
			closest = distance;
			best = unit;
		}
		return best;
	}

	/// <summary>
	/// The friendly unit the cast sends its spirits to: the one under the aim when it stands in reach, else the
	/// nearest friendly unit the cone catches, else the caster (the ability allows casting on itself).
	/// </summary>
	private GameObject FriendlyUnit( SceneTraceResult aim )
	{
		var range = Property( "AbilityCastRange", 45f * DeadlockHeroData.UnitsPerMeter );
		var cone = Slot.Data?.GetFloatProperty( "m_flTargetingConeAngle", 35f ) ?? 35f;

		if ( aim.GameObject.IsValid() && !IsEnemy( aim.GameObject ) &&
			(aim.GameObject == Hero.GameObject || aim.GameObject.GetComponentInParent<Component.IDamageable>() is not null) &&
			(aim.GameObject.WorldPosition - Hero.WorldPosition).Length <= range )
			return aim.GameObject;

		GameObject best = null;
		var closest = range;
		foreach ( var unit in Hero.Scene.FindInPhysics( new Sphere( Hero.WorldPosition, range ) ) )
		{
			if ( !unit.IsValid() || Hero.GameObject.IsDescendant( unit ) ) continue;
			if ( unit.GetComponentInParent<Component.IDamageable>() is null || IsEnemy( unit ) ) continue;
			var to = unit.WorldPosition - Hero.WorldPosition;
			if ( to.Length < 1f || to.Length > closest ) continue;
			if ( MathF.Abs( MathX.DeltaDegrees( DeadlockHero.YawOf( to ), Hero.EyeAngles.yaw ) ) > cone * .5f ) continue;
			closest = to.Length;
			best = unit;
		}
		return best ?? Hero.GameObject;
	}

	private bool HostIsHero() => host.IsValid() && host.GetComponentInParent<DeadlockHero>() is { Active: true };

	public override void End()
	{
		DeadlockHero.StopEffect( ref aura );
		watching.Clear();
		auraBody = null;
		auraOn = false;
		attached = false;
		foreach ( var helper in helpers )
		{
			if ( !helper.IsValid() ) continue;
			Play( Slot.Data?.GetStringProperty( "m_HelperDestroyParticle" ), helper.WorldPosition, Rotation.Identity, false );
			helper.Finish( DeadlockSummonEnd.Dismissed );
		}
		helpers.Clear();
		host = null;
		left = 0f;
	}
}
