using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace T2
{
    // Huvudlåst HUD i världsrymd-canvas. Koordinater anges som i referensbilderna: (x, y) från övre vänstra
    // hörnet av en 1600×1200-yta som täcker ~64° av synfältet. HudView är en dum ritare — T2App bestämmer innehållet.
    public class HudView : MonoBehaviour
    {
        public const float W = 1600f, H = 1200f;
        public float Glitch;

        static readonly Color Ink = new Color(1f, 0.96f, 0.94f, 1f);
        static readonly Color GhostInk = new Color(1f, 0.08f, 0.04f, 1f);
        const string GlitchChars = "#%&@$/\\|<>*+=?!01";

        class Line
        {
            public TextMeshProUGUI main, ghost;
            public RectTransform rt, grt;
            public Vector2 pos;
            public string full = "";
            public float t0, cps = 50f;
            public string shown;
        }

        readonly Dictionary<string, Line> lines = new Dictionary<string, Line>();
        RectTransform root;
        CanvasGroup group;
        Image menuPanel, menuBar, reticle, scanArcA, scanArcB;
        readonly List<Image> noise = new List<Image>();
        int frame;

        public void Build(Transform head, float distance = 1.5f, float hfov = 64f)
        {
            var go = new GameObject("HUD", typeof(RectTransform));
            go.transform.SetParent(head, false);
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 100;
            group = go.AddComponent<CanvasGroup>();
            group.interactable = false;
            group.blocksRaycasts = false;
            root = (RectTransform)go.transform;
            root.sizeDelta = new Vector2(W, H);
            float widthM = 2f * distance * Mathf.Tan(hfov * 0.5f * Mathf.Deg2Rad);
            root.localScale = Vector3.one * (widthM / W);
            root.localPosition = new Vector3(0f, 0f, distance);
            root.localRotation = Quaternion.identity;

            // Inga heltäckande lager: Quest lägger bildbufferten över passthrough med premultiplicerad alfa,
            // så ett svagt vitt lager över hela HUD-ytan blir ett grått dis med synlig kant (sett 2026-11-30).

            // Textblocken
            Text("tl1", 70, 64, 34, TextAlignmentOptions.TopLeft);
            Text("tl2", 70, 104, 21, TextAlignmentOptions.TopLeft);
            Text("l1", 592, 276, 34, TextAlignmentOptions.TopRight);
            Text("l2", 592, 336, 34, TextAlignmentOptions.TopRight);
            Text("l3", 592, 375, 34, TextAlignmentOptions.TopRight);
            for (int i = 0; i < 6; i++) Text("v" + i, 432, 600 + i * 39, 34, TextAlignmentOptions.TopRight);
            Text("r0", 1056, 192, 27, TextAlignmentOptions.TopLeft);
            Text("r1", 1056, 226, 34, TextAlignmentOptions.TopLeft);
            Text("a0", 1056, 456, 34, TextAlignmentOptions.TopLeft);
            Text("a0m", 1380, 456, 34, TextAlignmentOptions.TopLeft);
            Text("a1", 1056, 490, 20, TextAlignmentOptions.TopLeft);
            for (int i = 0; i < 5; i++) Text("a" + (i + 2), 1056, 512 + i * 33, 28, TextAlignmentOptions.TopLeft);
            Text("m0", 800, 112, 24, TextAlignmentOptions.Top);
            Text("m1", 800, 142, 38, TextAlignmentOptions.Top);
            Text("m2", 800, 192, 24, TextAlignmentOptions.Top);
            for (int i = 0; i < 6; i++) Text("b" + i, 110, 300 + i * 40, 28, TextAlignmentOptions.TopLeft);
            Text("st", 800, 1050, 34, TextAlignmentOptions.Top);
            Text("hint", 800, 1110, 18, TextAlignmentOptions.Top);

            // Svarsmeny: platta, markörbalk, text ovanpå
            menuPanel = Img("MenuPanel", 938, 724, 620, 236, new Color(0.16f, 0f, 0f, 0.72f));
            menuBar = Img("MenuBar", 950, 0, 596, 34, Ink);
            Text("o_h", 960, 742, 27, TextAlignmentOptions.TopLeft);
            Text("o_s", 960, 772, 20, TextAlignmentOptions.TopLeft);
            for (int i = 0; i < 4; i++) Text("o" + i, 960, 800 + i * 37, 27, TextAlignmentOptions.TopLeft);
            HideMenu();

            // Sikte
            var ring = RingSprite();
            reticle = Img("Reticle", 800 - 66, 600 - 66, 132, 132, new Color(Ink.r, Ink.g, Ink.b, 0.55f));
            reticle.sprite = ring;
            Img("CrossL", 800 - 100, 599, 70, 2.5f, new Color(Ink.r, Ink.g, Ink.b, 0.55f));
            Img("CrossR", 800 + 30, 599, 70, 2.5f, new Color(Ink.r, Ink.g, Ink.b, 0.55f));
            Img("CrossT", 799, 600 - 100, 2.5f, 70, new Color(Ink.r, Ink.g, Ink.b, 0.55f));
            Img("CrossB", 799, 600 + 30, 2.5f, 70, new Color(Ink.r, Ink.g, Ink.b, 0.55f));
            scanArcA = Arc("ArcA", ring);
            scanArcB = Arc("ArcB", ring);
            SetScanning(false);

            // Brusstreck för glitchar
            for (int i = 0; i < 7; i++)
            {
                var n = Img("Noise" + i, 0, 0, 200, 6, Ink);
                n.enabled = false;
                noise.Add(n);
            }
        }

        // --- Publikt API --------------------------------------------------------

        // Skriver fram texten tecken för tecken med start efter delay sekunder. cps <= 0 visar direkt.
        public void SetText(string id, string text, float delay = 0f, float cps = 50f)
        {
            if (!lines.TryGetValue(id, out var l)) return;
            text ??= "";
            l.full = text;
            l.t0 = Time.time + delay;
            l.cps = cps;
        }

        // Som SetText men startar inte om utskriften om texten redan står där.
        public void SetIfChanged(string id, string text, float cps = 0f)
        {
            if (lines.TryGetValue(id, out var l) && l.full == (text ?? "")) return;
            SetText(id, text, 0f, cps);
        }

        public bool IsTyping(string id) => lines.TryGetValue(id, out var l) && l.cps > 0 && (Time.time - l.t0) * l.cps < l.full.Length;

        public void ShowMenu(IList<string> options, int cursor, bool barVisible)
        {
            menuPanel.enabled = true;
            menuPanel.rectTransform.sizeDelta = new Vector2(620, 92 + options.Count * 37);
            SetIfChanged("o_h", "RESPONSE OPTIONS:");
            SetIfChanged("o_s", new string('*', 26));
            for (int i = 0; i < 4; i++) SetIfChanged("o" + i, i < options.Count ? options[i] : "");
            menuBar.enabled = barVisible && cursor >= 0;
            if (cursor >= 0)
            {
                menuBar.rectTransform.anchoredPosition = new Vector2(950 - W / 2, H / 2 - (796 + cursor * 37));
                for (int i = 0; i < 4; i++)
                    lines["o" + i].main.color = i == cursor && barVisible ? new Color(0.36f, 0f, 0f, 1f) : Ink;
            }
        }

        public void HideMenu()
        {
            if (menuPanel == null) return;
            menuPanel.enabled = false;
            menuBar.enabled = false;
            foreach (var id in new[] { "o_h", "o_s", "o0", "o1", "o2", "o3" })
            {
                SetText(id, "", 0, 0);
                lines[id].main.color = Ink;
            }
        }

        public void SetScanning(bool on)
        {
            scanArcA.enabled = on;
            scanArcB.enabled = on;
        }

        // --- Uppdatering ------------------------------------------------------------

        void Update()
        {
            float now = Time.time;
            float g = Glitch;
            frame++;

            // Text uppdateras i halva bildfrekvensen — TextMeshPro-ombyggen kostar på Quest
            if ((frame & 1) == 0)
            {
                foreach (var l in lines.Values)
                {
                    int n = l.cps <= 0 ? l.full.Length : Mathf.Clamp(Mathf.FloorToInt((now - l.t0) * l.cps), 0, l.full.Length);
                    string s = l.full.Substring(0, n);
                    if (n > 0 && n < l.full.Length) s += "_";
                    if (g > 0.3f && s.Length > 0 && Random.value < g * 0.45f) s = Corrupt(s, g);
                    if (s != l.shown)
                    {
                        l.shown = s;
                        l.main.text = s;
                        l.ghost.text = s;
                    }
                }
            }

            // Kromatisk skugga och ryck
            foreach (var l in lines.Values)
            {
                if (string.IsNullOrEmpty(l.shown)) continue;
                l.ghost.alpha = g * 0.85f;
                l.grt.anchoredPosition = l.pos + (g > 0.02f ? new Vector2(Random.Range(-1f, 1f) * 16f * g + 6f * g, Random.Range(-1f, 1f) * 3f * g) : Vector2.zero);
                l.rt.anchoredPosition = g > 0.15f && Random.value < g * 0.25f ? l.pos + new Vector2(Random.Range(-40f, 40f) * g, 0f) : l.pos;
            }

            // Hela HUD:en flimrar vid kraftiga glitchar
            group.alpha = g > 0.4f && Random.value < g * 0.35f ? Random.Range(0.25f, 0.85f) : 1f;

            // Brusstreck
            foreach (var n in noise)
            {
                bool on = g > 0.1f && Random.value < g * 0.5f;
                n.enabled = on;
                if (!on) continue;
                float w = Random.Range(60f, 600f) * (0.5f + g);
                n.rectTransform.sizeDelta = new Vector2(w, Random.Range(2f, 9f));
                n.rectTransform.anchoredPosition = new Vector2(Random.Range(-W / 2, W / 2 - w), Random.Range(-H / 2, H / 2));
                n.color = Random.value < 0.5f ? new Color(Ink.r, Ink.g, Ink.b, Random.Range(0.2f, 0.7f)) : new Color(1f, 0.1f, 0.05f, Random.Range(0.3f, 0.8f));
            }

            if (scanArcA.enabled)
            {
                scanArcA.rectTransform.localRotation = Quaternion.Euler(0, 0, -now * 320f);
                scanArcB.rectTransform.localRotation = Quaternion.Euler(0, 0, -now * 320f + 180f);
            }
        }

        static string Corrupt(string s, float g)
        {
            var sb = new StringBuilder(s);
            int count = 1 + Mathf.FloorToInt(g * s.Length * 0.15f);
            for (int i = 0; i < count; i++)
            {
                int k = Random.Range(0, sb.Length);
                if (sb[k] != ' ') sb[k] = GlitchChars[Random.Range(0, GlitchChars.Length)];
            }
            return sb.ToString();
        }

        // --- Byggstenar ---------------------------------------------------------------

        void Place(RectTransform rt, float x, float y, float w, float h, Vector2 pivot)
        {
            rt.SetParent(root, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = pivot;
            rt.sizeDelta = new Vector2(w, h);
            rt.anchoredPosition = new Vector2(x - W / 2, H / 2 - y);
        }

        Image Img(string name, float x, float y, float w, float h, Color c)
        {
            var img = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            Place(img.rectTransform, x, y, w, h, new Vector2(0, 1));
            img.color = c;
            img.raycastTarget = false;
            return img;
        }

        Image Arc(string name, Sprite ring)
        {
            var img = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            Place(img.rectTransform, 800, 600, 178, 178, new Vector2(0.5f, 0.5f));
            img.sprite = ring;
            img.type = Image.Type.Filled;
            img.fillMethod = Image.FillMethod.Radial360;
            img.fillAmount = 0.12f;
            img.color = Ink;
            img.raycastTarget = false;
            return img;
        }

        void Text(string id, float x, float y, float size, TextAlignmentOptions align)
        {
            Vector2 pivot = align == TextAlignmentOptions.TopRight ? new Vector2(1, 1) : align == TextAlignmentOptions.Top ? new Vector2(0.5f, 1) : new Vector2(0, 1);
            var l = new Line();
            l.ghost = MakeTmp(id + "_ghost", x, y, size, align, pivot, GhostInk);
            l.main = MakeTmp(id, x, y, size, align, pivot, Ink);
            l.ghost.alpha = 0f;
            l.rt = l.main.rectTransform;
            l.grt = l.ghost.rectTransform;
            l.pos = l.rt.anchoredPosition;
            lines[id] = l;
        }

        TextMeshProUGUI MakeTmp(string name, float x, float y, float size, TextAlignmentOptions align, Vector2 pivot, Color c)
        {
            var t = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
            Place(t.rectTransform, x, y, 760, size * 1.5f, pivot);
            t.fontSize = size;
            t.fontStyle = FontStyles.Bold;
            t.characterSpacing = 4f;
            t.alignment = align;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.overflowMode = TextOverflowModes.Overflow;
            t.color = c;
            t.raycastTarget = false;
            t.text = "";
            // Mjuk glöd runt texten, som fosfor
            t.fontMaterial.EnableKeyword("UNDERLAY_ON");
            t.fontMaterial.SetColor("_UnderlayColor", new Color(1f, 0.3f, 0.2f, 0.55f));
            t.fontMaterial.SetFloat("_UnderlaySoftness", 0.6f);
            t.fontMaterial.SetFloat("_UnderlayDilate", 0.25f);
            return t;
        }

        public static Sprite RingSprite()
        {
            const int S = 128;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color[S * S];
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    float r = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(S / 2f, S / 2f)) / (S / 2f);
                    float a = Mathf.Clamp01((r - 0.88f) / 0.03f) * Mathf.Clamp01((0.97f - r) / 0.03f);
                    px[y * S + x] = new Color(1, 1, 1, a);
                }
            tex.SetPixels(px);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, S, S), new Vector2(0.5f, 0.5f), 100f);
        }
    }
}
