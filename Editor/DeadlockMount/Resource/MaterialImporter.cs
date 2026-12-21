using Deadlock;
using System;
using NVector3 = System.Numerics.Vector3;

namespace Sandbox.Mounting.Deadlock;

/// <summary>
/// Loads a compiled Deadlock material (vmat_c) as an s&amp;box <see cref="Material"/>.
/// </summary>
internal sealed class MaterialLoader( string filePath ) : ResourceLoader<DeadlockMount>
{
	protected override object Load()
	{
		var bytes = Host.ReadFile( filePath );

		// Built by the importer, never by the engine's own create (EngineMaterialServices.FromVmat). That path
		// writes each vmat parameter under its own name, and the pbr halves read a surface the game does not have:
		// of the 84 parameters the props half declares, the game's data names 8 - the texture slots it also calls
		// g_tColor, g_tSelfIllumMask and so on. The rest miss by name (g_vSelfIllumTint1 against g_vSelfIllumTint,
		// the fresnel and jitter sets, the alpha scalars) or do not exist in a vmat at all: the emission's own gate
		// g_flSelfIllum, the tint and colour correction matrices, every mask channel selector and its fallback. A
		// material built that way drew its colour texture and nothing else - no self illumination (the lamp bulbs
		// came out their bare red swatches), no per-instance tint, metalness 0, AO 1.
		// Created materials get a plain name like the Source 1 mount's, not the mount:// path it is served from.
		return new MaterialImporter( Host, new CompiledMaterial( bytes ), $"{Host.Ident}/{RelativePath}" ).Import();
	}
}

/// <summary>
/// Builds an s&amp;box material from a Deadlock material, translating its parameters the way the game's
/// shaders consume them. General surfaces land on the mount's own pbr halves (see <see cref="CustomPbrAvailable"/>),
/// the specialised looks keep their own shaders. Its large textures are <paramref name="textureLevel"/> mips
/// down (see <see cref="DeadlockMount.LoadTexture(string, int)"/>).
/// </summary>
internal sealed class MaterialImporter( DeadlockMount mount, CompiledMaterial source, string name, int textureLevel = 0 )
{
	/// <summary>
	/// Whether the general surfaces use the mount's own pbr shaders. Deadlock's pbr.vfx has one feature matrix that
	/// the offline exporter cannot hold (OutOfMemoryException in PassModules after about an hour, twice, on a machine
	/// with 24 GB free) and s&amp;box refuses to compile a mount shader at runtime ("Precompiled shader ... is
	/// missing"), so it is split into halves, one per way a surface is drawn: two for the props (see
	/// <see cref="PropsHalf"/>) and four for the toon path (see <see cref="HeroHalf"/>). Each half compiles in minutes
	/// and ships as a committed artifact (Build/ShadersCompiled). The toon half on its own was 131 MB over 60 compiled
	/// combinations and the props half 58.9 MB over 96, which GitHub refuses to take as one file; the halves fix the
	/// features that say how a surface is drawn, so each compiles only its own class's combinations.
	/// </summary>
	public const bool CustomPbrAvailable = true;

	public const string StandardShader = "shaders/standard.shader";
	public const string Shader = "shaders/deadlock_pbr.shader";
	public const string TranslucentShader = "shaders/deadlock_pbr_translucent.shader";
	public const string HeroShader = "shaders/deadlock_hero.shader";
	public const string HeroCutoutShader = "shaders/deadlock_hero_cutout.shader";
	public const string HeroTranslucentShader = "shaders/deadlock_hero_translucent.shader";
	public const string HeroTranslucentDepthShader = "shaders/deadlock_hero_translucent_depth.shader";
	public const string EnvironmentShader = "shaders/deadlock_environment.shader";
	public const string ParallaxShader = "shaders/deadlock_parallax_layered.shader";
	public const string OverlayShader = "shaders/deadlock_overlay.shader";
	internal static bool IsRoadPaint( string path ) => path is
		"materials/asphalt/asphalt_road_paint_overlay_01.vmat" or
		"materials/asphalt/asphalt_road_paint_overlay_01b.vmat" or
		"materials/asphalt/asphalt_road_paint_overlay_01c.vmat";
	public const string GlassShader = "shaders/deadlock_glass.shader";
	public const string VeilShader = "shaders/deadlock_cosmic_veil.shader";
	public const string SmokeShader = "shaders/deadlock_smoke.shader";

	/// <summary>
	/// How strongly the luminance preserving tint mode keeps saturation.
	/// </summary>
	internal const float TintStrength = 0.85f;

	private static readonly float[] Red = [1, 0, 0, 0];
	private static readonly float[] Green = [0, 1, 0, 0];
	private static readonly float[] Alpha = [0, 0, 0, 1];

	/// <summary>
	/// Every texture of each shader and what it reads when the material has none: the shader's own default. s&amp;box
	/// only fills those in for compiled materials; a created one reads an unbound texture as the error checkerboard.
	/// </summary>
	private static readonly (string Texture, bool Srgb, Vector4 Value)[] PbrTextures =
	[
		("g_tColor", true, new( 1, 1, 1, 1 )),
		("g_tNormalRoughness", false, new( 0.5f, 0.5f, 1, 1 )),
		("g_tGenericNormal", false, new( 0.5f, 0.5f, 1, 1 )),
		("g_tMetalness", false, new( 0, 0, 0, 0 )),
		("g_tTintMask", false, new( 1, 1, 1, 1 )),
		("g_tSelfIllumMask", false, new( 1, 1, 1, 1 )),
		("g_tAmbientOcclusion", false, new( 1, 1, 1, 1 )),
		("g_tRimLightMask", false, new( 1, 1, 1, 1 )),
		("g_tNprTransmissiveColor", true, new( 0, 0, 0, 1 )),
		("g_tNprOutlineMask", false, new( 1, 0, 0, 0 )),
		("g_tJitterMask", false, new( 1, 0, 0, 0 )),
	];

	private static readonly Dictionary<string, (string Texture, bool Srgb, Vector4 Value)[]> DefaultTextures = new()
	{
		[StandardShader] =
		[
			("Color", true, new( 1, 1, 1, 1 )),
			("Normal", false, new( 0.5f, 0.5f, 1, 1 )),
			("AmbientOcclusion", false, new( 1, 1, 1, 1 )),
			("TintMask", false, new( 1, 1, 1, 1 )),
			("SelfIllumMask", false, new( 1, 1, 1, 1 )),
		],
		[Shader] = PbrTextures,
		[TranslucentShader] = PbrTextures,
		[HeroShader] = PbrTextures,
		[HeroCutoutShader] = PbrTextures,
		[HeroTranslucentShader] = PbrTextures,
		[HeroTranslucentDepthShader] = PbrTextures,
		[SmokeShader] =
		[
			("g_tColor", true, new( 1, 1, 1, 0 )),
			("g_tAltTranslucency", false, new( 1, 0, 0, 0 )),
			("g_tJitterMask", false, new( 1, 0, 0, 0 )),
		],
		[EnvironmentShader] =
		[
			("g_tColor1", true, new( 1, 1, 1, 1 )),
			("g_tNormalRoughness1", false, new( 0.5f, 0.5f, 1, 1 )),
			("g_tPacked1", false, new( 0, 0, 0, 0 )),
			("g_tColor2", true, new( 1, 1, 1, 1 )),
			("g_tNormalRoughness2", false, new( 0.5f, 0.5f, 1, 1 )),
			("g_tPacked2", false, new( 0, 0, 0, 0 )),
			("g_tRevealMask2", false, new( 0.5f, 0.5f, 0.5f, 0.5f )),
			("g_tColor3", true, new( 1, 1, 1, 1 )),
			("g_tNormalRoughness3", false, new( 0.5f, 0.5f, 1, 1 )),
			("g_tPacked3", false, new( 0, 0, 0, 0 )),
			("g_tRevealMask3", false, new( 0.5f, 0.5f, 0.5f, 0.5f )),
			("g_tColorOverlay", true, new( 0.5f, 0.5f, 0.5f, 1 )),
			("g_tNormalRoughnessOverlay", false, new( 0.5f, 0.5f, 0.5f, 1 )),
			("g_tRevealOverlay", false, new( 0, 0, 0, 0 )),
			("g_tColorWorldOverlay", true, new( 0.5f, 0.5f, 0.5f, 1 )),
			("g_tColorWorldOverlay2", true, new( 0.5f, 0.5f, 0.5f, 1 )),
		],
		[ParallaxShader] =
		[
			("g_tColor", true, new( 1, 1, 1, 1 )),
			("g_tMask", false, new( 1, 1, 1, 1 )),
			("g_tNormalRoughness", false, new( 0.5f, 0.5f, 1, 1 )),
			("g_tColor2", true, new( 0, 0, 0, 0 )),
			("g_tMask2", false, new( 0, 0, 0, 0 )),
			("g_tNormalRoughness2", false, new( 0.5f, 0.5f, 1, 1 )),
			("g_tColor3", true, new( 0, 0, 0, 0 )),
			("g_tReflectionOcclusionMask", false, new( 0, 0, 0, 0 )),
		],
		[OverlayShader] =
		[
			("g_tColor", true, new( 1, 1, 1, 0 )),
			("g_tNormalRoughness", false, new( 0.5f, 0.5f, 1, 1 )),
			("g_tSelfIllumTintMask", false, new( 0, 1, 0, 0 )),
		],
		[GlassShader] =
		[
			("g_tColor", true, new( 1, 1, 1, 0 )),
			("g_tNormalRoughness", false, new( 0.5f, 0.5f, 1, 0 )),
			("g_tTintMask", false, new( 1, 1, 1, 1 )),
			("g_tGlass", false, new( 1, 1, 1, 1 )),
			("g_tSelfIllumMask", false, new( 1, 1, 1, 1 )),
		],
		[VeilShader] =
		[
			("g_tMasks", false, new( 0.5f, 0.5f, 0.5f, 0 )),
			("g_tWarpMask", false, new( 0.5f, 0.5f, 0.5f, 0 )),
		],
	};

