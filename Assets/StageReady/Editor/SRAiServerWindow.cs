// Stage Ready > AI Server (Ollama): the Ollama server the audience and the board use.
// Save builds the details into the app (Resources/StageReadyAIServer.asset); "Save & send to headset" also writes them to a
// connected Quest (USB) at once. On the headset they can be changed in the main menu (AI SERVER).
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;
using StageReady.AI;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace StageReady.EditorTools
{
    public class SRAiServerWindow : EditorWindow
    {
        public const string AssetPath = "Assets/StageReady/Resources/" + OllamaServerDefaults.ResourceName + ".asset";

        string m_Url = "", m_Model = "", m_Key = "";
        bool m_Enabled = true, m_ShowKey, m_Busy;
        string m_Result = "";
        MessageType m_ResultType = MessageType.None;
        string[] m_Models = new string[0];
        Vector2 m_Scroll;

        [MenuItem("Stage Ready/AI Server (Ollama)...", priority = 20)]
        public static void Open()
        {
            var w = GetWindow<SRAiServerWindow>(false, "AI Server (Ollama)");
            w.minSize = new Vector2(480, 440);
            w.LoadFromAsset();
        }

        static string Project => Directory.GetParent(Application.dataPath).FullName;

        public static OllamaServerDefaults LoadOrCreateAsset()
        {
            var a = AssetDatabase.LoadAssetAtPath<OllamaServerDefaults>(AssetPath);
            if (a) return a;
            Directory.CreateDirectory(Path.Combine(Project, Path.GetDirectoryName(AssetPath)));
            a = CreateInstance<OllamaServerDefaults>();
            AssetDatabase.CreateAsset(a, AssetPath);
            AssetDatabase.SaveAssets();
            return a;
        }

        void OnEnable() => LoadFromAsset();

        void LoadFromAsset()
        {
            var a = LoadOrCreateAsset();
            m_Url = a.serverUrl;
            m_Model = a.model;
            m_Key = a.apiKey;
            m_Enabled = a.enabled;
        }

        void OnGUI()
        {
            m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);
            EditorGUILayout.HelpBox("The audience (Conference Hall) and the board (Board Room) get their questions from this Ollama server, " +
                                    "on the PC and on the headset. When it can't be reached they use the built-in question bank.", MessageType.Info);
            EditorGUILayout.Space(4);
            m_Url = EditorGUILayout.TextField(new GUIContent("Server address", "e.g. 192.168.1.50, myserver:11434 or https://ollama.example.com"), m_Url);
            EditorGUILayout.LabelField(" ", "uses  " + OllamaSettings.NormalizeUrl(m_Url), EditorStyles.miniLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                m_Model = EditorGUILayout.TextField(new GUIContent("Model", "Exactly as in 'ollama list' on the server"), m_Model);
                if (m_Models.Length > 0)
                {
                    int i = Array.FindIndex(m_Models, x => LocalLLM.HasModel(new[] { x }, m_Model));
                    int j = EditorGUILayout.Popup(i, m_Models, GUILayout.Width(170));
                    if (j != i && j >= 0) m_Model = m_Models[j];
                }
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                var label = new GUIContent("API key (optional)", "Only for a server behind a proxy that needs one; sent as 'Authorization: Bearer <key>'");
                m_Key = m_ShowKey ? EditorGUILayout.TextField(label, m_Key) : EditorGUILayout.PasswordField(label, m_Key);
                m_ShowKey = GUILayout.Toggle(m_ShowKey, "show", GUILayout.Width(48));
            }
            m_Enabled = EditorGUILayout.Toggle(new GUIContent("Use the AI", "Off: the built-in question bank only"), m_Enabled);

            EditorGUILayout.Space(6);
            using (new EditorGUI.DisabledScope(m_Busy))
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(m_Busy ? "Testing..." : "Test connection", GUILayout.Height(26))) _ = TestAsync();
                if (GUILayout.Button("Save", GUILayout.Height(26))) { Save(); Show("Saved. Built into the next build, and used in Play mode on this PC.", MessageType.Info); }
                if (GUILayout.Button("Save & send to headset", GUILayout.Height(26)))
                {
                    Save();
                    string r = SRAiServerTools.SendToHeadset(OllamaSettings.NormalizeUrl(m_Url), m_Model, m_Key, m_Enabled);
                    Show("Saved. " + r, r.StartsWith("Sent") ? MessageType.Info : MessageType.Warning);
                }
            }
            if (m_Result.Length > 0) EditorGUILayout.HelpBox(m_Result, m_ResultType);

            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("On the Ollama server", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "• Listen on the network, not just itself: set OLLAMA_HOST=0.0.0.0 and restart Ollama.\n" +
                "• Allow TCP port 11434 through the server's firewall.\n" +
                "• Get the model: ollama pull <model>   (small, fast models such as qwen2.5:3b or llama3.2 suit live questions).\n" +
                "• The headset must reach the server: same Wi-Fi/network, or a public address.\n\n" +
                "Save builds these details into the next build. \"Save & send to headset\" writes them to a Quest connected by USB right away. " +
                "On the headset they can also be changed in the main menu: AI SERVER.", MessageType.None);
            EditorGUILayout.EndScrollView();
        }

        void Show(string s, MessageType t) { m_Result = s; m_ResultType = t; Repaint(); }

        void Save()
        {
            var a = LoadOrCreateAsset();
            Undo.RecordObject(a, "AI server");
            a.serverUrl = OllamaSettings.NormalizeUrl(m_Url);
            a.model = string.IsNullOrWhiteSpace(m_Model) ? OllamaSettings.DefaultModel : m_Model.Trim();
            a.apiKey = (m_Key ?? "").Trim();
            a.enabled = m_Enabled;
            m_Url = a.serverUrl;
            EditorUtility.SetDirty(a);
            AssetDatabase.SaveAssets();
            // settings saved earlier from the app's own AI SERVER screen in Play mode would override these on this PC
            try { if (File.Exists(OllamaSettings.FilePath)) File.Delete(OllamaSettings.FilePath); } catch { }
            OllamaSettings.Load(true);
        }

        async Task TestAsync()
        {
            m_Busy = true;
            Show($"Connecting to {OllamaSettings.NormalizeUrl(m_Url)}...", MessageType.None);
            var r = await SRAiServerTools.CheckAsync(m_Url, m_Model, m_Key, true);
            m_Models = r.models;
            m_Busy = false;
            Show(r.message, r.ok ? MessageType.Info : MessageType.Error);
        }
    }

    /// <summary>Checks and headset helpers for the AI server (also callable from the Stage Ready bridge).</summary>
    public static class SRAiServerTools
    {
        const string Pkg = "com.stageready.app";
        static string DeviceFile => $"/sdcard/Android/data/{Pkg}/files/{OllamaSettings.FileName}";

        [Serializable] class TagModel { public string name; public string model; }
        [Serializable] class Tags { public TagModel[] models; }
        [Serializable] class Msg { public string role; public string content; }
        [Serializable] class Opts { public float temperature = 0.2f; public int num_predict = 24; }
        [Serializable] class ChatReq { public string model; public Msg[] messages; public bool stream; public Opts options = new Opts(); public bool think; }
        [Serializable] class ChatReqPlain { public string model; public Msg[] messages; public bool stream; public Opts options = new Opts(); }
        [Serializable] class ChatResp { public Msg message; public string error; }
        [Serializable] class Saved { public string serverUrl; public string model; public string apiKey; public bool enabled = true; }

        /// <summary>Lists the server's models and (chat = true) asks the model for a short reply.</summary>
        public static async Task<(bool ok, string message, string[] models)> CheckAsync(string url, string model, string key, bool chat)
        {
            url = OllamaSettings.NormalizeUrl(url);
            var none = new string[0];
            using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(chat ? 180 : 8) })
            {
                if (!string.IsNullOrWhiteSpace(key)) http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key.Trim());
                var sw = Stopwatch.StartNew();
                HttpResponseMessage resp;
                string body;
                try
                {
                    using (var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(8)))
                    {
                        resp = await http.GetAsync(url + "/api/tags", cts.Token);
                        body = await resp.Content.ReadAsStringAsync();
                    }
                }
                catch (OperationCanceledException) { return (false, $"No answer from {url} within 8 s. Is the address right, and is the server on the network?", none); }
                catch (HttpRequestException e) { return (false, $"Can't reach {url}: {(e.InnerException ?? e).Message}\nIs Ollama running there, listening on the network (OLLAMA_HOST=0.0.0.0) and is port 11434 open?", none); }
                catch (Exception e) { return (false, $"Can't reach {url}: {e.Message}", none); }
                int ms = (int)sw.ElapsedMilliseconds;
                int code = (int)resp.StatusCode;
                if (code == 401 || code == 403) return (false, $"{url} refused the request ({code}): check the API key.", none);
                if (!resp.IsSuccessStatusCode) return (false, $"{url} answered {code}: {Trunc(body)}", none);
                Tags tags = null;
                try { tags = JsonUtility.FromJson<Tags>(body); } catch { }
                if (tags?.models == null) return (false, $"Something answered at {url}, but it isn't Ollama (check the address and port).", none);
                var names = tags.models.Where(m => m != null).Select(m => m.name ?? m.model).Where(n => !string.IsNullOrEmpty(n)).ToArray();
                var sb = new StringBuilder($"Connected to {url} in {ms} ms. Models on the server: {(names.Length == 0 ? "none" : string.Join(", ", names))}.");
                if (!LocalLLM.HasModel(names, model))
                    return (false, sb + $"\n{model} isn't on the server: pick one of its models, or on the server run: ollama pull {model}", names);
                if (!chat) return (true, sb.ToString(), names);

                // a real question to the model (the first one also loads it, which can take a while)
                var msgs = new[] { new Msg { role = "user", content = "In one short sentence, ask a presenter a question about their budget." } };
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    string json = attempt == 0
                        ? JsonUtility.ToJson(new ChatReq { model = model, messages = msgs, stream = false, think = false })
                        : JsonUtility.ToJson(new ChatReqPlain { model = model, messages = msgs, stream = false });
                    sw.Restart();
                    try
                    {
                        var r = await http.PostAsync(url + "/api/chat", new StringContent(json, Encoding.UTF8, "application/json"));
                        string rb = await r.Content.ReadAsStringAsync();
                        if (attempt == 0 && (int)r.StatusCode == 400 && rb.IndexOf("think", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        if (!r.IsSuccessStatusCode) return (false, sb + $"\nThe model didn't answer ({(int)r.StatusCode}): {Trunc(rb)}", names);
                        var cr = JsonUtility.FromJson<ChatResp>(rb);
                        string text = LocalLLM.StripThinking(cr?.message?.content) ?? "";
                        sb.Append($"\n{model} answered in {sw.ElapsedMilliseconds / 1000f:0.0} s: \"{Trunc(text, 160)}\"");
                        return (true, sb.ToString(), names);
                    }
                    catch (Exception e) { return (false, sb + $"\nThe model didn't answer: {(e.InnerException ?? e).Message}", names); }
                }
                return (false, sb.ToString(), names);
            }
        }

        static string Trunc(string s, int max = 200) => string.IsNullOrEmpty(s) ? "" : s.Length <= max ? s : s.Substring(0, max) + "...";

        /// <summary>Writes the settings to the app on a connected Quest (USB), where they win over the built-in ones.</summary>
        public static string SendToHeadset(string url, string model, string key, bool enabled)
        {
            if (!SRBuildSafe.HeadsetReady(out var state)) return "Not sent: no headset connected by USB (or USB debugging not allowed).";
            string tmp = Path.Combine(Path.GetTempPath(), OllamaSettings.FileName);
            File.WriteAllText(tmp, JsonUtility.ToJson(new Saved { serverUrl = url, model = model, apiKey = key ?? "", enabled = enabled }, true));
            SRBuildSafe.QuickAdb($"shell mkdir -p /sdcard/Android/data/{Pkg}/files");
            string push = SRBuildSafe.QuickAdb($"push \"{tmp}\" {DeviceFile}", 20000);
            try { File.Delete(tmp); } catch { }
            string check = SRBuildSafe.QuickAdb($"shell cat {DeviceFile}");
            return check.Contains(url)
                ? $"Sent to the headset ({model} on {url}). Restart Stage Ready on the headset, or open AI SERVER, to use it."
                : "Could not write the settings on the headset: " + push;
        }

        // ------------------------------------------------------------------ bridge calls
        /// <summary>What the app would use here (built-in asset, settings saved on this PC) and a live check with a test question.</summary>
        public static string AiServerCheck()
        {
            var sb = new StringBuilder();
            var a = AssetDatabase.LoadAssetAtPath<OllamaServerDefaults>(SRAiServerWindow.AssetPath);
            sb.AppendLine(a ? $"built in: {a.serverUrl}  model {a.model}  key {(string.IsNullOrEmpty(a.apiKey) ? "none" : "set")}  enabled {a.enabled}" : "built in: (no asset yet: defaults)");
            sb.AppendLine(File.Exists(OllamaSettings.FilePath) ? "saved on this PC: " + File.ReadAllText(OllamaSettings.FilePath).Replace("\n", " ") : "saved on this PC: none");
            OllamaSettings.Load(true);
            sb.AppendLine($"in use: {OllamaSettings.Url}  model {OllamaSettings.Model}  ({OllamaSettings.Source})");
            string url = OllamaSettings.Url, model = OllamaSettings.Model, key = OllamaSettings.ApiKey;
            var r = Task.Run(() => CheckAsync(url, model, key, true)).Result;
            sb.AppendLine((r.ok ? "OK: " : "NOT OK: ") + r.message);
            return sb.ToString();
        }

        /// <summary>Lets the Android build connect to an http:// server, use the network, and open the Quest keyboard.</summary>
        public static string AiAndroidSettings()
        {
            var sb = new StringBuilder();
            sb.Append($"insecure http: {PlayerSettings.insecureHttpOption}");
            PlayerSettings.insecureHttpOption = InsecureHttpOption.AlwaysAllowed;
            sb.AppendLine($" -> {PlayerSettings.insecureHttpOption}");
            sb.Append($"internet permission forced: {PlayerSettings.Android.forceInternetPermission}");
            PlayerSettings.Android.forceInternetPermission = true;
            sb.AppendLine($" -> {PlayerSettings.Android.forceInternetPermission}");
            var cfg = OVRProjectConfig.CachedProjectConfig;
            if (cfg)
            {
                sb.Append($"Quest system keyboard: {cfg.requiresSystemKeyboard}");
                cfg.requiresSystemKeyboard = true;
                OVRProjectConfig.CommitProjectConfig(cfg);
                sb.AppendLine($" -> {OVRProjectConfig.CachedProjectConfig.requiresSystemKeyboard}");
            }
            else sb.AppendLine("OVRProjectConfig not found");
            AssetDatabase.SaveAssets();
            return sb.ToString();
        }

        /// <summary>The settings file on the connected headset (if any).</summary>
        public static string AiHeadsetSettings()
        {
            if (!SRBuildSafe.HeadsetReady(out var state)) return "no headset\n" + state;
            return "headset " + DeviceFile + ":\n" + SRBuildSafe.QuickAdb($"shell cat {DeviceFile}") +
                   "\nreverse ports: " + SRBuildSafe.QuickAdb("reverse --list");
        }

        /// <summary>
        /// Test only: the headset reaches this PC's own Ollama over the USB cable (adb reverse), so headset runs can be
        /// tested without a network server. Undo with AiTestHeadsetUndo.
        /// </summary>
        public static string AiTestHeadsetViaUsb()
        {
            if (!SRBuildSafe.HeadsetReady(out var state)) return "no headset\n" + state;
            string rev = SRBuildSafe.QuickAdb($"reverse tcp:{OllamaSettings.DefaultPort} tcp:{OllamaSettings.DefaultPort}");
            OllamaSettings.Load(true);
            return "adb reverse: " + rev + "\n" + SendToHeadset("http://127.0.0.1:" + OllamaSettings.DefaultPort, OllamaSettings.Model, "", true);
        }

        /// <summary>Removes the test settings and the USB port forward from the headset.</summary>
        public static string AiTestHeadsetUndo()
        {
            if (!SRBuildSafe.HeadsetReady(out var state)) return "no headset\n" + state;
            return "rm: " + SRBuildSafe.QuickAdb($"shell rm -f {DeviceFile}") + "\nreverse: " + SRBuildSafe.QuickAdb($"reverse --remove tcp:{OllamaSettings.DefaultPort}") +
                   "\nnow: " + SRBuildSafe.QuickAdb($"shell ls {DeviceFile}");
        }

        /// <summary>Bigger log buffer on the headset (system services flood the default 256 KB), then the walk-through again.</summary>
        public static string AiHeadsetRelaunchTest()
        {
            if (!SRBuildSafe.HeadsetReady(out var state)) return "no headset\n" + state;
            return "log buffer: " + SRBuildSafe.QuickAdb("logcat -G 16M") + "\n" + SRHeadset.RunAutoTestHallBoard();
        }

        /// <summary>Diagnostics on the connected headset: app files, test flag, focus, raw log tail.</summary>
        public static string AiHeadsetProbe()
        {
            if (!SRBuildSafe.HeadsetReady(out var state)) return "no headset\n" + state;
            string dir = $"/sdcard/Android/data/{Pkg}/files";
            var sb = new StringBuilder();
            sb.AppendLine("pid: " + SRBuildSafe.QuickAdb($"shell pidof {Pkg}"));
            sb.AppendLine("files: " + SRBuildSafe.QuickAdb($"shell ls -l {dir}"));
            sb.AppendLine("autotest.txt: " + SRBuildSafe.QuickAdb($"shell cat {dir}/autotest.txt"));
            sb.AppendLine("ai-server.json: " + SRBuildSafe.QuickAdb($"shell cat {dir}/{OllamaSettings.FileName}"));
            sb.AppendLine("focus: " + SRBuildSafe.QuickAdb("shell dumpsys window | grep -E \"mCurrentFocus|mFocusedApp\"", 15000));
            sb.AppendLine("logcat buffers: " + SRBuildSafe.QuickAdb("logcat -g", 15000));
            string all = SRBuildSafe.QuickAdb("logcat -d -t 3000 -v time", 30000);
            var lines = all.Split('\n');
            sb.AppendLine($"log lines: {lines.Length}");
            var mine = lines.Where(l => l.Contains("Unity") || l.Contains("StageReady") || l.Contains("AutoTest")).ToList();
            sb.AppendLine($"unity lines: {mine.Count}");
            foreach (var l in mine.Skip(Math.Max(0, mine.Count - 120))) sb.AppendLine("  " + l.TrimEnd());
            if (mine.Count == 0) foreach (var l in lines.Skip(Math.Max(0, lines.Length - 30))) sb.AppendLine("  raw " + l.TrimEnd());
            File.WriteAllText(Path.Combine(Project, "StageReady.headset-probe.txt"), sb.ToString());
            return sb.ToString();
        }

        /// <summary>The built app's manifest: plain-http (cleartext) traffic, internet permission, Quest keyboard.</summary>
        public static string BuiltManifestAi()
        {
            var sb = new StringBuilder();
            foreach (var dir in new[] { Path.Combine(Project, "Library", "Bee", "Android") })
            {
                if (!Directory.Exists(dir)) continue;
                foreach (var f in Directory.GetFiles(dir, "AndroidManifest.xml", SearchOption.AllDirectories))
                {
                    if (f.Contains("intermediates") && !f.Contains("merged_manifest")) continue;
                    var lines = File.ReadAllLines(f).Where(l => l.Contains("usesCleartextTraffic") || l.Contains("INTERNET") || l.Contains("overlay_keyboard") || l.Contains("networkSecurityConfig"));
                    sb.AppendLine($"{f.Substring(Project.Length)}  ({File.GetLastWriteTime(f):HH:mm})");
                    foreach (var l in lines) sb.AppendLine("    " + l.Trim());
                }
            }
            return sb.ToString();
        }

        static string Project => Directory.GetParent(Application.dataPath).FullName;
    }
}
