namespace Deadlock;

[Hide]
public sealed partial class DeadlockBonk : Component
{
	[Property] public ModelCollider Volume { get; set; }
	[Property] public float Range { get; set; }
	[Property] public DeadlockMapAudioSource Cue { get; set; }
	private readonly List<Collider> contacts = [];
	private bool touching;
	private SoundHandle sound;
	private float next;

	protected override void OnUpdate()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer ) return;
		contacts.Clear();
		if ( Volume.IsValid() && Volume.Active && Volume.IsTrigger ) Volume.GetTouching( contacts );
		bool near = false;
		foreach ( var collider in contacts )
		{
			if ( !collider.IsValid() || collider.IsTrigger || collider.IsProxy ) continue;
			var pc = collider.GetComponentInParent<PlayerController>();
			Vector3 head;
			if ( pc.IsValid() && pc.Active && !pc.IsProxy && pc.Body.IsValid() && !pc.Body.Tags.Has( "noclip" ) )
				head = pc.EyePosition;
			else continue;
			if ( !InRange( pc.GameObject, head ) ) continue;
			near = true;
			break;
		}
		if ( !near )
			foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
				if ( !hero.IsProxy && hero.TouchesVolume( Volume ) && InRange( hero.GameObject, hero.WorldPosition + Vector3.Up * hero.Controller.Height ) )
				{
					near = true;
					break;
				}
		touching = near;

		bool InRange( GameObject body, Vector3 head )
		{
			if ( !(Volume.FindClosestPoint( head ).DistanceSquared( head ) <= Range * Range) ) return false;
			if ( !touching && Time.Now >= next )
			{
				sound?.Stop( 0.03f );
				sound = DeadlockMapAudio.PlayAt( Cue, body, head );
				if ( sound is not null ) sound.DistanceAttenuation = true;
				next = Time.Now + 0.4f;
			}
			return true;
		}
	}

	protected override void OnDisabled()
	{
		sound?.Stop( 0 );
		sound = null;
		contacts.Clear();
		touching = false;
		next = 0;
	}
}
