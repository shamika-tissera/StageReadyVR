// Stage Ready - installs the local AI used by the board room (everything runs on this PC):
//   1. whisper.unity package (speech to text, MIT) + Whisper base.en model  -> Packages/com.whisper.unity, StreamingAssets/Whisper
//   2. Ollama (local model runner) + qwen2.5:3b language model
// Progress is written to "<project>/StageReady.ai-setup.txt". Files land in the project only at the end,
// so Unity does not reload scripts in the middle of the downloads.
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace StageReady.EditorTools
{
    public static class SRAISetup
    {
        public const string Model = "qwen2.5:3b";
        const string Ollama = "http://127.0.0.1:11434";
        const string WhisperZip = "https://codeload.github.com/Macoron/whisper.unity/zip/refs/heads/master";
        const string WhisperModel = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-base.en.bin";
        const string OllamaSetupUrl = "https://ollama.com/download/OllamaSetup.exe";

        static string Project => Directory.GetParent(Application.dataPath).FullName;
        static string s_LogPath;
        static readonly StringBuilder s_Log = new StringBuilder();
        static volatile bool s_Running, s_Done;

        static void L(string m)
        {
            lock (s_Log)
            {
                s_Log.AppendLine($"{DateTime.Now:HH:mm:ss} {m}");
                try { File.WriteAllText(s_LogPath, s_Log.ToString()); } catch { }
            }
        }

        [MenuItem("Stage Ready/AI: Install local AI (Ollama + Whisper)", priority = 90)]
        static void Menu() => UnityEngine.Debug.Log(InstallAll());

        [MenuItem("Stage Ready/AI: Status", priority = 91)]
        static void MenuStatus() => UnityEngine.Debug.Log(Status());

        public static string InstallAll()
        {
            if (s_Running) return "AI setup is already running (see StageReady.ai-setup.txt).";
            PlayerSettings.insecureHttpOption = InsecureHttpOption.AlwaysAllowed; // the app talks to Ollama on http://127.0.0.1
            AssetDatabase.SaveAssets();
            s_LogPath = Path.Combine(Project, "StageReady.ai-setup.txt");
            s_Log.Clear();
            s_Running = true; s_Done = false;
            string project = Project;
            string temp = Path.Combine(Path.GetTempPath(), "StageReadyAI");
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            Directory.CreateDirectory(temp);
            EditorApplication.update -= Poll;
            EditorApplication.update += Poll;
            Task.Run(async () =>
            {
                try { await Run(project, temp, local); L("ALL DONE"); }
                catch (Exception e) { L("FAILED: " + e); }
                finally { s_Running = false; s_Done = true; }
            });
            return "AI setup started; progress in StageReady.ai-setup.txt";
        }

        static void Poll()
        {
            if (!s_Done) return;
            s_Done = false;
            EditorApplication.update -= Poll;
            AssetDatabase.Refresh();
            UnityEditor.PackageManager.Client.Resolve();
        }

        static async Task Run(string project, string temp, string local)
        {
            using (var http = new HttpClient { Timeout = System.Threading.Timeout.InfiniteTimeSpan })
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("StageReady/1.0");

                // ---- 1. downloads for speech recognition (kept in temp until the end)
                string pkgDest = Path.Combine(project, "Packages", "com.whisper.unity");
                string zip = Path.Combine(temp, "whisper.unity.zip");
                if (!Directory.Exists(pkgDest)) await Download(http, WhisperZip, zip, "whisper.unity package");
                string modelDest = Path.Combine(project, "Assets", "StreamingAssets", "Whisper", "ggml-base.en.bin");
                string modelTmp = Path.Combine(temp, "ggml-base.en.bin");
                if (!File.Exists(modelDest)) await Download(http, WhisperModel, modelTmp, "Whisper base.en model");

                // ---- 2. Ollama
                string exe = Path.Combine(local, "Programs", "Ollama", "ollama.exe");
                if (!await Up())
                {
                    if (!File.Exists(exe))
                    {
                        string setup = Path.Combine(temp, "OllamaSetup.exe");
                        await Download(http, OllamaSetupUrl, setup, "Ollama installer");
                        L("Installing Ollama (silent)...");
                        using (var p = Process.Start(new ProcessStartInfo(setup, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-") { UseShellExecute = false }))
                            p.WaitForExit(20 * 60 * 1000);
                        L(File.Exists(exe) ? "Ollama installed: " + exe : "Ollama installer finished but ollama.exe was not found at " + exe);
                        try { File.Delete(setup); } catch { }
                    }
                    for (int i = 0; i < 15 && !await Up(); i++) await Task.Delay(1000); // the installer usually starts it
                    if (!await Up() && File.Exists(exe))
                    {
                        L("Starting the Ollama server...");
                        Process.Start(new ProcessStartInfo(exe, "serve") { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden });
                        for (int i = 0; i < 30 && !await Up(); i++) await Task.Delay(1000);
                    }
                }
                if (!await Up()) throw new Exception("Ollama server is not reachable on " + Ollama);
                L("Ollama is running.");

                // ---- 3. language model
                L($"Pulling {Model} (about 1.9 GB)...");
                var req = new HttpRequestMessage(HttpMethod.Post, Ollama + "/api/pull")
                {
                    Content = new StringContent("{\"model\":\"" + Model + "\",\"stream\":true}", Encoding.UTF8, "application/json")
                };
                using (var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead))
                using (var reader = new StreamReader(await resp.Content.ReadAsStreamAsync()))
                {
                    int lastPct = -10; string lastStatus = "";
                    string line;
                    while ((line = await reader.ReadLineAsync()) != null)
                    {
                        string status = Field(line, "status");
                        if (line.Contains("\"error\"")) throw new Exception("Ollama pull: " + line);
                        long total = Num(line, "total"), done = Num(line, "completed");
                        if (total > 0 && done > 0)
                        {
                            int pct = (int)(done * 100 / total);
                            if (pct >= lastPct + 10) { lastPct = pct; L($"  {Model}: {pct}% of {total / 1048576} MB"); }
                        }
                        else if (status != lastStatus) { lastStatus = status; L("  " + status); }
                    }
                }

                // ---- 4. quick test
                var chat = new StringContent("{\"model\":\"" + Model + "\",\"stream\":false,\"messages\":[{\"role\":\"user\",\"content\":\"You are a CFO on a board. Ask one short question about a plan to open a cafe in an office lobby.\"}]}", Encoding.UTF8, "application/json");
                var sw = Stopwatch.StartNew();
                var r = await http.PostAsync(Ollama + "/api/chat", chat);
                string body = await r.Content.ReadAsStringAsync();
                L($"Test question ({sw.Elapsed.TotalSeconds:0.0}s, includes loading the model): {Field(body, "content")}");

                // ---- 5. move speech files into the project (Unity imports them after this)
                if (File.Exists(modelTmp))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(modelDest));
                    if (File.Exists(modelDest)) File.Delete(modelDest);
                    File.Move(modelTmp, modelDest);
                    L("Whisper model -> Assets/StreamingAssets/Whisper/ggml-base.en.bin");
                }
                if (File.Exists(zip) && !Directory.Exists(pkgDest))
                {
                    const string prefix = "whisper.unity-master/Packages/com.whisper.unity/";
                    int n = 0;
                    using (var z = ZipFile.OpenRead(zip))
                        foreach (var e in z.Entries)
                        {
                            string full = e.FullName.Replace('\\', '/');
                            if (!full.StartsWith(prefix) || string.IsNullOrEmpty(e.Name)) continue;
                            string target = Path.Combine(pkgDest, full.Substring(prefix.Length));
                            Directory.CreateDirectory(Path.GetDirectoryName(target));
                            e.ExtractToFile(target, true);
                            n++;
                        }
                    File.Delete(zip);
                    L($"whisper.unity package -> Packages/com.whisper.unity ({n} files)");
                }
            }
        }

        static async Task<bool> Up()
        {
            try { using (var h = new HttpClient { Timeout = TimeSpan.FromSeconds(3) }) return (await h.GetAsync(Ollama + "/api/version")).IsSuccessStatusCode; }
            catch { return false; }
        }

        static async Task Download(HttpClient http, string url, string dest, string label)
        {
            L($"Downloading {label}...");
            using (var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead))
            {
                resp.EnsureSuccessStatusCode();
                long total = resp.Content.Headers.ContentLength ?? -1;
                using (var src = await resp.Content.ReadAsStreamAsync())
                using (var dst = File.Create(dest + ".part"))
                {
                    var buf = new byte[1 << 20];
                    long done = 0; int lastPct = -10, n;
                    while ((n = await src.ReadAsync(buf, 0, buf.Length)) > 0)
                    {
                        await dst.WriteAsync(buf, 0, n);
                        done += n;
                        int pct = total > 0 ? (int)(done * 100 / total) : 0;
                        if (total > 0 && pct >= lastPct + 20) { lastPct = pct; L($"  {label}: {pct}% ({done / 1048576} MB)"); }
                    }
                }
            }
            if (File.Exists(dest)) File.Delete(dest);
            File.Move(dest + ".part", dest);
            L($"  {label}: done ({new FileInfo(dest).Length / 1048576} MB)");
        }

        static string Field(string json, string key)
        {
            int i = json.IndexOf("\"" + key + "\":\"", StringComparison.Ordinal);
            if (i < 0) return "";
            i += key.Length + 4;
            var sb = new StringBuilder();
            for (; i < json.Length && json[i] != '"'; i++)
            {
                if (json[i] == '\\' && i + 1 < json.Length) { i++; sb.Append(json[i] == 'n' ? ' ' : json[i]); }
                else sb.Append(json[i]);
            }
            return sb.ToString();
        }

        static long Num(string json, string key)
        {
            int i = json.IndexOf("\"" + key + "\":", StringComparison.Ordinal);
            if (i < 0) return 0;
            i += key.Length + 3;
            int j = i;
            while (j < json.Length && char.IsDigit(json[j])) j++;
            return long.TryParse(json.Substring(i, j - i), out long v) ? v : 0;
        }

        /// <summary>Reports what is installed (bridge entry point).</summary>
        public static string Status()
        {
            var sb = new StringBuilder();
            sb.AppendLine("whisper.unity package: " + Directory.Exists(Path.Combine(Project, "Packages", "com.whisper.unity")));
            sb.AppendLine("Whisper model: " + File.Exists(Path.Combine(Application.streamingAssetsPath, "Whisper", "ggml-base.en.bin")));
            sb.AppendLine("WhisperManager type: " + (Type.GetType("Whisper.WhisperManager, com.whisper.unity") != null));
            try
            {
                using (var h = new HttpClient { Timeout = TimeSpan.FromSeconds(4) })
                {
                    string tags = h.GetStringAsync(Ollama + "/api/tags").Result;
                    sb.AppendLine("Ollama: running; model " + Model + " present: " + tags.Contains(Model.Split(':')[0]));
                }
            }
            catch { sb.AppendLine("Ollama: not reachable"); }
            sb.AppendLine("Microphones: " + string.Join(", ", Microphone.devices));
            sb.AppendLine("Insecure HTTP: " + PlayerSettings.insecureHttpOption);
            if (File.Exists(Path.Combine(Project, "StageReady.ai-setup.txt"))) sb.AppendLine("--- setup log ---\n" + File.ReadAllText(Path.Combine(Project, "StageReady.ai-setup.txt")));
            return sb.ToString();
        }

        /// <summary>Lists the Windows voices the board members can use.</summary>
        public static string Voices()
        {
            var t = StageReady.AI.WindowsTTS.ListVoices();
            t.Wait(20000);
            var sb = new StringBuilder("Voices:\n");
            foreach (var v in t.Result) sb.AppendLine($"  {v.name} ({(v.female ? "female" : "male")})");
            return sb.ToString();
        }

        /// <summary>Speaks a test sentence to a WAV and reports its length (bridge test for text to speech).</summary>
        public static string TestVoice()
        {
            var t = StageReady.AI.WindowsTTS.Synthesize("What will this cost us in the first year?", null, 0);
            t.Wait(30000);
            var clip = StageReady.AI.WindowsTTS.LoadWav(t.Result);
            return clip ? $"TTS ok: {clip.length:0.0}s at {clip.frequency} Hz" : "TTS failed";
        }

        // ---- play-mode self-test helpers (bridge entry points)
        public static string PlayTestTestPitch1() => StageReady.AI.BoardroomQA.DebugSay(
            "Good morning everyone. I'm proposing that we open a coffee bar in our office lobby. It would cost about eighty thousand dollars to fit out, " +
            "and we expect around four hundred customers a day from our building and the two towers next door. We would hire an outside operator to run it.");
        public static string PlayTestTestPitch2() => StageReady.AI.BoardroomQA.DebugSay(
            "We think it pays for itself in about eighteen months, and it should also help us attract and keep staff, because people really want better coffee at work.");
        public static string PlayTestTestAnswerVague() => StageReady.AI.BoardroomQA.DebugSay("I think it should be fine. We will look into that later.");
        public static string PlayTestTestAnswerGood() => StageReady.AI.BoardroomQA.DebugSay(
            "Good question. The operator pays us twelve percent of revenue, so our risk is the fit-out cost only, and we already have three quotes.");
        public static string PlayTestTestAnyQuestions() => StageReady.AI.BoardroomQA.DebugSay("That's the proposal. Are there any questions?");
        public static string PlayTestTestPress() => StageReady.AI.BoardroomQA.DebugPress();
        public static string PlayTestExitPlay() { EditorApplication.isPlaying = false; return "Exiting play mode"; }
        public static string PlayTestTranscript()
        {
            string p = Path.Combine(Project, "StageReady.boardroom-transcript.txt");
            return File.Exists(p) ? File.ReadAllText(p) : "no transcript";
        }

        // ---- play-mode gaze check: renders the presenter's view of the board while heads are animating
        static int s_Shot;
        public static string PlayTestGazeShot()
        {
            s_Shot++;
            return SRScreenshots.Capture(new[]
            {
                new SRScreenshots.View($"Play_Gaze_Board_{s_Shot}", new Vector3(0f, 1.65f, -3.4f), new Vector3(0f, 1.0f, 2f), 75f),
            });
        }
        public static string PlayTestGazeHall()
        {
            s_Shot++;
            return SRScreenshots.Capture(new[]
            {
                new SRScreenshots.View($"Play_Gaze_Hall_{s_Shot}", new Vector3(0f, 2.3f, -1.0f), new Vector3(0f, 1.4f, 10f), 70f),
            });
        }
        public static string OpenBoardRoom() { UnityEditor.SceneManagement.EditorSceneManager.OpenScene(BoardRoomBuilder.ScenePath); return "Board room open"; }
        public static string OpenHall() { UnityEditor.SceneManagement.EditorSceneManager.OpenScene(ConferenceHallBuilder.ScenePath); return "Hall open"; }

        /// <summary>Moves the XR rig (you) to a spot, as if you had teleported there (play-mode test).</summary>
        static string MoveRig(Vector3 pos, float yaw)
        {
            var cam = Camera.main;
            if (!cam) return "no main camera";
            var rig = cam.transform;
            while (rig.parent && !rig.name.Contains("XR Origin")) rig = rig.parent;
            rig.position = pos; rig.rotation = Quaternion.Euler(0, yaw, 0);
            // no headset in the editor: put the camera at a standing person's eye height and stop tracking from resetting it
            foreach (var mb in cam.GetComponents<MonoBehaviour>()) if (mb.GetType().Name.Contains("TrackedPoseDriver")) mb.enabled = false;
            cam.transform.localPosition = new Vector3(0f, 1.65f, 0f);
            cam.transform.localRotation = Quaternion.identity;
            return $"Rig '{rig.name}' moved to {pos}; camera at {cam.transform.position}";
        }
        public static string PlayTestRigToPresenter() => MoveRig(new Vector3(0f, 0f, -3.4f), 0f);
        public static string PlayTestRigToStage() => MoveRig(new Vector3(0f, 1.2f, -1.0f), 0f);

        /// <summary>Play-mode check: is each typist's keyboard sound playing exactly when they are typing?</summary>
        public static string PlayTestTypists()
        {
            var sb = new StringBuilder();
            foreach (var t in Object.FindObjectsByType<StageReady.Typist>(FindObjectsInactive.Exclude))
            {
                bool snd = t.keys && t.keys.isPlaying;
                var finger = t.fingers != null && t.fingers.Length > 0 ? t.fingers[0] : null;
                sb.AppendLine($"{t.name}: typing={t.IsTyping}, sound={snd}, match={(t.IsTyping == snd ? "OK" : "MISMATCH")}, clip={(t.keys && t.keys.clip ? t.keys.clip.name : "none")}, finger0 rot={(finger ? finger.localRotation.eulerAngles.ToString("F1") : "-")}");
            }
            return sb.Length > 0 ? sb.ToString() : "no typists";
        }

        /// <summary>Play-mode check (after physics has settled): every cup, glass and small prop against the surface under it.</summary>
        public static string PlayTestPropGaps()
        {
            var sb = new StringBuilder();
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            int n = 0;
            foreach (var go in scene.GetRootGameObjects())
                foreach (var line in StageReady.EditorTools.SRProps.SettleSmallProps(go.transform, false, 0.004f)) { sb.AppendLine("  " + line); n++; }
            foreach (var rb in Object.FindObjectsByType<Rigidbody>(FindObjectsInactive.Exclude))
                if (rb.GetComponent<MeshRenderer>()) sb.AppendLine($"  {rb.name}: bottom {rb.GetComponent<MeshRenderer>().bounds.min.y:0.000} m, moving {rb.linearVelocity.magnitude:0.000} m/s, sleeping {rb.IsSleeping()}");
            return $"{scene.name}: {n} props off their surface by more than 4 mm\n" + sb;
        }
    }
}
