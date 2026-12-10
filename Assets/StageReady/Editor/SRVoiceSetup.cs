// Stage Ready - downloads the neural text-to-speech engine (sherpa-onnx) and voice models onto this PC.
// Runs in the background; progress in StageReady.voice-setup.txt.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace StageReady.EditorTools
{
    public static class SRVoiceSetup
    {
        const string Ver = "v1.13.7";
        static string Project => Directory.GetParent(Application.dataPath).FullName;
        static string Root => Path.Combine(Project, "ThirdParty", "sherpa");
        static string Downloads => Path.Combine(Project, "ThirdParty", "downloads");
        static string LogFile => Path.Combine(Project, "StageReady.voice-setup.txt");
        static readonly StringBuilder s_Log = new StringBuilder();
        static Task s_Task;

        static readonly (string url, bool extract)[] Files =
        {
            ($"https://github.com/k2-fsa/sherpa-onnx/releases/download/{Ver}/sherpa-onnx-{Ver}-win-x64-shared-MD-Release.tar.bz2", true),
            ($"https://github.com/k2-fsa/sherpa-onnx/releases/download/{Ver}/sherpa-onnx-{Ver}-android.tar.bz2", true),
            ("https://github.com/k2-fsa/sherpa-onnx/releases/download/tts-models/kokoro-int8-multi-lang-v1_1.tar.bz2", true),
            ("https://github.com/k2-fsa/sherpa-onnx/releases/download/tts-models/kokoro-multi-lang-v1_0.tar.bz2", true),
            ("https://github.com/k2-fsa/sherpa-onnx/releases/download/tts-models/kokoro-int8-multi-lang-v1_0.tar.bz2", true),
            ("https://github.com/k2-fsa/sherpa-onnx/releases/download/tts-models/kokoro-int8-en-v0_19.tar.bz2", true),
            ("https://github.com/k2-fsa/sherpa-onnx/releases/download/tts-models/vits-piper-en_US-libritts_r-medium.tar.bz2", true),
            ($"https://raw.githubusercontent.com/k2-fsa/sherpa-onnx/{Ver}/sherpa-onnx/c-api/c-api.h", false),
            ($"https://raw.githubusercontent.com/k2-fsa/sherpa-onnx/{Ver}/scripts/dotnet/OfflineTts.cs", false),
            ($"https://raw.githubusercontent.com/k2-fsa/sherpa-onnx/{Ver}/scripts/dotnet/OfflineTtsConfig.cs", false),
            ($"https://raw.githubusercontent.com/k2-fsa/sherpa-onnx/{Ver}/scripts/dotnet/OfflineTtsModelConfig.cs", false),
            ($"https://raw.githubusercontent.com/k2-fsa/sherpa-onnx/{Ver}/scripts/dotnet/OfflineTtsKokoroModelConfig.cs", false),
            ($"https://raw.githubusercontent.com/k2-fsa/sherpa-onnx/{Ver}/scripts/dotnet/OfflineTtsVitsModelConfig.cs", false),
            ($"https://raw.githubusercontent.com/k2-fsa/sherpa-onnx/{Ver}/scripts/dotnet/OfflineTtsGeneratedAudio.cs", false),
        };

        static void Log(string s)
        {
            lock (s_Log)
            {
                s_Log.AppendLine($"{DateTime.Now:HH:mm:ss} {s}");
                try { File.WriteAllText(LogFile, s_Log.ToString()); } catch { }
            }
        }

        public static string StartDownload()
        {
            if (s_Task != null && !s_Task.IsCompleted) return "already running";
            s_Log.Clear();
            Directory.CreateDirectory(Root);
            Directory.CreateDirectory(Downloads);
            string root = Root, dl = Downloads;
            s_Task = Task.Run(async () =>
            {
                using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(20) })
                {
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("StageReady/1.0");
                    foreach (var (url, extract) in Files)
                    {
                        string name = url.Substring(url.LastIndexOf('/') + 1);
                        string dst = Path.Combine(dl, name);
                        try
                        {
                            if (!File.Exists(dst) || new FileInfo(dst).Length == 0)
                            {
                                Log("downloading " + name);
                                using (var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead))
                                {
                                    if (!resp.IsSuccessStatusCode) { Log($"  FAILED {(int)resp.StatusCode} {url}"); continue; }
                                    long total = resp.Content.Headers.ContentLength ?? -1, got = 0, next = 0;
                                    using (var src = await resp.Content.ReadAsStreamAsync())
                                    using (var f = File.Create(dst + ".part"))
                                    {
                                        var buf = new byte[1 << 16];
                                        int n;
                                        while ((n = await src.ReadAsync(buf, 0, buf.Length)) > 0)
                                        {
                                            await f.WriteAsync(buf, 0, n);
                                            got += n;
                                            if (got >= next) { next = got + 20_000_000; Log($"  {name}: {got / 1048576} MB of {(total > 0 ? (total / 1048576).ToString() : "?")} MB"); }
                                        }
                                    }
                                    if (File.Exists(dst)) File.Delete(dst);
                                    File.Move(dst + ".part", dst);
                                }
                                Log($"  done {name} ({new FileInfo(dst).Length / 1048576f:0.0} MB)");
                            }
                            if (extract)
                            {
                                Log("extracting " + name);
                                var psi = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "tar.exe"), $"-xjf \"{dst}\" -C \"{root}\"")
                                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
                                using (var p = System.Diagnostics.Process.Start(psi))
                                {
                                    string err = p.StandardError.ReadToEnd();
                                    p.WaitForExit();
                                    Log($"  tar exit {p.ExitCode} {err.Trim()}");
                                }
                            }
                            else File.Copy(dst, Path.Combine(root, name), true);
                        }
                        catch (Exception e) { Log($"  ERROR {name}: {e.GetType().Name} {e.Message}"); }
                    }
                }
                Log("ALL DONE");
                Log("Tree:\n" + Tree(root, 3));
            });
            return "download started (see StageReady.voice-setup.txt)";
        }

        static string Tree(string dir, int depth)
        {
            var sb = new StringBuilder();
            void Walk(string d, int lvl)
            {
                foreach (var f in Directory.GetFiles(d).Take(40)) sb.AppendLine(new string(' ', lvl * 2) + Path.GetFileName(f) + $" ({new FileInfo(f).Length / 1024} KB)");
                if (Directory.GetFiles(d).Length > 40) sb.AppendLine(new string(' ', lvl * 2) + $"... {Directory.GetFiles(d).Length} files");
                if (lvl >= depth) return;
                foreach (var s in Directory.GetDirectories(d)) { sb.AppendLine(new string(' ', lvl * 2) + Path.GetFileName(s) + "/"); Walk(s, lvl + 1); }
            }
            Walk(dir, 0);
            return sb.ToString();
        }

        public static string Status() => File.Exists(LogFile) ? File.ReadAllText(LogFile) : "not started";

        /// <summary>
        /// Puts the engine where Unity can use it: the Windows DLLs (editor / Link) and the Android libraries (headset),
        /// and packs one voice model into StreamingAssets/Voices for the headset (with a manifest of its files).
        /// </summary>
        public static string Install(string questModel)
        {
            var sb = new StringBuilder();
            string win = Path.Combine(Root, $"sherpa-onnx-{Ver}-win-x64-shared-MD-Release", "lib");
            string android = Path.Combine(Root, "jniLibs", "arm64-v8a");
            string pluginsWin = Path.Combine(Application.dataPath, "Plugins", "x86_64");
            string pluginsAndroid = Path.Combine(Application.dataPath, "Plugins", "Android", "libs", "arm64-v8a");
            Directory.CreateDirectory(pluginsWin);
            Directory.CreateDirectory(pluginsAndroid);
            foreach (var f in new[] { "sherpa-onnx-c-api.dll", "onnxruntime.dll", "onnxruntime_providers_shared.dll" })
            {
                string dst = Path.Combine(pluginsWin, f);
                if (!File.Exists(dst)) File.Copy(Path.Combine(win, f), dst);
                sb.AppendLine("win: " + f);
            }
            foreach (var f in new[] { "libsherpa-onnx-c-api.so", "libonnxruntime.so" })
            {
                File.Copy(Path.Combine(android, f), Path.Combine(pluginsAndroid, f), true);
                sb.AppendLine("android: " + f);
            }

            // headset voice model
            string voices = Path.Combine(Application.dataPath, "StreamingAssets", "Voices");
            if (Directory.Exists(voices)) Directory.Delete(voices, true);
            string src = Path.Combine(Root, questModel);
            if (!Directory.Exists(src)) return sb.AppendLine("MISSING model " + src).ToString();
            string dstDir = Path.Combine(voices, questModel);
            var manifest = new List<string>();
            foreach (var file in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
            {
                string rel = file.Substring(src.Length + 1).Replace('\\', '/');
                string n = Path.GetFileName(rel);
                // English only on the headset: skip the Chinese dictionaries, lexicons and number rules
                if (rel.StartsWith("dict/") || n.EndsWith(".fst") || n == "lexicon-zh.txt" || n == "lexicon-gb-en.txt" || n == "README.md" || n == "LICENSE" || n == "MODEL_CARD") continue;
                if (n == "model.onnx" && File.Exists(Path.Combine(src, "model.int8.onnx"))) continue;
                string dst = Path.Combine(dstDir, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                File.Copy(file, dst, true);
                manifest.Add(questModel + "/" + rel);
            }
            File.WriteAllText(Path.Combine(voices, "manifest.txt"), "# " + DateTime.Now.ToString("s") + "\n" + string.Join("\n", manifest));
            long bytes = manifest.Sum(m => new FileInfo(Path.Combine(voices, m)).Length);
            sb.AppendLine($"headset voices: {questModel}, {manifest.Count} files, {bytes / 1048576f:0} MB");
            UnityEditor.AssetDatabase.Refresh();

            // plugin import settings
            foreach (var f in new[] { "sherpa-onnx-c-api.dll", "onnxruntime.dll", "onnxruntime_providers_shared.dll" })
            {
                var imp = UnityEditor.AssetImporter.GetAtPath("Assets/Plugins/x86_64/" + f) as UnityEditor.PluginImporter;
                if (!imp) continue;
                imp.SetCompatibleWithAnyPlatform(false);
                imp.SetCompatibleWithEditor(true);
                imp.SetEditorData("CPU", "x86_64");
                imp.SetEditorData("OS", "Windows");
                imp.SetCompatibleWithPlatform(UnityEditor.BuildTarget.StandaloneWindows64, true);
                imp.SetCompatibleWithPlatform(UnityEditor.BuildTarget.Android, false);
                imp.SaveAndReimport();
            }
            foreach (var f in new[] { "libsherpa-onnx-c-api.so", "libonnxruntime.so" })
            {
                var imp = UnityEditor.AssetImporter.GetAtPath("Assets/Plugins/Android/libs/arm64-v8a/" + f) as UnityEditor.PluginImporter;
                if (!imp) continue;
                imp.SetCompatibleWithAnyPlatform(false);
                imp.SetCompatibleWithEditor(false);
                imp.SetCompatibleWithPlatform(UnityEditor.BuildTarget.Android, true);
                imp.SetPlatformData(UnityEditor.BuildTarget.Android, "CPU", "ARM64");
                imp.SaveAndReimport();
            }
            return sb.ToString();
        }

        public static string InstallKokoroInt8() => Install("kokoro-int8-multi-lang-v1_0");
        public static string InstallPiper() => Install("vits-piper-en_US-libritts_r-medium");

        /// <summary>
        /// The Piper LibriTTS model has 904 speakers with no gender labels: synthesise a phrase with each, estimate the
        /// voice pitch, and write stage-ready-voices.txt (12 clear female and 12 clear male voices) next to the model.
        /// Runs in the background; progress in StageReady.voice-setup.txt.
        /// </summary>
        public static string ClassifyPiperVoices()
        {
            string dir = Path.Combine(Root, "vits-piper-en_US-libritts_r-medium");
            if (!Directory.Exists(dir)) return "no piper model";
            s_Log.Clear();
            s_Task = Task.Run(() =>
            {
                var tts = StageReady.AI.SRNeuralVoice.CreateEngine(dir, 6);
                if (tts == IntPtr.Zero) { Log("could not load piper"); return; }
                int sr = StageReady.AI.SRNeuralVoice.EngineSampleRate(tts), n = StageReady.AI.SRNeuralVoice.EngineSpeakers(tts);
                Log($"piper: {n} speakers, {sr} Hz");
                var f = new List<(int id, float f0, float voiced)>();
                var m = new List<(int id, float f0, float voiced)>();
                const string phrase = "Thanks for the talk. How would that work for a small team like ours?";
                for (int id = 0; id < n; id += 3)
                {
                    var s = StageReady.AI.SRNeuralVoice.GenerateWith(tts, phrase, id, 1f);
                    if (s == null || s.Length < sr) continue;
                    var (f0, voiced) = Pitch(s, sr);
                    if (f0 <= 0) continue;
                    if (f0 > 170f && f0 < 260f) f.Add((id, f0, voiced));
                    else if (f0 > 85f && f0 < 140f) m.Add((id, f0, voiced));
                    if (id % 90 == 0) Log($"  {id}/{n}: {f.Count} female, {m.Count} male");
                }
                // the most consistently voiced (clean recordings) first, then spread across the pitch range
                List<int> Pick(List<(int id, float f0, float voiced)> l) => l.OrderByDescending(x => x.voiced).Take(30).OrderBy(x => x.f0)
                    .Where((x, i) => i % 2 == 0).Take(12).Select(x => x.id).ToList();
                var lines = Pick(f).Select(id => "F " + id).Concat(Pick(m).Select(id => "M " + id)).ToList();
                File.WriteAllLines(Path.Combine(dir, "stage-ready-voices.txt"), lines);
                Log($"wrote {lines.Count} voices: " + string.Join(", ", lines));
                Log("ALL DONE");
            });
            return "classifying (see StageReady.voice-setup.txt)";
        }

        /// <summary>Median pitch (Hz) of the voiced frames, and the share of frames that are voiced.</summary>
        static (float, float) Pitch(float[] x0, int sr0)
        {
            // half the sample rate is plenty for voice pitch and four times cheaper
            var x = new float[x0.Length / 2];
            for (int i = 0; i < x.Length; i++) x[i] = 0.5f * (x0[2 * i] + x0[2 * i + 1]);
            int sr = sr0 / 2;
            int frame = sr / 25, hop = sr / 50;
            int minLag = sr / 320, maxLag = sr / 70;
            var f0s = new List<float>(); int frames = 0;
            for (int start = 0; start + frame + maxLag < x.Length; start += hop)
            {
                frames++;
                double e = 0; for (int i = 0; i < frame; i++) e += x[start + i] * x[start + i];
                if (e / frame < 1e-4) continue;
                double best = 0; int bestLag = 0;
                for (int lag = minLag; lag <= maxLag; lag++)
                {
                    double c = 0, e2 = 0;
                    for (int i = 0; i < frame; i++) { c += x[start + i] * x[start + i + lag]; e2 += x[start + i + lag] * x[start + i + lag]; }
                    double r = c / Math.Sqrt(e * e2 + 1e-12);
                    if (r > best) { best = r; bestLag = lag; }
                }
                if (best > 0.6 && bestLag > 0) f0s.Add(sr / (float)bestLag);
            }
            if (f0s.Count < 10) return (0f, 0f);
            f0s.Sort();
            return (f0s[f0s.Count / 2], f0s.Count / (float)Math.Max(1, frames));
        }
    }
}
