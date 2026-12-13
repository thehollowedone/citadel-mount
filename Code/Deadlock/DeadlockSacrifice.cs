using System;

namespace Deadlock;

/// <summary>Host-owned vault. The practice target remains the sole damage receiver for the tower bell.</summary>
[Hide]
public sealed partial class DeadlockSacrifice : Component
{
	[Property] public int Reward { get; set; } = 155;
	[Property] public float Cost { get; set; } = 10;
	[Property] public float CostPercent { get; set; }
	[Property] public float Duration { get; set; } = 3;
	[Property] public float Window { get; set; } = 0.5f;
	[Property] public float DestroyDelay { get; set; } = 1.3f;
	[Property] public float FastChance { get; set; }
	[Property] public float FastSpeed { get; set; } = 1.65f;
	[Property] public string FastGroup { get; set; }
	[Property] public List<DeadlockMapAudioSource> Sounds { get; set; } = [];
	[Sync( SyncFlags.FromHost )] public int Hits { get; private set; }
	[Sync( SyncFlags.FromHost )] public float Deadline { get; private set; }
	[Sync( SyncFlags.FromHost )] public bool Fast { get; private set; }
	[Sync( SyncFlags.FromHost )] public bool Won { get; private set; }
	[Sync( SyncFlags.FromHost )] public bool Closed { get; private set; }
	[Sync( SyncFlags.FromHost )] public bool Hidden { get; private set; }
	private float nextHit;
	private int pending;
	private GameObject recipient;
	private Vector3 drop;
	private float nextRetry;
	private int displayed = -1;
	private string normalGroup;
	private SoundHandle voice;
	private bool InWindow => Deadline > Time.Now && Deadline - Time.Now <= Math.Clamp( Window, 0.1f, 1 );

	internal bool Strike( DeadlockPracticeTarget target, in DamageInfo hit )
	{
		if ( !Networking.IsHost || Scene.IsEditor || !Active || !target.Active || Closed || Hidden || pending > 0 ||
			!target.Hull.IsValid() || !target.Hull.Active || !target.Body.IsValid() ||
			Time.Now < nextHit || !float.IsFinite( hit.Damage ) || hit.Damage <= 0 || !hit.Attacker.IsValid() ||
			!hit.Tags.Has( "melee" ) || (Hits == 7 && Time.Now >= Deadline) ) return false;

		var player = hit.Attacker;
		if ( player.Scene != Scene ) return false;
		var pc = player.GetComponent<PlayerController>();
		var hero = player.GetComponent<DeadlockHero>();
		var mounted = hero is { Active: true } && !pc.IsValid();
		var type = Game.TypeLibrary.GetType<Component>( "Player" );
		if ( !mounted && (!pc.IsValid() || !pc.Active || !player.Tags.Has( "player" ) || type is null) ) return false;
		Component pawn = mounted ? hero : player.Components.Get( type.TargetType, FindMode.Enabled | FindMode.InSelf );
		if ( !pawn.IsValid() || pawn is not IDamageable receiver ) return false;
		float Read( string key ) => type.GetProperty( key )?.GetValue( pawn ) is float value ? value : 0;
		float hp = mounted ? hero.Health : Read( "Health" );
		float max = mounted ? hero.MaxHealth : Read( "MaxHealth" );
		if ( !float.IsFinite( hp ) || !float.IsFinite( max ) || max <= 0 ) return false;

		var center = WorldTransform.PointToWorld( target.Body.Model.Bounds.Center );
		var eye = mounted ? player.WorldPosition + Vector3.Up * hero.CameraHeight : pc.EyePosition;
		if ( !(eye.DistanceSquared( center ) <= 160f * 160f) ) return false;
		var trace = Scene.Trace.Ray( eye, center ).IgnoreGameObjectHierarchy( player )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
		if ( trace.Hit || trace.StartedSolid ) return false;

		// Sandbox has a smaller health pool. Cap each payment at a tenth and never kill the payer.
		float payment = MathF.Ceiling( Math.Min( max * 0.1f, Cost + max * CostPercent / 100 ) );
		float shield = mounted ? 0 : Math.Max( 0, Read( "Armour" ) );
		if ( !float.IsFinite( shield ) ) return false;
		if ( !float.IsFinite( payment ) || payment < 1 || hp < 1 || hp + shield <= payment ) return false;
		nextHit = Time.Now + 0.45f;
		receiver.OnDamage( new DamageInfo { Damage = payment, Attacker = GameObject, Position = center } );
		if ( !pawn.IsValid() || !IsValid || !target.IsValid() ) return false;
		float after = mounted ? hero.Health : Read( "Health" );
		if ( !(after > 0) || !(after < hp || (!mounted && Read( "Armour" ) < shield)) ) return false;

		int reward = Math.Clamp( Reward, 0, 10000 );
		if ( Hits == 7 )
		{
			Close( InWindow );
			Hits++;
			if ( Won ) Pay( player, reward / 2 );
			return true;
		}

		// Seven authored drop clips. Integer differences avoid losing souls to rounding.
		int share = reward * (Hits + 1) / 7 - reward * Hits / 7;
		if ( ++Hits == 7 )
		{
			Fast = Random.Shared.NextSingle() < FastChance;
			Deadline = Time.Now + Math.Clamp( Duration, 2, 10 ) / (Fast ? Math.Clamp( FastSpeed, 1, 2 ) : 1);
		}
		Pay( player, share );
		return true;
	}

