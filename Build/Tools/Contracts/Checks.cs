using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Sandbox.Build.Contracts;

/// <summary>One broken invariant, named by the guard that owns it.</summary>
internal sealed record Violation( string Check, string Path, int Line, string Message )
{
	public override string ToString() => $"{Check} {Path}:{Line}: {Message}";
}

/// <summary>What each check actually looked at, so a clean run is evidence and not an empty loop.</summary>
internal sealed class Stats
{
	private readonly List<string> _order = [];
	private readonly Dictionary<string, int> _counts = new( StringComparer.Ordinal );

	public void Add( string key, int count = 1 )
	{
		if ( !_counts.ContainsKey( key ) )
			_order.Add( key );

		_counts[key] = _counts.GetValueOrDefault( key ) + count;
	}

	public IEnumerable<string> Lines() => _order.Select( x => $"{x}: {_counts[x]}" );
}

/// <summary>
/// The decidable half of docs/regression-guards.md. Every check here is decided from source text, the installed
/// engine's metadata and its compiler; none of them guesses, and a check that would cry wolf on the current tree is
/// not included.
/// </summary>
internal static class Checks
{
	public const int Count = 7;

	public static IEnumerable<Violation> Run( Tree tree, EngineMetadata engine, Stats stats )
		=> Parking( tree, stats ).Concat( Bodies( tree, stats ) ).Concat( Members( tree, engine, stats ) )
			.Concat( Drops( tree, stats ) ).Concat( Ticks( tree, stats ) ).Concat( Queries( tree, stats ) )
			.Concat( Cases.Run( tree, stats ) );

	// CM-1: something parked must be handed back on the restore path --------------------------------

	private static readonly Regex Assignment = new(
		@"(?<recv>[A-Za-z_][\w.]*)\s*\.\s*(?<prop>Enabled|UseInputControls|EnablePressing|MotionEnabled|EnableSolidCollisions|ColliderFlags)\s*=(?!=)(?<rhs>[^;]*)",
		RegexOptions.Compiled );

	private static readonly Regex Compound = new(
		@"(?<recv>[A-Za-z_][\w.]*)\s*\.\s*(?<prop>Enabled|UseInputControls|EnablePressing|MotionEnabled|EnableSolidCollisions|ColliderFlags)\s*(?:\|=|&=)",
		RegexOptions.Compiled );

	/// <summary>
	/// The methods that hand state back. A type with none of these never tears anything down for the duration of
	/// something else - a map builder disabling a brush keeps it disabled - so it has no restore path to audit.
	/// The undo helpers (<c>Unpark*</c>, <c>Unshield*</c>) are deliberately not entries: they are what the entry
	/// calls, and an undo nothing reaches is the failure being looked for.
	/// </summary>
	private static readonly Regex RestoreName = new(
		@"^(?:Restore|Release|OnDisabled|OnDisable|OnDestroy|OnDestroyed|OnRemoved|Reset)\w*$",
		RegexOptions.Compiled );

	private static IEnumerable<Violation> Parking( Tree tree, Stats stats )
	{
		var excused = new HashSet<string>( StringComparer.Ordinal );

		foreach ( var partials in tree.Types.Values )
		{
			var methods = partials.SelectMany( x => x.Methods ).ToList();
			var restores = methods.Where( x => RestoreName.IsMatch( x.Name ) ).ToList();
			if ( restores.Count == 0 )
				continue;

			stats.Add( "CM-1 types with a restore path" );
			stats.Add( "CM-1 methods", methods.Count );

			var byName = methods.GroupBy( x => x.Name ).ToDictionary( x => x.Key, x => x.ToList() );
			var reachable = Closure( restores, byName );

			// The type is only parking for the duration of something else when its teardown already hands state
			// back. A Release that destroys a bridge, or a Reset that clears a count, parks nothing for later - the
			// invariant is that a teardown which hands back some of what it took hands back all of it.
			if ( !reachable.Any( HandsSomething ) )
				continue;

			stats.Add( "CM-1 types whose teardown hands state back" );

			foreach ( var method in methods )
			{
				foreach ( var park in Parks( method ) )
				{
					stats.Add( "CM-1 parks" );

					// A reconciler that flips this switch back on some receiver is the state machine's own undo;
					// a null here would let a switch parked for a possession leak out of it.
					if ( Flips( method, park.Property )
						|| Reachable( reachable, park )
						|| methods.Any( x => Reconciler.IsMatch( x.Name ) && Hands( x, park ) ) )
						continue;

					var key = OneWayKey( method.File.Path, method.Name, $"{park.Receiver}.{park.Property}" );
					if ( OneWay.Any( x => OneWayKey( x.Path, x.Method, x.Pair ) == key ) )
					{
						excused.Add( key );
						continue;
					}

					yield return new Violation( "CM-1", method.File.Path, method.File.LineOf( park.Offset ),
						$"'{park.Receiver}.{park.Property}' is parked here and nothing hands it back: the type's " +
						"Restore/Release/OnDisabled path and its per-frame reconcile both leave this pair parked" );
				}
			}
		}

		foreach ( var row in OneWay )
		{
			// Only a file this scan read can prove its own exemption stale.
			if ( excused.Contains( OneWayKey( row.Path, row.Method, row.Pair ) )
				|| !tree.Files.Any( x => x.Path == row.Path ) )
				continue;

			yield return new Violation( "CM-1", row.Path, 0,
				$"the one-way exemption for '{row.Pair}' in {row.Method} no longer matches a park; drop the row or " +
				$"re-justify it ({row.Why})" );
		}
	}

