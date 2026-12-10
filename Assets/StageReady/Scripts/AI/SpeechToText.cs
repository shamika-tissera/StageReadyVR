using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace StageReady.AI
{
    /// <summary>
    /// Listens to the microphone (the Quest headset mic, on the headset or over Link), cuts the audio into sentences
    /// with a simple voice-activity detector and turns each one into text. Raises OnUtterance for every sentence heard.
    ///   - Whisper on the server (OllamaSettings.SpeechOnServer): each sentence is sent as a 16 kHz WAV to an
    ///     OpenAI-style /v1/audio/transcriptions endpoint (same server and token as the AI). Works on the headset.
    ///   - Otherwise, on the Windows PC: Whisper runs locally (whisper.unity package).
    /// </summary>
    public class SpeechToText : MonoBehaviour
    {
        public string modelFile = "Whisper/ggml-base.en.bin";
        [Tooltip("Minimum loudness counted as speech (0-1 RMS).")]
        public float minLevel = 0.012f;
        [Tooltip("Seconds of silence that end a sentence.")]
        public float endSilence = 0.9f;
        public float maxUtterance = 20f;

        /// <summary>Speech recognition is available here: on a Whisper server (any device) or locally on the Windows PC.</summary>
        public static bool Supported => OllamaSettings.SpeechOnServer || IsWindows;
        static bool IsWindows => Application.platform == RuntimePlatform.WindowsEditor || Application.platform == RuntimePlatform.WindowsPlayer;
        public bool UsesServer => m_Server;

        public event Action<string> OnUtterance;
        /// <summary>While true the mic is ignored (e.g. while a board member is talking).</summary>
        public bool Muted { get => m_Muted; set { m_Muted = value; if (value) ResetSpeech(); } }
        public bool Ready => m_Server ? m_Clip != null : m_Whisper && m_IsLoaded != null && (bool)m_IsLoaded.GetValue(m_Whisper);
        public bool HearingSpeech => m_InSpeech;
        public bool Transcribing => m_Busy;
        public string Status { get; private set; } = "Starting speech recognition...";
        public string Device => m_Device;
        public float Level { get; private set; }
        /// <summary>The last error from the speech server (null when the last sentence worked).</summary>
        public string LastServerError { get; private set; }
        /// <summary>Sentences turned into text so far, and how long the last one took (seconds).</summary>
        public int Heard { get; private set; }
        public float LastSeconds { get; private set; }

        const int Rate = 16000, Chunk = 320; // the pipeline works on 20 ms chunks at 16 kHz
        string m_Device;
        AudioClip m_Clip;
        int m_MicRate = Rate, m_MicChunk = Chunk;
        int m_Read;
        bool m_Muted, m_InSpeech, m_Busy, m_Server;
        float m_Noise = 0.005f;
        int m_LoudRun, m_SilentRun;
        readonly List<float> m_Speech = new List<float>();
        readonly Queue<float[]> m_PreRoll = new Queue<float[]>();
        readonly Queue<float[]> m_Pending = new Queue<float[]>();

        Component m_Whisper;
        MethodInfo m_GetText;
        PropertyInfo m_IsLoaded;

        void Start()
        {
            m_Server = OllamaSettings.SpeechOnServer;
            if (m_Server) Status = "Starting the microphone...";
            else InitWhisper();
            StartCoroutine(InitMic());
        }

        void InitWhisper()
        {
            var t = Type.GetType("Whisper.WhisperManager, com.whisper.unity");
            if (t == null) { Status = "Speech package missing: run Stage Ready > AI: Install local AI."; return; }
            if (!File.Exists(Path.Combine(Application.streamingAssetsPath, modelFile))) { Status = "Whisper model missing: run Stage Ready > AI: Install local AI."; return; }
            var go = new GameObject("Whisper");
            go.SetActive(false);
            go.transform.SetParent(transform, false);
            m_Whisper = go.AddComponent(t);
            t.GetProperty("ModelPath")?.SetValue(m_Whisper, modelFile);
            t.GetField("language")?.SetValue(m_Whisper, "en");
            t.GetField("initialPrompt")?.SetValue(m_Whisper, "A business presentation to a company board.");
            t.GetField("useGpu", BindingFlags.NonPublic | BindingFlags.Instance)?.SetValue(m_Whisper, true);
            m_GetText = t.GetMethod("GetTextAsync", new[] { typeof(float[]), typeof(int), typeof(int) });
            m_IsLoaded = t.GetProperty("IsLoaded");
            go.SetActive(true); // WhisperManager loads the model in Awake
        }

        IEnumerator InitMic()
        {
            if (!m_Server && !IsWindows) { Status = "Speech recognition needs a Whisper server on this device."; yield break; }
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.Microphone))
            {
                Status = "Allow the microphone to talk to the audience.";
                UnityEngine.Android.Permission.RequestUserPermission(UnityEngine.Android.Permission.Microphone);
                for (float t = 0; t < 60f && !UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.Microphone); t += 0.5f)
                    yield return new WaitForSecondsRealtime(0.5f);
                if (!UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.Microphone))
                { Status = "No microphone permission: press A instead."; yield break; }
            }
