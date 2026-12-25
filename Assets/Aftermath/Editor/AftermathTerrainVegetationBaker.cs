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
        [SerializeField] float detailDistance = 192f;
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
            EditorGUILayout.LabelField("Terrain surface & vegetation test", EditorStyles.boldLabel);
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
            bool targetValid = terrain ? terrain.terrainData != null && !EditorUtility.IsPersistent(terrain) : Terrain.activeTerrains.Length == 0;
            var surfaceSources = CollectSurfaces(lib);
            bool hasGrass = surfaceSources.Count > 0 && surfaceSources[0].surface == lib.grass;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Surface textures", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.ObjectField("Surface source", lib, typeof(UrbanSurfaceLibrary), false);
            EditorGUILayout.LabelField("Available Terrain Layers", surfaceSources.Count.ToString());
            if (hasGrass)
                EditorGUILayout.HelpBox("Register textured World Builder surfaces as Terrain Layers. Fill the entire splatmap with grass; other layers are available but unpainted. Existing details and trees are preserved.", MessageType.Info);
            else
                EditorGUILayout.HelpBox("Assign a grass texture in the World Builder surface library first.", MessageType.Warning);
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode || !hasGrass || !targetValid))
            {
                if (GUILayout.Button("Bake surface textures (grass only)", GUILayout.Height(34)))
                    Bake(lib, cfg, true);
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Vegetation", EditorStyles.boldLabel);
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
                "One-time editor bake: current textures, weights, widths, scales, tints and approximate clustered densities. Native billboards replace the original flat grass meshes. No town exclusions or dirt decals. Lighting is configured separately below. Existing terrain data is copied, not overwritten.",
                MessageType.Info);
            if (resolution >= 4096)
                EditorGUILayout.HelpBox("4096 detail resolution is much more expensive. Start at 2048 or 1024 for this memory test.", MessageType.Warning);
            bool usable = cfg && cfg.enableDecorations && (variants > 0 || (includeTrees && cfg.enableTrees && ValidTrees(cfg).Count > 0));
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode || !usable || !targetValid))
            {
                if (GUILayout.Button("Bake vegetation onto terrain", GUILayout.Height(34)))
                    Bake(lib, cfg, false);
            }

            if (!usable) EditorGUILayout.HelpBox("Select the World Builder profile with enabled vegetation and assigned artwork.", MessageType.Warning);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Terrain test camera", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Set up the Game view at normal orthographic zoom and enable native density scaling on existing vegetation prototypes. The gameplay camera automatically adjusts detail distance and density in Play Mode. Scene view uses its own camera.", MessageType.Info);
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode || !terrain || !targetValid))
            {
                if (GUILayout.Button("Set up adaptive test camera", GUILayout.Height(30)))
                    SetupTestCamera();
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Aftermath lighting", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Use the shared Aftermath lighting shader for the terrain surface and Unity's native camera-facing details. The billboard shader setting is URP-wide; no vegetation or terrain data is regenerated.", MessageType.Info);
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode || !terrain || !targetValid))
            {
                EditorGUILayout.LabelField("Lighting", Aftermath.Stylise.EditorTools.TerrainLightingSetup.IsApplied(terrain) ? "Aftermath" : "Default / other");
                if (GUILayout.Button("Apply Aftermath terrain lighting", GUILayout.Height(30)))
                    status = Aftermath.Stylise.EditorTools.TerrainLightingSetup.Apply(terrain, false);
                if (GUILayout.Button("Restore Unity terrain lighting"))
                    status = Aftermath.Stylise.EditorTools.TerrainLightingSetup.Apply(terrain, true);
            }
            if (!string.IsNullOrEmpty(status)) EditorGUILayout.HelpBox(status, MessageType.None);
            EditorGUILayout.EndScrollView();
        }

        void SetupTestCamera()
        {
            if (!terrain || !terrain.terrainData) return;
            if (!EditorUtility.DisplayDialog("Set up terrain test camera?",
                "Centre the Game view on this terrain at normal gameplay zoom. Enable density scaling on its existing native detail prototypes without changing density maps. The selected TerrainData asset is updated in place; the original vegetation bake is not repeated.",
                "Set up", "Cancel")) return;
            try
            {
                // Reduce a previously excessive manual distance BEFORE enabling or
                // refreshing any detail prototypes to protect the editor's memory.
                Undo.RecordObject(terrain, "Set terrain test view budget");
                terrain.detailObjectDistance = Mathf.Min(terrain.detailObjectDistance, 192f);
                var data = terrain.terrainData;
                var prototypes = data.detailPrototypes;
                bool changed = false;
                foreach (var prototype in prototypes)
                    if (prototype != null && !prototype.useDensityScaling)
                    {
                        prototype.useDensityScaling = true;
                        changed = true;
                    }
                if (changed)
                {
                    // The Unity terrain inspector also updates this array to edit
                    // detail settings. Preserve order/count, never reset detail maps.
                    // Do not snapshot the entire large TerrainData into Undo.
                    data.detailPrototypes = prototypes;
                    EditorUtility.SetDirty(data);
                }
                var rig = AftermathCamera.Resolve(terrain.gameObject, null, out _);
                Undo.RecordObject(rig, "Configure adaptive terrain camera");
                Undo.RecordObject(rig.ViewCamera, "Configure terrain camera projection");
                Undo.RecordObject(rig.transform, "Position terrain camera");
                rig.adaptiveDistance = true;
                rig.adaptiveTerrainDetails = true;
                Vector3 center = terrain.transform.position + new Vector3(data.size.x * .5f, 0, data.size.z * .5f);
                rig.ConfigurePreview(WorldPlane.ToLogical(center), rig.startZoom, true);
                var budget = rig.ApplyTerrainDetailBudget(terrain);
                EditorUtility.SetDirty(terrain);
                EditorUtility.SetDirty(rig);
                EditorUtility.SetDirty(rig.ViewCamera);
                EditorSceneManager.MarkSceneDirty(terrain.gameObject.scene);
                AssetDatabase.SaveAssets();
                SceneView.RepaintAll();
                status = $"Test Game view configured. Detail distance {budget.x:0} m, density {budget.y:P0}. Existing detail maps and trees preserved.";
                Debug.Log("Aftermath: " + status);
            }
            catch (Exception ex)
            {
                status = "Terrain test camera setup failed: " + ex.Message;
                Debug.LogException(ex);
            }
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
                        useDensityScaling = true,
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

        sealed class SurfaceSource
        {
            public string name;
            public UrbanSurfaceDefinition surface;
            public Texture2D texture;
        }

        static List<SurfaceSource> CollectSurfaces(UrbanSurfaceLibrary lib)
        {
            var sources = new List<SurfaceSource>();
            if (!lib) return sources;
            var seen = new HashSet<UrbanSurfaceDefinition>();
            void Add(string name, UrbanSurfaceDefinition surface)
            {
                if (!surface || seen.Contains(surface)) return;
                var texture = surface.texture;
                // Fall back to the first assigned tile variant only if the base artwork is missing.
                if (!texture && surface.tileVariants != null)
                    foreach (var variant in surface.tileVariants)
                        if (variant) { texture = variant; break; }
                if (!texture) return;
                seen.Add(surface);
                sources.Add(new SurfaceSource { name = name, surface = surface, texture = texture });
            }

            // Stable order: grass at index zero, then the core World Builder surfaces.
            Add("Grass", lib.grass);
            Add("Asphalt", lib.asphalt);
            Add("Pavement", lib.pavement);
            Add("Kerb", lib.kerb);
            Add("Concrete", lib.concrete);
            Add("Soil", lib.soil);
            if (lib.additionalSurfaces != null)
                foreach (var surface in lib.additionalSurfaces)
                    if (surface) Add(surface.name, surface);
            if (lib.plotMappings != null)
                foreach (var mapping in lib.plotMappings)
                    if (mapping != null && mapping.surface) Add(mapping.surface.name, mapping.surface);
            return sources;
        }

        internal static void BakeSurfaces(TerrainData data, UrbanSurfaceLibrary lib, List<TerrainLayer> created, List<string> newLayerPaths, string output=Output)
        {
            var sources = CollectSurfaces(lib);
            if (sources.Count == 0 || sources[0].surface != lib.grass)
                throw new InvalidOperationException("World Builder grass surface needs assigned artwork.");

            // Create native TerrainLayer assets before assigning the array.
            if (!AssetDatabase.IsValidFolder(output))
                AssetDatabase.CreateFolder("Assets/Aftermath", "TerrainTest");
            string layerFolder = output + "/SurfaceLayers";
            if (!AssetDatabase.IsValidFolder(layerFolder))
                AssetDatabase.CreateFolder(output, "SurfaceLayers");

            var available = new List<TerrainLayer>();
            foreach (var guid in AssetDatabase.FindAssets("t:TerrainLayer", new[] { layerFolder }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var existing = AssetDatabase.LoadAssetAtPath<TerrainLayer>(path);
                if (existing && path.EndsWith(".terrainlayer", StringComparison.OrdinalIgnoreCase))
                    available.Add(existing);
            }

            foreach (var source in sources)
            {
                if (!EditorUtility.IsPersistent(source.texture))
                    throw new InvalidOperationException("Surface texture is not a saved project asset: " + source.name);

                string layerName = "Aftermath " + source.name;
                Vector2 tileSize = Vector2.one * Mathf.Max(.05f, source.surface.repeatWorldUnits);
                // Reuse only an unchanged layer. Changed settings get a new asset
                // so that previously baked terrain copies stay intact.
                var layer = available.Find(x => x && !created.Contains(x) && x.name == layerName
                    && x.diffuseTexture == source.texture && x.tileSize == tileSize);
                if (!layer)
                {
                    layer = new TerrainLayer { name = layerName, diffuseTexture = source.texture, tileSize = tileSize };
                    var safe = layerName.ToCharArray();
                    for (int i = 0; i < safe.Length; i++)
                        if (!char.IsLetterOrDigit(safe[i]) && safe[i] != ' ' && safe[i] != '-' && safe[i] != '_')
                            safe[i] = '_';
                    string path = AssetDatabase.GenerateUniqueAssetPath(layerFolder + "/" + new string(safe) + ".terrainlayer");
                    newLayerPaths.Add(path);
                    // Include the transient object in cleanup if asset creation throws.
                    created.Add(layer);
                    AssetDatabase.CreateAsset(layer, path);
                    var saved = AssetDatabase.LoadAssetAtPath<TerrainLayer>(path);
                    if (!saved || !EditorUtility.IsPersistent(saved) || saved.diffuseTexture != source.texture)
                        throw new InvalidOperationException("Could not save Terrain Layer: " + source.name);
                    created[created.Count - 1] = saved;
                    available.Add(saved);
                }
                else created.Add(layer);
            }

            AssetDatabase.SaveAssets();
            data.terrainLayers = created.ToArray();
            var assigned = data.terrainLayers;
            if (assigned.Length != sources.Count)
                throw new InvalidOperationException("Terrain Layer count did not match the World Builder surfaces.");
            for (int i = 0; i < assigned.Length; i++)
                if (!assigned[i] || !EditorUtility.IsPersistent(assigned[i]) || assigned[i].diffuseTexture != sources[i].texture)
                    throw new InvalidOperationException("Terrain Layer assignment failed: " + sources[i].name);

            // Terrain alphamaps are [z, x, layer]. All non-grass weights stay exactly zero.
            // Bound the temporary strip to roughly 16 MiB even with many custom surfaces.
            int aw = data.alphamapWidth, ah = data.alphamapHeight, count = created.Count;
            int rows = Mathf.Clamp((4 * 1024 * 1024) / (aw * count), 1, 128);
            float[,,] MakeStrip(int height)
            {
                var strip = new float[height, aw, count];
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < aw; x++) strip[y, x, 0] = 1f;
                return strip;
            }

            var fullStrip = MakeStrip(rows);
            for (int z = 0; z < ah; z += rows)
            {
                Progress("Painting grass splatmap", .08f * z / ah);
                int height = Mathf.Min(rows, ah - z);
                data.SetAlphamaps(0, z, height == rows ? fullStrip : MakeStrip(height));
            }
        }

        void Bake(UrbanSurfaceLibrary lib, UrbanDecorationLibrary cfg, bool surfacesOnly)
        {
            string message = surfacesOnly
                ? (terrain ? "Replace the surface layers and paint grass across a new copy of this TerrainData. Existing vegetation, heightmap and original asset are preserved."
                           : "Create a flat 2 km terrain, register World Builder textures and paint grass. No vegetation will be generated.")
                : (terrain ? "Create a new TerrainData asset with the baked vegetation and assign it to this terrain. Existing surface paint, original TerrainData and World Builder settings are preserved."
                           : "Create one flat 2 km terrain with grass surface and baked vegetation in the current scene.");
            if (!EditorUtility.DisplayDialog(surfacesOnly ? "Bake terrain surface textures?" : "Bake terrain vegetation?",
                message, "Bake", "Cancel")) return;

            TerrainData work = null;
            var surfaceLayers = new List<TerrainLayer>();
            var newLayerPaths = new List<string>();
            string assetPath = null;
            bool attached = false;
            try
            {
                bool creating = !terrain;
                work = creating ? new TerrainData() : Instantiate(terrain.terrainData);
                work.name = surfacesOnly ? "Aftermath Terrain Surfaces" : "Aftermath Terrain Vegetation";
                if (creating)
                {
                    work.heightmapResolution = 33;
                    work.size = new Vector3(WorldSize, 10f, WorldSize);
                    work.alphamapResolution = 4096;
                }
                // The explicit surface-only action repaints the copy. A normal vegetation
                // rebuild preserves existing paint; a new/blank terrain gets the imported layers.
                var sources = CollectSurfaces(lib);
                bool canPaintGrass = sources.Count > 0 && sources[0].surface == lib.grass;
                if (surfacesOnly || (canPaintGrass && (work.terrainLayers == null || work.terrainLayers.Length == 0)))
                    BakeSurfaces(work, lib, surfaceLayers, newLayerPaths);

                Groups groups = null;
                long count = 0;
                int trees = work.treeInstanceCount;
                if (!surfacesOnly)
                {
                    groups = CollectDetails(cfg, seed);
                    count = BakeDetails(work, cfg, groups, seed, resolution, densityMultiplier);
                    if (includeTrees) trees = BakeTrees(work, cfg, seed);
                }

                Progress("Saving terrain data", .98f);
                if (!AssetDatabase.IsValidFolder(Output))
                    AssetDatabase.CreateFolder("Assets/Aftermath", "TerrainTest");
                assetPath = AssetDatabase.GenerateUniqueAssetPath(Output + (surfacesOnly ? "/TerrainSurfaces.asset" : "/TerrainVegetation.asset"));
                AssetDatabase.CreateAsset(work, assetPath);
                EditorUtility.SetDirty(work);
                AssetDatabase.SaveAssets();
                if (surfaceLayers.Count > 0)
                {
                    var savedLayers = work.terrainLayers;
                    if (savedLayers.Length != surfaceLayers.Count)
                        throw new InvalidOperationException("Saved TerrainData lost surface layers.");
                    for (int i = 0; i < savedLayers.Length; i++)
                        if (!savedLayers[i] || savedLayers[i] != surfaceLayers[i] || !savedLayers[i].diffuseTexture
                            || !AssetDatabase.GetAssetPath(savedLayers[i]).EndsWith(".terrainlayer", StringComparison.OrdinalIgnoreCase))
                            throw new InvalidOperationException("Saved TerrainData contains a missing or invalid surface layer.");
                }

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
                if (!surfacesOnly)
                {
                    terrain.drawTreesAndFoliage = true;
                    terrain.detailObjectDensity = 1f;
                    terrain.detailObjectDistance = detailDistance;
                    if (includeTrees)
                    {
                        terrain.treeDistance = treeDistance;
                        terrain.treeBillboardDistance = Mathf.Min(150f, treeDistance);
                    }
                }
                terrain.Flush();
                PrefabUtility.RecordPrefabInstancePropertyModifications(terrain);
                EditorUtility.SetDirty(terrain);
                EditorSceneManager.MarkSceneDirty(terrain.gameObject.scene);
                Undo.CollapseUndoOperations(undoGroup);
                Selection.activeGameObject = terrain.gameObject;
                SceneView.RepaintAll();
                status = surfacesOnly
                    ? $"Imported {surfaceLayers.Count} terrain layers; grass covers the entire {work.alphamapWidth} × {work.alphamapHeight} splatmap. Existing vegetation preserved. Save the scene to keep the assignment.\n{assetPath}"
                    : $"Baked {count:N0} detail instances across {groups.SumCount()} layers; {trees:N0} trees. " +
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
                    foreach (var path in newLayerPaths)
                        if (AssetDatabase.LoadAssetAtPath<TerrainLayer>(path))
                            AssetDatabase.DeleteAsset(path);
                    foreach (var layer in surfaceLayers)
                        if (layer && !AssetDatabase.Contains(layer)) DestroyImmediate(layer);
                }
                EditorUtility.ClearProgressBar();
                Repaint();
            }
        }
    }
}
#endif
