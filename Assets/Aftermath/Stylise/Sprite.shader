Shader "Aftermath/Stylise/Sprite" {
 Properties { [PerRendererData] _MainTex("Sprite",2D)="white"{} _Color("Tint",Color)=(1,1,1,1) [HideInInspector] _RendererColor("Renderer Color",Color)=(1,1,1,1) [HideInInspector] _Flip("Flip",Vector)=(1,1,1,1) }
 SubShader {
 Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" "CanUseSpriteAtlas"="True" }
 Pass {
 Tags { "LightMode"="UniversalForward" }
 Cull Off ZWrite Off Blend SrcAlpha OneMinusSrcAlpha
 HLSLPROGRAM
 #pragma target 3.5
 #pragma vertex vert
 #pragma fragment frag
 #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
 #define AM_URP_TEXTURES 1
 #include "StyliseCommon.hlsl"
 TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
 CBUFFER_START(UnityPerMaterial)
 float4 _Color;
 CBUFFER_END
 float4 _RendererColor, _Flip;
 struct A { float4 p:POSITION; float2 uv:TEXCOORD0; float4 color:COLOR; };
 struct V { float4 p:SV_POSITION; float2 uv:TEXCOORD0; float4 color:COLOR; float3 world:TEXCOORD1; };
 V vert(A a) { V o; a.p.xy *= _Flip.xy; o.p=TransformObjectToHClip(a.p.xyz); o.world=TransformObjectToWorld(a.p.xyz); o.uv=a.uv; o.color=a.color*_Color*_RendererColor; return o; }
 float _AMHidden;
 float _AMStreamHide;
 half4 frag(V i):SV_Target {
    if(_AM_StreamingFog>.5&&_AMStreamHide>0) clip(frac(52.9829189*frac(dot(floor(i.p.xy),float2(.06711056,.00583715))))-_AMStreamHide);
    half4 c=SAMPLE_TEXTURE2D(_MainTex,sampler_MainTex,i.uv)*i.color; return half4(AMVisibility(AMGrade(c.rgb,float3(0,1,0),0,i.world,i.p.xy,0,AMCardNormal(i.world),1),i.world),c.a*(1-_AMHidden)); }
 ENDHLSL
 }
 }
}
