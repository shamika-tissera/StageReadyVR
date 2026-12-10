using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace StageReady.AI
{
    /// <summary>
    /// Intelligent board members:
    ///  - your speech is turned into text by Whisper (SpeechToText) on the PC,
    ///  - a language model on the Ollama server chosen in the main menu (AI SERVER) or in Unity
    ///    (Stage Ready > AI Server (Ollama)) writes each member's question from what you said and your slides
    ///    (on the headset, from your slides),
    ///    in the voice of their job (CFO asks about money, CTO about tech, ...),
    ///  - after you answer, the same member decides whether to dig deeper with a follow-up question
    ///    or acknowledge the answer,
    ///  - Windows voices speak the questions from the member's seat, with a caption above their head.
    /// Board members interrupt now and then during the pitch, press A (right controller) or Enter to invite
    /// a question at any time, and say "any questions?" to start the Q&amp;A round, which the CEO closes.
    /// </summary>
    [DefaultExecutionOrder(270)]   // after GazeDirector (100) and SRBodyLanguage (260): the asker's head is ours
    public class BoardroomQA : MonoBehaviour
    {
        [Header("Board members")]
        public BoardMemberPersona[] members;
        public AudienceIdle idle;

        [Header("When they ask")]
        [Tooltip("Members may interrupt during the pitch.")]
        public bool interruptDuringPitch = true;
        [Tooltip("Words you speak before a member may interrupt.")]
        public int wordsBeforeQuestion = 70;
        public float firstQuestionAfterSeconds = 35f;
        public float minSecondsBetweenQuestions = 45f;
        [Tooltip("How many follow-up questions a member may ask on the same topic.")]
        [Range(0, 3)] public int maxFollowUps = 1;
        [Tooltip("Questions in the Q&A round (the CEO asks the last one).")]
        [Range(1, 9)] public int qaQuestions = 4;
        [Tooltip("Silence after your answer before the member reacts (seconds).")]
        public float answerSettleSeconds = 2.2f;
        public float answerTimeoutSeconds = 30f;

        enum State { Starting, Presenting, Thinking, Speaking, AwaitingAnswer }
        State m_State = State.Starting;

        SpeechToText m_Stt;
        /// <summary>Speech in/out and the local AI need the Windows PC (editor or Quest Link). On the headset (APK) members ask in captions.</summary>
        /// <summary>You can talk to the board: speech recognition on the Whisper server, or local Whisper on the PC.</summary>
        static bool VoiceMode => SpeechToText.Supported;
        static bool IsWindows => Application.platform == RuntimePlatform.WindowsEditor || Application.platform == RuntimePlatform.WindowsPlayer;
        readonly List<string> m_Pitch = new List<string>();
        readonly List<string> m_Asked = new List<string>();
        readonly List<string> m_Answer = new List<string>();
        int m_WordsSince;
        float m_StartTime, m_LastQuestionTime = -999f, m_LastAnswerTime, m_QuestionTime;
        bool m_LlmOk, m_QaMode, m_Busy, m_AiConnecting;
        /// <summary>Test: whether the last question came from the AI (false: question bank).</summary>
        public static bool LastQuestionFromAi { get; private set; }
        /// <summary>Test: the room is connected to the AI server.</summary>
        public bool AiReady => m_LlmOk;
        public bool AiConnecting => m_AiConnecting;
        int m_QaLeft, m_FollowUps;
        BoardMemberPersona m_Current, m_Speaking, m_Last;
        string m_CurrentQuestion;
        InputAction m_AskAction;
        bool m_AskRequested;

        /// <summary>Same as pressing A / Enter: asks for the next board question (or ends your answer).
        /// Hooked to the poke button on the table.</summary>
        public void RequestQuestion() => m_AskRequested = true;

        // UI
        Text m_HudStatus, m_HudHeard, m_Caption;
        GameObject m_CaptionRoot, m_Hud;
        float m_PresentSeconds;
        int m_SlideAtLastQuestion;
        static bool s_TestPress;

        /// <summary>Same as pressing A (automated tests).</summary>
        public static string TestPressA() { s_TestPress = true; return Instance ? "pressed in " + Instance.m_State : "no BoardroomQA"; }
        /// <summary>Test: the speech recognition this room listens with (null without one).</summary>
        public static SpeechToText Stt => Instance ? Instance.m_Stt : null;
        /// <summary>Test: the last sentence heard from you.</summary>
        public string LastHeard { get; private set; } = "";

        public string StateName => m_State.ToString();
        public string LastLine { get; private set; } = "";
        Transform m_Cam;

        static readonly Regex s_QaPhrase = new Regex(@"\b(any questions|questions\??$|take (your|some|any) questions|open (it )?up for questions|happy to answer|that concludes|that's (all|it) from me|thank you (all|everyone|for (listening|your time)))", RegexOptions.IgnoreCase);

        public static BoardroomQA Instance { get; private set; }
        StageReady.AudienceMood m_Mood;
        string m_LogPath;

        /// <summary>Writes the meeting transcript (your sentences, questions, answers) to a text file.</summary>
        void Transcript(string line)
        {
            Debug.Log("[Board] " + line);
            try { System.IO.File.AppendAllText(m_LogPath, $"{System.DateTime.Now:HH:mm:ss}  {line}\n"); } catch { }
        }

        // ------------------------------------------------------------------ setup
        void Start()
        {
            // On the PC the board uses speech recognition, Windows voices and the local model. On the headset (APK)
            // members ask from the question bank about the slide you're on, out loud when the headset has a voice.
            Instance = this;
            SRNeuralVoice.Init(this);
#if UNITY_EDITOR
            m_LogPath = System.IO.Path.Combine(System.IO.Directory.GetParent(Application.dataPath).FullName, "StageReady.boardroom-transcript.txt");
#else
            m_LogPath = System.IO.Path.Combine(Application.persistentDataPath, "boardroom-transcript.txt");
#endif
            try { System.IO.File.WriteAllText(m_LogPath, $"Stage Ready board meeting {System.DateTime.Now:yyyy-MM-dd HH:mm}\n"); } catch { }
            if (VoiceMode)
            {
                m_Stt = gameObject.AddComponent<SpeechToText>();
                m_Stt.OnUtterance += OnHeard;
            }
            foreach (var m in members) if (m) m.FindHead();

            m_AskAction = new InputAction("AskBoardQuestion", InputActionType.Button);
            m_AskAction.AddBinding("<XRController>{RightHand}/primaryButton");
            m_AskAction.AddBinding("<Keyboard>/enter");
            m_AskAction.Enable();

            m_Mood = FindAnyObjectByType<StageReady.AudienceMood>();
            StartCoroutine(Boot());
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            m_AskAction?.Disable();
            m_AskAction?.Dispose();
        }

        IEnumerator Boot()
        {
            yield return null;
            EnsureHud();
            for (float t = 0; t < 25f && !SRNeuralVoice.Ready && !SRNeuralVoice.Failed; t += 0.25f) yield return new WaitForSeconds(0.25f);
            if (!SRNeuralVoice.Ready && !IsWindows) SRSpeech.Init();

            if (IsWindows)
            {
                // voices
                var vt = WindowsTTS.ListVoices();
                while (!vt.IsCompleted) yield return null;
                AssignVoices(vt.Result);
            }

            m_StartTime = Time.time;
            m_State = State.Presenting;
            Transcript($"mic: {(m_Stt ? m_Stt.Device : "none (captions mode)")}; voices: {string.Join(", ", members.Where(x => x).Select(x => x.displayName + "=" + x.voiceName))}");
            SetStatus(Ready());
            // the AI connects in the background (a remote model can take a while to load); until then, and whenever
            // the server can't be reached, members ask from the question bank
            StartCoroutine(ConnectAi());
        }

        IEnumerator ConnectAi()
        {
            m_AiConnecting = true;
            yield return LocalLLM.Connect(s => Transcript(s), ok => m_LlmOk = ok);
            m_AiConnecting = false;
            Transcript($"AI {(m_LlmOk ? "ready: " + OllamaSettings.Describe() : "offline: question bank (" + (LocalLLM.LastStatus?.error ?? LocalLLM.LastError ?? "AI off") + ")")}");
            if (m_State == State.Presenting && !m_Busy) SetStatus(Ready());
        }

        string Ready() => !VoiceMode ? "Press <b>A</b> to invite a question  ·  on your last slide, <b>A</b> opens the Q&A round" :
            "Say <b>\"any questions?\"</b> for the Q&A, or press <b>A</b> to invite a question";

        bool EnsureVoice(BoardMemberPersona m)
        {
            if (!m.head) m.FindHead();
            if (!m.voice && m.head)
            {
                m.voice = m.head.gameObject.AddComponent<AudioSource>();
                m.voice.playOnAwake = false; m.voice.spatialBlend = 1f;
                m.voice.minDistance = 1.2f; m.voice.maxDistance = 20f; m.voice.rolloffMode = AudioRolloffMode.Logarithmic; m.voice.volume = 1f;
            }
            return m.voice;
        }

        void AssignVoices(List<WindowsTTS.Voice> voices)
        {
            var fem = voices.Where(v => v.female).Select(v => v.name).ToList();
            var mal = voices.Where(v => !v.female).Select(v => v.name).ToList();
            int fi = 0, mi = 0;
            foreach (var m in members)
            {
                if (!m) continue;
                var pool = m.female ? (fem.Count > 0 ? fem : mal) : (mal.Count > 0 ? mal : fem);
                if (pool.Count == 0) continue;
                m.voiceName = pool[(m.female ? fi++ : mi++) % pool.Count];
                if (m.head && !m.voice)
                {
                    m.voice = m.head.gameObject.AddComponent<AudioSource>();
                    m.voice.playOnAwake = false;
                    m.voice.spatialBlend = 1f;
                    m.voice.minDistance = 1.2f;
                    m.voice.maxDistance = 20f;
                    m.voice.rolloffMode = AudioRolloffMode.Logarithmic;
                    m.voice.volume = 1f;
                }
            }
        }

        // ------------------------------------------------------------------ main loop
        void Update()
        {
            bool pressed = (m_AskAction != null && m_AskAction.WasPressedThisFrame()) || m_AskRequested || s_TestPress;
            m_AskRequested = false; s_TestPress = false;
            if (m_State == State.Starting) { if (pressed && !SRSession.CanPresentNow) SRSession.NotYet(); return; }

            // questions only while you are presenting (in the room, menu closed)
            bool can = SRSession.CanPresentNow;
            if (m_Hud && m_Hud.activeSelf != can) m_Hud.SetActive(can);
            if (!can)
            {
                if (pressed) SRSession.NotYet();
                m_QuestionTime += Time.deltaTime; m_LastAnswerTime += Time.deltaTime; m_LastQuestionTime += Time.deltaTime;
                return;
            }
            m_PresentSeconds += Time.deltaTime;
            UpdateHud();

            if (pressed && !m_Busy)
            {
                if (m_State == State.Presenting)
                {
                    // headset: A on your last slide opens the Q&A round (the CEO asks the last question)
                    if (!m_Stt && !m_QaMode && SRQuestionBank.OnLastSlide) { m_QaMode = true; m_QaLeft = qaQuestions; }
                    StartCoroutine(AskNew(PickMember(m_QaMode && m_QaLeft == 1), false));
                }
                else if (m_State == State.AwaitingAnswer && (m_Answer.Count > 0 || !m_Stt)) StartCoroutine(React());
            }

            // headset: no speech recognition, so members now and then interrupt as you move through your slides
            if (!m_Stt && interruptDuringPitch && !m_QaMode && !m_Busy && m_State == State.Presenting &&
                m_PresentSeconds > firstQuestionAfterSeconds + 25f && Time.time - m_LastQuestionTime > minSecondsBetweenQuestions + 30f &&
                SRQuestionBank.SlideIndex - m_SlideAtLastQuestion >= 2)
                StartCoroutine(AskNew(PickMember(false), true));

            if (m_State == State.AwaitingAnswer && !m_Busy)
            {
                if (!m_Stt) { }
                else if (m_Answer.Count > 0 && Time.time - m_LastAnswerTime > answerSettleSeconds && !m_Stt.HearingSpeech && !m_Stt.Transcribing)
                    StartCoroutine(React());
                else if (m_Answer.Count == 0 && Time.time - m_QuestionTime > answerTimeoutSeconds)
                    StartCoroutine(Say(m_Current, "Let's come back to that. Please carry on.", EndThread));
            }
        }

        void OnHeard(string text)
        {
            LastHeard = text;
            if (m_HudHeard) m_HudHeard.text = "You: " + text;
            Transcript("YOU: " + text);
            if (m_Mood) m_Mood.ReportSpeech(text);
            if (m_State != State.AwaitingAnswer && !SRSession.CanPresentNow) return;
            int words = text.Split(new[] { ' ' }, System.StringSplitOptions.RemoveEmptyEntries).Length;

            if (m_State == State.AwaitingAnswer)
            {
                if (m_Answer.Count == 0 && m_Mood) m_Mood.Stats.answers++;
                m_Answer.Add(text);
                m_LastAnswerTime = Time.time;
                return;
            }
            if (m_State != State.Presenting) return;

            m_Pitch.Add(text);
            m_WordsSince += words;
            if (!m_QaMode && s_QaPhrase.IsMatch(text))
            {
                m_QaMode = true;
                m_QaLeft = qaQuestions;
                StartCoroutine(AskNew(PickMember(m_QaLeft == 1), false));
                return;
            }
            if (interruptDuringPitch && !m_Busy && m_WordsSince >= wordsBeforeQuestion &&
                Time.time - m_StartTime > firstQuestionAfterSeconds && Time.time - m_LastQuestionTime > minSecondsBetweenQuestions)
                StartCoroutine(AskNew(PickMember(false), true));
        }

        BoardMemberPersona PickMember(bool ceo)
        {
            var valid = members.Where(m => m).ToList();
            if (valid.Count == 0) return null;
            if (ceo) return valid.FirstOrDefault(m => m.isCeo) ?? valid[0];
            // the person who has asked least, not the last speaker, CEO saved for the end
            var pool = valid.Where(m => !m.isCeo && m != m_Last).ToList();
            if (pool.Count == 0) pool = valid;
            int least = pool.Min(m => m.questionsAsked);
            var cands = pool.Where(m => m.questionsAsked == least).ToList();
            return cands[Random.Range(0, cands.Count)];
        }

        // ------------------------------------------------------------------ asking
        IEnumerator AskNew(BoardMemberPersona m, bool interruption)
        {
            if (m == null || m_Busy) yield break;
            m_Busy = true;
            if (SRSession.Current) SRSession.Current.HideFeedback();
            m_State = State.Thinking;
            if (m_Stt) m_Stt.Muted = true; // don't record ourselves while thinking/speaking
            m_Current = m;
            m_FollowUps = 0;
            ShowCaption(m, "<i>...</i>");
            SetStatus($"{m.displayName} has a question...");

            string q = null;
            if (m_LlmOk)
                yield return LocalLLM.Chat(QuestionPrompt(m, interruption), r => q = r, 0.75f, 80);
            q = CleanQuestion(q, m);
            LastQuestionFromAi = !string.IsNullOrEmpty(q);
            if (!LastQuestionFromAi) q = SRQuestionBank.ForBoard(m.shortRole, m.isCeo, interruption, m_Pitch.Count > 0 ? Keyword() : null);
            else if (interruption) q = Pick("Sorry to jump in. ", "Quick question. ", "Can I stop you there? ", "") + q;
            m_SlideAtLastQuestion = SRQuestionBank.SlideIndex;
            m.questionsAsked++;
            m_Last = m;
            m_Asked.Add($"{m.shortRole}: {q}");
            m_CurrentQuestion = q;
            m_WordsSince = 0;
            m_LastQuestionTime = Time.time;
            m_Busy = false;
            yield return Say(m, q, () => BeginAwait());
        }

        void BeginAwait()
        {
            m_Answer.Clear();
            m_QuestionTime = Time.time;
            m_State = State.AwaitingAnswer;
            SetStatus(VoiceMode ? $"Answer {m_Current.displayName}'s question (press A / Enter when done)" : $"Answer {m_Current.displayName}'s question out loud, then press A");
        }

        IEnumerator React()
        {
            if (m_Busy) yield break;
            m_Busy = true;
            m_State = State.Thinking;
            if (m_Stt) m_Stt.Muted = true;
            var m = m_Current;
            string answer = string.Join(" ", m_Answer);
            ShowCaption(m, "<i>...</i>");

            string reply = null;
            bool allowFollowUp = m_FollowUps < maxFollowUps;
            if (m_LlmOk && m_Stt)
                yield return LocalLLM.Chat(ReactPrompt(m, m_CurrentQuestion, answer, allowFollowUp), r => reply = r, 0.6f, 80);

            bool followUp = false;
            string text;
            if (string.IsNullOrWhiteSpace(reply))
            {
                // no AI judgement (headset, or the AI didn't answer): one follow-up if the answer was short, otherwise acknowledge
                followUp = allowFollowUp && (m_Stt ? answer.Split(' ').Length < 18 : Random.value < 0.4f);
                string aiFollow = null;
                if (followUp && m_LlmOk && !m_Stt)
                    yield return LocalLLM.Chat(FollowUpPrompt(m, m_CurrentQuestion), r => aiFollow = r, 0.7f, 70);
                aiFollow = CleanQuestion(aiFollow, m);
                text = followUp ? (aiFollow ?? FallbackFollowUp(m, answer)) : Pick("Thank you, that's helpful.", "Okay, that answers it.", "Understood, thanks.", "Fair enough.");
            }
            else
            {
                string r = reply.Trim();
                if (r.StartsWith("FOLLOWUP", System.StringComparison.OrdinalIgnoreCase) && allowFollowUp)
                {
                    followUp = true;
                    text = CleanQuestion(r.Substring(r.IndexOf(':') >= 0 ? r.IndexOf(':') + 1 : 8), m);
                }
                else
                {
                    int c = r.IndexOf(':');
                    text = r.StartsWith("ACK", System.StringComparison.OrdinalIgnoreCase) && c >= 0 ? r.Substring(c + 1).Trim() : r;
                    text = Shorten(text.Trim('"', ' '), 120);
                    if (text.Contains("?") && allowFollowUp) { followUp = true; text = CleanQuestion(text, m); }
                }
                if (string.IsNullOrEmpty(text)) { followUp = false; text = "Thank you."; }
            }

            m_Asked.Add($"(answer) {Shorten(answer, 200)}");
            m_Busy = false;
            if (followUp)
            {
                m_FollowUps++;
                m_Asked.Add($"{m.shortRole} follow-up: {text}");
                m_CurrentQuestion = text;
                yield return Say(m, text, () => BeginAwait());
            }
            else yield return Say(m, text, EndThread);
        }

        void EndThread()
        {
            HideCaption();
            m_State = State.Presenting;
            m_Answer.Clear();
            m_LastQuestionTime = Time.time;
            if (m_QaMode)
            {
                m_QaLeft--;
                if (m_QaLeft > 0) { StartCoroutine(NextQa()); return; }
                m_QaMode = false;
                var ceo = members.FirstOrDefault(x => x && x.isCeo) ?? m_Current;
                StartCoroutine(Say(ceo, "Thank you. That was a clear presentation. We'll discuss it as a board and come back to you this week.", () =>
                {
                    HideCaption(); m_State = State.Presenting; SetStatus("Q&A finished. " + Ready());
                    // the pitch is over: brief feedback on the presenter display and the guide board
                    if (SRSession.Current) SRSession.Current.TalkFinished();
                }));
                return;
            }
            SetStatus(Ready());
        }

        IEnumerator NextQa()
        {
            yield return new WaitForSeconds(1.2f);
            if (m_State == State.Presenting) yield return AskNew(PickMember(m_QaLeft == 1), false);
        }

        // ------------------------------------------------------------------ speaking
        IEnumerator Say(BoardMemberPersona m, string text, System.Action then)
        {
            m_State = State.Speaking;
            if (m_Stt) m_Stt.Muted = true;
            m_Speaking = m;
            Transcript($"{m.displayName} ({m.shortRole}): {text}");
            ShowCaption(m, text);
            if (idle && m.head) idle.attentionTarget = m.head; // the others look at whoever is talking
            if (m_Mood && m.head) m_Mood.Focus(m.head, 60f);
            var face = m.GetComponentInChildren<StageReady.SRFace>();   // lip sync
            if (face) face.voice = m.voice;

            AudioClip clip = null;
            bool neural = false;
            if (SRNeuralVoice.Ready && EnsureVoice(m))
            {
                if (m.neuralVoice < 0) m.neuralVoice = SRNeuralVoice.NextVoice(m.female);
                var nt = SRNeuralVoice.Synthesize(text, m.neuralVoice, m.speechRate >= 0 ? 1f + 0.04f * m.speechRate : 1f + 0.03f * m.speechRate);
                while (!nt.IsCompleted) yield return null;
                clip = SRNeuralVoice.ToClip(nt.Result, m.displayName);
                neural = clip;
                if (face) face.voice = m.voice;
            }
            if (!clip && WindowsTTS.Supported && m.voice)
            {
                Task<string> t = WindowsTTS.Synthesize(text, m.voiceName, m.speechRate);
                while (!t.IsCompleted) yield return null;
                clip = WindowsTTS.LoadWav(t.Result);
            }
            LastLine = $"{m.displayName}: {text}";
            bool spoken = !clip && SRSpeech.Speak(text, m.female ? 1.12f + 0.05f * (m.speechRate + 1) : 0.82f + 0.05f * (m.speechRate + 1), 0.97f);
            if (clip)
            {
                m.voice.clip = clip;
                m.voice.Play();
                while (m.voice && m.voice.isPlaying) yield return null;
                Destroy(clip);
            }
            else if (spoken)
            {
                if (face) face.talking = true;
                float t0 = Time.time;
                yield return new WaitForSeconds(0.5f);
                while (SRSpeech.IsSpeaking && Time.time - t0 < 25f) yield return null;
                if (face) face.talking = false;
            }
            else
            {
                if (face) face.talking = true;   // caption only: mouth moves without audio
                yield return new WaitForSeconds(Mathf.Clamp(text.Length * 0.06f, 2f, 9f));
                if (face) face.talking = false;
            }

            if (idle) idle.attentionTarget = null;
            if (m_Mood) m_Mood.Focus(null, 0f);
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
            }
            // the member asking looks you in the face (and nods slightly with their voice) from the moment they
            // start until you have answered. Runs after GazeDirector / SRBodyLanguage so nothing turns them away.
            var m = m_TestLooker ?? m_Speaking ?? (m_State == State.AwaitingAnswer ? m_Current : null);
            if (m != m_Looker) { m_Looker = m; m_LookBlend = 0f; }
            // anyone who looked at you before turns their shoulders back to the table
            foreach (var kv in m_Torso) if (kv.Key && kv.Key != m) TurnTorso(kv.Key, kv.Value, 0f);
            if (m && m.head && m_Cam)
            {
                if (!m_Faces.TryGetValue(m, out var frame)) m_Faces[m] = frame = SRHeadAim.Measure(m.head, m.transform);
                m_LookBlend = Mathf.MoveTowards(m_LookBlend, 1f, Time.deltaTime * 3f);
                float w = m_LookBlend * m_LookBlend * (3f - 2f * m_LookBlend);
                // a neck turns about 80 deg: when you are further round than 60 deg the shoulders come round too
                // (up to 50 deg, in the two upper spine bones), the head does the rest
                Vector3 local = m.transform.InverseTransformPoint(m_Cam.position);
                float need = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
                if (!m_Torso.TryGetValue(m, out var torso)) m_Torso[m] = torso = new Torso(m.transform);
                TurnTorso(m, torso, Mathf.Sign(need) * Mathf.Clamp(Mathf.Abs(need) - 60f, 0f, 50f) * w);
                var want = SRHeadAim.Want(m.head, frame, m.transform, m_Cam.position, 85f + Mathf.Abs(torso.now), 40f);
                if (m == m_Speaking && m.voice && m.voice.isPlaying)
                    want = Quaternion.AngleAxis(Mathf.Sin(Time.time * 7.5f) * 2.2f + Mathf.Sin(Time.time * 3.1f) * 1.2f, m.transform.right) * want;
                m.head.rotation = Quaternion.Slerp(m.head.rotation, want, w);
            }
        }

        BoardMemberPersona m_Looker, m_TestLooker;

        /// <summary>Extra upper-body turn for a member looking at you from far round (on top of their animation and body language).</summary>
        class Torso
        {
            public readonly Transform lower, upper;
            public Quaternion lowerBase, upperBase, lowerSet, upperSet;
            public float now;
            public bool applied;
            public Torso(Transform body)
            {
                lower = Deep(body, "Bip01 Spine1");
                upper = Deep(body, "Bip01 Spine2");
            }
            static Transform Deep(Transform root, string name)
            {
                foreach (Transform c in root)
                {
                    if (c.name == name) return c;
                    var r = Deep(c, name);
                    if (r) return r;
                }
                return null;
            }
        }
        readonly Dictionary<BoardMemberPersona, Torso> m_Torso = new Dictionary<BoardMemberPersona, Torso>();

        static void TurnTorso(BoardMemberPersona m, Torso t, float target)
        {
            t.now = Mathf.MoveTowards(t.now, target, Time.deltaTime * 120f);
            if (!t.applied && Mathf.Abs(t.now) < 0.01f) return;
            Vector3 up = m.transform.up;
            Turn(t.lower, ref t.lowerBase, ref t.lowerSet, t.now * 0.5f, up, t.applied);
            Turn(t.upper, ref t.upperBase, ref t.upperSet, t.now * 0.5f, up, t.applied);
            t.applied = Mathf.Abs(t.now) >= 0.01f;
        }

        static void Turn(Transform bone, ref Quaternion baseRot, ref Quaternion set, float deg, Vector3 up, bool wasApplied)
        {
            if (!bone) return;
            // nothing (animation, body language) rewrote the bone since our last turn: take that turn off first
            if (wasApplied && bone.localRotation == set) bone.localRotation = baseRot;
            baseRot = bone.localRotation;
            if (Mathf.Abs(deg) >= 0.01f) bone.rotation = Quaternion.AngleAxis(deg, up) * bone.rotation;
            set = bone.localRotation;
        }

        /// <summary>
        /// Test: has each board member in turn look at you for a moment, as if asking, and reports how far off their
        /// face is (so every seat is checked, not only whoever happens to ask).
        /// </summary>
        public static IEnumerator TestEachLooks(System.Action<string, float, string> report)
        {
            if (!Instance) yield break;
            foreach (var m in Instance.members)
            {
                if (!m || !m.head) continue;
                Instance.m_TestLooker = m;
                yield return new WaitForSeconds(0.8f);
                report(m.displayName, LookError(), LookDetail());
            }
            Instance.m_TestLooker = null;
        }
        float m_LookBlend;
        readonly System.Collections.Generic.Dictionary<BoardMemberPersona, SRHeadAim.Frame> m_Faces = new System.Collections.Generic.Dictionary<BoardMemberPersona, SRHeadAim.Frame>();

        /// <summary>Test: angle in degrees between where the asking member's face points and your eyes (-1 if nobody).</summary>
        public static float LookError()
        {
            if (!Instance || !Instance.m_Looker || !Instance.m_Cam || !Instance.m_Looker.head) return -1f;
            var m = Instance.m_Looker;
            if (!Instance.m_Faces.TryGetValue(m, out var f)) return -1f;
            Vector3 face = m.head.rotation * f.face, eyes = m.head.position + m.head.rotation * f.eyes;
            return Vector3.Angle(face, Instance.m_Cam.position - eyes);
        }

        /// <summary>Test: who is looking, and the head turn they need from their body (yaw, pitch, distance).</summary>
        public static string LookDetail()
        {
            if (!Instance || !Instance.m_Looker || !Instance.m_Cam || !Instance.m_Looker.head) return "nobody looking";
            var m = Instance.m_Looker;
            if (!Instance.m_Faces.TryGetValue(m, out var f)) return m.displayName + ": not measured";
            Vector3 eyes = m.head.position + m.head.rotation * f.eyes;
            Vector3 dir = m.transform.InverseTransformDirection(Instance.m_Cam.position - eyes);
            float yaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg, pitch = Mathf.Atan2(dir.y, new Vector2(dir.x, dir.z).magnitude) * Mathf.Rad2Deg;
            return $"{m.displayName} needs yaw {yaw:0} deg, pitch {pitch:0} deg, {dir.magnitude:0.00} m away, eyes found {f.fromEyes}, blend {Instance.m_LookBlend:0.00}, shoulders turned {(Instance.m_Torso.TryGetValue(m, out var t) ? t.now : 0f):0} deg{(Instance.m_Torso.TryGetValue(m, out var t2) && (!t2.lower || !t2.upper) ? " (spine bones missing)" : "")}";
        }

        // ------------------------------------------------------------------ self-test (bridge / editor)
        /// <summary>Speaks text with a Windows voice and feeds it to speech recognition, as if you had said it.</summary>
        public static string DebugSay(string text)
        {
            if (!Instance) return "No BoardroomQA in play mode.";
            var t = WindowsTTS.Synthesize(text, null, 0);
            t.Wait(30000);
            var clip = WindowsTTS.LoadWav(t.Result);
            if (!clip) return "TTS failed";
            var src = new float[clip.samples * clip.channels];
            clip.GetData(src, 0);
            int n = (int)(src.Length / clip.channels * 16000L / clip.frequency);
            var dst = new float[n];
            for (int i = 0; i < n; i++)
            {
                float x = i * (float)clip.frequency / 16000f;
                int a = Mathf.Min((int)x, src.Length / clip.channels - 1), b = Mathf.Min(a + 1, src.Length / clip.channels - 1);
                dst[i] = Mathf.Lerp(src[a * clip.channels], src[b * clip.channels], x - (int)x);
            }
            Destroy(clip);
            Instance.m_Stt.InjectSamples(dst);
            return $"Injected {n / 16000f:0.0}s of speech (state {Instance.m_State}, stt ready {Instance.m_Stt.Ready}, llm {Instance.m_LlmOk}).";
        }

        /// <summary>Same as pressing A / Enter.</summary>
        public static string DebugPress()
        {
            if (!Instance) return "No BoardroomQA in play mode.";
            var q = Instance;
            if (q.m_Busy) return "busy";
            if (q.m_State == State.Presenting) q.StartCoroutine(q.AskNew(q.PickMember(false), false));
            else if (q.m_State == State.AwaitingAnswer && q.m_Answer.Count > 0) q.StartCoroutine(q.React());
            return "pressed in state " + q.m_State;
        }

        // ------------------------------------------------------------------ prompts
        LocalLLM.Msg[] QuestionPrompt(BoardMemberPersona m, bool interruption)
        {
            string pitch = Tail(string.Join(" ", m_Pitch), 2200);
            string asked = m_Asked.Count == 0 ? "(none yet)" : string.Join("\n", m_Asked.Skip(Mathf.Max(0, m_Asked.Count - 10)));
            string sys =
                $"You are {m.displayName}, {m.role} on a company board. You are {m.manner}. You care most about {m.focus}. " +
                "A presenter is pitching a proposal to the board in a meeting. " +
                "Ask exactly ONE short, specific question (at most 30 words) about something in the pitch, from what the presenter said or what is on their slides. " +
                "Refer to their specific claim, number, plan or idea. Be professional and a little challenging, as a real board member would be. " +
                "Do not greet, do not introduce yourself, do not number it, do not explain. Do not repeat a question that was already asked. " +
                "Output only the question.";
            string slides = SlideContext.SoFar();
            string user =
                (pitch.Length > 0 ? $"What the presenter has said so far:\n\"\"\"{pitch}\"\"\"\n\n" : "") +
                (slides.Length > 0 ? $"Their slides so far:\n\"\"\"{slides}\"\"\"\n\n" : "") +
                (pitch.Length == 0 && slides.Length == 0 ? "The presenter has not said much yet.\n\n" : "") +
                $"Questions already asked in this meeting:\n{asked}\n\n" +
                (m_QaMode ? (m.isCeo ? "This is the final question of the Q&A. Ask the one big question that decides whether the board should back this.\n" : "This is the Q&A after the presentation.\n")
                          : interruption ? "You are interrupting the pitch briefly because something they just said needs clarifying.\n" : "") +
                "Your question:";
            return new[] { LocalLLM.M("system", sys), LocalLLM.M("user", user) };
        }

        LocalLLM.Msg[] ReactPrompt(BoardMemberPersona m, string question, string answer, bool allowFollowUp)
        {
            string sys =
                $"You are {m.displayName}, {m.role} on a company board. You are {m.manner}. You care most about {m.focus}. " +
                "You asked the presenter a question and they answered. Judge the answer.\n" +
                (allowFollowUp
                    ? "If the answer is vague, avoids the question, has no numbers or evidence, or raises a new concern, reply with exactly " +
                      "'FOLLOWUP: ' and then ONE short follow-up question (at most 25 words) that digs into what they just said. " +
                      "Otherwise reply with exactly 'ACK: ' and then a brief natural reaction (at most 12 words), with no question.\n"
                    : "Reply with exactly 'ACK: ' and then a brief natural reaction (at most 12 words), with no question.\n") +
                "Output nothing else.";
            string user = $"Context of the pitch: \"{Tail(string.Join(" ", m_Pitch), 900)}\"\n\nYour question: \"{question}\"\nTheir answer: \"{Tail(answer, 1200)}\"";
            return new[] { LocalLLM.M("system", sys), LocalLLM.M("user", user) };
        }

        /// <summary>Headset: the member digs deeper into their own question (the answer itself isn't heard there).</summary>
        LocalLLM.Msg[] FollowUpPrompt(BoardMemberPersona m, string question)
        {
            string sys =
                $"You are {m.displayName}, {m.role} on a company board. You are {m.manner}. You care most about {m.focus}. " +
                "You asked the presenter a question and they have just answered, but you are not satisfied yet. " +
                "Ask exactly ONE short follow-up question (at most 22 words) that digs deeper into the same topic: ask for a number, " +
                "evidence, a risk, an owner or a deadline. Do not repeat your first question. Output only the question.";
            string slides = SlideContext.SoFar(700);
            string user = (slides.Length > 0 ? $"Their slides so far:\n\"\"\"{slides}\"\"\"\n\n" : "") + $"Your first question: \"{question}\"\n\nYour follow-up question:";
            return new[] { LocalLLM.M("system", sys), LocalLLM.M("user", user) };
        }

        static string CleanQuestion(string s, BoardMemberPersona m)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            s = s.Trim().Trim('"', '\'', '“', '”', ' ');
            s = Regex.Replace(s, @"^(\*\*)?(question|q|" + Regex.Escape(m.displayName) + "|" + Regex.Escape(m.shortRole) + @")(\*\*)?\s*[:\-]\s*", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\s+", " ").Trim('"', ' ');
            int q = s.IndexOf('?');
            if (q > 0) s = s.Substring(0, q + 1);
            return s.Length < 8 ? null : Shorten(s, 260);
        }

        // ------------------------------------------------------------------ offline fallback (no Ollama)
        static readonly HashSet<string> s_Stop = new HashSet<string>(
            ("about after again because before being between could every going having really should something there these thing things think those through would which while where people actually basically probably presentation").Split(' '));

        string Keyword()
        {
            var words = Regex.Matches(string.Join(" ", m_Pitch.Skip(Mathf.Max(0, m_Pitch.Count - 4))).ToLowerInvariant(), @"[a-z][a-z\-]{5,}")
                .Cast<Match>().Select(x => x.Value).Where(w => !s_Stop.Contains(w)).ToList();
            return words.Count > 0 ? words[words.Count - 1 - Random.Range(0, Mathf.Min(3, words.Count))] : "this proposal";
        }

        string FallbackFollowUp(BoardMemberPersona m, string answer) =>
            Pick("Can you be more specific? What numbers are you basing that on?", "And what's your plan if that doesn't work out?",
                 "How would we measure that?", "Who would own that, and by when?");

        static string Pick(params string[] options) => options[Random.Range(0, options.Length)];
        static string Tail(string s, int max) => s.Length <= max ? s : "..." + s.Substring(s.Length - max);
        static string Shorten(string s, int max) => s.Length <= max ? s : s.Substring(0, max).TrimEnd() + "...";

        // ------------------------------------------------------------------ captions and HUD
        static Font UiFont => Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        static Text MakeText(Transform parent, string name, Vector2 size, Vector2 pos, int fontSize, TextAnchor anchor, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.sizeDelta = size; rt.anchoredPosition = pos;
            var t = go.AddComponent<Text>();
            t.font = UiFont; t.fontSize = fontSize; t.alignment = anchor; t.color = color; t.supportRichText = true;
            t.horizontalOverflow = HorizontalWrapMode.Wrap; t.verticalOverflow = VerticalWrapMode.Overflow;
            return t;
        }

        static Canvas MakeCanvas(string name, Transform parent, Vector2 size, float scale, Color bg)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var c = go.AddComponent<Canvas>();
            c.renderMode = RenderMode.WorldSpace;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.dynamicPixelsPerUnit = 4f;
            var rt = (RectTransform)go.transform;
            rt.sizeDelta = size;
            go.transform.localScale = Vector3.one * scale;
            var bgGo = new GameObject("Background", typeof(RectTransform));
            bgGo.transform.SetParent(go.transform, false);
            var brt = (RectTransform)bgGo.transform;
            brt.anchorMin = Vector2.zero; brt.anchorMax = Vector2.one; brt.offsetMin = brt.offsetMax = Vector2.zero;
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
                var hud = MakeCanvas("BoardAI_HUD", mount ? mount : m_Cam, new Vector2(1100, 120), mount ? SRDisplays.QaScale : 0.00055f, new Color(0f, 0f, 0f, 0f));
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
                var cap = MakeCanvas("BoardAI_Caption", transform, new Vector2(820, 230), 0.0011f, new Color(0.05f, 0.06f, 0.08f, 0.82f));
                m_CaptionRoot = cap.gameObject;
                m_Caption = MakeText(cap.transform, "Text", new Vector2(780, 210), Vector2.zero, 34, TextAnchor.MiddleCenter, Color.white);
                m_CaptionRoot.SetActive(false);
            }
        }

        void ShowCaption(BoardMemberPersona m, string text)
        {
            EnsureHud();
            if (!m_CaptionRoot || !m || !m.head) return;
            m_Caption.text = $"<b><color=#FFD27A>{m.displayName}</color></b>  <size=26><color=#B8C4D6>{m.shortRole}</color></size>\n{text}";
            m_CaptionRoot.transform.position = m.head.position + Vector3.up * 0.42f;
            m_CaptionRoot.SetActive(true);
        }

        void HideCaption() { if (m_CaptionRoot) m_CaptionRoot.SetActive(false); }

        void SetStatus(string s) { if (m_HudStatus) m_HudStatus.text = s; }

        void UpdateHud()
        {
            if (!m_HudStatus) { EnsureHud(); return; }
            if (m_State == State.Presenting && !m_QaMode)
            {
                string mic = !m_Stt ? null : !m_Stt.Ready ? m_Stt.Status : m_Stt.HearingSpeech ? "<color=#7CFF8A>● hearing you</color>" : m_Stt.Transcribing ? "..." : "● listening";
                m_HudStatus.text = mic == null ? Ready() : mic + "   ·   " + Ready();
            }
        }
    }
}
