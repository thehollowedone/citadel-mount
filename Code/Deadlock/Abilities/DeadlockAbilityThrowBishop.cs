namespace Deadlock;

/// <summary>
/// Chessmaster's Throw Bishop (ability_chessmaster_throwbishop): a lob at the game's own projectile speed (1400)
/// and gravity scale (1.5) that bursts on the first thing it touches for Damage (25, spirit-scaled) in its Radius
/// (3.5m), slowing what it catches by FadingSlowPercent (30) for SlowDuration (3). The bishop piece it lands then
/// stands on the square it hit as its own npc unit (citadel_chesspiece_bishop, models/particle/blend/
/// chessmaster_chesspiece_bishop.vmdl, which the data gives no health and no damage taken), striking what it
/// reaches for ImpactDamage (70, spirit-scaled at 2) out to ImpactRadius (2.5m) on the piece's MoveCooldown (3).
/// MaxPieces (1) leaves one piece in play: the throw that lands another takes the last one with it. The piece's own
/// ground tiles are not built. The BulletResist (25) and TechResist (50) the entry registers on m_SummonModifier are
/// the piece's, and the unit the data ships it as (citadel_chesspiece_bishop) takes no damage, so nothing wears them.
/// </summary>
public sealed class DeadlockAbilityThrowBishop : DeadlockAbilityProjectile
{
	private const string PieceUnit = "citadel_chesspiece_bishop";

	public DeadlockAbilityThrowBishop( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Bishop";

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		DamageArea( at, Property( "Radius", 3.5f * DeadlockHeroData.UnitsPerMeter ),
			Scaled( "Damage", Slot.Damage ), status: Slow );
		PlacePiece( at );
		Finish();
	}

	private void PlacePiece( Vector3 at )
	{
		var data = Slot.Data;
		var ground = Hero.Scene.Trace.Ray( at + Vector3.Up * 64f, at + Vector3.Down * 256f )
			.IgnoreGameObjectHierarchy( Hero.GameObject )
			.Run();
		var square = ground.Hit ? ground.EndPosition : at;

		foreach ( var previous in Hero.Scene.GetAllComponents<DeadlockSummon>() )
			if ( previous.IsValid() && previous.Owner == Hero && previous.Unit == PieceUnit )
				previous.Finish( DeadlockSummonEnd.Dismissed );

		var piece = DeadlockSummon.Spawn( Hero, PieceUnit, square, "Bishop" );
		piece.HoldPoint = square;
		piece.Damage = Scaled( "ImpactDamage", Property( "ImpactDamage", 70f ) );
		piece.Reach = Property( "ImpactRadius", 2.5f * DeadlockHeroData.UnitsPerMeter );
		piece.AttackInterval = Property( "MoveCooldown", 3f );
		piece.Chase = false;
		piece.HoverHeight = 0f;

		Play( data?.GetStringProperty( "m_SpawnParticle" ), square, Rotation.Identity, false );
		PlaySound( data?.GetStringProperty( "m_strCastSound" ), square );
	}

	// The thrown piece slows what it lands on by its FadingSlowPercent, whose duration is the ability's own
	// SlowDuration rather than the slow modifier's.
	private DeadlockStatusSpec Slow => new()
	{
		Attacker = Hero.GameObject,
		Name = Slot.Key,
		Duration = Property( "SlowDuration", 3f ),
		SlowPercent = Property( "FadingSlowPercent", 30f ),
	};
}
