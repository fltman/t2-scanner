using System.Collections.Generic;
using Meta.XR;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace T2
{
    // Boxar runt målen, förankrade i rummet. Varje box projiceras från passthrough-kamerans exakta pose
    // i tagningsögonblicket (PassthroughCameraAccess.ViewportPointToRay), så riktningen stämmer.
    // Djupet: personer uppskattas från boxens vinkelhöjd (~1,7 m lång), allt annat läggs på 2 m.
    public class TargetMarkers : MonoBehaviour
    {
        public PassthroughCameraAccess cam;
        public float Glitch;

        static readonly Color Ink = new Color(1f, 0.96f, 0.94f, 1f);
        static Sprite ring;

        class Marker
        {
            public RectTransform rt;
            public CanvasGroup cg;
            public float appearAt;
            public Vector3 basePos;
            public bool blink;
        }

        readonly List<Marker> markers = new List<Marker>();

        public void Clear()
        {
            foreach (var m in markers) if (m.rt) Destroy(m.rt.gameObject);
            markers.Clear();
        }

        public void Show(ScanResult r, Pose pose, int primary, bool missionTarget)
        {
            Clear();
            if (!cam || !cam.IsPlaying) return;
            ring ??= HudView.RingSprite();
            var fwd = pose.rotation * Vector3.forward;
            for (int i = 0; i < r.targets.Count; i++)
            {
                var t = r.targets[i];
                float y0 = t.box[0] / 1000f, x0 = t.box[1] / 1000f, y1 = t.box[2] / 1000f, x1 = t.box[3] / 1000f;
                float depth = 2f;
                bool wholePerson = t.kind == "person" && t.label != "CHILD" && y0 > 0.02f && y1 < 0.98f;
                if (wholePerson)
                {
                    var top = cam.ViewportPointToRay(new Vector2((x0 + x1) * 0.5f, 1f - y0), pose).direction;
                    var bottom = cam.ViewportPointToRay(new Vector2((x0 + x1) * 0.5f, 1f - y1), pose).direction;
                    float angle = Vector3.Angle(top, bottom) * Mathf.Deg2Rad;
                    if (angle > 0.01f) depth = 1.7f / (2f * Mathf.Tan(angle * 0.5f));
                }
                depth = Mathf.Clamp(depth, 0.5f, 6f);

                Vector3 P(float vx, float vy)
                {
                    var d = cam.ViewportPointToRay(new Vector2(vx, vy), pose).direction;
                    return pose.position + d * (depth / Mathf.Max(0.05f, Vector3.Dot(d, fwd)));
                }

                var tl = P(x0, 1f - y0);
                var tr = P(x1, 1f - y0);
                var bl = P(x0, 1f - y1);
                var br = P(x1, 1f - y1);
                float w = Vector3.Distance(tl, tr) * 1000f, h = Vector3.Distance(tl, bl) * 1000f; // mm
                var center = (tl + tr + bl + br) * 0.25f;
                bool isPrimary = i == primary;
                markers.Add(Build(t, isPrimary, isPrimary && missionTarget, center, pose.rotation, w, h, depth, 0.35f + i * 0.3f));
            }
        }

        Marker Build(Target t, bool primary, bool missionTarget, Vector3 pos, Quaternion rot, float w, float h, float depth, float delay)
        {
            var go = new GameObject("Marker " + t.label, typeof(RectTransform));
            go.transform.SetParent(transform, false);
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            var cg = go.AddComponent<CanvasGroup>();
            cg.alpha = 0f;
            cg.interactable = false;
            cg.blocksRaycasts = false;
            var rt = (RectTransform)go.transform;
            rt.sizeDelta = new Vector2(w, h);
            rt.position = pos;
            rt.rotation = rot;
            rt.localScale = Vector3.one * 0.001f; // 1 enhet = 1 mm

            float th = Mathf.Max(1.5f, depth * 2.2f); // linjebredd växer med avståndet så att den ser lika tjock ut
            float font = depth * 24f;

            if (primary)
            {
                float L = Mathf.Min(w, h) * 0.2f;
                foreach (var (sx, sy) in new[] { (-1, 1), (1, 1), (-1, -1), (1, -1) })
                {
                    Bar(rt, sx * (w / 2 - L / 2), sy * h / 2, L, th);
                    Bar(rt, sx * w / 2, sy * (h / 2 - L / 2), th, L);
                }
                float R = Mathf.Clamp(Mathf.Min(w, h) * 0.18f, depth * 25f, depth * 80f);
                var ringImg = Bar(rt, 0, 0, R * 2, R * 2);
                ringImg.sprite = ring;
                Bar(rt, 0, 0, R * 2.8f, th * 0.7f);
                Bar(rt, 0, 0, th * 0.7f, R * 2.8f);
                if (missionTarget) Label(rt, "MISSION TARGET", -w / 2, h / 2 + font * 0.3f, font, new Vector2(0, 0));
            }
            else
            {
                float dash = depth * 30f, gap = depth * 18f;
                for (float x = -w / 2; x < w / 2; x += dash + gap)
                {
                    float seg = Mathf.Min(dash, w / 2 - x);
                    Bar(rt, x + seg / 2, h / 2, seg, th * 0.75f);
                    Bar(rt, x + seg / 2, -h / 2, seg, th * 0.75f);
                }
                for (float y = -h / 2; y < h / 2; y += dash + gap)
                {
                    float seg = Mathf.Min(dash, h / 2 - y);
                    Bar(rt, -w / 2, y + seg / 2, th * 0.75f, seg);
                    Bar(rt, w / 2, y + seg / 2, th * 0.75f, seg);
                }
                string sub = t.visual.Count > 0 ? $"\n<size=75%>{t.visual[0]}</size>" : "";
                Label(rt, $"VISUAL: {t.label}{sub}", -w / 2, h / 2 + font * 0.3f, font, new Vector2(0, 0));
            }
            if (t.threat != "NONE") Label(rt, $"THREAT: {t.threat}", -w / 2, -h / 2 - font * 0.3f, font, new Vector2(0, 1));

            return new Marker { rt = rt, cg = cg, appearAt = Time.time + delay, basePos = pos, blink = t.threat == "HIGH" };
        }

        static Image Bar(RectTransform parent, float cx, float cy, float w, float h)
        {
            var img = new GameObject("bar", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            var r = img.rectTransform;
            r.SetParent(parent, false);
            r.sizeDelta = new Vector2(w, h);
            r.anchoredPosition = new Vector2(cx, cy);
            img.color = Ink;
            img.raycastTarget = false;
            return img;
        }

        static void Label(RectTransform parent, string text, float x, float y, float size, Vector2 pivot)
        {
            var t = new GameObject("label", typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
            var r = t.rectTransform;
            r.SetParent(parent, false);
            r.pivot = pivot;
            r.sizeDelta = new Vector2(size * 20f, size * 3f);
            r.anchoredPosition = new Vector2(x, y);
            t.fontSize = size;
            t.fontStyle = FontStyles.Bold;
            t.characterSpacing = 4f;
            t.alignment = pivot.y > 0.5f ? TextAlignmentOptions.TopLeft : TextAlignmentOptions.BottomLeft;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.color = Ink;
            t.raycastTarget = false;
            t.text = text;
        }

        void Update()
        {
            float now = Time.time;
            foreach (var m in markers)
            {
                if (!m.rt) continue;
                float k = Mathf.Clamp01((now - m.appearAt) / 0.25f);
                m.cg.alpha = m.blink && Mathf.FloorToInt(now * 4f) % 2 == 1 ? k * 0.3f : k;
                m.rt.localScale = Vector3.one * 0.001f * (1f + (1f - k) * 0.15f);
                var jitter = Glitch > 0.2f && Random.value < Glitch * 0.3f ? m.rt.right * (Random.Range(-0.03f, 0.03f) * Glitch) : Vector3.zero;
                m.rt.position = m.basePos + jitter;
            }
        }
    }
}
