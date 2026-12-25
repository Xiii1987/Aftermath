#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Aftermath.Prototype.Editor
{
    // Standalone experiment. No dependencies on the Township editor or runtime.
    public sealed class AftermathTerrainVegetationBaker : EditorWindow
    {
        const string DefaultProfile = "Assets/Aftermath/UrbanData/UrbanWorldProfile.asset";
        const string DefaultPreset = "Assets/Aftermath/Resources/AftermathDefault.asset";
        const string Output = "Assets/Aftermath/TerrainTest";
        const int PatchSize = 16;
        const int DefaultResolution = 2048;
        const float WorldSize = 2000f;

        [SerializeField] Terrain terrain;
        [SerializeField] UrbanWorldProfile profile;
        [SerializeField] int seed = 11388;
        [SerializeField] int resolution = DefaultResolution;
        [SerializeField] float densityMultiplier = 1f;
        [SerializeField] bool includeTrees = true;
        [SerializeField] float detailDistance = 100f;
        [SerializeField] float treeDistance = 350f;
        [SerializeField] string status = "";
        Vector2 scroll;

        [MenuItem("Tools/Aftermath/Terrain Vegetation Baker")]
        static void Open() => GetWindow<AftermathTerrainVegetationBaker>("Terrain Vegetation");

        void OnEnable()
        {
            if (!profile)
            {
                profile = AssetDatabase.LoadAssetAtPath<UrbanWorldProfile>(DefaultProfile);
                if (!profile)
                {
                    var guids = AssetDatabase.FindAssets("t:UrbanWorldProfile");
                    if (guids.Length == 1)
                        profile = AssetDatabase.LoadAssetAtPath<UrbanWorldProfile>(AssetDatabase.GUIDToAssetPath(guids[0]));
                }
                var preset = AssetDatabase.LoadAssetAtPath<SandboxSettings>(DefaultPreset);
                if (preset) seed = preset.seed;
            }
            if (!terrain)
            {
                if (Selection.activeGameObject)
                    terrain = Selection.activeGameObject.GetComponent<Terrain>();
                if (!terrain && Terrain.activeTerrains.Length == 1)
                    terrain = Terrain.activeTerrains[0];
            }
        }

        void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.LabelField("Terrain vegetation test", EditorStyles.boldLabel);
            terrain = (Terrain)EditorGUILayout.ObjectField("Target terrain", terrain, typeof(Terrain), true);
            profile = (UrbanWorldProfile)EditorGUILayout.ObjectField("World Builder profile", profile, typeof(UrbanWorldProfile), false);
            var lib = profile ? profile.surfaceLibrary : null;
            var cfg = lib ? lib.decorations : null;
            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.ObjectField("Vegetation source", cfg, typeof(UrbanDecorationLibrary), false);
            if (!terrain)
                EditorGUILayout.HelpBox(Terrain.activeTerrains.Length == 0
                    ? "No terrain selected. The bake will create one flat 2,000 × 2,000 m terrain."
                    : "Select one of the existing terrains before baking.", MessageType.Info);
            else if (terrain.terrainData)
                EditorGUILayout.LabelField("Size", $"{terrain.terrainData.size.x:0} × {terrain.terrainData.size.z:0} m");
            seed = EditorGUILayout.IntField("Seed", seed);
            int[] choices = { 512, 1024, 2048, 4096 };
            resolution = EditorGUILayout.IntPopup("Detail resolution", resolution,
                new[] { "512", "1024", "2048 (recommended)", "4096 (high memory)" }, choices);
            densityMultiplier = EditorGUILayout.Slider("Density multiplier", densityMultiplier, 0.1f, 2f);
            if (terrain && terrain.terrainData)
                EditorGUILayout.LabelField("Detail cell", $"{terrain.terrainData.size.x / resolution:0.00} × {terrain.terrainData.size.z / resolution:0.00} m");
            else EditorGUILayout.LabelField("Detail cell", $"{WorldSize / resolution:0.00} m");
            detailDistance = EditorGUILayout.Slider("Detail draw distance (m)", detailDistance, 20, 250);
            includeTrees = EditorGUILayout.Toggle("Include registered trees", includeTrees);
            if (includeTrees)
                treeDistance = EditorGUILayout.Slider("Tree draw distance (m)", treeDistance, 50, 1000);

            EditorGUILayout.Space();
            int variants = cfg ? CollectDetails(cfg, seed).SumCount() : 0;
            EditorGUILayout.LabelField("Native detail layers", variants.ToString());
            EditorGUILayout.HelpBox(
                "One-time editor bake: current textures, weights, widths, scales, tints and approximate clustered densities. Native billboards replace the original flat grass meshes. No town exclusions, dirt decals or custom shader changes. Existing terrain data is copied, not overwritten.",
                MessageType.Info);
            if (resolution >= 4096)
                EditorGUILayout.HelpBox("4096 detail resolution is much more expensive. Start at 2048 or 1024 for this memory test.", MessageType.Warning);
            bool usable = cfg && cfg.enableDecorations && (variants > 0 || (includeTrees && cfg.enableTrees && ValidTrees(cfg).Count > 0));
            bool targetValid = terrain ? terrain.terrainData != null && !EditorUtility.IsPersistent(terrain) : Terrain.activeTerrains.Length == 0;
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode || !usable || !targetValid))
            {
                if (GUILayout.Button("Bake vegetation onto terrain", GUILayout.Height(34)))
                    Bake(lib, cfg);
            }

            if (!usable) EditorGUILayout.HelpBox("Select the World Builder profile with enabled vegetation and assigned artwork.", MessageType.Warning);
            if (!string.IsNullOrEmpty(status)) EditorGUILayout.HelpBox(status, MessageType.None);
            EditorGUILayout.EndScrollView();
        }

        sealed class DetailGroup
        {
            public UrbanDecorationLibrary.Category category;
            public int kind;
            public readonly List<DetailPrototype> prototypes = new List<DetailPrototype>();
            public readonly List<float> weights = new List<float>();
            public float total;
        }

        sealed class Groups : List<DetailGroup>
        {
            public int SumCount()
            {
                int n = 0;
                foreach (var g in this) n += g.prototypes.Count;
                return n;
            }
        }

        static Groups CollectDetails(UrbanDecorationLibrary cfg, int seed)
        {
            var result = new Groups();
            var cats = new[] { cfg.largeBushes, cfg.smallBushes, cfg.longGrass, cfg.shortGrass, cfg.weeds };
            for (int k = 0; k < cats.Length; k++)
            {
                var cat = cats[k];
                if (cat == null || !cat.enabled || cat.density <= 0 || cat.textures == null) continue;
                var group = new DetailGroup { category = cat, kind = k + 1 };
                var seen = new HashSet<Texture2D>();
                foreach (var tex in cat.textures)
                {
                    if (!tex || !seen.Add(tex)) continue;
                    var v = cat.variants == null ? null : Array.Find(cat.variants, x => x != null && x.texture == tex);
                    float weight = v == null ? 1f : Mathf.Max(0, v.weight);
                    if (weight <= 0) continue;
                    float size = v == null ? 1f : Mathf.Max(.05f, v.sizeMultiplier);
                    float w = Mathf.Max(.05f, cat.width) * size;
                    float h = w * tex.height / Mathf.Max(1f, tex.width);
                    float lo = Mathf.Max(.1f, Mathf.Min(cat.minScale, cat.maxScale));
                    float hi = Mathf.Max(lo, Mathf.Max(cat.minScale, cat.maxScale));
                    group.prototypes.Add(new DetailPrototype {
                        prototypeTexture = tex,
                        usePrototypeMesh = false,
                        renderMode = DetailRenderMode.GrassBillboard,
                        minWidth = w * lo, maxWidth = w * hi,
                        minHeight = h * lo, maxHeight = h * hi,
                        healthyColor = cat.tint, dryColor = cat.tint,
                        noiseSeed = unchecked(seed + (k + 1) * 101 + group.prototypes.Count)
                    });
                    group.weights.Add(weight);
                    group.total += weight;
                }
                if (group.total > 0) result.Add(group);
            }
            return result;
        }

        static uint Hash(int seed, int x, int z, int salt)
        {
            unchecked {
                uint h = (uint)seed;
                h = (h ^ (uint)x) * 16777619u;
                h = (h ^ (uint)z) * 16777619u;
                h = (h ^ (uint)salt) * 16777619u;
                h ^= h >> 16; h *= 0x7feb352du; h ^= h >> 15; h *= 0x846ca68bu;
                return h ^ (h >> 16);
            }
        }
        static float Rand(int seed, int x, int z, int salt) =>
            (Hash(seed, x, z, salt) & 0xffffffu) / 16777216f;

        static void Progress(string what, float progress)
        {
            if (EditorUtility.DisplayCancelableProgressBar("Aftermath terrain bake", what, Mathf.Clamp01(progress)))
                throw new OperationCanceledException();
        }

        // A native detail map stores instance counts, not GameObjects.
        // Independent stochastic rounding preserves the expected relative variant weights.
        static long BakeDetails(TerrainData data, UrbanDecorationLibrary cfg, Groups groups,
            int seed, int requestedResolution, float multiplier)
        {
            var all = new List<DetailPrototype>();
            foreach (var group in groups) all.AddRange(group.prototypes);
            // Clear any old prototype layout on the PRIVATE working copy.
            data.detailPrototypes = Array.Empty<DetailPrototype>();
            data.SetDetailScatterMode(DetailScatterMode.InstanceCountMode);
            data.SetDetailResolution(requestedResolution, PatchSize);
            data.detailPrototypes = all.ToArray();
            if (all.Count == 0) return 0;

            int nx = data.detailWidth, nz = data.detailHeight;
            float dx = data.size.x / nx, dz = data.size.z / nz, area = dx * dz;
            float scale = Mathf.Max(.05f, cfg.clusterSize);
            float ox = Rand(seed, 0, 0, 44) * 512, oz = Rand(seed, 0, 0, 45) * 512;
            // Cache noise once, and reuse a single integer layer for every prototype.
            var noise = new float[nz, nx];
            for (int z = 0; z < nz; z++)
            {
                if (z % 64 == 0) Progress("Calculating vegetation clusters", .10f * z / nz);
                for (int x = 0; x < nx; x++)
                    noise[z, x] = Mathf.Clamp01(Mathf.PerlinNoise((x + .5f) * dx / scale + ox, (z + .5f) * dz / scale + oz));
            }
            var map = new int[nz, nx];
            int layer = 0, cap = data.maxDetailScatterPerRes;
            long total = 0;
            foreach (var g in groups)
            {
                bool dense = g.kind >= 3 && cfg.denseGrass;
                int attempts = dense ? Mathf.Clamp(cfg.grassAttempts, 1, 12) : 1;
                // Open land has no hard-surface edges. Match the World Builder's open-land edge bias.
                float edgeFactor = Mathf.Lerp(1f, .65f, Mathf.Clamp01(g.category.edgeBias));
                for (int v = 0; v < g.prototypes.Count; v++, layer++)
                {
                    float fraction = g.weights[v] / g.total;
                    for (int z = 0; z < nz; z++)
                    {
                        if (z % 64 == 0) Progress($"Painting {g.prototypes[v].prototypeTexture.name} ({layer + 1}/{all.Count})",
                            .1f + .75f * (layer + z / (float)nz) / all.Count);
                        for (int x = 0; x < nx; x++)
                        {
                            float n = noise[z, x];
                            float cluster = dense
                                ? Mathf.Lerp(1, Mathf.SmoothStep(.45f, 2.4f, Mathf.InverseLerp(.2f, .8f, n)), Mathf.Clamp01(cfg.grassClusterStrength))
                                : Mathf.Lerp(1, Mathf.SmoothStep(.08f, 1.8f, Mathf.InverseLerp(.22f, .78f, n)), Mathf.Clamp01(cfg.clustering));
                            float chance = Mathf.Clamp01(g.category.density * cluster * edgeFactor);
                            if (dense && g.kind == 4) chance = Mathf.Max(chance, Mathf.Clamp01(cfg.grassCoverageFloor));
                            float expected = Mathf.Min(cap, chance * attempts * area * multiplier * fraction);
                            int count = Mathf.FloorToInt(expected);
                            if (Rand(seed, x, z, 2000 + layer) < expected - count) count++;
                            map[z, x] = count;
                            total += count;
                        }
                    }
                    data.SetDetailLayer(0, 0, layer, map);
                }
            }
            return total;
        }

        static List<UrbanDecorationLibrary.TreeVariant> ValidTrees(UrbanDecorationLibrary cfg)
        {
            var list = new List<UrbanDecorationLibrary.TreeVariant>();
            if (cfg.trees == null) return list;
            foreach (var t in cfg.trees)
                if (t != null && t.prefab && t.weight > 0 && t.prefab.GetComponentInChildren<MeshRenderer>(true))
                    list.Add(t);
            return list;
        }

        static int BakeTrees(TerrainData data, UrbanDecorationLibrary cfg, int seed)
        {
            var variants = ValidTrees(cfg);
            if (!cfg.enableTrees) variants.Clear();
            var prototypes = new List<TreePrototype>();
            var indices = new List<int>();
            var byPrefab = new Dictionary<GameObject, int>();
            float sum = 0;
            foreach (var v in variants)
            {
                if (!byPrefab.TryGetValue(v.prefab, out int index))
                {
                    index = prototypes.Count;
                    byPrefab.Add(v.prefab, index);
                    prototypes.Add(new TreePrototype { prefab = v.prefab, bendFactor = 0 });
                }
                indices.Add(index); sum += v.weight;
            }
            data.treeInstances = Array.Empty<TreeInstance>();
            data.treePrototypes = prototypes.ToArray();
            if (sum <= 0 || cfg.treeDensity <= 0) return 0;

            var trees = new List<TreeInstance>();
            float spacing = Mathf.Max(1f, cfg.treeSpacing);
            float clear = Mathf.Max(0, cfg.treeClearance);
            float lo = Mathf.Max(.1f, Mathf.Min(cfg.treeMinScale, cfg.treeMaxScale));
            float hi = Mathf.Max(lo, Mathf.Max(cfg.treeMinScale, cfg.treeMaxScale));
            var buckets = new Dictionary<Vector2Int, List<Vector2>>();
            int nx = Mathf.CeilToInt(data.size.x), nz = Mathf.CeilToInt(data.size.z);
            for (int z = 0; z < nz; z++)
            {
                if (z % 64 == 0) Progress("Planting native terrain trees", .85f + .12f * z / nz);
                for (int x = 0; x < nx; x++)
                {
                    if (Rand(seed, x, z, 3000) >= cfg.treeDensity) continue;
                    var p = new Vector2(x + Rand(seed, x, z, 3001), z + Rand(seed, x, z, 3002));
                    if (p.x < clear || p.y < clear || p.x >= data.size.x - clear || p.y >= data.size.z - clear) continue;
                    var key = new Vector2Int(Mathf.FloorToInt(p.x / spacing), Mathf.FloorToInt(p.y / spacing));
                    bool fit = true;
                    for (int bz = -1; bz <= 1 && fit; bz++)
                        for (int bx = -1; bx <= 1 && fit; bx++)
                            if (buckets.TryGetValue(key + new Vector2Int(bx, bz), out var nearby))
                                foreach (var prev in nearby)
                                    if ((prev - p).sqrMagnitude < spacing * spacing) { fit = false; break; }
                    if (!fit) continue;
                    float roll = Rand(seed, x, z, 3003) * sum;
                    int chosen = variants.Count - 1;
                    for (int i = 0; i < variants.Count; i++)
                    {
                        roll -= variants[i].weight;
                        if (roll < 0) { chosen = i; break; }
                    }
                    float scale = Mathf.Lerp(lo, hi, Rand(seed, x, z, 3004));
                    trees.Add(new TreeInstance {
                        prototypeIndex = indices[chosen],
                        position = new Vector3(p.x / data.size.x, 0, p.y / data.size.z),
                        widthScale = scale, heightScale = scale,
                        rotation = Rand(seed, x, z, 3005) * Mathf.PI * 2,
                        color = Color.white, lightmapColor = Color.white
                    });
                    if (!buckets.TryGetValue(key, out var bucket))
                        buckets.Add(key, bucket = new List<Vector2>());
                    bucket.Add(p);
                }
            }
            data.SetTreeInstances(trees.ToArray(), true);
            return trees.Count;
        }

        void Bake(UrbanSurfaceLibrary lib, UrbanDecorationLibrary cfg)
        {
            if (!EditorUtility.DisplayDialog("Bake terrain vegetation?",
                terrain ? "Create a new TerrainData asset with the baked vegetation and assign it to this terrain. The old TerrainData and World Builder settings are preserved."
                        : "Create one flat 2 km terrain and its baked vegetation in the current scene.",
                "Bake", "Cancel")) return;

            TerrainData work = null;
            TerrainLayer grassLayer = null;
            string assetPath = null;
            bool attached = false;
            try
            {
                bool creating = !terrain;
                work = creating ? new TerrainData() : Instantiate(terrain.terrainData);
                work.name = "Aftermath Terrain Vegetation";
                if (creating)
                {
                    work.heightmapResolution = 33;
                    work.size = new Vector3(WorldSize, 10f, WorldSize);
                    work.alphamapResolution = 4096;
                }
                // Preserve existing painted ground; initialise only an empty terrain.
                if ((work.terrainLayers == null || work.terrainLayers.Length == 0) && lib.grass && lib.grass.texture)
                {
                    grassLayer = new TerrainLayer {
                        name = "Aftermath Grass",
                        diffuseTexture = lib.grass.texture,
                        tileSize = Vector2.one * Mathf.Max(.05f, lib.grass.repeatWorldUnits)
                    };
                    work.terrainLayers = new[] { grassLayer };
                    int aw = work.alphamapWidth, ah = work.alphamapHeight;
                    // Explicitly paint one grass layer, using small strips instead of a 64 MB array.
                    const int rows = 128;
                    for (int z = 0; z < ah; z += rows)
                    {
                        Progress("Painting base grass surface", .02f * z / ah);
                        int height = Mathf.Min(rows, ah - z);
                        var strip = new float[height, aw, 1];
                        for (int y = 0; y < height; y++)
                            for (int x = 0; x < aw; x++) strip[y, x, 0] = 1f;
                        work.SetAlphamaps(0, z, strip);
                    }
                }

                var groups = CollectDetails(cfg, seed);
                long count = BakeDetails(work, cfg, groups, seed, resolution, densityMultiplier);
                int trees = includeTrees ? BakeTrees(work, cfg, seed) : work.treeInstanceCount;

                Progress("Saving terrain data", .98f);
                if (!AssetDatabase.IsValidFolder(Output))
                    AssetDatabase.CreateFolder("Assets/Aftermath", "TerrainTest");
                assetPath = AssetDatabase.GenerateUniqueAssetPath(Output + "/TerrainVegetation.asset");
                AssetDatabase.CreateAsset(work, assetPath);
                if (grassLayer) AssetDatabase.AddObjectToAsset(grassLayer, work);
                EditorUtility.SetDirty(work);
                AssetDatabase.SaveAssets();

                Undo.IncrementCurrentGroup();
                int undoGroup = Undo.GetCurrentGroup();
                Undo.SetCurrentGroupName("Bake Aftermath terrain vegetation");
                if (creating)
                {
                    var go = Terrain.CreateTerrainGameObject(work);
                    go.name = "Aftermath Terrain Test";
                    Undo.RegisterCreatedObjectUndo(go, "Create Aftermath terrain");
                    terrain = go.GetComponent<Terrain>();
                    terrain.transform.position = Vector3.zero;
                }
                else
                {
                    Undo.RecordObject(terrain, "Assign baked vegetation");
                    var collider = terrain.GetComponent<TerrainCollider>();
                    if (collider)
                    {
                        Undo.RecordObject(collider, "Assign baked terrain collider");
                        collider.terrainData = work;
                        PrefabUtility.RecordPrefabInstancePropertyModifications(collider);
                    }
                    terrain.terrainData = work;
                }
                attached = true;
                terrain.drawTreesAndFoliage = true;
                terrain.detailObjectDensity = 1f;
                terrain.detailObjectDistance = detailDistance;
                if (includeTrees)
                {
                    terrain.treeDistance = treeDistance;
                    terrain.treeBillboardDistance = Mathf.Min(150f, treeDistance);
                }
                terrain.Flush();
                PrefabUtility.RecordPrefabInstancePropertyModifications(terrain);
                EditorUtility.SetDirty(terrain);
                EditorSceneManager.MarkSceneDirty(terrain.gameObject.scene);
                Undo.CollapseUndoOperations(undoGroup);
                Selection.activeGameObject = terrain.gameObject;
                SceneView.RepaintAll();
                status = $"Baked {count:N0} detail instances across {groups.SumCount()} layers; {trees:N0} trees. " +
                    $"Actual detail resolution: {work.detailWidth} × {work.detailHeight}. Save the scene to keep the assignment.\n{assetPath}";
                Debug.Log("Aftermath: " + status);
            }
            catch (OperationCanceledException) { status = "Bake cancelled; no terrain assigned."; }
            catch (Exception ex) { status = "Bake failed: " + ex.Message; Debug.LogException(ex); }
            finally
            {
                if (!attached)
                {
                    if (!string.IsNullOrEmpty(assetPath) && AssetDatabase.LoadAssetAtPath<TerrainData>(assetPath))
                        AssetDatabase.DeleteAsset(assetPath);
                    if (work && !AssetDatabase.Contains(work)) DestroyImmediate(work);
                    if (grassLayer && !AssetDatabase.Contains(grassLayer)) DestroyImmediate(grassLayer);
                }
                EditorUtility.ClearProgressBar();
                Repaint();
            }
        }
    }
}
#endif
