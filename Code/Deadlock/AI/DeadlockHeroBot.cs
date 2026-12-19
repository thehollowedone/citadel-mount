using System;
using System.Collections.Generic;
using System.Linq;

namespace Deadlock;

/// <summary>
/// Drives an unpossessed hero like a player: march its lane, fight what it can see, spend a cast when one
/// is ready, and walk home to regen when badly hurt. Everything leaves through the same <see cref="DeadlockHero.HeroInput"/>
/// a player's keys produce, aimed only along real line of sight and only after a reaction delay — the bot
/// never knows more than someone watching the fight would.
/// </summary>
public sealed partial class DeadlockHeroBot : Component
{
	[Property] public bool BotEnabled { get; set; }

	/// <summary>Health fraction that sends the bot home to regen; it turns back around ten points recovered.</summary>
	[Property, Range( 0.05f, 0.9f )] public float RetreatHealth { get; set; } = 0.25f;

	/// <summary>Seconds a target must stay in the open before the bot acts on it.</summary>
	[Property, Range( 0f, 1f )] public float ReactionDelay { get; set; } = 0.35f;

	/// <summary>Look input carries at most this many degrees a second, so the aim sweeps instead of snapping.</summary>
	[Property, Range( 90f, 900f )] public float TurnSpeed { get; set; } = 480f;

	private DeadlockLaneRoutes routes;
	private DeadlockHero owner;
	private int lane = -1;
	private bool retreating;
	private readonly List<Sighting> sightings = [];
	private Sighting? seenMark;
	private float seenFor;

	private readonly record struct Sighting( GameObject Body, Vector3 Eye, float Squared );

	/// <summary>The input for one host tick. The hero asks for this in OnUpdate while nobody possesses it.</summary>
	public DeadlockHero.HeroInput BuildInput( DeadlockHero hero )
	{
		var input = new DeadlockHero.HeroInput();
		if ( !Active || !BotEnabled || hero is null || !hero.IsValid() || hero.Data is null || hero.KnockedOut ) return input;
		owner ??= Components.Get<DeadlockHero>();
		if ( owner != hero ) return input;

		if ( routes is null || !routes.IsValid() || !routes.Active )
		{
			routes = Scene.GetAllComponents<DeadlockLaneRoutes>().FirstOrDefault( x => x.Active );
			lane = -1;
		}

		UpdateRetreat( hero );

		// A team 3 lane runs the track backwards, so its retreat is the forward walk. Keep the lane index
		// across combat detours so the bot rejoins where it left off.
		var advance = hero.SpawnTeam != 3;
		var goal = Vector3.Zero;
		var marching = routes.IsValid() && routes.TryGuide( hero.WorldPosition, retreating ? !advance : advance,
			ref lane, out goal );

		var eye = hero.WorldPosition + Vector3.Up * hero.CameraHeight;
		var foe = retreating ? null : Spot( hero, eye, hero.Data.Primary?.Range ?? 4000f );
		if ( foe is { } mark && seenMark is { } known && known.Body == mark.Body )
			seenFor += Time.Delta;
		else
			seenFor = 0f;
		seenMark = foe;
		var engaged = foe is not null && seenFor >= ReactionDelay;

		if ( engaged || marching )
		{
			var (pitch, yaw) = AimAngles( eye, engaged ? seenMark.Value.Eye : goal );
			var step = TurnSpeed * Time.Delta;
			input.Look = new Angles(
				Math.Clamp( pitch - hero.EyeAngles.pitch, -step, step ),
				Math.Clamp( DeadlockHero.DeltaAngle( hero.EyeAngles.yaw, yaw ), -step, step ), 0f );
		}

		if ( marching )
		{
			// Movement keys are read in the look frame; full press once the goal is a pace away.
			var flat = (goal - hero.WorldPosition).WithZ( 0f );
			var local = Rotation.FromYaw( hero.EyeAngles.yaw ).Inverse * flat.Normal * Math.Clamp( flat.Length / 100f, 0f, 1f );
			input.Move = new Vector2( local.x, local.y );
		}

		if ( !engaged ) return input;

		// A cast owns its tick (the hero returns early on one), so it replaces the volley for that frame.
		var slot = TryCast( hero, eye, seenMark.Value );
		if ( slot > 0 )
		{
			input.Signature = slot;
			return input;
		}
		input.PrimaryHeld = true;
		return input;
	}

