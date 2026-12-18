using System;
using Sandbox.Npcs;

namespace Deadlock;

public sealed partial class DeadlockCapturePoint
{
	public sealed class EscortProfile
	{
		public float Health { get; set; }
		public float Walk { get; set; }
		public float Run { get; set; }
		public float Close { get; set; }
		public float Far { get; set; }
		public float Enemy { get; set; }
		public float Goal { get; set; }
		public float Radius { get; set; }
		public float Recovery { get; set; }
		public float RecoveryGrowth { get; set; }
		public float TrooperRecovery { get; set; }
		public float TrooperGrowth { get; set; }

		internal bool Valid => Health is > 0 and <= 100000 && Walk > 0 && Run >= Walk && Run <= 1500 &&
			Close > 0 && Far > Close && Far <= 5000 && Enemy is > 0 and <= 5000 && Goal is > 0 and <= 5000;
	}

	[Property] public EscortProfile Profile { get; set; }
	public MountedLaneTrooper Escort { get; private set; }
	public int EscortTeam { get; private set; }
	public float Pace { get; private set; }
	public bool Holding { get; private set; }
	private float scanTime, started;
	private DeadlockPracticeTarget[] objectives;
	private bool delivered;
	private float nextDelivery;

	private void Retire()
	{
		if ( Networking.IsHost && Escort.IsValid() ) Escort.GameObject.Destroy();
		Escort = null;
		EscortTeam = 0;
		objectives = null;
		Holding = false;
		scanTime = 0;
	}

	// One practice escort per point. The receiving mode can provide its own
	// team resolver. Only the two factions with a lane direction can deploy.
	private void Deploy()
	{
		if ( Team is not (2 or 3) || Profile is not { Valid: true } p ) return;
		var slug = Team == 2 ? "heavy_trooper_ally" : "heavy_trooper";
		if ( PrefabFile.Load( DeadlockMounts.Path( $"entities/npcs/{slug}.prefab" ) ) is not { } prefab ) return;
		var center = Volume.WorldTransform.PointToWorld( Volume.Model.PhysicsBounds.Center );
		var direction = Team == 2 ? Vector3.Left : Vector3.Right;
		for ( int i = 0; i < 5; i++ )
		{
			var at = center + (i == 4 ? Vector3.Zero : Rotation.FromYaw( i * 90 ) * direction * 96);
			var floor = Scene.Trace.Ray( at + Vector3.Up * 48, at + Vector3.Down * 384 )
				.WithoutTags( "trigger", "player", "npc" ).Run();
			if ( !floor.Hit || floor.StartedSolid || floor.Normal.z < .75f ) continue;
			var origin = floor.EndPosition + Vector3.Up;
			var room = Scene.Trace.Box( new Vector3( 40, 40, 96 ), origin + Vector3.Up * 49, origin + Vector3.Up * 50 )
				.WithoutTags( "trigger" ).Run();
			if ( room.StartedSolid || room.Hit ) continue;
			var go = GameObject.Clone( prefab, new CloneConfig
			{
				Transform = new Transform( origin, Rotation.LookAt( direction ) ), StartEnabled = false
			} );
			if ( !go.IsValid() ) return;
			if ( go.GetComponent<MountedLaneTrooper>( true ) is not { } unit ) { go.Destroy(); return; }
			unit.Health = unit.MaxHealth = p.Health;
			unit.SpeedVariation = 0;
			unit.AssignEscort( this );
			if ( !go.NetworkSpawn( true, null ) ) { go.Destroy(); return; }
			Retire();
			Escort = unit;
			EscortTeam = unit.MapTeam;
			delivered = true;
			foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
				if ( hero.Active ) ResolveTeam( hero.GameObject );
			foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
				if ( pc.Active ) ResolveTeam( pc.GameObject );
			Pace = p.Walk;
			if ( unit.Movement.IsValid() )
			{
				unit.Movement.WalkSpeed = p.Walk;
				unit.Movement.RunSpeed = p.Run;
			}
			objectives = Scene.GetAllComponents<DeadlockPracticeTarget>()
				.Where( t => t.DefendsArea && t.GetComponent<DeadlockEntity>()?.Get( "teamnumber" ) == (Team == 2 ? "3" : "2") )
				.ToArray();
			return;
		}
	}

