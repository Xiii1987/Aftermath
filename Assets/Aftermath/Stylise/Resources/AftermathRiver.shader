Shader "Aftermath/Stylise/River"
{
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Cull Off ZWrite Off Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #define AM_URP_TEXTURES 1
            #include "../StyliseCommon.hlsl"
            float _AMStreamHide;
            struct Varyings { float4 pos:SV_POSITION; float3 world:TEXCOORD0; float across:TEXCOORD1; };
            Varyings vert(float3 p:POSITION,float2 uv:TEXCOORD0)
            {
                Varyings o;
                o.world=TransformObjectToWorld(p);
                o.pos=TransformWorldToHClip(o.world);
                o.across=uv.x;
                return o;
            }
            float4 frag(Varyings i):SV_Target
            {
                if(_AMStreamHide>0)clip(frac(52.9829189*frac(dot(floor(i.pos.xy),float2(.06711056,.00583715))))-_AMStreamHide);
                float2 p=i.world.xz;
                float time=_AM_VisualTime;
                float bank=min(i.across,1-i.across);
                float bend=sin(dot(p,float2(.78,.33))+time*.31);
                float ripple=sin(p.y*6.7+bend*2+time*.8)*cos(p.x*2.1-p.y*1.9+time*.46);
                float3 normal=normalize(float3(.045*bend,1,.085*ripple));
                float3 colour=lerp(float3(.135,.17,.102),float3(.055,.083,.057),smoothstep(0,.32,bank));
                colour*=1+.07*bend+.06*ripple;
                float3 h=normalize(GetWorldSpaceNormalizeViewDir(i.world)+_AM_LightDirection.xyz+float3(0,.001,0));
                colour+=.12*pow(saturate(dot(normal,h)),48)+.023*smoothstep(.77,1,ripple);
                float3 lit=AMGrade(colour,normal,.65,i.world,i.pos.xy,0,float3(0,1,0),0);
                return float4(AMVisibility(lit,i.world),smoothstep(0,.052,bank));
            }
            ENDHLSL
        }
    }
}
