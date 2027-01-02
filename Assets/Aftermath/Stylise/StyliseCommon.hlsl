#ifndef AFTERMATH_STYLISE_INCLUDED
#define AFTERMATH_STYLISE_INCLUDED

float4 _AM_ShadowTint, _AM_GlobalTint, _AM_LightDirection;
float _AM_Enabled, _AM_Ambient, _AM_Contrast, _AM_Saturation, _AM_Bands, _AM_Exposure;
float4 _AM_Art, _AM_Print, _AM_Weather, _AM_ShadowSettings;
float _AM_VisualTime, _AM_ShadowReady, _AM_ShadowGridSize;
float4x4 _AM_ShadowWorldToGrid;
#ifdef AM_URP_TEXTURES
TEXTURE2D(_AM_ShadowField);
SAMPLER(sampler_AM_ShadowField);
#else
sampler2D _AM_ShadowField;
#endif

float AMLuma(float3 c) { return dot(c,float3(.2126,.7152,.0722)); }

// Observer coverage is a simulation-space texture, not a camera-space effect.
// x = enabled, y = desaturation, z = debug, w is unused.
float4 _AM_VisibilitySettings;
float4 _AM_VisibilityGrid;
#ifdef AM_URP_TEXTURES
TEXTURE2D(_AM_VisibilityMask);
SAMPLER(sampler_AM_VisibilityMask);
#else
sampler2D _AM_VisibilityMask;
#endif
float3 AMObserver(float3 c,float3 worldPos)
{
    if(_AM_VisibilitySettings.x<.5) return c;
    float2 uv=worldPos.xz*_AM_VisibilityGrid.xy;
    float seen=0;
    if(all(uv>=0)&&all(uv<=1))
    {
        #ifdef AM_URP_TEXTURES
        seen=SAMPLE_TEXTURE2D_LOD(_AM_VisibilityMask,sampler_AM_VisibilityMask,uv,0).r;
        #else
        seen=tex2Dlod(_AM_VisibilityMask,float4(uv,0,0)).r;
        #endif
    }
    c=lerp(c,AMLuma(c).xxx,(1-seen)*_AM_VisibilitySettings.y);
    if(_AM_VisibilitySettings.z>.5)
        c=lerp(c,lerp(float3(.8,.15,.03),float3(0,.65,.3),seen),.4);
    return c;
}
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
float4 _AM_Mist, _AM_MistColour, _AM_Shafts, _AM_Cloud, _AM_Cover;
float _AM_MistVariation;
float4 _AM_Lamp, _AM_LampShape;
float _AM_Alley, _AM_Actor;
#ifdef AM_URP_TEXTURES
TEXTURE2D(_AM_Surfaces);
TEXTURE2D(_AM_Lights);
#define AM_READ(tex,uv) SAMPLE_TEXTURE2D_LOD(tex,sampler_AM_ShadowField,uv,0)
#else
sampler2D _AM_Surfaces, _AM_Lights;
#define AM_READ(tex,uv) tex2Dlod(tex,float4(uv,0,0))
#endif

// Stream coverage is independent of both survivor sight and the weather clock.
float _AM_TownScale;
float _AM_StreamingFog;
// Stable owner = baked chunk index + 1. Zero is unowned artwork.
float _AMChunkOwner, _AM_ChunkAcross;
#ifdef AM_URP_TEXTURES
TEXTURE2D(_AM_Reveal);
TEXTURE2D(_AM_Sodium);
TEXTURE2D(_AM_ChunkVisibility);
SAMPLER(sampler_AM_ChunkVisibility);
SAMPLER(sampler_AM_Reveal);
SAMPLER(sampler_AM_Sodium);
#define AM_STREAM(tex,samp,uv) SAMPLE_TEXTURE2D_LOD(tex,samp,uv,0)
#else
sampler2D _AM_Reveal, _AM_Sodium, _AM_ChunkVisibility;
#define AM_STREAM(tex,samp,uv) tex2Dlod(tex,float4(uv,0,0))
#endif

