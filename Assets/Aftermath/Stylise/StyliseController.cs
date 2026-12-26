using UnityEngine;
using Aftermath.Prototype;

namespace Aftermath.Stylise
{
    [ExecuteAlways, DisallowMultipleComponent]
    public sealed class StyliseController : MonoBehaviour
    {
        public VisibilityOptions visibility = new VisibilityOptions();
        public enum VisualStyle { Original, GraphicNovel, SaturdayMorning, Painted, Noir, Custom }
        [Header("Choose a look")]
        public VisualStyle style = VisualStyle.Original;
        [Header("Base art direction (all styles)")]
        public Color globalTint = Color.white;
        public Color shadowTint = new Color(.48f,.53f,.60f,1);
        public Vector3 lightDirection = new Vector3(-.5f,1,-.4f);
        [Range(0,1)] public float ambient = .35f;
        [Range(0,2)] public float saturation = .85f;
        [Range(.5f,2)] public float contrast = 1.1f;
        [Range(2,12)] public int bands = 4;

        [Header("Custom look (select Custom to edit)")]
        [Range(2,24)] public int colourLevels = 8;
        [Range(0,1)] public float posterise = .45f;
        [Range(0,1)] public float textureInk = .25f;
        [Range(0,1)] public float rimInk = .25f;
        [Range(0,1)] public float halftone = .15f;
        [Range(0,1)] public float paperGrain = .08f;

        [Header("Fake building shadows (independent of style)")]
        public bool fakeShadows = true;
        public AftermathGame game;
        [Range(0,1)] public float castStrength = .42f;
        [Range(0,1)] public float contactStrength = .3f;
        [Range(1,12)] public float castDistance = 8;
        [Range(.5f,3)] public float contactRadius = 1.5f;

        [Range(0,1)] public float alleyOcclusion = .38f;
        [Range(0,1)] public float actorContact = .52f;
        public StreetLighting streets = new StreetLighting();
        [Range(0.02f,1f),Tooltip("Night exposure multiplier, relative to the authored day/night brightness curve.")]
        public float nightExposureMultiplier=.24f;
        public GroundMist mist = new GroundMist();
        public LightShafts shafts = new LightShafts();
        public IceCover ice = new IceCover();
        public SurfaceRates rates = new SurfaceRates();
        public EnvironmentPreview preview = new EnvironmentPreview();

        [Header("Cloud shadows")]
        public Vector2 cloudDirection = new Vector2(1,.6f);
        [Range(.02f,.5f)] public float cloudSoftness = .17f;
        public bool cloudShadows = true;
        [Range(0,1)] public float cloudStrength = .35f;
        [Range(10,100)] public float cloudSize = 35;
        [Range(0,5)] public float cloudSpeed = .7f;
        [Header("Rain and wetness")]
        public bool rainEffects = true;
        [Range(0,1),Tooltip("Fallback rain when no simulation or environment preview is active.")] public float previewRain = 0;
        [Range(0,1)] public float wetDarkening = .22f;

        // A saved Scene view preview must not override a live game.
        [System.NonSerialized] public bool debugPreviewInPlay;
        public bool UsePreview=>preview.enabled&&(!Application.isPlaying||debugPreviewInPlay);
        StyliseShadowField shadowField;
        float nextSearch;
        // Public for the day/night driver; the user's base settings remain untouched.
        public void Apply()
        {
            float hour = UsePreview ? preview.hour : 12;
            float elevation = Mathf.Sin((hour-6)*Mathf.PI/12);
            float day = Mathf.SmoothStep(0,1,Mathf.Clamp01((elevation+.08f)*2));
            Vector3 sun = UsePreview ? DayNightController.Sun(hour/24,30) : lightDirection;
            ApplyFrame(Color.Lerp(new Color(.55f,.68f,1),Color.white,day),Mathf.Lerp(.23f,1,day),
                sun,day,previewRain,0,hour);
        }

