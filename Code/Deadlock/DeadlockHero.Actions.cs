using System;

namespace Deadlock;

public sealed partial class DeadlockHero
{
	public static Func<(string Name, string Title)[]> AvailableHeroes { get; set; }
	public int Remaining { get; private set; }
	public float ReloadTime { get; private set; }
	public int PrimaryUses { get; private set; }
	public float BridgeStat( string stat ) => DeadlockBridgeBonus.For( GameObject, stat );
	public int LoadedCapacity => (int)MathF.Ceiling( (Data?.Primary?.Capacity ?? 0) *
		(1 + (GearClip + BridgeStat( "MODIFIER_VALUE_AMMO_CLIP_SIZE_PERCENT" )) * .01f) );
	private float actionDelay;
	private readonly float[] signatureTimers = new float[4];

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
	}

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
			signatureTimers[i] = FastCooldowns ? 0 : MathF.Max( 0, signatureTimers[i] - dt );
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
			if ( ActivateSignature is null || signatureTimers[index] > 0 || Data.Signatures[index] is not { } skill ) return;
			var owner = Data;
			if ( !ActivateSignature( skill, Aim( skill.Range > 0 ? skill.Range : primary?.Range ?? 4000 ) ) || Data != owner ) return;
			DeadlockVents.Reveal( GameObject );
			signatureTimers[index] = MathF.Max( 0, skill.Cooldown * (1 - BridgeStat( "MODIFIER_VALUE_COOLDOWN_REDUCTION_PERCENTAGE" ) * .01f) );
			combatTime = OutOfCombatDelay;
			return;
		}
		if ( primary is null || ReloadTime > 0 ) return;
		if ( capacity > 0 && (Remaining == 0 || (input.Reload && Remaining < capacity)) )
		{
			// Local practice reload until a mode supplies its inventory.
			ReloadTime = 1.5f;
			if ( pendingAction is null ) Trigger( "reload" );
			return;
		}
		if ( !input.PrimaryHeld || primary.Damage <= 0 ) return;
		var hit = Aim( primary.Range );
		actionDelay = primary.Interval / (1 + BridgeStat( "MODIFIER_VALUE_FIRE_RATE" ) * .01f);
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
		receiver.OnDamage( new DamageInfo
		{
			Attacker = GameObject, Position = hit.EndPosition,
			Damage = primary.Damage * primary.Count * (1 + GearDamage * .01f) * MathX.Lerp( 1, primary.EndScale, t )
		} );
	}
}
