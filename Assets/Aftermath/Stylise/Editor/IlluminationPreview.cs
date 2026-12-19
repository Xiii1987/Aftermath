using UnityEditor;
using UnityEngine;
using Aftermath.Prototype;

namespace Aftermath.Stylise
{
    internal static class IlluminationPreview
    {
        internal static readonly string[] Labels = {
            "Clear midday","Sunrise","Sunset","Street lamps","Foggy morning","Foggy night",
            "Overcast","Heavy rain","Wet night","Snow","Dry and thaw"
        };

        internal static EnvironmentPreview Scenario(int index)
        {
            var p=new EnvironmentPreview { enabled=true };
            switch(index)
            {
                case 1: p.hour=6.65f; p.fog=.28f; break;
                case 2: p.hour=17.4f; p.fog=.2f; break;
                case 3: p.hour=23; break;
                case 4: p.hour=7.4f; p.fog=1; break;
                case 5: p.hour=22; p.fog=1; break;
                case 6: p.clouds=1; break;
                case 7: p.clouds=p.rain=p.wetness=1; p.fog=.28f; break;
                case 8: p.hour=22; p.clouds=p.rain=p.wetness=1; p.fog=.4f; break;
                case 9: p.clouds=.65f; p.snow=1; p.frost=.75f; break;
                case 10: p.wetness=p.snow=p.frost=1; break;
            }
            return p;
        }

        [MenuItem("Window/Aftermath Utilities/Stylise/Select illumination controls")]
        public static void Select()
        {
            var game=Object.FindFirstObjectByType<AftermathGame>();
            if (!game) { Debug.LogWarning("Open a town scene first."); return; }
            Selection.activeObject=Connect(game);
        }

        public static StyliseController Connect(AftermathGame game)
        {
            var style=Object.FindFirstObjectByType<StyliseController>(FindObjectsInactive.Include);
            if(!style) style=Undo.AddComponent<StyliseController>(game.gameObject);
            var day=Object.FindFirstObjectByType<DayNightController>(FindObjectsInactive.Include);
            if(!day) day=Undo.AddComponent<DayNightController>(game.gameObject);
            Undo.RecordObject(style,"Connect lighting");
            Undo.RecordObject(day,"Connect clock");
            style.game=game;
            day.game=game;
            day.stylise=style;
            EditorUtility.SetDirty(day);
            EditorUtility.SetDirty(style);
            return style;
        }
    }
}
