using System;
using System.Collections;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

namespace T2
{
    // Headsetet pratar direkt med OpenRouter. Nyckeln bakas in vid bygget (Resources/t2_secrets.json,
    // som skrivs av T2Build från miljövariabeln och tas bort efteråt) och finns aldrig i repot.
    public class OpenRouterClient
    {
        const string Url = "https://openrouter.ai/api/v1/chat/completions";
        public const string DefaultModel = "google/gemini-3.1-flash-lite"; // ~2 s, bra boxar (mätt 2026-11-30)

        readonly string key;
        public readonly string Model;
        bool reasoningRejected;

        public bool HasKey => !string.IsNullOrEmpty(key);

        OpenRouterClient(string key, string model)
        {
            this.key = key;
            Model = string.IsNullOrEmpty(model) ? DefaultModel : model;
        }

        public static OpenRouterClient FromResources()
        {
            var ta = Resources.Load<TextAsset>("t2_secrets");
            if (ta == null) return new OpenRouterClient("", null);
            try
            {
                var j = JObject.Parse(ta.text);
                return new OpenRouterClient((string)j["openrouter_key"], (string)j["model"]);
            }
            catch (Exception e)
            {
                Debug.LogError("[T2] t2_secrets.json kunde inte läsas: " + e.Message);
                return new OpenRouterClient("", null);
            }
        }

        public IEnumerator Scan(byte[] jpg, string mission, string missionTarget, Action<ScanResult> ok, Action<string> fail)
        {
            string prompt = string.IsNullOrEmpty(mission)
                ? "Analyze this frame. No active mission."
                : $"Analyze this frame. ACTIVE MISSION: {mission}. Mission target to look for: {missionTarget}.";
            var user = new JArray(
                new JObject { ["type"] = "text", ["text"] = prompt },
                new JObject { ["type"] = "image_url", ["image_url"] = new JObject { ["url"] = "data:image/jpeg;base64," + Convert.ToBase64String(jpg) } });
            string content = null, err = null;
            yield return Chat(Prompts.ScanSystem, user, "t2_scan", Prompts.ScanSchema, c => content = c, e => err = e);
            if (err != null) { fail(err); yield break; }
            ScanResult r;
            try { r = Sanitize(JsonConvert.DeserializeObject<ScanResult>(StripFences(content))); }
            catch (Exception e) { fail("parse: " + e.Message); yield break; }
            ok(r);
        }

        public IEnumerator Mission(byte[] wav, Action<MissionResult> ok, Action<string> fail)
        {
            var user = new JArray(
                new JObject { ["type"] = "text", ["text"] = "Parse this spoken mission." },
                new JObject { ["type"] = "input_audio", ["input_audio"] = new JObject { ["data"] = Convert.ToBase64String(wav), ["format"] = "wav" } });
            string content = null, err = null;
            yield return Chat(Prompts.MissionSystem, user, "t2_mission", Prompts.MissionSchema, c => content = c, e => err = e);
            if (err != null) { fail(err); yield break; }
            MissionResult m;
            try { m = JsonConvert.DeserializeObject<MissionResult>(StripFences(content)); }
            catch (Exception e) { fail("parse: " + e.Message); yield break; }
            m.mission = Up(m.mission, 32);
            m.quip = Up(m.quip, 44);
            m.target = (m.target ?? "").Trim();
            m.heard = (m.heard ?? "").Trim();
            ok(m);
        }

        IEnumerator Chat(string system, JArray userContent, string schemaName, string schemaJson, Action<string> ok, Action<string> fail)
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                var body = new JObject
                {
                    ["model"] = Model,
                    ["messages"] = new JArray(
                        new JObject { ["role"] = "system", ["content"] = system },
                        new JObject { ["role"] = "user", ["content"] = userContent }),
                    ["response_format"] = new JObject
                    {
                        ["type"] = "json_schema",
                        ["json_schema"] = new JObject { ["name"] = schemaName, ["strict"] = true, ["schema"] = JObject.Parse(schemaJson) },
                    },
                    ["temperature"] = 0.7,
                    // Tankarna räknas mot taket, så det får inte vara snålt
                    ["max_tokens"] = 4000,
                };
                // Minimalt tänkande ger lägst latens. Vissa modeller vägrar parametern — då ett varv till utan den.
                if (!reasoningRejected) body["reasoning"] = new JObject { ["effort"] = "minimal" };

