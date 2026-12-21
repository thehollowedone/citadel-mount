// The two unlit smoke cards use independent opacity maps. The first scrolls
// through the plume, the second masks the edges and the top of the card.
// Implements the behavior of Deadlock's smoke, restructured for forward shading, per
// ValveResourceFormat's MIT reimplementation of the game's citadel shaders (Renderer/Shaders/citadel);
// its licence rides in ValveResourceFormat-LICENSE.txt, carried into the package as ThirdPartyNotices.txt.

HEADER
{
	Description = "Deadlock smoke cards";
}

FEATURES
{
	#include "sbox/common_features.slangh"
	Feature( F_JITTER_VERTICES, 0..2 (0="No", 1="World Space", 2="Object Space"), "Deadlock" );
}

MODES
{
	Forward();
	ToolsShadingComplexity( "tools_shading_complexity.shader" );
}

COMMON
{
	#define CUSTOM_MATERIAL_INPUTS
	#define S_UV2 1
	#define S_RENDER_BACKFACES 1
	#define S_TRANSLUCENT 1
	#define S_ADDITIVE_BLEND 1
	#include "sbox/shared.slangh"
}

struct VertexInput
{
	#include "deadlock_vertexinput.hlsl"
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
	float4 vMeshColor : COLOR0;
	float4 vMeshTint : TEXCOORD5;
};

VS
{
	#include "deadlock_vertex.hlsl"

	StaticCombo( S_JITTER_VERTICES, F_JITTER_VERTICES, Sys( ALL ) );
	CreateInputTexture2D( DeadlockJitterMask, Linear, 8, "None", "_mask", "Deadlock", Default4( 1, 0, 0, 0 ) );
	Texture2D g_tJitterMask < Channel( RGBA, Box( DeadlockJitterMask ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	float g_flJitterQuantizeTime < Default( 0 ); >;
	float g_flJitterQuantizeDisplacement < Default( 0 ); >;
	float3 g_vJitterFrequenciesA < Default3( 0, 0, 0 ); >;
	float3 g_vJitterAmplitudesXA < Default3( 0, 0, 0 ); >;
	float3 g_vJitterAmplitudesYA < Default3( 0, 0, 0 ); >;
	float3 g_vJitterAmplitudesZA < Default3( 0, 0, 0 ); >;
	float g_flJitterSpeedA < Default( 0 ); >;

	PixelInput MainVs( VertexInput v )
	{
		PixelInput i = ProcessDeadlockVertex( v );
		i.vMeshColor = v.vMeshColor;
		i.vMeshTint = v.vMeshTint;

		// The cards use only wave A. The jitter mask always uses the second UV set.
		#if S_JITTER_VERTICES
			float time = g_flTime;
			if ( g_flJitterQuantizeTime > 0 )
				time = round( time / g_flJitterQuantizeTime ) * g_flJitterQuantizeTime;
			float3 p = S_JITTER_VERTICES == 2 ? v.vPositionOs.xyz : i.vPositionWs.xyz;
			float3 f = g_vJitterFrequenciesA;
			float3 wave = abs( frac( p * abs( f ) + sign( f ) * time * g_flJitterSpeedA ) * 2.0 - 1.0 );
			wave = wave * wave * ( 3.0 - 2.0 * wave ) - 0.5;
			float3 shift = float3( dot( wave, g_vJitterAmplitudesXA ), dot( wave, g_vJitterAmplitudesYA ), dot( wave, g_vJitterAmplitudesZA ) );
			if ( g_flJitterQuantizeDisplacement > 0 )
				shift = round( shift / g_flJitterQuantizeDisplacement ) * g_flJitterQuantizeDisplacement;
			#if S_JITTER_VERTICES == 2
				float3x4 objectToWorld = GetTransformMatrix( v.nInstanceTransformID, v.nBoneIndex.x );
				shift = mul( objectToWorld, float4( shift, 0.0 ) ).xyz;
			#endif
			i.vPositionWs.xyz += shift * g_tJitterMask.SampleLevel( g_sBilinearWrap, i.vTextureCoords.zw, 0 ).r;
			i.vPositionPs = Position3WsToPs( i.vPositionWs.xyz );
		#endif
		return FinalizeDeadlockVertex( i );
	}
}

PS
{
	// Use the stock translucent depth state. Writing depth here hides later
	// smoke layers and can make the entire quad occlude the room behind it.
	#include "sbox/pixel.slangh"
	#include "sbox/classes/fog.slangh"

	CreateInputTexture2D( DeadlockColor, Srgb, 8, "None", "_color", "Deadlock", Default4( 1, 1, 1, 0 ) );
	CreateInputTexture2D( DeadlockAlt, Linear, 8, "None", "_alt", "Deadlock", Default4( 1, 0, 0, 0 ) );
	Texture2D g_tColor < Channel( RGBA, Box( DeadlockColor ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
	Texture2D g_tAltTranslucency < Channel( RGBA, Box( DeadlockAlt ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	float4 g_vSmokeScroll < Default4( 0, 0, 0, 0 ); >;
	float2 g_vSmokeQuantize < Default2( 0, 0 ); >;
	float g_flUnlitAdditiveScale < Default( 1 ); >;

	float2 Scroll( float2 uv, float2 speed, float stepSeconds )
	{
		float time = stepSeconds > 0 ? round( g_flTime / stepSeconds ) * stepSeconds : g_flTime;
		return uv + frac( speed * time );
	}

	float4 MainPs( PixelInput i ) : SV_Target0
	{
		float2 uv = i.vTextureCoords.xy;
		float4 color = g_tColor.Sample( g_sAniso, Scroll( uv, g_vSmokeScroll.xy, g_vSmokeQuantize.x ) );
		float mask = g_tAltTranslucency.Sample( g_sAniso, Scroll( uv, g_vSmokeScroll.zw, g_vSmokeQuantize.y ) ).r;
		float4 tint = i.vVertexColor * i.vMeshTint;
		color.rgb *= SrgbGammaToLinear( tint.rgb ) * SrgbGammaToLinear( i.vMeshColor.rgb ) * g_flUnlitAdditiveScale;
		color.a = saturate( color.a * mask * tint.a * i.vMeshColor.a * g_flOpacityScale );
		if ( g_bFogEnabled )
		{
			float3 p = i.vPositionWithOffsetWs.xyz + g_vHighPrecisionLightingOffsetWs.xyz;
			color.a *= Fog::Transmittance( p, i.vPositionSs.xy );
		}
		return color;
	}
}
