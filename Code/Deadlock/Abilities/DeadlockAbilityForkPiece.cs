using System;

namespace Deadlock;

/// <summary>
/// The Chessmaster's Fork (ability_chessmaster_forkpiece): the piece is thrown at the game's own projectile speed (850,
/// lifted 100) and forks where it lands, hitting the nearest enemy there for Damage (50, spirit-scaled) and the next
/// nearest within a fork's reach for the same, wearing the game's fork particle and its hit, fork and expire cues. The
/// piece stays where it forks as a body of its own, the rook it wears (models/particle/blend/chessmaster_chesspiece_rook
/// .vmdl) and the SummonHealth (100) the game gives it, so what it hit on the way down can be hit again by whoever
/// comes for it. The ground aura is not built. The CombatBarrier (100) the thrower's buff modifier registers is left
/// out too: its BuffDuration is 0, so the data gives the barrier no life to run for.
/// </summary>
public sealed class DeadlockAbilityForkPiece : DeadlockAbilityProjectile
{
	private const float ForkReach = 6f * DeadlockHeroData.UnitsPerMeter;
	private const string PieceModel = "models/particle/blend/chessmaster_chesspiece_rook.vmdl";

	public DeadlockAbilityForkPiece( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Fork Piece";

	protected override bool HasPayload => Property( "Damage" ) > 0f;

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		Play( Slot.Data?.GetStringProperty( "m_ForkParticle" ), at, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strForkSound" ), at );
		PlaySound( Slot.Data?.GetStringProperty( "m_strHitConfirmationSound" ), at );

		var damage = Scaled( "Damage", Property( "Damage" ) );
		var forks = 0;
		foreach ( var unit in Hero.Scene.FindInPhysics( new Sphere( at, ForkReach ) ) )
		{
			if ( forks >= 2 ) break;
			if ( !unit.IsValid() || unit == Hero.GameObject || Hero.GameObject.IsDescendant( unit ) ) continue;
			if ( unit.GetComponentInParent<Component.IDamageable>() is not { } victim ) continue;
			if ( !IsEnemy( unit ) ) continue;

			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = unit.WorldPosition, Damage = damage };
			hit.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( unit, hit );
			victim.OnDamage( hit );
			forks++;
		}

		Stand( at );

		PlaySound( Slot.Data?.GetStringProperty( "m_strExpireSound" ), at );
		if ( projectile.IsValid() ) projectile.Destroy();
		DeadlockHero.StopEffect( ref trail );
		Finish();
	}

	/// <summary>
	/// The piece left standing where it forked: the rook the game ships with the SummonHealth (100) the ability names,
	/// as a body the physics world reports. It stands until something takes that health away, since the data names no
	/// life for it.
	/// </summary>
	private void Stand( Vector3 at )
	{
		var piece = new GameObject( true, "Fork Piece" );
		piece.WorldPosition = at;

		// The rook is the piece its sounds name (Chessmaster.Rook.*), and it wears the rook model the game ships.
		var renderer = piece.Components.Create<ModelRenderer>();
		renderer.Model = Model.Load( DeadlockMounts.Path( PieceModel ) );

		var hull = piece.Components.Create<BoxCollider>();
		hull.Scale = new Vector3( 32f, 32f, 48f );
		hull.Static = true;

		var body = piece.Components.Create<DeadlockSummon>();
		body.Owner = Hero;
		body.HoldPoint = at;
		body.MaxHealth = body.Health = Scaled( "SummonHealth", Property( "SummonHealth", 100f ) );
		body.Lifetime = Property( "SummonLifetime" );
	}
}