	private readonly Dictionary<uint, Texture> _solidTextures = mount.SolidTextures;

	private Material _material;
	private readonly HashSet<string> _boundTextures = [];
	private float[][] _tintRows;

	public Material Import()
	{
		if ( source.ShaderName == "sky.vfx" )
			return ImportSky();

		var environment = source.ShaderName is "environment_blend.vfx" or "environment_layer.vfx" or "environment_simple.vfx"
			&& !Combo( "F_TRANSLUCENT" ) && !Combo( "F_ALPHA_TEST" );
		var frost = source.Name == "models/hideout/materials/hideout_winter_frosted_pane01.vmat";
		// Lamp envelopes need a depth-writing surface even where the filament mask is black.
		bool bulb = source.Name is "models/props_gameplay/sinners_sacrifice_vault/materials/sinners_sacrifice_bulbs.vmat"
			or "models/props_gameplay/sinners_sacrifice_vault/materials/sinners_sacrifice_bulbs_fast.vmat";
		var glass = frost || (!bulb && source.ShaderName == "pbr.vfx" && Combo( "F_GLASS" ));
		// Only the two known smoke cards share this additive mask and jitter layout.
		var smoke = source.ShaderName == "pbr.vfx" && Combo( "F_ADVANCED_TRANSLUCENCY" ) &&
			source.Name is "models/effects/materials/chimney_smoke_card.vmat" or "models/effects/materials/coffee_smoke_card.vmat";
		var shader = source.ShaderName switch
		{
			_ when environment => EnvironmentShader,
			_ when glass => GlassShader,
			_ when smoke => SmokeShader,
			"environment_parallax_layered.vfx" => ParallaxShader,
			"citadel_overlay.vfx" when IsRoadPaint( source.Name ) => TargetPbr,
			"citadel_overlay.vfx" => OverlayShader,
			"cosmic_veil.vfx" => VeilShader,
			_ => TargetPbr,
		};
		var stock = shader == StandardShader;

		_material = Material.Create( name, shader, false )
			?? throw new InvalidOperationException( $"Couldn't create a material with {shader}." );

		switch ( source.ShaderName )
		{
			case var _ when environment:
				SetupEnvironment();
				break;

			case var _ when glass:
				SetupGlass( frost );
				break;

			case var _ when smoke:
				SetupSmoke();
				break;

			case "environment_parallax_layered.vfx":
				SetupParallax();
				break;

			case "citadel_overlay.vfx":
				// The dedicated overlay pass intermittently drops the entire crossing on Vulkan.
				if ( IsRoadPaint( source.Name ) )
				{
					SetFeature( "F_TRANSLUCENT", true );
					SetFeature( "F_RENDER_BACKFACES", true );
				}
				SetupOverlay();
				break;

			case "cosmic_veil.vfx":
				SetupVeil();
				break;

			case "pbr.vfx":
				SetupPbr();
				if ( bulb )
				{
					// The mask is the sequencer, and the vault steps its offset per frame from
					// m_flVaultSuccessLightsScroll (DeadlockSacrifice), so the material leaves the transform alone.
					_material.Set( "g_flSelfIllumAlbedoFactor", 0f );
					_material.Set( "g_vMetalnessChannel", Vector4.Zero );
					_material.Set( "g_flMetalnessFallback", 0f );
					SetRows( "g_vColorTint", ColorMatrices.Rows( ColorMatrices.Tint( new NVector3( .34f, .22f, .12f ), 1f, 0 ) ) );
					_material.Set( "g_flMaskColorTint", 0f );
				}
				break;

			case "generic.vfx":
				SetupGeneric();
				break;

			case "black.vfx" or "black_unlit.vfx":
				SetupBlack();
				break;

			default:
				SetupLayer();
				break;
		}

		// The property's own surface, so a trace reports the surface property the material was authored with
		// rather than the s&box surface closest to its name.
		if ( source.StringAttributes.TryGetValue( "PhysicsSurfaceProperties", out var surface ) && mount.SurfaceName( surface ) is { } mapped )
			_material.Attributes.Set( "PhysicsSurfaceProperties", mapped );

		if ( stock )
			ApplyStockRemap();

		BindDefaultTextures( shader );
		ApplyDynamicParams();

		return _material;
	}

	/// <summary>
	/// Where a pbr-class material lands: the half of pbr.vfx its features belong to when allowed, stock standard
	/// otherwise.
	/// </summary>
	private string TargetPbr => CustomPbrAvailable ? (Combo( "F_USE_NPR_LIGHTING" ) ? HeroHalf : PropsHalf) : StandardShader;

	/// <summary>
	/// Which props half a surface belongs to: opaque (solid or cut out) or see-through. Merged, the two classes are 96
	/// compiled combinations in one 58,942,341-byte artifact, over the 50 MB a repository file should stay under;
	/// fixing translucency per half leaves 48 each, about 29.5 MB at the measured 0.61 MB a combination.
	///
	/// The bloom layer is what the split gives up, and it is unreachable rather than lost. A material's bloom layer
	/// copy keeps its shader (<c>DeadlockBloomLayer</c>), so the opaque half must keep F_BLOOM_LAYER free for the
	/// copies, and the see-through half fixes it off: a see-through material's g_flBloomAmount is 0
	/// (<see cref="SetupPbr"/>) and <c>DeadlockBloomLayer</c> only copies a material whose amount is above 0. No props
	/// material has an outline copy either, so both halves fix the outline features off: <c>DeadlockNprOutline</c>
	/// asks for F_USE_NPR_LIGHTING, which is fixed off here.
	/// </summary>
	private string PropsHalf => SeeThrough ? TranslucentShader : Shader;

	/// <summary>
	/// Whether the material blends, which is the half. Mirrors what the setups set: the material's own flag, the steam
	/// card imported as a density shell and the road paint and projected decals made see-through regardless
	/// (<see cref="SetupPbr"/>, <see cref="SetupLayer"/>), and never on black.vfx, whose setup leaves the flag alone.
	/// </summary>
	private bool SeeThrough => source.ShaderName is not ("black.vfx" or "black_unlit.vfx")
		&& (Combo( "F_TRANSLUCENT" )
			|| source.Name == "materials/effects/vent_steam_01.vmat"
			|| source.ShaderName is "citadel_overlay.vfx" or "projected_decals.vfx");

	/// <summary>
	/// Which toon half a material belongs to: how its surface is drawn, the dimension the halves fix. Cut out and
	/// see-through are exclusive (a see-through material takes its opacity from its own alpha), and the depth write
	/// only exists on see-through materials, so the four classes cover every feature set the game's materials use.
	///
	/// The outline pass is what the split gives up, and it is unreachable rather than lost. A material's outline and
	/// bloom copies keep its shader, so a half that carries opaque materials must keep F_NPR_OUTLINE,
	/// F_NPR_SOLID_OUTLINE and F_BLOOM_LAYER free; the see-through halves fix the outline features off. A see-through
	/// material's outline is turned off right here (<see cref="SetupNprOutline"/>) and DeadlockNprOutline only copies a
	/// material whose g_flNprOutlineEnabled is on, so no see-through material has an outline copy: the two
	/// combinations that pair F_NPR_OUTLINE with F_TRANSLUCENT, and the solid one, never existed. The bloom layer is
	/// the same case — a see-through material's g_flBloomAmount is 0 (<see cref="SetupPbr"/>) and DeadlockBloomLayer
	/// only copies a material that blooms.
	/// </summary>
	private string HeroHalf
	{
		get
		{
			var translucent = Combo( "F_TRANSLUCENT" ) || source.Name is "materials/effects/vent_steam_01.vmat";
			if ( !translucent )
				return Combo( "F_ALPHA_TEST" ) ? HeroCutoutShader : HeroShader;

			return Combo( "F_WRITE_DEPTH_BEFORE_ALPHA_BLENDING" ) ? HeroTranslucentDepthShader : HeroTranslucentShader;
		}
	}

