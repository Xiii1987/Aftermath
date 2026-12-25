Shader "Aftermath/Township Plants"
{
    Properties { _Wind ("Wind", Float) = 0 _MainTex ("Texture", 2D) = "white" {} _Color ("Tint", Color) = (1,1,1,1) }
    CGINCLUDE
    #include "UnityCG.cginc"
    #include "../Stylise/StyliseCommon.hlsl"
    sampler2D _MainTex;
    fixed4 _Color; float _Wind;
    struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; fixed4 color : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
    struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; fixed4 color : COLOR; float3 world : TEXCOORD1; };
    v2f vert(appdata v) { UNITY_SETUP_INSTANCE_ID(v);
        float3 centre=mul(unity_ObjectToWorld,float4(0,0,0,1)).xyz;
        v.vertex.x += _Wind*v.uv.y*sin(_Time.y*2+centre.x*.7+centre.z*.4);
        v2f o; o.pos=UnityObjectToClipPos(v.vertex); o.world=mul(unity_ObjectToWorld,v.vertex).xyz; o.uv=v.uv; o.color=v.color*_Color; return o; }
 float _AMStreamHide;
    fixed4 frag(v2f i) : SV_Target
    {
    if(_AMStreamHide>0) clip(frac(52.9829189*frac(dot(floor(i.pos.xy),float2(.06711056,.00583715))))-_AMStreamHide);
    float4 c = tex2D(_MainTex,i.uv)*i.color;
        clip(c.a-.035);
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
            #pragma multi_compile_instancing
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
            #pragma multi_compile_instancing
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
            #pragma multi_compile_instancing
            #pragma vertex vert
            #pragma fragment frag
            ENDCG
        }
    }
}
