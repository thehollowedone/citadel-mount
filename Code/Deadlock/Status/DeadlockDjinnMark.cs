using System;

namespace Deadlock;

/// <summary>
/// Mirage's Djinn's Mark on a victim (<c>modifier_mirage_sand_phantom_passive_victim</c>): the marks the Sand
/// Phantom leaves with each proc, up to the ability's MaxStacks, falling off together after
/// VictimStackDuration. The game applies its modifier several times on one victim, which is what the stacks
/// are; it lives on the victim so the marks outlast the cast that placed them.
/// </summary>
public sealed class DeadlockDjinnMark : Component
{
	public int Stacks { get; private set; }

	/// <summary>Who marked it: the damage a consumed stack deals is that hero's.</summary>
	public GameObject Source { get; private set; }

	private float until;

	/// <summary>Lays one mark on, and hands back how many the victim now carries.</summary>
	internal int Add( GameObject source, int max, float duration )
	{
		Source = source;
		Stacks = Math.Min( Math.Max( max, 1 ), Stacks + 1 );
		until = Time.Now + MathF.Max( duration, 0.1f );
		return Stacks;
	}

	private void Update()
	{
		if ( Stacks > 0 && Time.Now >= until ) Destroy();
	}

	/// <summary>
	/// Lays one mark on a victim and pays out what the last one is worth: the mark up to <paramref name="max"/>
	/// stacks for <paramref name="duration"/> seconds, and once the stack is full it is consumed for
	/// <paramref name="damage"/> times <paramref name="perStack"/> for each mark it carried, wearing the
	/// modifier's own applied and explode particles. The weapon proc and the ability's press both come here.
	/// </summary>
	internal static void Strike( DeadlockHero caster, GameObject victim, KVObject mark,
		int max, float duration, float damage, float perStack )
	{
		if ( !caster.IsValid() || !victim.IsValid() ||
			victim.GetComponentInParent<Component.IDamageable>() is not { } receiver ) return;

		var placed = victim.GetComponent<DeadlockDjinnMark>() ?? victim.Components.Create<DeadlockDjinnMark>();
		var stacks = placed.Add( caster.GameObject, max, duration );
		Play( caster, mark?.GetStringProperty( "m_StackAppliedParticle" ), victim );
		DeadlockMapAudio.PlayEvent( mark?.GetStringProperty( "m_ApplyStackSound" ), victim, victim.WorldPosition );
		if ( stacks < Math.Max( max, 1 ) ) return;

		placed.Destroy();
		Play( caster, mark?.GetStringProperty( "m_ExplodeParticle" ), victim );
		DeadlockMapAudio.PlayEvent( mark?.GetStringProperty( "m_ConsumeMaxStacksSound" ), victim, victim.WorldPosition );

		var hit = new DamageInfo { Attacker = caster.GameObject, Position = victim.WorldPosition,
			Damage = damage * MathF.Max( perStack, 1f ) * stacks };
		hit.Tags.Add( "ability" );
		DeadlockStatus.ScaleIncoming( victim, hit );
		receiver.OnDamage( hit );
	}

	private static void Play( DeadlockHero caster, string path, GameObject victim )
	{
		if ( !string.IsNullOrWhiteSpace( path ) )
			caster.PlayEffect( path, victim.WorldPosition + Vector3.Up * 32f, Rotation.Identity, false );
	}
}
