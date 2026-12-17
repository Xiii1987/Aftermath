using UnityEngine;

namespace Aftermath.Prototype
{
    [System.Serializable]
    public sealed class SurfaceRates
    {
        [Min(0)] public float wettingPerHour = 2;
        [Min(0)] public float dryingPerHour = .35f;
        [Min(0)] public float snowPerHour = .5f;
        [Min(0)] public float meltPerHour = .2f;
        [Min(0)] public float frostPerHour = .25f;
        [Min(0)] public float thawPerHour = .5f;
    }

    // Fractions of coverage. Stepped by the sandbox clock, including at high speed.
    [System.Serializable]
    public struct SurfaceWeather
    {
        public float wetness, snow, frost;

        public void Advance(SurfaceRates rates, WeatherKind weather, float rain, float temperature, float hours)
        {
            if (hours <= 0) return;
            bool snowing = weather == WeatherKind.Snow;
            bool raining = weather == WeatherKind.Rain || weather == WeatherKind.Storm;
            float melt = !snowing && temperature > 0 ? Mathf.Min(snow, rates.meltPerHour * hours) : 0;
            snow = Mathf.Clamp01(snow + (snowing ? rates.snowPerHour * hours : -melt));
            frost = Mathf.Clamp01(frost + hours * (temperature <= 0 ? rates.frostPerHour : -rates.thawPerHour));
            float change = raining ? rates.wettingPerHour * Mathf.Clamp01(rain) :
                -rates.dryingPerHour * (temperature <= 0 ? .15f : 1);
            wetness = Mathf.Clamp01(wetness + hours * change + melt * .65f);
        }
    }
}
