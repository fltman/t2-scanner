using System;
using UnityEngine;
using Random = UnityEngine.Random;

namespace T2
{
    // Gör själva passthrough-bilden röd monokrom (Metas färgkarta: gråskala → 256 färger) och glitchar den.
    // Ingen fördröjning och fullt synfält, eftersom det är systemets egen passthrough som färgas.
    public class PassthroughFx : MonoBehaviour
    {
        public OVRPassthroughLayer layer;
        public bool Scanning;
        public float Glitch => glitch;
        public event Action<float> AmbientBurst;

        Color[] baseMap;
        readonly Color[] work = new Color[256];
        float glitch;
        float nextAmbient;
        float nextStyle;
        bool mapDirty;

        void Start()
        {
            baseMap = BuildMap();
            if (layer) layer.SetColorMap(baseMap);
            nextAmbient = Time.time + Random.Range(5f, 10f);
        }

        public void Burst(float amount) => glitch = Mathf.Max(glitch, Mathf.Clamp01(amount));

        void Update()
        {
            if (!layer) return;
            glitch = Mathf.MoveTowards(glitch, 0f, Time.deltaTime * 1.1f);
            if (Time.time > nextAmbient)
            {
                float a = Random.Range(0.15f, 0.4f);
                Burst(a);
                AmbientBurst?.Invoke(a);
                nextAmbient = Time.time + Random.Range(4f, 11f);
            }

            // Kantrendering: världen ritas med konturer medan den skannas, och blixtrar vid kraftiga glitchar
            bool edges = Scanning || glitch > 0.55f;
            if (layer.edgeRenderingEnabled != edges) layer.edgeRenderingEnabled = edges;
            if (edges)
                layer.edgeColor = Scanning
                    ? new Color(1f, 0.12f, 0.08f, 0.45f + 0.35f * Mathf.Sin(Time.time * 11f))
                    : new Color(1f, 0.95f, 0.9f, glitch);

            if (Time.time < nextStyle) return;
            nextStyle = Time.time + 1f / 15f;
            if (glitch > 0.08f && Random.value < glitch)
            {
                ApplyGlitchMap(Random.Range(0, 5));
                mapDirty = true;
            }
            else if (mapDirty)
            {
                layer.SetColorMap(baseMap);
                mapDirty = false;
            }
        }

        void ApplyGlitchMap(int mode)
        {
            int shift = Random.Range(40, 120);
            for (int i = 0; i < 256; i++)
            {
                switch (mode)
                {
                    case 0: work[i] = baseMap[255 - i]; break; // negativ
                    case 1: work[i] = baseMap[(i / 64) * 85]; break; // posterisering i fyra steg
                    case 2: work[i] = baseMap[Mathf.Min(255, i + shift)]; break; // överexponering
                    case 3: work[i] = (i / 24) % 2 == 0 ? baseMap[i] : baseMap[Mathf.Min(255, i * 2)]; break; // bandning
                    default: work[i] = Color.Lerp(baseMap[i], new Color(1f, 0.9f, 0.85f), Random.value * 0.6f); break; // brus
                }
            }
            layer.SetColorMap(work);
        }

        // Filmens röda ton: svart → mörkt blodrött → rött → rosavita högdagrar
        static Color[] BuildMap()
        {
            var stops = new (float t, Color c)[]
            {
                (0.00f, new Color(0.01f, 0f, 0f)),
                (0.30f, new Color(0.30f, 0.015f, 0.01f)),
                (0.62f, new Color(0.86f, 0.06f, 0.04f)),
                (0.86f, new Color(1f, 0.32f, 0.24f)),
                (1.00f, new Color(1f, 0.88f, 0.84f)),
            };
            var map = new Color[256];
            for (int i = 0; i < 256; i++)
            {
                float t = i / 255f;
                int k = 0;
                while (k < stops.Length - 2 && t > stops[k + 1].t) k++;
                float u = Mathf.InverseLerp(stops[k].t, stops[k + 1].t, t);
                map[i] = Color.Lerp(stops[k].c, stops[k + 1].c, u);
                map[i].a = 1f;
            }
            return map;
        }
    }
}