	private static bool Reachable( HashSet<MethodModel> reachable, Parked park ) => reachable.Any( x => Hands( x, park ) );

	/// <summary>
	/// The methods a per-frame reconcile runs in. A write to the switch from one of these is an undo path of its
	/// own: the state is recomputed every frame, so a park there cannot outlive the frame that set it.
	/// </summary>
	private static readonly Regex Reconciler = new(
		@"^(?:Tick|Update|LateUpdate|OnUpdate|Refresh|Sync|Reconcile|Apply|PrePhysics|PostPhysics|OnPreRender)\w*$",
		RegexOptions.Compiled );

	private static IEnumerable<Parked> Parks( MethodModel method )
	{
		var source = method.Source;

		foreach ( Match match in Assignment.Matches( source ) )
		{
			if ( match.Groups["rhs"].Value.Trim() != "false" )
				continue;

			yield return AtPark( method, match );
		}

		foreach ( Match match in Compound.Matches( source ) )
			yield return AtPark( method, match );
	}

	private static Parked AtPark( MethodModel method, Match match ) =>
		new( match.Groups["recv"].Value, match.Groups["prop"].Value, method.Start + match.Index );

	/// <summary>Whether this method writes any parked switch back, which is what makes a restore path real.</summary>
	private static bool HandsSomething( MethodModel method )
	{
		foreach ( Match match in Assignment.Matches( method.Source ) )
			if ( match.Groups["rhs"].Value.Trim() != "false" )
				return true;

		return false;
	}

	/// <summary>Whether this method writes the parked pair back to anything but false.</summary>
	private static bool Hands( MethodModel method, Parked park )
	{
		foreach ( Match match in Assignment.Matches( method.Source ) )
		{
			if ( match.Groups["rhs"].Value.Trim() == "false" )
				continue;

			if ( match.Groups["prop"].Value != park.Property || match.Groups["recv"].Value != park.Receiver )
				continue;

			return true;
		}

		return false;
	}

	/// <summary>
	/// Whether this method flips the same switch back on any receiver. A reconciler keeps the object it took in a
	/// field of its own and hands it back through that field (<c>weapon</c> parked, <c>heldWeapon</c> restored), so
	/// the receiver's name is not the same one the park used.
	/// </summary>
	private static bool Flips( MethodModel method, string property )
	{
		foreach ( Match match in Assignment.Matches( method.Source ) )
			if ( match.Groups["prop"].Value == property && match.Groups["rhs"].Value.Trim() != "false" )
				return true;

		return false;
	}

	/// <summary>Every method the restore entries reach, the entries included.</summary>
	private static HashSet<MethodModel> Closure( List<MethodModel> entries, Dictionary<string, List<MethodModel>> byName )
	{
		var reached = new HashSet<MethodModel>();
		var pending = new Queue<MethodModel>( entries );

		while ( pending.Count > 0 )
		{
			var method = pending.Dequeue();
			if ( !reached.Add( method ) )
				continue;

			foreach ( var called in method.Calls )
				if ( byName.TryGetValue( called, out var targets ) )
					foreach ( var target in targets )
						pending.Enqueue( target );
		}

		return reached;
	}

	private sealed record Parked( string Receiver, string Property, int Offset );

