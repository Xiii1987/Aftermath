#ifndef AFTERMATH_TERRAIN_LIGHTING_PASS
#define AFTERMATH_TERRAIN_LIGHTING_PASS

// Keep the native Terrain patch vertex/heightmap instancing contract.
#include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitInput.hlsl"
#define AM_URP_TEXTURES 1
#include "StyliseCommon.hlsl"

struct AMTerrainAttributes
{
    float4 positionOS : POSITION;
    float3 normalOS : NORMAL;
    float2 uv : TEXCOORD0;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};
struct AMTerrainVaryings
{
    float4 positionCS : SV_POSITION;
    float2 uv : TEXCOORD0;
    float3 world : TEXCOORD1;
    float3 normal : TEXCOORD2;
    UNITY_VERTEX_OUTPUT_STEREO
};
AMTerrainVaryings AMTerrainVert(AMTerrainAttributes v)
{
    AMTerrainVaryings o = (AMTerrainVaryings)0;
    UNITY_SETUP_INSTANCE_ID(v);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
#if defined(UNITY_INSTANCING_ENABLED)
    TerrainInstancing(v.positionOS, v.normalOS, v.uv);
#endif
    o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
    o.world = TransformObjectToWorld(v.positionOS.xyz);
    o.normal = TransformObjectToWorldNormal(v.normalOS);
    o.uv = v.uv;
    return o;
}
half4 AMTerrainFrag(AMTerrainVaryings i) : SV_Target
{
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
#ifdef _ALPHATEST_ON
    ClipHoles(i.uv);
#endif
    float weight = 1;
    float3 albedo;
#ifdef AM_TERRAIN_BASE
    // Native basemap generation bakes only layer artwork, never live lighting.
    albedo = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv).rgb;
#else
    // Match Terrain's texel-centred control map addressing.
    float2 controlUV = (i.uv * (_Control_TexelSize.zw - 1) + .5) * _Control_TexelSize.xy;
    float4 control = SAMPLE_TEXTURE2D(_Control, sampler_Control, controlUV);
    weight = dot(control, float4(1,1,1,1));
#if defined(AM_TERRAIN_ADD)
    // Avoid evaluating the atmosphere on every unused layer group.
    clip(weight - .0001);
#endif
    float3 sum = 0;
    sum += SAMPLE_TEXTURE2D(_Splat0, sampler_Splat0, i.uv * _Splat0_ST.xy + _Splat0_ST.zw).rgb * control.r * _DiffuseRemapScale0.rgb;
    sum += SAMPLE_TEXTURE2D(_Splat1, sampler_Splat0, i.uv * _Splat1_ST.xy + _Splat1_ST.zw).rgb * control.g * _DiffuseRemapScale1.rgb;
    sum += SAMPLE_TEXTURE2D(_Splat2, sampler_Splat0, i.uv * _Splat2_ST.xy + _Splat2_ST.zw).rgb * control.b * _DiffuseRemapScale2.rgb;
    sum += SAMPLE_TEXTURE2D(_Splat3, sampler_Splat0, i.uv * _Splat3_ST.xy + _Splat3_ST.zw).rgb * control.a * _DiffuseRemapScale3.rgb;
    albedo = sum / max(weight, .0001);
#endif
    float3 normal = normalize(i.normal);
    // Same unlit artwork grading as the existing world ground sprites.
    float3 rgb = AMVisibility(AMGrade(albedo, normal, 0, i.world, i.positionCS.xy, 0, normal, 1), i.world);
    // Additional groups use additive blending with their total control weight.
    // This is exact for the current grass-only map; mixed groups grade independently.
    return half4(rgb * weight, 1);
}
#endif