                using var req = new UnityWebRequest(Url, "POST");
                req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body.ToString(Formatting.None)));
                req.downloadHandler = new DownloadHandlerBuffer();
                req.SetRequestHeader("Authorization", "Bearer " + key);
                req.SetRequestHeader("Content-Type", "application/json");
                req.SetRequestHeader("X-Title", "T2 Scanner");
                req.timeout = 30;
                yield return req.SendWebRequest();

                string text = req.downloadHandler.text ?? "";
                if (req.responseCode == 400 && !reasoningRejected && text.IndexOf("reasoning", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    reasoningRejected = true;
                    continue;
                }
                if (req.result != UnityWebRequest.Result.Success)
                {
                    fail($"HTTP {req.responseCode}: {Trunc(text, 300)}");
                    yield break;
                }
                string content = null;
                try { content = (string)JObject.Parse(text)["choices"]?[0]?["message"]?["content"]; }
                catch (Exception e) { fail("svar: " + e.Message); yield break; }
                if (string.IsNullOrEmpty(content)) { fail("tomt svar från modellen"); yield break; }
                ok(content);
                yield break;
            }
            fail("modellen avvisade reasoning-parametern");
        }

        // Modellen följer schemat, men intervall och längder kontrolleras ändå.
        static ScanResult Sanitize(ScanResult r)
        {
            r ??= new ScanResult();
            r.targets = (r.targets ?? new System.Collections.Generic.List<Target>()).Take(5).ToList();
            foreach (var t in r.targets)
            {
                var b = t.box != null && t.box.Length == 4 ? t.box.Select(v => Mathf.Clamp(v, 0, 1000)).ToArray() : new[] { 400, 400, 600, 600 };
                if (b[2] < b[0]) (b[0], b[2]) = (b[2], b[0]);
                if (b[3] < b[1]) (b[1], b[3]) = (b[3], b[1]);
                t.box = b;
                t.label = Up(t.label, 24);
                if (t.label.Length == 0) t.label = "UNKNOWN";
                t.visual = (t.visual ?? new System.Collections.Generic.List<string>()).Take(4).Select(s => Up(s, 24)).ToList();
                t.threat = t.threat is "LOW" or "MODERATE" or "HIGH" ? t.threat : "NONE";
                t.match = Mathf.Clamp(t.match, 0f, 0.99f);
            }
            r.responses = (r.responses ?? new System.Collections.Generic.List<string>()).Take(4).Select(s => Up(s, 32)).ToList();
            r.primary = Mathf.Clamp(r.primary, 0, Mathf.Max(0, r.targets.Count - 1));
            r.pick = Mathf.Clamp(r.pick, 0, Mathf.Max(0, r.responses.Count - 1));
            r.scene = Up(r.scene, 28);
            if (r.scene.Length == 0) r.scene = "UNCLASSIFIED";
            r.assessment = Up(r.assessment, 44);
            r.missionLine = Up(r.missionLine, 44);
            if (r.missionIndex < 0 || r.missionIndex >= r.targets.Count) { r.missionIndex = -1; r.missionFound = false; }
            r.sfx = r.sfx is "match" or "threat" or "data" ? r.sfx : "lock";
            return r;
        }

        static string Up(string s, int n)
        {
            s = (s ?? "").Trim().ToUpperInvariant();
            return s.Length > n ? s.Substring(0, n) : s;
        }

        static string StripFences(string s)
        {
            s = s.Trim();
            if (s.StartsWith("```"))
            {
                int nl = s.IndexOf('\n');
                s = nl >= 0 ? s.Substring(nl + 1) : s;
                if (s.EndsWith("```")) s = s.Substring(0, s.Length - 3);
            }
            return s.Trim();
        }

        static string Trunc(string s, int n) => s.Length > n ? s.Substring(0, n) : s;
    }
}