	/// <summary>
	/// Parks that were read and found to be one-way by design: the switch is thrown once and the object is never
	/// suspended for later. Each carries its reason, and a row that no longer matches a park is reported, so this
	/// list cannot quietly outlive the code it excuses.
	/// </summary>
	private static readonly (string Path, string Method, string Pair, string Why)[] OneWay =
	[
		("Code/Deadlock/DeadlockLaneRoutes.Deployment.cs", "Advance", "d.HoldAnim.Enabled",
			"the muster's idle animation ends where the cable ride begins, and HoldAnim is set to null on the same line"),
	];

	private static string OneWayKey( string path, string method, string pair ) => $"{path}|{method}|{pair}";

	// CM-2: a physics body is parked, never disabled -------------------------------------------------

	private static readonly Regex BodyEnabled = new(
		@"(?<recv>[A-Za-z_][\w.]*\.)?Body\s*\.\s*Enabled\s*=(?!=)", RegexOptions.Compiled );

	private static IEnumerable<Violation> Bodies( Tree tree, Stats stats )
	{
		foreach ( var partials in tree.Types.Values )
		{
			foreach ( var type in partials )
			{
				foreach ( Match match in BodyEnabled.Matches( type.Source ) )
				{
					stats.Add( "CM-2 Body.Enabled writes" );
					var offset = type.BodyStart + match.Index;
					var receiver = match.Groups["recv"].Value.TrimEnd( '.' );
					var declared = Tree.MemberType( partials, "Body" );
					var possession = type.File.Path.StartsWith( "Code/Deadlock/Possession/", StringComparison.Ordinal );

					// A model renderer called Body is a model, not a physics body - DeadlockPracticeTarget has one -
					// so only an unqualified Body with no such member, a qualified one, or any possession write is
					// the crash this guards.
					if ( !possession && receiver.Length == 0 && declared is not null && declared.Contains( "ModelRenderer" ) )
						continue;

					yield return new Violation( "CM-2", type.File.Path, type.File.LineOf( offset ),
						$"'{match.Value.TrimEnd( '=', ' ' )}' disables a physics body; a disabled body has no PhysicsBody, " +
						"which the walk mode reads every frame. Park it with MotionEnabled instead" );
				}
			}
		}
	}

	// CM-3: no member the installed engine does not expose -------------------------------------------

	private static readonly Regex Alias = new(
		@"^[ \t]*using\s+(?<name>\w+)\s*=\s*(?<target>[\w.]+)\s*;", RegexOptions.Compiled | RegexOptions.Multiline );

	private static readonly Regex Declared = new(
		@"(?<![\w.])(?<type>Vector2|Vector3|BBox|Angles|Rotation)(?<nullable>\??)\s+(?<name>@?[A-Za-z_]\w*)\b(?!\s*[<(])", RegexOptions.Compiled );

	private static readonly Regex Built = new(
		@"\b(?<name>[A-Za-z_]\w*)\s*=\s*new\s+(?<type>Vector2|Vector3|BBox|Angles|Rotation)\s*\(", RegexOptions.Compiled );

	/// <summary>A member read, not a call: an extension method is not a member of the receiver's type.</summary>
	private static readonly Regex Uses = new(
		@"\b(?<name>[A-Za-z_]\w*)\s*\.\s*(?<member>[A-Za-z_]\w*)\b(?!\s*\()", RegexOptions.Compiled );