        public void ApplyFrame(Color timeTint,float brightness,Vector3 direction,float daylight,float rainfall,float cloudCover,
            float hour=12,float fog=0,SurfaceWeather surfaces=default)
        {
            if (!isActiveAndEnabled) return;
            float sat = saturation, con = contrast, p = 0, ink = 0, rim = 0, dots = 0, grain = 0;
            int levels = 12, steps = bands;
            switch(style)
            {
                case VisualStyle.GraphicNovel:
                    sat *= .83f; con *= 1.14f; levels = 8; steps = 3;
                    p = .5f; ink = .48f; rim = .5f; dots = .16f; grain = .08f; break;
                case VisualStyle.SaturdayMorning:
                    sat *= 1.3f; con *= 1.05f; levels = 6; steps = 3;
                    p = .7f; ink = .28f; rim = .66f; break;
                case VisualStyle.Painted:
                    sat *= .93f; con *= .92f; levels = 16; steps = 10;
                    p = .15f; ink = .1f; grain = .14f; break;
                case VisualStyle.Noir:
                    sat = 0; con *= 1.35f; levels = 6; steps = 3;
                    p = .62f; ink = .6f; rim = .65f; dots = .38f; grain = .18f; break;
                case VisualStyle.Custom:
                    levels = colourLevels; p = posterise; ink = textureInk; rim = rimInk;
                    dots = halftone; grain = paperGrain; break;
            }
            // Use vectors for weather/exposure multipliers: no inadvertent sRGB conversion.
            Color tint = globalTint * timeTint;
            Shader.SetGlobalColor("_AM_GlobalTint",tint);
            Shader.SetGlobalFloat("_AM_Exposure",Mathf.Max(0,brightness)*Mathf.Lerp(nightExposureMultiplier,1,daylight));
            Shader.SetGlobalColor("_AM_ShadowTint",shadowTint);
            if (direction.sqrMagnitude < .00001f) direction = Vector3.up;
            direction.Normalize();
            Shader.SetGlobalVector("_AM_LightDirection",new Vector4(direction.x,direction.y,direction.z,0));
            Shader.SetGlobalFloat("_AM_Ambient",ambient);
            Shader.SetGlobalFloat("_AM_Contrast",con);
            Shader.SetGlobalFloat("_AM_Saturation",sat);
            Shader.SetGlobalFloat("_AM_Bands",steps);
            Shader.SetGlobalVector("_AM_Art",new Vector4(levels,p,ink,rim));
            Shader.SetGlobalVector("_AM_Print",new Vector4(dots,grain,0,0));
            if (UsePreview)
            {
                rainfall = preview.rain;
                cloudCover = preview.clouds;
                fog = preview.fog;
                surfaces = new SurfaceWeather { wetness=preview.wetness, snow=preview.snow, frost=preview.frost };
            }
            float lamp = streets.IntensityAt(hour);
            if (UsePreview && preview.lamps != EnvironmentPreview.Switch.Clock)
                lamp = streets.enabled && preview.lamps == EnvironmentPreview.Switch.On ? 1 : 0;
            Shader.SetGlobalVector("_AM_Lamp",new Vector4(streets.colour.r,streets.colour.g,streets.colour.b,
                lamp*streets.intensity));
            var emission=streets.DiffuserEmission(lamp);
            // Keep the HDR exposure value in linear shader units, matching _AM_Lamp's RGB.
            Shader.SetGlobalVector("_AM_DiffuserEmission",new Vector4(emission.r,emission.g,emission.b,0));
            Shader.SetGlobalVector("_AM_LampShape",new Vector4(streets.height,streets.falloff,streets.radius,0));
            Shader.SetGlobalColor("_AM_MistColour",mist.colour);
            Shader.SetGlobalFloat("_AM_MistVariation",mist.variation);
            Shader.SetGlobalVector("_AM_Mist",new Vector4(mist.enabled ? fog*mist.intensity*mist.density : 0,
                mist.height,mist.speed,mist.noiseScale));
            Shader.SetGlobalVector("_AM_Shafts",shafts.enabled ? new Vector4(shafts.sunlight*daylight,
                shafts.windows*daylight,shafts.lampCones,daylight) : Vector4.zero);
            Vector2 wind = cloudDirection.normalized;
            Shader.SetGlobalVector("_AM_Cloud",new Vector4(wind.x,wind.y,cloudSoftness,cloudCover));
            Shader.SetGlobalVector("_AM_Weather",new Vector4(cloudShadows ? cloudStrength*daylight : 0,
                Mathf.Max(1,cloudSize),cloudSpeed,rainEffects ? rainfall : 0));
            Shader.SetGlobalVector("_AM_Cover",new Vector4(rainEffects ? surfaces.wetness : 0,
                ice.enabled ? surfaces.snow*ice.snowOpacity : 0,ice.enabled ? surfaces.frost*ice.frostOpacity : 0,wetDarkening));
            bool live=Application.isPlaying&&!UsePreview&&game&&game.Simulation!=null;
            Shader.SetGlobalFloat("_AM_VisualTime",live?game.AtmosphereSeconds:Time.realtimeSinceStartup);
            Shader.SetGlobalVector("_AM_ShadowSettings",fakeShadows ?
                new Vector4(castStrength*daylight,contactStrength,castDistance,contactRadius) : Vector4.zero);
            Shader.SetGlobalFloat("_AM_Alley",fakeShadows ? alleyOcclusion : 0);
            Shader.SetGlobalFloat("_AM_Actor",fakeShadows ? actorContact : 0);
            if(!game && Time.realtimeSinceStartup >= nextSearch)
            {
                game = FindFirstObjectByType<AftermathGame>();
                nextSearch = Time.realtimeSinceStartup + 1;
            }
            if(game && game.Simulation != null) game.Simulation.surfaceRates = rates;
            if(shadowField == null) shadowField = new StyliseShadowField();
            shadowField.Bind(game,streets,lamp > 0f && shafts.enabled && mist.enabled && fog>0);
            Shader.SetGlobalFloat("_AM_Enabled",1);
        }

        void OnEnable() { nextSearch = 0; Apply(); }
        internal DayNightController driver;
        void Update()
        {
            if (!driver || !driver.isActiveAndEnabled) Apply();
        }
        public void RefreshField()
        {
            shadowField?.Dispose();
            shadowField = null;
        }
        void OnDisable()
        {
            Shader.SetGlobalFloat("_AM_Enabled",0);
            Shader.SetGlobalVector("_AM_DiffuserEmission",Vector4.zero);
            Shader.SetGlobalFloat("_AM_ShadowReady",0);
            shadowField?.Dispose();
            shadowField = null;
        }
    }
}
