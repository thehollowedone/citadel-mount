using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// The ping wheel on mouse3: Deadlock's <c>+in_ability_ping</c>, bound to MOUSE3 in <c>cfg/citadel_keys.lst</c>
/// under <c>Templates/DEFAULT</c>. Holding it opens the ring <see cref="DeadlockPingTable.Ring"/> draws; the
/// aim deflection from the point it opened in picks a slot, and letting go raises that message at the point
/// the player is aiming at.
/// </summary>
/// <remarks>
/// <para>
/// The press and the aim both already reach whoever needs them, so the wheel adds no traffic of its own: the
/// possessor's own machine holds the buttons (that is how <see cref="HeroBinds"/> reads a verb), and the host
/// reads the same button out of the possessor's user command and the same aim off the pawn's synced eye
/// angles. Both therefore resolve the same slot, and only the host publishes, so a ping exists once.
/// </para>
/// <para>
/// The stylesheet's deadzone is a fraction of the radial panel's own pointer (<c>cppRadialDeadzoneRadius_Inner:
/// 0.095</c> of a 1000px panel), which a captured mouse has no pointer to sit in. The equivalent here is the
/// aim: a press that never moves the aim selects nothing and the wheel closes, and any deflection picks the
/// ring slot it points at, 45 degrees apiece.
/// </para>
/// <para>
/// The wheel is not drawn while the hero is knocked out — the game's <c>citadel_ping_wheel_disabled_while_dead</c>
/// — nor while the store covers the HUD.
/// </para>
/// </remarks>
public sealed class DeadlockPingWheel : GameObjectSystem<DeadlockPingWheel>
{
	/// <summary>What a ping's ray reaches: the game's authored indicator distance, `hud_unit_indicators_v2.vcss`' <c>@define distanceAppearLOS: 10000</c>.</summary>
	private const float Reach = 10000f;

	private const float Segment = MathF.PI * 2f / DeadlockPingTable.Slots;

	/// <summary>A press in progress on one hero: where the aim stood and where it points now.</summary>
	private sealed class Hold
	{
		internal float Time;
		internal float Yaw, Pitch;
		internal Angles Aim;
		internal int Slot = -1;
	}

	private readonly Dictionary<Guid, Hold> holds = [];
	private readonly Dictionary<Guid, bool> down = [];
	private readonly HeroBinds.Table binds = new( null );
	private readonly DeadlockSceneList<DeadlockHero> heroes;
	private readonly DeadlockSceneList<DeadlockStore> stores;
	private DeadlockPingHud hud;

	private int selected = -1;
	private float open;

	/// <summary>How long the local wheel has been held open, or 0 when it is closed.</summary>
	internal float Open => open;

	/// <summary>The ring slot the local aim points at, or -1 for the deadzone.</summary>
	internal int Selected => selected;

	public DeadlockPingWheel( Scene scene ) : base( scene )
	{
		heroes = new( scene, .25f );
		stores = new( scene, .5f );
		Listen( Stage.StartUpdate, -40, Sample, "DeadlockPingWheel" );
		Listen( Stage.FinishUpdate, 1, Draw, "DeadlockPingWheel" );
	}

