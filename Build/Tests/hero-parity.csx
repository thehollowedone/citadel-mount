// Plays every released hero the way a player does - gun, reload, melee, the four signature slots, a hit, a
// knockout, the respawn - and judges each step against the number the hero's own VData gave it: the primary
// weapon's damage and clip, m_mapStartingStats' melee damage, each slot's Damage and its summon's health and
// lifetime. A step that does nothing is named with its hero and its step rather than passing quietly. Heroes
// stand on pads 3000 units apart, so one area cast cannot reach another's mark, and one that overruns its
// budget is recorded so the run moves on instead of ending early.
// A slot is not a reading taken when the window shuts: the window is sampled as it runs, and each thing a cast
// can do is judged on whether it happened at any point in it - a modifier that landed and expired, a body that
// stood and fell, a payload the ability's own fuse brought in after the first second.
var mount = await Sandbox.Mounting.Directory.Mount( "citadel" );
if ( mount?.IsMounted != true ) return new { Ready = false };
var roster = Deadlock.DeadlockHero.AvailableHeroes?.Invoke();
if ( roster is not { Length: > 0 } ) return new { Ready = false, error = "No playable heroes" };

var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
var abilityProperty = typeof( Deadlock.DeadlockHeroData ).GetMethod( "AbilityProperty",
	System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic );
if ( abilityProperty is null ) return new { Ready = false, missing = "DeadlockHeroData.AbilityProperty" };

// A slot property as the game writes it: meters in, game units out.
float Prop( Deadlock.DeadlockHeroData.Slot slot, string name, float fallback = 0f )
	=> slot?.Data is null ? fallback : (float)abilityProperty.Invoke( null, new object[] { slot.Data, name, fallback } );

string Origin( Exception ex )
{
	if ( ex.TargetSite?.DeclaringType?.FullName is { Length: > 0 } site ) return site;
	var trace = ex.StackTrace;
	if ( string.IsNullOrEmpty( trace ) ) return ex.GetType().Name;
	foreach ( var line in trace.Split( '\n' ) )
	{
		var at = line.IndexOf( "Deadlock.", StringComparison.Ordinal );
		if ( at >= 0 ) return line[at..].Split( '(' )[0].Trim();
	}
	return trace.Split( '\n' )[0].Trim();
}

// The heroes' own forward: identity's forward is +X, which every pad uses.
var forward = new Vector3( 1f, 0f, 0f );
const float PadSpacing = 3000f;
// Six seconds covers the slowest fuse the roster states (the sticky bomb's 3.5, the static charge's 4) with the
// cast delay and flight on top; the window is sampled, so a longer one costs only time.
const int SlotWindowFrames = 360;
const float BatchSeconds = 480f;
const float RunSeconds = 1200f;
var heroBudget = System.TimeSpan.FromSeconds( 60 );

var failures = new List<string>();
var rows = new List<object>();
int ticks = 0;
var clock = System.Diagnostics.Stopwatch.StartNew();