float AMChunkHide()
{
    if(_AMChunkOwner<.5 || _AM_ChunkAcross<1) return 0;
    float id=floor(_AMChunkOwner+.5)-1;
    float y=floor(id/_AM_ChunkAcross);
    float2 uv=(float2(id-y*_AM_ChunkAcross,y)+.5)/_AM_ChunkAcross;
    float2 state=AM_STREAM(_AM_ChunkVisibility,sampler_AM_ChunkVisibility,uv).rg;
    // Warm/cold residency is hidden even in debug; pending/active fade
    // is bypassed when Streaming Fog is off.
    return state.g>.5?1:(_AM_StreamingFog>.5?state.r:0);
}

float3 AMVisibility(float3 c,float3 worldPos)
{
    c=AMObserver(c,worldPos);
    if(_AM_StreamingFog<.5||_AM_TownScale<=0) return c;
    float2 uv=worldPos.xz*_AM_TownScale;
    if(any(uv<0)||any(uv>1)) return c;
    float2 streamed=AM_STREAM(_AM_Reveal,sampler_AM_Reveal,uv).rg;
    float cover=1-streamed.r;
    c=lerp(AMLuma(c).xxx,c,streamed.g);
    if(cover<.001) return c;
    // Feather straight patch borders and let fog drift without moving the coverage map.
    float2 drift=worldPos.xz*.022+float2(.011,.006)*_AM_VisualTime;
    float banks=AMNoise(drift)*.72+AMNoise(drift*2.8)*.28;
    float daylight=saturate(_AM_Exposure);
    float3 fogColour=lerp(float3(.024,.032,.043),float3(.32,.37,.39),daylight);
    fogColour*=.74+.48*banks;
    float mist=saturate(_AM_Mist.x);
    fogColour=lerp(fogColour,_AM_MistColour.rgb*max(.12,daylight),mist*.55);
    return lerp(c,fogColour,cover*(.94+.06*banks));
}

float4 AMField(float2 p)
{
    if(any(p<0)||any(p>=_AM_ShadowGridSize)) return float4(0,1,0,0);
    return AM_READ(_AM_ShadowField,p/_AM_ShadowGridSize);
}
float AMOwner(float4 cell)
{
    return dot(floor(cell.ba*255+.5),float2(1,256));
}

// The mask is addressed at exact cell centres. Only the edge facing the sun
// can admit a shaft, and the projected hit must be between sill and lintel.
float AMWindow(float2 p,float height,float2 ray,float slope,float owner)
{
    float2 previousCell=float2(-1,-1);
    [loop] for(int k=0;k<8;k++)
    {
        float2 cell=floor(p+ray*(k*.55));
        if(all(cell==previousCell)) continue;
        previousCell=cell;
        if(AMOwner(AMField(cell+.5))!=owner) break;
        float4 mask=AM_READ(_AM_Surfaces,(cell+.5)/_AM_ShadowGridSize);
        if(mask.a<.001) continue;
        float code=floor(mask.b*255+.5);
        float edge=floor(code/64);
        float2 normal=edge<.5 ? float2(1,0) : edge<1.5 ? float2(-1,0) :
            edge<2.5 ? float2(0,1) : float2(0,-1);
        float cosine=dot(normal,ray);
        if(cosine<.1) continue;
        float2 centre=cell+.5+normal*.5;
        float d=dot(centre-p,normal)/cosine;
        float hit=height+d*slope;
        float lateral=length(p+ray*d-centre);
        float sill=(code-64*edge)/16;
        float top=mask.a*255/16;
        if(d>=0 && d<4.4 && hit>sill && hit<top)
            return cosine*(1-smoothstep(.25,.52,lateral))*(1-smoothstep(2,4.4,d));
    }
    return 0;
}

struct AMEnvironment
{
    float shadow, enclosure, direct, window, hard, outside;
    float3 lamp;
};