	private static IEnumerable<Violation> Members( Tree tree, EngineMetadata engine, Stats stats )
	{
		foreach ( var file in tree.Files )
		{
			// A file that aliases the name to System.Numerics is reading that type's members, which is why the
			// same `.X` is right in one file and a compile error in the next.
			var aliased = Alias.Matches( file.Code ).Cast<Match>()
				.Where( x => x.Groups["target"].Value.StartsWith( "System.Numerics.", StringComparison.Ordinal ) )
				.Select( x => x.Groups["name"].Value )
				.ToHashSet( StringComparer.Ordinal );

			var locals = Declared.Matches( file.Code ).Cast<Match>()
				.Concat( Built.Matches( file.Code ).Cast<Match>() )
				.Where( x => !aliased.Contains( x.Groups["type"].Value ) )
				.Select( x => ( Offset: x.Index, Name: x.Groups["name"].Value.TrimStart( '@' ), Type: x.Groups["type"].Value + x.Groups["nullable"].Value ) )
				.ToList();

			// A name is typed where it is declared: a local inside its own method, a member inside its own type.
			// Anything the file does not declare is not resolved - a guess here is a false alarm.
			foreach ( var type in tree.Types.Values.SelectMany( x => x ).Where( x => x.File == file ) )
			{
				var members = type.Members
					.Where( x => !aliased.Contains( x.Value ) )
					.ToDictionary( x => x.Key, x => x.Value, StringComparer.Ordinal );

				foreach ( var use in Uses.Matches( file.Code ).Cast<Match>() )
				{
					if ( use.Index < type.BodyStart || use.Index > type.BodyEnd )
						continue;

					var name = use.Groups["name"].Value;
					var method = type.Methods.FirstOrDefault( x => use.Index >= x.Start && use.Index <= x.End );
					var local = method is null
						? default
						: locals.LastOrDefault( x => x.Name == name && x.Offset > method.Signature && x.Offset < use.Index );

					var resolved = local.Name is not null
						? local.Type
						: members.TryGetValue( name, out var declared ) ? declared : null;

					if ( resolved is null )
						continue;

					stats.Add( "CM-3 resolved member reads" );

					var member = use.Groups["member"].Value;

					// A nullable local reads HasValue and Value, which its own type does not declare.
					var nullable = resolved.EndsWith( '?' );
					if ( nullable && member is "HasValue" or "Value" )
						continue;

					var underlying = nullable ? resolved[..^1] : resolved;

					if ( !engine.Knows( underlying ) || engine.Exposes( underlying, member ) )
						continue;

					yield return new Violation( "CM-3", file.Path, file.LineOf( use.Index ),
						$"'{name}.{member}' is not a member of {underlying}: {engine.Describe( underlying )}" );
				}
			}
		}
	}

	// CM-4: a dropped file is named in a log line ----------------------------------------------------

	private static readonly Regex Catch = new(
		@"\bcatch\b\s*(?:\([^()]*\))?\s*(?:when\s*\([^()]*\))?\s*\{", RegexOptions.Compiled );

	private static IEnumerable<Violation> Drops( Tree tree, Stats stats )
	{
		foreach ( var file in tree.Files )
		{
			if ( !file.Path.StartsWith( "Editor/DeadlockMount/", StringComparison.Ordinal ) )
				continue;

			foreach ( Match match in Catch.Matches( file.Code ) )
			{
				var open = match.Index + match.Length - 1;
				var close = file.MatchBrace( open );
				if ( close < 0 )
					continue;

				stats.Add( "CM-4 catch blocks" );

				// A cancelled load is not a drop: the whole build is stopping and the caller knows why.
				if ( match.Value.Contains( "Cancel", StringComparison.Ordinal ) )
					continue;

				var body = file.Code.Substring( open, close - open );
				var written = file.Raw.Substring( open, close - open );
				// A catch that names the failure - logs it, rethrows it, or carries its message into the string of
				// a report the caller drains - is not a drop. One that does none of those has swallowed whatever
				// file or entity it was reading, which is the defect the mount's own rules call out.
				if ( body.Contains( "Log.", StringComparison.Ordinal )
					|| body.Contains( "throw", StringComparison.Ordinal )
					|| Regex.IsMatch( written, @"\{[^{}]*\.Message\b" )
					|| Regex.IsMatch( body, @"return\s+(?!null\b|default\b|;)" ) )
					continue;

				yield return new Violation( "CM-4", file.Path, file.LineOf( match.Index ),
					"a caught failure is neither logged nor rethrown: a dropped game file has to be named with its reason" );
			}
		}
	}

	// CM-5: a component that overrides a frame hook carries that hook's marker ------------------------

	/// <summary>The hooks the s&box project compiler watches, and the marker it inserts for each.</summary>
	private static readonly (string Hook, string Marker)[] FrameHooks =
	[
		("OnUpdate", "IUpdateSubscriber"),
		("OnFixedUpdate", "IFixedUpdateSubscriber"),
		("OnPreRender", "IPreRenderSubscriber"),
	];

	private static readonly Regex FrameOverride = new(
		@"\boverride\s+(?:async\s+|unsafe\s+)*void\s+(?<hook>OnUpdate|OnFixedUpdate|OnPreRender)\s*\(", RegexOptions.Compiled );

	/// <summary>What one type says about the frame hooks, gathered from every file that declares it.</summary>
	private sealed class Ticker
	{
		public string Name;
		public string Namespace;

		/// <summary>Markers the mount's own declarations name: the compiler inserts nothing for these.</summary>
		public readonly HashSet<string> Declared = new( StringComparer.Ordinal );

