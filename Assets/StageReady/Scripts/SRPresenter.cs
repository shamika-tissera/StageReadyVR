using System.Collections.Generic;
using System.IO;
using System.Text;
using Oculus.Interaction;
using UnityEngine;
using UnityEngine.InputSystem;

namespace StageReady
{
    /// <summary>
    /// The presenter's controls and a few health checks, in the Conference Hall and the Board Room:
    ///   - B (right controller) = next slide, Y (left controller) = previous slide, with a short buzz.
    ///     Arrow keys / Page Up / Page Down in the editor. These always work, on top of the clicker, the ray on the
    ///     screen and the poke buttons.
    ///   - The show starts on slide 1 when your talk starts (podium cue / walking into the boardroom), and again when
    ///     you press START SHOW.
    ///   - Logs what the Meta Interaction SDK interactors (ray, poke, grab, distance grab) hover and select, to
    ///     logcat and to interaction-log.txt, so a "the button does nothing" report can be checked.
    ///   - Counts frame hitches (frames that took longer than two display refreshes).
    /// Added at runtime by SRBootstrap.
    /// </summary>
    public class SRPresenter : MonoBehaviour
    {
        public static SRPresenter Instance { get; private set; }

        InputAction m_Next, m_Prev;
        bool m_WasStarted;
        float m_BuzzUntil;
        OVRInput.Controller m_BuzzOn;

        // ------------------------------------------------------------------ stats for the automated test
        public static int Hitches { get; private set; }
        public static int Frames { get; private set; }
        public static float WorstFrameMs { get; private set; }
        public static int SlideKeyPresses { get; private set; }
        public static readonly Dictionary<string, int> Selects = new Dictionary<string, int>();
        public static readonly Dictionary<string, int> Hovers = new Dictionary<string, int>();
        public static void ResetStats() { Hitches = 0; Frames = 0; WorstFrameMs = 0f; }

        // ------------------------------------------------------------------ setup
        public static void Attach(GameObject host)
        {
            if (!host.GetComponent<SRPresenter>()) host.AddComponent<SRPresenter>();
        }

        void OnEnable()
        {
            Instance = this;
            m_Next = new InputAction("NextSlide", InputActionType.Button);
            m_Next.AddBinding("<XRController>{RightHand}/secondaryButton");   // B
            m_Next.AddBinding("<Keyboard>/rightArrow");
            m_Next.AddBinding("<Keyboard>/pageDown");
            m_Next.Enable();
            m_Prev = new InputAction("PreviousSlide", InputActionType.Button);
            m_Prev.AddBinding("<XRController>{LeftHand}/secondaryButton");    // Y
            m_Prev.AddBinding("<Keyboard>/leftArrow");
            m_Prev.AddBinding("<Keyboard>/pageUp");
            m_Prev.Enable();
            LightingCue.Repeated += RestartShow;
            SlideCarousel.SlideChanged += OnSlide;
        }

        static void OnSlide(int index, int count) { if (SRSession.Current) SRSession.Current.ClearFlash(); }

        void OnDisable()
        {
            m_Next?.Disable(); m_Next?.Dispose();
            m_Prev?.Disable(); m_Prev?.Dispose();
            LightingCue.Repeated -= RestartShow;
            SlideCarousel.SlideChanged -= OnSlide;
            StopBuzz();
            if (Instance == this) Instance = null;
        }

        void Start()
        {
            m_LogPath = Path.Combine(Application.persistentDataPath, "interaction-log.txt");
            try { File.WriteAllText(m_LogPath, $"Stage Ready interaction log {System.DateTime.Now:yyyy-MM-dd HH:mm:ss}  scene {gameObject.scene.name}\n"); } catch { }
            FindInteractors();
        }

        // ------------------------------------------------------------------ loop
        void Update()
        {
            var session = SRSession.Current;
            bool menu = session && session.MenuOpen;

            if (!menu)
            {
                if (m_Next != null && m_Next.WasPressedThisFrame()) { SlideKeyPresses++; Step(+1, OVRInput.Controller.RTouch); }
                if (m_Prev != null && m_Prev.WasPressedThisFrame()) { SlideKeyPresses++; Step(-1, OVRInput.Controller.LTouch); }
            }

            // the show starts with the talk / pitch
            bool started = session && session.Started;
            if (started && !m_WasStarted) StartShow(false);
            m_WasStarted = started;

            if (m_BuzzUntil > 0f && Time.unscaledTime > m_BuzzUntil) StopBuzz();

            // frame hitches: a frame longer than two refreshes is a visible stutter
            float ms = Time.unscaledDeltaTime * 1000f;
            if (Time.frameCount > 10)
            {
                Frames++;
                if (ms > 28f) Hitches++;
                if (ms > WorstFrameMs) WorstFrameMs = ms;
            }

            if (Time.unscaledTime >= m_NextScan) { m_NextScan = Time.unscaledTime + 5f; if (m_Interactors.Count == 0) FindInteractors(); }
            WatchInteractors();
            WatchPoke();
        }

