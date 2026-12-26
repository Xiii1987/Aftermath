Shader "Hidden/Aftermath/Plot Debug Stages" {
    Properties { _Width("Width",Float)=0 _Dashes("Dashes",Float)=0 }
    SubShader {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Overlay" "RenderType"="Transparent" }
        Pass {
            Cull Off ZWrite Off ZTest Always
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float _Width,_Dashes;
            CBUFFER_END
            struct Attributes { float4 p : POSITION; float4 directionSide : TEXCOORD0; float2 dash : TEXCOORD1; half4 color : COLOR; };
            struct Varyings { float4 p : SV_POSITION; half4 color : COLOR; float distance : TEXCOORD0; };
            Varyings vert(Attributes a) {
                Varyings o;
                float4 p=TransformObjectToHClip(a.p.xyz);
                if(_Width>0) {
                    float4 q=TransformObjectToHClip(a.p.xyz+a.directionSide.xyz);
                    float2 axis=(q.xy/q.w-p.xy/p.w)*_ScreenParams.xy;
                    float2 normal=float2(-axis.y,axis.x)*rsqrt(max(dot(axis,axis),1e-8));
                    p.xy+=normal*(_Width/_ScreenParams.xy)*p.w*a.directionSide.w;
                }
                o.p=p;o.color=a.color;o.distance=a.dash.x;return o;
            }
            half4 frag(Varyings i) : SV_Target {
                if(_Dashes>0)clip(.62-frac(i.distance));
                return i.color;
            }
            ENDHLSL
        }
    }
}
