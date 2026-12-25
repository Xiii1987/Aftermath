using UnityEngine;

namespace Aftermath.Prototype
{
    [ExecuteAlways, DisallowMultipleComponent, RequireComponent(typeof(Camera))]
    public sealed class AftermathCamera : MonoBehaviour
    {
        public const float DefaultPitch = 30f, DefaultYaw = 30f;
        [Header("Fixed orthographic view")]
        [Range(10f, 85f)] public float pitch = DefaultPitch;
        [Range(-180f, 180f)] public float yaw = DefaultYaw;
        // Preserve the old serialized distance as an opt-out / comparison mode.
        public const float MinimumViewDistance = 35f;
        public const float LegacyViewDistance = 400f;
        public const float BuildingClearance = 32f;
        [Tooltip("Move geometrically along the view axis as zoom changes. Orthographic framing does not change.")]
        public bool adaptiveDistance = true;
        [Min(MinimumViewDistance)] public float minimumAdaptiveDistance = MinimumViewDistance;
        [Min(MinimumViewDistance), Tooltip("Fixed distance used only when adaptive distance is disabled.")]
        public float distance = LegacyViewDistance;
        public Color background = new Color(.10f, .12f, .13f);
        [Header("Edit-mode preview (no Play required)")]
        public Vector2 previewTarget = new Vector2(125f, 125f);
        [Min(1f)] public float previewSize = 137.5f;
        [Header("Runtime orthographic zoom (half-height in world units)")]
        [Min(.1f)] public float minZoom = 4.6f, maxZoom = 162f, startZoom = 23f;
        [Min(.001f)] public float zoomSensitivity = .085f;
        [Min(.01f)] public float zoomSmoothTime = .12f;
        [Header("Runtime panning")]
        [Min(1f)] public float panSpeed = 25f;
        [Min(.01f)] public float panSmoothTime = .09f;
        public bool edgeScroll = false;
        [Min(1f)] public float edgePixels = 12f;

        [Header("Native terrain detail budget")]
        [Tooltip("In Play Mode, cap native detail distance and reduce density as the view grows. Does not change tree distance or baked maps.")]
        public bool adaptiveTerrainDetails = true;
        [Range(50f, 350f)] public float maxTerrainDetailDistance = 250f;
        [Range(0f, 1f)] public float closeTerrainDetailDensity = 1f;
        [Min(1f)] public float fullDetailZoom = 23f;
        [Min(1f)] public float fadeDetailZoom = 70f;

        Camera cachedCamera;
        Vector2 target, panVelocity, limits;
        float zoom, zoomTarget, zoomVelocity;
        bool previewDirty = true;
        float nextTerrainBudgetUpdate;
        const float DetailUpdateInterval = .25f;
        const float DetailDistanceStep = 16f;
        const float DetailDistancePadding = 15f;
        public Camera ViewCamera => cachedCamera != null ? cachedCamera : (cachedCamera = GetComponent<Camera>());
        public Vector2 Target => target;
        public float CurrentSize => zoom;
        public float Yaw => yaw;

