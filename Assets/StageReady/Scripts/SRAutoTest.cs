using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace StageReady
{
    /// <summary>
    /// Automated walk-through used to check a build without wearing the headset (and in the editor's Play mode).
    /// On the headset it runs when the file autotest.txt is in the app's files folder (it is deleted at once, so a
    /// normal launch never runs it). The file lists what to run: hall, board, perf. Results go to the log
    /// ("[AutoTest]") and to autotest-result.txt next to it.
    /// It walks with simulated sticks (SRLocomotion), checks that questions only come once you present,
    /// that the menu pauses the session, and measures the frame rate with and without the heavy effects.
    /// </summary>
    public class SRAutoTest : MonoBehaviour
    {
        public static SRAutoTest Running { get; private set; }
        public static bool Busy => Running;
        static string FlagPath => Path.Combine(Application.persistentDataPath, "autotest.txt");
        static string ResultPath => Path.Combine(Application.persistentDataPath, "autotest-result.txt");

        readonly StringBuilder m_Out = new StringBuilder();
        int m_Pass, m_Fail;
        string[] m_Jobs;

        public static void OnSceneLoaded(Scene scene)
        {
            if (Running || scene.name != SRMenu.MainMenuScene) return;
#if !UNITY_EDITOR
            if (!File.Exists(FlagPath)) return;
            string jobs = "";
            try { jobs = File.ReadAllText(FlagPath); File.Delete(FlagPath); } catch { }
            Start(jobs);
#endif
        }

        /// <summary>Starts a run: "hall board perf" (any order).</summary>
        public static string Start(string jobs)
        {
            if (!Application.isPlaying) return "not started: enter Play mode first";
            if (Running) return "already running";
            var go = new GameObject("SR_AutoTest");
            DontDestroyOnLoad(go);
            var t = go.AddComponent<SRAutoTest>();
            try { File.Delete(ResultPath); } catch { }
            t.m_Jobs = (string.IsNullOrWhiteSpace(jobs) ? "hall board" : jobs).Split(new[] { ' ', ',', '\n', '\r' }, System.StringSplitOptions.RemoveEmptyEntries);
            Running = t;
            t.StartCoroutine(t.Run());
            return "started: " + string.Join(" ", t.m_Jobs);
        }

        public static string Report() => Running ? "running...\n" + Running.m_Out : (s_LastReport ?? "no run yet");
        static string s_LastReport;

        void Log(string s)
        {
            string line = $"[{Time.realtimeSinceStartup,7:0.0}] {s}";
            m_Out.AppendLine(line);
            Debug.Log("[AutoTest] " + s);
            try { File.AppendAllText(ResultPath, line + "\n"); } catch { }
        }

        void Check(bool ok, string what)
        {
            if (ok) m_Pass++; else m_Fail++;
            Log((ok ? "PASS " : "FAIL ") + what);
        }

#if UNITY_EDITOR
        // Play mode with no headset tracking leaves the eyes on the floor; stand them up at 1.6 m (as on the headset)
        // so gaze, distances and pictures match what you see in the Quest. A tracked head (Link) is left alone.
        void Update()
        {
            var rig = SRLocomotion.Instance ? SRLocomotion.Instance.GetComponent<OVRCameraRig>() : null;
            if (!rig || !rig.trackingSpace || !rig.centerEyeAnchor) return;
            if (rig.centerEyeAnchor.localPosition.y > 0.3f) return;
            var p = rig.trackingSpace.localPosition;
            if (Mathf.Abs(p.y - 1.6f) > 0.001f)
            {
                rig.trackingSpace.localPosition = new Vector3(p.x, 1.6f, p.z);
                Log("editor without headset: eyes raised to 1.6 m above your feet");
            }
        }
#endif

        IEnumerator Run()
        {
            Log($"start {string.Join(" ", m_Jobs)} on {Application.platform} {SystemInfo.deviceModel}");
            NavigationDemo.AutoHideAudience = false;
            foreach (var job in m_Jobs)
            {
                if (job == "hall") yield return Hall(false);
                else if (job == "perf") yield return Hall(true);
                else if (job == "board") yield return Board();
                else if (job == "menu") yield return MainMenuCheck();
            }
            SRLocomotion.SimActive = false;
            NavigationDemo.AutoHideAudience = true;
            Log($"DONE  pass {m_Pass}  fail {m_Fail}");
            s_LastReport = m_Out.ToString();
            try { File.AppendAllText(ResultPath, "END\n"); } catch { }
            Running = null;
#if !UNITY_EDITOR
            SceneManager.LoadScene(SRMenu.MainMenuScene);
#endif
            Destroy(gameObject);
        }

        IEnumerator Load(string scene)
        {
            SRLocomotion.SimActive = false;
            var op = SceneManager.LoadSceneAsync(scene);
            while (!op.isDone) yield return null;
            yield return new WaitForSeconds(3f);
        }

        IEnumerator MainMenuCheck()
        {
            yield return Load(SRMenu.MainMenuScene);
            var playing = FindObjectsByType<AudioSource>(FindObjectsInactive.Exclude).Where(a => a.isPlaying && a.loop).Select(a => a.name).ToList();
            Check(playing.Count == 0, "main menu is quiet (looping sounds playing: " + (playing.Count == 0 ? "none" : string.Join(", ", playing)) + ")");
        }

        // ------------------------------------------------------------------ walking
        IEnumerator WalkTo(Vector2 xz, float timeout, string label)
        {
            var loco = SRLocomotion.Instance;
            if (!loco) { Check(false, "no SRLocomotion"); yield break; }
            SRLocomotion.SimActive = true;
            Transform head = Camera.main.transform;
            float t0 = Time.time, lastProgress = Time.time;
            float best = float.MaxValue;
            while (Time.time - t0 < timeout)
            {
                Vector3 f = loco.Feet;
                Vector2 to = xz - new Vector2(f.x, f.z);
                float d = to.magnitude;
                if (d < 0.25f) break;
                if (d < best - 0.05f) { best = d; lastProgress = Time.time; }
                if (Time.time - lastProgress > 3f) break;   // stuck
                Vector3 fwd = head.forward; fwd.y = 0; fwd = fwd.sqrMagnitude > 1e-4f ? fwd.normalized : Vector3.forward;
                Vector3 right = Vector3.Cross(Vector3.up, fwd);
                Vector3 dir = new Vector3(to.x, 0, to.y) / d;
                float speed = Mathf.Clamp01(d / 0.8f + 0.3f);
                SRLocomotion.SimLeft = new Vector2(Vector3.Dot(dir, right), Vector3.Dot(dir, fwd)) * speed;
                yield return null;
            }
            SRLocomotion.SimLeft = Vector2.zero;
            yield return new WaitForSeconds(0.4f);
            Vector3 e = loco.Feet;
            float miss = Vector2.Distance(xz, new Vector2(e.x, e.z));
            Check(miss < 0.45f, $"walk to {label} ({xz.x:0.0},{xz.y:0.0}): ended at ({e.x:0.00},{e.y:0.00},{e.z:0.00}), {miss:0.00} m away, {Time.time - t0:0.0}s");
        }

        IEnumerator FaceAudience(float yawDeg)
        {
            // turn the rig so the head looks along yawDeg (no stick needed)
            var loco = SRLocomotion.Instance; var head = Camera.main.transform;
            Vector3 fwd = head.forward; fwd.y = 0;
            float cur = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
            loco.transform.RotateAround(head.position, Vector3.up, Mathf.DeltaAngle(cur, yawDeg));
            yield return null;
        }

        // ------------------------------------------------------------------ conference hall
        IEnumerator Hall(bool perf)
        {
            yield return Load("ConferenceHall");
            var s = SRSession.Current;
            var qa = AI.AudienceQA.Instance;
            for (int i = 0; i < 60 && qa && qa.StateName == "Starting"; i++) yield return new WaitForSeconds(0.5f);   // PC: the AI warms up
            // natural voices: ready (first run unpacks them) and how fast they are on this device
            for (int i = 0; i < 120 && !AI.SRNeuralVoice.Ready && !AI.SRNeuralVoice.Failed; i++) yield return new WaitForSeconds(0.5f);
            Check(AI.SRNeuralVoice.Ready, "neural voices: " + AI.SRNeuralVoice.Status);
            if (AI.SRNeuralVoice.Ready)
            {
                var vt = AI.SRNeuralVoice.Synthesize("Thanks for the talk. How would a student like me get started in this area?", AI.SRNeuralVoice.NextVoice(true));
                float v0 = Time.realtimeSinceStartup;
                while (!vt.IsCompleted) yield return null;
                float secs = vt.Result != null ? vt.Result.Length / (float)AI.SRNeuralVoice.SampleRate : 0f;
                Log($"VOICE {AI.SRNeuralVoice.ModelName}: {secs:0.0}s of speech in {Time.realtimeSinceStartup - v0:0.0}s (rtf {AI.SRNeuralVoice.LastRtf:0.00})");
            }
            Check(s, "hall has a session");
            Check(SRLocomotion.Instance, "hall has Stage Ready locomotion");
            if (!s || !SRLocomotion.Instance) yield break;
            var sdkLoco = SRLocomotion.Instance.GetComponentsInChildren<Transform>(true).Where(t => t.name == "Locomotor").ToList();
            Check(sdkLoco.All(t => !t.gameObject.activeInHierarchy), "Meta SDK locomotor switched off");
            Vector3 f0 = SRLocomotion.Instance.Feet;
            Log($"start feet ({f0.x:0.00},{f0.y:0.00},{f0.z:0.00}) started={s.Started} inPlace={s.InPlace}");
            Check(!s.Started && !s.CanPresent, "backstage at the start: not presenting");
#if UNITY_ANDROID && !UNITY_EDITOR
            // hand tracking (finger poke, hand grab) needs the app built with hand support and hand tracking on in the
            // Quest settings; controllers in hand take over from hands until you put them down
            Log($"hand tracking: on={OVRPlugin.GetHandTrackingEnabled()}, hands tracked now: left={OVRInput.IsControllerConnected(OVRInput.Controller.LHand)} right={OVRInput.IsControllerConnected(OVRInput.Controller.RHand)}, controllers: {OVRInput.GetConnectedControllers()}");
#endif
            yield return null;
            Check(s.TalkSeconds == 0f && SRDisplays.Current && SRDisplays.Current.TimerText.Contains("0:00"),
                $"talk timer at 0:00 before the talk ({SRSession.FormatTime(s.TalkSeconds)}, shows '{(SRDisplays.Current ? SRDisplays.Current.TimerText : "-")}')");
            Check(SRDisplays.Current && SRDisplays.QaMount, "info is on surfaces (guide board + presenter display): " + s.DisplayText);
            Check(s.DisplayText.Contains("podium"), "guide board tells you to go to the podium");
            Check(NoHeadLockedHud(), "nothing floating in front of your eyes (no HUD under the camera)");
            // no drop beside the stage (stage door side and the other wing)
            foreach (float x in new[] { 12f, -12f })
            {
                bool hit = Physics.Raycast(new Vector3(x, 3f, -3.5f), Vector3.down, out var gh, 5f, ~0, QueryTriggerInteraction.Ignore);
                Check(hit && gh.point.y > 1.0f, $"floor beside the stage at x {x:0}: y {(hit ? gh.point.y : -1f):0.00} ({(hit ? gh.collider.name : "nothing")})");
            }
            var clicker = GameObject.Find("Clicker");
            Vector3 clicker0 = clicker ? clicker.transform.position : Vector3.zero;
            // everything you can pick up on the podium, where it lies now
            var props0 = clicker ? FindObjectsByType<Oculus.Interaction.Grabbable>(FindObjectsInactive.Exclude)
                .Where(g => Vector3.Distance(g.transform.position, clicker0) < 1.0f)
                .ToDictionary(g => g, g => g.transform.position) : new Dictionary<Oculus.Interaction.Grabbable, Vector3>();

            // pressing A backstage must not start questions
            if (qa)
            {
                AI.AudienceQA.TestPressA();
                yield return new WaitForSeconds(2.5f);
                Check(!qa.AnyHandUp && qa.StateName == "Presenting", $"A backstage: no hands up (state {qa.StateName})");
            }
            else Check(false, "AudienceQA present");

            // audience sounds muffled backstage
            var crowd = GameObject.Find("Crowd_Murmur_01");
            var lp = crowd ? crowd.GetComponent<AudioLowPassFilter>() : null;
            Check(lp && lp.cutoffFrequency < 2000f, $"hall crowd muffled backstage (cutoff {(lp ? lp.cutoffFrequency : -1):0})");

            // walk: backstage -> stage door -> podium
            yield return WalkTo(new Vector2(5.0f, -9.3f), 20f, "backstage middle");
            yield return WalkTo(new Vector2(9.6f, -9.0f), 20f, "by the cue light");
            yield return WalkTo(new Vector2(10.3f, -7.7f), 15f, "stage door (backstage side)");
            yield return WalkTo(new Vector2(10.3f, -6.2f), 15f, "stage door (stage side)");
            yield return WalkTo(new Vector2(7.5f, -4.5f), 20f, "upstage");
            yield return WalkTo(new Vector2(4.2f, -2.85f), 20f, "podium");
            yield return new WaitForSeconds(1.5f);
            // the talk waits for you: START SHOW (or A), then a 3-2-1 countdown
            Check(!s.Started && s.ReadyToStart && !(s.cue && s.cue.IsCued), $"at the podium: waiting for you to start (started={s.Started}, ready={s.ReadyToStart})");
            Check(s.DisplayText.Contains("START SHOW"), "presenter display says how to start: " + s.DisplayText);
            Check(s.StartButtonText.Replace("\n", " ") == "START SHOW", $"podium button reads START SHOW before the talk ('{s.StartButtonText.Replace("\n", " ")}')");
            if (qa) AI.AudienceQA.TestPressA(); else s.RequestStart();
            yield return new WaitForSeconds(0.5f);
            string cd = SRDisplays.Current ? SRDisplays.Current.CountdownText : "";
            Check(s.Counting && cd.Contains("<b>3</b>"), $"A starts a 3-2-1 countdown (shows '{cd}')");
            Check(!s.Started && s.TalkSeconds == 0f, "talk not started during the countdown");
            yield return new WaitForSeconds(1.0f);
            cd = SRDisplays.Current ? SRDisplays.Current.CountdownText : "";
            Check(s.Counting && cd.Contains("<b>2</b>"), $"countdown goes on to 2 (shows '{cd}')");
            Check(s.StartButtonText.Replace("\n", " ") == "2", $"podium button counts down too ('{s.StartButtonText.Replace("\n", " ")}')");
            Shot("hall_countdown", new Vector3(4.2f, 2.75f, -2.85f), new Vector3(4.1f, 2.4f, -1.95f), 50f);
            yield return new WaitForSeconds(2.2f);
            Check(s.Started && s.CanPresent && !s.Counting, $"after the countdown: talk started (cue {(s.cue && s.cue.IsCued)})");
            Check(s.StartButtonText.Replace("\n", " ") == "RESTART SHOW", $"podium button no longer says START once the talk runs ('{s.StartButtonText.Replace("\n", " ")}')");
            Check(lp && lp.cutoffFrequency > 15000f, "crowd clear on stage");
            Vector3 fp = SRLocomotion.Instance.Feet;
            Check(Mathf.Abs(fp.y - 1.10f) < 0.08f, $"standing on the stage deck (feet y {fp.y:0.00})");
            yield return Slides(s, "hall");
            if (clicker)
            {
                var moved = props0.Where(kv => kv.Key).Select(kv => (name: kv.Key.name, d: (kv.Key.transform.position - kv.Value).magnitude))
                    .OrderByDescending(x => x.d).ToList();
                float worst = moved.Count > 0 ? moved[0].d : 0f;
                Check(worst < 0.02f, $"props stay put on the podium ({moved.Count} props; most moved: {(moved.Count > 0 ? moved[0].name : "-")} {worst * 100f:0.0} cm)");
                string overlaps = Overlaps(props0.Keys);
                Check(overlaps.Length == 0, $"podium props lie apart, none inside another ({(overlaps.Length == 0 ? string.Join(", ", props0.Keys.Where(k => k).Select(k => k.name)) : overlaps)})");
            }
            yield return Grabs("hall");

            yield return FaceAudience(0f);   // audience is towards +z

            if (perf) { yield return Perf(); }

            // Q&A on stage
            if (qa)
            {
                yield return WaitForAi(() => qa.AiConnecting, () => qa.AiReady, "hall");
                // talk to the room: saying "any questions?" opens the floor (speech recognition on the server)
                var stt = AI.AudienceQA.Stt;
                bool voice = stt && stt.UsesServer && stt.Ready && (AI.SRNeuralVoice.Ready || AI.WindowsTTS.Supported);
                bool voiceUp = false;
                if (voice)
                {
                    yield return SayToRoom(stt, "So that's my talk. Thank you all for listening. Are there any questions?");
                    for (int i = 0; i < 30 && !qa.AnyHandUp; i++) yield return new WaitForSeconds(0.5f);
                    voiceUp = qa.AnyHandUp;
                    Check(voiceUp, $"saying \"any questions?\" raises hands (heard '{qa.LastHeard}' in {stt.LastSeconds:0.0}s, server error: {stt.LastServerError ?? "none"})");
                }
                else Log($"voice test skipped (speech {(stt ? (stt.UsesServer ? "server" : "local") + ", ready " + stt.Ready : "none")}, voices {AI.SRNeuralVoice.Ready})");
                if (!voiceUp) { AI.AudienceQA.TestPressA(); yield return new WaitForSeconds(4f); }
                Check(qa.AnyHandUp, $"{(voiceUp ? "voice" : "A")} on stage: hands go up (state {qa.StateName})");
                AI.AudienceQA.TestPressA();   // let the room choose
                SRPresenter.ResetStats();
                yield return new WaitForSeconds(1.5f);
                Check(qa.StateName == "Speaking" || qa.StateName == "AwaitingAnswer" || qa.StateName == "Thinking", $"someone asks (state {qa.StateName}): {qa.LastLine}");
                for (int i = 0; i < 60 && qa.StateName != "AwaitingAnswer"; i++) yield return new WaitForSeconds(0.5f);
                Check(qa.StateName == "AwaitingAnswer", $"waiting for your answer (state {qa.StateName}, voice rtf {AI.SRNeuralVoice.LastRtf:0.00})");
                AiQuestionCheck(qa.AiReady, AI.AudienceQA.LastQuestionFromAi, "hall", qa.LastLine);
                yield return new WaitForSeconds(1.2f);
                float look = AI.AudienceQA.LookError();
                Check(look >= 0f && look < 12f, $"the person asking looks at your face ({look:0.0} deg off)");
                Check(SRPresenter.Frames > 0 && SRPresenter.Hitches <= Mathf.Max(3, SRPresenter.Frames / 50), $"smooth while a voice is generated and spoken: {SRPresenter.Describe()}");
                if (voiceUp)
                {
                    // answer out loud: they react to what you said (a thank-you or a follow-up question)
                    string asked = qa.LastLine;
                    yield return SayToRoom(stt, "Good question. We tried it with forty students last term, and their nerves before a talk dropped by about half.");
                    for (int i = 0; i < 40 && qa.StateName == "AwaitingAnswer"; i++) yield return new WaitForSeconds(0.5f);
                    Check(qa.StateName != "AwaitingAnswer", $"your spoken answer is heard ('{qa.LastHeard}') and they respond (state {qa.StateName})");
                    for (int i = 0; i < 40 && qa.LastLine == asked; i++) yield return new WaitForSeconds(0.5f);
                    Log($"reply to the spoken answer: {qa.LastLine}");
                    yield return new WaitForSeconds(4f);
                }
                else
                {
                    AI.AudienceQA.TestPressA();   // done answering
                    yield return new WaitForSeconds(9f);
                }
                Log($"after answer: state {qa.StateName}: {qa.LastLine}");
            }

            // the menu pauses the session
            var menu = FindAnyObjectByType<SRMenu>();
            if (menu)
            {
                menu.Show(true);
                yield return null;
                Check(AudioListener.pause && !s.CanPresent, "menu open: audio paused, not presenting");
                float t0 = s.TalkSeconds;
                yield return new WaitForSecondsRealtime(1.2f);
                Check(Mathf.Abs(s.TalkSeconds - t0) < 0.05f, $"menu open: talk timer paused ({SRSession.FormatTime(t0)} -> {SRSession.FormatTime(s.TalkSeconds)})");
                menu.Show(false);
                yield return null;
                Check(!AudioListener.pause && s.CanPresent, "menu closed: back on");
            }

            // go back backstage: no questions there
            yield return WalkTo(new Vector2(7.6f, -4.6f), 20f, "upstage (leaving)");
            yield return WalkTo(new Vector2(8.4f, -6.2f), 20f, "behind the curtain");
            yield return WalkTo(new Vector2(10.3f, -6.4f), 20f, "stage door (stage side)");
            yield return WalkTo(new Vector2(10.3f, -7.8f), 15f, "stage door (backstage side)");
            yield return WalkTo(new Vector2(8.0f, -9.3f), 15f, "backstage");
            yield return new WaitForSeconds(1f);
            Check(!s.CanPresent, "backstage again: not presenting");
            // after the talk: brief feedback on the guide board backstage
            string gfb = SRDisplays.Current ? SRDisplays.Current.GuideFeedbackText : "";
            Check(gfb.Contains("YOUR FEEDBACK") && gfb.Contains("Well done") && gfb.Contains("Next time"), "after the talk: feedback on the guide board backstage: " + gfb.Replace("\n", " | "));
            for (int i = 0; i < 60 && s.FeedbackText != null && s.FeedbackText.Contains("writing a note"); i++) yield return new WaitForSeconds(0.5f);
            Log("hall feedback: " + (s.FeedbackText ?? "(none)").Replace("\n", " | "));
            Shot("hall_feedback", new Vector3(3.7f, 2.7f, -8.6f), new Vector3(3.7f, 2.6f, -7.15f), 55f);
            if (qa)
            {
                AI.AudienceQA.TestPressA();
                yield return new WaitForSeconds(2.5f);
                Check(!qa.AnyHandUp, $"A backstage after the talk: no hands up (state {qa.StateName})");
            }

            // teleport onto the stage floor and back (target validity)
            var loco = SRLocomotion.Instance;
            loco.TeleportTo(new Vector3(2f, 1.1f, -3.5f));
            yield return new WaitForSeconds(0.5f);
            Check(s.InPlace, "teleported onto the stage");
            loco.TeleportTo(new Vector3(8.0f, 1.1f, -9.3f));
            yield return new WaitForSeconds(0.5f);
        }

        // ------------------------------------------------------------------ board room
        IEnumerator Board()
        {
            yield return Load("BoardRoom");
            var s = SRSession.Current;
            Check(s && SRLocomotion.Instance, "board room has session + locomotion");
            if (!s || !SRLocomotion.Instance) yield break;
            var qa = AI.BoardroomQA.Instance;
            Check(qa && qa.isActiveAndEnabled, "board Q&A is on (headset too)");
            Check(!s.CanPresent, "in the corridor: not presenting");
            if (qa)
            {
                AI.BoardroomQA.TestPressA();
                yield return new WaitForSeconds(2.5f);
                Check(qa.StateName == "Presenting" || qa.StateName == "Starting", $"A in the corridor: no question (state {qa.StateName})");
            }
            yield return WalkTo(new Vector2(-4.2f, -2.8f), 20f, "corridor by the door");
            yield return WalkTo(new Vector2(-2.3f, -2.9f), 15f, "through the door");
            yield return WalkTo(new Vector2(-1.6f, -3.6f), 15f, "inside the boardroom");
            yield return new WaitForSeconds(1f);
            Check(!s.Started && s.ReadyToStart, $"inside the boardroom: waiting for you to start (started={s.Started}, ready={s.ReadyToStart})");
            Check(s.StartButtonText.Replace("\n", " ") == "START PITCH", $"table button reads START PITCH before the pitch ('{s.StartButtonText.Replace("\n", " ")}')");
            if (qa) AI.BoardroomQA.TestPressA(); else s.RequestStart();
            yield return new WaitForSeconds(0.5f);
            string bcd = SRDisplays.Current ? SRDisplays.Current.CountdownText : "";
            Check(s.Counting && bcd.Contains("<b>3</b>"), $"board: A starts a 3-2-1 countdown (shows '{bcd}')");
            yield return new WaitForSeconds(3.2f);
            Check(s.Started && s.CanPresent, "after the countdown: pitch started");
            Check(s.StartButtonText.Replace("\n", " ") == "ASK THE BOARD", $"table button back to ASK THE BOARD ('{s.StartButtonText.Replace("\n", " ")}')");
            // the board hears the pitch (speech recognition on the server)
            var bstt = AI.BoardroomQA.Stt;
            if (qa && bstt && bstt.UsesServer && bstt.Ready && (AI.SRNeuralVoice.Ready || AI.WindowsTTS.Supported))
            {
                yield return SayToRoom(bstt, "Our plan is to grow revenue by twenty percent next year by opening two new markets.");
                for (int i = 0; i < 24 && !qa.LastHeard.ToLowerInvariant().Contains("percent") && !qa.LastHeard.Contains("%"); i++) yield return new WaitForSeconds(0.5f);
                Check(qa.LastHeard.ToLowerInvariant().Contains("percent") || qa.LastHeard.Contains("%"),
                    $"the board hears your pitch ('{qa.LastHeard}' in {bstt.LastSeconds:0.0}s, server error: {bstt.LastServerError ?? "none"})");
            }
            else Log($"board voice test skipped (speech {(bstt ? (bstt.UsesServer ? "server" : "local") + ", ready " + bstt.Ready : "none")})");
            Check(SRDisplays.Current && SRDisplays.QaMount, "board: info on surfaces: " + s.DisplayText);
            Check(NoHeadLockedHud(), "board: nothing floating in front of your eyes");
            yield return Slides(s, "board");
            yield return Grabs("board");
            if (qa)
            {
                // every seat, not only whoever happens to ask: each member in turn looks at you from where you stand
                var looks = new List<string>();
                float worstLook = 0f;
                var eyeCam = Camera.main ? Camera.main.transform : null;
                if (eyeCam && SRLocomotion.Instance) Log($"  your eyes are {eyeCam.position.y - SRLocomotion.Instance.Feet.y:0.00} m above your feet");
                int lookShots = 0;
                yield return AI.BoardroomQA.TestEachLooks((name, err, detail) =>
                {
                    // a picture of the two members furthest round (shoulders turned), from beside them
                    var mem = qa.members.FirstOrDefault(x => x && x.displayName == name);
                    if (mem && mem.head && eyeCam && lookShots < 2)
                    {
                        Vector3 local = mem.transform.InverseTransformPoint(eyeCam.position);
                        if (Mathf.Abs(Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg) > 95f)
                        {
                            Vector3 head = mem.head.position;
                            Vector3 toYou = Vector3.ProjectOnPlane(eyeCam.position - head, Vector3.up).normalized;
                            Vector3 side = (toYou + mem.transform.forward).normalized;
                            Shot($"board_look_{name.Replace(' ', '_').Replace("'", "")}", head + side * 1.1f + Vector3.up * 0.1f, head - Vector3.up * 0.25f, 50f);
                            lookShots++;
                        }
                    }
                    looks.Add($"{name} {err:0.0}");
                    worstLook = Mathf.Max(worstLook, err < 0f ? 99f : err);
                    if (err < 0f || err >= 12f) Log("  look: " + detail);
                });
                Check(looks.Count > 0 && worstLook < 12f, $"board: every member can look you in the face from where you stand (worst {worstLook:0.0} deg: {string.Join(", ", looks)})");
            }
            if (qa)
            {
                yield return WaitForAi(() => qa.AiConnecting, () => qa.AiReady, "board");
                // a member may have jumped in on their own while you presented (they do on the headset): answer them
                // and let them finish, so the A below invites a new question rather than closing theirs
                if (qa.StateName != "Presenting") Log($"  a member jumped in on their own (state {qa.StateName}): {qa.LastLine}");
                bool answered = false;
                for (int i = 0; i < 80 && qa.StateName != "Presenting"; i++)
                {
                    if (qa.StateName == "AwaitingAnswer" && !answered) { AI.BoardroomQA.TestPressA(); answered = true; }
                    else if (qa.StateName != "AwaitingAnswer") answered = false;
                    yield return new WaitForSeconds(0.5f);
                }
                yield return new WaitForSeconds(0.5f);
                AI.BoardroomQA.TestPressA();
                yield return new WaitForSeconds(2f);
                Check(qa.StateName == "Speaking" || qa.StateName == "Thinking" || qa.StateName == "AwaitingAnswer", $"A in the room: a member asks (state {qa.StateName}): {qa.LastLine}");
                for (int i = 0; i < 40 && qa.StateName != "Speaking" && qa.StateName != "AwaitingAnswer"; i++) yield return new WaitForSeconds(0.25f);
                yield return new WaitForSeconds(1.2f);
                float look = AI.BoardroomQA.LookError();
                Check(look >= 0f && look < 12f, $"the board member asking looks at your face ({look:0.0} deg off, state {qa.StateName}; {AI.BoardroomQA.LookDetail()})");
                AiQuestionCheck(qa.AiReady, AI.BoardroomQA.LastQuestionFromAi, "board", qa.LastLine);
                yield return new WaitForSeconds(7f);
                AI.BoardroomQA.TestPressA();
                yield return new WaitForSeconds(9f);
                Log($"after answer: state {qa.StateName}: {qa.LastLine}");
            }
            // the pitch is over: brief feedback on the presenter display (the CEO's closing words do this)
            s.TalkFinished();
            yield return new WaitForSeconds(0.5f);
            string pfb = SRDisplays.Current ? SRDisplays.Current.PresenterFeedbackText : "";
            Check(pfb.Contains("YOUR FEEDBACK") && pfb.Contains("Next time"), "board: feedback on the presenter display after the pitch: " + pfb.Replace("\n", " | "));
            for (int i = 0; i < 60 && s.FeedbackText != null && s.FeedbackText.Contains("writing a note"); i++) yield return new WaitForSeconds(0.5f);
            yield return new WaitForSeconds(0.3f);
            Log("board feedback: " + (s.FeedbackText ?? "(none)").Replace("\n", " | "));
            Shot("board_feedback", new Vector3(0f, 1.45f, -3.0f), new Vector3(0f, 0.93f, -1.93f), 38f);
        }

        // ------------------------------------------------------------------ slides
        IEnumerator Slides(SRSession s, string where)
        {
            yield return new WaitForSeconds(0.5f);
            var sc = SRQuestionBank.Screen;
            Check(sc && sc.Count > 0, $"{where}: slide screen with {(sc ? sc.Count : 0)} slides");
            if (!sc) yield break;
            Check(sc.CurrentIndex == 0, $"{where}: show started on slide 1 (on {sc.CurrentIndex + 1})");
            {
                float tA = s.TalkSeconds;
                yield return new WaitForSecondsRealtime(1.2f);
                float tB = s.TalkSeconds;
                string shown = SRDisplays.Current ? SRDisplays.Current.TimerText : "";
                Check(tB - tA > 0.9f && shown.Contains(SRSession.FormatTime(tB)),
                    $"{where}: talk timer running on the presenter display ({SRSession.FormatTime(tA)} -> {SRSession.FormatTime(tB)}, shows '{shown}')");
            }
            if (PptxRenderer.LastLuma.Count > 0)
            {
                // a deck that came out blank is dropped for the samples, so check the renderer's own record too
                float lo = PptxRenderer.LastLuma.Min(), c = PptxRenderer.LastContrast.Min();
                Check(SlideLibrary.HasCustom && PptxRenderer.LastBlankCount == 0 && lo > 0.08f && c > 0.15f,
                    $"{where}: your slides rendered with content (darkest mean brightness {lo:0.00}, lowest contrast {c:0.00}, {PptxRenderer.LastLuma.Count} slides, {PptxRenderer.LastBlankCount} blank, drawn with {PptxRenderer.LastMethod}, {SystemInfo.graphicsDeviceType})");
            }
            if (where == "hall")
            {
                Shot("hall_podium", new Vector3(4.2f, 2.75f, -2.85f), new Vector3(4.1f, 2.3f, -1.9f), 70f);
                Shot("hall_ledwall", new Vector3(1.0f, 2.4f, 6f), new Vector3(0f, 5.7f, -6.8f), 70f);
                Shot("hall_confidence", new Vector3(4.2f, 2.75f, -2.85f), new Vector3(2.12f, 1.46f, -0.47f), 40f);
                Shot("hall_backstage", new Vector3(3.7f, 2.7f, -9.2f), new Vector3(3.7f, 2.6f, -7.15f), 62f);
            }
            else
            {
                Shot("board_table", new Vector3(0f, 1.62f, -3.55f), new Vector3(0f, 0.9f, -1.9f), 60f);
                Shot("board_wallscreen", new Vector3(0f, 1.5f, -1.0f), new Vector3(0f, 1.5f, -4.44f), 60f);
                Shot("board_corridor", new Vector3(-5.0f, 1.62f, -2.1f), new Vector3(-5.0f, 1.5f, -3.7f), 62f);
            }
            yield return new WaitForSeconds(0.4f);
            int a = SRPresenter.TestStep(+1);
            yield return new WaitForSeconds(0.4f);
            Check(a == Mathf.Min(1, sc.Count - 1), $"{where}: B = next slide (now {a + 1})");
            Check(s.DisplayText.Contains($"SLIDE {a + 1} /"), $"{where}: presenter display shows the slide number: {s.DisplayText}");
            int b = SRPresenter.TestStep(-1);
            yield return new WaitForSeconds(0.4f);
            Check(b == 0, $"{where}: Y = previous slide (now {b + 1})");
            yield return Interactions(sc, where);
            var cue = FindAnyObjectByType<LightingCue>();
            if (cue && where == "hall")
            {
                SRPresenter.TestStep(+1);
                yield return new WaitForSeconds(0.4f);
                float before = s.TalkSeconds;
                cue.Cue();   // START SHOW pressed again
                yield return null;
                Check(sc.CurrentIndex == 0, $"START SHOW restarts the slides (on {sc.CurrentIndex + 1})");
                Check(s.TalkSeconds < 1f, $"START SHOW resets the talk timer ({SRSession.FormatTime(before)} -> {SRSession.FormatTime(s.TalkSeconds)})");
            }
            Log($"{where} interactors: {SRPresenter.Describe()}");
        }

        /// <summary>The four Meta SDK interactions, driven through the SDK's own interactor code.</summary>
        IEnumerator Interactions(SlideCarousel sc, string where)
        {
            var eye = Camera.main ? Camera.main.transform.position : Vector3.zero;
            var res = new SRInteractionProbe.Result();
            // Poke: NEXT then BACK
            foreach (var (name, dir) in new[] { ("SR_PokeButton_Next", +1), ("SR_PokeButton_Prev", -1) })
            {
                var b = GameObject.Find(name);
                if (!b) { Check(false, $"{where}: {name} exists"); continue; }
                yield return new WaitForSeconds(0.4f);
                int before = sc.CurrentIndex;
                yield return SRInteractionProbe.Poke(b.transform, r => res = r);
                yield return new WaitForSeconds(0.1f);
                int want = Mathf.Clamp(before + dir, 0, sc.Count - 1);
                Check(res.selected && sc.CurrentIndex == want, $"{where}: POKE {name}: {res.detail}, slide {before + 1} -> {sc.CurrentIndex + 1}");
            }
            // Ray: every slide screen in reach, at the rig's own ray length, and the slide buttons by ray
            float len = SRInteractionProbe.RigRayLength();
            if (len < 0f) len = 15f;
            foreach (var ri in FindObjectsByType<Oculus.Interaction.RayInteractable>(FindObjectsInactive.Exclude))
            {
                string n = ri.transform.parent ? ri.transform.parent.name : ri.name;
                if (n.StartsWith("Person_") || n.StartsWith("Button_")) continue;   // people: tested by the Q&A; menu: closed
                var rend = ri.transform.parent ? ri.transform.parent.GetComponent<Renderer>() : null;
                Vector3 target = rend ? rend.bounds.center : ri.transform.position;
                yield return new WaitForSeconds(0.4f);
                int before = sc.CurrentIndex;
                yield return SRInteractionProbe.Ray(eye + Vector3.down * 0.25f, target, len, r => res = r, n);
                yield return new WaitForSeconds(0.1f);
                bool slideScreen = n.Contains("Screen");
                bool moved = sc.CurrentIndex != before || (before == sc.Count - 1);
                Check(res.selected && (!slideScreen || moved), $"{where}: RAY {res.detail}, slide {before + 1} -> {sc.CurrentIndex + 1}");
            }
        }

        /// <summary>
        /// Grab and Distance Grab, driven through the SDK's own controller grab interactors (the Grab / Distance Grab
        /// building blocks install a hand and a controller interactable on each prop). Grab: every prop within reach
        /// of where you stand. Distance Grab: every distance-grab prop, pulled from 1.5 m away. Pictures of each kind.
        /// </summary>
        /// <summary>Pairs of props whose solid colliders pass through each other by more than half a millimetre.</summary>
        static string Overlaps(IEnumerable<Oculus.Interaction.Grabbable> props)
        {
            var list = props.Where(p => p).Select(p => (name: p.name, cols: p.GetComponentsInChildren<Collider>().Where(c => c.enabled && !c.isTrigger && !(c is MeshCollider mc && !mc.convex)).ToArray())).ToList();
            var bad = new List<string>();
            for (int i = 0; i < list.Count; i++)
                for (int j = i + 1; j < list.Count; j++)
                {
                    float deepest = 0f;
                    foreach (var a in list[i].cols)
                        foreach (var b in list[j].cols)
                            if (Physics.ComputePenetration(a, a.transform.position, a.transform.rotation, b, b.transform.position, b.transform.rotation, out _, out float d))
                                deepest = Mathf.Max(deepest, d);
                    if (deepest > 0.0005f) bad.Add($"{list[i].name} inside {list[j].name} by {deepest * 1000f:0.0} mm");
                }
            return string.Join(", ", bad);
        }

        // ------------------------------------------------------------------ main menu: AI SERVER screen
        static string s_AiPanelReport = "not run";

        /// <summary>Main Menu in Play mode: opens AI SERVER like a button press, exercises it, takes pictures.</summary>
        public static string PlayTestAiPanel()
        {
            var p = SRAiSettingsPanel.Instance;
            if (!p) return "no AI settings panel (Main Menu scene in Play mode needed)";
            s_AiPanelReport = "running";
            p.StartCoroutine(AiPanelRoutine(p));
            return "started";
        }

        public static string PlayTestAiPanelReport() => s_AiPanelReport;

        static IEnumerator AiPanelRoutine(SRAiSettingsPanel p)
        {
            var sb = new System.Text.StringBuilder();
            var menu = p.GetComponent<SRMenu>();
            var root = p.transform;
            Vector3 look = root.position, cam = look - root.forward * 0.85f;
            IEnumerator Settle() { yield return null; for (int i = 0; i < 60 && p.Testing; i++) yield return new WaitForSeconds(0.25f); }
            string State() => $"server '{p.serverValue.text}', model '{p.modelValue.text}', key '{p.keyValue.text}', '{p.toggleLabel.text}' | {p.status.text}";

            yield return new WaitForSeconds(1f);
            Shot("menu_main", cam, look, 55f);
            sb.AppendLine("main menu AI button: " + (p.menuButtonLabel ? p.menuButtonLabel.text.Replace("\n", " / ") : "?"));
            menu.Run("ai");
            yield return Settle();
            sb.AppendLine($"opened: ai panel {p.aiPanel.activeSelf}, main panel {p.mainPanel.activeSelf}");
            sb.AppendLine("  " + State());
            Shot("menu_ai_panel", cam, look, 55f);

            p.Apply("server", "127.0.0.1");          // as typed on the keyboard: http:// and the port are added
            yield return Settle();
            sb.AppendLine($"typed '127.0.0.1' -> {AI.OllamaSettings.Url} ({AI.OllamaSettings.Source})");
            sb.AppendLine("  " + State());
            menu.Run("ai_pick");
            yield return new WaitForSeconds(0.5f);
            yield return Settle();
            sb.AppendLine($"NEXT MODEL -> {AI.OllamaSettings.Model}");
            sb.AppendLine("  " + State());
            p.Apply("server", "http://10.255.255.1:11434");   // nothing there
            yield return Settle();
            sb.AppendLine("unreachable server:");
            sb.AppendLine("  " + State());
            Shot("menu_ai_unreachable", cam, look, 55f);
            menu.Run("ai_toggle");
            yield return Settle();
            sb.AppendLine($"AI off: enabled {AI.OllamaSettings.Enabled}");
            sb.AppendLine("  " + State());
            menu.Run("ai_toggle");
            yield return Settle();
            menu.Run("ai_reset");
            yield return Settle();
            sb.AppendLine($"RESET -> {AI.OllamaSettings.Url} {AI.OllamaSettings.Model} ({AI.OllamaSettings.Source}), saved file left: {System.IO.File.Exists(AI.OllamaSettings.FilePath)}");
            sb.AppendLine("  " + State());
            menu.Run("ai_back");
            yield return null;
            sb.AppendLine($"BACK: main panel {p.mainPanel.activeSelf}, ai panel {p.aiPanel.activeSelf}");
            s_AiPanelReport = sb.ToString();
        }

        /// <summary>Waits while the room connects to the AI server (a model may need loading) and logs where questions come from.</summary>
        IEnumerator WaitForAi(System.Func<bool> connecting, System.Func<bool> ready, string where)
        {
            for (int i = 0; i < 180 && connecting(); i++) yield return new WaitForSeconds(0.5f);
            Log(ready()
                ? $"{where}: AI connected: {AI.OllamaSettings.Describe()}"
                : $"{where}: AI not connected ({AI.OllamaSettings.Describe()}: {AI.LocalLLM.LastStatus?.error ?? AI.LocalLLM.LastError ?? "off"}): questions come from the question bank");
        }

        /// <summary>With the AI connected, the question must come from it (not the question bank).</summary>
        /// <summary>Speaks text with one of the app's voices and feeds it to speech recognition, as if you had said it.</summary>
        IEnumerator SayToRoom(AI.SpeechToText stt, string text)
        {
            float[] src = null; int rate = 0;
            if (AI.SRNeuralVoice.Ready)
            {
                var t = AI.SRNeuralVoice.Synthesize(text, AI.SRNeuralVoice.NextVoice(false));
                while (!t.IsCompleted) yield return null;
                src = t.IsFaulted ? null : t.Result;
                rate = AI.SRNeuralVoice.SampleRate;
            }
            else if (AI.WindowsTTS.Supported)
            {
                // the PC's own voices (the neural voices may not be loaded in the editor)
                var t = AI.WindowsTTS.Synthesize(text, null, 0);
                while (!t.IsCompleted) yield return null;
                var clip = t.IsFaulted ? null : AI.WindowsTTS.LoadWav(t.Result);
                if (clip)
                {
                    var all = new float[clip.samples * clip.channels];
                    clip.GetData(all, 0);
                    src = new float[clip.samples];
                    for (int i = 0; i < clip.samples; i++) src[i] = all[i * clip.channels];
                    rate = clip.frequency;
                    Destroy(clip);
                }
            }
            if (src == null || src.Length == 0 || rate <= 0) { Log("SayToRoom: no voice for: " + text); yield break; }
            int n = (int)(src.Length * 16000L / rate);
            var dst = new float[n];
            for (int i = 0; i < n; i++)
            {
                float x = i * (float)rate / 16000f;
                int a = Mathf.Min((int)x, src.Length - 1), b = Mathf.Min(a + 1, src.Length - 1);
                dst[i] = Mathf.Lerp(src[a], src[b], x - (int)x);
            }
            stt.InjectSamples(dst);
            Log($"said to the room ({n / 16000f:0.0}s of speech): {text}");
        }

        void AiQuestionCheck(bool aiReady, bool fromAi, string where, string line)
        {
            if (aiReady) Check(fromAi, $"{where}: the question was written by the AI ({AI.OllamaSettings.Describe()}): {line}");
            else Log($"  {where}: question from the question bank (AI not connected): {line}");
        }

        static Transform PropOf(Oculus.Interaction.GrabInteractable g)
        {
            var gb = g.GetComponentInParent<Oculus.Interaction.Grabbable>();
            return gb ? gb.transform : g.transform;
        }

        IEnumerator Grabs(string where)
        {
            var eye = Camera.main ? Camera.main.transform.position : Vector3.zero;
            var res = new SRInteractionProbe.Result();
            float amount = 0f;
            bool shotGrab = false, shotDistance = false;

            var all = FindObjectsByType<Oculus.Interaction.GrabInteractable>(FindObjectsInactive.Exclude)
                .Where(g => g.Colliders != null && g.Colliders.Length > 0)
                .OrderBy(g => Vector3.Distance(g.Colliders[0].bounds.center, eye)).ToList();
            // what you can reach from where you stand (or, if nothing is, the two nearest)
            var near = all.Where(g => Vector3.Distance(g.Colliders[0].bounds.center, eye) < 2.5f).ToList();
            if (near.Count == 0) near = all.Take(2).ToList();
            Check(near.Count > 0, $"{where}: props with the Grab building block ({all.Count} in the room, testing {near.Count}: " +
                string.Join(", ", near.Select(g => $"{g.transform.parent.name} {Vector3.Distance(g.Colliders[0].bounds.center, eye):0.0} m")) + ")");
            foreach (var g in near)
            {
                // pictures of the first prop only: the same close-up camera with the grip closed, then lifted
                bool pictures = !shotGrab;
                shotGrab = true;
                Vector3 p0 = g.Colliders[0].bounds.center;
                Vector3 camPos = p0 + Vector3.ProjectOnPlane(eye - p0, Vector3.up).normalized * 0.55f + Vector3.up * 0.12f;
                Vector3 camLook = p0 + Vector3.up * 0.07f;
                // the other props within reach, so a neighbour nudged by the lifted prop goes back too (and is reported)
                Transform want = PropOf(g);
                var others = near.Select(PropOf).Where(t => t && t != want).Distinct().ToDictionary(t => t, t => (pos: t.position, rot: t.rotation));
                string heldName = "";
                yield return SRInteractionProbe.Grab(g, (r, lift, held) => { res = r; amount = lift; heldName = held; },
                    pictures ? (prop, step) => Shot($"{where}_grab_{prop.name}_{step}", camPos, camLook, 55f) : (System.Action<Transform, string>)null);
                var nudged = others.Where(kv => kv.Key && (kv.Key.position - kv.Value.pos).magnitude > 0.002f)
                    .Select(kv => $"{kv.Key.name} {(kv.Key.position - kv.Value.pos).magnitude * 100f:0.0} cm").ToList();
                foreach (var kv in others) SRInteractionProbe.Restore(kv.Key, kv.Value.pos, kv.Value.rot);
                Check(res.hovered && res.selected && heldName == want.name && amount > 0.10f && res.shadowOk && res.fallsAfter,
                    $"{where}: GRAB {res.detail}{(heldName == want.name ? "" : $" (WRONG PROP: wanted {want.name})")}{(nudged.Count > 0 ? ", nudged " + string.Join(", ", nudged) : "")}");
                yield return new WaitForSeconds(0.2f);
            }

            var far = FindObjectsByType<Oculus.Interaction.DistanceGrabInteractable>(FindObjectsInactive.Exclude)
                .OrderBy(d => Vector3.Distance(d.transform.position, eye)).ToList();
            Check(far.Count > 0, $"{where}: props with the Distance Grab building block ({far.Count})");
            foreach (var d in far)
            {
                Vector3 c = d.Colliders != null && d.Colliders.Length > 0 ? d.Colliders[0].bounds.center : d.transform.position;
                Vector3 toEye = Vector3.ProjectOnPlane(eye - c, Vector3.up);
                if (toEye.sqrMagnitude < 0.01f) toEye = Vector3.forward;
                Vector3 hand = c + toEye.normalized * 1.5f + Vector3.up * 0.3f;   // 1.5 m away, about chest height above it
                // pictures of the first prop only: over the shoulder of the hand, pointing at it, then with it in the hand
                bool pictures = !shotDistance;
                shotDistance = true;
                Vector3 dir = (c - hand).normalized;
                Vector3 sideways = Vector3.Cross(Vector3.up, dir).normalized;
                Vector3 camPos = hand - dir * 0.7f + Vector3.up * 0.25f + sideways * 0.2f;
                Vector3 camLook = Vector3.Lerp(hand, c, 0.45f);
                yield return SRInteractionProbe.DistanceGrab(d, hand, (r, gap, _) => { res = r; amount = gap; },
                    pictures ? (prop, step) => Shot($"{where}_distancegrab_{prop.name}_{step}", camPos, camLook, 60f) : (System.Action<Transform, string>)null);
                Check(res.hovered && res.selected && amount < 0.05f && res.shadowOk, $"{where}: DISTANCE GRAB {res.detail}");
                yield return new WaitForSeconds(0.2f);
            }
        }

        /// <summary>A picture from a point of view, saved next to the result file (shots/NAME.png), to check by eye.</summary>
        static void Shot(string name, Vector3 pos, Vector3 look, float fov = 60f)
        {
            try
            {
                var go = new GameObject("~ShotCam");
                var cam = go.AddComponent<Camera>();
                cam.stereoTargetEye = StereoTargetEyeMask.None;
                var data = go.AddComponent<UniversalAdditionalCameraData>();
                data.allowXRRendering = false;
                cam.fieldOfView = fov; cam.nearClipPlane = 0.03f; cam.farClipPlane = 200f;
                go.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(look - pos, Vector3.up));
                var rt = new RenderTexture(800, 450, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                cam.targetTexture = rt;
                cam.Render();
                var prev = RenderTexture.active; RenderTexture.active = rt;
                var tex = new Texture2D(800, 450, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, 800, 450), 0, 0); tex.Apply();
                RenderTexture.active = prev;
                string dir = Path.Combine(Application.persistentDataPath, "shots");
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(Path.Combine(dir, name + ".png"), tex.EncodeToPNG());
                cam.targetTexture = null;
                Destroy(tex); rt.Release(); Destroy(rt); Destroy(go);
            }
            catch (System.Exception e) { Debug.LogWarning("[AutoTest] shot " + name + ": " + e.Message); }
        }

        static bool NoHeadLockedHud()
        {
            var cam = Camera.main;
            if (!cam) return false;
            foreach (var c in cam.GetComponentsInChildren<Canvas>(true))
                if (c.name.Contains("HUD") || c.name.Contains("Hint") || c.name.Contains("ControlsCard")) return false;
            return !GameObject.Find("ControlsCard") && !GameObject.Find("SR_SessionHint");
        }

        // ------------------------------------------------------------------ frame rate
        /// <summary>The running XR display (headset), for the GPU frame time; null in a flat editor session.</summary>
        static UnityEngine.XR.XRDisplaySubsystem ActiveDisplay()
        {
            var displays = new List<UnityEngine.XR.XRDisplaySubsystem>();
            SubsystemManager.GetSubsystems(displays);
            foreach (var d in displays) if (d != null && d.running) return d;
            return null;
        }

        IEnumerator Measure(string label, float seconds = 5f)
        {
            yield return new WaitForSeconds(1.0f);
            int frames = 0; float worst = 0f, gpuSum = 0f; int gpuN = 0;
            var display = ActiveDisplay();
            float t0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t0 < seconds)
            {
                yield return null;
                frames++;
                worst = Mathf.Max(worst, Time.unscaledDeltaTime);
                if (display != null && display.running && display.TryGetAppGPUTimeLastFrame(out float g) && g > 0f) { gpuSum += g; gpuN++; }
            }
            float fps = frames / (Time.realtimeSinceStartup - t0);
            Log($"PERF {label,-22} {fps,5:0.0} fps  worst {worst * 1000f:0} ms  gpu {(gpuN > 0 ? (gpuSum / gpuN).ToString("0.0") + " ms" : "n/a")}");
        }

        IEnumerator Perf()
        {
            yield return Measure("baseline");

            var movers = FindObjectsByType<Light>(FindObjectsInactive.Exclude).Where(l => (!l.bakingOutput.isBaked || l.bakingOutput.lightmapBakeType == LightmapBakeType.Realtime)).ToList();
            foreach (var l in movers) l.enabled = false;
            yield return Measure("no moving-head lights");
            foreach (var l in movers) l.enabled = true;

            var beams = FindObjectsByType<Renderer>(FindObjectsInactive.Exclude)
                .Where(r => r.sharedMaterials.Any(m => m && (m.shader.name.Contains("AdditiveBeam") || m.shader.name.Contains("Haze")))).ToList();
            foreach (var r in beams) r.enabled = false;
            yield return Measure($"no beams/haze ({beams.Count})");
            foreach (var r in beams) r.enabled = true;

            var mixed = FindObjectsByType<Light>(FindObjectsInactive.Exclude).Where(l => l.bakingOutput.lightmapBakeType == LightmapBakeType.Mixed && l.type != LightType.Directional).ToList();
            foreach (var l in mixed) l.enabled = false;
            yield return Measure($"no mixed lights ({mixed.Count})");
            foreach (var l in mixed) l.enabled = true;

            var crowdRoot = GameObject.Find("Audience_Seated");
            var people = new List<GameObject>();
            if (crowdRoot)
                foreach (Transform p in crowdRoot.transform)
                    if (p.gameObject.activeSelf && !p.GetComponent<AI.AudienceAsker>() && !p.GetComponent<AudioSource>()) people.Add(p.gameObject);
            for (int i = 0; i < people.Count; i += 2) people[i].SetActive(false);
            yield return Measure($"half the crowd ({people.Count / 2} hidden)");
            for (int i = 0; i < people.Count; i += 2) people[i].SetActive(true);


            var probes = FindObjectsByType<ReflectionProbe>(FindObjectsInactive.Exclude).ToList();
            var glass = FindObjectsByType<Renderer>(FindObjectsInactive.Exclude).Where(r => r.sharedMaterials.Any(m => m && m.shader.name.Contains("Glass"))).ToList();
            foreach (var r in glass) r.enabled = false;
            yield return Measure($"no glass ({glass.Count})");
            foreach (var r in glass) r.enabled = true;

            foreach (var l in movers) l.enabled = false;
            foreach (var r in beams) r.enabled = false;
            yield return Measure("no movers + no beams");
            foreach (var l in mixed) l.enabled = false;
            yield return Measure("+ no mixed lights");
            foreach (var l in movers) l.enabled = true;
            foreach (var r in beams) r.enabled = true;
            foreach (var l in mixed) l.enabled = true;
            yield return Measure("baseline again");
        }
    }
}
