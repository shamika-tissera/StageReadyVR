using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace StageReady
{
    /// <summary>
    /// The practice session in a scene: are you presenting yet?
    ///   Conference Hall: you start backstage. At the podium you press START SHOW (or A) when you're ready; a 3-2-1
    ///                    countdown runs on the presenter display, then the lighting cue fires and the talk starts.
    ///                    Backstage you are not presenting: no questions, no audience judging you.
    ///   Board Room:      you start in the corridor. In the boardroom you press START PITCH (or A); after the same
    ///                    countdown the pitch starts and the button turns back into ASK THE BOARD.
    /// While the in-scene menu is open the session is paused (audio paused, no questions).
    /// Also muffles the room's sounds while you are outside it (backstage / corridor).
    /// Added to the practice scenes at runtime by SRBootstrap; the Q&amp;A, the audience mood and the HUD ask it
    /// whether you are presenting.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public class SRSession : MonoBehaviour
    {
        public enum Kind { Hall, Board }

        public static SRSession Current { get; private set; }
        /// <summary>True when there is no session (other scenes) or you are presenting and the menu is closed.</summary>
        public static bool CanPresentNow => !Current || Current.CanPresent;

        public Kind kind;
        /// <summary>Hall: the backstage area. Board: the boardroom itself.</summary>
        public Bounds zone;
        public LightingCue cue;

        public bool Started { get; private set; }
        public bool InPlace { get; private set; }
        /// <summary>The 3-2-1 countdown before the talk / pitch is running.</summary>
        public bool Counting { get; private set; }
        /// <summary>3, 2, 1 during the countdown.</summary>
        public int CountdownNumber { get; private set; }
        /// <summary>Where you start from: at the podium (Hall) or in the boardroom (Board).</summary>
        public bool AtStartSpot => kind == Kind.Hall ? (cue && cue.SpeakerAtPodium) : InPlace;
        /// <summary>In position and waiting for you to press START.</summary>
        public bool ReadyToStart => !Started && !Counting && AtStartSpot;
        /// <summary>What the board room's poke button says right now (tests).</summary>
        public string StartButtonText => m_StartButton ? m_StartButton.text : "";
        public const float CountdownSeconds = 3f;
        public bool MenuOpen { get; private set; }
        public bool CanPresent => Started && InPlace && !MenuOpen;
        public event Action<bool> PresentingChanged;

        /// <summary>
        /// How long the talk / pitch has been running, in seconds. Starts at the podium (Hall) or when you walk into
        /// the boardroom (Board), pauses while the menu is open, and goes back to 0 when the show is restarted (START SHOW).
        /// Shown on the presenter display (and the guide board once the talk is on).
        /// </summary>
        public float TalkSeconds { get; private set; }
        public bool TimerRunning => Started && !MenuOpen;
        public void ResetTimer()
        {
            TalkSeconds = 0f;
            // a new (or restarted) talk: fresh statistics, no feedback yet
            m_FeedbackText = null; m_Coach = null; m_FeedbackOnPresenter = false; m_HighestSlide = 0; m_CoachAsk++;
            var mood = Mood;
            if (mood) mood.ResetStats();
        }

        /// <summary>m:ss, or h:mm:ss after an hour.</summary>
        public static string FormatTime(float seconds)
        {
            int s = Mathf.Max(0, Mathf.FloorToInt(seconds));
            int h = s / 3600, m = s / 60 % 60, sec = s % 60;
            return h > 0 ? $"{h}:{m:00}:{sec:00}" : $"{m}:{sec:00}";
        }

        Transform m_Cam;
        bool m_Last;
        SRDisplays m_Displays;
        string m_Flash;
        float m_FlashUntil, m_OnAirUntil;
        readonly List<AudioLowPassFilter> m_Room = new List<AudioLowPassFilter>();
        readonly List<AudioLowPassFilter> m_Outside = new List<AudioLowPassFilter>();
        float m_CountStart, m_GoUntil, m_BuzzOff;
        int m_LastTick = -1;
        AudioSource m_Sfx;
        AudioClip m_TickClip, m_GoClip;
        TMPro.TMP_Text m_StartButton;
        // feedback after the talk
        string m_FeedbackText, m_Coach;
        bool m_FeedbackOnPresenter, m_WasInPlace, m_CoachBusy;
        int m_FeedbackSlide = -1, m_HighestSlide, m_CoachAsk, m_CoachWords = -1;
        AudienceMood m_Mood;
        AudienceMood Mood => m_Mood ? m_Mood : (m_Mood = AudienceMood.Main ? AudienceMood.Main : FindAnyObjectByType<AudienceMood>());
        // the start button's label: before the talk, during the 3-2-1, and once the talk is running
        // (in the hall a press after the start restarts the slides; in the board room it invites a question)
        const string k_StartShow = "START\nSHOW", k_RestartShow = "RESTART\nSHOW";
        const string k_StartPitch = "START\nPITCH", k_AskBoard = "ASK THE\nBOARD";

        // ------------------------------------------------------------------ setup
        public static SRSession Create(Scene scene)
        {
            Kind k;
            if (scene.name == "ConferenceHall") k = Kind.Hall;
            else if (scene.name == "BoardRoom") k = Kind.Board;
            else return null;
            var go = new GameObject("SR_Session");
            SceneManager.MoveGameObjectToScene(go, scene);
            var s = go.AddComponent<SRSession>();
            s.kind = k;
            SRPresenter.Attach(go);
            if (k == Kind.Hall)
            {
                // Backstage_Floor spans x -1.4..13, z -12..-7 (top at 1.10); its walls reach 4.75 m
                s.zone = new Bounds(new Vector3(5.8f, 2.9f, -9.55f), new Vector3(14.6f, 4.2f, 5.0f));
                s.cue = FindAnyObjectByType<LightingCue>();
                // the talk starts when you press START SHOW at the podium, not as soon as you get there
                if (s.cue) s.cue.autoTrigger = false;
            }
            else
            {
                // Floor_Carpet spans x -3..3, z -4.5..4.5; the corridor is beyond the door at x -3.1
                s.zone = new Bounds(new Vector3(0f, 1.5f, 0f), new Vector3(6.0f, 3.4f, 9.0f));
            }
            return s;
        }

        void Awake()
        {
            Current = this;
            AudioListener.pause = false;
        }

        void OnDestroy()
        {
            if (Current == this) Current = null;
            AudioListener.pause = false;
        }

        void Start()
        {
            // menu and button sounds must still play while the session is paused
            foreach (var b in FindObjectsByType<SRButtonFeedback>(FindObjectsInactive.Include))
                if (b.clickSound) b.clickSound.ignoreListenerPause = true;
            foreach (var m in FindObjectsByType<SRMenu>(FindObjectsInactive.Include))
                if (m.openSound) m.openSound.ignoreListenerPause = true;

            // sound of the room vs sound of the place outside it
            foreach (var a in FindObjectsByType<AudioSource>(FindObjectsInactive.Include))
            {
                if (a.spatialBlend < 0.5f || a.GetComponentInParent<OVRCameraRig>() || a.GetComponentInParent<SRMenu>()) continue;
                if (a.GetComponent<SRButtonFeedback>()) continue;
                string n = a.name;
                bool outside = n.Contains("Backstage") || n.Contains("Corridor");
                var lp = a.GetComponent<AudioLowPassFilter>();
                if (!lp) lp = a.gameObject.AddComponent<AudioLowPassFilter>();
                lp.cutoffFrequency = 22000f;
                (outside ? m_Outside : m_Room).Add(lp);
            }
            m_Displays = SRDisplays.Build(this);

            // countdown sounds (a real click for 3-2-1 and a bell for "go"), heard even with the session paused
            m_Sfx = gameObject.AddComponent<AudioSource>();
            m_Sfx.playOnAwake = false; m_Sfx.spatialBlend = 0f; m_Sfx.ignoreListenerPause = true; m_Sfx.volume = 0.8f;
            m_TickClip = Resources.Load<AudioClip>("Sounds/countdown_tick");
            m_GoClip = Resources.Load<AudioClip>("Sounds/countdown_go");

            // the start button (podium in the hall, table in the board room) shows where you are:
            // START, then 3-2-1, then what a press does once the talk is running
            string find = kind == Kind.Hall ? "START SHOW" : "ASK THE BOARD";
            foreach (var t in FindObjectsByType<TMPro.TMP_Text>(FindObjectsInactive.Include))
                if (t.text.Replace("\n", " ").Trim() == find)
                {
                    m_StartButton = t;
                    // longer labels (RESTART SHOW) shrink to fit instead of spilling off the button
                    t.fontSizeMax = t.fontSize;
                    t.fontSizeMin = t.fontSize * 0.45f;
                    t.enableAutoSizing = true;
                    break;
                }
        }

        // ------------------------------------------------------------------ state
        public void SetMenuOpen(bool open)
        {
            MenuOpen = open;
            AudioListener.pause = open;
            if (open && Counting) { Counting = false; Flash("Countdown stopped. Press START again when you're ready."); }
        }

        /// <summary>
        /// START SHOW / START PITCH / A before the talk: starts the 3-2-1 countdown (the talk starts at the end of it).
        /// Returns true while the session handles the start, false once the talk is already running.
        /// </summary>
        public bool RequestStart()
        {
            if (Started) return false;
            if (Counting) return true;
            if (MenuOpen) { Flash("Close the menu first."); return true; }
            if (!AtStartSpot) { Flash(NotYetMessage); return true; }
            Counting = true;
            m_CountStart = Time.unscaledTime;
            m_LastTick = -1;
            CountdownNumber = 3;
            ClearFlash();
            return true;
        }

        void UpdateCountdown()
        {
            float t = Time.unscaledTime - m_CountStart;
            int n = Mathf.CeilToInt(CountdownSeconds - t);   // 3, 2, 1, then 0 = go
            if (n != m_LastTick)
            {
                m_LastTick = n;
                CountdownNumber = Mathf.Max(n, 0);
                bool go = n <= 0;
                var clip = go ? m_GoClip : m_TickClip;
                if (m_Sfx && clip) m_Sfx.PlayOneShot(clip, go ? 0.9f : 0.7f);
                Buzz(go ? 0.6f : 0.3f);
            }
            if (t >= CountdownSeconds) GoLive();
        }

        void GoLive()
        {
            Counting = false;
            m_GoUntil = Time.unscaledTime + 1.3f;
            Started = true;
            ResetTimer();
            if (cue) cue.CueNow();
        }

        void Buzz(float amp)
        {
            try { OVRInput.SetControllerVibration(0.5f, amp, OVRInput.Controller.Touch); m_BuzzOff = Time.unscaledTime + 0.09f; } catch { }
        }

        /// <summary>Shows a short message on the room's displays (e.g. why the audience can't ask yet).</summary>
        public void Flash(string message, float seconds = 3.5f)
        {
            m_Flash = message;
            m_FlashUntil = Time.unscaledTime + seconds;
        }

        /// <summary>Drops the current message (e.g. "show started" once you have moved on to the next slide).</summary>
        public void ClearFlash() => m_FlashUntil = 0f;

        public string NotYetMessage => kind == Kind.Hall
            ? (Started ? "You're backstage. Go back on stage to take questions." : "Your talk hasn't started. Go to the podium on stage, then press START SHOW.")
            : (Started ? "Go back into the boardroom to take questions." : "Walk into the boardroom first, then press START PITCH.");

        /// <summary>A (or a question button) pressed while you can't present: starts the countdown if you're in place.</summary>
        public static void NotYet()
        {
            if (!Current) return;
            if (!Current.Started && !Current.MenuOpen && (Current.Counting || Current.AtStartSpot)) { Current.RequestStart(); return; }
            Current.Flash(Current.MenuOpen ? "Close the menu first." : Current.NotYetMessage);
        }

        /// <summary>Test hook: start the show without walking there (no countdown).</summary>
        public void ForceStart() { Counting = false; Started = true; if (cue) cue.Cue(); }

        void Update()
        {
            if (!m_Cam && Camera.main) m_Cam = Camera.main.transform;
            if (!m_Cam) return;
            Vector3 head = m_Cam.position;
            bool inZone = zone.Contains(head);
            if (kind == Kind.Hall)
            {
                InPlace = !inZone;                       // anywhere in the hall except backstage
                if (!Started && cue && cue.IsCued) Started = true;
            }
            else
            {
                InPlace = inZone;                        // inside the boardroom (the pitch starts with START PITCH)
            }
            if (Counting) UpdateCountdown();
            if (m_BuzzOff > 0f && Time.unscaledTime > m_BuzzOff)
            {
                m_BuzzOff = 0f;
                try { OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.Touch); } catch { }
            }
            if (m_StartButton)
            {
                bool hall = kind == Kind.Hall;
                string want = Started ? (hall ? k_RestartShow : k_AskBoard)
                            : Counting ? (CountdownNumber > 0 ? CountdownNumber.ToString() : "GO")
                            : (hall ? k_StartShow : k_StartPitch);
                if (m_StartButton.text != want) m_StartButton.text = want;
            }

            // feedback: walking off stage / out of the boardroom after the talk shows it on the guide board there;
            // a slide change hides it on the presenter display (you're carrying on)
            int slide = SRQuestionBank.SlideIndex;
            if (Started && InPlace) m_HighestSlide = Mathf.Max(m_HighestSlide, slide + 1);
            if (Started && m_WasInPlace && !InPlace && !MenuOpen) TalkFinished(false);
            m_WasInPlace = InPlace;
            if (m_FeedbackOnPresenter && slide != m_FeedbackSlide) m_FeedbackOnPresenter = false;

            // talk timer (unscaled, and at most a quarter second per frame so time with the app paused, e.g. the
            // headset taken off, doesn't count)
            if (TimerRunning) TalkSeconds += Mathf.Min(Time.unscaledDeltaTime, 0.25f);

            bool can = CanPresent;
            if (can != m_Last)
            {
                m_Last = can;
                if (can && !MenuOpen) m_OnAirUntil = Time.unscaledTime + 3f;
                PresentingChanged?.Invoke(can);
            }

            // muffle the room from outside it, and the outside from inside
            bool outsideRoom = kind == Kind.Hall ? inZone : !inZone;
            float dt = Time.unscaledDeltaTime;
            foreach (var lp in m_Room) if (lp) lp.cutoffFrequency = Mathf.MoveTowards(lp.cutoffFrequency, outsideRoom ? 700f : 22000f, 30000f * dt);
            foreach (var lp in m_Outside) if (lp) lp.cutoffFrequency = Mathf.MoveTowards(lp.cutoffFrequency, outsideRoom ? 22000f : 900f, 30000f * dt);

            UpdateHud();
        }

        // ------------------------------------------------------------------ hints on the displays
        string GuideHint()
        {
            if (Time.unscaledTime < m_FlashUntil) return m_Flash;
            if (kind == Kind.Hall)
            {
                if (Counting) return "Starting...";
                if (!Started) return "Your talk starts at the podium.\nGo through the stage door, step up to the podium, then press START SHOW (or A).";
                return InPlace ? "You're on stage. Your talk is running.\nEnd with \"thank you for listening\" (or walk off stage) for your feedback." : "You're backstage.\nGo back through the stage door to carry on with your talk.";
            }
            if (Counting) return "Starting...";
            if (!Started) return "Your pitch starts in the boardroom.\nWalk in, then press START PITCH (or A) on the table.";
            return InPlace ? "You're in the boardroom. Your pitch is running." : "Go back into the boardroom to carry on.";
        }

        string PresenterHint()
        {
            if (Counting) return "";
            if (Time.unscaledTime < m_FlashUntil) return m_Flash;
            if (MenuOpen) return "Paused (menu open).";
            if (Time.unscaledTime < m_OnAirUntil)
                return kind == Kind.Hall ? "<color=#7CFF8A>You're on.</color> The audience is listening." : "<color=#7CFF8A>The board is ready.</color> Start your pitch.";
            if (!Started)
            {
                if (AtStartSpot)
                    return kind == Kind.Hall
                        ? "Ready? Press <b>START SHOW</b> or <b>A</b> to begin.\nYou'll get a 3-2-1 countdown."
                        : "Ready? Press <b>START PITCH</b> or <b>A</b> to begin.\nYou'll get a 3-2-1 countdown.";
                return kind == Kind.Hall ? "Step up to the podium, then press <b>START SHOW</b>." : "Walk in, then press <b>START PITCH</b>.";
            }
            if (!InPlace) return kind == Kind.Hall ? "You're backstage." : "You're outside the boardroom.";
            return kind == Kind.Hall ? "Talk running. Press <b>A</b> when you want questions.\nEnd with \"thank you for listening\" for your feedback."
                                     : "Pitch running. The board may jump in with questions.\nSay \"any questions?\" at the end for the Q&A and your feedback.";
        }

        void UpdateHud()
        {
            if (!m_Displays) return;
            m_Displays.SetHints(GuideHint(), PresenterHint());
            string fb = FeedbackText;
            m_Displays.SetFeedback(Started && !InPlace ? fb : null, m_FeedbackOnPresenter && InPlace && !Counting && !MenuOpen ? fb : null);
            m_Displays.SetCountdown(Counting
                ? $"<size=60><color=#B8C4D6>Starting in</color></size>\n<b>{CountdownNumber}</b>"
                : Time.unscaledTime < m_GoUntil ? "<b><color=#7CFF8A>GO</color></b>" : null);
        }

        // ------------------------------------------------------------------ feedback after the talk
        /// <summary>The feedback after the talk (with the AI coach's note once it arrives), or null before the talk ends.</summary>
        public string FeedbackText => m_FeedbackText == null ? null
            : m_FeedbackText + (m_Coach != null ? "\n<color=#B8C4D6><i>Coach:</i></color> " + m_Coach
                                : m_CoachBusy ? "\n<color=#7D8796><i>Coach is writing a note...</i></color>" : "");

        /// <summary>The talk is over (applause, the CEO's closing words, or you walked off): brief feedback on the
        /// presenter display (onPresenter) and the guide board.</summary>
        public void TalkFinished(bool onPresenter = true)
        {
            if (!Started) return;
            m_FeedbackText = BuildFeedback();
            if (onPresenter) { m_FeedbackOnPresenter = true; m_FeedbackSlide = SRQuestionBank.SlideIndex; }
            var st = Mood ? Mood.Stats : null;
            // a short personal note from the AI, about what you said (once per new stretch of talk)
            if (st != null && st.words >= 15 && st.words != m_CoachWords && !m_CoachBusy && StageReady.AI.OllamaSettings.Enabled)
            {
                m_CoachWords = st.words;
                StartCoroutine(AskCoach(st, m_CoachAsk));
            }
        }

        /// <summary>Hides the feedback on the presenter display (e.g. more questions are coming).</summary>
        public void HideFeedback() => m_FeedbackOnPresenter = false;

        string BuildFeedback()
        {
            bool hall = kind == Kind.Hall;
            string who = hall ? "audience" : "board";
            var st = Mood ? Mood.Stats : null;
            int slides = SRQuestionBank.Screen ? SRQuestionBank.Screen.Count : 0;
            float eng = st != null ? st.Engagement : 0f;
            string verdict = eng > 0.72f ? (hall ? "Great talk!" : "Great pitch!") : eng > 0.58f ? (hall ? "Good talk" : "Good pitch")
                           : eng > 0.42f ? "A solid start" : "Keep practising";
            string mood = eng > 0.75f ? "Engaged" : eng > 0.55f ? "Attentive" : eng > 0.35f ? "Drifting" : "Losing interest";
            var good = new List<string>();
            var work = new List<string>();
            if (st != null && st.seconds > 5f)
            {
                if (st.Facing >= 0.8f) good.Add($"You faced the {who} {Pct(st.Facing)} of the time.");
                else work.Add($"Face the {who} more ({Pct(st.Facing)} of the time). Glance at a slide, then turn back.");
                if (st.AllSides >= 0.55f) good.Add(hall ? "Your eye contact reached every part of the room." : "You looked round the whole table.");
                else work.Add(hall ? "Spread your eye contact: left, middle and right." : "Look round the whole table, not just one or two people.");
                float wpm = st.WordsPerMinute;
                if (wpm > 0f)
                {
                    if (wpm > 175f) work.Add($"Slow down a little: about {wpm:0} words a minute (aim for 130-160).");
                    else if (wpm < 100f) work.Add($"Pick up the pace a little: about {wpm:0} words a minute (aim for 130-160).");
                    else good.Add($"Good pace: about {wpm:0} words a minute.");
                }
                if (st.words >= 20)
                {
                    float perMin = st.fillers / Mathf.Max(1f, st.seconds / 60f);
                    string top = st.TopFiller != null ? ", mostly '" + st.TopFiller + "'" : "";
                    if (st.fillers >= 3 && perMin > 2.5f) work.Add($"Fewer filler words ({st.fillers}{top}). Pause instead.");
                    else good.Add("Hardly any filler words.");
                }
                if (st.longPauses >= 2) work.Add($"{st.longPauses} long silences. A few notes on a cue card help you keep going.");
                if (st.answers > 0) good.Add($"You answered {st.answers} question{(st.answers == 1 ? "" : "s")}.");
            }
            if (slides > 0 && m_HighestSlide >= slides && good.Count < 2) good.Add("You got through all your slides.");
            if (good.Count == 0) good.Add("You got up and gave it a go. That's how confidence grows.");
            if (work.Count == 0) work.Add(hall ? "Try the boardroom next: the board asks harder questions." : "Try a longer Q&A next time.");

            var sb = new System.Text.StringBuilder();
            sb.Append($"<b>YOUR FEEDBACK</b>   <color=#7CFF8A><b>{verdict}</b></color>\n");
            sb.Append($"<color=#B8C4D6>Time {FormatTime(TalkSeconds)}   ·   slide {Mathf.Max(1, m_HighestSlide)} of {Mathf.Max(slides, 1)}   ·   {(hall ? "Audience" : "Board")}: {mood} ({Pct(eng)})</color>\n");
            for (int i = 0; i < Mathf.Min(2, good.Count); i++) sb.Append("<color=#7CFF8A>Well done:</color> ").Append(good[i]).Append('\n');
            for (int i = 0; i < Mathf.Min(2, work.Count); i++) sb.Append("<color=#FFD27A>Next time:</color> ").Append(work[i]).Append('\n');
            return sb.ToString().TrimEnd('\n');
        }

        static string Pct(float x) => Mathf.RoundToInt(Mathf.Clamp01(x) * 100f) + "%";

        System.Collections.IEnumerator AskCoach(AudienceMood.TalkStats st, int ask)
        {
            m_CoachBusy = true;
            bool hall = kind == Kind.Hall;
            string words = st.transcript.ToString();
            if (words.Length > 2500) words = words.Substring(words.Length - 2500);
            int mins = Mathf.Max(1, Mathf.RoundToInt(TalkSeconds / 60f));
            string facts = $"Talk length about {mins} minute{(mins == 1 ? "" : "s")}; faced the {(hall ? "audience" : "board")} {Pct(st.Facing)} of the time; " +
                           $"eye contact with every part of the room {Pct(st.AllSides)} of the time; {st.fillers} filler words; " +
                           st.longPauses + " long silences; " + (st.WordsPerMinute > 0 ? Mathf.RoundToInt(st.WordsPerMinute) + " words a minute; " : "") +
                           st.answers + " questions answered.";
            var msgs = new[]
            {
                AI.LocalLLM.M("system", "You are a warm, practical public-speaking coach. Reply with exactly two short sentences, 35 words at most in total: " +
                    "first one specific thing they did well, then one specific thing to improve next time. Talk to them directly as \"you\". " +
                    "Refer to what they actually said, and don't contradict the measurements. No greeting, no lists, no quotation marks."),
                AI.LocalLLM.M("user", $"The speaker gave a {(hall ? "talk to a conference audience" : "pitch to a company board")} in a VR practice app.\n" +
                    $"Measurements: {facts}\nWhat they said (speech recognition):\n\"\"\"{words}\"\"\""),
            };
            string reply = null;
            yield return AI.LocalLLM.Chat(msgs, r => reply = r, 0.5f, 90, 40);
            m_CoachBusy = false;
            if (ask != m_CoachAsk || string.IsNullOrWhiteSpace(reply)) yield break;   // the talk was restarted meanwhile, or no AI
            reply = reply.Replace("\n", " ").Replace("\"", "").Trim();
            if (reply.Length > 260) { int cut = reply.LastIndexOf('.', 259); reply = cut > 60 ? reply.Substring(0, cut + 1) : reply.Substring(0, 257) + "..."; }
            m_Coach = reply;
        }

        /// <summary>Test: what the displays show.</summary>
        public string DisplayText => m_Displays ? m_Displays.Describe() : "no displays";
    }

    /// <summary>Adds the session, locomotion and test helpers to every scene as it loads.</summary>
    static class SRBootstrap
    {
        static bool s_Hooked;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Init()
        {
            if (!s_Hooked) { s_Hooked = true; SceneManager.sceneLoaded += (s, m) => Setup(s); }
            Setup(SceneManager.GetActiveScene());
        }

        static void Setup(Scene scene)
        {
            AudioListener.pause = false;
            var rig = UnityEngine.Object.FindAnyObjectByType<OVRCameraRig>();
            if (rig && !rig.GetComponent<SRLocomotion>() && scene.name != SRMenu.MainMenuScene) rig.gameObject.AddComponent<SRLocomotion>();
            if (!SRSession.Current || SRSession.Current.gameObject.scene != scene) SRSession.Create(scene);
            SRAutoTest.OnSceneLoaded(scene);
        }
    }
}