	/// <summary>
	/// Re-states what a stock standard shader can carry, in its own parameter names, for the materials whose
	/// Setup wrote them in the game shader's names. The custom shaders' feature spellings already match stock
	/// where they overlap, so only the textures, the tint and the two cutout scalars need restating. What stock
	/// has no place for - the NPR toon shading, vertex jitter, bloom layers, the game's baked lightmap mood -
	/// stays at the stock defaults.
	/// </summary>
	private void ApplyStockRemap()
	{
		var steam = source.Name == "materials/effects/vent_steam_01.vmat";
		var translucent = steam || Combo( "F_TRANSLUCENT" );
		var alphaTest = Combo( "F_ALPHA_TEST" ) && !translucent;
		var npr = source.ShaderName == "pbr.vfx" && Combo( "F_USE_NPR_LIGHTING" );

		if ( steam )
		{
			// Opaque albedo alpha encodes metalness and cannot supply coverage; the steam card shows a solid.
			_material.Set( "Color", SolidTexture( new Vector4( .74f, .89f, .84f, 1f ), true ) );
			_boundTextures.Add( "Color" );
		}
		else if ( FirstTexture( "g_tColor", "g_tColor1" ) is { } colorParameter )
			BindTexture( "Color", colorParameter );

		if ( FirstTexture( "g_tNormalRoughness", "g_tNormalRoughness1" ) is { } normalParameter )
			BindTexture( "Normal", normalParameter );

		if ( FirstTexture( "g_tAmbientOcclusion" ) is { } occlusionParameter )
			BindTexture( "AmbientOcclusion", occlusionParameter );

		// Opaque metalness rides the colour alpha, which stock reads itself; the game keeps it in a red-channel
		// texture where stock would misread the green one, so cutouts and translucents take flat instead.
		if ( alphaTest || translucent )
			_material.Set( "Metalness", 0f );

		// The tint mask keeps the tint off the parts the game kept un-tinted; the NPR packed mask carries it
		// in its red channel the same way.
		var tintMaskParameter = npr ? FirstTexture( "g_tTintMaskRimLightMask" ) : FirstTexture( "g_tTintMask" );
		SetFeature( "F_TINT_MASK", tintMaskParameter is not null );
		if ( tintMaskParameter is not null )
			BindTexture( "TintMask", tintMaskParameter );

		SetFeature( "F_SELF_ILLUM", Combo( "F_SELF_ILLUM" ) );
		if ( Combo( "F_SELF_ILLUM" ) )
		{
			if ( FirstTexture( "g_tSelfIllumMask" ) is { } maskParameter )
				BindTexture( "SelfIllumMask", maskParameter );
			_material.Set( "SelfIllumTint", GetVector3( "g_vSelfIllumTint1", 1 ) );
			_material.Set( "SelfIllumScale", Float( "g_flSelfIllumScale1", 0f ) );
		}

		if ( _tintRows is { } rows )
		{
			// Stock tints by a colour, the game by a matrix: white through the matrix is the row sum.
			_material.Set( "ColorTint", new Color( rows[0][0] + rows[0][1] + rows[0][2] + rows[0][3],
				rows[1][0] + rows[1][1] + rows[1][2] + rows[1][3],
				rows[2][0] + rows[2][1] + rows[2][2] + rows[2][3] ) );
		}

		_material.Set( "OpacityScale", steam ? .24f : FloatLayer( "g_flOpacityScale", 1f ) );
		_material.Set( "AlphaTestReference", FloatLayer( "g_flAlphaTestReference", 0.5f ) );
	}

	/// <summary>
	/// The material's dynamic expressions, for the parameters the shaders have a place for: a constant one replaces
	/// its parameter, one reading the clock runs every frame (scrolling water, the vault's flicker), and an
	/// $ent_random one waits for each object that uses the material (see MapLoader). Ones reading other attributes
	/// keep the material's own value.
	/// </summary>
	private void ApplyDynamicParams()
	{
		foreach ( var (parameter, code) in source.DynamicParams )
		{
			if ( DeadlockMaterialExpressions.UsesAttribute( code, DeadlockMaterialExpressions.EntRandom ) )
			{
				DeadlockMaterialExpressions.PerEntity( _material, parameter, code );
				continue;
			}

			if ( DeadlockMaterialExpressions.Evaluate( code, 0 ) is not { } value || !DeadlockMaterialExpressions.Apply( _material, parameter, value ) )
				continue;

			if ( DeadlockMaterialExpressions.UsesClock( code ) )
				DeadlockMaterialExpressions.Animate( _material, parameter, code );
		}
	}

	/// <summary>
	/// Binds the shader's default to each of its textures the material left unbound.
	/// </summary>
	private void BindDefaultTextures( string shader )
	{
		if ( !DefaultTextures.TryGetValue( shader, out var textures ) )
			return;

		foreach ( var (texture, srgb, value) in textures )
		{
			if ( !_boundTextures.Contains( texture ) )
				_material.Set( texture, SolidTexture( value, srgb ) );
		}
	}

	/// <summary>
	/// A 1x1 texture that reads as <paramref name="value"/>, sRGB encoded for a texture read as sRGB.
	/// </summary>
	private Texture SolidTexture( Vector4 value, bool srgb )
	{
		byte Channel( float x, bool encode ) => (byte)MathF.Round( Math.Clamp( encode ? ColorMatrices.LinearToSrgb( x ) : x, 0f, 1f ) * 255f );

		var pixel = new[] { Channel( value.x, srgb ), Channel( value.y, srgb ), Channel( value.z, srgb ), Channel( value.w, false ) };
		var key = BitConverter.ToUInt32( pixel );

		lock ( _solidTextures )
		{
			if ( !_solidTextures.TryGetValue( key, out var texture ) || !texture.IsValid() )
				_solidTextures[key] = texture = Texture.Create( 1, 1 ).WithName( $"deadlock_solid_{key:x8}" ).WithData( pixel ).Finish();

			return texture;
		}
	}

	/// <summary>
	/// sky.vfx, skybox materials: an HDR cubemap shown at an exposure bias. s&amp;box's own sky shader draws
	/// the same thing, taking the bias as a tint.
	/// </summary>
	private Material ImportSky()
	{
		const string SkyShader = "shaders/sky.shader";

		var material = Material.Create( name, SkyShader, false )
			?? throw new InvalidOperationException( $"Couldn't create a material with {SkyShader}." );

		if ( mount.LoadTexture( source.GetTexture( "g_tSkyTexture" ), textureLevel ) is { } texture )
			material.Set( "SkyTexture", texture );

		// The render only bias brightens the sky as seen, not the light it gives; s&box's sky has one brightness.
		var exposure = MathF.Pow( 2, source.GetFloat( "g_flBrightnessExposureBias" ) + source.GetFloat( "g_flRenderOnlyExposureBias" ) );
		material.Set( "SkyTint", new Color( exposure, exposure, exposure ) );

		return material;
	}

