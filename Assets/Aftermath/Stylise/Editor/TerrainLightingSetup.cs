#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Aftermath.Stylise.EditorTools
{
    // Unity 6 URP owns native detail materials. Its shader-resource entry is the
    // supported place to change the native billboard shader (not the terrain material).
    public static class TerrainLightingSetup
    {
        const string GroundName = "Aftermath/Stylise/Terrain";
        const string BillboardName = "Hidden/Aftermath/Stylise/Terrain Grass Billboard";
        const string StockBillboard = "Hidden/TerrainEngine/Details/UniversalPipeline/BillboardWavingDoublePass";
        const string Folder = "Assets/Aftermath/TerrainTest";
        const string MaterialPath = Folder + "/TerrainLighting.mat";

        public static bool IsApplied(Terrain terrain)
        {
            return terrain && terrain.materialTemplate && terrain.materialTemplate.shader
                && terrain.materialTemplate.shader.name == GroundName
                && GraphicsSettings.currentRenderPipeline
                && GraphicsSettings.currentRenderPipeline.terrainDetailGrassBillboardShader
                && GraphicsSettings.currentRenderPipeline.terrainDetailGrassBillboardShader.name == BillboardName;
        }

        public static string Apply(Terrain terrain, bool restoreUnity)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || !terrain || !terrain.terrainData)
                return "Select a terrain in Edit Mode first.";
            if (!(GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset))
                return "This lighting setup requires Unity 6 URP.";

            var global = GraphicsSettings.GetSettingsForRenderPipeline<UniversalRenderPipeline>();
            if (!global || !GraphicsSettings.TryGetRenderPipelineSettings<UniversalRenderPipelineRuntimeShaders>(out var resources))
                return "URP Global Settings are missing; no shader references changed.";

            var billboard = Shader.Find(restoreUnity ? StockBillboard : BillboardName);
            var ground = Shader.Find(GroundName);
            if (!billboard || !billboard.isSupported || ShaderUtil.ShaderHasError(billboard))
                return "The native billboard shader is missing or has compile errors. See the Unity Console.";
            if (!restoreUnity)
            {
                foreach (var shader in new[] { ground, Shader.Find("Hidden/Aftermath/Stylise/Terrain Add"),
                    Shader.Find("Hidden/Aftermath/Stylise/Terrain Base") })
                    if (!shader || !shader.isSupported || ShaderUtil.ShaderHasError(shader))
                        return "A terrain lighting shader is missing or has compile errors. See the Unity Console.";
            }
            if (!EditorUtility.DisplayDialog(restoreUnity ? "Restore Unity terrain lighting?" : "Apply Aftermath terrain lighting?",
                restoreUnity
                    ? "Restore the stock URP billboard shader project-wide and use the default terrain material on the selected Aftermath terrain. No terrain paint or vegetation data changes."
                    : "Change the URP native billboard shader project-wide and assign the Aftermath material to the selected terrain. Native culling, wind and billboard facing are preserved. A lighting preview controller is created only if the scene has no active controller.",
                restoreUnity ? "Restore" : "Apply", "Cancel"))
                return "Lighting setup cancelled.";

            Shader previous = resources.terrainDetailGrassBillboardShader;
            Material previousMaterial = terrain.materialTemplate;
            try
            {
                Material material = null;
                if (!restoreUnity)
                {
                    if (!AssetDatabase.IsValidFolder(Folder))
                        AssetDatabase.CreateFolder("Assets/Aftermath", "TerrainTest");
                    material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
                    if (!material || material.shader != ground)
                    {
                        material = new Material(ground) { name = "Aftermath Terrain Lighting", enableInstancing = true };
                        AssetDatabase.CreateAsset(material, AssetDatabase.GenerateUniqueAssetPath(MaterialPath));
                    }
                }

                Undo.IncrementCurrentGroup();
                int undo = Undo.GetCurrentGroup();
                Undo.SetCurrentGroupName(restoreUnity ? "Restore terrain lighting" : "Apply Aftermath terrain lighting");
                Undo.RecordObject(global, "Native terrain billboard shader");
                Undo.RecordObject(terrain, "Terrain surface shader");
                resources.terrainDetailGrassBillboardShader = billboard;
                EditorUtility.SetDirty(global);

                if (!restoreUnity)
                    terrain.materialTemplate = material;
                else if (terrain.materialTemplate && terrain.materialTemplate.shader
                    && terrain.materialTemplate.shader.name == GroundName)
                    terrain.materialTemplate = null;

                if (!restoreUnity && !UnityEngine.Object.FindFirstObjectByType<StyliseController>())
                {
                    var obj = new GameObject("Aftermath Lighting Preview");
                    if (obj.scene != terrain.gameObject.scene)
                        SceneManager.MoveGameObjectToScene(obj, terrain.gameObject.scene);
                    Undo.RegisterCreatedObjectUndo(obj, "Create terrain lighting preview");
                    Undo.AddComponent<StyliseController>(obj);
                    obj.GetComponent<StyliseController>().Apply();
                }

                PrefabUtility.RecordPrefabInstancePropertyModifications(terrain);
                EditorUtility.SetDirty(terrain);
                EditorSceneManager.MarkSceneDirty(terrain.gameObject.scene);
                // The global setting notifies URP; native detail batches can also
                // cache their material until refreshed or the scene is reopened.
                foreach (var active in Terrain.activeTerrains)
                {
                    if (!active || !active.terrainData) continue;
                    active.terrainData.RefreshPrototypes();
                    active.Flush();
                }
                if (!terrain.isActiveAndEnabled) terrain.Flush();
                AssetDatabase.SaveAssets();
                Undo.CollapseUndoOperations(undo);
                SceneView.RepaintAll();
                var activePipeline = GraphicsSettings.currentRenderPipeline;
                if (!activePipeline || activePipeline.terrainDetailGrassBillboardShader != billboard)
                    return "Terrain material and URP shader resource saved, but the active billboard shader has not refreshed. Reopen the scene or restart Unity and check the lighting status.";
                return restoreUnity
                    ? "Restored stock Unity terrain lighting. No terrain layers or vegetation regenerated."
                    : "Aftermath ground and native billboard shaders assigned. If details still show stock lighting, reopen the scene to refresh Unity's material cache.";
            }
            catch (Exception ex)
            {
                // Keep the existing rendering path on a setup failure.
                resources.terrainDetailGrassBillboardShader = previous;
                terrain.materialTemplate = previousMaterial;
                EditorUtility.SetDirty(global);
                EditorUtility.SetDirty(terrain);
                Debug.LogException(ex);
                return "Terrain lighting setup failed: " + ex.Message;
            }
        }
    }
}
#endif