        // One explicit gameplay camera for rendering, picking and GUI projection.
        // Other output-to-texture / other-display cameras are intentionally left alone.
        public static AftermathCamera Resolve(GameObject owner,Camera preferred,out bool addedRig)
        {
            var all=Object.FindObjectsByType<Camera>(FindObjectsInactive.Include,FindObjectsSortMode.InstanceID);
            bool Candidate(Camera c)=>c!=null&&c.gameObject.scene==owner.scene&&c.gameObject.activeInHierarchy&&c.cameraType==CameraType.Game&&c.targetTexture==null;
            Camera chosen=Candidate(preferred)?preferred:null;
            var main=Camera.main;
            if(chosen==null&&Candidate(main)&&main.GetComponent<AftermathCamera>()!=null)chosen=main;
            if(chosen==null)foreach(var c in all)if(Candidate(c)&&c.enabled&&c.GetComponent<AftermathCamera>()!=null){chosen=c;break;}
            if(chosen==null&&Candidate(main))chosen=main;
            if(chosen==null)foreach(var c in all)if(Candidate(c)&&c.enabled){chosen=c;break;}
            if(chosen==null){
                var go=new GameObject("Main Camera");
                if(go.scene!=owner.scene)UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go,owner.scene);
#if UNITY_EDITOR
                if(!Application.isPlaying)UnityEditor.Undo.RegisterCreatedObjectUndo(go,"Create gameplay camera");
#endif
                chosen=go.AddComponent<Camera>();
            }
#if UNITY_EDITOR
            if(!Application.isPlaying){UnityEditor.Undo.RecordObject(chosen,"Assign gameplay camera");UnityEditor.Undo.RecordObject(chosen.gameObject,"Tag gameplay camera");}
#endif
            chosen.enabled=true;chosen.gameObject.tag="MainCamera";
            var rig=chosen.GetComponent<AftermathCamera>();addedRig=rig==null;
            if(addedRig){
#if UNITY_EDITOR
                if(!Application.isPlaying)rig=UnityEditor.Undo.AddComponent<AftermathCamera>(chosen.gameObject);else
#endif
                rig=chosen.gameObject.AddComponent<AftermathCamera>();
            }
            foreach(var c in all){
                if(c==chosen||!Candidate(c)||!c.enabled||c.targetDisplay!=chosen.targetDisplay)continue;
                // Disable, never delete; the demo uses a single camera on its display.
#if UNITY_EDITOR
                if(!Application.isPlaying)UnityEditor.Undo.RecordObject(c,"Disable duplicate gameplay camera");
#endif
                c.enabled=false;
                if(c.gameObject!=chosen.gameObject){
                    var listener=c.GetComponent<AudioListener>();if(listener!=null&&listener.enabled){
#if UNITY_EDITOR
                        if(!Application.isPlaying)UnityEditor.Undo.RecordObject(listener,"Disable duplicate listener");
#endif
                        listener.enabled=false;
                    }
                }
                Debug.LogWarning("Aftermath: disabled additional scene camera '"+c.name+"' to keep world rendering and picking on '"+chosen.name+"'.",c);
            }
            return rig;
        }

        void OnEnable() { previewDirty = true; nextTerrainBudgetUpdate = 0f; }
        void OnValidate()
        {
            pitch = Mathf.Clamp(pitch, 10f, 85f);
            distance = Mathf.Max(MinimumViewDistance, distance);
            minimumAdaptiveDistance = Mathf.Max(MinimumViewDistance, minimumAdaptiveDistance);
            maxTerrainDetailDistance = Mathf.Clamp(maxTerrainDetailDistance, 50f, 350f);
            fullDetailZoom = Mathf.Max(1f, fullDetailZoom);
            fadeDetailZoom = Mathf.Max(fullDetailZoom + 1f, fadeDetailZoom);
            nextTerrainBudgetUpdate = 0f;
            previewSize = Mathf.Max(1f, previewSize);
            minZoom = Mathf.Max(.1f, minZoom);
            maxZoom = Mathf.Max(minZoom, maxZoom);
            startZoom = Mathf.Clamp(startZoom, minZoom, maxZoom);
            previewDirty = true;
        }
        void Update()
        {
            if (!Application.IsPlaying(gameObject) && previewDirty) ApplyPreview();
        }
        public void ConfigurePreview(Vector2 center, float size, bool firstSetup)
        {
            if (firstSetup) { previewTarget = center; previewSize = Mathf.Max(1f, size); }
            ApplyPreview();
        }
        public void ApplyPreview()
        {
            if (Application.IsPlaying(gameObject)) return;
            ViewCamera.rect = new Rect(0, 0, 1, 1);
            Apply(previewTarget, previewSize);
            previewDirty = false;
        }
        void Apply(Vector2 center, float size)
        {
            var cam = ViewCamera;
            cam.orthographic = true;
            cam.orthographicSize = Mathf.Max(.1f, size);
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = background;
            // In orthographic projection, translation on the viewing axis changes
            // depth only. Reserve clearance for the CURRENT footprint and roofs,
            // rather than paying for maximum zoom while looking at a single house.
            float clearanceSize = adaptiveDistance ? cam.orthographicSize : Mathf.Max(previewSize, maxZoom, size);
            float angle = Mathf.Clamp(pitch, 10f, 85f) * Mathf.Deg2Rad;
            float footprintDepth = clearanceSize / Mathf.Tan(angle);
            float safeDistance = CalculateViewDistance(clearanceSize, pitch,
                adaptiveDistance ? minimumAdaptiveDistance : distance);
            cam.nearClipPlane = .01f;
            cam.farClipPlane = Mathf.Max(1000f, safeDistance + Mathf.Max(500f, footprintDepth + BuildingClearance));
            var rotation = Quaternion.Euler(pitch, yaw, 0f);
            transform.SetPositionAndRotation(WorldPlane.ToWorld(center) - rotation * Vector3.forward * safeDistance, rotation);
        }
        // Closest ray depth at the bottom of the viewport and top of a
        // BuildingClearance-metre building remains at least 10 m.
        public static float CalculateViewDistance(float size, float pitchDegrees, float minimum)
        {
            float angle = Mathf.Clamp(pitchDegrees, 10f, 85f) * Mathf.Deg2Rad;
            float footprint = Mathf.Max(.1f, size) / Mathf.Tan(angle);
            return Mathf.Max(MinimumViewDistance, minimum, footprint + BuildingClearance / Mathf.Sin(angle) + 10f);
        }

