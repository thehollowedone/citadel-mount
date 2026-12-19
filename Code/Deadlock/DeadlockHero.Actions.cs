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
		burstShots = 0;
		spreadPenalty = recoilPitch = recoilYaw = 0f;
		parryWindow = parryCooldown = parrySpeed = 0f;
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
		if ( primary is not null && burstShots > 0 )
		{
			// The rest of a burst fires on its own clock, one volley every intra-burst time; a stun or a reload
			// drops what's left.
			if ( DeadlockStatus.IsStunned( GameObject ) || ReloadTime > 0 )
				burstShots = 0;
			else
			{
				burstTimer -= dt;
				while ( burstShots > 0 && burstTimer <= 0f && (capacity == 0 || Remaining > 0) )
				{
					burstShots--;
					burstTimer += primary.IntraBurst;
					FireVolley( primary );
				}
				if ( capacity > 0 && Remaining <= 0 ) burstShots = 0;
			}
		}
		if ( MoveState == HeroMoveState.Mantle || meleePhase != MeleePhase.None || actionDelay > 0 || DeadlockStatus.IsStunned( GameObject ) ) return;
		// Item actives are the game's instant casts: their bind presses fire whatever they can.
		if ( input.ActiveItems is not 0 && GetComponent<DeadlockItemActives>() is { } items )
			for ( var i = 0; i < 4; i++ )
				if ( (input.ActiveItems & (1 << i)) != 0 )
					items.Use( i );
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
			// Local practice reload until a mode supplies its inventory, as long as the weapon's own reload takes.
			ReloadTime = primary.ReloadDuration * Math.Clamp( 1 + GearReloadSpeed * .01f, .2f, 2f );
			if ( pendingAction is null ) Trigger( "reload" );
			return;
		}
		if ( !input.PrimaryHeld || primary.Damage <= 0 ) return;
		actionDelay = primary.Interval / (1 + MathF.Max( -99, GearFireRate + BridgeStat( "MODIFIER_VALUE_FIRE_RATE" ) ) * .01f);
		PrimaryUses++;
		FireVolley( primary );
		if ( primary.BurstCount > 1 )
		{
			// The rest of the burst fires on its own clock below, through empty clips and all.
			burstShots = primary.BurstCount - 1;
			burstTimer = primary.IntraBurst;
		}
	}

	/// <summary>A burst shot's reach: the weapon's range with the attack-range gear applied.</summary>
	private float VolleyRange( DeadlockHeroData.PrimaryAction primary )
	{
		var range = primary.Range;
		if ( GearAttackRangePercent != 0 && range > 0 ) range *= 1 + GearAttackRangePercent * .01f;
		return range;
	}

	/// <summary>
	/// Fires one shot of the primary: its pellets from the eye, each straying inside the weapon's cone (plus its own
	/// fixed scatter offset and the bloom the recent shots earned), what they find damaged once per victim. The
	/// target owns damage acceptance; the volley aggregates per receiver so it reads as one hit.
	/// </summary>
	private void FireVolley( DeadlockHeroData.PrimaryAction primary )
	{
		combatTime = OutOfCombatDelay;
		DeadlockVents.Reveal( GameObject );
		if ( primary.Capacity > 0 ) Remaining--;
		if ( pendingAction is null ) Trigger( "shoot" );
		if ( !string.IsNullOrWhiteSpace( primary.Flash ) && body.IsValid() && body.GetAttachment( "muzzle" ) is { } muzzle )
			PlayEffect( primary.Flash, muzzle.Position, EyeAngles.ToRotation(), false );

		spreadPenalty += primary.SpreadPenaltyPerShot;
		if ( primary.VerticalPunch > 0f || primary.HorizontalPunch > 0f )
		{
			// The camera kicks up (and to a random side) and Tick's recovery pays it back.
			var side = Game.Random.Float( -1, 1 );
			recoilPitch += primary.VerticalPunch;
			recoilYaw += primary.HorizontalPunch * side;
			EyeAngles = new Angles( EyeAngles.pitch + primary.VerticalPunch, EyeAngles.yaw + primary.HorizontalPunch * side, 0f );
		}

		// Pellets fan around where the reticle resolves to, not around the camera's own forward.
		var eye = WorldPosition + Vector3.Up * MathX.Lerp( CameraHeight, CameraCrouchingHeight, crouchFraction );
		var range = VolleyRange( primary );
		var aim = Aim( range );
		var direction = aim.Hit ? (aim.EndPosition - eye).Normal : EyeAngles.ToRotation().Forward;
		var spread = primary.Spread + spreadPenalty;

		Dictionary<Component.IDamageable, float> taken = null;
		Dictionary<Component.IDamageable, Vector3> points = null;
		for ( var i = 0; i < primary.Count; i++ )
		{
			var offsets = primary.ScatterOffsets;
			var scatter = offsets.Count > 0 ? offsets[Math.Min( i, offsets.Count - 1 )] : Vector2.Zero;
			var rotation = Rotation.From( scatter.x + Game.Random.Float( -spread, spread ), scatter.y + Game.Random.Float( -spread, spread ), 0f );
			var trace = Scene.Trace.Ray( eye, eye + rotation * direction * range )
				.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( PassableTag, "trigger" ).Run();
			if ( !trace.Hit || !trace.GameObject.IsValid() ||
				trace.GameObject.GetComponentInParent<Component.IDamageable>() is not { } receiver )
				continue;

			var t = primary.FalloffEnd > primary.FalloffStart
				? InverseLerp( primary.FalloffStart, primary.FalloffEnd, trace.Distance ) : 0f;
			var damage = primary.Damage * (1 + GearDamage * .01f);
			if ( GearCloseRangeDistance > 0 && trace.Distance <= GearCloseRangeDistance ) damage *= 1 + GearCloseRange * .01f;
			if ( GearLongRangeDistance > 0 && trace.Distance >= GearLongRangeDistance ) damage *= 1 + GearLongRange * .01f;
			if ( receiver is BaseCombatNpc or DeadlockMidbossDrop ) damage *= 1 + GearNonPlayerDamage * .01f;
			damage *= MathX.Lerp( primary.FalloffStartScale, primary.EndScale, Bias( t, primary.FalloffBias ) );

			taken ??= [];
			points ??= [];
			taken[receiver] = taken.GetValueOrDefault( receiver ) + damage;
			points[receiver] = trace.EndPosition;
		}

		if ( taken is null ) return;
		foreach ( var (receiver, damage) in taken )
		{
			var hit = new DamageInfo { Attacker = GameObject, Position = points[receiver], Damage = damage };
			DeadlockStatus.ScaleIncoming( (receiver as Component)?.GameObject, hit );
			receiver.OnDamage( hit );
			if ( GearLifesteal > 0 ) Heal( damage * GearLifesteal * .01f );
			DeadlockItemActives.NotifyHit( GameObject, (receiver as Component)?.GameObject, damage, melee: false );
		}
	}

	/// <summary>A slot is ready while its cooldown has run out, or while a charged one still holds a charge.</summary>
	private bool AbilityReady( int index, DeadlockHeroData.Slot skill )
		=> skill.Charges > 1 ? signatureCharges[index] > 0 : signatureTimers[index] <= 0;

	/// <summary>State for the HUD ability row: the slot's remaining cooldown, live charges and recharge timer.</summary>
	public float SignatureCooldownRemaining( int slot ) => signatureTimers[slot];
	public int SignatureChargesLeft( int slot ) => signatureCharges[slot];
	public float SignatureRechargeLeft( int slot ) => signatureRecharges[slot];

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

	/// <summary>
	/// A broken channel hands part of its slot's cooldown back, the game's REFUND_FULL / REFUND_HALF bits: the
	/// remaining timer shrinks by the channel's refund scale.
	/// </summary>
	internal void RefundChannelCooldown( DeadlockHeroData.Slot slot, float scale )
	{
		if ( !Networking.IsHost || Data?.Signatures is not { } signatures || scale <= 0f ) return;
		for ( var i = 0; i < signatures.Count && i < signatureTimers.Length; i++ )
			if ( ReferenceEquals( signatures[i], slot ) )
			{
				signatureTimers[i] *= 1 - Math.Clamp( scale, 0f, 1f );
				return;
			}
	}
}