        // ------------------------------------------------------------------ poke watch
        // Where the real fingertip / controller tip is when it is near a poke button, so "I can't poke it" can be
        // traced: which input the Quest is using, and how far in front of / off the button centre the poke point is.
        OVRInput.Controller m_LastActive = (OVRInput.Controller)(-1);
        float m_NextPokeLog;
        Transform[] m_PokeButtons;
        readonly HashSet<PokeInteractor> m_PokeDescribed = new HashSet<PokeInteractor>();
        static readonly System.Reflection.FieldInfo s_PokePoint =
            typeof(PokeInteractor).GetField("_pointTransform", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        void WatchPoke()
        {
            var active = OVRInput.GetActiveController();
            if (active != m_LastActive)
            {
                m_LastActive = active;
                bool ht = false;
                try { ht = OVRPlugin.GetHandTrackingEnabled(); } catch { }
                Log($"input now: {active} (hand tracking {(ht ? "on" : "off")})");
            }
            if (Time.unscaledTime < m_NextPokeLog) return;
            m_NextPokeLog = Time.unscaledTime + 0.25f;
            if (m_PokeButtons == null || m_PokeButtons.Length == 0 || !m_PokeButtons[0])
            {
                var found = FindObjectsByType<PokeInteractable>(FindObjectsInactive.Exclude);
                m_PokeButtons = new Transform[found.Length];
                for (int i = 0; i < found.Length; i++) m_PokeButtons[i] = found[i].transform;
            }
            foreach (var v in m_Interactors)
            {
                var pi = v as PokeInteractor;
                if (!pi || !pi.isActiveAndEnabled) continue;
                var point = s_PokePoint != null ? s_PokePoint.GetValue(pi) as Transform : null;
                if (m_PokeDescribed.Add(pi))
                    Log($"poke point {Side(pi)}{pi.name}: {(point ? RigPath(point) : "?")}, radius {pi.Radius * 100f:0.0} cm");
                Vector3 o = point ? point.position : pi.Origin;
                Transform best = null;
                float bestD = 0.25f;
                foreach (var b in m_PokeButtons)
                {
                    if (!b) continue;
                    float d = Vector3.Distance(o, b.position);
                    if (d < bestD) { bestD = d; best = b; }
                }
                if (!best) continue;
                Vector3 lp = best.InverseTransformPoint(o);   // buttons face you along their -Z
                Log($"poke watch {Side(pi)}{pi.name} {pi.State} near {(best.parent ? best.parent.name : best.name)}: " +
                    $"{-lp.z * 100f:0.0} cm in front, {lp.x * 100f:0.0} / {lp.y * 100f:0.0} cm off centre");
            }
        }

        static string RigPath(Transform t)
        {
            string s = t.name;
            for (var p = t.parent; p && !p.GetComponent<OVRCameraRig>(); p = p.parent) s = p.name + "/" + s;
            return s;
        }

        void Step(int dir, OVRInput.Controller hand)
        {
            var sc = SRQuestionBank.Screen;
            if (!sc) { if (SRSession.Current) SRSession.Current.Flash("No slide screen in this room."); return; }
            int before = sc.CurrentIndex;
            if (dir > 0) sc.Next(); else sc.Previous();
            if (sc.CurrentIndex != before) Buzz(hand, 0.25f, 0.05f);
            else if (SRSession.Current) SRSession.Current.Flash(dir > 0 ? "That's your last slide." : "You're on the first slide.", 2f);
            Log($"slide key {(dir > 0 ? "next" : "back")}: {before + 1} -> {sc.CurrentIndex + 1} of {sc.Count}");
        }

        void StartShow(bool restart)
        {
            var sc = SRQuestionBank.Screen;
            if (sc && sc.Count > 0) sc.Show(0);
            int n = sc ? sc.Count : 0;
            // a fresh run-through: the talk timer starts again too
            if (restart && SRSession.Current) SRSession.Current.ResetTimer();
            if (SRSession.Current)
                SRSession.Current.Flash(restart
                    ? $"Back to the start: slide 1 of {n}. Timer reset."
                    : $"<color=#7CFF8A>Show started.</color> Slide 1 of {n}. <b>B</b> or the clicker for the next slide.", 5f);
            Log((restart ? "show restarted" : "show started") + $" ({n} slides)");
        }

        void RestartShow() => StartShow(true);

        void Buzz(OVRInput.Controller c, float amp, float seconds)
        {
            try { OVRInput.SetControllerVibration(0.5f, amp, c); m_BuzzOn = c; m_BuzzUntil = Time.unscaledTime + seconds; } catch { }
        }

        void StopBuzz()
        {
            if (m_BuzzUntil <= 0f) return;
            m_BuzzUntil = 0f;
            try { OVRInput.SetControllerVibration(0f, 0f, m_BuzzOn); } catch { }
        }

        // ------------------------------------------------------------------ Interaction SDK watch
        readonly List<IInteractorView> m_Interactors = new List<IInteractorView>();
        readonly Dictionary<IInteractorView, InteractorState> m_State = new Dictionary<IInteractorView, InteractorState>();
        float m_NextScan;
        string m_LogPath;

        /// <summary>The SDK's controller / hand rays stop at 5 m; the LED wall is 6-8 m from the podium.</summary>
        public const float RayLength = 15f;

        void FindInteractors()
        {
            foreach (var ri in FindObjectsByType<RayInteractor>(FindObjectsInactive.Include))
                if (ri.MaxRayLength < RayLength) ri.MaxRayLength = RayLength;
            m_Interactors.Clear();
            var rig = FindAnyObjectByType<OVRCameraRig>();
            var root = rig ? rig.transform.root : null;
            if (!root) return;
            var sb = new StringBuilder("interactors:");
            foreach (var mb in root.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (!(mb is IInteractorView v)) continue;
                string n = mb.GetType().Name;
                // the interaction types this app uses (groups are logged through their members)
                if (!(n.Contains("Ray") || n.Contains("Poke") || n.Contains("Grab"))) continue;
                if (n.Contains("Group")) continue;
                m_Interactors.Add(v);
                m_State[v] = v.State;
                sb.Append($" {Side(mb)}{n}[{(mb.isActiveAndEnabled ? v.State.ToString() : "inactive")}]");
            }
            Log(sb.ToString());
        }

        void WatchInteractors()
        {
            for (int i = 0; i < m_Interactors.Count; i++)
            {
                var v = m_Interactors[i];
                var mb = v as MonoBehaviour;
                if (!mb) continue;
                var s = v.State;
                if (m_State.TryGetValue(v, out var old) && old == s) continue;
                m_State[v] = s;
                if (s == InteractorState.Hover || s == InteractorState.Select)
                {
                    string key = mb.GetType().Name;
                    var dict = s == InteractorState.Select ? Selects : Hovers;
                    dict[key] = dict.TryGetValue(key, out int c) ? c + 1 : 1;
                    Log($"{Side(mb)}{key} {s} -> {Target(mb)}");
                }
            }
        }

        static string Side(MonoBehaviour mb)
        {
            for (var t = mb.transform; t; t = t.parent)
            {
                if (t.name.EndsWith("Left")) return "L ";
                if (t.name.EndsWith("Right")) return "R ";
            }
            return "";
        }

        /// <summary>Name of what the interactor is hovering / holding (via the SDK's Interactable / Candidate properties).</summary>
        static string Target(MonoBehaviour mb)
        {
            var type = mb.GetType();
            foreach (var prop in new[] { "Interactable", "SelectedInteractable", "Candidate" })
            {
                var p = type.GetProperty(prop);
                if (p == null) continue;
                object o = null;
                try { o = p.GetValue(mb); } catch { }
                if (o is Component c && c) return c.transform.parent ? c.transform.parent.name + "/" + c.name : c.name;
            }
            return "?";
        }

        void Log(string s)
        {
            Debug.Log("[StageReady] Presenter: " + s);
            if (m_LogPath == null) return;
            try { File.AppendAllText(m_LogPath, $"{Time.unscaledTime,8:0.0}  {s}\n"); } catch { }
        }

        /// <summary>Test summary (headset autotest).</summary>
        public static string Describe()
        {
            var sb = new StringBuilder();
            sb.Append($"frames={Frames} hitches={Hitches} worst={WorstFrameMs:0}ms slideKeys={SlideKeyPresses} manualSlideChanges={SlideCarousel.ManualChanges}");
            if (Instance)
            {
                int active = 0;
                foreach (var v in Instance.m_Interactors) if (v is MonoBehaviour mb && mb && mb.isActiveAndEnabled && v.State != InteractorState.Disabled) active++;
                sb.Append($" interactors={Instance.m_Interactors.Count} usable={active}");
            }
            foreach (var kv in Selects) sb.Append($" sel:{kv.Key}={kv.Value}");
            return sb.ToString();
        }

        /// <summary>Usable (enabled, not Disabled) interactors whose type name contains the text.</summary>
        public static int Usable(string typeContains)
        {
            if (!Instance) return 0;
            int n = 0;
            foreach (var v in Instance.m_Interactors)
                if (v is MonoBehaviour mb && mb && mb.isActiveAndEnabled && v.State != InteractorState.Disabled && mb.GetType().Name.Contains(typeContains)) n++;
            return n;
        }

        /// <summary>Test hook: press next / previous as if B / Y were pressed.</summary>
        public static int TestStep(int dir)
        {
            var sc = SRQuestionBank.Screen;
            if (!sc || !Instance) return -1;
            Instance.Step(dir, dir > 0 ? OVRInput.Controller.RTouch : OVRInput.Controller.LTouch);
            return sc.CurrentIndex;
        }
    }
}
