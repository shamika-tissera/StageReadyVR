using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace StageReady.AI
{
    /// <summary>
    /// Conference Hall audience Q&amp;A. Everything runs on this PC (like the Board Room):
    ///  - Whisper turns your talk into text, so the audience knows what you said,
    ///  - say "any questions?" (or press A / Enter) and several people raise their hands,
    ///  - point at someone with a raised hand and pinch / pull the trigger (Meta Interaction SDK Ray) to take
    ///    their question; if you don't choose within a few seconds someone near your gaze goes first,
    ///  - the local model in Ollama writes their question from your talk, in the voice of who they are
    ///    (student, engineer, investor, journalist, ...), and they say it out loud with lip sync,
    ///  - after you answer they may follow up, then the next hands go up; the round ends with applause.
    /// The AI is the Ollama server chosen in the main menu (AI SERVER) or in Unity (Stage Ready > AI Server (Ollama)):
    /// this PC or another machine. On the headset (no speech recognition) the AI asks about your slides; when the
    /// server can't be reached, questions come from the built-in question bank.
    /// </summary>
    public class AudienceQA : MonoBehaviour
    {
        [Header("People")]
        public AudienceAsker[] askers;
        public AudienceMood mood;
        public AudioSource applause;

        [Header("Q&A")]
        [Range(1, 8)] public int questions = 3;
        [Range(0, 2)] public int maxFollowUps = 1;
        [Tooltip("Hands that go up each round.")]
        public Vector2Int handsPerRound = new Vector2Int(3, 5);
        [Tooltip("Seconds before the audience picks someone if you don't.")]
        public float autoPickSeconds = 9f;
        public float answerSettleSeconds = 2.2f;
        public float answerTimeoutSeconds = 35f;

        public static AudienceQA Instance { get; private set; }

        enum State { Starting, Presenting, HandsUp, Thinking, Speaking, AwaitingAnswer, Done }
        State m_State = State.Starting;
        /// <summary>You can talk to the audience: speech recognition on the Whisper server, or local Whisper on the PC.</summary>
        static bool VoiceMode => SpeechToText.Supported;
        static bool IsWindows => Application.platform == RuntimePlatform.WindowsEditor || Application.platform == RuntimePlatform.WindowsPlayer;

        SpeechToText m_Stt;
        bool m_LlmOk, m_Busy, m_AiConnecting;
        /// <summary>Test: whether the last question came from the AI (false: question bank).</summary>
        public static bool LastQuestionFromAi { get; private set; }
        /// <summary>Test: the room is connected to the AI server.</summary>
        public bool AiReady => m_LlmOk;
        public bool AiConnecting => m_AiConnecting;
        readonly List<string> m_Talk = new List<string>();
        readonly List<string> m_Asked = new List<string>();
        readonly List<string> m_Answer = new List<string>();
        AudienceAsker m_Current, m_Speaking, m_Hovered;
        string m_CurrentQuestion;
        int m_Left, m_FollowUps;
        float m_HandsUpAt, m_LastAnswerTime, m_QuestionTime;
        InputAction m_Action;
        Transform m_Cam;
        Text m_HudStatus, m_HudHeard, m_Caption;
        GameObject m_CaptionRoot, m_Hud;
        static bool s_TestPress;

        /// <summary>Same as pressing A (automated tests).</summary>
        public static string TestPressA() { s_TestPress = true; return Instance ? "pressed in " + Instance.m_State : "no AudienceQA"; }
        /// <summary>Test: the speech recognition this room listens with (null without one).</summary>
        public static SpeechToText Stt => Instance ? Instance.m_Stt : null;
        /// <summary>Test: the last sentence heard from you.</summary>
        public string LastHeard { get; private set; } = "";

        public bool AnyHandUp => askers != null && askers.Any(a => a && a.HandUp);
        public string StateName => m_State.ToString();
        public string LastLine { get; private set; } = "";

        static readonly Regex s_QaPhrase = new Regex(@"\b(any questions|questions\??$|take (your|some|any) questions|open (it )?up for questions|happy to (take|answer) (any )?questions|q and a|q&a)", RegexOptions.IgnoreCase);
        static readonly Regex s_EndPhrase = new Regex(@"\b(thank you (all|everyone|so much|for (listening|having me|your time|coming))|that'?s all (from me|i have)|that concludes)", RegexOptions.IgnoreCase);

        // ------------------------------------------------------------------ setup
        void Start()
        {
            Instance = this;
            if (!mood) mood = AudienceMood.Main;
            m_Action = new InputAction("AudienceQA", InputActionType.Button);
            m_Action.AddBinding("<XRController>{RightHand}/primaryButton");
            m_Action.AddBinding("<Keyboard>/enter");
            m_Action.Enable();
            if (VoiceMode)
            {
                m_Stt = gameObject.AddComponent<SpeechToText>();
                m_Stt.OnUtterance += OnHeard;
            }
            foreach (var a in askers) if (a) { if (!a.body) a.body = a.GetComponent<SRBodyLanguage>(); if (!a.face) a.face = a.GetComponent<SRFace>(); }
            SRNeuralVoice.Init(this);
            StartCoroutine(Boot());
        }

        void OnDestroy()
        {
            m_Action?.Disable(); m_Action?.Dispose();
            if (Instance == this) Instance = null;
        }

        IEnumerator Boot()
        {
            yield return null;
            EnsureHud();
            // natural voices load in the background; give them a moment so the first question already uses them
            for (float t = 0; t < 25f && !SRNeuralVoice.Ready && !SRNeuralVoice.Failed; t += 0.25f) yield return new WaitForSeconds(0.25f);
            if (!SRNeuralVoice.Ready && !IsWindows) SRSpeech.Init();
            if (IsWindows)
            {
                var vt = WindowsTTS.ListVoices();
                while (!vt.IsCompleted) yield return null;
                AssignVoices(vt.Result);
            }
            m_State = State.Presenting;
            Log($"ready: voices={string.Join(", ", askers.Where(x => x).Select(x => x.displayName + "=" + x.voiceName))}");
            SetStatus(Ready());
            // the AI connects in the background (a remote model can take a while to load); until then, and whenever
            // the server can't be reached, questions come from the question bank
            StartCoroutine(ConnectAi());
        }

        IEnumerator ConnectAi()
        {
            m_AiConnecting = true;
            yield return LocalLLM.Connect(s => Log(s), ok => m_LlmOk = ok);
            m_AiConnecting = false;
            Log($"AI: {(m_LlmOk ? OllamaSettings.Describe() : "question bank (" + (LocalLLM.LastStatus?.error ?? LocalLLM.LastError ?? "AI off") + ")")}");
            if (m_State == State.Presenting && !m_Busy) SetStatus(Ready());
        }

        string Ready() => VoiceMode
            ? "Say <b>\"any questions?\"</b> or press <b>A</b> to open the floor"
            : "Press <b>A</b> to open the floor for questions";

        /// <summary>The person's own 3D voice source at their head (lip sync reads it).</summary>
        bool EnsureVoice(AudienceAsker a)
        {
            if (!a.voice && a.Head)
            {
                a.voice = a.Head.gameObject.AddComponent<AudioSource>();
                a.voice.playOnAwake = false; a.voice.spatialBlend = 1f;
                a.voice.minDistance = 2.5f; a.voice.maxDistance = 40f; a.voice.rolloffMode = AudioRolloffMode.Logarithmic;
            }
            if (a.face && a.voice) a.face.voice = a.voice;
            return a.voice;
        }

        void AssignVoices(List<WindowsTTS.Voice> voices)
        {
            var fem = voices.Where(v => v.female).Select(v => v.name).ToList();
            var mal = voices.Where(v => !v.female).Select(v => v.name).ToList();
            int fi = 1, mi = 1;   // offset from the board room's picks for variety
            foreach (var a in askers)
            {
                if (!a) continue;
                var pool = a.female ? (fem.Count > 0 ? fem : mal) : (mal.Count > 0 ? mal : fem);
                if (pool.Count > 0) a.voiceName = pool[(a.female ? fi++ : mi++) % pool.Count];
                if (!a.voice && a.Head)
                {
                    a.voice = a.Head.gameObject.AddComponent<AudioSource>();
                    a.voice.playOnAwake = false; a.voice.spatialBlend = 1f;
                    a.voice.minDistance = 2.5f; a.voice.maxDistance = 40f; a.voice.rolloffMode = AudioRolloffMode.Logarithmic;
                }
                if (a.face) a.face.voice = a.voice;
                // only two Windows voices on most PCs: a slightly different pitch per person keeps them apart
                if (a.voice) a.voice.pitch = 0.93f + 0.14f * ((System.Array.IndexOf(askers, a) * 0.37f) % 1f);
            }
        }

        // ------------------------------------------------------------------ loop
        void Update()
        {
            if (!m_HudStatus && Time.frameCount % 15 == 0) EnsureHud();
            bool pressed = (m_Action != null && m_Action.WasPressedThisFrame()) || s_TestPress;
            s_TestPress = false;
            if (m_State == State.Starting) { if (pressed && !SRSession.CanPresentNow) SRSession.NotYet(); return; }

            // questions only while you are presenting (on stage, menu closed); backstage the room waits
            bool can = SRSession.CanPresentNow;
            if (m_Hud && m_Hud.activeSelf != can) m_Hud.SetActive(can);
            if (!can)
            {
                if (m_State == State.HandsUp)
                {
                    foreach (var o in askers) if (o && o.body) o.body.RaiseHand(false);
                    m_Hovered = null;
                    HideCaption();
                    m_State = State.Presenting;
                    SetStatus(Ready());
                }
                if (pressed) SRSession.NotYet();
                // timers wait while you are away
                m_HandsUpAt += Time.deltaTime; m_QuestionTime += Time.deltaTime; m_LastAnswerTime += Time.deltaTime;
                return;
            }
            if (m_State == State.Presenting && m_Stt) UpdateMicHud();

            if (pressed && !m_Busy)
            {
                if (m_State == State.Presenting || m_State == State.Done) StartQA();
                else if (m_State == State.HandsUp) Choose(AutoPick(), true);
                else if (m_State == State.AwaitingAnswer) StartCoroutine(React());
            }
            if (m_State == State.HandsUp && Time.time - m_HandsUpAt > autoPickSeconds) Choose(AutoPick(), true);

            if (m_State == State.AwaitingAnswer && !m_Busy && m_Stt)
            {
                if (m_Answer.Count > 0 && Time.time - m_LastAnswerTime > answerSettleSeconds && !m_Stt.HearingSpeech && !m_Stt.Transcribing)
                    StartCoroutine(React());
                else if (m_Answer.Count == 0 && Time.time - m_QuestionTime > answerTimeoutSeconds)
                    StartCoroutine(Say(m_Current, "No worries, maybe we can talk after.", EndThread));
            }
        }

        void OnHeard(string text)
        {
            LastHeard = text;
            if (m_HudHeard) m_HudHeard.text = "You: " + text;
            if (mood) mood.ReportSpeech(text);
            if (m_State == State.AwaitingAnswer)
            {
                if (m_Answer.Count == 0 && mood) mood.Stats.answers++;
                m_Answer.Add(text); m_LastAnswerTime = Time.time; return;
            }
            if (m_State != State.Presenting || !SRSession.CanPresentNow) return;
            m_Talk.Add(text);
            if (s_QaPhrase.IsMatch(text)) StartQA();
            else if (s_EndPhrase.IsMatch(text)) StartCoroutine(Finale(false));
        }

        // ------------------------------------------------------------------ hands
        public void StartQA()
        {
            if (m_Busy || askers == null || askers.Length == 0) return;
            if (!SRSession.CanPresentNow) { SRSession.NotYet(); return; }
            if (SRSession.Current) SRSession.Current.HideFeedback();
            m_Left = questions;
            StartCoroutine(RaiseHands());
        }

        IEnumerator RaiseHands()
        {
            m_State = State.HandsUp;
            m_HandsUpAt = Time.time + 1.5f;
            var pool = askers.Where(a => a).OrderBy(a => a.asked + Random.value * 0.9f).ToList();
            int n = Mathf.Clamp(Random.Range(handsPerRound.x, handsPerRound.y + 1), 1, pool.Count);
            SetStatus("Hands are going up...");
            for (int i = 0; i < n; i++)
            {
                if (m_State != State.HandsUp) yield break;
                pool[i].body.RaiseHand(true);
                Log("hand up: " + pool[i].displayName);
                yield return new WaitForSeconds(Random.Range(0.15f, 0.7f));
            }
            SetStatus("Point at someone with a raised hand and pinch (or pull the trigger) to take their question  ·  A = let the room choose");
        }

        AudienceAsker AutoPick()
        {
            var up = askers.Where(a => a && a.HandUp).ToList();
            if (up.Count == 0) return null;
            if (!m_Cam && Camera.main) m_Cam = Camera.main.transform;
            if (!m_Cam) return up[0];
            return up.OrderByDescending(a => Vector3.Dot(m_Cam.forward, (a.Head.position - m_Cam.position).normalized)).First();
        }

        public void Hover(AudienceAsker a, bool on)
        {
            if (on && a.HandUp && m_State == State.HandsUp)
            {
                m_Hovered = a;
                ShowCaption(a, "<i>Pinch / pull the trigger to take my question</i>");
            }
            else if (!on && m_Hovered == a)
            {
                m_Hovered = null;
                if (m_State == State.HandsUp) HideCaption();
            }
        }

        public void Choose(AudienceAsker a) => Choose(a, false);

        void Choose(AudienceAsker a, bool auto)
        {
            if (!a || m_State != State.HandsUp || m_Busy || !a.HandUp || !SRSession.CanPresentNow) return;
            foreach (var o in askers) if (o && o != a) o.body.RaiseHand(false);
            a.body.RaiseHand(false);
            StartCoroutine(Ask(a, auto));
        }

        // ------------------------------------------------------------------ asking
        IEnumerator Ask(AudienceAsker a, bool auto)
        {
            m_Busy = true;
            m_State = State.Thinking;
            if (m_Stt) m_Stt.Muted = true;
            m_Current = a;
            m_FollowUps = 0;
            a.body.LookAtSpeaker(true);
            if (mood) mood.Focus(a.Head, 60f);
            ShowCaption(a, "<i>...</i>");
            SetStatus(auto ? $"{a.displayName} goes first..." : $"You chose {a.displayName}...");

            string q = null;
            if (m_LlmOk) yield return LocalLLM.Chat(QuestionPrompt(a), r => q = r, 0.8f, 90);
            q = Clean(q);
            LastQuestionFromAi = !string.IsNullOrEmpty(q);
            if (!LastQuestionFromAi) q = SRQuestionBank.ForAudience(a.shortLabel, TalkKeyword());
            a.asked++;
            Log($"{a.displayName} asks ({(LastQuestionFromAi ? "AI " + LocalLLM.Model : "question bank")}): {q}");
            m_Asked.Add($"{a.shortLabel}: {q}");
            m_CurrentQuestion = q;
            m_Busy = false;
            yield return Say(a, q, BeginAwait);
        }

        void BeginAwait()
        {
            m_Answer.Clear();
            m_QuestionTime = Time.time;
            m_State = State.AwaitingAnswer;
            SetStatus(VoiceMode ? $"Answer {m_Current.displayName}  ·  A / Enter when you're done" : $"Answer {m_Current.displayName} out loud, then press A");
        }

        IEnumerator React()
        {
            if (m_Busy) yield break;
            m_Busy = true;
            m_State = State.Thinking;
            if (m_Stt) m_Stt.Muted = true;
            var a = m_Current;
            string answer = string.Join(" ", m_Answer);
            bool allow = m_FollowUps < maxFollowUps;
            string reply = null;
            if (m_LlmOk && VoiceMode) yield return LocalLLM.Chat(ReactPrompt(a, m_CurrentQuestion, answer, allow), r => reply = r, 0.6f, 70);

            bool follow = false; string text;
            if (string.IsNullOrWhiteSpace(reply))
            {
                follow = allow && answer.Split(' ').Length < 15 && VoiceMode;
                text = follow ? Pick("Could you give an example?", "And how would that work in practice?", "What would you recommend for someone just starting?")
                              : Pick("Thanks, that's really helpful.", "Great, thank you.", "That makes sense, thanks.", "Thank you!");
            }
            else
            {
                string r = reply.Trim();
                if (r.StartsWith("FOLLOWUP", System.StringComparison.OrdinalIgnoreCase) && allow) { follow = true; text = Clean(r.Substring(r.IndexOf(':') >= 0 ? r.IndexOf(':') + 1 : 8)); }
                else { int c = r.IndexOf(':'); text = r.StartsWith("ACK", System.StringComparison.OrdinalIgnoreCase) && c >= 0 ? r.Substring(c + 1).Trim() : r; text = Shorten(text.Trim('"', ' '), 110); }
                if (string.IsNullOrEmpty(text)) { follow = false; text = "Thank you."; }
            }
            m_Busy = false;
            if (follow)
            {
                m_FollowUps++;
                m_CurrentQuestion = text;
                yield return Say(a, text, BeginAwait);
            }
            else
            {
                if (a.body) a.body.Nod(7f);
                yield return Say(a, text, EndThread);
            }
        }

        void EndThread()
        {
            HideCaption();
            if (m_Current) m_Current.body.LookAtSpeaker(false);
            if (mood) mood.Focus(null, 0f);
            m_Left--;
            if (m_Left > 0) { StartCoroutine(NextRound()); return; }
            StartCoroutine(Finale(true));
        }

        IEnumerator NextRound()
        {
            m_State = State.Thinking;
            yield return new WaitForSeconds(1.2f);
            yield return RaiseHands();
        }

        IEnumerator Finale(bool afterQa)
        {
            m_State = State.Done;
            foreach (var o in askers) if (o) o.body.RaiseHand(false);
            HideCaption();
            yield return new WaitForSeconds(afterQa ? 0.6f : 0.2f);
            if (applause) applause.Play();
            if (mood) mood.Applause(applause && applause.clip ? Mathf.Min(applause.clip.length, 9f) : 7f);
            SetStatus("Applause!  ·  press A / Enter (or say \"any questions?\") for more questions");
            // the talk is over: brief feedback on the presenter display and the guide board
            if (SRSession.Current) SRSession.Current.TalkFinished();
        }

        // ------------------------------------------------------------------ speaking
        IEnumerator Say(AudienceAsker a, string text, System.Action then)
        {
            m_State = State.Speaking;
            if (m_Stt) m_Stt.Muted = true;
            m_Speaking = a;
            ShowCaption(a, text);
            if (mood) mood.Focus(a.Head, 60f);
            AudioClip clip = null;
            bool neural = false;
            if (SRNeuralVoice.Ready && EnsureVoice(a))
            {
                if (a.neuralVoice < 0) a.neuralVoice = SRNeuralVoice.NextVoice(a.female);
                var nt = SRNeuralVoice.Synthesize(text, a.neuralVoice, a.speechRate >= 0 ? 1f + 0.04f * a.speechRate : 1f + 0.03f * a.speechRate);
                while (!nt.IsCompleted) yield return null;
                clip = SRNeuralVoice.ToClip(nt.Result, a.displayName);
                neural = clip;
                if (neural) a.voice.pitch = 1f;
            }
            if (!clip && WindowsTTS.Supported && a.voice)
            {
                Task<string> t = WindowsTTS.Synthesize(text, a.voiceName, a.speechRate);
                while (!t.IsCompleted) yield return null;
                clip = WindowsTTS.LoadWav(t.Result);
            }
            LastLine = $"{a.displayName}: {text}";
            bool spoken = !clip && SRSpeech.Speak(text, a.female ? 1.12f + 0.06f * (a.speechRate + 1) : 0.84f + 0.05f * (a.speechRate + 1), 0.98f);
            Log($"{a.displayName} says ({(neural ? $"neural voice {a.neuralVoice}, rtf {SRNeuralVoice.LastRtf:0.00}" : clip ? "voice " + a.voiceName : spoken ? "headset voice" : "caption only")}): {text}");
            if (clip)
            {
                a.voice.clip = clip; a.voice.Play();
                while (a.voice && a.voice.isPlaying) yield return null;
                Destroy(clip);
            }
            else if (spoken)
            {
                if (a.face) a.face.talking = true;
                float t0 = Time.time;
                yield return new WaitForSeconds(0.5f);
                while (SRSpeech.IsSpeaking && Time.time - t0 < 25f) yield return null;
                if (a.face) a.face.talking = false;
            }
            else
            {
                if (a.face) a.face.talking = true;
                yield return new WaitForSeconds(Mathf.Clamp(text.Length * 0.06f, 2f, 9f));
                if (a.face) a.face.talking = false;
            }
            m_Speaking = null;
            yield return new WaitForSeconds(0.35f);
            if (m_Stt) m_Stt.Muted = false;
            then?.Invoke();
        }

        void LateUpdate()
        {
            if (!m_Cam && Camera.main) m_Cam = Camera.main.transform;
            if (m_CaptionRoot && m_CaptionRoot.activeSelf && m_Cam)
            {
                var dir = m_CaptionRoot.transform.position - m_Cam.position;
                if (dir.sqrMagnitude > 1e-4f) m_CaptionRoot.transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
                // keep it readable from the stage: grows with distance
                m_CaptionRoot.transform.localScale = Vector3.one * 0.0011f * Mathf.Clamp(dir.magnitude / 3f, 1f, 3.2f);
            }
        }

        // ------------------------------------------------------------------ prompts
        LocalLLM.Msg[] QuestionPrompt(AudienceAsker a)
        {
            string talk = Tail(string.Join(" ", m_Talk), 2400);
            string asked = m_Asked.Count == 0 ? "(none yet)" : string.Join("\n", m_Asked.Skip(Mathf.Max(0, m_Asked.Count - 8)));
            string sys =
                $"You are {a.displayName}, {a.background}, sitting in the audience of a conference talk. You are {a.manner}. You care most about {a.focus}. " +
                "The speaker has opened the floor for questions and picked you. " +
                "Ask exactly ONE short, natural question (at most 30 words) about something in the talk, from what the speaker said or what is on their slides: a claim, a number, an example or an idea. " +
                "You may start with a very short lead-in such as 'Thanks for the talk.' Do not say your name, do not number it, do not explain. " +
                "Do not repeat a question that was already asked. Output only what you say.";
            string slides = SlideContext.SoFar();
            string user = (talk.Length > 0 ? $"What the speaker said:\n\"\"\"{talk}\"\"\"\n\n" : "") +
                          (slides.Length > 0 ? $"Their slides so far:\n\"\"\"{slides}\"\"\"\n\n" : "") +
                          (talk.Length == 0 && slides.Length == 0 ? "The speaker gave a short talk.\n\n" : "") +
                          $"Questions already asked:\n{asked}\n\nYour question:";
            return new[] { LocalLLM.M("system", sys), LocalLLM.M("user", user) };
        }

        LocalLLM.Msg[] ReactPrompt(AudienceAsker a, string question, string answer, bool allow)
        {
            string sys =
                $"You are {a.displayName}, {a.background}, in the audience of a conference talk. You are {a.manner}. " +
                "You asked the speaker a question and they answered.\n" +
                (allow ? "If the answer missed your point or was vague, reply with exactly 'FOLLOWUP: ' and ONE short follow-up question (at most 22 words). " +
                         "Otherwise reply with exactly 'ACK: ' and a short, warm thank-you or reaction (at most 12 words).\n"
                       : "Reply with exactly 'ACK: ' and a short, warm thank-you or reaction (at most 12 words).\n") +
                "Output nothing else.";
            string user = $"Talk context: \"{Tail(string.Join(" ", m_Talk), 900)}\"\n\nYour question: \"{question}\"\nTheir answer: \"{Tail(answer, 1200)}\"";
            return new[] { LocalLLM.M("system", sys), LocalLLM.M("user", user) };
        }

        static string Clean(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            s = s.Trim().Trim('"', '\'', '“', '”', ' ');
            s = Regex.Replace(s, @"^(\*\*)?(question|q|me)(\*\*)?\s*[:\-]\s*", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\s+", " ").Trim('"', ' ');
            int q = s.IndexOf('?');
            if (q > 0) s = s.Substring(0, q + 1);
            return s.Length < 8 ? null : Shorten(s, 260);
        }

        static readonly HashSet<string> s_Stop = new HashSet<string>(
            ("about after again because before being between could every going having really should something there these thing things think those through would which while where people actually basically probably presentation everyone").Split(' '));

        string TalkKeyword() => m_Talk.Count > 0 ? Keyword() : null;

        string Keyword()
        {
            var words = Regex.Matches(string.Join(" ", m_Talk.Skip(Mathf.Max(0, m_Talk.Count - 6))).ToLowerInvariant(), @"[a-z][a-z\-]{5,}")
                .Cast<Match>().Select(x => x.Value).Where(w => !s_Stop.Contains(w)).ToList();
            return words.Count > 0 ? words[words.Count - 1 - Random.Range(0, Mathf.Min(4, words.Count))] : "your main idea";
        }

        static string Pick(params string[] o) => o[Random.Range(0, o.Length)];
        static string Tail(string s, int max) => s.Length <= max ? s : "..." + s.Substring(s.Length - max);
        static string Shorten(string s, int max) => s.Length <= max ? s : s.Substring(0, max).TrimEnd() + "...";

        // ------------------------------------------------------------------ captions and HUD
        static Font UiFont => Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        static Text MakeText(Transform parent, string name, Vector2 size, Vector2 pos, int fontSize, TextAnchor anchor, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform; rt.sizeDelta = size; rt.anchoredPosition = pos;
            var t = go.AddComponent<Text>();
            t.font = UiFont; t.fontSize = fontSize; t.alignment = anchor; t.color = color; t.supportRichText = true;
            t.horizontalOverflow = HorizontalWrapMode.Wrap; t.verticalOverflow = VerticalWrapMode.Overflow;
            return t;
        }

        static Canvas MakeCanvas(string name, Transform parent, Vector2 size, float scale, Color bg)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var c = go.AddComponent<Canvas>(); c.renderMode = RenderMode.WorldSpace;
            go.AddComponent<CanvasScaler>().dynamicPixelsPerUnit = 4f;
            ((RectTransform)go.transform).sizeDelta = size;
            go.transform.localScale = Vector3.one * scale;
            var bgGo = new GameObject("Background", typeof(RectTransform));
            bgGo.transform.SetParent(go.transform, false);
            var brt = (RectTransform)bgGo.transform; brt.anchorMin = Vector2.zero; brt.anchorMax = Vector2.one; brt.offsetMin = brt.offsetMax = Vector2.zero;
            bgGo.AddComponent<Image>().color = bg;
            return c;
        }

        void EnsureHud()
        {
            if (!m_Cam && Camera.main) m_Cam = Camera.main.transform;
            if (m_Cam && !m_HudStatus && (SRDisplays.QaMount || !SRSession.Current))
            {
                // the Q&A status lives on the presenter display (podium / table), not in front of your eyes
                var mount = SRDisplays.QaMount;
                var hud = MakeCanvas("AudienceAI_HUD", mount ? mount : m_Cam, new Vector2(1100, 120), mount ? SRDisplays.QaScale : 0.00055f, new Color(0f, 0f, 0f, 0f));
                m_Hud = hud.gameObject;
                m_Hud.SetActive(SRSession.CanPresentNow);
                hud.transform.localPosition = mount ? Vector3.zero : new Vector3(0f, -0.3f, 0.9f);
                hud.transform.localRotation = mount ? Quaternion.identity : Quaternion.Euler(12f, 0f, 0f);
                int big = mount ? 40 : 26, small = mount ? 32 : 24;   // on the display it is read from arm's length
                m_HudStatus = MakeText(hud.transform, "Status", new Vector2(1060, 56), new Vector2(0, 28), big, TextAnchor.MiddleCenter, new Color(1f, 0.92f, 0.7f));
                m_HudHeard = MakeText(hud.transform, "Heard", new Vector2(1060, 56), new Vector2(0, -28), small, TextAnchor.MiddleCenter, Color.white);
            }
            if (!m_CaptionRoot)
            {
                var cap = MakeCanvas("AudienceAI_Caption", transform, new Vector2(820, 230), 0.0011f, new Color(0.05f, 0.06f, 0.08f, 0.82f));
                m_CaptionRoot = cap.gameObject;
                m_Caption = MakeText(cap.transform, "Text", new Vector2(780, 210), Vector2.zero, 34, TextAnchor.MiddleCenter, Color.white);
                m_CaptionRoot.SetActive(false);
            }
        }

        void ShowCaption(AudienceAsker a, string text)
        {
            EnsureHud();
            if (!m_CaptionRoot || !a) return;
            m_Caption.text = $"<b><color=#FFD27A>{a.displayName}</color></b>  <size=26><color=#B8C4D6>{a.shortLabel}</color></size>\n{text}";
            m_CaptionRoot.transform.position = a.Head.position + Vector3.up * 0.55f;
            m_CaptionRoot.SetActive(true);
        }

        void HideCaption() { if (m_CaptionRoot) m_CaptionRoot.SetActive(false); }
        void SetStatus(string s) { if (m_HudStatus) m_HudStatus.text = s; Log("status: " + s); }
        static void Log(string s) => Debug.Log("[StageReady] Audience Q&A - " + s);

        void UpdateMicHud()
        {
            if (!m_HudStatus || Time.frameCount % 10 != 0) return;
            string mic = !m_Stt.Ready ? m_Stt.Status : m_Stt.HearingSpeech ? "<color=#7CFF8A>● hearing you</color>" : m_Stt.Transcribing ? "..." : "● listening";
            m_HudStatus.text = mic + "   ·   " + Ready();
        }

        // ------------------------------------------------------------------ bridge self-tests (play mode)
        /// <summary>Test: degrees between the asking person's face direction and your eyes (-1 if nobody is asking).</summary>
        public static float LookError()
        {
            if (!Instance || !Instance.m_Cam) return -1f;
            var a = Instance.m_Speaking ? Instance.m_Speaking : Instance.m_Current;
            return a && a.body ? a.body.FaceAngleTo(Instance.m_Cam.position) : -1f;
        }

        public static string PlayTestRaiseHands() { if (!Instance) return "no AudienceQA"; Instance.StartQA(); return "hands up"; }
        public static string PlayTestPick() { if (!Instance) return "no AudienceQA"; var a = Instance.AutoPick(); Instance.Choose(a, true); return a ? "picked " + a.displayName : "nobody"; }
        public static string PlayTestStatus()
        {
            if (!Instance) return "no AudienceQA";
            var q = Instance;
            return $"state={q.m_State} busy={q.m_Busy} llm={q.m_LlmOk} current={(q.m_Current ? q.m_Current.displayName : "-")} speaking={(q.m_Speaking ? q.m_Speaking.displayName : "-")} hands={string.Join(",", q.askers.Where(a => a && a.HandUp).Select(a => a.displayName))} status='{(q.m_HudStatus ? q.m_HudStatus.text : "")}'";
        }

        public static string PlayTestApplause() { if (!Instance) return "no AudienceQA"; Instance.StartCoroutine(Instance.Finale(false)); return "applause"; }
    }
}