		/// <summary>Markers a registration file hands the standalone build.</summary>
		public readonly HashSet<string> Registered = new( StringComparer.Ordinal );

		public readonly List<string> Bases = [];

		/// <summary>Each hook this type overrides, at the first place it overrides it.</summary>
		public readonly Dictionary<string, (SourceText File, int Offset)> Overrides = new( StringComparer.Ordinal );

		public bool Carries( string marker ) => Declared.Contains( marker ) || Registered.Contains( marker );
	}

	/// <summary>
	/// The standalone package runs no project compiler, so nothing inserts the subscriber marker this check looks
	/// for. A component whose override has no marker in a registration file is loaded but never stepped: it ticks
	/// in the editor and in every harness case, and does nothing in the installed mount.
	/// </summary>
	private static IEnumerable<Violation> Ticks( Tree tree, Stats stats )
	{
		var tickers = new Dictionary<string, Ticker>( StringComparer.Ordinal );

		foreach ( var type in tree.Types.Values.SelectMany( x => x ) )
			Read( tickers, type, false );

		foreach ( var type in tree.Registered )
		{
			stats.Add( "CM-5 registration rows" );
			Read( tickers, type, true );
		}

		foreach ( var ticker in tickers.Values )
		{
			if ( ticker.Overrides.Count == 0 )
				continue;

			stats.Add( "CM-5 types that override a frame hook" );

			foreach ( var (hook, (file, offset)) in ticker.Overrides )
			{
				stats.Add( "CM-5 frame hooks overridden" );

				var marker = FrameHooks.First( x => x.Hook == hook ).Marker;

				// The compiler inserts nothing for a type that already names the interface, wherever it names it,
				// and a derived type inherits the marker its base carries.
				if ( ticker.Carries( marker ) )
				{
					stats.Add( ticker.Registered.Contains( marker )
						? "CM-5 markers a registration row carries"
						: "CM-5 markers the type declares itself" );
					continue;
				}

				if ( Covered( tickers, ticker, hook, marker ) )
				{
					stats.Add( "CM-5 hooks covered by a base type" );
					continue;
				}

				var carrier = Carrier( tree, ticker.Namespace );

				yield return new Violation( "CM-5", file.Path, file.LineOf( offset ), carrier is null
					? $"'{ticker.Name}' overrides {hook} and no registration file declares namespace '{ticker.Namespace}': " +
					$"nothing inserts {marker} in the package build, so the component never ticks in the installed mount"
					: $"'{ticker.Name}' overrides {hook} and {carrier} carries no {marker} row for it: nothing inserts " +
					"the marker in the package build, so the component never ticks in the installed mount" );
			}
		}
	}

	private static void Read( Dictionary<string, Ticker> tickers, TypeModel type, bool registered )
	{
		if ( !tickers.TryGetValue( type.Key, out var ticker ) )
			tickers[type.Key] = ticker = new Ticker { Name = type.Name, Namespace = type.Namespace };

		foreach ( var name in type.Bases )
		{
			if ( !FrameHooks.Any( x => x.Marker == name ) )
				ticker.Bases.Add( name );
			else if ( !registered )
				ticker.Declared.Add( name );
			else
				ticker.Registered.Add( name );
		}

		foreach ( Match match in FrameOverride.Matches( type.Source ) )
		{
			var hook = match.Groups["hook"].Value;
			var offset = type.BodyStart + match.Index;

			// A type's own member, not one of a type nested inside it.
			if ( type.File.DepthBefore( offset ) != type.BodyDepth + 1 )
				continue;

			// A partial declared in several files is one type: the row names the first place it overrides the hook.
			if ( ticker.Overrides.TryGetValue( hook, out var known )
				&& ( string.CompareOrdinal( known.File.Path, type.File.Path ) < 0
					|| (known.File.Path == type.File.Path && known.Offset <= offset) ) )
				continue;

			ticker.Overrides[hook] = (type.File, offset);
		}
	}

