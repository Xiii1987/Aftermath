Shader "Aftermath/Stylise/Terrain"
{
    Properties
    {
        [HideInInspector] _Control("Control", 2D) = "red" {}
        [HideInInspector] _Splat0("Layer 0", 2D) = "grey" {}
        [HideInInspector] _Splat1("Layer 1", 2D) = "grey" {}
        [HideInInspector] _Splat2("Layer 2", 2D) = "grey" {}
        [HideInInspector] _Splat3("Layer 3", 2D) = "grey" {}
        [HideInInspector] _Normal0("Normal 0", 2D) = "bump" {}
        [HideInInspector] _Normal1("Normal 1", 2D) = "bump" {}
        [HideInInspector] _Normal2("Normal 2", 2D) = "bump" {}
        [HideInInspector] _Normal3("Normal 3", 2D) = "bump" {}
        [HideInInspector] _Mask0("Mask 0", 2D) = "grey" {}
        [HideInInspector] _Mask1("Mask 1", 2D) = "grey" {}
        [HideInInspector] _Mask2("Mask 2", 2D) = "grey" {}
        [HideInInspector] _Mask3("Mask 3", 2D) = "grey" {}
        [HideInInspector] _Metallic0("Metallic 0", Range(0, 1)) = 0
        [HideInInspector] _Metallic1("Metallic 1", Range(0, 1)) = 0
        [HideInInspector] _Metallic2("Metallic 2", Range(0, 1)) = 0
        [HideInInspector] _Metallic3("Metallic 3", Range(0, 1)) = 0
        [HideInInspector] _Smoothness0("Smoothness 0", Range(0, 1)) = 0.5
        [HideInInspector] _Smoothness1("Smoothness 1", Range(0, 1)) = 0.5
        [HideInInspector] _Smoothness2("Smoothness 2", Range(0, 1)) = 0.5
        [HideInInspector] _Smoothness3("Smoothness 3", Range(0, 1)) = 0.5
        [HideInInspector] _MainTex("Basemap", 2D) = "grey" {}
        [HideInInspector] _MetallicTex("Basemap metallic", 2D) = "black" {}
        [HideInInspector] _BaseColor("Base Color", Color) = (1,1,1,1)
        [HideInInspector] _TerrainHolesTexture("Terrain holes", 2D) = "white" {}
        [HideInInspector] _EnableHeightBlend("Height blend", Float) = 0
        [HideInInspector] _HeightTransition("Height transition", Float) = 0
        [HideInInspector][PerRendererData] _NumLayersCount("Layer count", Float) = 1
        [HideInInspector] _EnableInstancedPerPixelNormal("Per-pixel normal", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry-100" "TerrainCompatible"="True" "UniversalMaterialType"="Lit" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForwardOnly" }
            ZWrite On
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex AMTerrainVert
            #pragma fragment AMTerrainFrag
            #pragma multi_compile_instancing
            #pragma instancing_options assumeuniformscaling nomatrices nolightprobe nolightmap
            #pragma multi_compile_fragment _ _ALPHATEST_ON
            #include "TerrainLightingPass.hlsl"
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Terrain/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Terrain/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Terrain/Lit/DepthNormals"
        UsePass "Universal Render Pipeline/Terrain/Lit/SceneSelectionPass"
        UsePass "Hidden/Nature/Terrain/Utilities/PICKING"
    }
    Dependency "AddPassShader" = "Hidden/Aftermath/Stylise/Terrain Add"
    Dependency "BaseMapShader" = "Hidden/Aftermath/Stylise/Terrain Base"
    Dependency "BaseMapGenShader" = "Hidden/Universal Render Pipeline/Terrain/Lit (Basemap Gen)"
    Fallback Off
}
