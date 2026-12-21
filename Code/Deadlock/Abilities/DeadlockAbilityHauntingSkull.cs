using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// Necro's Haunting Skull (ability_necro_hauntingskull): a jar thrown at the game's speed (900, no gravity) that
/// breaks where it lands and lets SkullCount (4) skulls out of it. Each skull picks the nearest enemy within
/// TargetSearchRadius (7m) of the break, flies at it and hits once for Damage (16, spirit-scaled), living at most
/// SkullLifetime (10) as the game's own skull model (m_SkullModel) at m_flSkullScale (1), wearing the jar's break,
/// the skull's flight (m_SkullLoopSound while it hunts) and its hit particle, and calling m_SkullHitSound where it
/// lands. A skull that is killed ends on m_SkullKilledSound and one whose SkullLifetime runs out on
/// m_SkullLoopEndSound, both leaving m_SkullExplodeParticle where the body comes apart. The bite throws the body it
/// strikes up at m_flTargetHitUpVelocity (60). A skull is a body of its own - its
/// SummonHealth (20) is health something can take before the lifetime runs out. What dies near the caster leaves the
/// parts a cast is paid out of (<see cref="DeadlockSkullPickup"/>), and the cast costs the whole jar (ResourceCost
/// 120, <see cref="DeadlockSkullParts"/>). The game's skulls also live on the caster's summons, which this mount does
/// not run.
/// </summary>
public sealed class DeadlockAbilityHauntingSkull : DeadlockAbilityProjectile
{
	private readonly List<(DeadlockSummon Body, GameObject Target, DeadlockSoundVoice Voice)> skulls = [];
	private bool burst;

	public DeadlockAbilityHauntingSkull( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Jar of Dead";

	protected override bool HasPayload => true;

	protected override float ThrowGravityScale => 0f;

	protected override float LifeTime => 2.5f;

	public override bool Cast( SceneTraceResult aim )
	{
		// The entry sets AbilityResourceCost 0 and carries its pool instead: ResourceCost (120) is the price of a
		// cast and a full jar is the only readiness, the way the curse spends Silver's bar.
		if ( Hero.GameObject.GetComponent<DeadlockSkullParts>() is not { Full: true } ) return false;
		if ( !base.Cast( aim ) ) return false;
		DeadlockSkullParts.Spend( Hero );
		return true;
	}

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		Play( Slot.Data?.GetStringProperty( "m_JarExplodeParticle" ), at, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetSubCollection( "m_mapProjectileInfos" )?.GetSubCollection( "primary" )?.GetStringProperty( "m_DetonateSound" ), at );

		if ( projectile.IsValid() ) projectile.Destroy();
		StopLoops();

		burst = true;

		var reach = Property( "TargetSearchRadius", 7f * DeadlockHeroData.UnitsPerMeter );
		var spawn = Property( "SpawnRadius", 2f * DeadlockHeroData.UnitsPerMeter );
		var count = Math.Max( 1, (int)Property( "SkullCount", 4f ) );
		var health = Scaled( "SummonHealth", Property( "SummonHealth", 20f ) );
		var lifetime = Property( "SkullLifetime", 10f );

		// Every skull picks its mark before any of them is a body: a skull is damageable itself, and one raised
		// first would be a candidate for the next one to fly at.
		var targets = new List<GameObject>();
		for ( var i = 0; i < count; i++ )
		{
			if ( NearestEnemy( at, reach, i ) is not { } mark ) break;
			targets.Add( mark );
		}

		for ( var i = 0; i < targets.Count; i++ )
		{
			var offset = Rotation.FromYaw( i * 360f / count ).Forward * spawn;
			var skull = new GameObject( true, "Skull" );
			skull.WorldPosition = at + offset;
			if ( Slot.Data?.GetStringProperty( "m_SkullModel" ) is { Length: > 0 } model )
			{
				var renderer = skull.Components.Create<ModelRenderer>();
				renderer.Model = Model.Load( DeadlockMounts.Path( model ) );
				renderer.WorldScale = Vector3.One * Slot.Data.GetFloatProperty( "m_flSkullScale", 1f );
			}

			// A skull is a body of its own: a small hull the physics world reports, so what the game gives it
			// SummonHealth for can be taken before its SkullLifetime runs out.
			var hull = skull.Components.Create<SphereCollider>();
			hull.Radius = 12f;

			var body = skull.Components.Create<DeadlockSummon>();
			body.Owner = Hero;
			body.HoldPoint = skull.WorldPosition;
			body.MaxHealth = body.Health = health;
			body.Lifetime = lifetime;

			Play( Slot.Data?.GetSubCollection( "m_mapProjectileInfos" )?.GetSubCollection( "primary" )?.GetStringProperty( "m_particle" ),
				skull.WorldPosition, Rotation.Identity, false, parent: skull );

			var voice = Loop( Slot.Data?.GetStringProperty( "m_SkullLoopSound" ), skull, skull.WorldPosition );
			body.Ended = ( _, reason ) => SkullEnded( skull, reason, voice );
			skulls.Add( (body, targets[i], voice) );
		}
	}

