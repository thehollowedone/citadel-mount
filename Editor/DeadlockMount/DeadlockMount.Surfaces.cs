using System;
using System.IO;

namespace Sandbox.Mounting.Deadlock;

public sealed partial class DeadlockMount
{
	private const string SurfacePropertiesPath = "surfaceproperties/surfaceproperties.vsurf_c";

	/// <summary>
	/// Where the mount serves the s&amp;box surface of a Deadlock surface property: <c>surfaces/&lt;property&gt;</c>.
	/// The engine registers the property natively under this path when it loads the surface, so this is the name a
	/// material's <c>PhysicsSurfaceProperties</c> and a hitbox's surface carry.
	/// </summary>
	internal string SurfacePath( string name ) => $"mount://{Ident}/surfaces/{name}";

	/// <summary>
	/// A Deadlock surface property: its name and the surface it inherits from.
	/// </summary>
	private sealed record SurfaceProperty( string Name, uint BaseHash );

	/// <summary>
	/// s&amp;box has far fewer surfaces than Deadlock, so names without one map by what they contain.
	/// </summary>
	private static readonly (string Keyword, string Surface)[] SurfaceKeywords =
	[
		("flesh", "flesh"), ("player", "flesh"), ("trooper", "flesh"), ("npc", "flesh"),
		("metal", "metal"), ("grate", "metal"), ("chain", "metal"), ("canister", "metal"), ("can", "metal"), ("grenade", "metal"), ("weapon", "metal"),
		("wood", "wood"), ("ladder", "wood"),
		("glass", "glass"), ("window", "glass"),
		("dirt", "dirt"), ("mud", "dirt"), ("sand", "dirt"), ("gravel", "dirt"), ("clay", "dirt"),
		("grass", "grass"), ("foliage", "grass"),
		("water", "water"), ("wet", "water"), ("wade", "water"), ("slime", "water"),
		("cardboard", "cardboard"), ("paper", "cardboard"),
		("plastic", "plastic"), ("rubber", "rubber"), ("tire", "rubber"),
		("carpet", "fabric"), ("tile", "ceramic"), ("porcelain", "ceramic"), ("pottery", "ceramic"), ("marble", "ceramic"),
	];

	private Dictionary<uint, SurfaceProperty> _surfaceProperties;
	private Dictionary<string, SurfaceProperty> _surfacePropertiesByName;

	// The surfaces the mount registers, by property name, and the engine surfaces a property folds to.
	private readonly Dictionary<string, Surface> _surfaces = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<string, Surface> _engineSurfaces = new( StringComparer.OrdinalIgnoreCase );

	private void ClearSurfaces()
	{
		_surfaceProperties = null;
		_surfacePropertiesByName = null;
		lock ( _surfaces ) _surfaces.Clear();
		lock ( _engineSurfaces ) _engineSurfaces.Clear();
	}

	/// <summary>
	/// Whether the game's surface property table describes this name, so the mount has a surface for it.
	/// </summary>
	internal bool HasSurfaceProperty( string name ) =>
		name is { Length: > 0 } && SurfacePropertiesByName.ContainsKey( name );

	/// <summary>
	/// The s&amp;box surface for a surface property hash, as physics shapes store them.
	/// </summary>
	internal Surface GetSurface( uint hash ) =>
		GetSurface( SurfaceProperties.TryGetValue( hash, out var property ) ? property.Name : null );

	/// <summary>
	/// The surface the mount registered for a Deadlock surface property, else the engine surface closest to the name.
	/// Loading a mount surface is what registers its property natively, and the engine allows that on the main thread
	/// only (<c>Directory.LoadResource</c>).
	/// </summary>
	internal Surface GetSurface( string name )
	{
		name ??= "";

		if ( !SurfacePropertiesByName.TryGetValue( name, out var property ) )
			return EngineSurface( name );

		lock ( _surfaces )
		{
			if ( _surfaces.TryGetValue( property.Name, out var cached ) )
				return cached;
		}

		if ( !ThreadSafe.IsMainThread )
			return EngineSurface( name );

		if ( GameResource.Load<Surface>( SurfacePath( property.Name ) ) is not { } surface )
			return EngineSurface( name );

		lock ( _surfaces )
			_surfaces[property.Name] = surface;

		return surface;
	}

	/// <summary>
	/// The name a material's <c>PhysicsSurfaceProperties</c> or a hitbox's surface carries: the path of the surface
	/// the mount registers for the property, or the engine surface a name the game doesn't describe folds to.
	/// </summary>
	internal string SurfaceName( uint hash ) =>
		SurfaceName( SurfaceProperties.TryGetValue( hash, out var property ) ? property.Name : null );

	internal string SurfaceName( string name )
	{
		if ( name is { Length: > 0 } && SurfacePropertiesByName.TryGetValue( name, out var property ) )
			return SurfacePath( property.Name );

		return ResolveSurfaceClass( name );
	}