	/// <summary>
	/// pbr.vfx, used by heroes (with NPR lighting) and props.
	/// </summary>
	private void SetupPbr()
	{
		var npr = Combo( "F_USE_NPR_LIGHTING" );
		var unlit = Combo( "F_UNLIT" );
		// Street steam emits overlapping solid meshes. In the regular s&box view
		// treat them as density shells with a soft edge, preserving vertex jitter.
		bool steam = source.Name == "materials/effects/vent_steam_01.vmat";
		var translucent = steam || Combo( "F_TRANSLUCENT" );
		var alphaTest = Combo( "F_ALPHA_TEST" ) && !translucent;

		SetFeature( "F_USE_NPR_LIGHTING", npr );
		// The toon shader has no unlit path (its F_UNLIT is fixed off), so a material that asked for both keeps the
		// toon lighting rather than finding no compiled combination.
		SetFeature( "F_UNLIT", npr ? false : unlit );
		SetFeature( "F_TRANSLUCENT", translucent );
		SetFeature( "F_ALPHA_TEST", alphaTest );
		SetFeature( "F_ADDITIVE_BLEND", translucent && Combo( "F_ADDITIVE_BLEND" ) );
		SetFeature( "F_WRITE_DEPTH_BEFORE_ALPHA_BLENDING", translucent && Combo( "F_WRITE_DEPTH_BEFORE_ALPHA_BLENDING" ) );
		SetFeature( "F_RENDER_BACKFACES", Combo( "F_RENDER_BACKFACES" ) );
		SetFeature( "F_DO_NOT_CAST_SHADOWS", Combo( "F_DO_NOT_CAST_SHADOWS" ) );

		if ( steam )
		{
			// Opaque albedo alpha encodes metalness and cannot supply coverage.
			_material.Set( "g_tColor", SolidTexture( new Vector4( .74f, .89f, .84f, 1f ), true ) );
			_boundTextures.Add( "g_tColor" );
		}
		else BindTexture( "g_tColor", "g_tColor" );
		BindTexture( "g_tNormalRoughness", "g_tNormalRoughness" );

		// The colour alpha is the opacity when the material is cut out or see-through, which moves
		// metalness to its own texture.
		if ( alphaTest || translucent )
			BindMask( "g_tMetalness", "g_tMetalness", Red, "g_vMetalnessChannel" );
		else
			BindMask( "g_tMetalness", "g_tColor", Alpha, "g_vMetalnessChannel" );

		// NPR materials pack the tint and rim light masks into one texture.
		if ( npr )
		{
			BindMask( "g_tTintMask", "g_tTintMaskRimLightMask", Red, "g_vTintMaskChannel" );
			BindMask( "g_tRimLightMask", "g_tTintMaskRimLightMask", Green, "g_vRimLightMaskChannel" );
			BindTexture( "g_tNprTransmissiveColor", "g_tNprTransmissiveColor" );
			SetupNprOutline( translucent || unlit );

			// How far behind the surface the depth probe may sit before the rim is dropped; the game spells the two
			// capitalised, and only a few materials move them off the shader's 2.5 and 0.5.
			_material.Set( "g_flNprRimOcclusionDepthToleranceMin", Float( "g_flNPRRimOcclusionDepthToleranceMin1", 2.5f ) );
			_material.Set( "g_flNprRimOcclusionDepthToleranceRange", Float( "g_flNPRRimOcclusionDepthToleranceRange1", 0.5f ) );

			// The rim light's colour, sRGB in the game like every other tint; white on all 15 that set it.
			var rimTint = GetVector3Layer( "g_vNPRRimLightTint", 1f );
			_material.Set( "g_vNprRimLightTint", new Vector3( ColorMatrices.SrgbToLinear( rimTint.x ), ColorMatrices.SrgbToLinear( rimTint.y ), ColorMatrices.SrgbToLinear( rimTint.z ) ) );
		}
		else
		{
			BindMask( "g_tTintMask", "g_tTintMask", Red, "g_vTintMaskChannel" );
		}

		BindMask( "g_tAmbientOcclusion", "g_tAmbientOcclusion", Red, "g_vAmbientOcclusionChannel" );
		SetBoolLayer( "g_flAmbientOcclusionSecondaryUv", "g_bUseSecondaryUvForAmbientOcclusion" );
		_material.Set( "g_flTexelAOAmount", FloatLayer( "g_flTexelAOAmount", 1f ) );
		_material.Set( "g_flVertexAOAmount", FloatLayer( "g_flVertexAOAmount", 1f ) );

		SetAlbedoAdjustments( "1", "g_tColor" );
		SetTextureCoordinates( Combo( "F_ENABLE_TEXTURE_TRANSFORMS" ) );

		if ( Combo( "F_SELF_ILLUM" ) )
		{
			SetupSelfIllum( "g_tSelfIllumMask", Red );
			// An exposure the shader scales the emission by, as the game does (10 on the ice dome's activator, -6.7 on
			// the information monitor).
			_material.Set( "g_flSelfIllumBrightness", Float( "g_flSelfIllumBrightness", 0f ) );
		}

		_material.Set( "g_flAlphaTestReference", Float( "g_flAlphaTestReference1", 0.5f ) );
		_material.Set( "g_flOpacityScale", steam ? .24f : Float( "g_flOpacityScale1", 1f ) );
		_material.Set( "g_flAlphaAnglePower", steam ? 1.8f : Float( "g_flAlphaAnglePower1", 0f ) );
		if ( steam ) _material.Set( "g_flVertexColorStrength", .24f );
		_material.Set( "g_flAlphaBoostStrength", FloatLayer( "g_flAlphaBoostStrength", 3f ) );
		_material.Set( "g_flAlphaBoostDistance", MathF.Max( Float( "g_flAlphaBoostDistance", 20000f ), 1f ) );
		_material.Set( "g_flUseFrontFaceNormalsForBackFaces", Combo( "F_USE_FRONT_FACE_NORMALS_FOR_BACK_FACES" ) ? 1f : 0f );
		_material.Set( "g_flUnlitAdditiveScale", Float( "g_flUnlitAdditiveScale1", 1f ) );

		// Blooms by its colour times this and the self illumination mask, unthresholded (Deadlock Bloom Layer).
		_material.Set( "g_flBloomAmount", Combo( "F_OVERRIDE_BLOOM_AMOUNT" ) && !translucent ? Float( "g_flOverrideBloomAmount1", 1f ) : 0f );

		// The game's own uniform spells the cubemap one "Cubmap"; the materials spell the parameter correctly,
		// in layer 1.
		_material.Set( "g_flGradientFogAmount", FloatLayer( "g_flGradientFogAmount", 1f ) );
		_material.Set( "g_flCubemapFogAmount", FloatLayer( "g_flCubemapFogAmount", 1f ) );
		_material.Set( "g_flVolumeFogAmount", FloatLayer( "g_flVolumeFogAmount", 1f ) );

		SetupJitter();
	}

	private void SetupSmoke()
	{
		BindTexture( "g_tColor", "g_tColor" );
		BindTexture( "g_tAltTranslucency", "g_tAltTranslucency" );
		var first = GetVector2( "g_vTranslucentScrollSpeed0_1", 0 );
		var second = GetVector2( "g_vTranslucentScrollSpeed1_1", 0 );
		_material.Set( "g_vSmokeScroll", new Vector4( first.x, first.y, second.x, second.y ) );
		_material.Set( "g_vSmokeQuantize", new Vector2( Float( "g_flTranslucentScrollQuantize0_1", 0 ),
			Float( "g_flTranslucentScrollQuantize1_1", 0 ) ) );
		_material.Set( "g_flOpacityScale", Float( "g_flOpacityScale1", 1 ) );
		_material.Set( "g_flUnlitAdditiveScale", Float( "g_flUnlitAdditiveScale1", 1 ) );
		SetupJitter();
	}

	/// <summary>
	/// F_JITTER_VERTICES: the vertices wobble by two waves through their world (1) or object (2) position. The
	/// fallbacks are the game shader's defaults.
	/// </summary>
	private void SetupJitter()
	{
		var mode = (int)Math.Clamp( source.GetInt( "F_JITTER_VERTICES" ), 0, 2 );
		_material.SetFeature( "F_JITTER_VERTICES", mode );

		if ( mode == 0 )
			return;

		BindTexture( "g_tJitterMask", "g_tJitterMask" );
		SetBoolLayer( "g_flJitterMaskSecondaryUv", "g_bUseSecondaryUvForJitterMask" );
		_material.Set( "g_flJitterSynchronize", source.GetInt( "g_bSynchronizeJitter1", 1 ) != 0 ? 1f : 0f );
		_material.Set( "g_flJitterQuantizeTime", Float( "g_flJitterQuantizeTime1", 0f ) );
		_material.Set( "g_flJitterQuantizeDisplacement", Float( "g_flJitterQuantizeDisplacement1", 0f ) );
		_material.Set( "g_vJitterExpression", GetVector3Layer( "g_vJitterExpression", 0 ) );

		_material.Set( "g_vJitterFrequenciesA", GetVector3( "g_vJitterFrequenciesA1", 0.02f, 0.04f, 0.08f ) );
		_material.Set( "g_vJitterAmplitudesXA", GetVector3( "g_vJitterAmplitudesXA1", 4 ) );
		_material.Set( "g_vJitterAmplitudesYA", GetVector3( "g_vJitterAmplitudesYA1", 0 ) );
		_material.Set( "g_vJitterAmplitudesZA", GetVector3( "g_vJitterAmplitudesZA1", 0 ) );
		_material.Set( "g_flJitterSpeedA", Float( "g_flJitterSpeedA1", 10f ) );

		_material.Set( "g_vJitterFrequenciesB", GetVector3( "g_vJitterFrequenciesB1", 0.05f, 0.09f, 0.17f ) );
		_material.Set( "g_vJitterAmplitudesXB", GetVector3( "g_vJitterAmplitudesXB1", 0 ) );
		_material.Set( "g_vJitterAmplitudesYB", GetVector3( "g_vJitterAmplitudesYB1", 0 ) );
		_material.Set( "g_vJitterAmplitudesZB", GetVector3( "g_vJitterAmplitudesZB1", 0 ) );
		_material.Set( "g_flJitterSpeedB", Float( "g_flJitterSpeedB1", 7f ) );
	}

	/// <summary>
	/// The outline pass's settings (drawn by the Deadlock NPR Outline component): pbr.vfx draws a lit outline, a
	/// solid colour one, or none, as thick as the global setting (npr_dummy.vmat's 0.1) unless the material overrides it.
	/// </summary>
	private void SetupNprOutline( bool seeThrough )
	{
		var enabled = !seeThrough && !Combo( "F_DISABLE_NPR_OUTLINE" ) && !Combo( "F_CLOAK" ) && !Combo( "F_GLASS" );

		BindTexture( "g_tNprOutlineMask", "g_tNprOutlineMask" );
		_material.Set( "g_flNprOutlineEnabled", enabled ? 1f : 0f );
		_material.Set( "g_flNprOutlineThickness", Combo( "F_OVERRIDE_NPR_OUTLINE" ) ? FloatLayer( "g_flOverrideNprOutlineThickness", 0.2f ) : 0.1f );

		var solid = Combo( "F_SOLID_COLOR_OUTLINE" );
		_material.Set( "g_flNprSolidOutline", solid ? 1f : 0f );

		// The hull takes the mesh's vertex colour by this amount, on the lit outline and the solid one alike
		// (the painted heroes, the sapphire effigies and shrines).
		_material.Set( "g_flNprSolidOutlineVertexColorTint", FloatLayer( "g_fSolidOutlineVertexColorTint", 0f ) );

		if ( solid )
		{
			var tint = GetVector3Layer( "g_vSolidOutlineTint", 0.1f );
			_material.Set( "g_vNprSolidOutlineTint", new Vector3( ColorMatrices.SrgbToLinear( tint.x ), ColorMatrices.SrgbToLinear( tint.y ), ColorMatrices.SrgbToLinear( tint.z ) ) );

			// g_vSolidOutlineAdditive is authored on 114 materials but is not a parameter the shipped pbr.vfx
			// declares (its compiled name table has no Additive entry that is not F_ADDITIVE_BLEND), so the game
			// draws those outlines with the tint alone. Feeding it would lighten exactly those hulls.
		}
	}