	// One delivery per capture. A blocked landing or failed spawn must not hollow
	// the reward for the whole cycle, so retry until the point opens again.
	private void TryDeliver()
	{
		if ( delivered || Escort.IsValid() || Team is not (2 or 3) || !Volume.IsValid() ||
			Profile is not { Valid: true } || Time.Now < nextDelivery ) return;
		nextDelivery = Time.Now + 1f;
		Deploy();
	}

	private int ResolveTeam( GameObject pawn )
	{
		int team = Teams?.Invoke( pawn ) ?? 2;
		var stance = team <= 0 ? Disposition.Neutral : team == EscortTeam ? Disposition.Friendly : Disposition.Hostile;
		if ( Escort.GetDisposition( pawn ) != stance ) Escort.SetRelationship( pawn, stance, 10 );
		return team;
	}

	private void TickEscort()
	{
		if ( !Escort.Active || Escort.Health <= 0 || Profile is not { Valid: true } p ) { Retire(); return; }
		scanTime += Time.Delta;
		if ( scanTime < .2f ) return;
		float dt = Math.Min( .4f, scanTime );
		scanTime = 0;
		var at = Escort.WorldPosition;
		float nearest = float.MaxValue;
		bool enemy = false;
		float minutes = Math.Clamp( (Time.Now - started) / 60f, 0, 120 );
		float Amount( float rate, float growth )
		{
			float value = rate + minutes * growth;
			return value is > 0 and <= 100 ? value * dt : 0;
		}
		var heal = Amount( p.Recovery, p.RecoveryGrowth );
		void Visit( GameObject pawn, DeadlockHero hero )
		{
			var team = ResolveTeam( pawn );
			if ( team <= 0 ) return;
			var distance = pawn.WorldPosition.Distance( at );
			if ( team != EscortTeam ) { enemy |= distance <= p.Enemy; return; }
			nearest = Math.Min( nearest, distance );
			if ( hero.IsValid() && distance <= p.Radius ) hero.Heal( heal );
		}
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
			if ( hero.Active && !hero.KnockedOut ) Visit( hero.GameObject, hero );
		foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
			if ( DeadlockSouls.Eligible( pc ) && pc.GetComponent<DeadlockHero>() is null )
				Visit( pc.GameObject, null );

		Escort.Health = Math.Min( Escort.MaxHealth, Escort.Health + heal );
		if ( p.Radius is > 0 and <= 5000 )
		{
			float amount = Amount( p.TrooperRecovery, p.TrooperGrowth );
			foreach ( var other in Scene.GetAllComponents<MountedLaneTrooper>() )
				if ( other != Escort && other.Active && other.Health > 0 && other.Faction == Escort.Faction &&
					other.WorldPosition.DistanceSquared( at ) <= p.Radius * p.Radius )
					other.Health = Math.Min( other.MaxHealth, other.Health + amount );
		}
		Pace = !enemy && nearest <= p.Close ? p.Run : p.Walk;
		Holding = nearest > p.Far;
		foreach ( var objective in objectives )
		{
			if ( !objective.IsValid() || !objective.Active || objective.DamageTaken >= objective.TotalHealth ||
				objective.WorldPosition.DistanceSquared( at ) > p.Goal * p.Goal || !objective.InsideShield( Escort.GameObject ) ) continue;
			var hit = Scene.Trace.Ray( Escort.EyePosition, objective.WorldPosition + Vector3.Up * 48 )
				.IgnoreGameObjectHierarchy( Escort.GameObject ).IgnoreGameObjectHierarchy( objective.GameObject ).WithoutTags( "trigger" ).Run();
			if ( hit.Hit || hit.StartedSolid ) continue;
			Holding = true;
			((IDamageable)objective).OnDamage( new DamageInfo { Attacker = Escort.GameObject, Damage = Escort.ContactDamage * dt /
				Math.Max( .25f, Escort.RecoveryTime ), Position = objective.WorldPosition } );
			break;
		}
	}
}
