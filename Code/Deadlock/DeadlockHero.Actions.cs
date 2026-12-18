using System;
using Sandbox.Npcs;

namespace Deadlock;

public sealed partial class DeadlockHero
{
	public static Func<(string Name, string Title)[]> AvailableHeroes { get; set; }
	public int Remaining { get; private set; }
	public float ReloadTime { get; private set; }
	public int PrimaryUses { get; private set; }
	public float BridgeStat( string stat ) => DeadlockBridgeBonus.For( GameObject, stat );
	public int LoadedCapacity
	{
		get
		{
			var capacity = Data?.Primary?.Capacity ?? 0;
			if ( capacity <= 0 ) return 0;
			return (int)MathF.Ceiling( Math.Max( 1, capacity + GearClipBonus ) *
				(1 + (GearClipPercent + BridgeStat( "MODIFIER_VALUE_AMMO_CLIP_SIZE_PERCENT" )) * .01f) );
		}
	}
	private float actionDelay;
	private readonly float[] signatureTimers = new float[4];

	// A charged slot (the game's AbilityCharges) holds its charges and recharges one every
	// AbilityCooldownBetweenCharge; uncharged slots just run their cooldown timer.
	private readonly int[] signatureCharges = new int[4];
	private readonly float[] signatureRecharges = new float[4];

	/// <summary>Return true only when the host mode accepted and applied the requested ability.</summary>
	public Func<DeadlockHeroData.Slot, SceneTraceResult, bool> ActivateSignature { get; set; }

	public bool SelectHero( string choice )
	{
		if ( IsProxy || !Networking.IsHost || string.IsNullOrWhiteSpace( choice ) || AvailableHeroes is null ) return false;
		var options = AvailableHeroes();
		var match = options.FirstOrDefault( h => string.Equals( h.Name, choice, StringComparison.OrdinalIgnoreCase ) );
		if ( match.Name is null )
		{
			var titles = options.Where( h => string.Equals( h.Title, choice, StringComparison.OrdinalIgnoreCase ) ).Take( 2 ).ToArray();
			if ( titles.Length != 1 ) return false;
			match = titles[0];
		}
		if ( Hero == match.Name && Data?.Name == Hero ) return true;
		if ( DeadlockHeroData.Load( match.Name ) is null ) return false;
		Hero = match.Name;
		if ( controller is not null ) LoadHero();
		return true;
	}

	private void ResetActions()
	{
		actionDelay = ReloadTime = 0;
		PrimaryUses = 0;
		Remaining = LoadedCapacity;
		Array.Clear( signatureTimers );
		Array.Clear( signatureRecharges );
		for ( var i = 0; i < signatureCharges.Length; i++ )
			signatureCharges[i] = Data?.Signatures is { Count: 4 } signatures ? Math.Max( 1, signatures[i]?.Charges ?? 1 ) : 1;
	}

	/// <summary>The hero's own casting, when no host mode brings its own.</summary>
	private bool CastSignature( DeadlockHeroData.Slot skill, SceneTraceResult aim ) => abilities?.Cast( skill, aim ) ?? false;

	/// <summary>Resolve the reticle from the shoulder, then enforce the actor's own line of sight.</summary>
	public SceneTraceResult Aim( float range )
	{
		var rotation = EyeAngles.ToRotation();
		var eye = WorldPosition + Vector3.Up * MathX.Lerp( CameraHeight, CameraCrouchingHeight, crouchFraction );
		var distance = float.IsFinite( range ) ? Math.Clamp( range, 1, 50000 ) : 1;
		var shoulder = Scene.Trace.Ray( eye, eye + rotation.Right * CameraShoulder ).Radius( 8 )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( PassableTag, "trigger" ).Run().EndPosition;
		var point = Scene.Trace.Ray( shoulder, shoulder + rotation.Forward * distance )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( PassableTag, "trigger" ).Run().EndPosition;
		var delta = point - eye;
		return Scene.Trace.Ray( eye, eye + delta.Normal * MathF.Min( delta.Length + 1, distance ) )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( PassableTag, "trigger" ).Run();
	}

