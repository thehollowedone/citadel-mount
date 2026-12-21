using System;

namespace Deadlock;

[Hide]
public sealed partial class DeadlockZiplines : Component
{
	public sealed class Node
	{
		[Property] public Vector3 Point { get; set; }
		[Property] public Vector3 In { get; set; }
		[Property] public Vector3 Out { get; set; }
		[Property] public bool AllowLatch { get; set; }
		[Property] public int Team { get; set; }
		[Property] public bool Capturable { get; set; }
		[Property] public string Guard { get; set; }
		[Property] public string Secondary { get; set; }
		[Property] public string Tertiary { get; set; }
		[Property] public float ToBase { get; set; }
		[Property] public float FromBase { get; set; }
	}

	public sealed class Track
	{
		[Property] public int Lane { get; set; }
		[Property] public Color Tint { get; set; }
		[Property] public List<Node> Nodes { get; set; } = [];
		internal readonly List<Vector3> points = [];
		internal readonly List<float> distances = [];
		internal readonly List<float> stops = [];
		internal int first, last;
		public float Length => distances.Count == 0 ? 0 : distances[^1];

		// Sample the handles in map space once. Distance along the cable is independent of node spacing.
		public bool Prepare()
		{
			Clear();
			if ( Build() ) return true;
			Clear();
			return false;
		}

		private void Clear()
		{
			points.Clear();
			distances.Clear();
			stops.Clear();
			first = last = -1;
		}

		private bool Build()
		{
			if ( Nodes is not { Count: >= 2 and <= 128 } || Nodes.Any( x => x is null ) ) return false;
			points.Add( Nodes[0].Point );
			distances.Add( 0 );
			for ( int i = 0; i < Nodes.Count; i++ )
			{
				var a = Nodes[i];
				stops.Add( distances[^1] );
				if ( a.AllowLatch )
				{
					if ( first < 0 ) first = points.Count - 1;
					last = points.Count - 1;
				}
				else if ( first >= 0 && i + 1 < Nodes.Count && Nodes[i + 1].AllowLatch ) return false;
				if ( i == Nodes.Count - 1 ) break;
				var b = Nodes[i + 1];
				var span = a.Point.Distance( a.Out ) + a.Out.Distance( b.In ) + b.In.Distance( b.Point );
				if ( !(span is >= 1 and <= 8192) || a.Point.DistanceSquared( b.Point ) < 1 ) return false;
				int count = Math.Clamp( (int)MathF.Ceiling( span / 48 ), 4, 192 );
				for ( int j = 1; j <= count; j++ )
				{
					float t = (float)j / count, s = 1 - t;
					var p = a.Point * (s * s * s) + a.Out * (3 * s * s * t) + b.In * (3 * s * t * t) + b.Point * (t * t * t);
					float length = distances[^1] + points[^1].Distance( p );
					if ( !(length > distances[^1] && length <= 65536) ) return false;
					distances.Add( length );
					points.Add( p );
				}
			}
			return first >= 0 && last > first;
		}

		public float SpeedScale( float distance, float direction, int team )
		{
			if ( stops.Count < 2 || team is not (2 or 3) || distance < 0 || distance > Length || !float.IsFinite( distance ) ) return 1;
			bool returning = (team == Nodes[0].Team) == (direction < 0);
			float Bonus( int index )
			{
				if ( Nodes[index].Team != team ) return 0;
				var value = returning ? Nodes[index].ToBase : Nodes[index].FromBase;
				return value is > 0 and <= 2 ? value : 0;
			}
			int i = stops.BinarySearch( distance );
			if ( i >= 0 ) return 1 + Bonus( i );
			i = ~i;
			float t = (distance - stops[i - 1]) / (stops[i] - stops[i - 1]);
			return 1 + Bonus( i - 1 ) * (1 - t) + Bonus( i ) * t;
		}

