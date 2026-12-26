Shader "Hidden/Aftermath/Plot Diagnostics" {
    SubShader {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Overlay" "RenderType"="Opaque" }
        Pass {
            Cull Off ZWrite Off ZTest Always
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct Attributes { float4 p : POSITION; float4 directionSide : TEXCOORD0; };
            float4 vert(Attributes a) : SV_POSITION {
                float4 p=TransformObjectToHClip(a.p.xyz);
                float4 q=TransformObjectToHClip(a.p.xyz+a.directionSide.xyz);
                float2 axis=(q.xy/q.w-p.xy/p.w)*_ScreenParams.xy;
                float2 normal=float2(-axis.y,axis.x)*rsqrt(max(dot(axis,axis),1e-8));
                p.xy+=normal*(2.5/_ScreenParams.xy)*p.w*a.directionSide.w;
                return p;
            }
            half4 frag() : SV_Target { return half4(1,1,0,1); }
            ENDHLSL
        }
    }
}
