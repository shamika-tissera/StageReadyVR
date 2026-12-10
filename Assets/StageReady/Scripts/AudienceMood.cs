using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;

namespace StageReady
{
    /// <summary>
    /// The audience reacts to how you present. Put it on the parent of the people (next to GazeDirector).
    ///
    /// What it watches (all live):
    ///   - your voice: talking vs long silences (microphone / speech recognition),
    ///   - eye contact: whether you look at the left, centre and right of the room, and at individuals,
    ///   - whether you face the audience or turn your back to read the slides,
    ///   - filler words ("um", "uh", "like", "you know") when speech recognition is running.
    /// What changes (engagement 0..1, smoothed over a few seconds):
    ///   - engaged: more people look at you, lean in, nod along; the room is quiet,
    ///   - drifting: more people look down at their phones and laps, chat to neighbours, lean back, yawn,
    ///     and a restless murmur rises.
    /// People you look straight at perk up for a few seconds. Focus() makes people turn to someone who is talking
    /// (an audience question); Applause() starts clapping. A small meter shows the speaker how the room feels.
    /// </summary>
    [DefaultExecutionOrder(150)]   // after GazeDirector, before SRBodyLanguage
    public class AudienceMood : MonoBehaviour
    {
        [Header("Links")]
        public GazeDirector gaze;
        [Tooltip("Hall: engagement only counts once the show has started (lights cued or you are near the podium).")]
        public LightingCue showCue;
        public AudioSource restlessMurmur;

        [Header("Speaker meter (optional)")]
        public TMPro.TMP_Text meterLabel;
        public Transform meterFill;
        public Renderer meterFillRenderer;

        [Header("Tuning")]
        [Range(0f, 1f)] public float startEngagement = 0.6f;
        [Tooltip("Seconds for the mood to follow a change.")]
        public float responseSeconds = 6f;
        [Tooltip("Eye contact counts if you look within this angle (degrees) of someone.")]
        public float eyeContactAngle = 9f;

        public float Engagement => m_E;
        /// <summary>What the presenter display shows: one word, a colour and a tip.</summary>
        public string MeterWord { get; private set; } = "Attentive";
        public string MeterTip { get; private set; } = "Start when you're ready";
        public Color MeterColor { get; private set; } = new Color(1f, 0.8f, 0.2f);
        public static AudienceMood Main { get; private set; }

        /// <summary>What happened during the talk, for the feedback at the end (reset when the talk starts).</summary>
        public class TalkStats
        {
            public float seconds, engagementSum, facingSeconds, allSidesSeconds, speakingSeconds;
            public int words, fillers, longPauses, answers;
            public readonly Dictionary<string, int> fillerWords = new Dictionary<string, int>();
            public readonly System.Text.StringBuilder transcript = new System.Text.StringBuilder();
            public float Engagement => seconds > 1f ? engagementSum / seconds : 0f;
            public float Facing => seconds > 1f ? facingSeconds / seconds : 0f;
            public float AllSides => seconds > 1f ? allSidesSeconds / seconds : 0f;
            public float WordsPerMinute => speakingSeconds > 15f && words > 20 ? words * 60f / speakingSeconds : 0f;
            public string TopFiller
            {
                get
                {
                    string best = null; int n = 0;
                    foreach (var kv in fillerWords) if (kv.Value > n) { best = kv.Key; n = kv.Value; }
                    return best;
                }
            }
        }
        public TalkStats Stats { get; private set; } = new TalkStats();
        public void ResetStats() { Stats = new TalkStats(); m_InPause = true; }   // a pause counts once you have spoken
        bool m_InPause;

        class Person
        {
            public Transform root, torso, head;
            public bool bone;
            public SRBodyLanguage body;
            public SRFace face;
            public float bias, lookedAt = -99f, nodStart = -99f, whisperUntil, bob;
            public int bin;
        }