	/// <summary>
	/// The environment shaders read layered textures; until they're ported, their first layer is shown.
	/// Layers keep the tint mask in colour alpha, and self illumination and metalness in g_tPacked.
	/// </summary>
	private void SetupLayer()
	{
		var translucent = Combo( "F_TRANSLUCENT" ) || source.ShaderName is "citadel_overlay.vfx" or "projected_decals.vfx";
		var unlit = Combo( "F_UNLIT" ) || source.ShaderName.StartsWith( "tools_", StringComparison.Ordinal )
			|| source.ShaderName is "sky.vfx" or "unlit.vfx" or "spritecard.vfx";

		SetFeature( "F_TRANSLUCENT", translucent );
		SetFeature( "F_ALPHA_TEST", Combo( "F_ALPHA_TEST" ) && !translucent );
		SetFeature( "F_UNLIT", unlit );
		SetFeature( "F_RENDER_BACKFACES", Combo( "F_RENDER_BACKFACES" ) );

		// Skies bind a cubemap, which can't go in the 2D colour slot; they wait for map support.
		var color = FirstTexture( "g_tColor1", "g_tColor" );
		var normalRoughness = FirstTexture( "g_tNormalRoughness1", "g_tNormalRoughness" );
		var packed = FirstTexture( "g_tPacked1" );

		BindTexture( "g_tColor", color );
		BindTexture( "g_tNormalRoughness", normalRoughness );

		if ( packed is not null )
			BindMask( "g_tMetalness", packed, Green, "g_vMetalnessChannel" );

		if ( source.ShaderName.StartsWith( "environment_", StringComparison.Ordinal ) && !translucent )
			BindMask( "g_tTintMask", color, Alpha, "g_vTintMaskChannel" );

		SetAlbedoAdjustments( "1", color );
		_material.Set( "g_flAlphaTestReference", Float( "g_flAlphaTestReference1", Float( "g_flAlphaTestReference", 0.5f ) ) );
	}

	/// <summary>
	/// environment_blend, environment_layer and environment_simple, on deadlock_environment.shader. Its features are
	/// uniforms, set here from the material's combos.
	/// </summary>
	private void SetupEnvironment()
	{
		var simple = source.ShaderName == "environment_simple.vfx";
		var blend = source.ShaderName == "environment_blend.vfx";
		var layers = blend ? (Combo( "F_LAYER_COUNT" ) ? 3 : 2) : 1;

		SetFeature( "F_RENDER_BACKFACES", Combo( "F_RENDER_BACKFACES" ) );
		_material.Set( "g_flSimple", simple ? 1f : 0f );
		_material.Set( "g_flLayerCount", (float)layers );

		if ( simple )
		{
			BindTexture( "g_tColor1", "g_tColor" );
			return;
		}

		for ( var layer = 1; layer <= layers; layer++ )
		{
			var n = layer.ToString( System.Globalization.CultureInfo.InvariantCulture );

			BindTexture( $"g_tColor{n}", $"g_tColor{n}" );
			BindTexture( $"g_tNormalRoughness{n}", $"g_tNormalRoughness{n}" );
			BindTexture( $"g_tPacked{n}", $"g_tPacked{n}" );

			SetLayerColor( n, $"g_tColor{n}" );
			_material.Set( $"g_flMaskColorTint{n}", source.GetInt( $"g_bMaskColorTint{n}", 1 ) != 0 ? 1f : 0f );
			_material.Set( $"g_flMaskVertexColorTint{n}", source.GetInt( $"g_bMaskVertexColorTint{n}", 1 ) != 0 ? 1f : 0f );
			_material.Set( $"g_flModelTint{n}", source.GetInt( $"g_bModelTint{n}", 1 ) != 0 ? 1f : 0f );
			_material.Set( $"g_flVertexColorStrength{n}", Float( $"g_fVertexColorStrength{n}", 1f ) );
			_material.Set( $"g_flLayerNormalStrength{n}", Float( $"g_fLayerNormalStrength{n}", 1f ) );
			_material.Set( $"g_flLayerSelfIllumScale{n}", Float( $"g_fLayerSelfIllumScale{n}", 1f ) );
			_material.Set( $"g_vLayerSelfIllumTint{n}", GetVector3( $"g_vLayerSelfIllumTint{n}", 1 ) );
			_material.Set( $"g_vLayerRoughnessContrastBrightness{n}", GetVector2( $"g_vLayerRoughnessContrastBrightness{n}", 1, 0 ) );
			_material.Set( $"g_vLayerTintMaskContrastBrightness{n}", GetVector2( $"g_vLayerTintMaskContrastBrightness{n}", 1, 0 ) );
			_material.Set( $"g_vLayerMetalnessContrastBrightness{n}", GetVector2( $"g_vLayerMetalnessContrastBrightness{n}", 1, 0 ) );
			_material.Set( $"g_vUvTransform{n}", UvTransform( $"g_vScaleRotationTranslation{n}" ) );

			if ( Combo( $"F_LAYER{n}_BIPLANAR" ) )
			{
				_material.Set( $"g_flBiPlanar{n}", 1f );
				_material.Set( $"g_flBiPlanarTiling{n}", Float( $"g_flBiPlanarTiling{n}", Float( "g_flBiPlanarTiling", 196f ) ) );
			}

			if ( layer == 1 )
				continue;

			BindTexture( $"g_tRevealMask{n}", $"g_tRevealMask{n}" );
			_material.Set( $"g_flRevealOffset{n}", Float( $"g_flRevealOffset{n}", 0f ) );
			_material.Set( $"g_flRevealSoftness{n}", Float( $"g_flRevealSoftness{n}", 0.125f ) );
			SetBool( $"g_flRevealInvert{n}", $"g_bRevealInvert{n}" );
			SetBool( $"g_flRevealUseSecondaryUv{n}", $"g_bRevealUseSecondaryUv{n}" );
			_material.Set( $"g_vRevealUvTransform{n}", UvTransform( $"g_vRevealScaleRotationTranslation{n}" ) );

			SetBool( $"g_flBorderEffects{n}", $"g_bBorderEffects{n}" );
			_material.Set( $"g_vBorderWidth{n}", GetVector2( $"g_vBorderWidth{n}", 0.125f ) );
			_material.Set( $"g_vBorderSoftness{n}", GetVector2( $"g_vBorderSoftness{n}", 0.5f ) );
			_material.Set( $"g_vBorderLayerAmount{n}", GetVector3( $"g_vBorderLayerAmount{n}", 1 ) );
			_material.Set( $"g_flBorderBlendMode{n}", (float)source.GetInt( $"g_nBorderBlendMode{n}" ) );
			var borderTint = source.GetVector( $"g_vBorderTint{n}", [0.5f, 0.5f, 0.5f, 1f] );
			_material.Set( $"g_vBorderTint{n}", new Vector4( borderTint[0], borderTint[1], borderTint[2], borderTint[3] ) );
			_material.Set( $"g_flBorderRoughnessStrength{n}", Float( $"g_flBorderRoughnessStrength{n}", 0f ) );
			_material.Set( $"g_flBorderRoughness{n}", Float( $"g_flBorderRoughness{n}", 0.5f ) );
		}

		// World overlays are not the blend shader's own: environment_layer materials carry them too (the hideout's
		// rugs and stone tiles), so they're set before the single-layer shader bows out.
		SetWorldOverlays();

		if ( !blend )
			return;

		if ( Combo( "F_UV_OVERLAY" ) )
		{
			_material.Set( "g_flUvOverlay", 1f );
			BindTexture( "g_tColorOverlay", "g_tColorOverlay" );
			BindTexture( "g_tNormalRoughnessOverlay", "g_tNormalRoughnessOverlay" );
			BindTexture( "g_tRevealOverlay", "g_tRevealOverlay" );

			var transform = source.GetVector( "g_vOverlayScaleRotationTranslation", [1, 0, 0, 0] );
			var secondary = source.GetInt( "g_bUseSecondaryUvForOverlay", 1 ) != 0;
			var identity = transform[0] == 1 && transform[1] == 0 && transform[2] == 0 && transform[3] == 0;

			_material.Set( "g_vOverlayUvTransform", UvTransform( "g_vOverlayScaleRotationTranslation" ) );
			_material.Set( "g_flUseSecondaryUvForOverlay", secondary ? 1f : 0f );
			_material.Set( "g_flOverlayDerivedFrame", secondary || !identity ? 1f : 0f );
			_material.Set( "g_flOverlayDarknessContrast", Float( "g_flOverlayDarknessContrast", 1f ) );
			_material.Set( "g_flOverlayBrightnessContrast", Float( "g_flOverlayBrightnessContrast", 1f ) );
			_material.Set( "g_vOverlayTintMask", PerLayer( "g_nOverlayTintMask", 0 ) );
			_material.Set( "g_vOverlayStrength", PerLayer( "g_flOverlayStrength", 1 ) );
			_material.Set( "g_vOverlayNormalStrength", PerLayer( "g_flOverlayNormalStrength", 1 ) );
			_material.Set( "g_vOverlayRoughnessStrength", PerLayer( "g_flOverlayRoughnessStrength", 0 ) );
			SetBool( "g_flRevealOverlayInvert2", "g_bRevealOverlayInvert2" );
			_material.Set( "g_flRevealOverlayStrength2", Float( "g_flRevealOverlayStrength2", 1f ) );
		}
	}

