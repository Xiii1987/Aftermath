using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Aftermath.Prototype
{
    internal sealed class CharacterAnimationPreviewWindow : EditorWindow
    {
        private enum PreviewMode { Profile, SheetAsImported, AllFourSheetRows }

        private static readonly string[] Directions = { "S", "SE", "E", "NE", "N", "NW", "W", "SW" };
        private static readonly Color GroundColor = new Color(.3f, .78f, 1f, .8f);
        private static readonly Vector2 SurvivorAnchor = new Vector2(.5f, .035f);

        [SerializeField] private PreviewMode mode;
        [SerializeField] private CharacterVisualProfile profile;
        [SerializeField] private Texture2D sheet;
        [SerializeField] private int direction;
        [SerializeField] private int frame;
        [SerializeField] private bool idle;
        [SerializeField] private bool onionSkin;
        [SerializeField] private bool guides = true;
        [SerializeField] private float speed = 1f;

        private CharacterVisualProfile.DirectionFrames[] sheetFrames;
        private string sheetError;
        private bool playing;
        private double playbackStart;
        private int startingFrame;
        private Vector2 scroll;

        [MenuItem("Window/Aftermath Utilities/Characters/Animation Preview", false, 15)]
        private static void Open()
        {
            var window = GetWindow<CharacterAnimationPreviewWindow>("Animation Preview");
            window.minSize = new Vector2(400f, 460f);
            window.UseSelection();
        }

        private void OnEnable()
        {
            ReloadSheet();
            EditorApplication.update += UpdatePlayback;
            EditorApplication.projectChanged += RefreshAssets;
        }

        private void OnDisable()
        {
            EditorApplication.update -= UpdatePlayback;
            EditorApplication.projectChanged -= RefreshAssets;
        }

        private void UseSelection()
        {
            var selected = Selection.activeObject;
            if (selected is CharacterVisualProfile visualProfile)
            {
                profile = visualProfile;
                mode = PreviewMode.Profile;
            }
            else if (selected is Texture2D || selected is Sprite)
            {
                sheet = AssetDatabase.LoadAssetAtPath<Texture2D>(AssetDatabase.GetAssetPath(selected));
                mode = PreviewMode.SheetAsImported;
                ReloadSheet();
            }
            ResetPlayback();
        }

        private void RefreshAssets()
        {
            ReloadSheet();
            ResetPlayback();
            Repaint();
        }

        private void ReloadSheet()
        {
            sheetFrames = null;
            sheetError = null;
            if (sheet == null) return;
            var sprites = AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GetAssetPath(sheet))
                .OfType<Sprite>().ToArray();
            CharacterProfileBuilder.TryMap(sprites, out sheetFrames, out sheetError);
        }

        private CharacterVisualProfile.DirectionFrames CurrentDirection
        {
            get
            {
                var directions = mode == PreviewMode.Profile ? (profile == null ? null : profile.directions) : sheetFrames;
                return directions != null && direction < directions.Length ? directions[direction] : null;
            }
        }

        private int FrameCount(CharacterVisualProfile.DirectionFrames data)
        {
            if (data == null) return 0;
            if (idle) return data.idle == null ? 0 : 1;
            int count = data.walk?.Length ?? 0;
            return mode == PreviewMode.AllFourSheetRows ? count + 1 : count;
        }

        private Sprite GetFrame(CharacterVisualProfile.DirectionFrames data, int index)
        {
            if (idle) return data.idle;
            if (mode != PreviewMode.AllFourSheetRows) return data.walk[index];
            return index == 0 ? data.idle : data.walk[index - 1];
        }

        private void ResetPlayback()
        {
            frame = 0;
            RestartClock();
        }

        private void RestartClock()
        {
            playbackStart = EditorApplication.timeSinceStartup;
            startingFrame = frame;
        }

        private void UpdatePlayback()
        {
            if (!playing || idle) return;
            int count = FrameCount(CurrentDirection);
            if (count < 2) return;
            float fps = mode == PreviewMode.Profile && profile != null ? profile.walkFramesPerSecond : 10f;
            double elapsed = (EditorApplication.timeSinceStartup - playbackStart) * Mathf.Max(.1f, fps) * speed;
            int next = (startingFrame + (int)(elapsed % count)) % count;
            if (next == frame) return;
            frame = next;
            Repaint();
        }

        private void OnGUI()
        {
            using (var view = new EditorGUILayout.ScrollViewScope(scroll))
            {
                scroll = view.scrollPosition;
                DrawSource();
                direction = Mathf.Clamp(direction, 0, Directions.Length - 1);
                int nextDirection = GUILayout.Toolbar(direction, Directions);
                if (nextDirection != direction)
                {
                    direction = nextDirection;
                    ResetPlayback();
                }
                var data = CurrentDirection;
                int count = FrameCount(data);
                if (count == 0)
                {
                    EditorGUILayout.HelpBox(SourceMessage(), MessageType.Info);
                    return;
                }
                frame = Mathf.Clamp(frame, 0, count - 1);
                DrawPlayback(count);
                var sprite = GetFrame(data, frame);
                var canvas = GUILayoutUtility.GetRect(100f, 285f, GUILayout.ExpandWidth(true));
                DrawPreview(canvas, data, sprite, count);
                DrawPoseStrip(data, count);
                if (sprite != null)
                {
                    Vector2 anchor = Anchor(sprite);
                    EditorGUILayout.LabelField(sprite.name, EditorStyles.boldLabel);
                    EditorGUILayout.LabelField(
                        $"Slice {sprite.rect.width:0} × {sprite.rect.height:0} px    |    Ground anchor {anchor.x:0.##}, {anchor.y:0.##} px from bottom left");
                }
            }
        }

        private string SourceMessage()
        {
            if (mode == PreviewMode.Profile)
                return profile == null ? "Choose a Character Visual Profile." : "No frames assigned for this direction and pose.";
            return sheetError ?? "Choose a sprite sheet sliced into eight columns and four rows.";
        }

        private void DrawSource()
        {
            EditorGUI.BeginChangeCheck();
            mode = (PreviewMode)EditorGUILayout.EnumPopup("Preview source", mode);
            if (mode == PreviewMode.Profile)
                profile = (CharacterVisualProfile)EditorGUILayout.ObjectField("Profile", profile, typeof(CharacterVisualProfile), false);
            else
                sheet = (Texture2D)EditorGUILayout.ObjectField("Sprite sheet", sheet, typeof(Texture2D), false);
            if (EditorGUI.EndChangeCheck())
            {
                if (mode != PreviewMode.Profile) idle = false;
                ReloadSheet();
                ResetPlayback();
            }
            if (GUILayout.Button("Load Project Selection")) UseSelection();
            if (mode != PreviewMode.Profile)
                EditorGUILayout.HelpBox(
                    mode == PreviewMode.SheetAsImported
                        ? "The profile importer uses row 1 for idle and rows 2–4 for walking."
                        : "Comparison preview loops rows 1–4 and uses the custom pivot for Male_Walk_8x4.",
                    MessageType.Info);
        }

        private void DrawPlayback(int count)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                string[] poses = { "Walk", "Idle" };
                using (new EditorGUI.DisabledScope(mode == PreviewMode.AllFourSheetRows))
                {
                    bool nextIdle = GUILayout.Toolbar(idle ? 1 : 0, poses, GUILayout.Width(110f)) == 1;
                    if (nextIdle != idle)
                    {
                        idle = nextIdle;
                        ResetPlayback();
                        GUIUtility.ExitGUI();
                    }
                }
                using (new EditorGUI.DisabledScope(idle || count < 2))
                {
                    if (GUILayout.Button(playing ? "Pause" : "Play", GUILayout.Width(62f)))
                    {
                        playing = !playing;
                        RestartClock();
                    }
                    if (GUILayout.Button("◀", GUILayout.Width(29f))) SetFrame((frame + count - 1) % count);
                    if (GUILayout.Button("▶", GUILayout.Width(29f))) SetFrame((frame + 1) % count);
                }
                onionSkin = GUILayout.Toggle(onionSkin, "Previous pose");
                guides = GUILayout.Toggle(guides, "Guides");
            }
            float nextSpeed = EditorGUILayout.Slider("Playback speed", speed, .1f, 2f);
            if (!Mathf.Approximately(speed, nextSpeed))
            {
                speed = nextSpeed;
                RestartClock();
            }
        }

        private void SetFrame(int index)
        {
            playing = false;
            frame = index;
            RestartClock();
        }

        private Vector2 Anchor(Sprite sprite)
        {
            if (mode == PreviewMode.Profile && profile.useSpritePivots) return sprite.pivot;
            Vector2 normalized = SurvivorAnchor;
            if (mode == PreviewMode.Profile) normalized = profile.footAnchor;
            if (mode == PreviewMode.AllFourSheetRows) normalized = new Vector2(.5f, .0625f);
            return new Vector2(Mathf.Clamp01(normalized.x) * sprite.rect.width,
                Mathf.Clamp01(normalized.y) * sprite.rect.height);
        }

        private void DrawPreview(Rect area, CharacterVisualProfile.DirectionFrames data, Sprite sprite, int count)
        {
            EditorGUI.DrawRect(area, new Color(.15f, .17f, .19f));
            if (sprite == null)
            {
                GUI.Label(area, "Missing sprite in this frame", EditorStyles.centeredGreyMiniLabel);
                return;
            }
            var reference = mode == PreviewMode.Profile && profile.directions?.Length > 0
                ? profile.directions[0]?.idle : data.idle;
            if (reference == null) reference = sprite;
            float screenPixelsPerUnit = Mathf.Min(area.width * .78f / reference.rect.width,
                area.height * .77f / reference.rect.height) * reference.pixelsPerUnit;
            var origin = new Vector2(area.center.x, area.yMax - area.height * .13f);

            GUI.BeginGroup(area);
            var localOrigin = origin - area.position;
            if (onionSkin && count > 1)
                DrawPose(GetFrame(data, (frame + count - 1) % count), localOrigin, screenPixelsPerUnit, .32f);
            DrawPose(sprite, localOrigin, screenPixelsPerUnit, 1f);
            if (guides)
            {
                EditorGUI.DrawRect(new Rect(0, localOrigin.y, area.width, 1), GroundColor);
                EditorGUI.DrawRect(new Rect(localOrigin.x, localOrigin.y - 9, 1, 18), GroundColor);
            }
            GUI.EndGroup();
        }

        private void DrawPose(Sprite sprite, Vector2 origin, float screenPixelsPerUnit, float opacity)
        {
            if (sprite == null) return;
            float zoom = screenPixelsPerUnit / sprite.pixelsPerUnit;
            var anchor = Anchor(sprite);
            var dest = new Rect(origin.x - anchor.x * zoom,
                origin.y - (sprite.rect.height - anchor.y) * zoom, sprite.rect.width * zoom, sprite.rect.height * zoom);
            DrawSprite(sprite, dest, opacity);
        }

        private static void DrawSprite(Sprite sprite, Rect dest, float opacity)
        {
            if (Event.current.type != EventType.Repaint) return;
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(AssetDatabase.GetAssetPath(sprite));
            if (texture == null) return;
            var rect = sprite.rect;
            var uv = new Rect(rect.x / texture.width, rect.y / texture.height,
                rect.width / texture.width, rect.height / texture.height);
            var previousColor = GUI.color;
            GUI.color = new Color(1, 1, 1, opacity);
            GUI.DrawTextureWithTexCoords(dest, texture, uv, true);
            GUI.color = previousColor;
        }

        private void DrawPoseStrip(CharacterVisualProfile.DirectionFrames data, int count)
        {
            EditorGUILayout.LabelField(idle ? "Idle pose" : "Walk frames in playback order", EditorStyles.miniBoldLabel);
            for (int first = 0; first < count; first += 6)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    for (int index = first; index < Mathf.Min(first + 6, count); index++)
                    {
                        var box = GUILayoutUtility.GetRect(50f, 67f, GUILayout.ExpandWidth(true));
                        if (GUI.Button(box, GUIContent.none)) SetFrame(index);
                        var sprite = GetFrame(data, index);
                        if (sprite != null)
                        {
                            float scale = Mathf.Min((box.width - 6f) / sprite.rect.width, 45f / sprite.rect.height);
                            var image = new Rect(box.center.x - sprite.rect.width * scale / 2, box.y + 3,
                                sprite.rect.width * scale, sprite.rect.height * scale);
                            DrawSprite(sprite, image, 1f);
                        }
                        if (index == frame) EditorGUI.DrawRect(new Rect(box.x, box.yMax - 2, box.width, 2), GroundColor);
                        GUI.Label(new Rect(box.x, box.yMax - 19, box.width, 16),
                            idle ? "Idle" : (index + 1).ToString(), EditorStyles.centeredGreyMiniLabel);
                    }
                }
            }
        }
    }
}