        readonly List<Person> m_People = new List<Person>();
        Transform m_Cam;
        float m_E, m_TalkRatio, m_LastSpeech, m_FacingAwaySince = -1f, m_FocusUntil, m_ApplauseUntil, m_ApplauseStart;
        readonly float[] m_BinLook = { -99f, -99f, -99f };
        readonly Queue<float> m_Fillers = new Queue<float>();
        Transform m_Focus;
        Vector3 m_Center;
        AI.SpeechToText m_Stt;
        float m_NextSttSearch;
        string m_Tip = "";
        // own microphone (headset, when speech recognition is not running)
        AudioClip m_Mic; string m_MicDevice; readonly float[] m_MicBuf = new float[1024]; bool m_MicTried;
        static readonly Regex s_Filler = new Regex(@"\b(um+|uh+|erm+|er|ah+|hmm+|like|you know|kind of|sort of|basically|actually)\b", RegexOptions.IgnoreCase);

        void Awake()
        {
            Main = this;
            if (!gaze) gaze = GetComponent<GazeDirector>();
            m_E = startEngagement;
            Vector3 sum = Vector3.zero;
            foreach (Transform p in transform)
            {
                if (!p.gameObject.activeInHierarchy) continue;
                var body = p.GetComponentInChildren<SRBodyLanguage>(true);
                var head = FindDeep(p, "Head");
                bool bone = false;
                if (!head) { head = FindDeep(p, "Bip01 Head"); bone = head; }
                if (!head) continue;
                m_People.Add(new Person
                {
                    root = p, torso = FindDeep(p, "Torso"), head = head, bone = bone, body = body,
                    face = p.GetComponentInChildren<SRFace>(true), bias = Random.Range(-0.2f, 0.2f), bob = Random.value * 10f,
                });
                sum += head.position;
            }
            m_Center = m_People.Count > 0 ? sum / m_People.Count : transform.position;
            m_LastSpeech = Time.time;
        }

        void OnDestroy() { if (Main == this) Main = null; if (m_MicDevice != null) Microphone.End(m_MicDevice); }

        // ------------------------------------------------------------------ API
        /// <summary>What the speaker said (from speech recognition): counts words and filler words.</summary>
        public void ReportSpeech(string text)
        {
            m_LastSpeech = Time.time;
            foreach (Match _ in s_Filler.Matches(text ?? "")) m_Fillers.Enqueue(Time.time);
            // the talk's statistics: only what you say during the talk (on stage / in the room)
            var ses = SRSession.Current;
            if (string.IsNullOrWhiteSpace(text) || (ses && !ses.Started)) return;
            var st = Stats;
            st.words += text.Split(new[] { ' ', '\t', '\n' }, System.StringSplitOptions.RemoveEmptyEntries).Length;
            foreach (Match m in s_Filler.Matches(text))
            {
                string w = m.Value.ToLowerInvariant();
                st.fillers++;
                st.fillerWords[w] = st.fillerWords.TryGetValue(w, out int n) ? n + 1 : 1;
            }
            if (st.transcript.Length < 4000) st.transcript.Append(text.Trim()).Append(' ');
        }

        /// <summary>People near 'who' turn to look at them for 'seconds' (null clears).</summary>
        public void Focus(Transform who, float seconds)
        {
            m_Focus = who;
            m_FocusUntil = who ? Time.time + seconds : 0f;
        }

        public void Applause(float seconds)
        {
            m_ApplauseStart = Time.time;
            m_ApplauseUntil = Time.time + seconds;
            foreach (var p in m_People)
                if (p.body) p.body.Clap(seconds * Random.Range(0.75f, 1f));
        }

