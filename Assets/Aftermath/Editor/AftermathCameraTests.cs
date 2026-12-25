#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;

namespace Aftermath.Prototype.Editor
{
    internal static class AftermathCameraTests
    {
        static void Check(bool valid, string reason)
        {
            if (!valid) throw new InvalidOperationException(reason);
        }

        [MenuItem("Tools/Aftermath/Tests/Adaptive Camera")]
        static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Run the camera regression test in Edit Mode.");
            var obj = new GameObject("Temporary camera regression test") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                var rig = obj.AddComponent<AftermathCamera>();
                var cam = rig.ViewCamera;
                cam.aspect = 16f / 9f;
                rig.previewTarget = new Vector2(125, 125);
                rig.previewSize = 23f;
                rig.adaptiveDistance = false;
                rig.distance = AftermathCamera.LegacyViewDistance;
                rig.ApplyPreview();
                var points = new[]
                {
                    WorldPlane.ToWorld(rig.previewTarget),
                    WorldPlane.ToWorld(rig.previewTarget + new Vector2(10, 10), 8),
                    WorldPlane.ToWorld(rig.previewTarget + new Vector2(-10, 12), 16)
                };
                var legacy = new Vector3[points.Length];
                for (int i = 0; i < points.Length; i++) legacy[i] = cam.WorldToViewportPoint(points[i]);
                rig.adaptiveDistance = true;
                rig.ApplyPreview();
                float distance = Vector3.Distance(cam.transform.position, WorldPlane.ToWorld(rig.previewTarget));
                Check(distance > 110f && distance < 120f, "Normal zoom should use approximately 114 m camera distance.");
                for (int i = 0; i < points.Length; i++)
                {
                    var next = cam.WorldToViewportPoint(points[i]);
                    Check(Vector2.Distance(new Vector2(legacy[i].x, legacy[i].y), new Vector2(next.x, next.y)) < .0001f,
                        "Adaptive distance changed orthographic framing.");
                }

                // At every supported pitch/zoom the nearest visible point at
                // roof clearance remains safely in front of the near plane.
                foreach (float pitch in new[] { 10f, 30f, 85f })
                    foreach (float size in new[] { 4.6f, 23f, 162f })
                    {
                        rig.pitch = pitch;
                        rig.previewSize = size;
                        rig.ApplyPreview();
                        var roof = new Plane(Vector3.up, Vector3.up * AftermathCamera.BuildingClearance);
                        var ray = cam.ViewportPointToRay(new Vector3(.5f, 0f, 0f));
                        Check(roof.Raycast(ray, out float hit) && hit > 9f, "Camera clips a roof at allowed zoom/pitch.");
                    }

                rig.pitch = 30f;
                rig.previewSize = 23f;
                rig.ApplyPreview();
                float farthest = 0;
                var ground = new Plane(Vector3.up, Vector3.zero);
                for (int y = 0; y <= 1; y++)
                    for (int x = 0; x <= 1; x++)
                    {
                        var ray = cam.ViewportPointToRay(new Vector3(x, y, 0));
                        Check(ground.Raycast(ray, out float hit), "Viewport corner missed ground.");
                        farthest = Mathf.Max(farthest, Vector3.Distance(cam.transform.position, ray.GetPoint(hit)));
                    }
                var close = AftermathCamera.CalculateTerrainDetailBudget(farthest, 23f, 250f, 23f, 70f, 1f);
                Check(close.x >= farthest && close.x <= 200f && Mathf.Approximately(close.y, 1f),
                    "Normal zoom detail budget does not cover the screen at full density.");
                var wide = AftermathCamera.CalculateTerrainDetailBudget(700f, 162f, 250f, 23f, 70f, 1f);
                Check(wide == Vector2.zero, "Map overview must not request native detail instances.");
                Debug.Log($"Adaptive camera checks passed. Normal view distance {distance:F1} m, detail distance {close.x:F0} m. Framing and roof clearance preserved.");
            }
            finally { UnityEngine.Object.DestroyImmediate(obj); }
        }
    }
}
#endif
