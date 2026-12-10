using UnityEngine;
using UnityEngine.UI;

namespace StageReady
{
    /// <summary>
    /// Information lives on real surfaces in the room, not floating in front of your eyes:
    ///   - a guide board on the wall where you start (backstage / corridor): what to do next and the controls,
    ///   - a presenter display where you present (on the podium / at the end of the boardroom table): slide number and
    ///     title, what's happening, and the Q&amp;A status strip.
    /// Built at runtime by SRSession for the Conference Hall and the Board Room.
    /// </summary>
    public class SRDisplays : MonoBehaviour
    {
        public static SRDisplays Current { get; private set; }
        /// <summary>Where the Q&amp;A scripts put their status strip (a spot on the presenter display).</summary>
        public static Transform QaMount => Current ? Current.m_QaMount : null;
        /// <summary>World metres per UI pixel for a 1100 px wide strip that fits the presenter display.</summary>
        public static float QaScale => Current ? Current.m_QaScale : 0.00055f;

        SRSession m_Session;
        Text m_GuideStatus, m_SlideNo, m_SlideTitle, m_PresenterHint, m_Mood, m_Timer, m_GuideTimer;
        int m_LastSecs = -1, m_LastTimerState = -1;
        Image m_MoodFill;
        AudienceMood m_AudienceMood;
        string m_LastMood;
        Transform m_QaMount;
        float m_QaScale;
        int m_LastIndex = -1, m_LastCount = -1;
        string m_LastGuide, m_LastPresenter, m_LastCountdown;
        Text m_Countdown;
        // feedback after the talk: over the presenter display, and in place of the guide board's status + controls
        Text m_Feedback, m_GuideFeedback, m_GuideControls;
        Image m_FeedbackBack;
        string m_LastFeedback, m_LastGuideFeedback;
        Image m_CountdownBack;

        static Sprite s_White;
        static Sprite WhiteSprite()
        {
            if (s_White) return s_White;
            var t = new Texture2D(4, 4); var px = new Color32[16];
            for (int i = 0; i < 16; i++) px[i] = new Color32(255, 255, 255, 255);
            t.SetPixels32(px); t.Apply();
            return s_White = Sprite.Create(t, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f));
        }

        static Font UiFont => Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        static readonly Color k_Amber = new Color(1f, 0.82f, 0.48f);

        // ------------------------------------------------------------------ setup
        public static SRDisplays Build(SRSession session)
        {
            var go = new GameObject("SR_Displays");
            go.transform.SetParent(session.transform, false);
            var d = go.AddComponent<SRDisplays>();
            d.m_Session = session;
            Current = d;
            if (session.kind == SRSession.Kind.Hall)
            {
                // guide board on the backstage side of the stage back wall (face at z -7.15), clear of the
                // "Quiet please" sign and the backstage TV
                d.BuildGuide(Mount(new Vector3(3.7f, 2.6f, -9.0f), Vector3.forward, new Vector3(3.7f, 2.6f, -7.2f)), new Vector2(1.3f, 0.85f), "Conference Hall");
                // presenter display standing on the far edge of the podium top (2.22 m), tilted up toward you
                d.BuildPresenter(new Vector3(4.10f, 2.295f, -1.975f), Quaternion.Euler(26f, 0f, 0f), new Vector2(0.50f, 0.22f));
            }
            else
            {
                // guide board on the corridor's south wall (face at z -3.70), just before the door
                d.BuildGuide(Mount(new Vector3(-5.0f, 1.5f, -2.8f), Vector3.back, new Vector3(-5.0f, 1.5f, -3.65f)), new Vector2(1.2f, 0.78f), "Board Room");
                // presenter display at your end of the boardroom table (top 0.75 m), behind the buttons and the clicker
                d.BuildPresenter(new Vector3(0f, 0.77f, -1.98f), Quaternion.Euler(22f, 0f, 0f), new Vector2(0.56f, 0.31f));
            }
            SlideCarousel.SlideChanged += d.OnSlide;
            // the old physical meter hung half off the podium / table edge: its job is on the presenter display now
            foreach (var t in FindObjectsByType<Transform>(FindObjectsInactive.Exclude))
                if (t.name == "SR_AudienceMeter") t.gameObject.SetActive(false);
            return d;
        }

        void OnDestroy()
        {
            SlideCarousel.SlideChanged -= OnSlide;
            if (Current == this) Current = null;
        }