        // ------------------------------------------------------------------ main
        void LateUpdate()
        {
            if (!m_Cam && Camera.main) m_Cam = Camera.main.transform;
            float t = Time.time, dt = Time.deltaTime;
            if (!m_Cam || m_People.Count == 0) return;

            // presenting = the session says so (on stage / in the room, menu closed); else the lighting cue
            bool presenting = SRSession.Current ? SRSession.Current.CanPresent : (!showCue || showCue.IsCued);
            float level = VoiceLevel(out bool speaking);
            if (speaking) m_LastSpeech = t;
            m_TalkRatio = Mathf.Lerp(m_TalkRatio, speaking ? 1f : 0f, 1f - Mathf.Exp(-dt / 20f));
            while (m_Fillers.Count > 0 && t - m_Fillers.Peek() > 60f) m_Fillers.Dequeue();

            // where the speaker looks
            Vector3 camPos = m_Cam.position, camFwd = m_Cam.forward;
            Vector3 toRoom = m_Center - camPos;
            Vector3 flatFwd = Vector3.ProjectOnPlane(camFwd, Vector3.up), flatRoom = Vector3.ProjectOnPlane(toRoom, Vector3.up);
            bool facing = Vector3.Angle(flatFwd, flatRoom) < 65f;
            if (facing) m_FacingAwaySince = -1f; else if (m_FacingAwaySince < 0f) m_FacingAwaySince = t;
            float cosEye = Mathf.Cos(eyeContactAngle * Mathf.Deg2Rad);
            Vector3 roomRight = Vector3.Cross(Vector3.up, flatRoom.normalized);
            foreach (var p in m_People)
            {
                Vector3 to = p.head.position - camPos;
                float d = to.magnitude;
                if (d > 0.01f && Vector3.Dot(camFwd, to / d) > cosEye) p.lookedAt = t;
                float side = Vector3.Dot(to, roomRight) / Mathf.Max(1f, flatRoom.magnitude);
                p.bin = side < -0.18f ? 0 : side > 0.18f ? 2 : 1;
                if (t - p.lookedAt < 0.05f) m_BinLook[p.bin] = t;
            }
            int covered = 0;
            for (int i = 0; i < 3; i++) if (t - m_BinLook[i] < 15f) covered++;
            float coverage = covered / 3f;
            float silence = t - m_LastSpeech;
            float fillersPerMin = m_Fillers.Count;

            // engagement target
            float target;
            if (!presenting) target = 0.55f;
            else
            {
                target = 0.30f + 0.30f * Mathf.Clamp01(m_TalkRatio * 1.6f) + 0.25f * coverage + (facing ? 0.15f : 0f)
                         - 0.30f * Mathf.Clamp01((silence - 5f) / 12f) - Mathf.Min(0.25f, 0.035f * Mathf.Max(0f, fillersPerMin - 2f))
                         - (m_FacingAwaySince > 0f ? 0.2f * Mathf.Clamp01((t - m_FacingAwaySince - 3f) / 6f) : 0f);
            }
            bool applause = t < m_ApplauseUntil;
            // talk statistics (not while someone in the room is speaking to you, or during applause)
            bool listening = m_Focus && t < m_FocusUntil;
            if (presenting && !applause)
            {
                var st = Stats;
                st.seconds += dt;
                st.engagementSum += m_E * dt;
                if (facing) st.facingSeconds += dt;
                if (covered == 3) st.allSidesSeconds += dt;
                if (!listening)
                {
                    bool inSpeech = m_Stt && m_Stt.isActiveAndEnabled ? m_Stt.HearingSpeech || speaking : speaking;
                    if (inSpeech) st.speakingSeconds += dt;
                    if (silence > 6f && !m_InPause) { m_InPause = true; st.longPauses++; }
                }
                if (listening) m_InPause = true;            // silence while you listen to a question isn't a pause
                else if (silence < 1f) m_InPause = false;
            }
            if (applause) target = 1f;
            m_E = Mathf.Lerp(m_E, Mathf.Clamp01(target), 1f - Mathf.Exp(-dt / Mathf.Max(0.5f, responseSeconds)));

            // what people look at (GazeDirector picks targets with these chances)
            if (gaze)
            {
                gaze.speaker = Mathf.Lerp(0.12f, 0.78f, m_E);
                gaze.work = Mathf.Lerp(0.55f, 0.10f, m_E);
                gaze.neighbour = Mathf.Lerp(0.30f, 0.06f, m_E);
                gaze.ahead = 0.08f;
            }

            // per-person posture on top of the gaze
            bool focus = m_Focus && t < m_FocusUntil;
            foreach (var p in m_People)
            {
                float interest = Mathf.Clamp01(m_E + p.bias + (t - p.lookedAt < 4f ? 0.3f : 0f));
                float lean = Mathf.Lerp(-4f, 4f, interest);
                float pitch = 0f, roll = 0f;

                // nodding along while you talk
                if (presenting && speaking && interest > 0.62f && t - p.nodStart > 6f && Random.value < dt * 0.05f * interest)
                {
                    p.nodStart = t;
                    if (p.body) p.body.Nod(5f);
                }
                float since = t - p.nodStart;
                if (!p.body && since < 1.4f) pitch += Mathf.Sin(since / 1.4f * Mathf.PI * 4f) * 5f * (1f - since / 1.4f);

                // drifting: slump, head tilt, chat to a neighbour, yawn
                if (presenting && interest < 0.32f)
                {
                    float bored = 1f - interest / 0.32f;
                    roll = Mathf.Sin(p.bob + t * 0.07f) * 7f * bored;
                    pitch += 6f * bored;
                    if (p.face && t > p.whisperUntil && Random.value < dt * 0.02f * bored) p.whisperUntil = t + Random.Range(2f, 4f);
                    if (p.face && Random.value < dt * 0.006f * bored) p.face.Yawn();
                }
                if (p.face) p.face.talking = t < p.whisperUntil && !(p.face.voice && p.face.voice.isPlaying);

                // clapping: heads bob, rigged people clap (SRBodyLanguage) and smile
                if (applause)
                {
                    float k = Mathf.Clamp01((t - m_ApplauseStart) / 0.4f) * Mathf.Clamp01((m_ApplauseUntil - t) / 0.8f);
                    pitch += Mathf.Sin(t * Mathf.PI * 2f * 2.4f + p.bob) * 2.5f * k;
                    lean = 3f;
                }
                if (p.face) p.face.smile = Mathf.MoveTowards(p.face.smile, applause ? 0.9f : interest > 0.8f ? 0.3f : 0f, dt * 1.5f);

                // posture
                if (p.body) p.body.Lean(lean);
                else if (p.torso) p.torso.localRotation *= Quaternion.Euler(lean * 0.6f, 0f, 0f);

                // turn towards someone who is talking (an audience question)
                if (focus && p.head != m_Focus && (p.head.position - m_Focus.position).sqrMagnitude < 64f)
                    LookAt(p, m_Focus.position + Vector3.up * 0.05f, 0.75f);

                if (pitch != 0f || roll != 0f)
                {
                    if (p.bone) p.head.rotation = Quaternion.AngleAxis(pitch, p.root.right) * Quaternion.AngleAxis(roll, p.root.forward) * p.head.rotation;
                    else p.head.localRotation *= Quaternion.Euler(pitch, 0f, roll);
                }
            }

            // a restless murmur when they lose interest
            if (restlessMurmur)
            {
                float v = presenting && !applause ? Mathf.Lerp(0.45f, 0f, Mathf.InverseLerp(0.25f, 0.65f, m_E)) : 0f;
                restlessMurmur.volume = Mathf.MoveTowards(restlessMurmur.volume, v, dt * 0.2f);
                if (restlessMurmur.volume > 0.01f && !restlessMurmur.isPlaying) restlessMurmur.Play();
            }

            UpdateMeter(presenting, silence, coverage, fillersPerMin);
        }

