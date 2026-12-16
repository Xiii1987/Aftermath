#ifndef AFTERMATH_STYLISE_INCLUDED
#define AFTERMATH_STYLISE_INCLUDED
float4 _AM_ShadowTint, _AM_GlobalTint;
float4 _AM_LightDirection;
float _AM_Enabled, _AM_Ambient, _AM_Contrast, _AM_Saturation, _AM_Bands;
float3 AMGrade(float3 c, float3 n, float weight) {
 float enabled = saturate(_AM_Enabled);
 float3 dir = normalize(_AM_LightDirection.xyz + float3(0,0.00001,0));
 float light = saturate(dot(normalize(n),dir)*0.5+0.5);
 float bands = max(2,_AM_Bands);
 light = floor(light*(bands-1)+0.5)/(bands-1);
 float3 shade = lerp(_AM_ShadowTint.rgb,1,lerp(saturate(_AM_Ambient),1,light));
 float3 graded = c * lerp(1,shade,weight);
 graded = lerp(dot(graded,float3(.2126,.7152,.0722)).xxx,graded,_AM_Saturation);
 graded = max(0,(graded-.5)*_AM_Contrast+.5)*_AM_GlobalTint.rgb;
 return lerp(c,graded,enabled);
}
#endif
