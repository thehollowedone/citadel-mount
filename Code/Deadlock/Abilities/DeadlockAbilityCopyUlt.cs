using System;

namespace Deadlock;

/// <summary>
/// The Magician's Copy Ult (ability_magician_copyult): the Magician tethers an enemy hero within AbilityCastRange
/// (20m) and copies their ultimate, playing it once from its own cast at that victim - the game instead hands the
/// copied slot to the Magician for CopiedUltWindow (9s) and takes CopyCooldownPercentage (60) of the copied
/// cooldown, neither of which the mount's four fixed signature slots can hold. A victim whose ultimate has no cast
/// in this mount leaves the copy's tether and nothing else. The copied cast keeps its own numbers and its own
/// particles, scaled by the Magician's spirit as its copier.
/// </summary>
public sealed class DeadlockAbilityCopyUlt : DeadlockAbility
{
	private DeadlockAbility copied;

	public DeadlockAbilityCopyUlt( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool ClaimsMovement => copied is { ClaimsMovement: true };

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Aimed( aim ) is not { } target ) return false;

		var chest = target.WorldPosition + Vector3.Up * 32f;
		Play( Slot.Data?.GetStringProperty( "m_CopyTetherParticle" ), chest, Rotation.LookAt( chest - Hero.WorldPosition ), true );
		PlaySound( Slot.ImpactSound, chest );
		Hero.Trigger( Slot.CastAction );

		var slot = target.GetComponentInParent<DeadlockHero>()?.Data?.Signatures is { Count: > 3 } signatures ? signatures[3] : null;
		copied = slot is null ? null : DeadlockAbilities.Create( Hero, slot );
		// Copying a copy casts into the other Magician again and builds theirs, without end.
		if ( copied is DeadlockAbilityCopyUlt ) copied = null;
		if ( copied is null )
		{
			Finish();
			return true;
		}

		var from = Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.7f);
		var borrow = Hero.Scene.Trace.Ray( from, chest )
			.IgnoreGameObjectHierarchy( Hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();
		if ( !copied.Cast( borrow ) )
			copied = null;
		if ( copied is null )
			Finish();
		return true;
	}

	public override void Tick( float dt )
	{
		if ( copied is null ) return;
		copied.Tick( dt );
		if ( !copied.Finished ) return;
		copied.End();
		copied.StopLoops();
		copied = null;
		Finish();
	}

	public override void Move( float dt ) => copied?.Move( dt );

	public override void End()
	{
		copied?.End();
		copied?.StopLoops();
		copied = null;
	}

	/// <summary>The enemy hero the copy lands on: what the cast aimed at, else the nearest one to the aim's point.</summary>
	private GameObject Aimed( SceneTraceResult aim )
	{
		if ( aim.GameObject.IsValid() && aim.GameObject.GetComponentInParent<DeadlockHero>() is { Active: true } picked &&
			picked.GameObject != Hero.GameObject && IsEnemy( picked.GameObject ) )
			return picked.GameObject;

		var reach = Property( "AbilityCastRange", 20f * DeadlockHeroData.UnitsPerMeter );
		GameObject best = null;
		var closest = float.MaxValue;
		foreach ( var hero in Hero.Scene.GetAllComponents<DeadlockHero>() )
		{
			if ( !hero.Active || hero.GameObject == Hero.GameObject || !IsEnemy( hero.GameObject ) ) continue;
			if ( hero.Data?.Signatures is not { Count: > 3 } signatures || !DeadlockAbilities.Implements( signatures[3] ) ) continue;

			var distance = (hero.WorldPosition - aim.EndPosition).WithZ( 0f ).Length;
			if ( distance > reach || distance >= closest ) continue;
			closest = distance;
			best = hero.GameObject;
		}
		return best;
	}
}
