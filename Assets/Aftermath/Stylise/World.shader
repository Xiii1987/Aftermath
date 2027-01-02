Shader "Aftermath/Stylise/World" {
 Properties {
 [NoScaleOffset] _LabMap("Metal / smoothness / AO",2D)="white"{}
 [HideInInspector] _LabValues("Lab constants",Vector)=(0,.25,1,1)
 [Toggle] _EmissionEnabled("Emission Enabled",Float)=0
 _EmissionIntensity("Emission intensity",Float)=1
 [HDR] _LabEmission("Emission",Color)=(0,0,0,1)
 [HideInInspector] _AMStreetDiffuser("Township diffuser",Float)=0
 [HideInInspector] _LabPreview("Preview",Vector)=(0,0,0,0)
 [HideInInspector] _LabLight("Preview light",Vector)=(0,0,0,0)
 [MainTexture] _BaseMap("Albedo",2D)="white"{}
 [MainColor] _BaseColor("Tint",Color)=(1,1,1,1)
 _BumpMap("Normal",2D)="bump"{}
 _BumpScale("Normal strength",Range(0,2))=1
 _ShadeWeight("Directional shading",Range(0,1))=1
 _Cutoff("Alpha cutoff",Range(0,1))=.5
 _Opacity("Opacity",Range(0,1))=1
 [HideInInspector] _AlphaClip("Alpha clip",Float)=0
 [Enum(UnityEngine.Rendering.CullMode)] _Cull("Cull",Float)=2
 [HideInInspector] _SrcBlend("Source blend",Float)=1
 [HideInInspector] _DstBlend("Destination blend",Float)=0
 [HideInInspector] _AMPlotMask("Plot hard mask",2D)="black"{}
 [HideInInspector] _AMPlotSize("Plot mask dimensions",Vector)=(0,0,0,0)
 [HideInInspector] _AMHidden("Visibility dissolve",Float)=0
 [HideInInspector] _AMTreeHide("Tree dissolve",Float)=0
 [HideInInspector] _AMCutawayKind("Cutaway category",Float)=0
 [HideInInspector] _ZWrite("Depth write",Float)=1
 }
 SubShader {
 Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
 Pass {
 Tags { "LightMode"="UniversalForwardOnly" }
 Cull [_Cull] Blend [_SrcBlend] [_DstBlend] ZWrite [_ZWrite]
 HLSLPROGRAM
 #pragma shader_feature_local_fragment _AM_LAB
 #pragma shader_feature_local_fragment _AM_PACKED
 #pragma target 4.5
 #pragma vertex vert
 #pragma fragment frag
 #pragma multi_compile_local_fragment _ _ALPHATEST_ON
 #pragma multi_compile_instancing
 #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
 #define AM_URP_TEXTURES 1
 TEXTURE2D(_AMPlotMask); SAMPLER(sampler_AMPlotMask);
 float4 _AMPlotSize;
 float AMPlotHard(float3 world){
    if(_AMPlotSize.x<=0)return 0;
    float2 uv=TransformWorldToObject(world).xy*_AMPlotSize.zw;
    if(any(uv<0)||any(uv>=1))return 0;
    return SAMPLE_TEXTURE2D_LOD(_AMPlotMask,sampler_AMPlotMask,uv,0).r;
 }
 #define AM_ROAD_SURFACE AMPlotHard(world)
 #include "StyliseCommon.hlsl"
 TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
 TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);
 TEXTURE2D(_LabMap); SAMPLER(sampler_LabMap);
 CBUFFER_START(UnityPerMaterial)
 float4 _LabValues, _LabEmission, _LabPreview, _LabLight;
 float _AMStreetDiffuser, _EmissionEnabled, _EmissionIntensity;
 float4 _BaseMap_ST, _BaseColor;
 float _BumpScale,_ShadeWeight,_Cutoff,_AlphaClip,_Cull,_SrcBlend,_DstBlend,_ZWrite,_Opacity;
 CBUFFER_END
 struct A { float4 positionOS:POSITION; float4 tint:COLOR; float3 normalOS:NORMAL; float4 tangentOS:TANGENT; float2 uv:TEXCOORD0; float2 cutawayMask:TEXCOORD1; UNITY_VERTEX_INPUT_INSTANCE_ID };
 struct V { float4 positionCS:SV_POSITION; float2 uv:TEXCOORD0; float3 n:TEXCOORD1; float4 t:TEXCOORD2; float3 world:TEXCOORD3; float cutawayMask:TEXCOORD4; float2 shellPlane:TEXCOORD5; half tileShade:TEXCOORD6; UNITY_VERTEX_OUTPUT_STEREO };
 V vert(A a) { V o=(V)0; UNITY_SETUP_INSTANCE_ID(a); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o); o.positionCS=TransformObjectToHClip(a.positionOS.xyz); o.tileShade=all(abs(a.tint.gba*255-float3(0,173,57))<0.5)?a.tint.r*(255.0/128.0):1; o.world=TransformObjectToWorld(a.positionOS.xyz); o.uv=TRANSFORM_TEX(a.uv,_BaseMap); o.cutawayMask=a.cutawayMask.x; o.shellPlane=float2(a.positionOS.z,abs(a.normalOS.z)); o.n=TransformObjectToWorldNormal(a.normalOS); o.t=float4(TransformObjectToWorldDir(a.tangentOS.xyz),a.tangentOS.w*GetOddNegativeScale()); return o; }
 float _AMHidden, _AMCutawayKind, _AMTreeHide;
 float4 _AMWallCut, _AMSelectedFocus;
 float AMCutaway(float3 p,float3 wallNormal) {
    // Ground shell and joinery (1), plus the combined upper storeys
    // and roof (3). The whole-building dissolve remains independent.
    if(_AMSelectedFocus.w<.5 || _AMWallCut.x<=0) return 0;
    if(abs(_AMCutawayKind-1)>.1 && abs(_AMCutawayKind-3)>.1) return 0;

    float3 toward=GetWorldSpaceNormalizeViewDir(p);
    float3 delta=p-_AMSelectedFocus.xyz;
    // Only upright faces need the wall-side test. Wall tops and bevels
    // share the roof's depth and radius checks. The fragment stage
    // separately protects ground floors in the same combined mesh.
    if(abs(wallNormal.y)<=.1) {
        // The view ray must cross this wall plane before reaching the actor.
        // Use the parallel view direction for orthographic cameras. Multiplying
        // signed sides makes the test invariant under mirrored wall normals.
        float2 planeNormal=wallNormal.xz;
        float cameraSide=dot(toward.xz,planeNormal);
        float actorSide=dot(-delta.xz,planeNormal);
        if(abs(cameraSide)<.0001 || actorSide*sign(cameraSide)>=-.001) return 0;
    }

    // Keep the existing finite cut and feathering on the camera side.
    if(dot(delta.xz,toward.xz)<=0) return 0;
    float depth=dot(delta,toward);
    if(depth<=0) return 0;
    float distanceToRay=length(delta-toward*depth);
    float radius=_AMWallCut.x;
    return 1-smoothstep(radius,radius+max(.01,_AMWallCut.y),distanceToRay);
 }
 float _AMStreamHide;
 float4 _AM_DiffuserEmission;
 half4 frag(V i):SV_Target {
    if(_AM_StreamingFog>.5&&_AMStreamHide>0) clip(frac(52.9829189*frac(dot(floor(i.positionCS.xy),float2(.06711056,.00583715))))-_AMStreamHide);
    // Existing bakes may have arbitrary UV2 data. Never let that data protect
 // vertical wall fragments from cutaway. Ground-floor surfaces stay visible
 // under both the projected cut and the timed dissolve.
 bool groundFloor=_AMCutawayKind>.5 && _AMCutawayKind<1.5 &&
     ((abs(i.shellPlane.x)<.08 && i.shellPlane.y>.9) ||
      (i.world.y<.08 && abs(normalize(i.n).y)>.9) ||
      (i.cutawayMask<-.5 && i.world.y<.12 && abs(normalize(i.n).y)>.9));
 float hidden=max(_AMTreeHide,groundFloor?0:max(_AMHidden,AMCutaway(i.world,normalize(i.n))));
 if(hidden>0)clip(frac(52.9829189*frac(dot(floor(i.positionCS.xy),float2(.06711056,.00583715))))-hidden);
 half4 c=SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,i.uv)*_BaseColor;
 c.rgb*=i.tileShade;
 #ifdef _ALPHATEST_ON
 clip(c.a-_Cutoff);
 #else
 if(_AlphaClip>.5)clip(c.a-_Cutoff);
 #endif
 float3 geom=normalize(i.n+float3(0,.000001,0)); float3 n=geom; float3 t=i.t.xyz;
 if(dot(t,t)>.01 && abs(i.t.w)>.01) { t=normalize(t-n*dot(t,n)); float3 b=cross(n,t)*i.t.w; float3 m=UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap,sampler_BumpMap,i.uv),_BumpScale); n=normalize(t*m.x+b*m.y+n*m.z); }
 float3 graded=AMGrade(c.rgb,n,_ShadeWeight,i.world,i.positionCS.xy,1-abs(dot(geom,GetWorldSpaceNormalizeViewDir(i.world))),geom,0);
 #ifdef _AM_LAB
 float3 props=_LabValues.xyz;
 #ifdef _AM_PACKED
 props=SAMPLE_TEXTURE2D(_LabMap,sampler_LabMap,i.uv).rgb;
 #endif
 float3 labDir=normalize(_AM_LightDirection.xyz+float3(0,.00001,0));
 float labPower=saturate(AMLuma(graded)*3);
 if(_LabPreview.x>.5){
     labDir=normalize(_LabLight.xyz);
     graded=c.rgb*_LabPreview.yzw*(.38+.62*saturate(dot(n,labDir)));
     labPower=_LabLight.w;
 }
 float3 halfDir=SafeNormalize(labDir+GetWorldSpaceNormalizeViewDir(i.world));
 float glint=pow(saturate(dot(n,halfDir)),lerp(6,72,props.g));
 graded=graded*props.b+labPower*glint*props.g*lerp(float3(.08,.08,.08),c.rgb,props.r);
 #endif
 graded+=c.rgb*_LabEmission.rgb*(_EmissionEnabled>.5?_EmissionIntensity:0);
 float3 result=_LabPreview.x>.5?graded:AMVisibility(graded,i.world);
 // Only the runtime copy of an explicitly assigned diffuser opts in.
 result+=_AMStreetDiffuser*_AM_DiffuserEmission.rgb*(_EmissionEnabled>.5?_EmissionIntensity:0);
 return half4(result,c.a*_Opacity); }
 ENDHLSL
 }
 }
 CustomEditor "Aftermath.Stylise.WorldShaderGUI"
}
