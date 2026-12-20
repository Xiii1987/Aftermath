using UnityEngine;
using Aftermath.Stylise;

namespace Aftermath.Prototype
{
    [ExecuteAlways, DisallowMultipleComponent, DefaultExecutionOrder(100)]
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
        [Header("Weather"),Tooltip("Apply weather to exposure. The Stylise effects have individual switches.")]
        public bool affectWeather = true;
        [Range(0,1)] public float cloudyMultiplier = .75f;
        [Range(0,1)] public float rainMultiplier = .5f;
        [Range(0,1)] public float stormMultiplier = .3f;
        [Min(.1f),Tooltip("Real seconds for environmental effects to fade between simulation weather states while running.")]
        public float weatherTransitionSeconds=4f;
        WorldSimulation previousSimulation;
        bool weatherInitialised;
        float previousAtmosphereTime;
        Vector4 displayedWeather;
        SurfaceWeather displayedSurfaces;

        // Exponential smoothing reaches about 95% of the new state in the configured time.
        public static float WeatherBlend(float seconds,float duration)=>
            1-Mathf.Exp(-3*Mathf.Max(0,seconds)/Mathf.Max(.1f,duration));
        [Header("Stylise")]
        public StyliseController stylise;
        public AnimationCurve worldBrightness = Curve(.23f,.65f,1f);
        public Gradient worldTint = Colors(new Color(.55f,.68f,1f),new Color(1f,.76f,.55f),Color.white);
        [Header("Legacy environment (unused)")]
        public bool useFlatAmbient = true;
        public bool refreshEnvironment = true;
        [Min(1)] public float environmentRefreshMinutes = 30;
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
        void OnEnable() { weatherInitialised=false; Resolve(); }
        void Resolve()
        {
            if (!game) game = GetComponent<AftermathGame>();
            if (!game) game = FindFirstObjectByType<AftermathGame>();
            if (!stylise) stylise = FindFirstObjectByType<StyliseController>();
        }
        public static Vector3 Sun(float t,float azimuth)
        {
            float elevation = Mathf.Sin((t-.25f)*Mathf.PI*2);
            return -(Quaternion.Euler(Mathf.Max(5,elevation*65),azimuth+(t-.5f)*180,0)*Vector3.forward);
        }
        void LateUpdate()
        {
            if (!stylise || !game) Resolve();
            if (!stylise || !stylise.isActiveAndEnabled) return;
            stylise.driver = this;
            if (game && stylise.game!=game) stylise.game = game;
            bool preview = stylise.UsePreview;
            var sim = game ? game.Simulation : null;
            if (!preview && !overrideTime && sim == null) { stylise.Apply(); return; }
            float minute = preview ? stylise.preview.hour * 60 : overrideTime ? previewHour * 60 : game.VisualMinute;
            float t = Mathf.Repeat(minute,1440)/1440f;
            float weather = 1;
            float rain = 0, clouds = 0, fog = 0;
            if (preview) weather = Mathf.Lerp(1,cloudyMultiplier,stylise.preview.clouds)*Mathf.Lerp(1,rainMultiplier,stylise.preview.rain);
            else if (sim != null && sim.settings.IsEnabled(Module.Weather))
                switch(sim.weather)
                {
                    case WeatherKind.Cloudy: weather = cloudyMultiplier; clouds = 1; break;
                    case WeatherKind.Fog: weather = cloudyMultiplier; clouds = .4f; fog = 1; break;
                    case WeatherKind.Rain: weather = rainMultiplier; rain = sim.rain; fog = .28f; clouds = 1; break;
                    case WeatherKind.Snow: fog = .35f; weather = rainMultiplier; clouds = 1; break;
                    case WeatherKind.Storm: weather = stormMultiplier; rain = sim.rain; fog = .48f; clouds = 1; break;
                }
            // Affect Weather controls exposure. Precipitation and surface state follow the sim.
            if(!affectWeather&&!preview)weather=1;
            var surfaces=sim!=null?sim.surfaces:default;
            if(Application.isPlaying&&sim!=null&&!preview){
                var target=new Vector4(weather,rain,clouds,fog);
                float now=game.AtmosphereSeconds;
                if(!weatherInitialised||previousSimulation!=sim||now<previousAtmosphereTime){
                    displayedWeather=target;displayedSurfaces=surfaces;
                    weatherInitialised=true;
                }else{
                    // Pause freezes transitions, but faster simulation speeds still get a smooth visual fade.
                    float dt=now>previousAtmosphereTime?Mathf.Min(Time.unscaledDeltaTime,.1f):0;
                    float blend=WeatherBlend(dt,weatherTransitionSeconds);
                    displayedWeather=Vector4.Lerp(displayedWeather,target,blend);
                    displayedSurfaces.wetness=Mathf.Lerp(displayedSurfaces.wetness,surfaces.wetness,blend);
                    displayedSurfaces.snow=Mathf.Lerp(displayedSurfaces.snow,surfaces.snow,blend);
                    displayedSurfaces.frost=Mathf.Lerp(displayedSurfaces.frost,surfaces.frost,blend);
                }
                previousSimulation=sim;previousAtmosphereTime=now;
                weather=displayedWeather.x;rain=displayedWeather.y;clouds=displayedWeather.z;fog=displayedWeather.w;
                surfaces=displayedSurfaces;
            }else weatherInitialised=false;
            float brightness = Mathf.Max(0,worldBrightness.Evaluate(t))*Mathf.Lerp(.45f,1f,weather);
            float elevation = Mathf.Sin((t-.25f)*Mathf.PI*2);
            Vector3 direction = Sun(t,sunAzimuth);
            float daylight = Mathf.SmoothStep(0,1,Mathf.Clamp01((elevation+.08f)*2));
            stylise.ApplyFrame(worldTint.Evaluate(t),brightness,direction,daylight,
                overrideTime && sim == null ? stylise.previewRain : rain,clouds,t*24,fog,
                surfaces);
        }
        void OnDisable() { if (stylise && stylise.isActiveAndEnabled) stylise.Apply(); }
    }
}
