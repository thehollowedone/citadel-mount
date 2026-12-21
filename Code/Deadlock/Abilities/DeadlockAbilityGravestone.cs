using System;

namespace Deadlock;

/// <summary>
/// Necro's Decree (citadel_ability_necro_gravestone): a gravestone comes down at the aimed ground within
/// AbilityCastRange (20m), landing after ExplodeDelay (0.23) for Damage (115, spirit-scaled) in ExplosionRadius
/// (6.5m), and stands there for the ability's AbilityDuration (16) wearing its deploy model with GravestoneHealth
/// (100) of its own, slowing everything in AuraRadius (8m) by SlowPercent (64) and raising SummonBurstCount (2)
/// shamblers a SummonFrequency (4) - the game's own npc_necro_skele bodies, 230 units a second, with SummonHealth
/// (180, spirit-scaled) and SummonMeleeDamage (40, spirit-scaled) for SummonLifetime (20). The game raises up to
/// MaxGravestones (3) of them and stacks a debuff per tick; one stone stands here, its aura re-applied on the game's
/// TickRate (0.4) for as long as it holds. Its BulletResist (12.5) is named by no modifier in the entry and has no
/// window, so nothing wears it here.
/// </summary>
public sealed class DeadlockAbilityGravestone : DeadlockAbility
{
	private const string ShamblerUnit = "npc_necro_skele";

	private Vector3 at;
	private float pending;
	private float left;
	private float carry;
	private float summonCarry;
	private bool landed;
	private DeadlockSummon stone;

	public DeadlockAbilityGravestone( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Scaled( "Damage", Slot.Damage ) <= 0f || Slot.Duration <= 0f ) return false;

		var ahead = (aim.EndPosition - Hero.WorldPosition).WithZ( 0f );
		var range = Property( "AbilityCastRange", 20f * DeadlockHeroData.UnitsPerMeter );
		at = ahead.Length > range ? Hero.WorldPosition + ahead.Normal * range : aim.EndPosition;

		var ground = Hero.Scene.Trace.Ray( at + Vector3.Up * 64f, at - Vector3.Up * 2000f )
			.IgnoreGameObjectHierarchy( Hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();
		if ( ground.Hit ) at = ground.EndPosition;

		pending = Property( "ExplodeDelay", 0.23f );
		left = Slot.Duration;
		carry = 0f;
		summonCarry = Property( "SummonInitialDelay", .3f );
		landed = false;
		Play( Slot.Data?.GetStringProperty( "m_CastWarningParticle" ), at, Rotation.Identity, false );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( !landed )
		{
			pending -= dt;
			if ( pending > 0f ) return;
			Land();
			landed = true;
			return;
		}

		left -= dt;
		if ( left <= 0f )
		{
			Finish();
			return;
		}

		carry -= dt;
		if ( carry <= 0f )
		{
			carry = MathF.Max( Property( "TickRate", 0.4f ), 0.05f );
			StatusArea( at, Property( "AuraRadius", 8f * DeadlockHeroData.UnitsPerMeter ), Slow );
		}

		// The stone keeps raising its dead while it stands: a burst every SummonFrequency.
		summonCarry -= dt;
		if ( summonCarry <= 0f )
		{
			summonCarry = MathF.Max( Property( "SummonFrequency", 4f ), 0.5f );
			Summon();
		}
	}

	public override void End()
	{
		landed = false;
		// The stone goes with the cast; the shamblers it raised keep their own SummonLifetime.
		if ( stone.IsValid() )
			stone.Finish( DeadlockSummonEnd.Dismissed );
		stone = null;
	}

