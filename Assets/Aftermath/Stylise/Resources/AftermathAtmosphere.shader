Shader "Aftermath/Stylise/Atmosphere"
{
    Properties { _Mode("Mode",Float)=0 _Depth("Depth",Float)=0 }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            Cull Off ZWrite [_Depth] Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #define AM_URP_TEXTURES 1
            #include "../StyliseCommon.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float _Mode, _Depth;
            CBUFFER_END
            struct A { float3 pos:POSITION; float2 uv:TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 pos:SV_POSITION; float3 world:TEXCOORD0; float2 uv:TEXCOORD1; };
            V vert(A a)
            {
                UNITY_SETUP_INSTANCE_ID(a);
                V o;
                o.uv=a.uv;
                o.world=TransformObjectToWorld(a.pos);
                if(_Mode<.5)
                    o.world+=UNITY_MATRIX_V[0].xyz*(a.uv.x-.5)*lerp(_AM_LampShape.x,.34,a.uv.y);
                if(_Mode>1.5)
                {
                    o.world=TransformObjectToWorld(float3(0,0,0));
                    o.world.xz+=(a.uv-.5)*float2(1.05,.74)-_AM_LightDirection.xz*.13;
                    o.world.y-=.012;
                }
                o.pos=TransformWorldToHClip(o.world);
                return o;
            }
            half4 frag(V i):SV_Target
            {
                if(_Mode>1.5)
                {
                    float2 d=i.uv*2-1;
                    return half4(AMVisibility(float3(.015,.02,.035),i.world),_AM_Enabled*_AM_Actor*(1-smoothstep(.04,1,dot(d,d))));
                }
                float3 p=mul(_AM_ShadowWorldToGrid,float4(i.world,1)).xyz;
                float4 lamp=_AM_Lamp;
                if(_Mode>.5)
                {
                    float bulb=step(_AM_LampShape.x-.17,-p.z)*(1-step(_AM_LampShape.x-.055,-p.z));
                    return half4(AMVisibility(float3(.14,.16,.17)*_AM_Exposure+lamp.rgb*lamp.w*bulb,i.world),1);
                }
                float h=AMField(floor(p.xy)+.5).r*16;
                clip(-p.z-h);
                float fade=(1-smoothstep(.08,.5,abs(i.uv.x-.5)))*smoothstep(0,.68,i.uv.y);
                return half4(AMVisibility(lamp.rgb,i.world),saturate(fade*lamp.w*_AM_Shafts.z*_AM_Mist.x*2));
            }
            ENDHLSL
        }
    }
}