		public Vector3 Sample( float distance )
		{
			if ( points.Count == 0 || float.IsNaN( distance ) ) return default;
			if ( distance <= 0 ) return points[0];
			if ( distance >= Length ) return points[^1];
			int i = distances.BinarySearch( distance );
			if ( i >= 0 ) return points[i];
			i = ~i;
			return Vector3.Lerp( points[i - 1], points[i], (distance - distances[i - 1]) / (distances[i] - distances[i - 1]) );
		}
	}

	[Property] public List<Track> Tracks { get; set; } = [];
	private readonly List<(Track Track, LineRenderer Line)> cables = [];
	private PlayerController rider;
	private Track current;
	private float along, direction, readyAt, timeout, landingUntil;
	private float speed, latchTime;
	private bool approaching;
	private bool started;
	public bool Riding => current != null;

	// citadel_ability_zipline_boost's own numbers: +80% ride speed ramping over one second,
	// a 32 second window and a 360 second cooldown, no resource cost. Null when the
	// mounted VData is missing.
	internal sealed record BoostSpec( float Percent, float Ramp, float Duration, float Cooldown, string Sound );
	private static BoostSpec boostSpec;
	private static bool boostResolved;
	private static BoostSpec Boost
	{
		get
		{
			if ( boostResolved ) return boostSpec;
			boostResolved = true;
			var ability = DeadlockVData.Find( "scripts/abilities.vdata" )?.Get( "citadel_ability_zipline_boost" );
			if ( ability is null ) return null;
			var modifier = ability.GetSubCollection( "m_ZipboostModifier" );
			float percent = modifier?.GetFloatProperty( "m_flPercentageSpeedIncreaseRampTo", 0 ) ?? 0;
			float ramp = modifier?.GetFloatProperty( "m_flRampUpTime", 1 ) ?? 1;
			float duration = DeadlockHeroData.AbilityProperty( ability, "AbilityDuration", 0 );
			float cooldown = DeadlockHeroData.AbilityProperty( ability, "AbilityCooldown", 360 );
			if ( percent is not (> 0 and <= 100) || duration is not (> 0 and <= 600) ) return null;
			boostSpec = new BoostSpec( percent, ramp is > 0 and <= 10 ? ramp : 1f,
				duration, cooldown is >= 0 and <= 3600 ? cooldown : 360, modifier?.GetStringProperty( "m_sStartSound" ) );
			return boostSpec;
		}
	}
	private float boostReadyAt, boostUntil, boostRampAt;

	// citadel_ability_zip_line's knockdown: a hit drops the rider and throws it up by m_flZiplineKnockdownUpImpulse
	// (400), m_ZipLineSlowModifier's slow (-70%, m_flPercentageMultiplierStart) rides its
	// ZiplineProtectionSlowDurationOnHit (2), and m_ZipLineKnockdownImmuneModifier holds the next hit off for the
	// entry's DamageCooldown (3). Null when the entry is not mounted.
	internal sealed record KnockOffSpec( float UpImpulse, float SlowPercent, float SlowDuration, float Immunity, string SlowName );
	private static KnockOffSpec knockOffSpec;
	private static bool knockOffResolved;
	internal static KnockOffSpec KnockOff
	{
		get
		{
			if ( knockOffResolved ) return knockOffSpec;
			knockOffResolved = true;
			var ability = DeadlockVData.Find( "scripts/abilities.vdata" )?.Get( "citadel_ability_zip_line" );
			if ( ability is null ) return null;
			var slow = ability.GetSubCollection( "m_ZipLineSlowModifier" );
			float impulse = ability.GetFloatProperty( "m_flZiplineKnockdownUpImpulse", 0 );
			if ( impulse is not (> 0 and <= 2000) ) return null;
			float percent = -(slow?.GetFloatProperty( "m_flPercentageMultiplierStart", 0 ) ?? 0);
			float duration = DeadlockHeroData.AbilityProperty( ability, "ZiplineProtectionSlowDurationOnHit", 0 );
			float immunity = DeadlockHeroData.AbilityProperty( ability, "DamageCooldown", 0 );
			knockOffSpec = new KnockOffSpec( impulse,
				percent is > 0 and <= 100 ? percent : 0f,
				duration is > 0 and <= 60 ? duration : 0f,
				immunity is >= 0 and <= 60 ? immunity : 0f,
				slow?.GetStringProperty( "_my_subclass_name" ) ?? "zipline_protection_slow" );
			return knockOffSpec;
		}
	}

