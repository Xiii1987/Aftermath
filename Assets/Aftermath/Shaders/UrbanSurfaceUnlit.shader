Shader "Aftermath/Urban Surface Unlit"
{
    Properties { _MainTex ("Texture", 2D) = "white" {} _Color ("Tint", Color) = (1,1,1,1) }
    CGINCLUDE
    #include "UnityCG.cginc"
    float _AMRoadSurface;
    #define AM_ROAD_SURFACE _AMRoadSurface
    #include "../Stylise/StyliseCommon.hlsl"
    sampler2D _MainTex;
    fixed4 _Color;
    struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; fixed4 color : COLOR; };
    struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; fixed4 color : COLOR; float3 world : TEXCOORD1; };
    v2f vert(appdata v) { v2f o; o.pos=UnityObjectToClipPos(v.vertex); o.world=mul(unity_ObjectToWorld,v.vertex).xyz; o.uv=v.uv; o.color=v.color*_Color; return o; }
 float _AMStreamHide;
    fixed4 frag(v2f i) : SV_Target
    {
    if(_AM_StreamingFog>.5&&_AMStreamHide>0) clip(frac(52.9829189*frac(dot(floor(i.pos.xy),float2(.06711056,.00583715))))-_AMStreamHide);
    float4 c = tex2D(_MainTex,i.uv)*i.color;
        // Generated surfaces have no reliable normals; preserve their authored shading.
        return float4(AMVisibility(AMGrade(c.rgb,float3(0,1,0),0,i.world,i.pos.xy,0,AMCardNormal(i.world),1),i.world),c.a);
    }
    ENDCG
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Cull Off ZWrite Off Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            Name "URP2D"
            Tags { "LightMode"="Universal2D" }
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            ENDCG
        }
        Pass
        {
            Name "URPForward"
            Tags { "LightMode"="UniversalForward" }
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            ENDCG
        }
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        Cull Off ZWrite Off Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            ENDCG
        }
    }
}