	// Read the press and the aim on every machine that owns one.
	private void Sample()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer )
			return;

		open = 0f;
		selected = -1;
		bool covered = false;
		foreach ( var store in stores.Items )
			if ( store.IsValid() && store.CoversHud ) { covered = true; break; }

		var found = heroes.Items;
		for ( var i = 0; i < found.Count; i++ )
		{
			var hero = found[i];
			if ( !hero.IsValid() || !hero.Active || hero.KnockedOut || hero.Data is null )
				continue;

			var possession = hero.GetComponent<HeroPossession>();
			if ( possession is null || !possession.IsPossessed || !possession.Possessor.IsValid() )
				continue;

			var pawn = possession.Possessor;
			var id = hero.GameObject.Id;
			var connection = pawn.Network.Owner ?? Connection.Local;
			bool mine = connection == Connection.Local;
			bool host = Networking.IsHost;
			if ( !host && !mine )
				continue;

			// The host answers for the possessor's command; the possessor's own machine reads its own buttons,
			// which is the same source when the host is the possessor.
			bool held = (host || mine) && binds.Down( connection, HeroBinds.Ping );
			bool before = down.TryGetValue( id, out var was ) && was;
			down[id] = held;

			var aim = Aim( hero, pawn );

			if ( held && !before )
			{
				holds[id] = new Hold { Time = Time.Now, Yaw = aim.yaw, Pitch = aim.pitch, Aim = aim };
				if ( mine ) open = Time.Delta;
				continue;
			}

			if ( held && holds.TryGetValue( id, out var hold ) )
			{
				hold.Aim = aim;
				hold.Slot = SlotAt( hold, aim );
				if ( mine )
				{
					open = MathF.Max( Time.Delta, Time.Now - hold.Time );
					selected = hold.Slot;
				}
				continue;
			}

			if ( !held && before && holds.Remove( id, out var released ) )
			{
				// The host raises the call-out; the deadzone (no slot) closes the wheel with nothing raised.
				if ( host && released.Slot >= 0 && !covered )
					Publish( hero, released.Aim, released.Slot );
			}
		}
	}

	// The aim the player is holding: the possessor's own pawn, whose synced eye angles the host writes onto
	// the hero the same frame.
	private static Angles Aim( DeadlockHero hero, GameObject pawn )
	{
		if ( pawn.GetComponent<PlayerController>() is { IsValid: true } controller )
			return controller.EyeAngles;
		return hero.EyeAngles;
	}

	/// <summary>The ring slot a hold's aim points at, the first slot being north and the ring running clockwise.</summary>
	private static int SlotAt( Hold hold, Angles aim )
	{
		float yaw = aim.yaw - hold.Yaw;
		yaw = (yaw % 360f + 540f) % 360f - 180f;
		float pitch = aim.pitch - hold.Pitch;
		if ( yaw == 0f && pitch == 0f )
			return -1;

		// atan2(east, north): 0 points at the ring's top, +90 degrees at its right.
		float angle = MathF.Atan2( yaw, pitch );
		int slot = (int)MathF.Round( angle / Segment );
		return ((slot % DeadlockPingTable.Slots) + DeadlockPingTable.Slots) % DeadlockPingTable.Slots;
	}

	// The host raises the call-out: the message the slot holds, at the point the player's aim meets the world.
	private void Publish( DeadlockHero hero, Angles aim, int slot )
	{
		var message = DeadlockPingTable.Ring()[slot];
		if ( message is null || Scene.GetSystem<DeadlockPingRelay>() is not { } relay )
			return;

		var from = hero.EyePoint;
		var trace = Scene.Trace.Ray( from, from + aim.Forward * Reach )
			.IgnoreGameObjectHierarchy( hero.GameObject )
			.WithoutTags( Passive )
			.Run();
		// A ping marks a point in the world; aiming at nothing marks nothing.
		if ( !trace.Hit )
			return;

		relay.Publish( message.Name, trace.EndPosition, DeadlockLaneRoutes.TeamFor( hero.GameObject ), hero.GameObject.Id );
	}

	private static readonly string[] Passive = ["trigger", DeadlockHero.PassableTag];

	private void Draw()
	{
		if ( Application.IsDedicatedServer || Scene.IsEditor )
			return;

		var camera = Scene.Camera;
		if ( !camera.IsValid() )
			return;

		var viewport = new Vector2( Screen.Width, Screen.Height );
		if ( viewport.x <= 0 || viewport.y <= 0 )
			return;

		foreach ( var store in stores.Items )
			if ( store.IsValid() && store.CoversHud ) return;

		hud ??= new DeadlockPingHud( Scene );
		var canvas = camera.Hud;
		hud.DrawMarkers( canvas, camera, viewport, Scene.GetSystem<DeadlockPingRelay>()?.Live );
		if ( open > 0f )
			hud.DrawWheel( canvas, viewport, DeadlockPingTable.Ring(), selected, open );
	}
}
