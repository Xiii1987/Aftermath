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
        [Header("Weather")]
        public bool affectWeather = true;
        [Range(0,1)] public float cloudyMultiplier = .75f;
        [Range(0,1)] public float rainMultiplier = .5f;
        [Range(0,1)] public float stormMultiplier = .3f;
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
        void OnEnable() { Resolve(); }
        void Resolve()
        {
            if (!game) game = GetComponent<AftermathGame>();
            if (!game) game = FindFirstObjectByType<AftermathGame>();
            if (!stylise) stylise = FindFirstObjectByType<StyliseController>();
        }
        void LateUpdate()
        {
            if (!stylise || !game) Resolve();
            if (!stylise || !stylise.isActiveAndEnabled) return;
            if (!Application.isPlaying && !overrideTime) return;
            var sim = game ? game.Simulation : null;
            if (!overrideTime && sim == null) return;
            float minute = overrideTime ? previewHour * 60 : sim.minute;
            float t = Mathf.Repeat(minute,1440)/1440f;
            float weather = 1;
            if (affectWeather && sim != null)
                switch(sim.weather)
                {
                    case WeatherKind.Cloudy: case WeatherKind.Fog: weather = cloudyMultiplier; break;
                    case WeatherKind.Rain: case WeatherKind.Snow: weather = rainMultiplier; break;
                    case WeatherKind.Storm: weather = stormMultiplier; break;
                }
            float brightness = Mathf.Max(0,worldBrightness.Evaluate(t))*Mathf.Lerp(.45f,1f,weather);
            Color tint = stylise.globalTint * worldTint.Evaluate(t) * brightness;
            float elevation = Mathf.Sin((t-.25f)*Mathf.PI*2);
            Vector3 direction = -(Quaternion.Euler(Mathf.Max(5,elevation*65),sunAzimuth+(t-.5f)*180,0)*Vector3.forward);
            stylise.Apply();
            Shader.SetGlobalColor("_AM_GlobalTint",tint);
            Shader.SetGlobalVector("_AM_LightDirection",new Vector4(direction.x,direction.y,direction.z,0));
        }
        void OnDisable() { if (stylise && stylise.isActiveAndEnabled) stylise.Apply(); }
    }
}