	/// <summary>
	/// The world projected overlays: one or two grime textures tiled in world (or object) space over every layer,
	/// which environment_blend and environment_layer both carry.
	/// </summary>
	private void SetWorldOverlays()
	{
		var worldOverlays = (int)source.GetInt( "F_WORLD_OVERLAY" );
		if ( worldOverlays <= 0 )
			return;

		_material.Set( "g_flWorldOverlay", (float)worldOverlays );
		_material.Set( "g_flWorldOverlayObjectSpace", Combo( "F_WORLD_OVERLAY_USE_OBJECT_SPACE" ) ? 1f : 0f );
		BindTexture( "g_tColorWorldOverlay", "g_tColorWorldOverlay" );
		_material.Set( "g_vWorldOverlayTintMask", PerLayer( "g_nWorldOverlayTintMask", 1 ) );

		if ( worldOverlays >= 2 )
		{
			BindTexture( "g_tColorWorldOverlay2", "g_tColorWorldOverlay2" );
			_material.Set( "g_vWorldOverlayTiling", GetVector2( "g_vWorldOverlayTiling", 512f ) );
			_material.Set( "g_vWorldOverlayBrightnessContrast", GetVector2( "g_vWorldOverlayBrightnessContrast", 1f ) );
			_material.Set( "g_vWorldOverlayDarknessContrast", GetVector2( "g_vWorldOverlayDarknessContrast", 1f ) );

			for ( var layer = 1; layer <= 3; layer++ )
				_material.Set( $"g_vWorldOverlayStrengths{layer}", GetVector2( $"g_vWorldOverlayStrengths{layer}", 1, 0 ) );

			return;
		}

		var tiling = FloatLayer( "g_flWorldOverlayTiling", 512f );
		_material.Set( "g_vWorldOverlayTiling", new Vector2( tiling, tiling ) );
		_material.Set( "g_vWorldOverlayBrightnessContrast", new Vector2( FloatLayer( "g_flWorldOverlayBrightnessContrast", 1f ), 1 ) );
		_material.Set( "g_vWorldOverlayDarknessContrast", new Vector2( FloatLayer( "g_flWorldOverlayDarknessContrast", 1f ), 1 ) );

		for ( var layer = 1; layer <= 3; layer++ )
			_material.Set( $"g_vWorldOverlayStrengths{layer}", new Vector2( FloatLayer( $"g_flWorldOverlayStrength{layer}", 1f ), 0 ) );
	}

	/// <summary>
	/// pbr.vfx with F_GLASS, on deadlock_glass.shader: g_tGlass says how much of what's behind shows through, blurred
	/// and refracted by the game's cloak parameters.
	/// </summary>
	private void SetupGlass( bool frost )
	{
		SetFeature( "F_RENDER_BACKFACES", Combo( "F_RENDER_BACKFACES" ) );

		BindTexture( "g_tColor", "g_tColor" );
		BindTexture( "g_tNormalRoughness", "g_tNormalRoughness" );
		BindTexture( "g_tTintMask", "g_tTintMask" );
		BindTexture( "g_tGlass", "g_tGlass" );

		SetAlbedoAdjustments( "1", "g_tColor" );
		_material.Set( "g_flGlassReflectance", Float( "g_flGlassReflectance1", 0.04f ) );

		if ( Combo( "F_SELF_ILLUM" ) )
			SetupSelfIllum( "g_tSelfIllumMask", Red );

		float Layer( string name, float fallback ) => Float( name + "1", Float( name, fallback ) );
		var blur = Layer( "g_flCloakBlurAmount", 0.005f );
		var refract = Layer( "g_flCloakRefractAmount", 0.075f ) * Layer( "g_flCloakFactor", 1f ) * Layer( "g_flFullyCloakedRefractFactor", 1f );
		// A transmissive cover in front of moving reels must not sample an unbound framebuffer.
		bool vaultCover = source.Name.EndsWith( "/sinners_sacrifice_glass.vmat", StringComparison.OrdinalIgnoreCase );
		SetFeature( "F_GLOBE_LENS", source.Name.Equals( "materials/glass/hideout_snowglobe_glass.vmat", StringComparison.OrdinalIgnoreCase ) );
		SetFeature( "F_CLEAR_PANE", frost || ((blur == 0 || vaultCover) && refract == 0) );
		_material.Set( "g_flWindowFrost", frost ? Float( "g_flOpacityScale1", 1f ) : 0f );
		_material.Set( "g_flWindowFilm", vaultCover || source.Name == "materials/glass/glass_structure_trans_noblur_01.vmat" ? 1f : 0f );
		_material.Set( "g_flGlassBlur", blur );
		_material.Set( "g_vGlassBlurRoughnessFactors", new Vector2( Layer( "g_flCloakBlurFactorMinRoughness", 1f ), Layer( "g_flCloakBlurFactorMaxRoughness", 1f ) ) );
		_material.Set( "g_flGlassBlurNoise", Layer( "g_flCloakBlurNoiseAmount", 0.5f ) );
		_material.Set( "g_flGlassRefract", refract );
	}

	/// <summary>
	/// environment_parallax_layered, windows: glass over two layers set back behind it, on deadlock_parallax_layered.shader.
	/// </summary>
	private void SetupParallax()
	{
		SetFeature( "F_RENDER_BACKFACES", Combo( "F_RENDER_BACKFACES" ) );

		foreach ( var texture in new[] { "g_tColor", "g_tMask", "g_tNormalRoughness", "g_tColor2", "g_tMask2", "g_tNormalRoughness2", "g_tColor3", "g_tReflectionOcclusionMask" } )
			BindTexture( texture, texture );

		SetLayerColor( "1", "g_tColor" );
		SetLayerColor( "2", "g_tColor2" );
		SetLayerColor( "3", "g_tColor3" );

		for ( var layer = 1; layer <= 3; layer++ )
			_material.Set( $"g_flVertexColorStrength{layer}", Float( $"g_fVertexColorStrength{layer}", 1f ) );

		// The shader takes these as its expressions compute them from the material: emissive tints as
		// pow( 2, level ) * SrgbGammaToLinear( tint ), layer depths in 1024ths.
		_material.Set( "g_vEmissiveTint2", EmissiveTint( "g_vEmissiveTint2", "g_flEmissiveLevel2" ) );
		_material.Set( "g_flEmissiveLevel2", Float( "g_flEmissiveLevel2", 0f ) );
		_material.Set( "g_vEmissiveTint3", EmissiveTint( "g_vEmissiveTint3", "g_flEmissiveLevel3" ) );
		_material.Set( "g_flEmissiveLevel3", Float( "g_flEmissiveLevel3", 0f ) );

		_material.Set( "g_flLayer2Offset", Float( "g_flLayer2Offset", 0f ) / 1024f );
		_material.Set( "g_flParallaxViewAngleLimit2", Float( "g_flParallaxViewAngleLimit2", 0.5f ) );
		SetBool( "g_flLayer2UseSecondaryUv", "g_bLayer2UseSecondaryUV" );
		_material.Set( "g_flLayer2ShadingBlendStrength", Float( "g_bLayer2ShadingBlendStrength", 1f ) );
		_material.Set( "g_flLayer3Offset", Float( "g_flLayer3Offset", 0f ) / 1024f );
		_material.Set( "g_flParallaxViewAngleLimit3", Float( "g_flParallaxViewAngleLimit3", 0.5f ) );
		SetBool( "g_flLayer3UseSecondaryUv", "g_bLayer3UseSecondaryUV" );
		_material.Set( "g_flReflectionOcclusionOffset", Float( "g_flReflectionOcclusionOffset", 0f ) / 1024f );
		_material.Set( "g_flReflectionOcclusionViewAngleLimit", Float( "g_flReflectionOcclusionViewAngleLimit", 0.5f ) );
		SetBool( "g_flReflectionOcclusionUseSecondaryUv", "g_bReflectionOcclusionUseSecondaryUV" );

		// The lit windows bloom by their colour times this and their glow, unthresholded (Deadlock Bloom Layer).
		_material.Set( "g_flBloomAmount", Combo( "F_OVERRIDE_BLOOM_AMOUNT" ) ? Float( "g_flOverrideBloomAmount1", 1f ) : 0f );
	}