        /// <summary>Finds the wall face with a ray (pose on the wall, facing away from the viewer); fallback if nothing is hit.</summary>
        static Pose Mount(Vector3 from, Vector3 dir, Vector3 fallback)
        {
            if (Physics.Raycast(from, dir, out var hit, 6f, ~0, QueryTriggerInteraction.Ignore))
                return new Pose(hit.point + hit.normal * 0.045f, Quaternion.LookRotation(-hit.normal, Vector3.up));
            return new Pose(fallback, Quaternion.LookRotation(dir, Vector3.up));
        }

        // ------------------------------------------------------------------ building blocks
        static RectTransform Panel(Transform parent, string name, Vector2 px, float scale)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var c = go.AddComponent<Canvas>();
            c.renderMode = RenderMode.WorldSpace;
            go.AddComponent<CanvasScaler>().dynamicPixelsPerUnit = 3f;
            var rt = (RectTransform)go.transform;
            rt.sizeDelta = px;
            rt.localScale = Vector3.one * scale;
            return rt;
        }

        static Image Box(Transform parent, string name, Color color, Vector2 anchorMin, Vector2 anchorMax, Vector2 offMin, Vector2 offMax)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = anchorMin; rt.anchorMax = anchorMax; rt.offsetMin = offMin; rt.offsetMax = offMax;
            var img = go.AddComponent<Image>();
            img.color = color; img.raycastTarget = false;
            return img;
        }

        static Text Label(Transform parent, string name, int size, Color color, TextAnchor anchor, Vector2 anchorMin, Vector2 anchorMax, Vector2 offMin, Vector2 offMax)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = anchorMin; rt.anchorMax = anchorMax; rt.offsetMin = offMin; rt.offsetMax = offMax;
            var t = go.AddComponent<Text>();
            t.font = UiFont; t.fontSize = size; t.color = color; t.alignment = anchor; t.supportRichText = true;
            t.horizontalOverflow = HorizontalWrapMode.Wrap; t.verticalOverflow = VerticalWrapMode.Truncate; t.raycastTarget = false;
            t.lineSpacing = 1.08f;
            return t;
        }

        /// <summary>A flat screen: a dark frame, the screen and an opaque back, so from behind it reads as the back of a device.</summary>
        static RectTransform MakeScreen(Transform root, Vector2 metres, float scale)
        {
            Vector2 px = metres / scale;
            var front = Panel(root, "Screen", px, scale);
            Box(front, "Frame", new Color(0.035f, 0.037f, 0.042f, 1f), Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            Box(front, "Glass", new Color(0.075f, 0.085f, 0.105f, 1f), Vector2.zero, Vector2.one, new Vector2(14, 14), new Vector2(-14, -14));
            var back = Panel(root, "Back", px, scale);
            back.localPosition = new Vector3(0f, 0f, 0.006f);
            back.localRotation = Quaternion.Euler(0f, 180f, 0f);
            Box(back, "Case", new Color(0.05f, 0.052f, 0.058f, 1f), Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            return front;
        }

        void BuildGuide(Pose pose, Vector2 metres, string title)
        {
            var root = new GameObject("SR_GuideBoard").transform;
            root.SetParent(transform, false);
            root.SetPositionAndRotation(pose.position, pose.rotation);
            const float scale = 0.001f;
            var s = MakeScreen(root, metres, scale);
            Box(s, "Accent", k_Amber, new Vector2(0, 1), new Vector2(1, 1), new Vector2(14, -24), new Vector2(-14, -14));
            Label(s, "Title", 54, Color.white, TextAnchor.UpperLeft, new Vector2(0, 1), new Vector2(1, 1), new Vector2(48, -112), new Vector2(-48, -40))
                .text = $"<b>STAGE READY</b>   <color=#FFD27A>{title}</color>";
            // talk time, top right (empty until the talk starts: then you can see it from backstage / the corridor too)
            m_GuideTimer = Label(s, "Timer", 54, Color.white, TextAnchor.UpperRight, new Vector2(1, 1), new Vector2(1, 1), new Vector2(-400, -112), new Vector2(-48, -40));
            m_GuideStatus = Label(s, "Status", 48, k_Amber, TextAnchor.UpperLeft, new Vector2(0, 1), new Vector2(1, 1), new Vector2(48, -300), new Vector2(-48, -122));
            m_GuideControls = Label(s, "Controls", 40, new Color(0.88f, 0.91f, 0.95f), TextAnchor.UpperLeft, Vector2.zero, new Vector2(1, 1), new Vector2(48, 30), new Vector2(-48, -318));
            m_GuideControls.text = ControlsText(m_Session.kind);
            m_GuideFeedback = Label(s, "Feedback", 40, Color.white, TextAnchor.UpperLeft, Vector2.zero, new Vector2(1, 1), new Vector2(48, 30), new Vector2(-48, -126));
            m_GuideFeedback.resizeTextForBestFit = true; m_GuideFeedback.resizeTextMinSize = 20; m_GuideFeedback.resizeTextMaxSize = 40;
            m_GuideFeedback.gameObject.SetActive(false);
        }

        void BuildPresenter(Vector3 bottomCentre, Quaternion rot, Vector2 metres)
        {
            var root = new GameObject("SR_PresenterDisplay").transform;
            root.SetParent(transform, false);
            // pivot at the bottom edge so it stands on the surface
            root.SetPositionAndRotation(bottomCentre + rot * Vector3.up * (metres.y * 0.5f), rot);
            const float px = 1240f;
            float scale = metres.x / px;
            var s = MakeScreen(root, metres, scale);
            float h = metres.y / scale;
            m_SlideNo = Label(s, "SlideNo", 52, k_Amber, TextAnchor.UpperLeft, new Vector2(0, 1), new Vector2(1, 1), new Vector2(40, -84), new Vector2(-420, -20));
            // how long you've been talking, top right (same row as the slide number)
            m_Timer = Label(s, "Timer", 52, Color.white, TextAnchor.UpperRight, new Vector2(1, 1), new Vector2(1, 1), new Vector2(-400, -84), new Vector2(-40, -20));
            m_SlideTitle = Label(s, "SlideTitle", 64, Color.white, TextAnchor.UpperLeft, new Vector2(0, 1), new Vector2(1, 1), new Vector2(40, -186), new Vector2(-40, -84));
            m_SlideTitle.horizontalOverflow = HorizontalWrapMode.Overflow;
            m_PresenterHint = Label(s, "Hint", 44, new Color(0.80f, 0.95f, 0.82f), TextAnchor.UpperLeft, new Vector2(0, 1), new Vector2(1, 1), new Vector2(40, -292), new Vector2(-40, -188));
            // how the room is feeling (was a little meter hanging off the edge of the podium / table)
            m_Mood = Label(s, "Audience", 34, Color.white, TextAnchor.MiddleLeft, new Vector2(0, 1), new Vector2(1, 1), new Vector2(40, -356), new Vector2(-330, -298));
            Box(s, "MoodTrack", new Color(0.18f, 0.19f, 0.22f, 1f), new Vector2(1, 1), new Vector2(1, 1), new Vector2(-310, -340), new Vector2(-40, -314));
            m_MoodFill = Box(s, "MoodFill", new Color(1f, 0.8f, 0.2f), new Vector2(1, 1), new Vector2(1, 1), new Vector2(-310, -340), new Vector2(-40, -314));
            m_MoodFill.type = Image.Type.Filled; m_MoodFill.fillMethod = Image.FillMethod.Horizontal;
            m_MoodFill.sprite = WhiteSprite();
            Label(s, "Keys", 38, new Color(0.66f, 0.72f, 0.82f), TextAnchor.LowerLeft, Vector2.zero, new Vector2(1, 0), new Vector2(40, 128), new Vector2(-40, 180))
                .text = m_Session.kind == SRSession.Kind.Hall
                    ? "<b>B</b> next slide   <b>Y</b> back   <b>A</b> questions"
                    : "<b>B</b> next slide   <b>Y</b> back   <b>A</b> ask the board";
            // Q&A strip (the Q&A scripts parent their status canvas here)
            Box(s, "QaBand", new Color(0f, 0f, 0f, 0.35f), Vector2.zero, new Vector2(1, 0), new Vector2(14, 14), new Vector2(-14, 124));
            m_QaMount = new GameObject("QaMount").transform;
            m_QaMount.SetParent(root, false);
            m_QaMount.localPosition = new Vector3(0f, -metres.y * 0.5f + 69f * scale, -0.002f);
            m_QaScale = (metres.x - 30f * scale) / 1100f;
            // brief feedback after the talk, over everything but the Q&A strip (the countdown still goes on top)
            m_FeedbackBack = Box(s, "FeedbackBack", new Color(0.035f, 0.04f, 0.05f, 1f), Vector2.zero, Vector2.one, new Vector2(14, 128), new Vector2(-14, -14));
            int fs = (int)Mathf.Clamp(h * 0.075f, 24f, 52f);   // as big as fits; best fit shrinks it for a long coach note
            m_Feedback = Label(s, "Feedback", fs, Color.white, TextAnchor.UpperLeft, Vector2.zero, Vector2.one, new Vector2(36, 134), new Vector2(-36, -24));
            m_Feedback.resizeTextForBestFit = true; m_Feedback.resizeTextMinSize = 14; m_Feedback.resizeTextMaxSize = fs;
            m_Feedback.lineSpacing = 1.0f;
            m_FeedbackBack.gameObject.SetActive(false);
            m_Feedback.gameObject.SetActive(false);
            // the 3-2-1 countdown before the talk: one big number over the whole screen
            m_CountdownBack = Box(s, "CountdownBack", new Color(0.035f, 0.04f, 0.05f, 1f), Vector2.zero, Vector2.one, new Vector2(14, 14), new Vector2(-14, -14));
            m_Countdown = Label(s, "Countdown", (int)Mathf.Min(300f, h * 0.55f), Color.white, TextAnchor.MiddleCenter, Vector2.zero, Vector2.one, new Vector2(20, 20), new Vector2(-20, -20));
            m_Countdown.verticalOverflow = VerticalWrapMode.Overflow;
            m_Countdown.lineSpacing = 0.9f;
            m_CountdownBack.gameObject.SetActive(false);
            m_Countdown.gameObject.SetActive(false);
            OnSlide(SRQuestionBank.SlideIndex, SRQuestionBank.Screen ? SRQuestionBank.Screen.Count : 0);
        }

        /// <summary>Shows the countdown (null or empty hides it). Called by SRSession every frame.</summary>
        public void SetCountdown(string text)
        {
            if (!m_Countdown) return;
            bool on = !string.IsNullOrEmpty(text);
            if (m_Countdown.gameObject.activeSelf != on)
            {
                m_Countdown.gameObject.SetActive(on);
                m_CountdownBack.gameObject.SetActive(on);
            }
            if (on && text != m_LastCountdown) { m_LastCountdown = text; m_Countdown.text = text; }
        }

        /// <summary>Feedback after the talk: on the guide board (null shows the usual status and controls) and over the
        /// presenter display (null hides it). Called by SRSession every frame.</summary>
        public void SetFeedback(string guide, string presenter)
        {
            if (m_GuideFeedback)
            {
                bool on = !string.IsNullOrEmpty(guide);
                if (m_GuideFeedback.gameObject.activeSelf != on)
                {
                    m_GuideFeedback.gameObject.SetActive(on);
                    if (m_GuideControls) m_GuideControls.gameObject.SetActive(!on);
                    if (m_GuideStatus) m_GuideStatus.gameObject.SetActive(!on);
                }
                if (on && guide != m_LastGuideFeedback) { m_LastGuideFeedback = guide; m_GuideFeedback.text = guide; }
            }
            if (m_Feedback)
            {
                bool on = !string.IsNullOrEmpty(presenter);
                if (m_Feedback.gameObject.activeSelf != on)
                {
                    m_Feedback.gameObject.SetActive(on);
                    m_FeedbackBack.gameObject.SetActive(on);
                }
                if (on && presenter != m_LastFeedback) { m_LastFeedback = presenter; m_Feedback.text = presenter; }
            }
        }

        /// <summary>The feedback shown right now, empty when hidden (tests).</summary>
        public string GuideFeedbackText => m_GuideFeedback && m_GuideFeedback.gameObject.activeSelf ? m_GuideFeedback.text : "";
        public string PresenterFeedbackText => m_Feedback && m_Feedback.gameObject.activeSelf ? m_Feedback.text : "";

        /// <summary>What the countdown shows right now, empty when it is hidden (tests).</summary>
        public string CountdownText => m_Countdown && m_Countdown.gameObject.activeSelf ? m_Countdown.text : "";

        public static string ControlsText(SRSession.Kind kind)
        {
            bool hall = kind == SRSession.Kind.Hall;
            return
                $"<color=#FFD27A>Start</color>  {(hall ? "at the podium" : "at the table")}: {(hall ? "START SHOW" : "START PITCH")} or <b>A</b>, then 3-2-1\n" +
                "<color=#FFD27A>Walk</color>  left stick      <color=#FFD27A>Turn</color>  right stick\n" +
                "<color=#FFD27A>Teleport</color>  right stick up, aim the arc, let go\n" +
                "<color=#FFD27A>Slides</color>  <b>B</b> next, <b>Y</b> back, or the clicker's trigger\n" +
                "<color=#FFD27A>Or</color>  point at a screen and pull the trigger\n" +
                $"<color=#FFD27A>Or</color>  the green buttons on the {(hall ? "podium" : "table")}\n" +
                $"<color=#FFD27A>Questions</color>  <b>A</b> once you're {(hall ? "on stage" : "in the boardroom")}\n" +
                "<color=#FFD27A>Grab</color>  grip near a prop, or point at a far one\n" +
                "<color=#FFD27A>Menu</color>  left menu button (pauses)";
        }

        // ------------------------------------------------------------------ content
        void OnSlide(int index, int count)
        {
            m_LastIndex = index; m_LastCount = count;
            if (!m_SlideNo) return;
            m_SlideNo.text = count > 0 ? $"SLIDE {index + 1} / {count}" : "SLIDES";
            string title = null;
            var titles = SlideLibrary.Titles;
            if (SlideLibrary.HasCustom && titles != null && index >= 0 && index < titles.Length) title = titles[index];
            if (string.IsNullOrWhiteSpace(title)) title = index == 0 ? "Title slide" : $"Slide {index + 1}";
            if (title.Length > 70) title = title.Substring(0, 67) + "...";
            m_SlideTitle.text = title;
        }

        /// <summary>Called by SRSession every frame with the current hint (may be null).</summary>
        public void SetHints(string guide, string presenter)
        {
            if (m_GuideStatus && guide != m_LastGuide) { m_LastGuide = guide; m_GuideStatus.text = guide ?? ""; }
            if (m_PresenterHint && presenter != m_LastPresenter) { m_LastPresenter = presenter; m_PresenterHint.text = presenter ?? ""; }
        }

        void Update()
        {
            if (m_Mood && Time.frameCount % 10 == 0)
            {
                if (!m_AudienceMood) m_AudienceMood = AudienceMood.Main ? AudienceMood.Main : FindAnyObjectByType<AudienceMood>();
                if (m_AudienceMood)
                {
                    string txt = $"<b>{(m_Session.kind == SRSession.Kind.Hall ? "AUDIENCE" : "BOARD")}</b>  <color=#FFD27A>{m_AudienceMood.MeterWord}</color>  <color=#B8C4D6>{m_AudienceMood.MeterTip}</color>";
                    if (txt != m_LastMood) { m_LastMood = txt; m_Mood.text = txt; }
                    m_MoodFill.fillAmount = Mathf.Clamp01(m_AudienceMood.Engagement);
                    m_MoodFill.color = m_AudienceMood.MeterColor;
                }
            }
            // the screen can change without a manual press (sample deck auto-advancing, a new deck loaded)
            var sc = SRQuestionBank.Screen;
            if (sc && (sc.CurrentIndex != m_LastIndex || sc.Count != m_LastCount)) OnSlide(sc.CurrentIndex, sc.Count);
            UpdateTimer();
        }

        /// <summary>Talk time: grey 0:00 before the talk starts, white while it runs, amber while paused (menu open).</summary>
        void UpdateTimer()
        {
            if (!m_Session) return;
            int secs = Mathf.FloorToInt(m_Session.TalkSeconds);
            int state = !m_Session.Started ? 0 : m_Session.MenuOpen ? 1 : 2;
            if (secs == m_LastSecs && state == m_LastTimerState) return;
            m_LastSecs = secs; m_LastTimerState = state;
            string time = SRSession.FormatTime(secs);
            string colour = state == 0 ? "#7D8796" : state == 1 ? "#FFD27A" : "#FFFFFF";
            string text = $"<size=38><color=#B8C4D6>TIME</color></size>  <b><color={colour}>{time}</color></b>";
            if (m_Timer) m_Timer.text = text;
            if (m_GuideTimer) m_GuideTimer.text = state == 0 ? "" : text;
        }

        /// <summary>What the presenter display's timer shows right now (tests).</summary>
        public string TimerText => m_Timer ? m_Timer.text : "";

        public string Describe() =>
            $"guide='{(m_GuideStatus ? m_GuideStatus.text : "-")}' mood='{(m_Mood ? m_Mood.text : "-")}' slide='{(m_SlideNo ? m_SlideNo.text : "-")}' title='{(m_SlideTitle ? m_SlideTitle.text : "-")}' hint='{(m_PresenterHint ? m_PresenterHint.text : "-")}' time='{(m_Timer ? m_Timer.text : "-")}' countdown='{CountdownText}' feedback='{(GuideFeedbackText.Length > 0 ? "guide" : "")}{(PresenterFeedbackText.Length > 0 ? " presenter" : "")}'";
    }
}
