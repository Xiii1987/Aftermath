Shader "Aftermath/Stylise/Shop lettering" {
 Properties { _MainTex("Font atlas",2D)="white"{} }
 SubShader {
 Tags { "Queue"="Transparent+1" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
 Pass {
 Tags { "LightMode"="UniversalForwardOnly" }
 Cull Off ZWrite Off Blend SrcAlpha OneMinusSrcAlpha
 HLSLPROGRAM
 #pragma target 3.5
 #pragma vertex vert
 #pragma fragment frag
 #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
 #define AM_URP_TEXTURES 1
 #include "../Stylise/StyliseCommon.hlsl"
 TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
 struct A { float4 p:POSITION; float2 uv:TEXCOORD0; float4 c:COLOR; };
 struct V { float4 p:SV_POSITION; float2 uv:TEXCOORD0; float4 c:COLOR; float3 w:TEXCOORD1; };
 V vert(A a){ V o; o.w=TransformObjectToWorld(a.p.xyz); o.p=TransformWorldToHClip(o.w); o.uv=a.uv;o.c=a.c;return o; }
 half4 frag(V i):SV_Target {
     float alpha=SAMPLE_TEXTURE2D(_MainTex,sampler_MainTex,i.uv).a*i.c.a;
     float3 n=normalize(cross(ddy(i.w),ddx(i.w)));
     return half4(AMGrade(i.c.rgb,n,0,i.w,i.p.xy,0,n,0),alpha);
 }
 ENDHLSL
 }
 }
}