	private Vector3 EmissiveTint( string tintParameter, string levelParameter )
	{
		var tint = GetVector3( tintParameter, 1 );
		var scale = MathF.Pow( 2, Float( levelParameter, 0f ) );
		return new Vector3( ColorMatrices.SrgbToLinear( tint.x ), ColorMatrices.SrgbToLinear( tint.y ), ColorMatrices.SrgbToLinear( tint.z ) ) * scale;
	}

	/// <summary>
	/// citadel_overlay, decals laid on the world as geometry, on deadlock_overlay.shader.
	/// </summary>
	private void SetupOverlay()
	{
		BindTexture( "g_tColor", "g_tColor" );
		BindTexture( "g_tNormalRoughness", "g_tNormalRoughness" );
		BindTexture( "g_tSelfIllumTintMask", "g_tSelfIllumTintMask" );

		_material.Set( "g_vColorTint", GetVector3( "g_vColorTint", 1 ) );
		_material.Set( "g_vAlbedoTexcoordUVOffset", GetVector2( "g_vAlbedoTexcoordUVOffset", 0 ) );
		_material.Set( "g_vAlbedoScrollSpeed", GetVector2( "g_vAlbedoScrollSpeed", 0 ) );
		_material.Set( "g_vNormalAndRoughnessTexcoordUVOffset", GetVector2( "g_vNormalAndRoughnessTexcoordUVOffset", 0 ) );
		_material.Set( "g_vNormalAndRoughnessScrollSpeed", GetVector2( "g_vNormalAndRoughnessScrollSpeed", 0 ) );
		_material.Set( "g_vSelfIllumTexcoordOffset", GetVector2( "g_vSelfIllumTexcoordOffset", 0 ) );
		_material.Set( "g_vSelfIllumScrollSpeed", GetVector2( "g_vSelfIllumScrollSpeed", 0 ) );
		_material.Set( "g_vColorTranslucencyInputRange", GetVector2( "g_vColorTranslucencyInputRange", 0, 1 ) );
		_material.Set( "g_vColorTranslucencyOutputRange", GetVector2( "g_vColorTranslucencyOutputRange", 0, 1 ) );
		_material.Set( "g_vSelfIllumTint", GetVector3( "g_vSelfIllumTint", 1 ) );
		_material.Set( "g_flSelfIllumScale", Float( "g_flSelfIllumScale", 0f ) );
		_material.Set( "g_flSelfIllumAlbedoFactor", Float( "g_flSelfIllumAlbedoFactor", 1f ) );
	}

	/// <summary>
	/// cosmic_veil, the curtains across doorways that hide what's behind them, on deadlock_cosmic_veil.shader. The
	/// defaults are the game shader's.
	/// </summary>
	private void SetupVeil()
	{
		BindTexture( "g_tMasks", "g_tMasks" );
		BindTexture( "g_tWarpMask", "g_tWarpMask" );

		_material.Set( "g_flRevealMax", Float( "g_flRevealMax", 1f ) );
		_material.Set( "g_vWarpMaskBrightnessAmounts", GetVector2( "g_vWarpMaskBrightnessAmounts", 1, 1 ) );
		SetBool( "g_flDoubleSidedVeil", "g_bDoubleSidedVeil" );
		_material.Set( "g_vHueShiftAmounts", GetVector2( "g_vHueShiftAmounts", -0.1f, 0.1f ) );
		_material.Set( "g_vRefractBlurAmounts", GetVector2( "g_vRefractBlurAmounts", 0.005f, 0.005f ) );
		_material.Set( "g_vRefractBlurAmountsVeiled", GetVector2( "g_vRefractBlurAmountsVeiled", 0.005f, 0.005f ) );
		_material.Set( "g_vRefractBrightnessAmounts", GetVector2( "g_vRefractBrightnessAmounts", 1, 0.2f ) );
		_material.Set( "g_vRefractBrightnessAmountsVeiled", GetVector2( "g_vRefractBrightnessAmountsVeiled", 1, 0.2f ) );
		_material.Set( "g_vRefractNoiseAmounts", GetVector2( "g_vRefractNoiseAmounts", 0.5f, 0.5f ) );
		_material.Set( "g_vRefractNoiseAmountsVeiled", GetVector2( "g_vRefractNoiseAmountsVeiled", 0.5f, 0.5f ) );
		_material.Set( "g_flSmokeRateVariance", Float( "g_flSmokeRateVariance", -0.8f ) );
		_material.Set( "g_flSmokeSpeed", Float( "g_flSmokeSpeed", 1f ) );
		_material.Set( "g_flSmokeStepRotation", Float( "g_flSmokeStepRotation", 0.01f ) );
		_material.Set( "g_flSmokeStepSize", Float( "g_flSmokeStepSize", 0.005f ) );
		_material.Set( "g_vSmokeSpatialFrequencies", GetVector2( "g_vSmokeSpatialFrequencies", 12, 17 ) );
	}

	/// <summary>
	/// A layer's colour correction and tint, as the rows of the matrices the game builds from its parameters.
	/// </summary>
	private void SetLayerColor( string layer, string colorTexture )
	{
		var csb = source.GetVector( $"g_vAlbedoContrastSaturationBrightness{layer}", [1, 1, 1, 0] );

		var pivot = NVector3.One;
		if ( csb[0] != 1f && mount.ReadTextureReflectivity( source.GetTexture( colorTexture ) ) is { } reflectivity )
			pivot = new NVector3( reflectivity[0], reflectivity[1], reflectivity[2] );

		SetRows( $"g_vAlbedoCorrect{layer}", ColorMatrices.Rows( ColorMatrices.ColorCorrect( new NVector3( csb[0], csb[1], csb[2] ), pivot ) ) );

		var tint = source.GetVector( $"g_vColorTint{layer}", [1, 1, 1, 0] );
		var linearTint = new NVector3( ColorMatrices.SrgbToLinear( tint[0] ), ColorMatrices.SrgbToLinear( tint[1] ), ColorMatrices.SrgbToLinear( tint[2] ) );
		SetRows( $"g_vColorTint{layer}", ColorMatrices.Rows( ColorMatrices.Tint( linearTint, TintStrength, (int)source.GetInt( $"g_nTextureColorTintMode{layer}" ) ) ) );
	}

	/// <summary>
	/// A (scale, rotation in degrees, translation) UV transform as the shader applies it: offset by the translation
	/// over the scale, then rotated and scaled, as ( scale * sin, scale * cos, offset ).
	/// </summary>
	private Vector4 UvTransform( string parameter )
	{
		var value = source.GetVector( parameter, [1, 0, 0, 0] );
		var scale = value[0] != 0 ? value[0] : 1;
		var angle = value[1] * MathF.PI / 180;
		return new Vector4( scale * MathF.Sin( angle ), scale * MathF.Cos( angle ), value[2] / scale, value[3] / scale );
	}

	/// <summary>
	/// A scalar parameter of each of the three layers, such as g_flOverlayStrength1 to 3.
	/// </summary>
	private Vector3 PerLayer( string prefix, float fallback )
	{
		float Get( int layer ) => source.IntParams.TryGetValue( $"{prefix}{layer}", out var number ) ? number : Float( $"{prefix}{layer}", fallback );
		return new Vector3( Get( 1 ), Get( 2 ), Get( 3 ) );
	}

	/// <summary>
	/// generic.vfx keeps a classic RGB normal map in g_tNormal, which the packed slot's hemi-octahedral decode
	/// would read as garbage; the shader takes it through its own input when the material says so.
	/// </summary>
	private void SetupGeneric()
	{
		var translucent = Combo( "F_TRANSLUCENT" );

		SetFeature( "F_TRANSLUCENT", translucent );
		SetFeature( "F_ALPHA_TEST", Combo( "F_ALPHA_TEST" ) && !translucent );
		SetFeature( "F_UNLIT", Combo( "F_UNLIT" ) );
		SetFeature( "F_RENDER_BACKFACES", Combo( "F_RENDER_BACKFACES" ) );

		BindTexture( "g_tColor", "g_tColor" );
		_material.Set( "g_flGenericNormal", BindTexture( "g_tGenericNormal", "g_tNormal" ) ? 1f : 0f );
		_material.Set( "g_flTexelAOAmount", FloatLayer( "g_flTexelAOAmount", 1f ) );
		_material.Set( "g_flVertexAOAmount", FloatLayer( "g_flVertexAOAmount", 1f ) );

		if ( Combo( "F_SELF_ILLUM" ) )
			SetupSelfIllum( "g_tSelfIllumMask", Red );
	}

	/// <summary>
	/// black.vfx and black_unlit.vfx: plain black that nothing lights.
	/// </summary>
	private void SetupBlack()
	{
		SetFeature( "F_UNLIT", true );
		SetFeature( "F_RENDER_BACKFACES", Combo( "F_RENDER_BACKFACES" ) );

		_material.Set( "g_tColor", SolidTexture( new Vector4( 0, 0, 0, 1 ), true ) );
		_boundTextures.Add( "g_tColor" );
	}