	public override void Tick( float dt )
	{
		if ( !burst )
		{
			base.Tick( dt );
			return;
		}

		for ( var i = skulls.Count - 1; i >= 0; i-- )
		{
			var (body, target, voice) = skulls[i];
			if ( !body.IsValid() || !body.GameObject.IsValid() )
			{
				voice?.Stop();
				skulls.RemoveAt( i );
				continue;
			}

			// Its mark is gone, so the skull it was sent for has nothing left to hunt.
			if ( !target.IsValid() )
			{
				body.Finish( DeadlockSummonEnd.Dissipated );
				skulls.RemoveAt( i );
				continue;
			}

			var skull = body.GameObject;
			var toward = target.WorldPosition + Vector3.Up * 32f - skull.WorldPosition;
			var step = toward.Normal * ThrowSpeed * dt;
			skull.WorldPosition = step.Length >= toward.Length ? target.WorldPosition + Vector3.Up * 32f : skull.WorldPosition + step;

			if ( (skull.WorldPosition - (target.WorldPosition + Vector3.Up * 32f)).Length < 16f )
			{
				// The bite spends the skull's hunt but not the skull: the game's skulls are summons with health of
				// their own that survive their hit, so it stands where it struck until its life runs out.
				Bite( target, voice );
				skulls.RemoveAt( i );
			}
		}

		if ( skulls.Count == 0 )
			Finish();
	}

	public override void End()
	{
		foreach ( var (body, _, voice) in skulls )
		{
			voice?.Stop();
			body.Finish( DeadlockSummonEnd.Dismissed );
		}
		skulls.Clear();
		burst = false;
		base.End();
	}

	/// <summary>
	/// What one skull's ending sounds like. The entry names a cue for a kill and one for the loop's end, and one
	/// dissipate particle for the body coming apart, which every ending that takes the body shares.
	/// </summary>
	private void SkullEnded( GameObject skull, DeadlockSummonEnd reason, DeadlockSoundVoice voice )
	{
		voice?.Stop();
		if ( !skull.IsValid() || reason == DeadlockSummonEnd.Dismissed ) return;

		var cue = reason switch
		{
			DeadlockSummonEnd.Killed => Slot.Data?.GetStringProperty( "m_SkullKilledSound" ),
			DeadlockSummonEnd.Expired => Slot.Data?.GetStringProperty( "m_SkullLoopEndSound" ),
			_ => null,
		};

		PlaySound( cue, skull.WorldPosition );

		// A skull outlives the caster it lost, and its particle rides the caster's own effect plumbing.
		if ( Hero.IsValid() )
			Play( Slot.Data?.GetStringProperty( "m_SkullExplodeParticle" ), skull.WorldPosition, Rotation.Identity, false );
	}

	private void Bite( GameObject target, DeadlockSoundVoice voice )
	{
		voice?.Stop();
		Play( Slot.Data?.GetStringProperty( "m_SkullHitParticle" ), target.WorldPosition + Vector3.Up * 32f, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_SkullHitSound" ), target.WorldPosition + Vector3.Up * 32f );
		var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = Scaled( "Damage", Slot.Damage ) };
		hit.Tags.Add( "ability" );
		DeadlockStatus.ScaleIncoming( target, hit );
		// A body the bite kills leaves its parts through its own death report, not here.
		target.GetComponentInParent<Component.IDamageable>().OnDamage( hit );

		// The hit throws the struck body up at m_flTargetHitUpVelocity (60), the game's own recoil.
		var up = Slot.Data?.GetFloatProperty( "m_flTargetHitUpVelocity", 60f ) ?? 60f;
		if ( up > 0f ) Toss( target, Vector3.Up * up );
	}

	/// <summary>The enemy a skull goes after: the nearest one around the break, each skull taking its own.</summary>
	private GameObject NearestEnemy( Vector3 at, float reach, int skip )
	{
		var found = new List<(GameObject Unit, float Distance)>();
		foreach ( var target in Hero.Scene.FindInPhysics( new Sphere( at, reach ) ) )
		{
			if ( !target.IsValid() || target == Hero.GameObject || Hero.GameObject.IsDescendant( target ) ) continue;
			if ( target.GetComponentInParent<Component.IDamageable>() is null || !IsEnemy( target ) ) continue;
			found.Add( (target, (target.WorldPosition - at).Length) );
		}
		if ( found.Count == 0 ) return null;

		found.Sort( (a, b) => a.Distance.CompareTo( b.Distance ) );
		return found[skip % found.Count].Unit;
	}
}