        void LookAt(Person p, Vector3 point, float w)
        {
            Vector3 local = p.root.InverseTransformDirection(point - p.head.position);
            float yaw = Mathf.Clamp(Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg, -75f, 75f);
            float pitch = Mathf.Clamp(-Mathf.Atan2(local.y, new Vector2(local.x, local.z).magnitude) * Mathf.Rad2Deg, -30f, 30f);
            if (p.bone)
            {
                Quaternion want = Quaternion.AngleAxis(yaw, p.root.up) * Quaternion.AngleAxis(pitch, p.root.right) * p.root.rotation;
                // keep the rig's own head tilt: apply the difference between facing forward and the wanted direction
                p.head.rotation = Quaternion.Slerp(p.head.rotation, want * Quaternion.Inverse(p.root.rotation) * p.head.rotation, w);
            }
            else
            {
                Quaternion want = Quaternion.Euler(pitch, yaw, 0f);
                p.head.localRotation = Quaternion.Slerp(p.head.localRotation, want, w);
            }
        }

        // ------------------------------------------------------------------ voice level
        float VoiceLevel(out bool speaking)
        {
            speaking = false;
            if (!m_Stt && Time.time > m_NextSttSearch)
            {
                m_NextSttSearch = Time.time + 2f;
                m_Stt = FindAnyObjectByType<AI.SpeechToText>();
            }
            if (m_Stt && m_Stt.isActiveAndEnabled)
            {
                speaking = m_Stt.HearingSpeech || m_Stt.Level > m_Stt.minLevel;
                return m_Stt.Level;
            }
            // headset: own microphone, loudness only
            if (!m_MicTried) StartMic();
            if (m_Mic && m_MicDevice != null)
            {
                int pos = Microphone.GetPosition(m_MicDevice) - m_MicBuf.Length;
                if (pos < 0) return 0f;
                m_Mic.GetData(m_MicBuf, pos);
                float sum = 0f;
                for (int i = 0; i < m_MicBuf.Length; i++) sum += m_MicBuf[i] * m_MicBuf[i];
                float rms = Mathf.Sqrt(sum / m_MicBuf.Length);
                speaking = rms > 0.015f;
                return rms;
            }
            return 0f;
        }