	/// <summary>
	/// Whether a base type carries the marker. An ancestor that overrides the same hook either carries it or is
	/// reported by its own row, and either way the derived type inherits the interface.
	/// </summary>
	private static bool Covered( Dictionary<string, Ticker> tickers, Ticker ticker, string hook, string marker )
	{
		var seen = new HashSet<string>( StringComparer.Ordinal ) { $"{ticker.Namespace}.{ticker.Name}" };
		var pending = new Queue<(string Namespace, string Name)>();

		foreach ( var name in ticker.Bases )
			pending.Enqueue( (ticker.Namespace, name) );

		while ( pending.Count > 0 )
		{
			var (space, name) = pending.Dequeue();
			var ancestor = Resolve( tickers, space, name );
			if ( ancestor is null || !seen.Add( $"{ancestor.Namespace}.{ancestor.Name}" ) )
				continue;

			if ( ancestor.Carries( marker ) || ancestor.Overrides.ContainsKey( hook ) )
				return true;

			foreach ( var next in ancestor.Bases )
				pending.Enqueue( (ancestor.Namespace, next) );
		}

		return false;
	}

	/// <summary>
	/// The declaration a base name means: its own namespace first, then a unique declaration anywhere. A name two
	/// types share is not resolved - a guess there is how a check reports the wrong type.
	/// </summary>
	private static Ticker Resolve( Dictionary<string, Ticker> tickers, string space, string name )
	{
		if ( tickers.TryGetValue( $"{space}.{name}", out var local ) )
			return local;

		var matches = tickers.Values.Where( x => x.Name == name ).Take( 2 ).ToList();

		return matches.Count == 1 ? matches[0] : null;
	}

	/// <summary>The registration file that declares <paramref name="space"/>, or null when none does.</summary>
	private static string Carrier( Tree tree, string space ) =>
		tree.Registered.Select( x => x.File ).Distinct().FirstOrDefault( x => x.Namespace == space )?.Path;

	// CM-6: a system is queried as a system ----------------------------------------------------------

	/// <summary>
	/// The queries that reach components only. <c>Scene.GetAll&lt;T&gt;</c> spans components and systems; these
	/// answer empty for a system, which reads as "no such object" rather than as the mistake it is.
	/// </summary>
	private static readonly Regex ComponentQuery = new(
		@"\b(?<call>GetAllComponents|GetAllComponentsInChildren|GetComponentsInChildren)\s*<\s*(?<type>[\w.]+)\s*>",
		RegexOptions.Compiled );

	/// <summary>The same query with its type in an argument rather than a type argument.</summary>
	private static readonly Regex ComponentQueryByType = new(
		@"\b(?<call>GetAllComponents|GetAllComponentsInChildren|GetComponentsInChildren)\s*\(\s*typeof\s*\(\s*(?<type>[\w.]+)\s*\)",
		RegexOptions.Compiled );

	private static IEnumerable<Violation> Queries( Tree tree, Stats stats )
	{
		var systems = Systems( tree );

		foreach ( var unused in systems )
			stats.Add( "CM-6 GameObjectSystem types" );

		foreach ( var file in tree.Files )
		{
			var sites = ComponentQuery.Matches( file.Code ).Cast<Match>()
				.Concat( ComponentQueryByType.Matches( file.Code ).Cast<Match>() )
				.OrderBy( x => x.Index );

			foreach ( var site in sites )
			{
				stats.Add( "CM-6 component queries examined" );

				var name = site.Groups["type"].Value;
				var bare = name[(name.LastIndexOf( '.' ) + 1)..];

				if ( !systems.Contains( bare ) )
					continue;

				yield return new Violation( "CM-6", file.Path, file.LineOf( site.Index ),
					$"'{site.Groups["call"].Value}({name})' is a component query and '{bare}' is a GameObjectSystem: " +
					"the call compiles, throws nothing and answers empty. Query it with GetAll<T>, which spans " +
					"components and systems alike" );
			}
		}
	}

	/// <summary>
	/// The tree's game-object systems by name: every type whose base is <c>GameObjectSystem</c> or
	/// <c>GameObjectSystem&lt;T&gt;</c>, and every type deriving from one of those. Bases carry no namespace and no
	/// type arguments, so a derived system is found by the name its declaration lists.
	/// </summary>
	private static HashSet<string> Systems( Tree tree )
	{
		var declared = tree.Types.Values.SelectMany( x => x ).ToList();
		var systems = declared
			.Where( x => x.Bases.Contains( "GameObjectSystem" ) )
			.Select( x => x.Name )
			.ToHashSet( StringComparer.Ordinal );

		for ( var grew = true; grew; )
		{
			grew = false;

			foreach ( var type in declared )
				if ( !systems.Contains( type.Name ) && type.Bases.Any( systems.Contains ) )
					grew = systems.Add( type.Name );
		}

		return systems;
	}
}
