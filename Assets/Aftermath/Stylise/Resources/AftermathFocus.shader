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
        float4 _AMTexel, _AMOrigin, _AMRight, _AMUp, _AMRange, _AMOutputSize;
        StructuredBuffer<float4> _AMEyes;
        int _AMCount;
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
        half4 composite(Varyings i, bool blurred) {
            float2 uv=i.positionCS.xy*_AMOutputSize.zw;
            #if UNITY_UV_STARTS_AT_TOP
                uv.y=1-uv.y;
            #endif
            float2 p=_AMOrigin.xy+uv.x*_AMRight.xy+uv.y*_AMUp.xy;
            float seen=0;
            [loop] for(int k=0;k<_AMCount;k++){
                float2 delta=p-_AMEyes[k].xy;
                seen=max(seen,(1-smoothstep(_AMRange.x,_AMRange.y,length(delta)))*_AMEyes[k].z);
            }
            float fog=1-seen;
            half4 scene=sampleWorld(i.texcoord);
            half3 soft=scene.rgb;
            if(blurred)soft=SAMPLE_TEXTURE2D_X_LOD(_AMSoft,sampler_LinearClamp,i.texcoord,0).rgb;
            soft=lerp(soft,dot(soft,half3(.2126,.7152,.0722)).xxx,_AMRange.z);
            scene.rgb=lerp(scene.rgb,soft,fog);
            if(_AMRange.w>0) scene.rgb=lerp(scene.rgb,lerp(float3(0,.65,.3),float3(.8,.15,.03),fog),.4);
            return scene;
        }
        half4 compose(Varyings i):SV_Target { return composite(i,true); }
        half4 desaturate(Varyings i):SV_Target { return composite(i,false); }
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
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment desaturate
            ENDHLSL
        }
    }
}