	/// <summary>The nearest living enemy in reach with a clear shot along the volley's own trace.</summary>
	private Sighting? Spot( DeadlockHero hero, Vector3 eye, float range )
	{
		sightings.Clear();
		foreach ( var unit in Scene.GetAllComponents<MountedLaneTrooper>() )
			if ( unit.IsValid() && unit.Active && unit.Health > 0 )
				Consider( hero, eye, range, unit.GameObject, unit.EyePosition, unit.MapTeam );
		foreach ( var other in Scene.GetAllComponents<DeadlockHero>() )
			if ( other.IsValid() && other.Active && !other.KnockedOut )
				Consider( hero, eye, range, other.GameObject,
					other.WorldPosition + Vector3.Up * other.CameraHeight, other.SpawnTeam );
		foreach ( var boss in Scene.GetAllComponents<DeadlockMidboss>() )
			if ( boss.IsValid() && boss.Active && boss.Target.IsValid() && boss.Target.Active && boss.Target.DamageTaken < boss.Target.TotalHealth )
				Consider( hero, eye, range, boss.Target.GameObject,
					boss.Target.WorldPosition + Vector3.Up * 120f, boss.Target.DefendingTeam );

		// Walk near to far and stop at the first one the volley's trace can reach: a wall ends the
		// ray well short of the mark, and closer marks are worth a cast anyway.
		sightings.Sort( ( a, b ) => a.Squared.CompareTo( b.Squared ) );
		foreach ( var mark in sightings )
		{
			var trace = Scene.Trace.Ray( eye, mark.Eye ).IgnoreGameObjectHierarchy( hero.GameObject )
				.WithoutTags( DeadlockHero.PassableTag, "trigger" ).Run();
			if ( trace.Distance >= eye.Distance( mark.Eye ) - 64f )
				return mark;
		}
		return null;
	}

	private void Consider( DeadlockHero hero, Vector3 eye, float range, GameObject body, Vector3 at, int team )
	{
		// Teams the match has not handed out leave everyone neutral, self included.
		if ( team is not (2 or 3) || team == hero.SpawnTeam ) return;
		var squared = eye.DistanceSquared( at );
		if ( squared > range * range ) return;
		sightings.Add( new Sighting( body, at, squared ) );
	}

	/// <summary>The first ready slot whose reach covers the mark, or 0. The hero's Aim fires along the eye.</summary>
	private int TryCast( DeadlockHero hero, Vector3 eye, Sighting foe )
	{
		var signatures = hero.Data.Signatures;
		for ( var i = 0; i < signatures.Count && i < 4; i++ )
		{
			var skill = signatures[i];
			if ( skill is null || !Ready( hero, i, skill ) ) continue;
			var reach = skill.Range > 0 ? skill.Range : hero.Data.Primary?.Range ?? 4000f;
			if ( eye.DistanceSquared( foe.Eye ) > reach * reach ) continue;
			var (pitch, yaw) = AimAngles( eye, foe.Eye );
			if ( MathF.Abs( pitch - hero.EyeAngles.pitch ) > 4f || MathF.Abs( DeadlockHero.DeltaAngle( hero.EyeAngles.yaw, yaw ) ) > 4f )
				continue;
			return i + 1;
		}
		return 0;
	}

	private static bool Ready( DeadlockHero hero, int index, DeadlockHeroData.Slot skill )
		=> skill.Charges > 1 ? hero.SignatureChargesLeft( index ) > 0 : hero.SignatureCooldownRemaining( index ) <= 0;

	private static (float Pitch, float Yaw) AimAngles( Vector3 eye, Vector3 point )
	{
		var flat = (point - eye).WithZ( 0f );
		return (MathF.Atan2( point.z - eye.z, flat.Length ) * (180f / MathF.PI), DeadlockHero.YawOf( flat ));
	}

	private void UpdateRetreat( DeadlockHero hero )
	{
		if ( hero.MaxHealth <= 0f ) return;
		var fraction = hero.Health / hero.MaxHealth;
		if ( retreating )
			retreating = fraction < MathF.Min( 1f, RetreatHealth + 0.1f );
		else
			retreating = fraction <= RetreatHealth;
	}
}