        // Distance is measured from the real camera, not the focus point. Return
        // a bounded budget (x = metres, y = density). Wide views fade toward the
        // terrain's already-painted texture rather than requesting huge batches.
        public static Vector2 CalculateTerrainDetailBudget(float farthestGroundDistance, float size,
            float maximumDistance, float fullZoom, float fadeZoom, float closeDensity)
        {
            float cap = Mathf.Clamp(maximumDistance, 50f, 350f);
            float required = Mathf.Max(0f, farthestGroundDistance) + DetailDistancePadding;
            float zoomRatio = Mathf.Clamp01(Mathf.Max(1f, fullZoom) / Mathf.Max(1f, size));
            float zoomFade = 1f - Mathf.SmoothStep(0f, 1f,
                Mathf.InverseLerp(Mathf.Max(1f, fullZoom), Mathf.Max(fullZoom + 1f, fadeZoom), size));
            // Fade out before our maximum distance cuts through the frame.
            float coverageFade = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(cap * .8f, cap, required));
            float scale = zoomRatio * zoomRatio * zoomFade * coverageFade;
            // Quantise both controls so smooth zoom does not trigger a detail
            // batch rebuild for every pixel of movement.
            scale = Mathf.Floor(Mathf.Clamp01(scale) * 8f + .0001f) / 8f;
            float density = Mathf.Clamp01(closeDensity) * scale;
            float drawDistance = density > 0f
                ? Mathf.Min(cap, Mathf.Ceil(required / DetailDistanceStep) * DetailDistanceStep)
                : 0f;
            return new Vector2(drawDistance, density);
        }

        public Vector2 ApplyTerrainDetailBudget(Terrain terrain)
        {
            if (!terrain || !terrain.terrainData) return Vector2.zero;
            var cam = ViewCamera;
            if (!cam.orthographic) return new Vector2(terrain.detailObjectDistance, terrain.detailObjectDensity);
            // Intersect the four viewport corners with the flat terrain datum.
            // Unity's distance includes vertical separation as well as XY coverage.
            var plane = new Plane(Vector3.up, terrain.transform.position);
            float farthest = 0f;
            for (int y = 0; y <= 1; y++)
                for (int x = 0; x <= 1; x++)
                {
                    var ray = cam.ViewportPointToRay(new Vector3(x, y, 0f));
                    if (plane.Raycast(ray, out float hit))
                        farthest = Mathf.Max(farthest, Vector3.Distance(cam.transform.position, ray.GetPoint(hit)));
                    else farthest = Mathf.Max(farthest, maxTerrainDetailDistance);
                }
            var budget = CalculateTerrainDetailBudget(farthest, cam.orthographicSize, maxTerrainDetailDistance,
                fullDetailZoom, fadeDetailZoom, closeTerrainDetailDensity);
            // Lower settings first to avoid a temporary expensive combination.
            if (terrain.detailObjectDistance > budget.x) terrain.detailObjectDistance = budget.x;
            if (terrain.detailObjectDensity > budget.y) terrain.detailObjectDensity = budget.y;
            if (terrain.detailObjectDensity < budget.y) terrain.detailObjectDensity = budget.y;
            if (terrain.detailObjectDistance < budget.x) terrain.detailObjectDistance = budget.x;
            return budget;
        }

        void LateUpdate()
        {
            // Only the gameplay rig owns the runtime native detail budget.
            // The baker has an explicit edit-mode test-camera setup instead.
            if (!Application.IsPlaying(gameObject) || !adaptiveTerrainDetails || !ViewCamera.enabled
                || Time.unscaledTime < nextTerrainBudgetUpdate) return;
            nextTerrainBudgetUpdate = Time.unscaledTime + DetailUpdateInterval;
            var main = Camera.main;
            if (main && main != ViewCamera) return;
            foreach (var terrain in Terrain.activeTerrains)
            {
                if (!terrain || (ViewCamera.cullingMask & (1 << terrain.gameObject.layer)) == 0) continue;
                ApplyTerrainDetailBudget(terrain);
            }
        }

        public void Begin(Vector2 center, Vector2 worldLimits)
        {
            limits = worldLimits;
            zoom = zoomTarget = Mathf.Clamp(startZoom, minZoom, maxZoom);
            zoomVelocity = 0f;
            Focus(center);
        }
        public void Focus(Vector2 center)
        {
            target = center;
            panVelocity = Vector2.zero;
            ClampTarget();
            Apply(target, zoom);
        }
        void ClampTarget()
        {
            target.x = Mathf.Clamp(target.x, 0f, limits.x);
            target.y = Mathf.Clamp(target.y, 0f, limits.y);
        }
        public void Tick(float dt, bool allowInput, Rect mapRect)
        {
            Vector2 input = Vector2.zero;
            if (allowInput && Application.isFocused)
            {
                input.x = (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow) ? 1 : 0) - (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow) ? 1 : 0);
                input.y = (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow) ? 1 : 0) - (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow) ? 1 : 0);
                if (edgeScroll && !Input.GetMouseButton(2))
                {
                    Vector2 mouse = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
                    if (mapRect.Contains(mouse))
                    {
                        if (mouse.x - mapRect.xMin < edgePixels) input.x -= 1;
                        if (mapRect.xMax - mouse.x < edgePixels) input.x += 1;
                        if (mouse.y - mapRect.yMin < edgePixels) input.y += 1;
                        if (mapRect.yMax - mouse.y < edgePixels) input.y -= 1;
                    }
                }
            }
            input = Vector2.ClampMagnitude(input, 1f);
            Vector2 forward = WorldPlane.Forward(yaw), right = new Vector2(forward.y, -forward.x);
            Vector2 desired = (right * input.x + forward * input.y) * panSpeed * Mathf.Max(.25f, zoom / 23f);
            panVelocity = Vector2.Lerp(panVelocity, desired, 1f - Mathf.Exp(-dt / Mathf.Max(.01f, panSmoothTime)));
            target += panVelocity * dt;
            ClampTarget();
            zoomTarget = Mathf.Clamp(zoomTarget, minZoom, maxZoom);
            zoom = Mathf.SmoothDamp(zoom, zoomTarget, ref zoomVelocity, zoomSmoothTime, Mathf.Infinity, dt);
            Apply(target, zoom);
        }
        public void Scroll(float delta)
        {
            zoomTarget = Mathf.Clamp(zoomTarget * Mathf.Exp(delta * zoomSensitivity), minZoom, maxZoom);
        }
        public bool TryGroundPoint(Vector2 gui, out Vector2 point)
        {
            Ray ray = ViewCamera.ScreenPointToRay(new Vector3(gui.x, Screen.height - gui.y, 0f));
            if (new Plane(Vector3.up, Vector3.zero).Raycast(ray, out float distanceToGround))
            {
                point = WorldPlane.ToLogical(ray.GetPoint(distanceToGround));
                return true;
            }
            point = default;
            return false;
        }
        public void Drag(Vector2 previousGui, Vector2 currentGui)
        {
            if (TryGroundPoint(previousGui, out var previous) && TryGroundPoint(currentGui, out var current))
                Focus(target + previous - current);
        }
    }
}
