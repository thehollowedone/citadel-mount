using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// A cast that owns an area for a while: the game drops its volume (the ability's Radius, in reach of the cast,
/// after its own AbilityCastDelay) and it lasts the ability's duration, growing over its GrowTime. On its cadence
/// (the game's aura modifiers re-apply for half a second at a time) the zone hands the units inside to the cast in
/// two groups - the caster's own team and everything else that can take a hit - for the aura specs the game
/// re-applies while they stand in it. The game's blocker volumes physically hold enemies in or out; nothing here
/// blocks movement, only the statuses the consumer's auras carry.
/// </summary>
public abstract class DeadlockAbilityZone : DeadlockAbility
{
	private GameObject volume;
	private GameObject shape;
	private DeadlockParticleEffect zoneEffect;
	private Vector3 center;
	private float life;
	private float pending;
	private float scale;
	private float nextAura;
	private bool placed;
	private readonly List<GameObject> friendly = [];
	private readonly List<GameObject> enemy = [];

	protected DeadlockAbilityZone( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	/// <summary>What the zone is called in the scene.</summary>
	protected virtual string ZoneName => "Zone";

	/// <summary>The zone's own model, a mounted path (the game's blocker model).</summary>
	protected virtual string ZoneModel => null;

	/// <summary>The zone's own particle, played at its center.</summary>
	protected virtual string ZoneParticle => null;

	/// <summary>The one-shot the zone puts down with (the resupply canister's m_DeployParticleFriendly).</summary>
	protected virtual string ZoneDeployParticle => null;

	/// <summary>The cue the zone's placement makes (the resupply canister's m_strDeploySound).</summary>
	protected virtual string ZoneDeploySound => null;

	/// <summary>How far out the zone reaches (the ice dome's Radius, the resupply's HealRadius).</summary>
	protected virtual float ZoneRadius => Property( "Radius" );

	/// <summary>
	/// How long the zone stands: the ability's own AbilityDuration, or the length the game keeps the zone under
	/// another name (the standard's FlagDuration is 12 where the ability's AbilityDuration is 10).
	/// </summary>
	protected virtual float ZoneDuration => Slot.Duration;

	/// <summary>The body the zone put down, for a cast that puts more on it (the rats a standard sends out).</summary>
	protected GameObject ZoneBody => volume;

	/// <summary>Seconds between applications of the aura (the game's aura modifiers last half a second).</summary>
	protected virtual float ZoneInterval => 0.5f;

	public override bool Cast( SceneTraceResult aim )
	{
		var radius = ZoneRadius;
		if ( radius <= 0f || ZoneDuration <= 0f ) return false;

		var across = (aim.EndPosition - Hero.WorldPosition).WithZ( 0f );
		var range = Property( "AbilityCastRange", radius );
		center = across.Length > range && across.Length > 1f ? Hero.WorldPosition + across.Normal * range : aim.EndPosition;
		pending = Property( "AbilityCastDelay" );
		life = ZoneDuration;
		scale = 0f;
		nextAura = 0f;
		placed = false;
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		// The game casts its zone after its own delay; until then nothing is out there yet.
		if ( !placed )
		{
			pending -= dt;
			if ( pending > 0f ) return;
			Appear();
			placed = true;
		}

		if ( volume is null || !volume.IsValid() )
		{
			Finish();
			return;
		}

		life -= dt;
		if ( life <= 0f )
		{
			Finish();
			return;
		}

		if ( scale < 1f )
		{
			scale = MathF.Min( 1f, scale + dt / MathF.Max( Property( "GrowTime", 0.2f ), 0.01f ) );
			if ( shape.IsValid() )
				shape.WorldScale = Vector3.One * scale;
		}

		nextAura -= dt;
		if ( nextAura > 0f ) return;
		nextAura = ZoneInterval;

		friendly.Clear();
		enemy.Clear();
		Split( friendly, enemy );
		Aura( friendly, enemy );
	}

	public override void End()
	{
		DeadlockHero.StopEffect( ref zoneEffect );
		shape = null;
		if ( volume.IsValid() )
			volume.Destroy();
		volume = null;
	}

	/// <summary>The zone's aura, applied on its cadence to the two groups inside: the caster's team, and the rest.</summary>
	protected abstract void Aura( List<GameObject> friendly, List<GameObject> enemy );

	/// <summary>Puts the zone down: its model and particle, at the cast's point.</summary>
	private void Appear()
	{
		volume = new GameObject( true, ZoneName );
		volume.WorldPosition = center;

		var model = ZoneModel;
		if ( !string.IsNullOrWhiteSpace( model ) )
		{
			var shard = new GameObject( true, "Volume" );
			shard.SetParent( volume, false );
			shard.WorldPosition = center;
			shard.Components.Create<ModelRenderer>().Model = Model.Load( DeadlockMounts.Path( model ) );
			shape = shard;
		}
		var particle = ZoneParticle;
		if ( !string.IsNullOrWhiteSpace( particle ) )
			zoneEffect = Play( particle, center, Rotation.Identity, false, parent: volume );

		Play( ZoneDeployParticle, center, Rotation.Identity, false );
		PlaySound( ZoneDeploySound, center );
	}

	/// <summary>
	/// The units inside the zone, by the package's read of teams: the lane troopers' own map team, the ledger's for
	/// the players' heroes, and nothing for any other unit - those read as the other side, the way the area hits
	/// treat everything that isn't the caster.
	/// </summary>
	private void Split( List<GameObject> friendly, List<GameObject> enemy )
	{
		var team = TeamOf( Hero.GameObject );
		foreach ( var unit in Hero.Scene.FindInPhysics( new Sphere( volume.WorldPosition, ZoneRadius ) ) )
		{
			if ( !unit.IsValid() || unit.GetComponentInParent<Component.IDamageable>() is null ) continue;
			if ( TeamOf( unit ) == team && team > 0 )
				friendly.Add( unit );
			else if ( unit != Hero.GameObject && !Hero.GameObject.IsDescendant( unit ) )
				enemy.Add( unit );
		}
	}

	/// <summary>A unit's team, 0 for no team this package can see (which reads as the caster's other side).</summary>
	private static int TeamOf( GameObject unit )
	{
		if ( unit.GetComponentInParent<MountedLaneTrooper>() is { } trooper && trooper.EffectiveTeam is 2 or 3 )
			return trooper.EffectiveTeam;
		if ( unit.GetComponentInParent<DeadlockHero>() is { Active: true } )
			return unit.Scene.GetSystem<DeadlockSoulLedger>() is { } ledger ? ledger.Team( unit ) : 0;
		return 0;
	}
}
