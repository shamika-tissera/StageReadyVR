using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace StageReady.AI
{
    /// <summary>
    /// Natural neural voices for the audience and the board, fully offline (sherpa-onnx, open source).
    ///   PC / Link:  Kokoro (28 English voices: American and British, female and male).
    ///   Headset:    the voice model packed in the APK (StreamingAssets/Voices), copied to the app's files once.
    /// Speech is generated on a background thread and played from the person's own AudioSource, so it comes
    /// from their seat and drives their lip sync. Falls back to the older voices when the engine is missing.
    /// </summary>
    public static class SRNeuralVoice
    {
        public static bool Ready { get; private set; }
        public static bool Failed { get; private set; }
        public static string Status { get; private set; } = "not started";
        public static int SampleRate { get; private set; }
        public static string ModelName { get; private set; } = "";
        public static float LastRtf { get; private set; }

        static IntPtr s_Tts;
        static readonly object s_Lock = new object();
        static bool s_Started;
        static readonly List<int> s_Female = new List<int>(), s_Male = new List<int>();
        static int s_NextF, s_NextM;

        // ------------------------------------------------------------------ native API (sherpa-onnx c-api.h, v1.13.7)
        const string Dll = "sherpa-onnx-c-api";

        [StructLayout(LayoutKind.Sequential)] struct Vits { public IntPtr model, lexicon, tokens, dataDir; public float noiseScale, noiseScaleW, lengthScale; public IntPtr dictDir; }
        [StructLayout(LayoutKind.Sequential)] struct Matcha { public IntPtr acousticModel, vocoder, lexicon, tokens, dataDir; public float noiseScale, lengthScale; public IntPtr dictDir; }
        [StructLayout(LayoutKind.Sequential)] struct Kokoro { public IntPtr model, voices, tokens, dataDir; public float lengthScale; public IntPtr dictDir, lexicon, lang; }
        [StructLayout(LayoutKind.Sequential)] struct Kitten { public IntPtr model, voices, tokens, dataDir; public float lengthScale; }
        [StructLayout(LayoutKind.Sequential)] struct ZipVoice { public IntPtr tokens, encoder, decoder, vocoder, dataDir, lexicon; public float featScale, tShift, targetRms, guidanceScale; }
        [StructLayout(LayoutKind.Sequential)] struct Pocket { public IntPtr lmFlow, lmMain, encoder, decoder, textConditioner, vocabJson, tokenScoresJson; public int cacheCapacity; }
        [StructLayout(LayoutKind.Sequential)] struct Supertonic { public IntPtr durationPredictor, textEncoder, vectorEstimator, vocoder, ttsJson, unicodeIndexer, voiceStyle; }
        [StructLayout(LayoutKind.Sequential)]
        struct ModelConfig { public Vits vits; public int numThreads; public int debug; public IntPtr provider; public Matcha matcha; public Kokoro kokoro; public Kitten kitten; public ZipVoice zipvoice; public Pocket pocket; public Supertonic supertonic; }
        [StructLayout(LayoutKind.Sequential)]
        struct TtsConfig { public ModelConfig model; public IntPtr ruleFsts; public int maxNumSentences; public IntPtr ruleFars; public float silenceScale; }
        [StructLayout(LayoutKind.Sequential)] struct Audio { public IntPtr samples; public int n; public int sampleRate; }

        [DllImport(Dll)] static extern IntPtr SherpaOnnxCreateOfflineTts(ref TtsConfig config);
        [DllImport(Dll)] static extern int SherpaOnnxOfflineTtsSampleRate(IntPtr tts);
        [DllImport(Dll)] static extern int SherpaOnnxOfflineTtsNumSpeakers(IntPtr tts);
        [DllImport(Dll)] static extern IntPtr SherpaOnnxOfflineTtsGenerate(IntPtr tts, byte[] utf8Text, int sid, float speed);
        [DllImport(Dll)] static extern void SherpaOnnxDestroyOfflineTtsGeneratedAudio(IntPtr audio);

        // ------------------------------------------------------------------ start
        /// <summary>Starts loading the voice model in the background (once per app run).</summary>
        public static void Init(MonoBehaviour host)
        {
            if (s_Started || !host) return;
            s_Started = true;
            Status = "starting";
            host.StartCoroutine(InitRoutine());
        }

        static string ModelsRoot
        {
            get
            {
#if UNITY_EDITOR || UNITY_STANDALONE_WIN
                return Path.Combine(Directory.GetParent(Application.dataPath).FullName, "ThirdParty", "sherpa");
#else
                return Path.Combine(Application.persistentDataPath, "Voices");
#endif
            }
        }

        static IEnumerator InitRoutine()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            yield return UnpackFromApk();
            if (Failed) yield break;
#endif
            yield return null;
            string root = ModelsRoot;
            // preferred model first
            string[] candidates =
            {
#if UNITY_EDITOR || UNITY_STANDALONE_WIN
                "kokoro-int8-multi-lang-v1_0", "kokoro-multi-lang-v1_0", "kokoro-int8-en-v0_19", "vits-piper-en_US-libritts_r-medium",
#else
                // Quest 2: Kokoro runs at ~2x real time there, Piper (VITS) is several times faster
                "vits-piper-en_US-libritts_r-medium", "kokoro-int8-multi-lang-v1_0", "kokoro-int8-en-v0_19",
#endif
            };
            string dir = candidates.Select(c => Path.Combine(root, c)).FirstOrDefault(Directory.Exists);
            if (dir == null) { Fail("no voice model in " + root); yield break; }
            ModelName = Path.GetFileName(dir);
            // Quest: 2 threads. Rendering needs the big cores; 4 TTS threads made the picture stutter while someone spoke
            int threads = Application.platform == RuntimePlatform.Android ? 2 : Mathf.Clamp(SystemInfo.processorCount - 2, 2, 4);
            var task = Task.Run(() => { s_Tts = CreateEngine(dir, threads); if (s_Tts != IntPtr.Zero) SampleRate = SherpaOnnxOfflineTtsSampleRate(s_Tts); });
            while (!task.IsCompleted) yield return null;
            if (task.Exception != null) { Fail("could not load " + ModelName + ": " + (task.Exception.InnerException ?? task.Exception).Message); yield break; }
            if (s_Tts == IntPtr.Zero) { Fail("could not load " + ModelName); yield break; }
            LoadVoiceList(dir);
            // warm-up (first run is slow): a short phrase
            var warm = Task.Run(() => Generate("Okay.", s_Female.Count > 0 ? s_Female[0] : 0, 1f));
            while (!warm.IsCompleted) yield return null;
            Ready = true;
            Status = $"ready: {ModelName}, {SampleRate} Hz, {s_Female.Count}F/{s_Male.Count}M voices, {threads} threads";
            Debug.Log("[StageReady] Neural voices " + Status);
        }

        static void Fail(string why)
        {
            Failed = true;
            Status = why;
            Debug.LogWarning("[StageReady] Neural voices off: " + why);
        }

        /// <summary>Creates an engine for a model folder (IntPtr.Zero on failure). Thread-safe to call off the main thread.</summary>
        public static IntPtr CreateEngine(string dir, int threads)
        {
            var strings = new List<IntPtr>();
            IntPtr S(string s) { var p = Marshal.StringToCoTaskMemUTF8(s ?? ""); strings.Add(p); return p; }
            try
            {
                var cfg = new TtsConfig();
                cfg.model.numThreads = threads;
                cfg.model.debug = 0;
                cfg.model.provider = S("cpu");
                cfg.maxNumSentences = 2;
                cfg.silenceScale = 0.2f;
                cfg.ruleFsts = S(""); cfg.ruleFars = S("");
                // every string field must point at something (empty = unused)
                IntPtr e = S("");
                cfg.model.vits = new Vits { model = e, lexicon = e, tokens = e, dataDir = e, dictDir = e, noiseScale = 0.667f, noiseScaleW = 0.8f, lengthScale = 1f };
                cfg.model.matcha = new Matcha { acousticModel = e, vocoder = e, lexicon = e, tokens = e, dataDir = e, dictDir = e, noiseScale = 0.667f, lengthScale = 1f };
                cfg.model.kokoro = new Kokoro { model = e, voices = e, tokens = e, dataDir = e, dictDir = e, lexicon = e, lang = e, lengthScale = 1f };
                cfg.model.kitten = new Kitten { model = e, voices = e, tokens = e, dataDir = e, lengthScale = 1f };
                cfg.model.zipvoice = new ZipVoice { tokens = e, encoder = e, decoder = e, vocoder = e, dataDir = e, lexicon = e, featScale = 0.1f, tShift = 0.5f, targetRms = 0.1f, guidanceScale = 1f };
                cfg.model.pocket = new Pocket { lmFlow = e, lmMain = e, encoder = e, decoder = e, textConditioner = e, vocabJson = e, tokenScoresJson = e, cacheCapacity = 0 };
                cfg.model.supertonic = new Supertonic { durationPredictor = e, textEncoder = e, vectorEstimator = e, vocoder = e, ttsJson = e, unicodeIndexer = e, voiceStyle = e };

                string name = Path.GetFileName(dir);
                if (name.StartsWith("kokoro"))
                {
                    string model = File.Exists(Path.Combine(dir, "model.int8.onnx")) ? "model.int8.onnx" : "model.onnx";
                    string lex = File.Exists(Path.Combine(dir, "lexicon-us-en.txt")) ? Path.Combine(dir, "lexicon-us-en.txt") : "";
                    cfg.model.kokoro = new Kokoro
                    {
                        model = S(Path.Combine(dir, model)), voices = S(Path.Combine(dir, "voices.bin")), tokens = S(Path.Combine(dir, "tokens.txt")),
                        dataDir = S(Path.Combine(dir, "espeak-ng-data")), lengthScale = 1f, dictDir = e, lexicon = S(lex), lang = e,
                    };
                }
                else
                {
                    string onnx = Directory.GetFiles(dir, "*.onnx").First();
                    cfg.model.vits = new Vits
                    {
                        model = S(onnx), lexicon = e, tokens = S(Path.Combine(dir, "tokens.txt")), dataDir = S(Path.Combine(dir, "espeak-ng-data")),
                        noiseScale = 0.667f, noiseScaleW = 0.8f, lengthScale = 1f, dictDir = e,
                    };
                }
                return SherpaOnnxCreateOfflineTts(ref cfg);
            }
            finally { foreach (var p in strings) Marshal.FreeCoTaskMem(p); }
        }

        /// <summary>voices.txt in the model folder: "F 3" / "M 16" lines (speaker ids by gender).</summary>
        static void LoadVoiceList(string dir)
        {
            s_Female.Clear(); s_Male.Clear();
            string f = Path.Combine(dir, "stage-ready-voices.txt");
            if (File.Exists(f))
            {
                foreach (var line in File.ReadAllLines(f))
                {
                    var p = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (p.Length >= 2 && int.TryParse(p[1], out int id)) (p[0].StartsWith("F") ? s_Female : s_Male).Add(id);
                }
            }
            else if (ModelName.StartsWith("kokoro-multi-lang") || ModelName.StartsWith("kokoro-int8-multi-lang-v1_0"))
            {
                // kokoro v1.0: af_heart, af_bella, af_nicole, af_sarah, af_nova, bf_emma, af_jessica, bf_isabella, af_river, bf_alice
                s_Female.AddRange(new[] { 3, 2, 6, 9, 7, 21, 4, 22, 8, 20 });
                // am_michael, am_adam, bm_george, am_eric, am_liam, bm_lewis, am_onyx, bm_daniel, am_puck, bm_fable
                s_Male.AddRange(new[] { 16, 11, 26, 13, 15, 27, 17, 24, 18, 25 });
            }
            else if (ModelName.StartsWith("kokoro"))
            {
                s_Female.AddRange(new[] { 1, 2, 3, 7, 8, 0, 4 });
                s_Male.AddRange(new[] { 6, 5, 9, 10 });
            }
            if (s_Female.Count == 0) s_Female.Add(0);
            if (s_Male.Count == 0) s_Male.Add(s_Female[0]);
        }

        /// <summary>A different voice for each new person (cycles through the female / male voices).</summary>
        public static int NextVoice(bool female)
        {
            if (female) return s_Female[s_NextF++ % s_Female.Count];
            return s_Male[s_NextM++ % s_Male.Count];
        }

        public static void ResetVoices() { s_NextF = 0; s_NextM = 0; }

        // ------------------------------------------------------------------ speech
        public static int EngineSampleRate(IntPtr tts) => tts == IntPtr.Zero ? 0 : SherpaOnnxOfflineTtsSampleRate(tts);
        public static int EngineSpeakers(IntPtr tts) => tts == IntPtr.Zero ? 0 : SherpaOnnxOfflineTtsNumSpeakers(tts);

        /// <summary>Speech from a given engine (editor tools).</summary>
        public static float[] GenerateWith(IntPtr tts, string text, int sid, float speed)
        {
            if (tts == IntPtr.Zero) return null;
            IntPtr p = SherpaOnnxOfflineTtsGenerate(tts, System.Text.Encoding.UTF8.GetBytes(text + "\0"), sid, speed);
            if (p == IntPtr.Zero) return null;
            try
            {
                var a = Marshal.PtrToStructure<Audio>(p);
                var samples = new float[Math.Max(0, a.n)];
                if (a.n > 0) Marshal.Copy(a.samples, samples, 0, a.n);
                return samples;
            }
            finally { SherpaOnnxDestroyOfflineTtsGeneratedAudio(p); }
        }

        static float[] Generate(string text, int sid, float speed)
        {
            if (s_Tts == IntPtr.Zero || string.IsNullOrWhiteSpace(text)) return null;
            byte[] utf8 = System.Text.Encoding.UTF8.GetBytes(text + "\0");
            lock (s_Lock)
            {
                var t0 = DateTime.UtcNow;
                IntPtr p = SherpaOnnxOfflineTtsGenerate(s_Tts, utf8, sid, speed);
                if (p == IntPtr.Zero) return null;
                try
                {
                    var a = Marshal.PtrToStructure<Audio>(p);
                    if (a.n <= 0 || a.samples == IntPtr.Zero) return null;
                    var samples = new float[a.n];
                    Marshal.Copy(a.samples, samples, 0, a.n);
                    double secs = a.n / (double)Mathf.Max(1, a.sampleRate);
                    LastRtf = (float)((DateTime.UtcNow - t0).TotalSeconds / Math.Max(0.1, secs));
                    return samples;
                }
                finally { SherpaOnnxDestroyOfflineTtsGeneratedAudio(p); }
            }
        }

        /// <summary>Generates speech on a background thread.</summary>
        public static Task<float[]> Synthesize(string text, int sid, float speed = 1f)
        {
            if (!Ready) return Task.FromResult<float[]>(null);
            return Task.Run(() => Generate(text, sid, speed));
        }

        public static AudioClip ToClip(float[] samples, string name = "Voice")
        {
            if (samples == null || samples.Length == 0) return null;
            var clip = AudioClip.Create(name, samples.Length, 1, SampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        // ------------------------------------------------------------------ headset: unpack the model from the APK once
#if UNITY_ANDROID && !UNITY_EDITOR
        static IEnumerator UnpackFromApk()
        {
            string src = Application.streamingAssetsPath + "/Voices";
            string dst = Path.Combine(Application.persistentDataPath, "Voices");
            string manifestUrl = src + "/manifest.txt";
            var req = UnityWebRequest.Get(manifestUrl);
            yield return req.SendWebRequest();
            if (req.result != UnityWebRequest.Result.Success) { Fail("no voices in this build"); yield break; }
            string manifest = req.downloadHandler.text;
            string stamp = Path.Combine(dst, "manifest.txt");
            if (File.Exists(stamp) && File.ReadAllText(stamp) == manifest) yield break;   // already unpacked
            try { if (Directory.Exists(dst)) Directory.Delete(dst, true); } catch { }      // an older voice pack
            var files = manifest.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("#")).ToList();
            Status = "unpacking voices (first run)";
            int i = 0;
            foreach (var rel in files)
            {
                string outPath = Path.Combine(dst, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(outPath));
                var r = new UnityWebRequest(src + "/" + rel, UnityWebRequest.kHttpVerbGET) { downloadHandler = new DownloadHandlerFile(outPath) };
                yield return r.SendWebRequest();
                if (r.result != UnityWebRequest.Result.Success) { Fail("unpack failed: " + rel + " " + r.error); yield break; }
                if (++i % 25 == 0) Status = $"unpacking voices {i}/{files.Count}";
            }
            File.WriteAllText(stamp, manifest);
            Debug.Log($"[StageReady] Unpacked {files.Count} voice files");
        }
#endif
    }
}