	private void SetupSelfIllum( string maskParameter, float[] channel )
	{
		_material.Set( "g_flSelfIllum", 1f );
		BindMask( "g_tSelfIllumMask", maskParameter, channel, "g_vSelfIllumMaskChannel" );

		_material.Set( "g_vSelfIllumTint", GetVector3( "g_vSelfIllumTint1", 1 ) );
		_material.Set( "g_flSelfIllumScale", Float( "g_flSelfIllumScale1", 0f ) );
		_material.Set( "g_flSelfIllumAlbedoFactor", Float( "g_flSelfIllumAlbedoFactor1", 1f ) );
		_material.Set( "g_vSelfIllumFresnelTint", GetVector3( "g_vSelfIllumFresnelMaskTint1", 1 ) );
		_material.Set( "g_flSelfIllumFresnelExponent", Float( "g_flSelfIllumFresnelMaskExponent1",
			Float( "g_flSelfIllumFresnelMaskExponent", 5f ) ) );
		_material.Set( "g_vSelfIllumFresnelRange", GetVector2( "g_vSelfIllumFresnelMaskRange1", 0 ) );
		SetBool( "g_flSelfIllumSecondaryUv", "g_bUseSecondaryUvForSelfIllum1" );
		_material.Set( "g_vSelfIllumScrollSpeed", GetVector2( "g_vSelfIllumScrollSpeed1", 0 ) );
		_material.Set( "g_flSelfIllumScrollQuantize", Float( "g_flSelfIllumScrollQuantize1", 0f ) );

		if ( Combo( "F_ENABLE_TEXTURE_TRANSFORMS" ) )
			SetTransform( "SelfIllum", "g_vSelfIllumTexcoordScale1", "g_vSelfIllumTexcoordOffset1", "g_flSelfIllumTexcoordRotation1" );
	}

	/// <summary>
	/// The colour correction and tint matrices, and how the tint and vertex colour are masked.
	/// </summary>
	private void SetAlbedoAdjustments( string layer, string colorTexture )
	{
		var csb = source.GetVector( $"g_vAlbedoContrastSaturationBrightness{layer}", [1, 1, 1, 0] );

		// Contrast pivots around the texture's average colour, which only matters when it isn't 1.
		var pivot = NVector3.One;
		if ( csb[0] != 1f && colorTexture is not null && mount.ReadTextureReflectivity( source.GetTexture( colorTexture ) ) is { } reflectivity )
			pivot = new NVector3( reflectivity[0], reflectivity[1], reflectivity[2] );

		var correct = ColorMatrices.Rows( ColorMatrices.ColorCorrect( new NVector3( csb[0], csb[1], csb[2] ), pivot ) );
		SetRows( "g_vAlbedoCorrect", correct );

		var tint = source.GetVector( $"g_vColorTint{layer}", [1, 1, 1, 0] );
		var linearTint = new NVector3( ColorMatrices.SrgbToLinear( tint[0] ), ColorMatrices.SrgbToLinear( tint[1] ), ColorMatrices.SrgbToLinear( tint[2] ) );
		var mode = (int)source.GetInt( $"g_nTextureColorTintMode{layer}" );
		SetRows( "g_vColorTint", ColorMatrices.Rows( ColorMatrices.Tint( linearTint, TintStrength, mode ) ) );

		_material.Set( "g_flMaskColorTint", source.GetInt( $"g_bMaskColorTint{layer}", 1 ) != 0 ? 1f : 0f );
		_material.Set( "g_flMaskVertexColorTint", source.GetInt( $"g_bMaskVertexColorTint{layer}", 1 ) != 0 ? 1f : 0f );
		_material.Set( "g_flVertexColorStrength", Float( $"g_fVertexColorStrength{layer}", 1f ) );
		SetBoolLayer( "g_flApplyTintToVertexColors", "g_bApplyTintToVertexColors" );
	}

	private void SetTextureCoordinates( bool transforms )
	{
		_material.Set( "g_vAlbedoScrollSpeed", GetVector2( "g_vAlbedoScrollSpeed1", 0 ) );
		_material.Set( "g_flAlbedoScrollQuantize", Float( "g_flAlbedoScrollQuantize1", 0f ) );
		_material.Set( "g_vNormalScrollSpeed", GetVector2( "g_vNormalAndRoughnessScrollSpeed1", 0 ) );
		_material.Set( "g_flNormalScrollQuantize", Float( "g_flNormalAndRoughnessScrollQuantize1", 0f ) );

		if ( !transforms )
			return;

		SetTransform( "Albedo", "g_vAlbedoTexcoordScale1", "g_vAlbedoTexcoordOffset1", "g_flAlbedoTexcoordRotation1" );
		SetTransform( "Normal", "g_vNormalTexcoordScale1", "g_vNormalTexcoordOffset1", "g_flNormalTexcoordRotation1" );
	}

	private void SetTransform( string target, string scale, string offset, string rotation )
	{
		var s = source.GetVector( scale, [1, 1, 0, 0] );
		var o = source.GetVector( offset, [0, 0, 0, 0] );
		_material.Set( $"g_v{target}Transform", new Vector4( s[0], s[1], o[0], o[1] ) );
		_material.Set( $"g_fl{target}Rotation", Float( rotation, 0f ) );
	}

	private void SetRows( string prefix, float[][] rows )
	{
		if ( prefix.StartsWith( "g_vColorTint", StringComparison.Ordinal ) )
			_tintRows = rows;
		_material.Set( $"{prefix}R", new Vector4( rows[0][0], rows[0][1], rows[0][2], rows[0][3] ) );
		_material.Set( $"{prefix}G", new Vector4( rows[1][0], rows[1][1], rows[1][2], rows[1][3] ) );
		_material.Set( $"{prefix}B", new Vector4( rows[2][0], rows[2][1], rows[2][2], rows[2][3] ) );
	}

	private string FirstTexture( params string[] parameters )
	{
		foreach ( var parameter in parameters )
		{
			if ( source.GetTexture( parameter ) is { Length: > 0 } )
				return parameter;
		}

		return null;
	}

	/// <summary>
	/// Binds the texture a Deadlock parameter names to a shader texture. Returns false if there isn't one.
	/// </summary>
	private bool BindTexture( string shaderTexture, string parameter )
	{
		if ( parameter is null || mount.LoadTexture( source.GetTexture( parameter ), textureLevel ) is not { } texture )
			return false;

		_material.Set( shaderTexture, texture );
		_boundTextures.Add( shaderTexture );
		return true;
	}

	/// <summary>
	/// Binds a mask texture and the channel it's read from. Without a texture the shader's fallback is used.
	/// </summary>
	private void BindMask( string shaderTexture, string parameter, float[] channel, string channelParameter )
	{
		if ( BindTexture( shaderTexture, parameter ) )
			_material.Set( channelParameter, new Vector4( channel[0], channel[1], channel[2], channel[3] ) );
	}

	private bool Combo( string feature ) => source.GetInt( feature ) != 0;

	private void SetFeature( string feature, bool enabled ) => _material.SetFeature( feature, enabled ? 1 : 0 );

	private void SetBool( string shaderParameter, string parameter ) => _material.Set( shaderParameter, source.GetInt( parameter ) != 0 ? 1f : 0f );

	private float Float( string parameter, float fallback ) => source.FloatParams.TryGetValue( parameter, out var value ) ? value : fallback;

	/// <summary>
	/// pbr stores its layer-1 parameters with a "1" suffix, which the unsuffixed name the shader spells misses:
	/// read the unsuffixed name first, then the stored one.
	/// </summary>
	private float FloatLayer( string parameter, float fallback ) => Float( parameter, Float( parameter + "1", fallback ) );

	private int IntLayer( string parameter, int fallback ) => source.IntParams.TryGetValue( parameter, out var value ) ? (int)value : (int)source.GetInt( parameter + "1", fallback );

	private Vector3 GetVector3Layer( string parameter, float fallback ) => source.VectorParams.TryGetValue( parameter, out var value )
		? new Vector3( value[0], value[1], value[2] )
		: GetVector3( parameter + "1", fallback );

	private void SetBoolLayer( string shaderParameter, string parameter ) => _material.Set( shaderParameter, IntLayer( parameter, 0 ) != 0 ? 1f : 0f );

	private Vector2 GetVector2( string parameter, float fallback ) => GetVector2( parameter, fallback, fallback );

	private Vector2 GetVector2( string parameter, float x, float y )
	{
		var value = source.GetVector( parameter, [x, y, 0, 0] );
		return new Vector2( value[0], value[1] );
	}

	private Vector3 GetVector3( string parameter, float fallback ) => GetVector3( parameter, fallback, fallback, fallback );

	private Vector3 GetVector3( string parameter, float x, float y, float z )
	{
		var value = source.GetVector( parameter, [x, y, z, 0] );
		return new Vector3( value[0], value[1], value[2] );
	}
}
