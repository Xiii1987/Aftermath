using System;
using UnityEditor;
using UnityEngine;
using static Aftermath.Prototype.TownshipPlan;
using Use = Aftermath.Prototype.TownshipPlan.Use;

namespace Aftermath.Prototype.Editor
{
    internal static class TownshipPlanner
    {
        public static Chunk[] Build(Rules rules)
        {
            var rng = new System.Random(rules.seed);
            var map = new Use[Width, Width];
            int cx = rng.Next(17, 24) * 10, cy = rng.Next(17, 24) * 10;
            float Density(int x, int y)
            {
                float distance = Vector2.Distance(new Vector2(x,y), new Vector2(cx,cy));
                return rules.density * Mathf.Clamp01(1 - distance * rules.falloff / 230f);
            }

            void Street(int x, int y, int dx, int dy, Use road)
            {
                int length = Math.Abs(dx) + Math.Abs(dy);
                for (int i = 0; i <= length; i++, x += Math.Sign(dx), y += Math.Sign(dy))
                {
                    if ((uint)x >= Width || (uint)y >= Width) continue;
                    if (map[x,y] == Use.Green || (int)map[x,y] > (int)road) map[x,y] = road;
                }
            }

            // Shared through roads cross chunk boundaries before any estate is laid out.
            Street(cx, 0, 0, Width, Use.Arterial);
            Street(0, cy, Width, 0, Use.Arterial);
            for (int i = -4; i <= 4; i++)
            {
                if (i == 0) continue;
                int x = cx + i * 70 + rng.Next(-1,2) * 10;
                int y = cy + i * 70 + rng.Next(-1,2) * 10;
                Street(x, cy, 0, rng.Next(6,20)*10, Use.Secondary);
                Street(x, cy, 0, -rng.Next(6,20)*10, Use.Secondary);
                Street(cx, y, rng.Next(6,20)*10, 0, Use.Secondary);
                Street(cx, y, -rng.Next(6,20)*10, 0, Use.Secondary);
            }

            // Grow from connected junctions only. Vary orientation, bends and cul-de-sacs.
            for (int pass = 0; pass < 4; pass++)
            for (int y = 0; y < Width; y += 10)
            for (int x = 0; x < Width; x += 10)
            {
                if (map[x,y] == Use.Green || rng.NextDouble() >= Density(x,y)) continue;
                int sign = rng.Next(2)*2-1;
                int length = rng.Next(1,4)*10*sign;
                int bend = rng.Next(2)*20-10;
                bool horizontal = rng.Next(2)==0;
                int dx = horizontal ? length : 0, dy = horizontal ? 0 : length;
                Street(x,y,dx,dy,Use.Local);
                if (rng.Next(3)==0 || (uint)(x+dx)>=Width || (uint)(y+dy)>=Width) continue;
                Street(x+dx,y+dy,horizontal?0:bend,horizontal?bend:0,Use.Local);
            }

            // Allocate a frontage and up to four cells of depth on each available side.
            // Adjacent parallel streets 50m apart leave room for two rear gardens.
            for (int y = 0; y < Width; y++)
            for (int x = 0; x < Width; x++)
            {
                var road = map[x,y];
                if (road == Use.Green || (int)road > (int)Use.Local) continue;
                float d = Density(x,y);
                for (int side = 0; side < 4; side++)
                {
                    int dx = side==0 ? 1 : side==1 ? -1 : 0;
                    int dy = side==2 ? 1 : side==3 ? -1 : 0;
                    if (rng.NextDouble() >= Math.Min(1, d*1.6)) continue;
                    float retail = rules.shops * (road == Use.Local ? .2f : 3f) * d;
                    float industrial = rules.industry * (1-d);
                    float total = rules.housing + retail + industrial;
                    if (total <= 0) continue;
                    double pick = rng.NextDouble()*total;
                    Use zone = pick < rules.housing ? Use.Housing :
                        pick < rules.housing + retail ? Use.Shops : Use.Industry;
                    for (int step = 1; step <= 4; step++)
                    {
                        int a = x+dx*step, b = y+dy*step;
                        if ((uint)a>=Width || (uint)b>=Width || map[a,b]!=Use.Green) break;
                        map[a,b] = zone;
                    }
                }
            }

            var chunks = new Chunk[Across*Across];
            for (int i=0; i<chunks.Length; i++)
            {
                var chunk = chunks[i] = new Chunk();
                for (int j=0; j<chunk.cells.Length; j++)
                    chunk.cells[j] = (byte)map[i%Across*Cells+j%Cells, i/Across*Cells+j/Cells];
            }
            return chunks;
        }
    }

    internal sealed class TownshipPanel : ScriptableObject
    {
        [SerializeField] Rules draft = new Rules();
        [SerializeField] TownshipPlan plan;
        [SerializeField] int selected = 27;
        [SerializeField] bool close;
        Texture2D preview;
        Vector2 scroll;
        static readonly Color32[] Palette = {
            new Color32(58,85,63,255), new Color32(255,132,47,255),
            new Color32(255,212,89,255), new Color32(183,190,194,255),
            new Color32(155,109,86,255), new Color32(77,176,221,255),
            new Color32(177,137,207,255)
        };

        void OnDestroy()
        {
            if (preview) DestroyImmediate(preview);
            if (plan && !EditorUtility.IsPersistent(plan)) DestroyImmediate(plan);
        }

        void Show(TownshipPlan next)
        {
            if (next && (next.rules == null || next.chunks == null ||
                next.chunks.Length != Across*Across || Array.Exists(next.chunks, c =>
                    c == null || c.cells == null || c.cells.Length != Cells*Cells ||
                    Array.Exists(c.cells, v => v >= Palette.Length))))
            {
                EditorUtility.DisplayDialog("Township", "This plan is incomplete.", "OK");
                return;
            }
            OnDestroy();
            plan = next;
            if (plan) draft = JsonUtility.FromJson<Rules>(JsonUtility.ToJson(plan.rules));
        }

