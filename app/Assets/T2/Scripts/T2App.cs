using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Meta.XR;
using UnityEngine;
#if UNITY_ANDROID
using UnityEngine.Android;
#endif
using Random = UnityEngine.Random;

namespace T2
{
    // Huvudlogik: tillstånd, kontroller, skanning och röstuppdrag.
    //   Kontroller: avtryckare = skanna · håll A/X = definiera uppdrag · B/Y = autoskanning · spakklick = avbryt uppdrag
    //   Händer:     nyp = skanna · nyp och håll = definiera uppdrag
    public class T2App : MonoBehaviour
    {
        public PassthroughCameraAccess cam;
        public OVRPassthroughLayer passthrough;
        public Transform head;

        const string CameraPermission = "horizonos.permission.HEADSET_CAMERA";

        enum Phase { Boot, Idle, Scanning, Result, Error, Listening, Parsing }

        HudView hud;
        TargetMarkers markers;
        PassthroughFx fx;
        Sfx sfx;
        OpenRouterClient ai;
        readonly MicRecorder mic = new MicRecorder();
        Texture2D frameTex;

        Phase phase = Phase.Boot;
        float phaseAt, scanStart, resultAt, lastRoll, pressStart = -1f;
        ScanResult result;
        int menuCursor = -1;
        string mission = "", missionTarget = "";
        bool autoScan, handsMode, pinchListening;
        OVRInput.Controller lastController = OVRInput.Controller.None;
        AudioSource scanLoop;

        static readonly string[] BootLines =
        {
            "CYBERNETIC SCAN SYSTEM  REV 2.9",
            "OPTICAL SENSORS ......... ONLINE",
            "TARGET ANALYSIS ......... ONLINE",
            "VOICE COMMAND ........... ONLINE",
            "HUMOR SUBROUTINE ........ 12%",
            "SOCIAL SKILLS ........... NOT FOUND",
        };

        void Start()
        {
            ai = OpenRouterClient.FromResources();
            sfx = gameObject.AddComponent<Sfx>();
            hud = gameObject.AddComponent<HudView>();
            hud.Build(head);
            markers = gameObject.AddComponent<TargetMarkers>();
            markers.cam = cam;
            fx = gameObject.AddComponent<PassthroughFx>();
            fx.layer = passthrough;
            fx.AmbientBurst += a => { if (a > 0.3f) sfx.Play("glitch", 0.25f); };
            RequestPermissions();
            StartCoroutine(Boot());
        }

        // --- Behörigheter -------------------------------------------------------------

        void RequestPermissions()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            var need = new List<string>();
            foreach (var p in new[] { CameraPermission, Permission.Microphone })
                if (!Permission.HasUserAuthorizedPermission(p)) need.Add(p);
            if (need.Count > 0)
            {
                var cb = new PermissionCallbacks();
                cb.PermissionGranted += _ => EnableDevices();
                cb.PermissionDenied += p => Debug.LogWarning("[T2] behörighet nekad: " + p);
                Permission.RequestUserPermissions(need.ToArray(), cb);
            }
#endif
            EnableDevices();
        }

