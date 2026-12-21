using System;

namespace Deadlock;

[Hide]
public sealed partial class DeadlockBridge : Component
{
	public sealed class Stat
	{
		[Property] public string Name { get; set; }
		[Property] public float Minimum { get; set; }
		[Property] public float Maximum { get; set; }
	}

	public sealed class Item
	{
		[Property] public string Name { get; set; }
		[Property] public float Weight { get; set; }
		[Property] public float Duration { get; set; }
		[Property] public float StartMinute { get; set; }
		[Property] public float EndMinute { get; set; }
		[Property] public float Radius { get; set; }
		[Property] public float Reach { get; set; }
		[Property] public float Expiration { get; set; }
		[Property] public float Sheet { get; set; }
		[Property] public float Scale { get; set; }
		[Property] public Vector3 Tint { get; set; }
		[Property] public string Gained { get; set; }
		[Property] public string Buff { get; set; }
		[Property] public DeadlockMapAudioSource Spawn { get; set; }
		[Property] public DeadlockMapAudioSource Hum { get; set; }
		[Property] public DeadlockMapAudioSource Punch { get; set; }
		[Property] public DeadlockMapAudioSource Claim { get; set; }
		[Property] public List<Stat> Values { get; set; } = [];
		public float Value( string id, float minute )
		{
			foreach ( var stat in Values )
				if ( stat.Name == id ) return MathX.Lerp( stat.Minimum, stat.Maximum,
					Math.Clamp( (minute - StartMinute) / (EndMinute - StartMinute), 0, 1 ) );
			return 0;
		}
	}

	[Property] public List<Item> Items { get; set; } = [];
	[Property] public float Delay { get; set; }
	[Property] public float Interval { get; set; }
	[Property] public string Inactive { get; set; }
	[Property] public string Ambient { get; set; }
	[Property] public SkinnedModelRenderer Skin { get; set; }
	[Sync( SyncFlags.FromHost )] public int Choice { get; private set; }
	public Item Current => Choice > 0 && Choice <= Items.Count ? Items[Choice - 1] : null;
	private float start, next, expires, settle;
	private float retry;
	private int shown = -1;
	private GameObject display;
	private readonly List<DeadlockBridgeBonus> awards = [];

	private bool postgame, anchorClock;

	protected override void OnEnabled()
	{
		start = Time.Now;
		next = start + Delay;
	}

	internal void RestartClock( bool finished = false )
	{
		if ( !Networking.IsHost ) return;
		postgame = finished;
		anchorClock = !finished;
		ClearDisplay();
		foreach ( var bonus in awards ) if ( bonus.IsValid() ) bonus.Retire();
		awards.Clear();
		start = Time.Now;
		next = start + Delay;
		Choice = 0;
		shown = -1;
		settle = retry = 0;
	}

	protected override void OnUpdate()
	{
		if ( Scene.IsEditor || Items.Count == 0 || Interval <= 0 ) return;
		if ( Networking.IsHost && !IsProxy && !postgame )
		{
			if ( anchorClock )
			{
				anchorClock = false;
				start = Time.Now - Time.Delta;
				next = start + Delay;
			}
			if ( Time.Now >= next )
			{
				// The interval runs from map start, even when the last item was collected late.
				next += Interval * (1 + MathF.Floor( (Time.Now - next) / Interval ));
				float pick = Game.Random.Float( 0, Items.Sum( x => x.Weight ) );
				Choice = Items.Count;
				for ( int i = 0; i < Items.Count; i++ )
					if ( (pick -= Items[i].Weight) <= 0 ) { Choice = i + 1; break; }
				expires = Time.Now + Current.Expiration;
				shown = -1;
			}
			else if ( Choice != 0 && Time.Now >= expires ) Choice = 0;
		}
		if ( shown != Choice || (retry > 0 && Time.Now >= retry) ) Present();
		else if ( settle > 0 && Time.Now >= settle ) Play( Current is null ? "sewer_idle_closed" : "sewer_idle_open", true );
	}

	private void Play( string clip, bool loop )
	{
		settle = 0;
		if ( !Skin.IsValid() || Application.IsDedicatedServer ) return;
		Skin.UseAnimGraph = false;
		Skin.Sequence.Name = clip;
		Skin.Sequence.Looping = loop;
		Skin.Sequence.TimeNormalized = 0;
		if ( !loop ) settle = Time.Now + Math.Max( .05f, Skin.Sequence.Duration );
	}