	/// <summary>
	/// The surface class a physics shape's surface property maps to — "wood", "metal", "flesh" — the same
	/// resolution <see cref="GetSurface"/> falls back to, for code that reasons about the material rather than the
	/// surface.
	/// </summary>
	internal string SurfaceClassName( uint hash ) =>
		ResolveSurfaceClass( SurfaceProperties.TryGetValue( hash, out var property ) ? property.Name : null );

	/// <summary>
	/// Registers every surface property the game describes, so the properties exist natively before a material or a
	/// collision shape names one. Main thread only, for the reason <see cref="GetSurface(string)"/> gives.
	/// </summary>
	internal void EnsureSurfaces()
	{
		if ( !ThreadSafe.IsMainThread )
			return;

		foreach ( var name in SurfacePropertiesByName.Keys )
			GetSurface( name );
	}

	/// <summary>
	/// The surface the mount serves for one Deadlock surface property: the engine surface the property folds to,
	/// carrying that surface's physics, audio and impact values under the property's own name.
	/// </summary>
	internal Surface MountedSurface( string name )
	{
		var surface = new Surface { Description = $"Deadlock surface property '{name}'" };

		if ( SurfacePropertiesByName.TryGetValue( name, out var property ) && EngineSurface( property.Name ) is { } engine )
		{
			surface.BaseSurface = engine.ResourcePath;
			surface.AudioSurface = engine.AudioSurface;
			surface.Friction = engine.Friction;
			surface.Elasticity = engine.Elasticity;
			surface.Density = engine.Density;
			surface.RollingResistance = engine.RollingResistance;
			surface.BounceThreshold = engine.BounceThreshold;
			surface.FluidLinearDrag = engine.FluidLinearDrag;
			surface.FluidAngularDrag = engine.FluidAngularDrag;
			surface.ScrapeEffects = engine.ScrapeEffects;
			surface.PrefabCollection = engine.PrefabCollection;
			surface.SoundCollection = engine.SoundCollection;
			surface.Splatter = engine.Splatter;
			surface.Tags = engine.Tags;
		}

		return surface;
	}

	/// <summary>
	/// The s&amp;box surface a Deadlock property falls back to: the same name, else its base surface's, else one
	/// matching a keyword in its name, else the default surface.
	/// </summary>
	private Surface EngineSurface( string name )
	{
		name ??= "";

		lock ( _engineSurfaces )
		{
			if ( _engineSurfaces.TryGetValue( name, out var cached ) )
				return cached;
		}

		var surface = Surface.FindByName( ResolveSurfaceClass( name ) );
		lock ( _engineSurfaces )
			_engineSurfaces[name] = surface;

		return surface;
	}

	private string ResolveSurfaceClass( string name )
	{
		var byName = SurfacePropertiesByName;

		// Walk up the inheritance chain; the depth limit guards against loops.
		var current = name ?? "";
		for ( var depth = 0; depth < 8 && !string.IsNullOrEmpty( current ); depth++ )
		{
			if ( Surface.FindByName( current.ToLowerInvariant() ) is not null )
				return current.ToLowerInvariant();

			if ( !byName.TryGetValue( current, out var property ) || !SurfaceProperties.TryGetValue( property.BaseHash, out var parent ) || parent == property )
				break;

			current = parent.Name;
		}

		foreach ( var (keyword, surface) in SurfaceKeywords )
		{
			if ( name?.Contains( keyword, StringComparison.OrdinalIgnoreCase ) == true )
				return surface;
		}

		return "default";
	}

	/// <summary>
	/// Deadlock's surface properties by name hash, read from every search path, earlier ones winning.
	/// </summary>
	private Dictionary<uint, SurfaceProperty> SurfaceProperties
	{
		get
		{
			if ( _surfaceProperties is { } properties )
				return properties;

			properties = [];

			foreach ( var archive in _archives )
			{
				if ( !archive.Contains( SurfacePropertiesPath ) )
					continue;

				try
				{
					var data = new ResourceFile( archive.ReadFile( SurfacePropertiesPath ) ).ReadKeyValues( "DATA" );

					foreach ( var property in data?.GetObjects( "SurfacePropertiesList" ) ?? [] )
					{
						var hash = unchecked((uint)property.GetInt64( "m_nameHash" ));
						var baseHash = unchecked((uint)property.GetInt64( "m_baseNameHash" ));
						properties.TryAdd( hash, new SurfaceProperty( property.GetString( "surfacePropertyName", "" ), baseHash ) );
					}
				}
				catch ( Exception e ) when ( e is InvalidDataException or IOException )
				{
					Log.Warning( $"Couldn't read {Title}'s surface properties: {e.Message}" );
				}
			}

			return _surfaceProperties = properties;
		}
	}

	private Dictionary<string, SurfaceProperty> SurfacePropertiesByName
	{
		get
		{
			if ( _surfacePropertiesByName is { } byName )
				return byName;

			byName = new Dictionary<string, SurfaceProperty>( StringComparer.OrdinalIgnoreCase );
			foreach ( var property in SurfaceProperties.Values )
			{
				if ( property.Name.Length > 0 )
					byName.TryAdd( property.Name, property );
			}

			return _surfacePropertiesByName = byName;
		}
	}
}