        void EnableDevices()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (cam && !cam.enabled && Permission.HasUserAuthorizedPermission(CameraPermission)) cam.enabled = true;
#endif
        }

        // --- Uppstart -------------------------------------------------------------------

        IEnumerator Boot()
        {
            sfx.Play("boot");
            sfx.Loop("hum", 0.16f);
            fx.Burst(0.9f);
            hud.SetText("tl1", "SCAN MODE " + Random.Range(40000, 49999), 0.2f);
            for (int i = 0; i < BootLines.Length; i++) hud.SetText("b" + i, BootLines[i], 0.6f + i * 0.5f, 55f);
            yield return new WaitForSeconds(4.8f);
            for (int i = 0; i < BootLines.Length; i++) hud.SetText("b" + i, "", 0, 0);
            if (!ai.HasKey) { Fail("NO UPLINK KEY. REBUILD WITH API KEY"); yield break; }
            ToIdle();
        }

        // --- Bildrutan ------------------------------------------------------------------

        void Update()
        {
            hud.Glitch = fx.Glitch;
            markers.Glitch = fx.Glitch;
            HandleInput();
            UpdateDynamicHud();
            float wait = mission.Length > 0 ? 4f : 6f;
            if (autoScan && (phase == Phase.Idle || phase == Phase.Result || phase == Phase.Error) && Time.time - phaseAt > wait)
                StartScan();
        }

        void HandleInput()
        {
            var active = OVRInput.GetActiveController();
            if (active != lastController) { Debug.Log($"[T2] aktiv kontroll: {active}"); lastController = active; }
            bool hands = active == OVRInput.Controller.Hands || active == OVRInput.Controller.LHand || active == OVRInput.Controller.RHand;
            if (hands != handsMode || phase == Phase.Boot)
            {
                handsMode = hands;
                hud.SetIfChanged("hint", hands
                    ? "PINCH: SCAN     PINCH + HOLD: DEFINE MISSION"
                    : "TRIGGER: SCAN     HOLD A/X: DEFINE MISSION     B/Y: AUTO SCAN     STICK: ABORT MISSION");
            }

            if (hands)
            {
                const OVRInput.Controller H = OVRInput.Controller.Hands;
                if (OVRInput.GetDown(OVRInput.Button.One, H)) pressStart = Time.time;
                if (pressStart > 0 && !pinchListening && OVRInput.Get(OVRInput.Button.One, H) && Time.time - pressStart > 0.55f)
                {
                    pinchListening = true;
                    BeginMission();
                }
                if (OVRInput.GetUp(OVRInput.Button.One, H))
                {
                    if (pinchListening) EndMission();
                    else if (pressStart > 0) StartScan();
                    pressStart = -1f;
                    pinchListening = false;
                }
                return;
            }

            const OVRInput.Controller T = OVRInput.Controller.Touch;
            if (OVRInput.GetDown(OVRInput.Button.PrimaryIndexTrigger, T) || OVRInput.GetDown(OVRInput.Button.SecondaryIndexTrigger, T)) StartScan();
            if (OVRInput.GetDown(OVRInput.Button.One, T) || OVRInput.GetDown(OVRInput.Button.Three, T)) BeginMission();
            if (phase == Phase.Listening && !OVRInput.Get(OVRInput.Button.One, T) && !OVRInput.Get(OVRInput.Button.Three, T)) EndMission();
            if (OVRInput.GetDown(OVRInput.Button.Two, T) || OVRInput.GetDown(OVRInput.Button.Four, T)) ToggleAuto();
            if (OVRInput.GetDown(OVRInput.Button.PrimaryThumbstick, T) || OVRInput.GetDown(OVRInput.Button.SecondaryThumbstick, T)) AbortMission();
        }

        void SetPhase(Phase p)
        {
            if (p != phase) Debug.Log($"[T2] fas {phase} -> {p}");
            phase = p;
            phaseAt = Time.time;
            hud.SetScanning(p == Phase.Scanning || p == Phase.Parsing);
            fx.Scanning = p == Phase.Scanning;
        }

        void ToIdle()
        {
            SetPhase(Phase.Idle);
        }

        void Fail(string msg)
        {
            Debug.LogWarning("[T2] fel: " + msg);
            SetPhase(Phase.Error);
            hud.SetText("st", msg, 0, 0);
            sfx.Play("error");
            fx.Burst(0.7f);
        }

        // --- Skanning -------------------------------------------------------------------

        void StartScan()
        {
            Debug.Log($"[T2] skanna (fas {phase}, kamera {(cam ? cam.enabled + "/" + cam.IsPlaying : "saknas")}, nyckel {ai.HasKey})");
            if (phase == Phase.Scanning || phase == Phase.Listening || phase == Phase.Parsing || phase == Phase.Boot) return;
            if (!ai.HasKey) { Fail("NO UPLINK KEY"); return; }
            if (!cam || !cam.enabled || !cam.IsPlaying) { Fail("NO OPTICAL FEED"); return; }
            StartCoroutine(ScanRoutine());
        }

        IEnumerator ScanRoutine()
        {
            var pose = cam.GetCameraPose();
            var colors = cam.GetColors();
            var res = cam.CurrentResolution;
            if (!colors.IsCreated || colors.Length != res.x * res.y) { Fail("OPTICAL FEED ERROR"); yield break; }
            if (frameTex == null || frameTex.width != res.x || frameTex.height != res.y)
                frameTex = new Texture2D(res.x, res.y, TextureFormat.RGBA32, false);
            frameTex.SetPixelData(colors, 0);
            frameTex.Apply(false);
            byte[] jpg = frameTex.EncodeToJPG(72);
            // Senaste bildrutan sparas så att orienteringen kan kontrolleras: adb pull …/files/last_frame.jpg
            try { File.WriteAllBytes(Path.Combine(Application.persistentDataPath, "last_frame.jpg"), jpg); } catch (Exception) { }

            SetPhase(Phase.Scanning);
            scanStart = Time.time;
            result = null;
            markers.Clear();
            hud.HideMenu();
            ClearResultText();
            hud.SetText("st", "", 0, 0);
            sfx.Play("servo", 0.6f);
            scanLoop = sfx.Loop("scan", 0.5f);
            fx.Burst(0.6f);

            ScanResult r = null;
            string err = null;
            yield return ai.Scan(jpg, mission, missionTarget, x => r = x, e => err = e);
            sfx.Stop(scanLoop);
            if (err != null)
            {
                Debug.LogWarning("[T2] skanning: " + err);
                Fail("ANALYSIS FAILURE");
                yield break;
            }
            ShowResult(r, pose);
        }

        void ShowResult(ScanResult r, Pose pose)
        {
            bool missionHit = mission.Length > 0 && r.missionFound;
            if (missionHit) r.primary = r.missionIndex;
            result = r;
            resultAt = Time.time;
            menuCursor = -1;
            SetPhase(Phase.Result);
            markers.Show(r, pose, r.primary, missionHit);

            hud.SetText("tl1", "SCAN MODE " + Random.Range(40000, 49999), 0, 0);
            var p = r.targets.Count > 0 ? r.targets[r.primary] : null;
            hud.SetText("l1", p != null ? $"MATCH PROBABILITY  .{Mathf.RoundToInt(p.match * 100) % 100:00}" : "NO TARGET ACQUIRED", 0.2f);
            var said = Wrap(mission.Length > 0 && r.missionLine.Length > 0 ? r.missionLine : r.assessment, 20);
            hud.SetText("l2", said.Count > 0 ? said[0] : "", 0.9f);
            hud.SetText("l3", said.Count > 1 ? said[1] : "", 1.35f);

            if (p != null)
            {
                hud.SetText("v0", "VISUAL:", 0.6f);
                hud.SetText("v1", p.label, 0.9f);
                for (int i = 0; i < 4; i++) hud.SetText("v" + (i + 2), i < p.visual.Count ? p.visual[i] : "", 1.2f + i * 0.3f);
            }
            hud.SetText("r0", "SCENE:", 0, 0);
            hud.SetText("r1", r.scene, 0.3f);
            hud.SetText("a0", "ANALYSIS:", 0, 0);
            hud.SetText("a0m", r.targets.Count > 0 ? "MATCH:" : "", 0, 0);
            hud.SetText("a1", new string('*', 34), 0, 0);
            for (int i = 0; i < 5; i++)
            {
                string row = i < r.targets.Count
                    ? $"{Random.Range(100, 999)} {Abbrev(r.targets[i].label)} {Mathf.RoundToInt(r.targets[i].match * 99999):00000}"
                    : "";
                hud.SetText("a" + (i + 2), row, 0.5f + i * 0.2f, 70f);
            }
            hud.SetText("st", $"ANALYSIS TIME {Time.time - scanStart:0.00} SEC", 0, 0);

            if (missionHit)
            {
                hud.SetText("m2", "TARGET ACQUIRED", 0.3f);
                autoScan = false;
                sfx.Play("acquired");
                fx.Burst(1f);
                sfx.Play("glitch", 0.5f);
            }
            else if (mission.Length > 0)
            {
                hud.SetText("m2", "SEARCHING", 0.3f);
            }

            sfx.Play("lock");
            if (r.sfx != "lock") StartCoroutine(Later(0.38f, () => sfx.Play(r.sfx)));
            if (r.targets.Count > 2 && r.sfx != "data") StartCoroutine(Later(0.9f, () => sfx.Play("data", 0.5f)));
            fx.Burst(0.5f);
        }

        void ClearResultText()
        {
            foreach (var id in new[] { "l1", "l2", "l3", "v0", "v1", "v2", "v3", "v4", "v5", "r0", "r1", "a0m" }) hud.SetText(id, "", 0, 0);
        }

        // --- Röstuppdrag ----------------------------------------------------------------

        void BeginMission()
        {
            Debug.Log($"[T2] uppdrag börjar (fas {phase})");
            if (phase == Phase.Scanning || phase == Phase.Parsing || phase == Phase.Boot || phase == Phase.Listening) return;
            if (!mic.Begin()) { Fail("NO AUDIO INPUT"); return; }
            SetPhase(Phase.Listening);
            sfx.Play("listen");
            fx.Burst(0.4f);
            hud.SetText("m0", "DEFINE MISSION", 0, 0);
            hud.SetText("m1", "SPEAK NOW", 0, 0);
            hud.SetText("m2", "", 0, 0);
        }

        void EndMission()
        {
            if (phase != Phase.Listening) return;
            var wav = mic.End(out float secs);
            if (wav == null || secs < 0.5f)
            {
                RestoreMissionBanner();
                ToIdle();
                return;
            }
            StartCoroutine(MissionRoutine(wav));
        }

        IEnumerator MissionRoutine(byte[] wav)
        {
            SetPhase(Phase.Parsing);
            scanLoop = sfx.Loop("scan", 0.35f);
            MissionResult m = null;
            string err = null;
            yield return ai.Mission(wav, x => m = x, e => err = e);
            sfx.Stop(scanLoop);
            if (err != null)
            {
                Debug.LogWarning("[T2] uppdrag: " + err);
                RestoreMissionBanner();
                Fail("UPLINK FAILURE");
                yield break;
            }
            if (string.IsNullOrWhiteSpace(m.target))
            {
                RestoreMissionBanner();
                Fail(string.IsNullOrEmpty(m.quip) ? "COMMAND NOT UNDERSTOOD" : m.quip);
                yield break;
            }
            mission = m.mission.Length > 0 ? m.mission : "LOCATE " + m.target.ToUpperInvariant();
            missionTarget = m.target;
            autoScan = true;
            hud.SetText("m0", "MISSION:", 0, 0);
            hud.SetText("m1", mission, 0.1f, 40f);
            hud.SetText("m2", "SEARCH PATTERN ENGAGED", 0.9f);
            ClearResultText();
            markers.Clear();
            hud.HideMenu();
            var q = Wrap(m.quip, 20);
            hud.SetText("l2", q.Count > 0 ? q[0] : "", 0.6f);
            hud.SetText("l3", q.Count > 1 ? q[1] : "", 1.1f);
            hud.SetText("st", m.heard.Length > 0 ? $"HEARD: \"{m.heard.ToUpperInvariant()}\"" : "", 0.2f, 60f);
            sfx.Play("lock");
            StartCoroutine(Later(0.5f, () => sfx.Play("data", 0.5f)));
            fx.Burst(0.6f);
            SetPhase(Phase.Idle);
            phaseAt = Time.time - 2f; // första sökskanningen efter ~2 s
        }

        void RestoreMissionBanner()
        {
            hud.SetText("m0", mission.Length > 0 ? "MISSION:" : "", 0, 0);
            hud.SetText("m1", mission, 0, 0);
            hud.SetText("m2", "", 0, 0);
        }

        void AbortMission()
        {
            if (mission.Length == 0) return;
            mission = missionTarget = "";
            autoScan = false;
            hud.SetText("m0", "", 0, 0);
            hud.SetText("m1", "MISSION ABORTED", 0, 0);
            hud.SetText("m2", "", 0, 0);
            sfx.Play("error");
            fx.Burst(0.5f);
            StartCoroutine(Later(2f, () => { if (mission.Length == 0) hud.SetText("m1", "", 0, 0); }));
        }

        void ToggleAuto()
        {
            autoScan = !autoScan;
            sfx.Play("select");
        }

        // --- Det som ändras hela tiden ----------------------------------------------------

        void UpdateDynamicHud()
        {
            float now = Time.time;
            hud.SetIfChanged("tl2", autoScan ? "AUTO ACQUISITION" : "MANUAL ACQUISITION");

            switch (phase)
            {
                case Phase.Idle:
                    hud.SetIfChanged("st", Mathf.FloorToInt(now / 0.6f) % 2 == 0 ? "AWAITING TARGET" : "");
                    break;
                case Phase.Error:
                    if (now - phaseAt > 0.1f && hud.IsTyping("st") == false)
                    {
                        // Felmeddelandet blinkar ett tag, sedan tillbaka till vila
                        if (now - phaseAt > 4f) { ToIdle(); break; }
                    }
                    break;
                case Phase.Scanning:
                    hud.SetIfChanged("st", "SCANNING " + new string('*', Mathf.FloorToInt((now - scanStart) / 0.09f) % 30));
                    break;
                case Phase.Listening:
                    int bars = Mathf.Clamp(Mathf.RoundToInt(mic.Level() * 40f), 0, 20);
                    hud.SetIfChanged("st", "VOICE INPUT  " + new string('|', bars));
                    break;
                case Phase.Parsing:
                    hud.SetIfChanged("st", "PARSING VOICE COMMAND " + new string('*', Mathf.FloorToInt((now - phaseAt) / 0.09f) % 24));
                    break;
            }

            // Analysraderna rullar när det inte finns något resultat
            if (phase != Phase.Result && now - lastRoll > (phase == Phase.Scanning || phase == Phase.Parsing ? 0.07f : 0.45f))
            {
                lastRoll = now;
                hud.SetIfChanged("a0", "ANALYSIS:");
                hud.SetIfChanged("a1", new string('*', 34));
                for (int i = 0; i < 4; i++) hud.SetText("a" + (i + 2), $"{Digits(6)} {Digits(3)} {Digits(8)} {Digits(3)}", 0, 0);
                hud.SetText("a6", "", 0, 0);
                if (phase == Phase.Scanning)
                {
                    hud.SetText("l1", "MATCH PROBABILITY  ." + Digits(2), 0, 0);
                    hud.SetIfChanged("l2", "SIZE ASSESSMENT");
                }
            }

            // Svarsmenyn: markören går ett varv och stannar på det modellen valde
            if (phase == Phase.Result && result != null && result.responses.Count > 0 && now - resultAt > 1.5f)
            {
                int n = result.responses.Count;
                float t = now - resultAt - 1.8f;
                int step = t < 0 ? -1 : Mathf.FloorToInt(t / 0.42f);
                bool final = step >= n + result.pick;
                int cursor = step < 0 ? -1 : final ? result.pick : step % n;
                if (cursor != menuCursor)
                {
                    menuCursor = cursor;
                    if (cursor >= 0) sfx.Play("select", final ? 1f : 0.6f);
                }
                bool blinkOff = final && t < 0.42f * (n + result.pick + 2) && Mathf.FloorToInt(now / 0.14f) % 2 == 1;
                hud.ShowMenu(result.responses, cursor, !blinkOff);
            }
        }

        // --- Hjälpare -------------------------------------------------------------------

        IEnumerator Later(float s, Action a)
        {
            yield return new WaitForSeconds(s);
            a();
        }

        static string Digits(int n)
        {
            var c = new char[n];
            for (int i = 0; i < n; i++) c[i] = (char)('0' + Random.Range(0, 10));
            return new string(c);
        }

        static string Abbrev(string label)
        {
            var s = label.Replace(" ", "");
            return (s.Length > 4 ? s.Substring(0, 4) : s).PadRight(4);
        }

        static List<string> Wrap(string s, int max)
        {
            var output = new List<string>();
            var line = "";
            foreach (var w in (s ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (line.Length > 0 && line.Length + 1 + w.Length > max) { output.Add(line); line = w; }
                else line = line.Length > 0 ? line + " " + w : w;
            }
            if (line.Length > 0) output.Add(line);
            return output;
        }
    }
}
