using UnityEngine;
using UnityEngine.Rendering;

namespace Aftermath.Prototype
{
    [DisallowMultipleComponent]
    [AddComponentMenu("Aftermath/Day Night Controller")]
    public sealed class DayNightController : MonoBehaviour
    {
        [Header("References")]
        public AftermathGame game;
        public Light sun;
        public Material skybox;
        [Header("Time")]
        [Range(0,24)] public float previewHour = 12;
        public bool overrideTime;
        public float sunAzimuth = 30;
        [Header("Lighting (curve time: 0 midnight, 0.5 noon, 1 midnight)")]
        public AnimationCurve sunIntensity = Curve(.03f, .03f, 1.2f);
        public AnimationCurve ambientIntensity = Curve(.2f, .35f, 1f);
        public AnimationCurve skyExposure = Curve(.15f, .45f, 1f);
        public AnimationCurve shadowStrength = Curve(.15f, .5f, .85f);
        public Gradient sunColor = Colors(new Color(.45f,.58f,.85f), new Color(1f,.58f,.32f), Color.white);
        public Gradient ambientColor = Colors(new Color(.09f,.12f,.22f), new Color(.42f,.35f,.32f), new Color(.75f,.79f,.85f));
        public Gradient skyTint = Colors(new Color(.25f,.32f,.55f), new Color(.85f,.58f,.42f), Color.white);
        public bool controlSkyTint = true;
        public bool controlSkyRotation;
        public float skyRotationOffset;
        [Header("Weather")]
        public bool affectWeather = true;
        [Range(0,1)] public float cloudyMultiplier = .75f;
        [Range(0,1)] public float rainMultiplier = .5f;
        [Range(0,1)] public float stormMultiplier = .3f;
        [Header("Environment")]
        public bool useFlatAmbient = true;
        public bool refreshEnvironment = true;
        [Min(1)] public float environmentRefreshMinutes = 30;
        Material runtimeSky, originalSky;
        Light originalSun, activeSun;
        Quaternion originalRotation;
        Color originalLightColor, originalAmbient;
        float originalIntensity, originalShadows, originalAmbientIntensity;
        AmbientMode originalAmbientMode;
        float lastRefresh = -10000;
        float weatherFactor = 1;
        bool initialized;

        static AnimationCurve Curve(float night,float twilight,float day) =>
            new AnimationCurve(new Keyframe(0,night),new Keyframe(.25f,twilight),
                new Keyframe(.5f,day),new Keyframe(.75f,twilight),new Keyframe(1,night));
        static Gradient Colors(Color night,Color twilight,Color day)
        {
            var g = new Gradient();
            g.SetKeys(new[]{new GradientColorKey(night,0),new GradientColorKey(twilight,.25f),
                new GradientColorKey(day,.5f),new GradientColorKey(twilight,.75f),new GradientColorKey(night,1)},
                new[]{new GradientAlphaKey(1,0),new GradientAlphaKey(1,1)});
            return g;
        }
        void OnEnable()
        {
            if (!Application.isPlaying) return;
            if (!game) game = GetComponent<AftermathGame>();
            if (!game) game = FindFirstObjectByType<AftermathGame>();
            activeSun = sun ? sun : RenderSettings.sun;
            if (!activeSun)
                foreach (var light in FindObjectsByType<Light>(FindObjectsSortMode.None))
                    if (light.type == LightType.Directional) { activeSun = light; break; }
            originalSun = RenderSettings.sun;
            originalSky = RenderSettings.skybox;
            originalAmbient = RenderSettings.ambientLight;
            originalAmbientIntensity = RenderSettings.ambientIntensity;
            originalAmbientMode = RenderSettings.ambientMode;
            if (activeSun)
            {
                originalRotation = activeSun.transform.rotation;
                originalLightColor = activeSun.color;
                originalIntensity = activeSun.intensity;
                originalShadows = activeSun.shadowStrength;
                RenderSettings.sun = activeSun;
            }
            var source = skybox ? skybox : originalSky;
            if (source) { runtimeSky = new Material(source); RenderSettings.skybox = runtimeSky; }
            lastRefresh = -10000;
            weatherFactor = 1;
            initialized = true;
        }
        void LateUpdate()
        {
            if (!initialized) return;
            var sim = game ? game.Simulation : null;
            if (!overrideTime && sim == null) return;
            float minute = overrideTime ? previewHour * 60 : sim.minute;
            float t = Mathf.Repeat(minute,1440)/1440f;
            float target = 1;
            if (affectWeather && sim != null)
                switch(sim.weather)
                {
                    case WeatherKind.Cloudy: case WeatherKind.Fog: target = cloudyMultiplier; break;
                    case WeatherKind.Rain: case WeatherKind.Snow: target = rainMultiplier; break;
                    case WeatherKind.Storm: target = stormMultiplier; break;
                }
            weatherFactor = target;
            if (activeSun)
            {
                // Keep the night fill above the horizon, rather than lighting from underground.
                float elevation = Mathf.Sin((t-.25f)*Mathf.PI*2);
                activeSun.transform.rotation = Quaternion.Euler(Mathf.Max(5, elevation*65),sunAzimuth+(t-.5f)*180,0);
                activeSun.intensity = Mathf.Max(0,sunIntensity.Evaluate(t)*weatherFactor);
                activeSun.color = sunColor.Evaluate(t);
                activeSun.shadowStrength = Mathf.Clamp01(shadowStrength.Evaluate(t));
            }
            float ambient = Mathf.Max(0,ambientIntensity.Evaluate(t)*weatherFactor);
            if (useFlatAmbient)
            {
                RenderSettings.ambientMode = AmbientMode.Flat;
                RenderSettings.ambientLight = ambientColor.Evaluate(t)*ambient;
            }
            else RenderSettings.ambientIntensity = ambient;
            if (runtimeSky)
            {
                if (runtimeSky.HasProperty("_Exposure")) runtimeSky.SetFloat("_Exposure",Mathf.Max(0,skyExposure.Evaluate(t)*weatherFactor));
                if (controlSkyTint)
                {
                    if (runtimeSky.HasProperty("_Tint")) runtimeSky.SetColor("_Tint",skyTint.Evaluate(t));
                    else if (runtimeSky.HasProperty("_SkyTint")) runtimeSky.SetColor("_SkyTint",skyTint.Evaluate(t));
                }
                if (controlSkyRotation && runtimeSky.HasProperty("_Rotation"))
                    runtimeSky.SetFloat("_Rotation",Mathf.Repeat(skyRotationOffset+t*360,360));
            }
            if (refreshEnvironment && Mathf.Abs(minute-lastRefresh)>=environmentRefreshMinutes)
            {
                DynamicGI.UpdateEnvironment();
                lastRefresh = minute;
            }
        }
        void OnDisable()
        {
            if (!initialized) return;
            if (activeSun)
            {
                activeSun.transform.rotation = originalRotation;
                activeSun.color = originalLightColor;
                activeSun.intensity = originalIntensity;
                activeSun.shadowStrength = originalShadows;
            }
            RenderSettings.sun = originalSun;
            RenderSettings.skybox = originalSky;
            RenderSettings.ambientMode = originalAmbientMode;
            RenderSettings.ambientLight = originalAmbient;
            RenderSettings.ambientIntensity = originalAmbientIntensity;
            if (runtimeSky) Destroy(runtimeSky);
            runtimeSky = null;
            initialized = false;
        }
    }
}
