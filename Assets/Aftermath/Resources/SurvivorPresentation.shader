Shader "Aftermath/Survivor Presentation"
{
    Properties
    {
        _MainTex("Font atlas",2D)="white"{}
        _Font("Font alpha",Float)=0
        _LabelOpacity("Label opacity",Float)=1
        _AnchorWS("Occlusion anchor",Vector)=(0,0,0,0)
    }
    SubShader
    {
        Tags{"RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent"}
        Cull Off ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            Tags{"LightMode"="UniversalForward"}
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
            float4 _AnchorWS;
            float _Font;
            float _LabelOpacity;
            CBUFFER_END
            struct Attributes { float4 positionOS:POSITION; float4 color:COLOR; float2 uv:TEXCOORD0; };
            struct Varyings { float4 positionCS:SV_POSITION; float4 color:COLOR; float2 uv:TEXCOORD0; };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionCS=TransformObjectToHClip(v.positionOS.xyz);
                o.uv=v.uv;o.color=v.color;return o;
            }
            float4 Frag(Varyings i):SV_Target
            {
                if(_AnchorWS.w>.5)
                {
                    float4 anchorClip=TransformWorldToHClip(_AnchorWS.xyz);
                    float4 screen=ComputeScreenPos(anchorClip);
                    float2 uv=screen.xy/screen.w;
                    if(any(uv<0)||any(uv>1))discard;
                    float raw=SampleSceneDepth(uv);
                    float sceneEye=LinearEyeDepth(raw,_ZBufferParams);
                    if(unity_OrthoParams.w>.5)
                    {
                        #if UNITY_REVERSED_Z
                        raw=1-raw;
                        #endif
                        sceneEye=lerp(_ProjectionParams.y,_ProjectionParams.z,raw);
                    }
                    float anchorEye=-TransformWorldToView(_AnchorWS.xyz).z;
                    // Test the head, not the raised label: an opaque roof/wall
                    // covering the survivor must also cover their overhead name.
                    clip(sceneEye-anchorEye+.06);
                }
                float4 color=i.color;
                color.a*=_LabelOpacity;
                if(_Font>.5)color.a*=SAMPLE_TEXTURE2D(_MainTex,sampler_MainTex,i.uv).a;
                return color;
            }
            ENDHLSL
        }
    }
}
