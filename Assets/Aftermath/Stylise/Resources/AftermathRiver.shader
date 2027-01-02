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
            // Same expanding local ring as road rain, with jittered centres and
            // staggered starts. Keep the entire ring inside its cell.
            float Impact(float2 grid,float rain)
            {
                float2 id=floor(grid);
                float phase=frac(_AM_VisualTime*1.75+AMHash(id));
                float2 centre=.32+.36*float2(AMHash(id+17),AMHash(id-9));
                float d=abs(length(frac(grid)-centre)-phase*.27);
                float active=smoothstep(0,.12,rain-AMHash(id+43)*.86);
                return active*(1-smoothstep(.006,.038,d))*smoothstep(0,.12,phase)*(1-phase);
            }
            float4 frag(Varyings i):SV_Target
            {
                if(_AM_StreamingFog>.5&&_AMStreamHide>0)clip(frac(52.9829189*frac(dot(floor(i.pos.xy),float2(.06711056,.00583715))))-_AMStreamHide);
                float2 p=i.world.xz;
                float time=_AM_VisualTime;
                float bank=min(i.across,1-i.across);
                float2 q=float2(.8*p.x-.6*p.y,.6*p.x+.8*p.y);
                float bend=AMNoise(p*.24+time*.017)*2-1;
                float activity=smoothstep(.28,.72,AMNoise(q*.098-time*.012));
                float coarse=AMNoise(q*float2(.58,2.1)+float2(time*.08,bend));
                float fine=AMNoise(p*float2(1.6,4.3)+float2(coarse,bend-time*.17));
                float ripple=(coarse+fine-1)*lerp(.22,1.5,activity);
                float3 normal=normalize(float3(.045*bend,1,.085*ripple));
                float3 colour=lerp(float3(.135,.17,.102),float3(.055,.083,.057),smoothstep(0,.32,bank));
                colour*=1+.07*bend+.06*ripple;
                float3 h=normalize(GetWorldSpaceNormalizeViewDir(i.world)+_AM_LightDirection.xyz+float3(0,.001,0));
                colour+=.12*pow(saturate(dot(normal,h)),48)+.023*smoothstep(.77,1,ripple);
                float rain=saturate(_AM_Weather.w);
                if(rain>.001)
                    colour+=.14*rain*(Impact(q*1.35,rain)+Impact(p*1.61+7.3,rain));
                // Terrain weight zero excludes the ground puddle mask.
                float3 lit=AMGrade(colour,normal,.65,i.world,i.pos.xy,0,float3(0,1,0),0);
                return float4(AMVisibility(lit,i.world),smoothstep(0,.052,bank));
            }
            ENDHLSL
        }
    }
}