        void StartMic()
        {
            m_MicTried = true;
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.Microphone))
            {
                UnityEngine.Android.Permission.RequestUserPermission(UnityEngine.Android.Permission.Microphone);
                m_MicTried = false;   // try again once allowed
                return;
            }
#endif
            if (Microphone.devices.Length == 0) return;
            m_MicDevice = Microphone.devices[0];
            m_Mic = Microphone.Start(m_MicDevice, true, 2, 16000);
        }

        // ------------------------------------------------------------------ speaker meter
        void UpdateMeter(bool presenting, float silence, float coverage, float fillersPerMin)
        {
            if (meterFill)
            {
                var s = meterFill.localScale; s.x = Mathf.Max(0.001f, m_E); meterFill.localScale = s;
                var p = meterFill.localPosition; p.x = -0.5f + m_E * 0.5f; meterFill.localPosition = p;
            }
            if (meterFillRenderer)
            {
                Color c = m_E < 0.5f ? Color.Lerp(new Color(0.9f, 0.25f, 0.2f), new Color(1f, 0.8f, 0.2f), m_E * 2f)
                                     : Color.Lerp(new Color(1f, 0.8f, 0.2f), new Color(0.25f, 0.85f, 0.4f), (m_E - 0.5f) * 2f);
                var mpb = new MaterialPropertyBlock();
                meterFillRenderer.GetPropertyBlock(mpb);
                mpb.SetColor("_BaseColor", c); mpb.SetColor("_EmissionColor", c * 0.6f);
                meterFillRenderer.SetPropertyBlock(mpb);
            }
            string word = m_E > 0.75f ? "Engaged" : m_E > 0.55f ? "Attentive" : m_E > 0.35f ? "Drifting" : "Losing them";
            MeterWord = word;
            MeterColor = m_E < 0.5f ? Color.Lerp(new Color(0.9f, 0.25f, 0.2f), new Color(1f, 0.8f, 0.2f), m_E * 2f)
                                    : Color.Lerp(new Color(1f, 0.8f, 0.2f), new Color(0.25f, 0.85f, 0.4f), (m_E - 0.5f) * 2f);
            string tip;
            if (!presenting) tip = "Start when you're ready";
            else if (m_FacingAwaySince > 0f && Time.time - m_FacingAwaySince > 3f) tip = "Face the audience, not the slides";
            else if (silence > 6f) tip = "Long pause - keep talking";
            else if (coverage < 0.67f)
            {
                int miss = Time.time - m_BinLook[0] >= 15f ? 0 : Time.time - m_BinLook[2] >= 15f ? 2 : 1;
                tip = miss == 0 ? "Look at the left side too" : miss == 2 ? "Look at the right side too" : "Look at the middle too";
            }
            else if (fillersPerMin > 6f) tip = "Fewer 'um's - pause instead";
            else tip = "Good eye contact - keep it up";
            MeterTip = tip;
            if (!meterLabel) return;
            if (tip != m_Tip || Time.frameCount % 15 == 0)
            {
                m_Tip = tip;
                meterLabel.text = $"<b>AUDIENCE</b>  <color=#FFD27A>{word}</color>\n<size=70%>{tip}</size>";
            }
        }

        static Transform FindDeep(Transform root, string name)
        {
            foreach (Transform c in root)
            {
                if (c.name == name) return c;
                var r = FindDeep(c, name);
                if (r) return r;
            }
            return null;
        }
    }
}
