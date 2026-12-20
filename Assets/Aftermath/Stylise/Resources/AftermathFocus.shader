Shader "Hidden/Aftermath/Focus"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off
        HLSLINCLUDE
        #pragma target 4.5
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
        TEXTURE2D_X(_AMSoft);
        TEXTURE2D(_AM_VisibilityMask);
        float4 _AMTexel, _AMOutputSize, _AM_VisibilityGrid, _AM_VisibilitySettings;
        float4x4 _AMInvViewProjection;
        float _AMSpread;
        half4 sampleWorld(float2 uv){
            return SAMPLE_TEXTURE2D_X_LOD(_BlitTexture,sampler_LinearClamp,uv,0);
        }
        half4 reduce(Varyings i):SV_Target {
            float2 d=_AMTexel.xy;
            float2 e=d*float2(1,-1);
            return .25*(sampleWorld(i.texcoord+d)+sampleWorld(i.texcoord-d)
                +sampleWorld(i.texcoord+e)+sampleWorld(i.texcoord-e));
        }
        half4 gaussian(float2 uv,float2 axis){
            float2 d=axis*_AMTexel.zw*_AMSpread;
            return .227027*sampleWorld(uv)
                +.316216*(sampleWorld(uv+d*1.384615)+sampleWorld(uv-d*1.384615))
                +.070270*(sampleWorld(uv+d*3.230769)+sampleWorld(uv-d*3.230769));
        }
        half4 horizontal(Varyings i):SV_Target { return gaussian(i.texcoord,float2(1,0)); }
        half4 vertical(Varyings i):SV_Target { return gaussian(i.texcoord,float2(0,1)); }
        half4 compose(Varyings i):SV_Target {
            // The optional blur is sampled on the ground plane in world space.
            float2 uv=i.positionCS.xy*_AMOutputSize.zw;
            #if UNITY_REVERSED_Z
                float nearDepth=1,farDepth=0;
            #else
                float nearDepth=UNITY_NEAR_CLIP_VALUE,farDepth=1;
            #endif
            float3 a=ComputeWorldSpacePosition(uv,nearDepth,_AMInvViewProjection);
            float3 b=ComputeWorldSpacePosition(uv,farDepth,_AMInvViewProjection);
            float3 ray=b-a;
            half4 scene=sampleWorld(i.texcoord);
            if(abs(ray.y)<.00001)return scene;
            float2 maskUV=(a-ray*(a.y/ray.y)).xz*_AM_VisibilityGrid.xy;
            float seen=0;
            if(all(maskUV>=0)&&all(maskUV<=1))
                seen=SAMPLE_TEXTURE2D_LOD(_AM_VisibilityMask,sampler_LinearClamp,maskUV,0).r;
            half3 soft=SAMPLE_TEXTURE2D_X_LOD(_AMSoft,sampler_LinearClamp,i.texcoord,0).rgb;
            soft=lerp(soft,dot(soft,half3(.2126,.7152,.0722)).xxx,(1-seen)*_AM_VisibilitySettings.y);
            scene.rgb=lerp(scene.rgb,soft,1-seen);
            return scene;
        }
        ENDHLSL
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment reduce
            ENDHLSL
        }
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment horizontal
            ENDHLSL
        }
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment vertical
            ENDHLSL
        }
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment compose
            ENDHLSL
        }
    }
}