AMEnvironment AMTown(float3 world,float3 normal)
{
    AMEnvironment e=(AMEnvironment)0;
    e.outside=1;
    if(_AM_TownScale>0)
    {
        #ifdef AM_ROAD_SURFACE
        e.hard=AM_ROAD_SURFACE;
        #endif
        // Streamed roads and terrain use the same unlit grading as the baseline.
        // Sample actual loaded lamp heads rather than the fixed World Builder grid.
        if(_AM_Lamp.w>.001)
        {
            float2 townUV=(world.xz+normal.xz*.38)*_AM_TownScale;
            float pool=AM_STREAM(_AM_Sodium,sampler_AM_Sodium,townUV).r;
            pool*=1-smoothstep(_AM_LampShape.x,_AM_LampShape.x+2,world.y);
            e.lamp=_AM_Lamp.rgb*_AM_Lamp.w*pow(saturate(pool),max(.1,_AM_LampShape.y));
        }
        return e;
    }
    if(_AM_ShadowReady<.5) return e;
    float3 local=mul(_AM_ShadowWorldToGrid,float4(world,1)).xyz;
    float2 p=local.xy;
    if(any(p<0)||any(p>=_AM_ShadowGridSize)) return e;
    float height=max(0,-local.z);
    float2 uv=p/_AM_ShadowGridSize;
    // Bias the receiver into its wall. The same bias is deliberately absent
    // from light sampling so an exterior face sees the pool on the pavement.
    float2 inward=p-normal.xz*.18;
    float4 own=AMField(floor(inward)+.5);
    float owner=AMOwner(own);
    float4 surface=AM_READ(_AM_Surfaces,uv);
    e.hard=surface.g;
    e.enclosure=surface.r*(1-smoothstep(1,5,height));
    bool inside=owner>0 && height<own.r*16-.22 && abs(normal.y)>.68;
    e.outside=inside ? 0 : 1;
    if(_AM_Lamp.w>.001)
    {
        float2 light=AM_READ(_AM_Lights,(p+normal.xz*.38)/_AM_ShadowGridSize).rg;
        float power=lerp(light.x,light.y,saturate(height*.5));
        power*=1-smoothstep(_AM_LampShape.x,_AM_LampShape.x+2,height);
        e.lamp=_AM_Lamp.rgb*_AM_Lamp.w*pow(saturate(power),max(.1,_AM_LampShape.y))*e.outside;
    }
    float distanceToWall=4;
    if(height<1.4 && _AM_ShadowSettings.y>0) distanceToWall=max(0,AMField(p).g*4-.45);
    float contact=(1-smoothstep(0,max(.01,_AM_ShadowSettings.w),distanceToWall))
        *(1-smoothstep(0,1.4,height))*_AM_ShadowSettings.y*e.outside;
    e.shadow=saturate(contact+e.enclosure*_AM_Alley);
    if(max(_AM_ShadowSettings.x,max(_AM_Shafts.x,_AM_Shafts.y))<.001) return e;
    float3 lightDir=mul((float3x3)_AM_ShadowWorldToGrid,_AM_LightDirection.xyz);
    float horizontal=length(lightDir.xy);
    if(horizontal<.001 || -lightDir.z<=0) return e;
    float2 ray=lightDir.xy/horizontal;
    float slope=max(.02,-lightDir.z/horizontal);
    float limit=_AM_ShadowSettings.z>0 ? _AM_ShadowSettings.z : 8;
    float reach=min(limit,max(0,(16-height)/slope));
    float blocked=0;
    // Keep a second visibility value at mist height using the same blocker taps.
    // It lets sunlight skim over ground shadows without another ray.
    float mistBlocked=0;
    [loop] for(int j=0;j<8;j++)
    {
        float d=reach*(j+1)*.125;
        float4 caster=AMField(floor(p+ray*d)+.5);
        if(AMOwner(caster)==owner) continue;
        float clearance=caster.r*16-height-d*slope;
        blocked=max(blocked,smoothstep(.04,.58,clearance));
        mistBlocked=max(mistBlocked,smoothstep(.1,.9,clearance-min(1.3,_AM_Mist.y*.35)));
        if(blocked>.99 && (mistBlocked>.99 || _AM_Shafts.x*_AM_Mist.x<.001)) break;
    }
    if(inside && _AM_Shafts.y>.001 && blocked<1)
        e.window=AMWindow(p,height,ray,slope,owner)*(1-blocked);
    e.direct=(1-lerp(blocked,mistBlocked,saturate(_AM_Mist.x)))*e.outside;
    e.shadow=max(e.shadow,blocked*_AM_ShadowSettings.x*e.outside);
    return e;
}

