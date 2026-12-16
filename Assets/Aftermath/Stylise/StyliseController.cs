using UnityEngine;
using Aftermath.Prototype;

namespace Aftermath.Stylise
{
    [ExecuteAlways, DisallowMultipleComponent]
    public sealed class StyliseController : MonoBehaviour
    {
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

        [Header("Weather experiments")]
        public bool cloudShadows = false;
        [Range(0,1)] public float cloudStrength = .35f;
        [Range(10,100)] public float cloudSize = 35;
        [Range(0,5)] public float cloudSpeed = .7f;
        public bool rainEffects = false;
        [Range(0,1)] public float previewRain = 0;
        [Range(0,1)] public float wetDarkening = .22f;

        StyliseShadowField shadowField;
        float nextSearch;
        // Public for the day/night driver; the user's base settings remain untouched.
        public void Apply() => ApplyFrame(Color.white,1,lightDirection,1,previewRain,1);

        public void ApplyFrame(Color timeTint,float brightness,Vector3 direction,float daylight,float rainfall,float cloudCover)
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
            Shader.SetGlobalFloat("_AM_Exposure",Mathf.Max(0,brightness));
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
            float rain = rainEffects ? Mathf.Clamp01(rainfall) : 0;
            Shader.SetGlobalVector("_AM_Weather",new Vector4(cloudShadows ? cloudStrength*Mathf.Clamp01(cloudCover)*Mathf.Clamp01(daylight) : 0,
                Mathf.Max(1,cloudSize),cloudSpeed,rain));
            Shader.SetGlobalFloat("_AM_WetDarkening",wetDarkening);
            Shader.SetGlobalFloat("_AM_VisualTime",Time.realtimeSinceStartup);
            Shader.SetGlobalVector("_AM_ShadowSettings",new Vector4(castStrength*Mathf.Clamp01(daylight),contactStrength,castDistance,contactRadius));
            if(fakeShadows)
            {
                if(!game && Time.realtimeSinceStartup >= nextSearch)
                {
                    game = FindFirstObjectByType<AftermathGame>();
                    nextSearch = Time.realtimeSinceStartup + 1;
                }
                if(shadowField == null) shadowField = new StyliseShadowField();
                shadowField.Bind(game);
            }
            else Shader.SetGlobalFloat("_AM_ShadowReady",0);
            Shader.SetGlobalFloat("_AM_Enabled",1);
        }

        void OnEnable() { nextSearch = 0; Apply(); }
        void Update() => Apply();
        void OnDisable()
        {
            Shader.SetGlobalFloat("_AM_Enabled",0);
            Shader.SetGlobalFloat("_AM_ShadowReady",0);
            shadowField?.Dispose();
            shadowField = null;
        }
    }
}