	internal static GameObject Effect( string path, Vector3 point, Item item )
	{
		var go = new GameObject( false, "Bridge pickup" ) { WorldPosition = point };
		if ( !string.IsNullOrEmpty( path ) && DeadlockParticleSystem.Load( path ) is { } fx )
		{
			var effect = go.Components.Create<DeadlockParticleEffect>();
			effect.Particle = fx;
			if ( item != null ) effect.ControlPointValues = [
				new DeadlockControlPointValue { ControlPoint = 1, Value = new Vector3( item.Sheet, 0, 0 ) },
				new DeadlockControlPointValue { ControlPoint = 60, Value = item.Tint }
			];
		}
		return go;
	}

	private void Present()
	{
		bool wasOpen = shown > 0;
		shown = Choice;
		retry = 0;
		ClearDisplay();
		var item = Current;
		if ( item != null )
		{
			Play( "sewer_emerge", false );
			// The host publishes one traceable token. Clients only animate the station.
			if ( !Networking.IsHost || IsProxy ) return;
			display = Effect( Ambient, WorldPosition, item );
			display.NetworkMode = NetworkMode.Object;
			display.Network.SetOwnerTransfer( OwnerTransfer.Fixed );
			display.WorldScale = Vector3.One * item.Scale;
			display.Components.Create<SphereCollider>().Radius = item.Radius / item.Scale;
			display.Components.Create<Rigidbody>().MotionEnabled = false;
			var token = display.Components.Create<DeadlockTeamPickup>();
			token.Bridge = this;
			token.Spawn = item.Spawn;
			token.Hum = item.Hum;
			if ( Networking.IsActive && !display.NetworkSpawn( true, null ) )
			{
				ClearDisplay();
				retry = Time.Now + 1;
				return;
			}
		}
		else
		{
			Play( wasOpen ? "sewer_close" : "sewer_idle_closed", !wasOpen );
			if ( Application.IsDedicatedServer ) return;
			display = Effect( Inactive, WorldPosition, null );
		}
		display.Enabled = true;
	}

	internal bool Collect( DeadlockTeamPickup token, GameObject pawn, Vector3 origin )
	{
		if ( !Networking.IsHost || IsProxy || !Active || Scene.IsEditor || !pawn.IsValid() || !pawn.Enabled || pawn.Scene != Scene ||
			!token.IsValid() || !token.Active || display != token.GameObject || Current is not { } item ||
			Time.Now >= expires || Time.Now >= next || !(origin.Distance( WorldPosition ) <= item.Reach + item.Radius) ) return false;
		var ray = Scene.Trace.Ray( origin, WorldPosition ).IgnoreGameObjectHierarchy( pawn )
			.IgnoreGameObjectHierarchy( display ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
		if ( ray.Hit || ray.StartedSolid ) return false;
		var go = new GameObject( false, item.Name ) { WorldPosition = WorldPosition, NetworkMode = NetworkMode.Object };
		go.Network.SetOwnerTransfer( OwnerTransfer.Fixed );
		var bonus = go.Components.Create<DeadlockBridgeBonus>();
		bonus.Pawn = pawn;
		bonus.Spec = item;
		bonus.Minute = (Time.Now - start) / 60;
		if ( Networking.IsActive && !go.NetworkSpawn( true, null ) ) { go.Destroy(); return false; }
		Choice = 0;
		retry = 0;
		ClearDisplay();
		awards.RemoveAll( x => !x.IsValid() );
		awards.Add( bonus );
		foreach ( var old in Scene.GetAllComponents<DeadlockBridgeBonus>().ToArray() )
			if ( old != bonus && old.Pawn == pawn && old.Spec.Name == item.Name ) old.Retire();
		go.Enabled = true;
		return true;
	}

	private void ClearDisplay()
	{
		if ( display.IsValid() ) { display.Enabled = false; display.Destroy(); }
		display = null;
	}

	protected override void OnDisabled()
	{
		ClearDisplay();
		foreach ( var award in awards ) if ( award.IsValid() ) award.Retire();
		awards.Clear();
		shown = -1;
		retry = 0;
		if ( Networking.IsHost ) Choice = 0;
	}
}