	private void TryBoost()
	{
		if ( Time.Now < boostReadyAt || Boost is not { } boost ) return;
		boostReadyAt = Time.Now + boost.Cooldown;
		boostUntil = Time.Now + boost.Duration;
		boostRampAt = Time.Now;
		// Resolves only once the mount's audio allowlist carries the event file; until then this is a silent no-op.
		if ( !string.IsNullOrEmpty( boost.Sound ) ) DeadlockMapAudio.PlayEvent( boost.Sound, rider.GameObject, rider.WorldPosition );
	}

	protected override void OnStart()
	{
		started = true;
		DrawCables();
	}

	protected override void OnEnabled()
	{
		if ( started ) DrawCables();
	}

	private void DrawCables()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer || cables.Count != 0 ) return;
		foreach ( var track in Tracks )
		{
			if ( !track.Prepare() ) continue;
			var cable = new GameObject( GameObject, true, $"Zipline {track.Lane}" );
			cable.NetworkMode = NetworkMode.Never;
			var line = cable.Components.Create<LineRenderer>();
			cables.Add( (track, line) );
			line.UseVectorPoints = true;
			line.VectorPoints = track.points.Select( p => WorldTransform.PointToWorld( p ) ).ToList();
			line.Color = CableColors( track );
			line.Width = 3;
			line.Lighting = false;
			line.CastShadows = false;
		}
	}

	private static bool Eligible( PlayerController pc ) =>
		pc.IsValid() && pc.Active && !pc.IsProxy && pc.UseInputControls && pc.GameObject.Tags.Has( "player" ) &&
		pc.Body.IsValid() && pc.Body.MotionEnabled && !pc.Body.Tags.Has( "noclip" ) && !pc.IsClimbing && !pc.IsSwimming;

	protected override void OnUpdate()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer ) return;
		UpdateCableColors();
		if ( Riding )
		{
			if ( Input.Pressed( "Use" ) )
			{
				Release();
				return;
			}
			// The game boosts with the parry action while riding and jump rides along
			// with it; Use stays the way to let go.
			if ( Input.Pressed( "Jump" ) || Input.Pressed( DeadlockHero.HeroInput.MeleeAction ) )
				TryBoost();
			return;
		}
		if ( Time.Now < readyAt || !Input.Pressed( "Use" ) ) return;
		var type = Game.TypeLibrary.GetType<Component>( "Player" );
		if ( type is null ) return;
		foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
		{
			if ( !Eligible( pc ) || !pc.Components.Get( type.TargetType, FindMode.Enabled | FindMode.InSelf ).IsValid() ) continue;
			if ( TryCatch( pc ) ) break;
		}
	}

	/// <summary>
	/// The cable under an eye ray that a team may ride, within the zipline ability's mount reach (MaxMountDistance2D,
	/// 15 m): the cable, how far along it, and which way travel runs from there. Every rider uses this.
	/// </summary>
	internal bool TryFindCable( Vector3 eye, Vector3 look, int team, out Track track, out float along, out float direction )
	{
		track = null;
		along = 0f;
		direction = 1f;

		var reach = DeadlockHeroData.ZipLine.MountDistance;
		float best = float.PositiveInfinity;
		foreach ( var candidate in Tracks )
		{
			if ( candidate.first < 0 || candidate.last <= candidate.first ) continue;
			for ( int i = candidate.first; i <= candidate.last; i++ )
			{
				if ( !CanRide( candidate, team, candidate.distances[i] ) ) continue;
				var p = WorldTransform.PointToWorld( candidate.points[i] );
				var delta = p - eye;
				float depth = delta.Dot( look );

				// The reach is the ability's MaxMountDistance2D: how far the cable may lie sideways from the eye.
				if ( depth <= 0 || delta.WithZ( 0f ).LengthSquared > reach * reach || delta.z < 0 ) continue;
				float miss = (delta - look * depth).Length;
				float score = miss + depth * .05f;
				if ( miss > 30 + depth * .07f || score >= best ) continue;
				best = score;
				track = candidate;
				along = candidate.distances[i];
			}
		}

		if ( track is null ) return false;
		direction = WorldTangent( track, along, 1f ).Dot( look ) >= 0 ? 1f : -1f;
		return true;
	}

	/// <summary>A point on a cable in world space.</summary>
	internal Vector3 WorldPoint( Track track, float distance ) => WorldTransform.PointToWorld( track.Sample( distance ) );

	/// <summary>Which way a cable runs at a point, as it is travelled in <paramref name="direction"/>.</summary>
	internal Vector3 WorldTangent( Track track, float distance, float direction ) =>
		(WorldTransform.PointToWorld( track.Sample( distance + 24f ) ) - WorldTransform.PointToWorld( track.Sample( distance - 24f ) )) * direction;

	private bool TryCatch( PlayerController pc )
	{
		var eye = pc.EyePosition;
		int team = DeadlockLaneRoutes.TeamFor( pc.GameObject );
		var look = pc.EyeTransform.Rotation.Forward;
		if ( !TryFindCable( eye, look, team, out var chosen, out var catchAt, out var catchDirection ) )
			return false;

		var point = WorldPoint( chosen, catchAt );
		var sight = Scene.Trace.Ray( eye, point ).IgnoreGameObjectHierarchy( pc.GameObject ).WithoutTags( "trigger" ).Run();
		if ( sight.Hit || sight.StartedSolid ) return false;

		along = catchAt;
		direction = catchDirection;
		current = chosen;
		rider = pc;
		approaching = true;
		latchTime = 0f;
		speed = DeadlockHeroData.ZipLine.LatchEndSpeed;
		// The grab has a moment to reach the cable, past the latch's own ramp.
		timeout = Time.Now + DeadlockHeroData.ZipLine.LatchMaxTime + 1f;
		return true;
	}

	protected override void OnFixedUpdate()
	{
		if ( current == null && rider is null ) return;
		if ( !Eligible( rider ) )
		{
			current = null;
			rider = null;
			return;
		}
		var body = rider.Body;
		if ( !Riding )
		{
			if ( rider.IsOnGround || Time.Now >= landingUntil ) rider = null;
			else if ( body.Velocity.z < -350 ) body.Velocity = body.Velocity.WithZ( -350 );
			return;
		}

		// Steer the existing rigidbody, keeping collisions, gravity and player ownership intact.
		var zip = DeadlockHeroData.ZipLine;
		var dt = Math.Clamp( Time.Delta, 0.001f, 0.05f );
		var multiplier = approaching ? 1 : 1 + DeadlockBridgeBonus.For( rider.GameObject, "MODIFIER_VALUE_ZIP_LINE_SPEED_PERCENTAGE" ) * .01f;
		if ( !approaching && Boost is { } boost && Time.Now < boostUntil )
			multiplier *= 1 + boost.Percent * .01f * Math.Clamp( (Time.Now - boostRampAt) / boost.Ramp, 0, 1 );
		int team = DeadlockLaneRoutes.TeamFor( rider.GameObject );

		// The grab reels the rider in at LatchInitialSpeed up to LatchSpeed within LatchMaxTime; the ride then builds
		// speed at ZipAcc toward ZipSpeedInner at the start of the cable and ZipSpeedOuter at its end.
		if ( !approaching )
		{
			var target = MathX.Lerp( zip.SpeedInner, zip.SpeedOuter, Math.Clamp( along / MathF.Max( current.Length, 1f ), 0f, 1f ) );
			target *= multiplier * current.SpeedScale( along, direction, team );
			speed += Math.Clamp( target - speed, -zip.Acceleration * dt, zip.Acceleration * dt );
			along += direction * speed * dt;
		}
		else
		{
			latchTime += dt;
			speed = MathX.Lerp( zip.LatchInitialSpeed, zip.LatchSpeed, latchTime / MathF.Max( zip.LatchMaxTime, 0.01f ) );
		}

		if ( along <= 0 || along >= current.Length || !CanRide( current, team, along ) ) { ReleaseDismount(); return; }
		if ( Time.Now > timeout ) { Release(); return; }
		float height = rider.CurrentHeight * rider.WorldScale.z;
		var destination = WorldTransform.PointToWorld( current.Sample( along ) ) - Vector3.Up * (height + 12);
		var delta = destination - rider.WorldPosition;
		if ( !(delta.Length <= (approaching ? 1000 : Math.Max( 120, speed * dt + 12 ))) ) { Release(); return; }
		if ( approaching && delta.Length < 18 )
		{
			approaching = false;
			timeout = Time.Now + current.Length / MathF.Max( zip.SpeedInner, 1f ) + 2;
		}
		var step = delta.Length <= speed * dt ? delta : delta.Normal * (speed * dt);
		float width = rider.BodyRadius * rider.WorldScale.x;
		var center = rider.WorldPosition + Vector3.Up * (height * 0.5f + 1);
		var sweep = Scene.Trace.Box( new Vector3( width, width, height - 2 ), center, center + step )
			.IgnoreGameObjectHierarchy( rider.GameObject ).WithoutTags( "trigger" ).Run();
		if ( sweep.Hit || sweep.StartedSolid ) { Release(); return; }
		rider.PreventGrounding( 0.1f );
		body.Velocity = step / dt;
	}

	private void Release()
	{
		if ( Riding && Eligible( rider ) )
		{
			var velocity = rider.Body.Velocity;
			var horizontal = velocity.WithZ( 0 );
			rider.Body.Velocity = (horizontal.Length > 280 ? horizontal.Normal * 280 : horizontal) + Vector3.Up * Math.Clamp( velocity.z, -250, 100 );
		}
		current = null;
		landingUntil = Time.Now + 10;
		readyAt = Time.Now + 0.5f;
	}

	/// <summary>
	/// Lets go at the end of a ride: the rider keeps its speed along the cable, held between
	/// DismountHorizontalMinSpeedPercent and _MaxSpeedPercent of it and under m_flDismountSpeedMax, and falls at
	/// DismountVerticalSpeed.
	/// </summary>
	private void ReleaseDismount()
	{
		if ( Riding && Eligible( rider ) )
		{
			var zip = DeadlockHeroData.ZipLine;
			var tangent = WorldTangent( current, Math.Clamp( along, 0f, current.Length ), direction ).WithZ( 0 );
			var horizontal = tangent.Length > 0.01f ? tangent.Normal : default;
			var lowest = MathF.Min( zip.DismountMinSpeedPercent, zip.DismountMaxSpeedPercent ) * .01f * zip.SpeedOuter;
			var highest = MathF.Max( lowest, MathF.Min( zip.DismountMaxSpeedPercent * .01f * zip.SpeedOuter, zip.DismountSpeedMax ) );
			rider.Body.Velocity = horizontal * Math.Clamp( speed, lowest, highest ) - Vector3.Up * zip.DismountVerticalSpeed;
		}
		current = null;
		readyAt = Time.Now + 0.5f;
	}

	protected override void OnDisabled()
	{
		Release();
		rider = null;
		foreach ( var (_, line) in cables ) if ( line.IsValid() ) line.GameObject.Destroy();
		cables.Clear();
	}
}