        public void Draw()
        {
            using var row = new EditorGUILayout.HorizontalScope();
            using (var controls = new EditorGUILayout.ScrollViewScope(scroll,GUILayout.Width(300)))
            {
                scroll = controls.scrollPosition;
                GUILayout.Label("Township   /   2 km × 2 km", EditorStyles.boldLabel);
                GUILayout.Label("8 × 8 chunks   •   250 m each   •   5 m cells");
                draft.seed = EditorGUILayout.IntField("Seed", draft.seed);
                draft.density = EditorGUILayout.Slider("Density", draft.density,0,1);
                draft.falloff = EditorGUILayout.Slider("Centre falloff", draft.falloff,0,1.5f);
                GUILayout.Label("Land use weights", EditorStyles.boldLabel);
                draft.housing = EditorGUILayout.IntSlider("Residential",draft.housing,0,100);
                draft.shops = EditorGUILayout.IntSlider("Commercial",draft.shops,0,100);
                draft.industry = EditorGUILayout.IntSlider("Industrial",draft.industry,0,100);
                if (GUILayout.Button("Generate mockup",GUILayout.Height(32)))
                {
                    var next = CreateInstance<TownshipPlan>();
                    next.hideFlags = HideFlags.HideAndDontSave;
                    next.rules = draft;
                    next.chunks = TownshipPlanner.Build(draft);
                    Show(next);
                    GUIUtility.ExitGUI();
                }
                var saved = (TownshipPlan)EditorGUILayout.ObjectField("Load plan",
                    plan && EditorUtility.IsPersistent(plan) ? plan : null,typeof(TownshipPlan),false);
                if (saved && saved != plan) { Show(saved); GUIUtility.ExitGUI(); }
                if (!plan) return;
                if (JsonUtility.ToJson(draft)!=JsonUtility.ToJson(plan.rules))
                    EditorGUILayout.HelpBox("Settings changed. Generate to apply. Save uses the displayed plan.",MessageType.Info);
                if (GUILayout.Button("Save displayed plan as new asset"))
                {
                    string path = EditorUtility.SaveFilePanelInProject("Save township","Township_"+plan.rules.seed,"asset","Choose a location");
                    if (!string.IsNullOrEmpty(path))
                    {
                        var copy = Instantiate(plan);
                        copy.hideFlags = HideFlags.None;
                        AssetDatabase.CreateAsset(copy,AssetDatabase.GenerateUniqueAssetPath(path));
                        AssetDatabase.SaveAssets();
                        Show(copy);
                        GUIUtility.ExitGUI();
                    }
                }
                GUILayout.Space(10);
                GUILayout.Label($"Seed {plan.rules.seed}   /   Chunk {selected+1}   ({selected%Across}, {selected/Across})", EditorStyles.boldLabel);
                close = GUILayout.Toggle(close,"Zoom to selected chunk","Button");
                var counts = new int[Palette.Length];
                foreach (byte v in plan.chunks[selected].cells) counts[v]++;
                for (int i=0;i<counts.Length;i++)
                {
                    var line = EditorGUILayout.GetControlRect();
                    EditorGUI.DrawRect(new Rect(line.x,line.y+2,14,14),Palette[i]);
                    line.xMin += 22;
                    EditorGUI.LabelField(line, ((Use)i).ToString(), (counts[i]/25f).ToString("0.0")+"%");
                }
                EditorGUILayout.HelpBox("Click a chunk to inspect its area mix. This preview leaves the baked world untouched.",MessageType.None);
            }
            if (!preview)
            {
                preview = new Texture2D(Width,Width,TextureFormat.RGBA32,false)
                    {filterMode=FilterMode.Point,hideFlags=HideFlags.HideAndDontSave};
                var pixels = new Color32[Width*Width];
                for (int i=0;i<pixels.Length;i++) pixels[i]=Palette[(int)plan.At(i%Width,i/Width)];
                preview.SetPixels32(pixels);
                preview.Apply(false,true);
            }
            var area = GUILayoutUtility.GetRect(1,10000,1,10000,GUILayout.ExpandWidth(true),GUILayout.ExpandHeight(true));
            float size = Mathf.Min(area.width,area.height), step = size/Across;
            if (size <= 0) return;
            var rect = new Rect(area.x,area.y,size,size);
            int col = selected%Across, r = selected/Across;
            GUI.DrawTextureWithTexCoords(rect,preview,close ?
                new Rect(col/(float)Across,r/(float)Across,1f/Across,1f/Across) : new Rect(0,0,1,1));
            if (close) return;
            for (int i=1;i<Across;i++)
            {
                EditorGUI.DrawRect(new Rect(rect.x+i*step,rect.y,1,size),Color.black);
                EditorGUI.DrawRect(new Rect(rect.x,rect.y+i*step,size,1),Color.black);
            }
            EditorGUI.DrawRect(new Rect(rect.x+col*step,rect.y+(Across-1-r)*step,step,step),new Color(1,1,1,.35f));
            var e = Event.current;
            if (e.type==EventType.MouseDown && e.button==0 && rect.Contains(e.mousePosition))
            {
                var p = (e.mousePosition-rect.position)/step;
                selected = (Across-1-(int)p.y)*Across+(int)p.x;
                e.Use();
                GUI.changed = true;
                if (EditorWindow.focusedWindow) EditorWindow.focusedWindow.Repaint();
            }
        }
    }
}