#endif
            if (Microphone.devices.Length == 0) { Status = "No microphone found."; yield break; }
            m_Device = null;
            foreach (var d in Microphone.devices)
            {
                string l = d.ToLowerInvariant();
                if (l.Contains("oculus") || l.Contains("quest") || l.Contains("meta") || l.Contains("headset")) { m_Device = d; break; }
            }
            if (m_Device == null) m_Device = Microphone.devices[0];
            Microphone.GetDeviceCaps(m_Device, out int minF, out int maxF);
            m_MicRate = (minF == 0 && maxF == 0) || (Rate >= minF && Rate <= maxF) ? Rate : maxF;
            m_MicChunk = Mathf.Max(1, m_MicRate / 50);
            var clip = Microphone.Start(m_Device, true, 10, m_MicRate);
            for (float t = 0; t < 2f && clip && Microphone.GetPosition(m_Device) <= 0; t += 0.05f) yield return new WaitForSecondsRealtime(0.05f);
            m_Read = 0;
            m_Clip = clip;
            if (m_Server) Status = "Listening";
            Debug.Log($"[StageReady AI] Microphone: {m_Device} at {m_MicRate} Hz; speech: {(m_Server ? "server " + OllamaSettings.SpeechEndpoint + " (" + OllamaSettings.SpeechModel + ")" : "local Whisper")}");
        }

        void OnDisable()
        {
            if (m_Clip && Microphone.IsRecording(m_Device)) Microphone.End(m_Device);
        }

        void Update()
        {
            if (m_Clip == null) return;
            if (!m_Server)
            {
                if (m_Whisper && !Ready) Status = "Loading speech model...";
                else if (m_Whisper) Status = "Listening";
            }

            int pos = Microphone.GetPosition(m_Device);
            int total = m_Clip.samples;
            int avail = (pos - m_Read + total) % total;
            var buf = new float[m_MicChunk];
            while (avail >= m_MicChunk)
            {
                if (m_Read + m_MicChunk <= total) m_Clip.GetData(buf, m_Read);
                else
                {
                    var a = new float[total - m_Read];
                    var b = new float[m_MicChunk - a.Length];
                    m_Clip.GetData(a, m_Read); m_Clip.GetData(b, 0);
                    Array.Copy(a, buf, a.Length); Array.Copy(b, 0, buf, a.Length, b.Length);
                }
                m_Read = (m_Read + m_MicChunk) % total;
                avail -= m_MicChunk;
                Process(m_MicRate == Rate ? (float[])buf.Clone() : Resample(buf, Chunk));
            }
            if (!m_Busy && m_Pending.Count > 0 && Ready)
            {
                if (m_Server) StartCoroutine(TranscribeOnServer(m_Pending.Dequeue()));
                else Transcribe(m_Pending.Dequeue());
            }
        }

        static float[] Resample(float[] src, int n)
        {
            var dst = new float[n];
            float step = (src.Length - 1) / (float)Mathf.Max(1, n - 1);
            for (int i = 0; i < n; i++)
            {
                float x = i * step; int j = (int)x; float f = x - j;
                dst[i] = j + 1 < src.Length ? src[j] * (1 - f) + src[j + 1] * f : src[src.Length - 1];
            }
            return dst;
        }

        void Process(float[] c)
        {
            double s = 0;
            for (int i = 0; i < c.Length; i++) s += c[i] * c[i];
            float rms = (float)Math.Sqrt(s / c.Length);
            Level = Mathf.Lerp(Level, rms, 0.3f);
            if (m_Muted) return;

            float threshold = Mathf.Max(minLevel, m_Noise * 3.5f);
            bool loud = rms > threshold;
            if (!m_InSpeech)
            {
                if (rms < m_Noise * 2.5f || rms < minLevel) m_Noise = Mathf.Lerp(m_Noise, rms, 0.02f);
                m_PreRoll.Enqueue(c);
                while (m_PreRoll.Count > 15) m_PreRoll.Dequeue();
                m_LoudRun = loud ? m_LoudRun + 1 : 0;
                if (m_LoudRun >= 3)
                {
                    m_InSpeech = true; m_SilentRun = 0; m_Speech.Clear();
                    foreach (var p in m_PreRoll) m_Speech.AddRange(p);
                    m_PreRoll.Clear();
                }
                return;
            }
            m_Speech.AddRange(c);
            m_SilentRun = loud ? 0 : m_SilentRun + 1;
            if (m_SilentRun * 0.02f >= endSilence || m_Speech.Count >= maxUtterance * Rate)
            {
                if (m_Speech.Count >= Rate / 2) m_Pending.Enqueue(m_Speech.ToArray());
                ResetSpeech();
            }
        }

        /// <summary>Queues 16 kHz mono audio as if it had been heard on the microphone (self-test).</summary>
        public void InjectSamples(float[] samples16k) => m_Pending.Enqueue(samples16k);

        void ResetSpeech()
        {
            m_InSpeech = false; m_LoudRun = 0; m_SilentRun = 0; m_Speech.Clear(); m_PreRoll.Clear();
        }

        // ------------------------------------------------------------------ local Whisper (Windows PC)
        async void Transcribe(float[] samples)
        {
            m_Busy = true;
            string text = null;
            float t0 = Time.realtimeSinceStartup;
            try
            {
                var task = (Task)m_GetText.Invoke(m_Whisper, new object[] { samples, Rate, 1 });
                await task;
                var res = task.GetType().GetProperty("Result")?.GetValue(task);
                text = res?.GetType().GetField("Result")?.GetValue(res) as string;
            }
            catch (Exception e) { Debug.LogWarning("[StageReady AI] Whisper failed: " + e.Message); }
            m_Busy = false;
            LastSeconds = Time.realtimeSinceStartup - t0;
            text = CleanUp(text, samples.Length / (float)Rate);
            if (!string.IsNullOrEmpty(text)) { Heard++; OnUtterance?.Invoke(text); }
        }

        // ------------------------------------------------------------------ Whisper on the server
        [Serializable] class Reply { public string text; }

        IEnumerator TranscribeOnServer(float[] samples)
        {
            m_Busy = true;
            float t0 = Time.realtimeSinceStartup;
            string text = null, error = null;
            yield return Request(samples, (t, e) => { text = t; error = e; });
            m_Busy = false;
            LastSeconds = Time.realtimeSinceStartup - t0;
            LastServerError = error;
            if (error != null)
            {
                Status = "Speech server: " + error;
                Debug.LogWarning("[StageReady AI] Speech server failed: " + error);
                yield break;
            }
            Status = "Listening";
            text = CleanUp(text, samples.Length / (float)Rate);
            Debug.Log($"[StageReady AI] heard ({samples.Length / (float)Rate:0.0}s audio, {LastSeconds:0.0}s): {text}");
            if (!string.IsNullOrEmpty(text)) { Heard++; OnUtterance?.Invoke(text); }
        }

        /// <summary>Sends 16 kHz mono audio to the speech server. done(text, error): one of them is null.</summary>
        public static IEnumerator Request(float[] samples16k, Action<string, string> done)
        {
            var form = new List<IMultipartFormSection>
            {
                new MultipartFormFileSection("file", Wav(samples16k, Rate), "speech.wav", "audio/wav"),
                new MultipartFormDataSection("model", OllamaSettings.SpeechModel),
                new MultipartFormDataSection("language", "en"),
                new MultipartFormDataSection("response_format", "json"),
                new MultipartFormDataSection("temperature", "0"),
                new MultipartFormDataSection("prompt", "A speaker giving a presentation, then taking questions from the audience."),
            };
            using (var req = UnityWebRequest.Post(OllamaSettings.SpeechEndpoint, form))
            {
                req.timeout = 30;
                string key = OllamaSettings.SpeechApiKey;
                if (!string.IsNullOrEmpty(key)) req.SetRequestHeader("Authorization", "Bearer " + key);
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success)
                {
                    string why = req.responseCode == 401 || req.responseCode == 403 ? "the token was refused"
                        : req.responseCode == 404 ? "no transcription endpoint at " + OllamaSettings.SpeechEndpoint
                        : req.responseCode > 0 ? $"HTTP {req.responseCode} {Trim(req.downloadHandler?.text)}"
                        : req.error;
                    done(null, why);
                    yield break;
                }
                string body = req.downloadHandler.text ?? "";
                string text = null;
                try { text = JsonUtility.FromJson<Reply>(body)?.text; } catch { }
                if (text == null && !body.TrimStart().StartsWith("{")) text = body;   // response_format=text servers
                done(text ?? "", null);
            }
        }

        static string Trim(string s) => string.IsNullOrEmpty(s) ? "" : s.Length > 120 ? s.Substring(0, 120) + "..." : s;

        /// <summary>16-bit PCM mono WAV.</summary>
        public static byte[] Wav(float[] samples, int rate)
        {
            using (var ms = new MemoryStream(44 + samples.Length * 2))
            using (var w = new BinaryWriter(ms))
            {
                int bytes = samples.Length * 2;
                w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + bytes); w.Write(Encoding.ASCII.GetBytes("WAVE"));
                w.Write(Encoding.ASCII.GetBytes("fmt ")); w.Write(16); w.Write((short)1); w.Write((short)1);
                w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
                w.Write(Encoding.ASCII.GetBytes("data")); w.Write(bytes);
                for (int i = 0; i < samples.Length; i++) w.Write((short)Mathf.Clamp(Mathf.RoundToInt(samples[i] * 32767f), -32768, 32767));
                w.Flush();
                return ms.ToArray();
            }
        }

        static readonly Regex s_Tags = new Regex(@"\[[^\]]*\]|\([^\)]*\)|\*[^\*]*\*", RegexOptions.Compiled);

        static string CleanUp(string t, float seconds)
        {
            if (string.IsNullOrWhiteSpace(t)) return null;
            t = s_Tags.Replace(t, " ");
            t = Regex.Replace(t, @"\s+", " ").Trim();
            if (t.Length < 2) return null;
            string l = t.ToLowerInvariant().Trim('.', '!', ' ');
            // Whisper sometimes "hears" these in background noise
            if (seconds < 1.2f && (l == "thank you" || l == "thanks for watching" || l == "you" || l == "bye")) return null;
            return t;
        }
    }
}
