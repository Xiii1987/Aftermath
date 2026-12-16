#ifndef AFTERMATH_STYLISE_INCLUDED
#define AFTERMATH_STYLISE_INCLUDED

float4 _AM_ShadowTint, _AM_GlobalTint, _AM_LightDirection;
float _AM_Enabled, _AM_Ambient, _AM_Contrast, _AM_Saturation, _AM_Bands, _AM_Exposure;
float4 _AM_Art, _AM_Print, _AM_Weather, _AM_ShadowSettings;
float _AM_WetDarkening, _AM_VisualTime, _AM_ShadowReady, _AM_ShadowGridSize;
float4x4 _AM_ShadowWorldToGrid;
#ifdef AM_URP_TEXTURES
TEXTURE2D(_AM_ShadowField);
SAMPLER(sampler_AM_ShadowField);
#else
sampler2D _AM_ShadowField;
#endif

float AMLuma(float3 c) { return dot(c,float3(.2126,.7152,.0722)); }
float AMHash(float2 p)
{
    return frac(sin(dot(p,float2(127.1,311.7)))*43758.5453);
}
float AMNoise(float2 p)
{
    float2 i=floor(p), f=frac(p);
    f=f*f*(3-2*f);
    return lerp(lerp(AMHash(i),AMHash(i+float2(1,0)),f.x),
                lerp(AMHash(i+float2(0,1)),AMHash(i+1),f.x),f.y);
}
float2 AMField(float2 p)
{
    float size=max(1,_AM_ShadowGridSize);
    if(any(p<0)||any(p>=size)) return float2(0,1);
    #ifdef AM_URP_TEXTURES
    return SAMPLE_TEXTURE2D_LOD(_AM_ShadowField,sampler_AM_ShadowField,p/size,0).rg;
    #else
    return tex2Dlod(_AM_ShadowField,float4(p/size,0,0)).rg;
    #endif
}
float AMFakeShadow(float3 worldPos)
{
    if(_AM_ShadowReady<.5 || max(_AM_ShadowSettings.x,_AM_ShadowSettings.y)<.001) return 0;
    float3 p=mul(_AM_ShadowWorldToGrid,float4(worldPos,1)).xyz;
    float height=max(0,-p.z);
    if(any(p.xy<0)||any(p.xy>=_AM_ShadowGridSize)) return 0;
    // Don't paint an exterior shadow across the interior of its own caster.
    float ownHeight=AMField(floor(p.xy)+.5).r*16;
    if(ownHeight>.1 && height<ownHeight-.25) return 0;
    float distance=max(0,AMField(p.xy).g*4-.45);
    float contact=(1-smoothstep(0,max(.01,_AM_ShadowSettings.w),distance))
        * (1-smoothstep(0,1.4,height))*_AM_ShadowSettings.y;
    if(_AM_ShadowSettings.x<.001) return contact;
    float3 light=mul((float3x3)_AM_ShadowWorldToGrid,_AM_LightDirection.xyz);
    float horizontal=length(light.xy);
    if(horizontal<.001 || -light.z<=0) return contact;
    float2 ray=light.xy/horizontal;
    float slope=max(.02,-light.z/horizontal);
    float reach=min(_AM_ShadowSettings.z,max(0,(16-height)/slope));
    float occlusion=0;
    // Uniform bounded taps, no light objects, render textures or physics queries.
    // Small step near the caster, then stretch to the user-selected distance.
    [unroll] for(int j=0;j<8;j++)
    {
        float u=(j+1)/8.0;
        float d=reach*u*u;
        float blocker=AMField(p.xy+ray*d).r*16;
        float hit=smoothstep(.08,.65,blocker-height-d*slope);
        occlusion=max(occlusion,hit);
    }
    return saturate(max(contact,occlusion*_AM_ShadowSettings.x));
}

float3 AMGrade(float3 c,float3 n,float weight,float3 worldPos,float2 pixel,float rim)
{
    if(_AM_Enabled<.5) return c;
    float3 dir=normalize(_AM_LightDirection.xyz+float3(0,.00001,0));
    float light=saturate(dot(normalize(n),dir)*.5+.5);
    float bands=max(2,_AM_Bands);
    light=floor(light*(bands-1)+.5)/(bands-1);
    float3 shade=lerp(_AM_ShadowTint.rgb,1,lerp(saturate(_AM_Ambient),1,light));
    float3 graded=c*lerp(1,shade,weight);
    graded=lerp(AMLuma(graded).xxx,graded,_AM_Saturation);
    graded=max(0,(graded-.5)*_AM_Contrast+.5);

    float levels=max(2,_AM_Art.x)-1;
    float lum=AMLuma(graded);
    float quant=floor(saturate(lum)*levels+.5)/levels;
    float3 poster=graded*(quant/max(lum,.001));
    graded=lerp(graded,poster,_AM_Art.y);
    // Texture detail ink, not a full screen-space silhouette outline.
    float edge=0;
    if(_AM_Art.z>.001) edge=smoothstep(.035,.18,fwidth(AMLuma(c)));
    float rimMask=smoothstep(.55,.94,rim);
    graded*=1-saturate(max(edge*_AM_Art.z,rimMask*_AM_Art.w))*.72;

    if(_AM_Print.x>.001)
    {
        float2 dotCell=frac(pixel/5.0)-.5;
        float radius=lerp(.08,.43,1-saturate(lum));
        float dotMask=1-smoothstep(radius-.09,radius+.02,length(dotCell));
        graded*=1-dotMask*_AM_Print.x*.55;
    }
    if(_AM_Print.y>.001)
        graded*=1+(AMHash(floor(pixel))-.5)*_AM_Print.y;

    graded*=1-AMFakeShadow(worldPos);
    if(_AM_Weather.x>.001)
    {
        float2 uv=(worldPos.xz+float2(1,.6)*_AM_VisualTime*_AM_Weather.z)/max(1,_AM_Weather.y);
        float cloud=.7*AMNoise(uv)+.3*AMNoise(uv*2.1);
        graded*=1-smoothstep(.38,.68,cloud)*_AM_Weather.x;
    }
    if(_AM_Weather.w>.001)
    {
        graded*=1-_AM_Weather.w*_AM_WetDarkening;
        // Procedural stylised streaks, screen anchored and limited to rendered artwork.
        float2 r=float2(pixel.x+pixel.y*.24,pixel.y+_AM_VisualTime*420);
        float2 cell=floor(r/float2(22,75));
        float2 f=frac(r/float2(22,75));
        float streak=(1-smoothstep(.025,.065,abs(f.x-AMHash(cell))))*
            smoothstep(.05,.18,f.y)*(1-smoothstep(.43,.65,f.y));
        streak*=step(.48,AMHash(cell+19))*_AM_Weather.w;
        graded=lerp(graded,float3(.56,.67,.79),streak*.42);
    }
    return graded*_AM_GlobalTint.rgb*max(0,_AM_Exposure);
}
#endif