	private void Land()
	{
		var stoneData = Slot.Data?.GetSubCollection( "m_GraveStoneModifier" );

		// The stone's own body: the ability names a deploy model for it and gives it health to stand on.
		var gravestone = new GameObject( true, "Gravestone" );
		gravestone.WorldPosition = at;
		if ( Slot.Data?.GetSubCollection( "m_deploymentInfo" )?.GetStringProperty( "m_previewModel" ) is { Length: > 0 } model )
			gravestone.Components.Create<ModelRenderer>().Model = Model.Load( DeadlockMounts.Path( model ) );

		var hull = gravestone.Components.Create<BoxCollider>();
		hull.Scale = new Vector3( 48f, 48f, 96f );
		hull.Static = true;

		stone = gravestone.Components.Create<DeadlockSummon>();
		stone.Owner = Hero;
		stone.HoldPoint = at;
		stone.MaxHealth = stone.Health = MathF.Max( 1f, Property( "GravestoneHealth", 100f ) );
		stone.Lifetime = left;

		Play( stoneData?.GetStringProperty( "m_GravestoneParticle" ), at, Rotation.Identity, false );
		PlaySound( stoneData?.GetStringProperty( "m_sAmbientLoopingSound" ), at );
		PlaySound( Slot.Data?.GetStringProperty( "m_strSummonGravestoneSound" ), at );
		Play( Slot.ImpactParticle, at, Rotation.Identity, false );
		DamageArea( at, Property( "ExplosionRadius", 6.5f * DeadlockHeroData.UnitsPerMeter ), Scaled( "Damage", Slot.Damage ) );

		Summon();
	}

	/// <summary>Raises one burst of the stone's shamblers around it.</summary>
	private void Summon()
	{
		var unit = DeadlockVData.Find( "scripts/npc_units.vdata" )?.Get( ShamblerUnit );
		var model = unit?.GetStringProperty( "m_sModelName" );
		var speed = unit?.GetFloatProperty( "m_flRunSpeed", 0f ) ?? 0f;
		if ( speed <= 0f ) speed = unit?.GetFloatProperty( "m_flWalkSpeed", 230f ) ?? 230f;

		var summon = Slot.Data?.GetSubCollection( "m_ZombieSummonModifier" );
		var count = Math.Max( 1, (int)Property( "SummonBurstCount", 2f ) );
		var search = Property( "SummonSearchRadius", 4f * DeadlockHeroData.UnitsPerMeter );

		for ( var i = 0; i < count; i++ )
		{
			var offset = Rotation.FromYaw( i * 360f / count ).Forward * 96f;
			var body = new GameObject( true, "Shambler" );
			body.WorldPosition = at + offset;

			if ( !string.IsNullOrWhiteSpace( model ) )
				body.Components.Create<ModelRenderer>().Model = Model.Load( DeadlockMounts.Path( model ) );

			var walker = body.Components.Create<DeadlockSummon>();
			walker.Owner = Hero;
			walker.Speed = speed;
			walker.Chase = true;
			walker.SightRange = MathF.Max( search, 12f * DeadlockHeroData.UnitsPerMeter );
			walker.Reach = 96f;
			walker.HoverHeight = 0f;
			walker.Damage = Scaled( "SummonMeleeDamage", Property( "SummonMeleeDamage", 40f ) );
			walker.AttackInterval = 1f;
			walker.MaxHealth = walker.Health = Scaled( "SummonHealth", Property( "SummonHealth", 180f ) );
			walker.Lifetime = Property( "SummonLifetime", 20f );
			walker.HitSound = summon?.GetSubCollection( "m_SummonModifier" )?.GetStringProperty( "m_sStartSound" );

			Play( summon?.GetStringProperty( "m_SummonParticle" ), body.WorldPosition, Rotation.Identity, false );
			PlaySound( summon?.GetSubCollection( "m_SummonModifier" )?.GetStringProperty( "m_sStartSound" ), body.WorldPosition );
		}
	}

	private DeadlockStatusSpec Slow => new()
	{
		Attacker = Hero.GameObject,
		Name = Slot.Key,
		Duration = Property( "SlowDuration", 1.25f ),
		SlowPercent = Property( "SlowPercent", 64f ),
	};
}