for ( int start = 0; start < roster.Length; start += 4 )
{
	var batch = roster.Skip( start ).Take( 4 ).ToArray();
	var scene = new Scene();
	try
	{
		using var scope = scene.Push();
		var floor = new GameObject( true, "Hero pad" ).Components.Create<BoxCollider>();
		floor.Static = true;
		floor.Center = new Vector3( PadSpacing * 2f, 0f, -16f );
		floor.Scale = new Vector3( PadSpacing * 8f, 4000f, 32f );

		void Tick( int frames )
		{
			for ( var i = 0; i < frames; ++i ) { scene.GameTick( 1f / 60 ); ticks++; }
		}

		var batchWatch = System.Diagnostics.Stopwatch.StartNew();
		for ( var index = 0; index < batch.Length; ++index )
		{
			var name = batch[index].Name;
			var pad = new Vector3( PadSpacing * index, 0f, 2f );
			var heroFailures = new List<string>();
			var steps = new List<string>();
			var heroWatch = System.Diagnostics.Stopwatch.StartNew();

			void Expect( string step, bool ok, string detail )
			{
				steps.Add( step );
				if ( ok ) return;
				heroFailures.Add( $"{name} {step}: {detail}" );
			}

			var stopped = false;
			bool Spent( System.Diagnostics.Stopwatch watch )
			{
				if ( !stopped && watch.Elapsed <= heroBudget && batchWatch.Elapsed.TotalSeconds < BatchSeconds &&
					clock.Elapsed.TotalSeconds < RunSeconds ) return true;
				if ( !stopped ) heroFailures.Add( $"{name} budget: {watch.Elapsed.TotalSeconds:0.0}s in and {clock.Elapsed.TotalSeconds:0.0}s through the run, so the rest of its steps were not run" );
				stopped = true;
				return false;
			}

			Deadlock.DeadlockHero hero = null;
			try
			{
				var go = new GameObject( false, name ) { WorldPosition = pad };
				hero = go.Components.Create<Deadlock.DeadlockHero>();
				hero.StartAtSpawnPoint = false;
				hero.Hero = name;
				go.Enabled = true;
				Tick( 3 );
				if ( hero.Data?.Name != name ) throw new Exception( $"the hero did not load its data ({hero.Hero})" );
				var data = hero.Data;
				var type = hero.GetType();
				var timersField = type.GetField( "signatureTimers", flags );
				var chargesField = type.GetField( "signatureCharges", flags );
				var abilitiesField = type.GetField( "abilities", flags );
				// The respawn clock is the hero's synced Recovery property; it is no longer a private field.
				var recoveryField = type.GetProperty( "Recovery", flags | System.Reflection.BindingFlags.Public );
				var healthProperty = type.GetProperty( "Health", flags | System.Reflection.BindingFlags.Public );
				// What a key answered when it did not take: the refusal the hero gave, the swing still in its state
				// time, the shot's own action cooldown.
				var refusalProperty = type.GetProperty( "CastRefusal", flags | System.Reflection.BindingFlags.Public );
				var meleePhaseField = type.GetField( "meleePhase", flags );
				var actionDelayField = type.GetField( "actionDelay", flags );
				var resourceValue = type.GetProperty( "ResourceValue", flags | System.Reflection.BindingFlags.Public );
				if ( timersField is null || chargesField is null || abilitiesField is null || recoveryField is null )
				{
					var seen = type.GetFields( flags ).Select( f => f.Name )
						.Where( n => n.Contains( "signature" ) || n == "abilities" || n == "recovery" ).ToArray();
					throw new Exception( "the hero lost signatureTimers/signatureCharges/abilities/Recovery: " + type.FullName +
						" from " + type.Assembly.GetName().Name + " " + type.Assembly.GetName().Version + ", " +
						type.GetFields( flags ).Length + " instance non-public fields, signature-ish [" + string.Join( ",", seen ) + "]" );
				}
				float[] Timers() => (float[])timersField.GetValue( hero );
				int[] Charges() => (int[])chargesField.GetValue( hero );
				Deadlock.DeadlockAbilities Abilities() => (Deadlock.DeadlockAbilities)abilitiesField.GetValue( hero );
				void Revive()
				{
					if ( hero.KnockedOut ) healthProperty?.SetValue( hero, hero.MaxHealth );
				}
				string Refusal() => refusalProperty?.GetValue( hero ) as string ?? "";
				string Phase() => meleePhaseField?.GetValue( hero )?.ToString() ?? "?";
				float ActionDelay() => actionDelayField?.GetValue( hero ) is float delay ? delay : 0f;
				// A key waits for the hero to be free. A swing in its state time and the shot's own cooldown both
				// refuse the next press the way the game does, so a case that presses through them measures the
				// refusal and not the step.
				void Settle()
				{
					for ( var f = 0; f < 90; ++f )
					{
						if ( Phase() == "None" && ActionDelay() <= 0f && !Abilities().Casting ) return;
						Tick( 1 );
					}
				}
				// A fresh key press: no cast still running, the slot's cooldown run out and its charges whole.
				void Ready( int slot )
				{
					Abilities().Clear();
					Timers()[slot] = 0f;
					Charges()[slot] = Math.Max( 1, data.Signatures[slot]?.Charges ?? 1 );
					Revive();
				}

				Deadlock.DeadlockPracticeTarget Dummy( Vector3 at )
				{
					var target = new GameObject( true, "Mark" ) { WorldPosition = at };
					target.Components.Create<BoxCollider>().Scale = new Vector3( 260f, 260f, 340f );
					var mark = target.Components.Create<Deadlock.DeadlockPracticeTarget>();
					mark.Capacity = 1_000_000f;
					return mark;
				}
				// A body with health and a collider for the strikes that read a real health bar, since a
				// practice mark takes a melee blow as a button press and only ever loses one point. Hero-tall, so the
				// strike's reach is what this case measures rather than the body's size.
				Deadlock.DeadlockSentry Stand( Vector3 at )
				{
					var unit = new GameObject( true, "Stand" ) { WorldPosition = at };
					var hull = unit.Components.Create<BoxCollider>();
					hull.Center = Vector3.Up * 70f;
					hull.Scale = new Vector3( 48f, 48f, 140f );
					var body = unit.Components.Create<Deadlock.DeadlockSentry>();
					body.Owner = hero;
					body.MaxHealth = body.Health = 1_000_000f;
					body.Lifetime = 1_000_000f;
					body.Dps = 0f;
					body.Range = 0f;
					return body;
				}
				// Every body a cast can stand up: the turret's own component and the summon the helper, the
				// gravestone and its shamblers wear.
				( GameObject Go, float MaxHealth, float Lifetime )[] Bodies()
					=> scene.GetAllComponents<Deadlock.DeadlockSummon>().Select( b => (b.GameObject, b.MaxHealth, b.Lifetime) )
						.Concat( scene.GetAllComponents<Deadlock.DeadlockSentry>().Select( b => (b.GameObject, b.MaxHealth, b.Lifetime) ) )
						.ToArray();
				// What a body carries from the status layer: the names of the modifiers riding it right now.
				string[] Marks( GameObject body )
					=> body.IsValid() && body.GetComponentInParent<Deadlock.DeadlockStatusHost>() is { } host
						? host.Snapshot().Select( s => s.Spec.Name ?? "" ).Where( n => n.Length > 0 ).ToArray()
						: Array.Empty<string>();
				// What a cast's buffs read as: the five the hero carries as counters rather than as modifiers.
				string Buffers()
					=> $"{hero.BuffFireRate}/{hero.BuffWeaponDamage}/{hero.BuffMagicDamage}/{hero.BuffLifesteal}/{(hero.BuffUnlimitedAmmo ? 1 : 0)}";
				Deadlock.DeadlockStatusSpec Spec( GameObject body, string name )
					=> body.IsValid() && body.GetComponentInParent<Deadlock.DeadlockStatusHost>() is { } host
						? host.Snapshot().Select( s => s.Spec ).FirstOrDefault( s => s?.Name == name )
						: null;

				// Possess it: the session script host has no playing game, so the possessor is the pawn a
				// real press would have made, and the same watch the live loop applies is applied here.
				if ( Spent( heroWatch ) )
				{
					var possession = go.Components.Create<Deadlock.HeroPossession>();
					var pawn = new GameObject( true, "Possessor" ) { WorldPosition = pad + forward * 40f };
					pawn.Components.Create<PlayerController>();
					pawn.NetworkSpawn( true, null );
					Tick( 2 );
					typeof( Deadlock.HeroPossession ).GetProperty( "Possessor" )?.SetValue( possession, pawn );
					var watch = typeof( Deadlock.HeroPossession ).GetMethod( "ApplyWatch", flags );
					watch?.Invoke( possession, null );
					var possessed = possession.IsPossessed && possession.Possessor == pawn;
					pawn.GetComponent<PlayerController>().EyeAngles = new Angles( 0f, 30f, 0f );
					Tick( 3 );
					var aim = MathF.Abs( hero.EyeAngles.yaw - 30f ) < 1f;
					Expect( "possess", possessed, "the hero did not answer the possessor's press" );
					Expect( "possess aim", aim, $"the hero aimed {hero.EyeAngles.yaw:0.#} while its possessor looked 30" );
					typeof( Deadlock.HeroPossession ).GetMethod( "Release", flags )?.Invoke( possession, null );
					watch?.Invoke( possession, null );
					Tick( 1 );
					pawn.Destroy();
					Tick( 1 );
					hero.EyeAngles = new Angles( 0f, 0f, 0f );
				}

				// The gun: one trigger pull spends its rounds and lands the weapon's own damage on the mark.
				if ( Spent( heroWatch ) )
				{
					var primary = data.Primary;
					var mark = primary is null ? null : Dummy( pad + forward * 220f );
					Tick( 2 );
					if ( primary is null || hero.LoadedCapacity <= 0 )
					{
						Expect( "gun", false, primary is null ? "the hero's data binds no primary weapon" : "the weapon has no clip" );
					}
					else
					{
						var capacity = hero.LoadedCapacity;
						hero.Simulate( new Deadlock.DeadlockHero.HeroInput { Reload = true }, 1f / 60 );
						for ( var f = 0; f < 600 && hero.Remaining < capacity; ++f ) hero.Simulate( new Deadlock.DeadlockHero.HeroInput(), 1f / 60 );
						var holding = primary.ChargesUp && primary.ChargeUpTime > 0f;
						var shot = holding && primary.ChargedDamage > 0f ? primary.ChargedDamage : primary.Damage;
						var perVolley = shot * Math.Max( 1, primary.Count );
						var before = hero.Remaining;
						var uses = hero.PrimaryUses;
						for ( var f = 0; f < 180 && mark.DamageTaken <= 0f; ++f )
							hero.Simulate( new Deadlock.DeadlockHero.HeroInput { PrimaryHeld = holding || f == 0 }, 1f / 60 );
						// A burst pays the rest of its volleys on its own clock.
						for ( var f = 0; f < 90 && mark.DamageTaken <= 0f; ++f ) hero.Simulate( new Deadlock.DeadlockHero.HeroInput(), 1f / 60 );
						var volleys = hero.PrimaryUses - uses;
						var owed = perVolley * Math.Max( 1, volleys );
						var spent = before - hero.Remaining;
						Expect( "gun ammo", spent == Math.Max( 1, volleys ) * Math.Max( 1, primary.AmmoPerShot ),
							$"spent {spent} of a {capacity} clip over {volleys} volleys" );
						Expect( "gun damage", volleys > 0 && MathF.Abs( mark.DamageTaken - owed ) <= owed * .15f + 1f,
							$"landed {mark.DamageTaken:0.##} where the weapon's {volleys} volleys owe {owed:0.##} ({primary.Key})" );
						// The reload: the clip comes back whole over the weapon's own reload time. The key is held, so a
						// press inside the shot's action cooldown starts the reload when that clears, and a weapon that
						// loads a shell at a time keeps feeding while the key is down.
						var shortfall = Math.Max( 0, capacity - hero.Remaining );
						var shells = primary.ReloadPerShell;
						var owedReload = primary.ReloadDuration * (shells ? shortfall : 1) +
							(shells && hero.Remaining == 0 ? MathF.Max( 0f, primary.ReloadFirstShellDelay ) : 0f);
						var reloaded = 0;
						var started = -1;
						for ( ; reloaded < Math.Max( 900, (int)(owedReload * 60f) + 180 ) && hero.Remaining < capacity; ++reloaded )
						{
							hero.Simulate( new Deadlock.DeadlockHero.HeroInput { Reload = true }, 1f / 60 );
							if ( started < 0 && hero.ReloadTime > 0f ) started = reloaded;
						}
						// The key waits on the shot's own action cooldown before a reload starts, so the reload's own
						// length runs from the frame it began, not from the press.
						var span = started < 0 ? 0 : reloaded - started;
						Expect( "reload", hero.Remaining == capacity, $"the clip stands at {hero.Remaining} of {capacity} after {reloaded / 60f:0.00}s of a held key" );
						Expect( "reload time", primary.ReloadDuration <= 0f || (hero.Remaining == capacity && started < 0) ||
								MathF.Abs( span / 60f - owedReload ) <= .6f,
							$"took {span / 60f:0.00}s where the weapon's reload owes {owedReload:0.00}s ({primary.Key}{(shells ? $", {shortfall} shells at {primary.ReloadDuration:0.00}s" : "")})" );
					}
					mark?.GameObject.DestroyImmediate();
					Tick( 1 );
				}

				// The melee: a light swing lands m_mapStartingStats' ELightMeleeDamage on a body in reach.
				if ( Spent( heroWatch ) )
				{
					var stand = Stand( pad + forward * 100f );
					Tick( 2 );
					Settle();
					// The swing traces from the eye along the look, and the eye stands CameraHeight above the pad while a
					// body's middle sits well below it: aim at the middle rather than at a pitch picked by hand.
					var chest = stand.WorldPosition + Vector3.Up * 70f;
					hero.EyeAngles = Rotation.LookAt( chest - (hero.WorldPosition + Vector3.Up * hero.CameraHeight) ).Angles();
					var before = stand.Health;
					var stance = hero.MoveState.ToString();
					hero.Simulate( new Deadlock.DeadlockHero.HeroInput { MeleePressed = true, MeleeHeld = true }, 1f / 60 );
					hero.Simulate( new Deadlock.DeadlockHero.HeroInput { MeleeHeld = false }, 1f / 60 );
					var dealt = before - stand.Health;
					var owed = data.LightMeleeDamage;
					Expect( "melee", owed > 0f && MathF.Abs( dealt - owed ) <= .01f,
						$"struck {dealt:0.##} where the hero's light melee is {owed:0.##} (stance {stance} at the press, reach {data.MeleeReach:0.#}, stand {hero.WorldPosition.Distance( stand.WorldPosition ):0} away)" );
					stand.GameObject.DestroyImmediate();
					Tick( 1 );
				}

				// An ally of the hero's own side stands in for the slots that mend or shield one.
				Deadlock.DeadlockHero mate = null;
				GameObject mateGo = null;
				if ( Spent( heroWatch ) )
				{
					mateGo = new GameObject( false, "Ally" ) { WorldPosition = pad + forward * 90f };
					mate = mateGo.Components.Create<Deadlock.DeadlockHero>();
					mate.StartAtSpawnPoint = false;
					mate.Hero = name;
					mate.SpawnTeam = 2;
					mateGo.Enabled = true;
					Tick( 3 );
					if ( mate.Data is null ) { mate = null; mateGo.Destroy(); mateGo = null; }
				}

				// The four slots, each against the effect its own data names.
				for ( var slot = 0; slot < 4 && Spent( heroWatch ); ++slot )
				{
					var signature = data.Signatures[slot];
					var label = signature is null ? $"slot {slot + 1}" : $"slot {slot + 1} {signature.Key}";
					if ( signature is null )
					{
						Expect( label, false, "the hero binds no ability to this slot" );
						continue;
					}
					if ( signature.IsPassive )
					{
						// A passive has no key: it is held as a passive instance rather than a cast, so the
						// check is that a passive class stands behind it and that no cast class does.
						var held = !Deadlock.DeadlockAbilities.Implements( signature );
						Expect( label, held, "the passive slot has no passive class behind it" );
						continue;
					}
					if ( !Deadlock.DeadlockAbilities.Implements( signature ) )
					{
						Expect( label, false, $"no cast class for {signature.Kind}" );
						continue;
					}

					var mark = Dummy( pad + forward * 180f );
					Tick( 2 );
					Settle();
					Ready( slot );
					// A mend needs somewhere to land: the hero and its ally stand at a share of their health, so
					// a slot whose data pays a heal shows it instead of clamping at full.
					((Component.IDamageable)hero).OnDamage( new DamageInfo { Damage = hero.MaxHealth * .35f } );
					if ( mate is { IsValid: true } ) ((Component.IDamageable)mate).OnDamage( new DamageInfo { Damage = mate.MaxHealth * .35f } );
					// What the hero mends on its own over a second: a mend a cast paid is what it added over that rate,
					// which keeps the bar filling as the hero stands there from reading as an ability.
					var idleHealth = hero.Health;
					var idleMateHealth = mate is { IsValid: true } ? mate.Health : 0f;
					Tick( 60 );
					var regen = hero.Health - idleHealth;
					var mateRegen = mate is { IsValid: true } ? mate.Health - idleMateHealth : 0f;
					var before = new
					{
						Damage = mark.DamageTaken,
						Health = hero.Health,
						MateHealth = mate is { IsValid: true } ? mate.Health : 0f,
						At = hero.WorldPosition,
						Bodies = Bodies().Select( b => b.Go ).ToArray(),
						Marks = Marks( mark.GameObject ),
						SelfMarks = Marks( go ),
						MateMarks = mate is { IsValid: true } ? Marks( mateGo ) : Array.Empty<string>(),
						Weapon = hero.SwappedWeapon,
						Buffs = Buffers(),
					};
					hero.EyeAngles = new Angles( -10f, 0f, 0f );
					var timer = Timers()[slot];
					var charges = Charges()[slot];
					hero.Simulate( new Deadlock.DeadlockHero.HeroInput { Signature = slot + 1 }, 1f / 60 );
					// A slot paid from the hero's resource pool is refused while the bar is empty, which no player's
					// is; fill it once and press again rather than call an unpayable cast a dead key.
					if ( Refusal() == "resource" && resourceValue is not null && hero.ResourceMax > 0f )
					{
						resourceValue.SetValue( hero, hero.ResourceMax );
						hero.Simulate( new Deadlock.DeadlockHero.HeroInput { Signature = slot + 1 }, 1f / 60 );
					}
					// The hero's own word is what says the key took. A pool-paid slot moves the bar rather than a
					// timer and an ability whose data names no cooldown spends nothing, so no one counter answers it.
					var accepted = Refusal().Length == 0;
					// Scene ticks rather than the hero's own update, so a cast that stands a body up (a turret, a
					// grave, a helper) runs that body's own update in the window it is being judged in. The window is
					// sampled as it runs and every figure keeps its best reading: the largest damage the mark took, the
					// furthest the hero went, every modifier that ever rode a body, every body that ever stood.
					var onMark = new List<string>( before.Marks );
					var onSelf = new List<string>( before.SelfMarks );
					var onMate = new List<string>( before.MateMarks );
					var stood = new List<(GameObject Go, float MaxHealth, float Lifetime)>();
					var damage = 0f;
					var peakAt = 0f;
					var moved = 0f;
					var healed = 0f;
					var mended = 0f;
					var swapped = false;
					var buffed = false;
					for ( var f = 1; f <= SlotWindowFrames; ++f )
					{
						Tick( 1 );
						// A window this long can outlast the hero: a body on the ground casts nothing and takes
						// nothing, so it is stood back up rather than read as a cast that paid nothing.
						Revive();
						var taken = mark.DamageTaken - before.Damage;
						if ( taken > damage ) { damage = taken; peakAt = f / 60f; }
						var away = hero.WorldPosition.Distance( before.At );
						if ( away > moved ) moved = away;
						var mend = hero.Health - before.Health;
						if ( mend > healed ) healed = mend;
						var allyMend = mate is { IsValid: true } ? mate.Health - before.MateHealth : 0f;
						if ( allyMend > mended ) mended = allyMend;
						if ( !swapped && hero.SwappedWeapon is { Length: > 0 } && hero.SwappedWeapon != before.Weapon ) swapped = true;
						if ( !buffed && Buffers() != before.Buffs ) buffed = true;
						if ( f % 5 != 0 ) continue;
						foreach ( var markName in Marks( mark.GameObject ) ) if ( !onMark.Contains( markName ) ) onMark.Add( markName );
						foreach ( var selfName in Marks( go ) ) if ( !onSelf.Contains( selfName ) ) onSelf.Add( selfName );
						if ( mate is { IsValid: true } )
							foreach ( var mateName in Marks( mateGo ) ) if ( !onMate.Contains( mateName ) ) onMate.Add( mateName );
						foreach ( var body in Bodies() )
							if ( !before.Bodies.Contains( body.Go ) && !stood.Any( s => s.Go == body.Go ) )
								stood.Add( (body.Go, body.MaxHealth, body.Lifetime) );
					}
					// Regen fills the bar only until the bar is full, so the share it can have paid is bounded by the
					// room the hero stood with. A cast's own mend is what the window gained over that.
					healed -= MathF.Min( MathF.Max( 0f, regen ) * (SlotWindowFrames / 60f), MathF.Max( 0f, hero.MaxHealth - before.Health ) );
					mended -= MathF.Min( MathF.Max( 0f, mateRegen ) * (SlotWindowFrames / 60f),
						mate is { IsValid: true } ? MathF.Max( 0f, mate.MaxHealth - before.MateHealth ) : 0f );
					if ( healed < 0f ) healed = 0f;
					if ( mended < 0f ) mended = 0f;
					var fresh = stood.ToArray();
					var dealt = MathF.Max( Prop( signature, "Damage" ), signature.Damage );
					var dps = Prop( signature, "DPS" ) + Prop( signature, "DamagePerSecond" );
					// The numbers a summon is judged by come from whichever keys the slot's own data names: a
					// turret's health and life, a gravestone's stone and its shamblers' health and life.
					var healths = new[] { Prop( signature, "TurretBaseHealth" ), Prop( signature, "GravestoneHealth" ), Prop( signature, "SummonHealth" ) }
						.Where( h => h > 0f ).ToArray();
					var lives = new[] { Prop( signature, "TurretLifetime" ), Prop( signature, "SummonLifetime" ) }.Where( l => l > 0f ).ToList();
					if ( Prop( signature, "GravestoneHealth" ) > 0f && signature.Duration > 0f ) lives.Add( signature.Duration );
					var summonHealth = healths.Length > 0 ? healths[0] : 0f;
					var statusNamed = Prop( signature, "StunDuration" ) > 0f || Prop( signature, "SlowPercent" ) > 0f ||
						Prop( signature, "SleepDuration" ) > 0f || Prop( signature, "RootDuration" ) > 0f ||
						Prop( signature, "SilenceDuration" ) > 0f || Prop( signature, "DisarmDuration" ) > 0f;
					var healNamed = Prop( signature, "InfestHeal" ) > 0f || Prop( signature, "HealAmount" ) > 0f ||
						Prop( signature, "HealingPerSecond" ) > 0f || Prop( signature, "BonusHeal" ) > 0f;
					var statused = onMark.Any( m => !before.Marks.Contains( m ) ) || onSelf.Any( m => !before.SelfMarks.Contains( m ) ) ||
						(mate is { IsValid: true } && onMate.Any( m => !before.MateMarks.Contains( m ) ));
					var sawHeal = healed > 0f || mended > 0f;
					Expect( label, accepted, $"the hero refused the key with '{Refusal()}' (timer {timer:0.00} -> {Timers()[slot]:0.00}, charges {charges} -> {Charges()[slot]}, pool {hero.ResourceFraction:0.00})" );
					if ( summonHealth > 0f || lives.Count > 0 )
					{
						Expect( label + " summon", fresh.Length > 0,
							$"no body came up where the data names {string.Join( "/", healths.Select( h => $"{h:0.#}" ) )} health over {string.Join( "/", lives.Select( l => $"{l:0.##}s" ) )}" );
						foreach ( var owed in healths )
							Expect( label + " summon health", fresh.Any( b => MathF.Abs( b.MaxHealth - owed ) <= .51f ),
								$"no body stands on the {owed:0.##} health the data names (bodies: {string.Join( ", ", fresh.Select( b => $"{b.Go.Name} {b.MaxHealth:0.##}" ) )})" );
						if ( lives.Count > 0 )
						{
							// A body with its own life stands for one of the lengths the data names; one the
							// ability keeps until its host or its cast lets it go carries no life of its own.
							var strays = fresh.Where( b => b.Lifetime > 0f && !lives.Any( l => MathF.Abs( b.Lifetime - l ) <= 1f ) ).ToArray();
							Expect( label + " summon lifetime", strays.Length == 0,
								$"a body lives {strays.FirstOrDefault().Lifetime:0.##}s where the data names {string.Join( "/", lives.Select( l => $"{l:0.##}s" ) )}" );
							Expect( label + " summon lifetime", fresh.Any( b => lives.Any( l => MathF.Abs( b.Lifetime - l ) <= 1f ) ),
								$"no body carries a life the data names ({string.Join( ", ", fresh.Select( b => $"{b.Go.Name} {b.Lifetime:0.##}" ) )})" );
						}
					}
					// A slot's own Damage is the hit it says it deals. A per-second figure is either damage or
					// a mend the data pays over the cast; either one proves the cast ran the numbers it names.
					if ( dealt > 0f )
						Expect( label + " damage", damage >= dealt * .5f,
							$"dealt {damage:0.##} where the ability's own damage is {dealt:0.##}{(dps > 0f ? $" (plus {dps:0.##} a second)" : "")}{(damage > 0f ? $", largest at {peakAt:0.0}s" : "")}{(hero.KnockedOut ? ", hero down at the close" : "")}" );
					else if ( dps > 0f )
						Expect( label + " damage", damage > 0f || healed >= 8f || mended >= 8f,
							$"dealt {damage:0.##} and healed {healed:0.##} where the data pays {dps:0.##} a second" );
					if ( statusNamed )
						Expect( label + " status", statused,
							$"landed no modifier in {SlotWindowFrames / 60f:0.#}s where the data names one (mark {string.Join( ",", onMark )}; caster {string.Join( ",", onSelf )}; ally {string.Join( ",", onMate )})" );
					if ( healNamed )
						Expect( label + " heal", sawHeal, $"healed {healed:0.##} and mended an ally {mended:0.##} where the ability names a heal" );
					if ( dealt <= 0f && dps <= 0f && summonHealth <= 0f && lives.Count == 0 && !statusNamed && !healNamed )
						Expect( label + " effect", moved > 25f || statused || swapped || buffed || healed >= 8f || mended >= 8f,
							$"left nothing behind in {SlotWindowFrames / 60f:0.#}s: moved {moved:0.#}, no modifier, no buff, no swapped weapon, health {healed:+0.##;-0.##;0}" );
					mark.GameObject.DestroyImmediate();
					Abilities().Clear();
					foreach ( var body in Bodies() ) body.Go.DestroyImmediate();
					Revive();
					Tick( 2 );
				}
				mateGo?.Destroy();

				// A hit takes its health, a knockout starts the respawn clock, and the respawn puts it back.
				if ( Spent( heroWatch ) )
				{
					// Twenty-four seconds of casts behind it, so a hero still on the ground from its own last one is
					// stood up first: the hit and the respawn clock below are what is being measured, not that.
					Revive();
					var health = hero.Health;
					((Component.IDamageable)hero).OnDamage( new DamageInfo { Damage = 10f } );
					Expect( "damage", MathF.Abs( (health - hero.Health) - 10f ) <= .01f, $"a 10 hit took {health - hero.Health:0.##}" );
					var full = hero.MaxHealth;
					((Component.IDamageable)hero).OnDamage( new DamageInfo { Damage = full } );
					var down = hero.KnockedOut;
					var recovery = (float)recoveryField.GetValue( hero );
					Expect( "knockout", down, $"the hero stood on {hero.Health:0.##} health after a {full:0.##} hit" );
					Expect( "respawn clock", MathF.Abs( recovery - 4f ) <= .01f, $"the clock reads {recovery:0.##}s where practice's death delay is 4" );
					var waited = 0;
					for ( ; waited < 600 && hero.KnockedOut; ++waited ) scene.GameTick( 1f / 60 );
					ticks += waited;
					Expect( "respawn", !hero.KnockedOut && MathF.Abs( hero.Health - hero.MaxHealth ) <= .01f && hero.WorldPosition.Distance( pad ) < 6f,
						$"after {waited / 60f:0.00}s the hero stands on {hero.Health:0.##} at {(hero.WorldPosition - pad).Length:0.#} from its spawn" );
					Expect( "respawn timing", MathF.Abs( waited / 60f - 4f ) <= 1f, $"came back after {waited / 60f:0.00}s of a 4s death delay" );
				}

				// The Familiar's own case: its Helping Hands are bodies the game's data gives a job - they fly to
				// a friendly host, ride it, and bite what comes near for the ability's own damage. The host here
				// is an ally hero, the half of the ability a hero carries (BonusMoveSpeed and TechArmorGain); the
				// trooper half (InfestHeal on a host that isn't a hero) needs a trooper body this case has not got.
				if ( Spent( heroWatch ) && name == "hero_familiar" )
				{
					// The aim trace needs a collider to land on: the mount's own hero bodies carry none, so the
					// ally is given the hull a hero's body has in the game.
					var allyGo = new GameObject( false, "Familiar host" ) { WorldPosition = pad + forward * 130f };
					allyGo.Components.Create<BoxCollider>().Scale = new Vector3( 40f, 40f, 140f );
					var hostHero = allyGo.Components.Create<Deadlock.DeadlockHero>();
					hostHero.StartAtSpawnPoint = false;
					hostHero.Hero = name;
					hostHero.SpawnTeam = 2;
					allyGo.Enabled = true;
					Tick( 3 );
					var mark = Dummy( pad + forward * 260f );
					Tick( 2 );
					var helpSlot = Array.FindIndex( data.Signatures.ToArray(), s => s?.Kind == "ability_familiar_helpinghands" );
					if ( helpSlot < 0 || hostHero.Data is null )
						Expect( "familiar helpers", false, helpSlot < 0 ? "the Familiar binds no Helping Hands slot" : "the host never loaded" );
					else
					{
						var signature = data.Signatures[helpSlot];
						var count = Math.Max( 1, (int)MathF.Round( Prop( signature, "HelperCount", 1f ) ) );
						var tickRate = Prop( signature, "TickRate", .2f );
						var bite = Prop( signature, "Damage", 20f );
						var radius = Prop( signature, "AuraRadius", 10f * Deadlock.DeadlockHeroData.UnitsPerMeter );
						var speed = Prop( signature, "BonusMoveSpeed", 3f * Deadlock.DeadlockHeroData.UnitsPerMeter );
						var armor = Prop( signature, "TechArmorGain", 12f );
						var before = Bodies().Select( b => b.Go ).ToArray();
						Ready( helpSlot );
						hero.EyeAngles = new Angles( 0f, 0f, 0f );
						hero.Simulate( new Deadlock.DeadlockHero.HeroInput { Signature = helpSlot + 1 }, 1f / 60 );
						// Past the cast's delay and the flight to the host.
						Tick( 60 );
						var helpers = Bodies().Where( b => !before.Contains( b.Go ) ).ToArray();
						Expect( "familiar helpers", helpers.Length >= count,
							$"{helpers.Length} helper bodies came up where the data sends {count} to the host" );
						var helper = helpers.FirstOrDefault();
						if ( helper.Go is null )
						{
							Expect( "familiar helper buff", false, "no helper body to infest its host" );
							Expect( "familiar helper bite", false, "no helper body to bite with" );
							Expect( "familiar helper follow", false, "no helper body to follow" );
						}
						else
						{
							// The host wears the ally's half of the ability while a helper rides it.
							var buff = Spec( allyGo, signature.Key );
							Expect( "familiar helper buff", buff is not null && MathF.Abs( buff.MoveSpeed - speed ) <= .51f &&
									MathF.Abs( buff.TechResistPercent - armor ) <= .51f,
								$"the host wears {(buff is null ? "no modifier" : $"{buff.MoveSpeed:0.#} speed and {buff.TechResistPercent:0.#} tech resist")} where the data pays {speed:0.#} speed and {armor:0.#} resist (marks: {string.Join( ",", Marks( allyGo ) )})" );
							// The bite: Damage a TickRate against whatever enemy stands in its AuraRadius.
							var biteStart = mark.DamageTaken;
							Tick( 90 );
							var bites = mark.DamageTaken - biteStart;
							Expect( "familiar helper bite", bites > 0f,
								$"it bit for {bites:0.##} in 1.5s where the data says {bite:0.##} every {tickRate:0.##}s within {radius:0} units" );
							// The follow: the helper rides its host, not the caster.
							allyGo.WorldPosition = pad + forward * 500f;
							allyGo.Transform.ClearInterpolation();
							Tick( 120 );
							var gap = helper.Go.WorldPosition.Distance( allyGo.WorldPosition );
							Expect( "familiar helper follow", gap < 200f, $"it stands {gap:0} units from the host it rides" );
						}
					}
					mark.GameObject.DestroyImmediate();
					allyGo.Destroy();
					Tick( 1 );
				}
			}
			catch ( Exception ex )
			{
				heroFailures.Add( $"{name} scene: {ex.GetType().Name}: {ex.Message} from {Origin( ex )}" );
			}
			finally
			{
				failures.AddRange( heroFailures );
				rows.Add( new { hero = name, passed = heroFailures.Count == 0, steps = steps.Count,
					failures = heroFailures, seconds = Math.Round( heroWatch.Elapsed.TotalSeconds, 2 ) } );
			}
		}
	}
	catch ( Exception ex )
	{
		failures.Add( $"batch {batch[0].Name}+: {ex.GetType().Name}: {ex.Message} from {Origin( ex )}" );
	}
	finally { scene.Destroy(); }
}

return new
{
	Ready = true,
	Passed = failures.Count == 0,
	Heroes = roster.Length,
	Ticks = ticks,
	Seconds = Math.Round( clock.Elapsed.TotalSeconds, 1 ),
	Errors = failures,
	Rows = rows,
};
