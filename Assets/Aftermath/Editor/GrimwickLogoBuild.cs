using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Aftermath.Prototype
{
    // Inject the local logo into the build's scene copy so the player includes it
    // without moving the source texture into Resources or editing the saved scene.
    public sealed class GrimwickLogoBuild : IProcessSceneWithReport
    {
        public int callbackOrder => 0;

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            if (report == null) return;
            var logo = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Logo.png");
            foreach (var root in scene.GetRootGameObjects())
                foreach (var stream in root.GetComponentsInChildren<TownshipStream>(true))
                {
                    stream.ResolveSignAssets();
                    if (!stream.loadingLogo && string.Equals(stream.townName,"Grimwick",System.StringComparison.OrdinalIgnoreCase)) stream.loadingLogo = logo;
                }
        }
    }
}