	private void UpdateActions( float dt )
	{
		if ( IsProxy || !Networking.IsHost || Scene.IsEditor || !float.IsFinite( dt ) ) return;
		actionDelay = MathF.Max( 0, actionDelay - dt );
		for ( int i = 0; i < signatureTimers.Length; i++ )
		{
			signatureTimers[i] = FastCooldowns ? 0 : MathF.Max( 0, signatureTimers[i] - dt );
			if ( FastCooldowns )
			{
				signatureCharges[i] = Data?.Signatures is { Count: 4 } all && all[i] is { } slot ? slot.Charges : 1;
				continue;
			}
			if ( Data?.Signatures is not { Count: 4 } signatures || signatures[i] is not { Charges: > 1 } charged || signatureCharges[i] >= charged.Charges )
				continue;
			signatureRecharges[i] -= dt;
			if ( signatureRecharges[i] > 0 ) continue;
			signatureCharges[i]++;
			signatureRecharges[i] = charged.ChargeInterval;
		}
		var primary = Data.Primary;
		var capacity = LoadedCapacity;
		Remaining = Math.Min( Remaining, capacity );
		if ( ReloadTime > 0 )
		{
			ReloadTime = MathF.Max( 0, ReloadTime - dt );
			if ( ReloadTime == 0 ) Remaining = capacity;
		}
		if ( MoveState == HeroMoveState.Mantle || meleePhase != MeleePhase.None || actionDelay > 0 ) return;
		if ( input.Signature is >= 1 and <= 4 )
		{
			var index = input.Signature - 1;
			if ( ActivateSignature is null || Data.Signatures[index] is not { } skill || !AbilityReady( index, skill ) ) return;
			var owner = Data;
			if ( !ActivateSignature( skill, Aim( skill.Range > 0 ? skill.Range : primary?.Range ?? 4000 ) ) || Data != owner ) return;
			DeadlockVents.Reveal( GameObject );
			AbilitySpent( index, skill );
			combatTime = OutOfCombatDelay;
			return;
		}
		if ( primary is null || ReloadTime > 0 ) return;
		if ( capacity > 0 && (Remaining == 0 || (input.Reload && Remaining < capacity)) )
		{
			// Local practice reload until a mode supplies its inventory.
			ReloadTime = 1.5f * Math.Clamp( 1 + GearReloadSpeed * .01f, .2f, 2f );
			if ( pendingAction is null ) Trigger( "reload" );
			return;
		}
		if ( !input.PrimaryHeld || primary.Damage <= 0 ) return;
		var range = primary.Range;
		if ( GearAttackRangePercent != 0 && range > 0 ) range *= 1 + GearAttackRangePercent * .01f;
		var hit = Aim( range );
		var fireRate = MathF.Max( -99, GearFireRate + BridgeStat( "MODIFIER_VALUE_FIRE_RATE" ) );
		actionDelay = primary.Interval / (1 + fireRate * .01f);
		combatTime = OutOfCombatDelay;
		PrimaryUses++;
		DeadlockVents.Reveal( GameObject );
		if ( primary.Capacity > 0 ) Remaining--;
		if ( pendingAction is null ) Trigger( "shoot" );
		if ( !string.IsNullOrWhiteSpace( primary.Flash ) && body.IsValid() && body.GetAttachment( "muzzle" ) is { } muzzle )
			PlayEffect( primary.Flash, muzzle.Position, EyeAngles.ToRotation(), false );
		if ( !hit.Hit || !hit.GameObject.IsValid() ||
			hit.GameObject.GetComponentInParent<Component.IDamageable>() is not { } receiver ) return;
		// A practice hit aggregates the volley at the reticle. The target owns damage acceptance.
		var t = primary.FalloffEnd > primary.FalloffStart
			? InverseLerp( primary.FalloffStart, primary.FalloffEnd, hit.Distance ) : 0;
		var damage = primary.Damage * primary.Count * (1 + GearDamage * .01f);
		if ( GearCloseRangeDistance > 0 && hit.Distance <= GearCloseRangeDistance ) damage *= 1 + GearCloseRange * .01f;
		if ( GearLongRangeDistance > 0 && hit.Distance >= GearLongRangeDistance ) damage *= 1 + GearLongRange * .01f;
		if ( receiver is BaseCombatNpc or DeadlockMidbossDrop ) damage *= 1 + GearNonPlayerDamage * .01f;
		damage *= MathX.Lerp( 1, primary.EndScale, t );
		receiver.OnDamage( new DamageInfo
		{
			Attacker = GameObject, Position = hit.EndPosition, Damage = damage
		} );
		if ( GearLifesteal > 0 ) Heal( damage * GearLifesteal * .01f );
	}

	/// <summary>A slot is ready while its cooldown has run out, or while a charged one still holds a charge.</summary>
	private bool AbilityReady( int index, DeadlockHeroData.Slot skill )
		=> skill.Charges > 1 ? signatureCharges[index] > 0 : signatureTimers[index] <= 0;

	private void AbilitySpent( int index, DeadlockHeroData.Slot skill )
	{
		if ( skill.Charges > 1 )
		{
			signatureCharges[index]--;
			if ( signatureRecharges[index] <= 0 )
				signatureRecharges[index] = skill.ChargeInterval;
			return;
		}
		signatureTimers[index] = MathF.Max( 0, skill.Cooldown *
			(1 - (GearCooldownReduction + BridgeStat( "MODIFIER_VALUE_COOLDOWN_REDUCTION_PERCENTAGE" )) * .01f) );
	}
}
