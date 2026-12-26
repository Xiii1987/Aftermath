using UnityEngine;
using Aftermath.Prototype;

namespace Aftermath.Stylise
{
    [System.Serializable]
    public sealed class StreetLighting
    {
        public bool enabled = true;
        public bool mainRoads=true,minorRoads=true,accessStreets=true;
        [Range(8,50)] public float accessSpacing=22;
        public Color colour = new Color(1,.43f,.1f);
        [Range(0,4)] public float intensity = 1.35f;
        [Range(3,24)] public float radius = 12;
        [Range(2,10)] public float height = 5;
        [Range(.5f,4)] public float falloff = 1.5f;
        [Range(0,24)] public float onHour = 18;
        [Range(0,24)] public float offHour = 6;
        [Range(8,50)] public float mainSpacing = 16;
        [Range(8,50)] public float minorSpacing = 22;
        [Tooltip("Visual only, Y up, base pivot, +Z towards road. Scaled to light height.")]
        public GameObject prefab;
        [Min(.1f)] public float prefabHeight = 5;

        [Range(.1f,4f),Tooltip("Hours over which streetlights ramp up or down around twilight.")] public float twilightHours=2;
        [Range(0,10),Tooltip("Maximum diffuser HDR exposure in stops. 5 means 2^5 (32×), independent of actual light intensity.")]
        public float diffuserExposure=5;
        public Color DiffuserEmission(float lamp){
            // The Unity HDR picker intensity is an exposure in stops.
            Color c=colour*Mathf.Pow(2,diffuserExposure)*Mathf.Clamp01(lamp);
            c.a=1;return c;
        }
        // Retain the authored clock schedule, with a continuous cyclic fade.
        // Both ends of the night share the same curve, including midnight.
        public float IntensityAt(float hour){
            if(!enabled)return 0;
            float nightLength=Mathf.Repeat(offHour-onHour,24);
            if(nightLength<.0001f)return 0;
            float ramp=Mathf.Min(Mathf.Clamp(twilightHours,.1f,4f),Mathf.Min(nightLength,24-nightLength));
            float t=Mathf.Repeat(hour-onHour+ramp*.5f,24)-ramp*.5f;
            return Mathf.SmoothStep(0,1,Mathf.Clamp01((t+ramp*.5f)/ramp))*
                (1-Mathf.SmoothStep(0,1,Mathf.Clamp01((t-nightLength+ramp*.5f)/ramp)));
        }
        public bool Active(float hour) => enabled && (onHour > offHour ?
            hour >= onHour || hour < offHour : hour >= onHour && hour < offHour);
    }

    [System.Serializable]
    public sealed class GroundMist
    {
        public bool enabled = true;
        public Color colour = new Color(.68f,.74f,.79f);
        [Range(0,1)] public float density = .48f;
        [Range(.2f,12)] public float height = 3;
        [Range(0,2),Tooltip("Mist drift in metres per visual second; zero makes it stationary.")] public float speed = .32f;
        [Range(2,60)] public float noiseScale = 14;
        [Range(0,1)] public float variation=.65f;
        [Range(0,2)] public float intensity = 1;
    }

    [System.Serializable]
    public sealed class LightShafts
    {
        public bool enabled = true;
        [Range(0,1)] public float sunlight = .28f;
        [Range(0,1)] public float windows = .48f;
        [Range(0,1)] public float lampCones = .32f;
    }

    [System.Serializable]
    public sealed class IceCover
    {
        public bool enabled = true;
        [Range(0,1)] public float snowOpacity = .92f;
        [Range(0,1)] public float frostOpacity = .48f;
    }

    [System.Serializable]
    public sealed class EnvironmentPreview
    {
        public enum Switch { Clock, On, Off }
        [Tooltip("Overrides rendering only. The sandbox clock and saved coverage continue normally.")]
        public bool enabled;
        [Range(0,24)] public float hour = 12;
        public Switch lamps;
        [Range(0,1)] public float fog, clouds, rain, wetness, snow, frost;
    }
}
