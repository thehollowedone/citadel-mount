namespace Deadlock;

/// <summary>Resolved per spawn. A shared model can represent several different tiers.</summary>
public sealed class DeadlockNeutralProfile
{
	[Property] public string Key { get; set; }
	[Property] public float Reward { get; set; }
	[Property] public float RewardGrowth { get; set; }
	[Property] public string Skin { get; set; }
	[Property] public float Health { get; set; } = 142;
	[Property] public float Sight { get; set; } = 1500;
	[Property] public float Speed { get; set; } = 150;
	[Property] public float TurnRate { get; set; } = 180;
	[Property] public float Acceleration { get; set; } = 300;
	[Property] public float ReturnSpeed { get; set; } = 200;
	[Property] public float Tether { get; set; } = 300;
	[Property] public float HoldTime { get; set; } = 1;
	[Property] public float StrafeTime { get; set; } = 3;
	[Property] public float StrafeSpeed { get; set; }
	[Property] public float Preferred { get; set; } = 100;
	[Property] public bool NoMelee { get; set; }
	[Property] public bool OnlyMelee { get; set; }
	[Property] public bool Sleep { get; set; }
	[Property] public int Limit { get; set; }
	[Property] public float Reach { get; set; } = 150;
	[Property] public float MeleeDamage { get; set; } = 13.2f;
	[Property] public float Windup { get; set; } = .17f;
	[Property] public float Recovery { get; set; } = 1;
	[Property] public float Range { get; set; } = 1500;
	[Property] public float Damage { get; set; } = 2.657f;
	[Property] public float Cycle { get; set; } = .5f;
	[Property] public float TravelSpeed { get; set; } = 6000;
	[Property] public string Ability { get; set; }
	// The unit entry's own one-shots: the puff a camp unit leaves when it dies, and the cue its camp
	// plays as it spawns (Neutral.Camp.Spawn_Small/Medium/Large).
	[Property] public string DeathParticle { get; set; }
	[Property] public string SpawnSound { get; set; }
	[Property] public float Chance { get; set; }
	[Property] public float Delay { get; set; }
	[Property] public float Channel { get; set; }
	[Property] public float PostCast { get; set; }
	[Property] public float Cooldown { get; set; }
	[Property] public float Radius { get; set; }
	[Property] public float Power { get; set; }
	[Property] public float Dps { get; set; }
	[Property] public float Interval { get; set; }
	[Property] public int VolleySize { get; set; }
	[Property] public float HangTime { get; set; }
	[Property] public float CastSpeed { get; set; }
	[Property] public float Scatter { get; set; }
}
