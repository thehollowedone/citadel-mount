using Sandbox.Npcs;
using System;

namespace Deadlock;

public sealed partial class MountedPlantNpc
{
	private enum ActionKind { None, Swipe, Shot, Volley, Beam, Pulse, Fuse }
	private ActionKind action;
	private bool casting => action != ActionKind.None;
	private float release, finish, channelPaid, clearAt;
	private int volleyIndex;
	private GameObject signal;
	private readonly List<(float Time, Vector3 Aim, float Radius, float Damage)> impacts = [];
	private bool DeathBurst => Profile.Ability?.StartsWith( "modifier_neutral_attack_explode_on_death", StringComparison.Ordinal ) == true;

	private static Vector3 AimPoint( GameObject go ) => go.GetComponent<BaseNpc>() is { } npc
		? npc.EyePosition : go.WorldPosition + Vector3.Up * 36;

	private bool Visible( GameObject go ) =>
		!DeadlockHero.HiddenFrom( go, GameObject ) &&
		!Scene.Trace.Ray( EyePosition, AimPoint( go ) )
			.IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( go )
			.WithoutTags( "trigger" ).Run().Hit;

	private void CancelCast()
	{
		action = ActionKind.None;
		impacts.Clear();
		ClearSignal();
	}

	private void UpdateCast( float distance, bool facing )
	{
		var p = Profile;
		var now = Time.Now;
		// A stun stops it acting: the action it was in is dropped, its volley with it, and it starts nothing.
		if ( DeadlockStatus.IsStunned( GameObject ) )
		{
			if ( casting ) CancelCast();
			return;
		}
		for ( int i = impacts.Count - 1; i >= 0; i-- )
		{
			var hit = impacts[i];
			if ( hit.Time > now ) continue;
			impacts.RemoveAt( i );
			// An airborne volley keeps its launch aim. Moving out of the impact area avoids it.
			if ( distance <= p.Range && AimPoint( target ).Distance( hit.Aim ) <= hit.Radius )
				Deal( target, hit.Damage );
			if ( !IsValid || !Alive( target ) ) return;
		}

		if ( !casting )
		{
			if ( now < nextStrike || !facing || distance > p.Range ) return;
			if ( encounters.IsValid() && !encounters.CanAttack( center, this, target, p.Limit ) )
			{
				nextStrike = now + .25f;
				return;
			}
			// Each opportunity past the ability's cooldown spends the next chance the entry
			// declares, so a strong camp rolls 0.3, then 0.2, then 0.1. A disarm takes its shots and
			// leaves a melee swing to the plant that has one.
			bool disarmed = DeadlockStatus.IsDisarmed( GameObject );
			var special = disarmed ? ActionKind.None : Special( distance );
			bool cast = false;
			if ( special != ActionKind.None && now >= nextCast )
			{
				float chance = chances.Length > 0 ? chances[chanceIndex] : p.Chance;
				if ( chances.Length > 0 ) chanceIndex = (chanceIndex + 1) % chances.Length;
				cast = Game.Random.Float() < chance;
			}
			if ( cast )
			{
				action = special;
				release = now + p.Delay;
				finish = release + p.Channel;
				channelPaid = 0;
				volleyIndex = 0;
				nextStrike = finish + p.PostCast;
				nextCast = finish + p.Cooldown;
				Signal( special is ActionKind.Fuse or ActionKind.Pulse ? WorldPosition : AimPoint( target ), .25f, false );
			}
			else if ( !p.NoMelee && distance <= p.Reach )
			{
				action = ActionKind.Swipe;
				release = now + p.Windup;
				nextStrike = now + Math.Max( .1f, p.Recovery );
			}
			else if ( !p.OnlyMelee && !disarmed )
			{
				action = ActionKind.Shot;
				release = now + distance / Math.Max( 1, p.TravelSpeed );
				nextStrike = now + Math.Max( .05f, p.Cycle );
				Signal( AimPoint( target ), .08f, false );
			}
			else
			{
				nextStrike = now + .2f;
				return;
			}
			Animation.Trigger( Swipe );
			return;
		}

		if ( now < release ) return;
		switch ( action )
		{
			case ActionKind.Swipe:
			case ActionKind.Shot:
				var close = action == ActionKind.Swipe;
				action = ActionKind.None;
				if ( facing && distance <= (close ? p.Reach : p.Range) )
					Deal( target, close ? p.MeleeDamage : p.Damage );
				break;
			case ActionKind.Fuse:
				if ( now < finish ) return;
				action = ActionKind.None;
				Burst( p.Power );
				if ( IsValid && Health > 0 )
					((IDamageable)this).OnDamage( new DamageInfo { Attacker = GameObject, Position = EyePosition, Damage = Health + 1 } );
				break;
			case ActionKind.Pulse:
			case ActionKind.Beam:
				// Account only for elapsed channel time. A slow frame can span multiple
				// 100 ms ticks. Apply them together and include any fractional tail once.
				float elapsed = now >= finish ? p.Channel : MathF.Floor( (now - release) * 10f ) * .1f;
				float duration = elapsed - channelPaid;
				if ( duration > 0 )
				{
					channelPaid = elapsed;
					if ( action == ActionKind.Pulse ) Burst( p.Dps * duration );
					else if ( facing && distance <= p.Range )
					{
						Signal( AimPoint( target ), .13f, false );
						Deal( target, p.Dps * duration );
					}
				}
				if ( now >= finish ) action = ActionKind.None;
				break;
			case ActionKind.Volley:
				// Anchor each launch to the original release rather than the last frame.
				// Skip missed opportunities while facing away instead of banking them.
				float interval = Math.Max( .08f, p.Interval );
				bool launched = false;
				while ( volleyIndex < Math.Min( p.VolleySize, 24 ) )
				{
					var offset = volleyIndex * interval;
					if ( offset >= p.Channel || release + offset > now ) break;
					volleyIndex++;
					if ( !facing || distance > p.Range || impacts.Count >= 24 ) continue;
					var aim = AimPoint( target );
					if ( offset > 0 && p.Scatter > 0 )
						aim += Rotation.FromYaw( Game.Random.Float( 0, 360 ) ).Forward * Game.Random.Float( 0, p.Scatter );
					var travel = p.HangTime > 0 ? p.HangTime : distance / Math.Max( 1, p.CastSpeed );
					impacts.Add( (release + offset + travel, aim, Math.Max( 12, p.Radius ), p.Power) );
					if ( !launched ) Signal( aim, .15f, true );
					launched = true;
				}
				if ( now >= finish ) action = ActionKind.None;
				break;
		}
	}