float AMRainLayer(float2 pixel,float2 size,float speed,float seed)
{
    float2 r=float2(pixel.x+pixel.y*.21,pixel.y-speed*_AM_VisualTime)/size+seed;
    float2 cell=floor(r), f=frac(r);
    float streak=(1-smoothstep(.008,.052,abs(f.x-AMHash(cell))))*
        smoothstep(.04,.15,f.y)*(1-smoothstep(.22,.46,f.y));
    return streak*step(.53,AMHash(cell+19));
}

// Use the actual plane for tilemaps and grass cards with no vertex normals.
// Sign is immaterial here. Upward coverage must not turn a whole billboard white.
float3 AMCardNormal(float3 world)
{
    float3 n=cross(ddx(world),ddy(world));
    float up=abs(n.y)*rsqrt(max(dot(n,n),1e-18));
    return float3(0,up*up,0);
}

float3 AMAtmosphere(float3 graded,float3 albedo,float3 world,float3 normal,float2 pixel,float terrain)
{
    AMEnvironment e=AMTown(world,normal);
    float2 p=world.xz;
    float h=max(0,world.y);
    float sunlight=1;
    if(_AM_Weather.x>.001 && _AM_Cloud.w>.001)
    {
        float2 uv=(p+_AM_Cloud.xy*_AM_VisualTime*_AM_Weather.z)/max(1,_AM_Weather.y);
        float cloud=.7*AMNoise(uv)+.3*AMNoise(uv*2.1);
        float threshold=lerp(.92,.28,_AM_Cloud.w);
        sunlight-=_AM_Weather.x*(1-saturate(_AM_Mist.x*2))*smoothstep(threshold-_AM_Cloud.z,threshold+_AM_Cloud.z,cloud);
    }
    float up=smoothstep(.35,.94,normal.y)*e.outside;
    float ground=terrain*up*(1-smoothstep(.03,.22,h));
    float pavement=e.hard*ground;
    float wet=_AM_Cover.x*e.outside;
    float puddle=0, ripple=0;
    if(wet>0)
    {
        graded*=1-wet*_AM_Cover.w*lerp(.35,1.25,up*lerp(.7,1,pavement));
        if(pavement>0)
        {
            float basin=.76*AMNoise(p*.69)+.24*AMNoise(p*2.65);
            // Water retreats into the deepest parts of each basin and fades
            // continuously, including below the old hard wetness cutoff.
            float retained=smoothstep(.02,.48,wet);
            float pathBias=(e.hard>0 && e.hard<.99 && _AM_TownScale>0)?.095:0;
            puddle=smoothstep(.88,.98,basin+wet*.44-pathBias)*retained*pavement;
            float2 cell=p*1.65;
            float phase=frac(_AM_VisualTime*1.6+AMHash(floor(cell)));
            ripple=(1-smoothstep(.008,.045,abs(length(frac(cell)-.5)-phase*.46)))*(1-phase)*_AM_Weather.w;
            graded=lerp(graded,graded*.65+float3(.11,.14,.17)+ripple*.28,puddle);
        }
    }
    float snow=0;
    if(_AM_Cover.y+_AM_Cover.z>.001 && up>.001)
    {
        float drift=AMNoise(p*1.6)*.65+AMNoise(p*.33)*.35;
        float detail=.68+.32*AMLuma(albedo);
        float frost=up*_AM_Cover.z*(.5+drift);
        graded=lerp(graded,float3(.69,.8,.9)*detail,saturate(frost));
        snow=up*smoothstep(.68,1.08,drift*.62+_AM_Cover.y*(1.2-.2*pavement));
        graded=lerp(graded,float3(.93,.96,1)*detail,snow);
    }
    graded*=sunlight*(1-e.shadow);
    graded*=_AM_GlobalTint.rgb*max(0,_AM_Exposure);
    if(_AM_TownScale>0)
    {
        // Preserve silhouettes in unlit streets after the night exposure curve.
        float night=1-smoothstep(.04,.35,_AM_Exposure);
        graded=max(graded,albedo*float3(.048,.058,.081)*night);
    }
    graded+=e.lamp*(albedo+.075)*(1+snow*.35);
    if(wet>0 && pavement>0 && _AM_Lamp.w>.001)
    {
        float streak=AMNoise(float2(dot(p,float2(.866,-.5))*8,dot(p,float2(.5,.866))*.48));
        graded+=e.lamp*wet*(1-snow)*(.09*pavement+puddle*(streak*.8+ripple));
    }
    float haze=0;
    if(_AM_Mist.x>.001)
    {
        // A continuous world-space mist layer, with a nonzero density across all outdoor ground.
        // VisualTime advances each frame, independently of the simulation's whole-minute updates.
        float2 wind=_AM_Cloud.xy;
        if(dot(wind,wind)<.001) wind=float2(.8,.6);
        float2 uv=(p-wind*_AM_VisualTime*_AM_Mist.z)/max(1,_AM_Mist.w);
        // Broad banks plus differently oriented and drifting wisps. No
        // building proximity or lamp is required for the base coverage.
        float2 warp=float2(AMNoise(uv*.21+float2(11.1,37.3)),AMNoise(uv*.19+float2(54.7,9.4)))-.5;
        uv+=warp*2.2*_AM_MistVariation;
        float broad=AMNoise(uv*.37+float2(19.3,8.7));
        float2 skew=float2(dot(uv,float2(.8,.6)),dot(uv,float2(-.6,.8)));
        float flow=_AM_VisualTime*_AM_Mist.z/max(1,_AM_Mist.w);
        float wisps=AMNoise(skew*float2(.85,2.15)+float2(5.4,27.1)+float2(flow*.13,-flow*.17));
        float detail=AMNoise(skew*2.9+float2(41.8,13.2));
        float banks=smoothstep(.22,.8,broad*.58+wisps*.29+detail*.13);
        float heightFade=1-smoothstep(.15,max(.25,_AM_Mist.y),h);
        float density=lerp(1.35,.55+1.8*banks,_AM_MistVariation)+.10*e.enclosure;
        haze=min(.72,_AM_Mist.x*density*heightFade*e.outside);
        graded=lerp(graded,_AM_MistColour.rgb*_AM_GlobalTint.rgb*_AM_Exposure+e.lamp*.58,haze);
    }
    if(_AM_Shafts.x+_AM_Shafts.y>.001)
    {
        float2 crossSun=float2(-_AM_LightDirection.z,_AM_LightDirection.x);
        float stripe=0;
        if(e.direct*e.enclosure>.001)
            stripe=AMNoise(float2(dot(p,crossSun)*1.3,dot(p,p)*.001));
        float beam=e.direct*e.enclosure*stripe*_AM_Shafts.x*(.25+haze*3)+e.window*_AM_Shafts.y*(.65+_AM_Mist.x);
        graded+=_AM_GlobalTint.rgb*sunlight*beam;
    }
    if(_AM_Weather.w>.001)
    {
        #if UNITY_UV_STARTS_AT_TOP
        pixel.y=-pixel.y;
        #endif
        float rain=AMRainLayer(pixel,float2(19,69),426,0)+.65*AMRainLayer(pixel,float2(13,44),313,13);
        graded=lerp(graded,float3(.56,.67,.79)*(.4+_AM_Exposure*.6)+e.lamp*.32,
            saturate(rain*.48*_AM_Weather.w*e.outside));
    }
    return graded;
}

float3 AMGrade(float3 c,float3 n,float weight,float3 worldPos,float2 pixel,float rim,float3 geometricNormal,float terrain)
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

    return AMAtmosphere(graded,c,worldPos,geometricNormal,pixel,terrain);
}
#endif
