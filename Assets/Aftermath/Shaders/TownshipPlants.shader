Shader "Aftermath/Township Plants"
{
    Properties { _Wind ("Wind", Float) = 0 _MainTex ("Texture", 2D) = "white" {} _Color ("Tint", Color) = (1,1,1,1) }
    CGINCLUDE
    #include "UnityCG.cginc"
    #include "../Stylise/StyliseCommon.hlsl"
    sampler2D _MainTex;
    fixed4 _Color; float _Wind;
    float _AMStreamHide;
    #if defined(AM_PLANT_BUFFER)
        struct PlantInstance { float4 centreRank; float4 sizeRotation; };
        StructuredBuffer<PlantInstance> _AMPlants;
        float4 _AMFocusDensity, _AMLimits;
        float _AMFirst;
    #endif
    struct appdata
    {
        float4 vertex : POSITION;
        float2 uv : TEXCOORD0;
        fixed4 color : COLOR;
        #if defined(AM_PLANT_BUFFER)
            uint index : SV_InstanceID;
        #else
            UNITY_VERTEX_INPUT_INSTANCE_ID
        #endif
    };
    struct v2f
    {
        float4 pos : SV_POSITION;
        float2 uv : TEXCOORD0;
        fixed4 color : COLOR;
        float3 world : TEXCOORD1;
        float hide : TEXCOORD2;
    };
    v2f vert(appdata v)
    {
        v2f o;
        o.uv=v.uv;
        o.color=v.color*_Color;
        o.hide=_AM_StreamingFog>.5?_AMStreamHide:0;
        #if defined(AM_PLANT_BUFFER)
            PlantInstance plant=_AMPlants[(uint)_AMFirst+v.index];
            float3 centre=plant.centreRank.xyz;
            float rank=plant.centreRank.w;
            float density=_AMFocusDensity.w;
            float limit=lerp(_AMLimits.y,_AMLimits.x,saturate(rank/max(density,0.000001)));
            float3 delta=centre-_AMFocusDensity.xyz;
            float d2=dot(delta,delta);
            if(rank>=density || d2>=limit*limit)
            {
                // Collapse all four vertices outside the viewport before rasterization.
                o.pos=float4(2,2,0,1);
                o.world=centre;
                return o;
            }
            float remaining=min((limit-sqrt(d2))/max(0.01,min(limit*.1,3.0)),
                                (density-rank)/.025);
            o.hide=max(o.hide,1-saturate(remaining));
        #else
            UNITY_SETUP_INSTANCE_ID(v);
            float3 centre=mul(unity_ObjectToWorld,float4(0,0,0,1)).xyz;
        #endif
        v.vertex.x+=_Wind*v.uv.y*sin(_Time.y*2+centre.x*.7+centre.z*.4);
        #if defined(AM_PLANT_BUFFER)
            float2 card=v.vertex.xy*plant.sizeRotation.xy;
            float2 axis=plant.sizeRotation.zw;
            float2 ground=card.x*axis+card.y*float2(-axis.y,axis.x);
            float3 billboard=mul(float3(card,0),(float3x3)UNITY_MATRIX_V);
            o.world=centre+lerp(float3(ground.x,0,ground.y),billboard,_AMLimits.z);
            o.pos=UnityWorldToClipPos(o.world);
        #else
            o.pos=UnityObjectToClipPos(v.vertex);
            o.world=mul(unity_ObjectToWorld,v.vertex).xyz;
        #endif
        return o;
    }
    fixed4 frag(v2f i) : SV_Target
    {
        if(i.hide>0) clip(frac(52.9829189*frac(dot(floor(i.pos.xy),float2(.06711056,.00583715))))-i.hide);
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
            #pragma multi_compile_local _ AM_PLANT_BUFFER
            #pragma target 4.5 AM_PLANT_BUFFER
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
            #pragma multi_compile_local _ AM_PLANT_BUFFER
            #pragma target 4.5 AM_PLANT_BUFFER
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
            #pragma multi_compile_local _ AM_PLANT_BUFFER
            #pragma target 4.5 AM_PLANT_BUFFER
            #pragma multi_compile_instancing
            #pragma vertex vert
            #pragma fragment frag
            ENDCG
        }
    }
}