	private ActionKind Special( float distance )
	{
		if ( DeathBurst || Profile.Chance <= 0 || string.IsNullOrEmpty( Profile.Ability ) ) return ActionKind.None;
		if ( Profile.Ability.StartsWith( "citadel_neutral_self_bomb", StringComparison.Ordinal ) )
			return distance <= Profile.Radius ? ActionKind.Fuse : ActionKind.None;
		if ( Profile.Dps > 0 && Profile.Radius > 0 )
			return distance <= Profile.Radius ? ActionKind.Pulse : ActionKind.None;
		if ( Profile.Dps > 0 ) return ActionKind.Beam;
		return Profile.Power > 0 ? ActionKind.Volley : ActionKind.None;
	}

	protected override void OnDeath( IDamageable.DeathEvent death )
	{
		DeadlockHero.ReportKill( GameObject, death.DamageInfo.Attacker );
		if ( Networking.IsHost && encounters.IsValid() ) encounters.RewardCamp( this, death.DamageInfo.Attacker );
		if ( Networking.IsHost && DeathBurst ) Burst( Profile.Power );
		if ( Networking.IsHost ) CampDeathEffect( WorldPosition );
		if ( Networking.IsHost ) CampCorpse();
		base.OnDeath( death );
	}

	private void Burst( float amount )
	{
		var candidates = Scene.GetAllComponents<BaseNpc>().Select( x => x.GameObject )
			.Concat( Scene.GetAllComponents<PlayerController>().Select( x => x.GameObject ) )
			.Concat( Scene.GetAllComponents<DeadlockHero>().Select( x => x.GameObject ) ).Distinct().ToArray();
		foreach ( var go in candidates )
		{
			if ( !IsValid ) return;
			if ( go != GameObject && Alive( go ) && go.WorldPosition.Distance( WorldPosition ) <= Profile.Radius && Visible( go ) )
				Deal( go, amount );
		}
	}

	private void Deal( GameObject go, float amount )
	{
		if ( amount <= 0 || !Networking.IsHost || !Alive( go ) || go.GetComponent<IDamageable>() is not { } receiver ) return;
		receiver.OnDamage( new DamageInfo { Attacker = GameObject, Position = AimPoint( go ), Damage = amount } );
	}

	private void ClearSignal()
	{
		if ( signal.IsValid() ) signal.Destroy();
		signal = null;
	}

	private void Signal( Vector3 end, float duration, bool lob )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( !signal.IsValid() )
		{
			signal = new GameObject( true, "Camp attack" );
			var line = signal.Components.Create<LineRenderer>();
			line.UseVectorPoints = true;
			line.Lighting = false;
			line.CastShadows = false;
			var tint = new Color( .5f, .95f, .72f );
			line.Color = new Gradient( new Gradient.ColorFrame( 0, tint ), new Gradient.ColorFrame( 1, tint ) );
		}
		var view = signal.GetComponent<LineRenderer>();
		view.Width = action == ActionKind.Beam ? 2 : 1;
		view.VectorPoints = [EyePosition, (EyePosition + end) * .5f + Vector3.Up * (lob ? 60 : 0), end];
		clearAt = Time.Now + duration;
	}
}
