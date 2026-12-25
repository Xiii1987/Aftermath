Shader "Hidden/Aftermath/Stylise/Terrain Grass Billboard"
{
    Properties
    {
        _MainTex("Vegetation", 2D) = "white" {}
        _WavingTint("Wind tint", Color) = (.7,.6,.5,0)
        _WaveAndDistance("Wind and distance", Vector) = (12,3.6,1,1)
        _Cutoff("Cutoff", Range(0,1)) = 0.5
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Geometry+200" "RenderType"="GrassBillBoard" "IgnoreProjector"="True" "DisableBatching"="True" "UniversalMaterialType"="SimpleLit" }
        Cull Off
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForwardOnly" }
            ZWrite On
            AlphaToMask On
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex WavingGrassBillboardVert
            #pragma fragment AMBillboardFrag
            #pragma multi_compile_instancing
            #define _ALPHATEST_ON 1
            // Use the installed URP vertex function, retaining camera-facing extrusion,
            // native wave animation, distance fade and per-detail tint.
            #include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/WavingGrassInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/WavingGrassPasses.hlsl"
            #define AM_URP_TEXTURES 1
            #include "StyliseCommon.hlsl"
            half4 AMBillboardFrag(GrassVertexOutput i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                SurfaceData surface;
                // URP's original alpha test and distance fade, before expensive grading.
                InitializeSimpleLitSurfaceData(i, surface);
                float3 world = i.posWSShininess.xyz;
                float3 rgb = AMVisibility(AMGrade(surface.albedo, float3(0,1,0), 0,
                    world, i.clipPos.xy, 0, AMCardNormal(world), 0), world);
                return half4(rgb, OutputAlpha(surface.alpha, false));
            }
            ENDHLSL
        }
        UsePass "Hidden/TerrainEngine/Details/UniversalPipeline/BillboardWavingDoublePass/DepthOnly"
        UsePass "Hidden/TerrainEngine/Details/UniversalPipeline/BillboardWavingDoublePass/DepthNormals"
    }
    Fallback Off
}