	// Drop outside the solid cabinet. If the scene pickup budget is full, retain one payment
	// and pause new charges until a slot becomes available.
	private void Pay( GameObject player, int amount )
	{
		if ( amount < 1 ) return;
		recipient = player;
		pending = amount;
		drop = player.WorldPosition + (WorldPosition - player.WorldPosition).WithZ( 0 ) * 0.2f;
		FlushReward();
	}

	private void FlushReward()
	{
		nextRetry = Time.Now + 0.25f;
		if ( !DeadlockSouls.Emit( GameObject, recipient.IsValid() ? recipient : null, pending, drop ) ) return;
		recipient = null;
		pending = 0;
	}

	private void Close( bool success )
	{
		Closed = true;
		Won = success;
		Deadline = Time.Now + Math.Clamp( DestroyDelay, 0.5f, 5 );
	}

	internal bool Tick( DeadlockPracticeTarget target, Color normal )
	{
		bool reset = false;
		if ( Networking.IsHost && pending > 0 && Time.Now >= nextRetry ) FlushReward();
		if ( Networking.IsHost && Hits >= 7 && Time.Now >= Deadline )
		{
			if ( Hidden )
			{
				Hits = 0;
				Closed = Hidden = Won = Fast = false;
				reset = true;
			}
			else if ( Closed )
			{
				Hidden = true;
				Deadline = Time.Now + Math.Clamp( target.ResetDelay, 1, 600 );
			}
			else Close( false );
		}

		int stage = Hidden ? 11 : Closed ? (Won ? 9 : 10) : Hits == 7 && InWindow ? 8 : Hits;
		if ( displayed == stage )
		{
			UpdateFeedback( stage );
			return reset;
		}
		bool initial = displayed < 0;
		displayed = stage;
		var body = target.Body;
		if ( initial ) normalGroup = body.MaterialGroup;
		body.Enabled = !Hidden;
		// Strike rejects closed cabinets. Keep the solid body through its closing clip
		// so the last melee lunge stops at the cabinet and stays near the reward.
		if ( target.Hull.IsValid() ) target.Hull.Enabled = !Hidden;
		if ( !Hidden )
		{
			body.Tint = normal;
			body.MaterialGroup = Fast && !string.IsNullOrEmpty( FastGroup ) ? FastGroup : normalGroup;
			if ( body is SkinnedModelRenderer skin )
			{
				// Never loop the three-frame idle. Hold its end pose until the first strike.
				string clip = stage switch
				{
					0 => "idle",
					8 => "orb_drop_level_06_idle",
					9 or 10 => "vault_death_intro",
					_ => $"orb_drop_level_0{stage - 1}"
				};
				if ( skin.Model.TryGetData<DeadlockLegacySequences>( out var clips ) && clips.Clips.Any( x => x.Name == clip ) )
				{
					skin.Sequence.Name = clip;
					skin.Sequence.Looping = false;
					skin.Sequence.TimeNormalized = stage == 0 ? 1 : 0;
				}
			}
		}
		EnterFeedback( target.Body, stage, initial );
		return reset;
	}

	protected override void OnDisabled()
	{
		ClearDisplay();
		voice?.Stop();
		loop?.Stop();
		cue?.Stop();
		loop = voice = cue = null;
		loopIndex = -1;
		if ( burst.IsValid() ) burst.Destroy();
		ReleaseBulbs();
		ReleaseReels();
		displayed = -1;
	}
}
