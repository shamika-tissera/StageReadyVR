using System;
using System.IO;
using UnityEngine;

namespace StageReady.AI
{
    /// <summary>
    /// Which Ollama server the audience and the board use: one setting for the whole app.
    ///  - Built in: Resources/StageReadyAIServer (set it in Unity with Stage Ready > AI Server (Ollama)).
    ///  - Changed in the app (main menu > AI SERVER): saved as ai-server.json in the app's data folder
    ///    (on the headset /sdcard/Android/data/com.stageready.app/files/ai-server.json), which then wins.
    /// The server can be anywhere the device can reach: this PC, another machine on the network, or a proxy
    /// that needs an API key (sent as "Authorization: Bearer &lt;key&gt;").
    /// </summary>
    public static class OllamaSettings
    {
        public const string DefaultUrl = "http://127.0.0.1:11434";
        public const string DefaultModel = "qwen2.5:3b";
        public const string FileName = "ai-server.json";
        public const int DefaultPort = 11434;
        public const string DefaultSpeechModel = "Systran/faster-whisper-small.en";
        public const string SpeechPath = "/v1/audio/transcriptions";

        [Serializable]
        class Saved
        {
            public string serverUrl;
            public string model;
            public string apiKey;
            public bool enabled = true;
            // speech recognition on the server (written only when saved from Unity; the headset menu keeps them)
            public bool hasSpeech;
            public bool speechOnServer;
            public string speechUrl;
            public string speechModel;
            public string speechApiKey;
        }

        static bool s_Loaded;
        static string s_Url = DefaultUrl, s_Model = DefaultModel, s_Key = "";
        static bool s_Enabled = true;
        static bool s_SpeechOn, s_SpeechFromFile;
        static string s_SpeechUrl = "", s_SpeechModel = DefaultSpeechModel, s_SpeechKey = "";

        /// <summary>What you say is turned into text by a Whisper server (all platforms).</summary>
        public static bool SpeechOnServer { get { Load(); return s_SpeechOn; } }
        public static string SpeechModel { get { Load(); return s_SpeechModel; } }
        /// <summary>The transcription endpoint: the speech URL, or the AI server + /v1/audio/transcriptions.</summary>
        public static string SpeechEndpoint
        {
            get
            {
                Load();
                string u = string.IsNullOrWhiteSpace(s_SpeechUrl) ? Url : s_SpeechUrl.Trim().TrimEnd('/');
                if (!u.Contains("://")) u = "http://" + u;
                if (!u.EndsWith("/transcriptions", StringComparison.OrdinalIgnoreCase) && !u.EndsWith("/inference", StringComparison.OrdinalIgnoreCase))
                    u = u.TrimEnd('/') + SpeechPath;
                return u;
            }
        }
        public static string SpeechApiKey { get { Load(); return string.IsNullOrEmpty(s_SpeechKey) ? s_Key : s_SpeechKey; } }

        /// <summary>Raised after the settings are saved or reset.</summary>
        public static event Action Changed;

        public static string Url { get { Load(); return s_Url; } }
        public static string Model { get { Load(); return s_Model; } }
        public static string ApiKey { get { Load(); return s_Key; } }
        public static bool Enabled { get { Load(); return s_Enabled; } }

        /// <summary>Where the current settings came from: "saved on this device", "built in" or "default".</summary>
        public static string Source { get; private set; } = "default";

        public static string FilePath => Path.Combine(Application.persistentDataPath, FileName);

        /// <summary>Reads the built-in defaults, then the settings saved on this device (if any).</summary>
        public static void Load(bool force = false)
        {
            if (s_Loaded && !force) return;
            s_Loaded = true;
            var d = Resources.Load<OllamaServerDefaults>(OllamaServerDefaults.ResourceName);
            s_Url = d ? d.serverUrl : DefaultUrl;
            s_Model = d ? d.model : DefaultModel;
            s_Key = d ? d.apiKey : "";
            s_Enabled = !d || d.enabled;
            s_SpeechOn = d && d.speechOnServer;
            s_SpeechFromFile = false;
            s_SpeechUrl = d ? d.speechUrl ?? "" : "";
            s_SpeechModel = d && !string.IsNullOrWhiteSpace(d.speechModel) ? d.speechModel.Trim() : DefaultSpeechModel;
            s_SpeechKey = d ? (d.speechApiKey ?? "").Trim() : "";
            Source = d ? "built in" : "default";
            try
            {
                if (File.Exists(FilePath))
                {
                    var s = JsonUtility.FromJson<Saved>(File.ReadAllText(FilePath));
                    if (s != null)
                    {
                        if (!string.IsNullOrWhiteSpace(s.serverUrl)) s_Url = s.serverUrl;
                        if (!string.IsNullOrWhiteSpace(s.model)) s_Model = s.model;
                        s_Key = s.apiKey ?? "";
                        s_Enabled = s.enabled;
                        s_SpeechFromFile = s.hasSpeech;
                        if (s.hasSpeech)
                        {
                            s_SpeechOn = s.speechOnServer;
                            s_SpeechUrl = s.speechUrl ?? "";
                            if (!string.IsNullOrWhiteSpace(s.speechModel)) s_SpeechModel = s.speechModel.Trim();
                            s_SpeechKey = (s.speechApiKey ?? "").Trim();
                        }
                        Source = "saved on this device";
                    }
                }
            }
            catch (Exception e) { Debug.LogWarning("[StageReady AI] Could not read " + FilePath + ": " + e.Message); }
            s_Url = NormalizeUrl(s_Url);
            s_Model = string.IsNullOrWhiteSpace(s_Model) ? DefaultModel : s_Model.Trim();
            s_Key = (s_Key ?? "").Trim();
        }

        /// <summary>Saves the settings on this device (they then win over the built-in ones).</summary>
        public static void Save(string url, string model, string apiKey, bool enabled)
        {
            s_Loaded = true;
            s_Url = NormalizeUrl(url);
            s_Model = string.IsNullOrWhiteSpace(model) ? DefaultModel : model.Trim();
            s_Key = (apiKey ?? "").Trim();
            s_Enabled = enabled;
            try
            {
                File.WriteAllText(FilePath, JsonUtility.ToJson(new Saved
                {
                    serverUrl = s_Url, model = s_Model, apiKey = s_Key, enabled = s_Enabled,
                    hasSpeech = s_SpeechFromFile, speechOnServer = s_SpeechOn, speechUrl = s_SpeechUrl, speechModel = s_SpeechModel, speechApiKey = s_SpeechKey,
                }, true));
                Source = "saved on this device";
            }
            catch (Exception e) { Debug.LogWarning("[StageReady AI] Could not save " + FilePath + ": " + e.Message); }
            Changed?.Invoke();
        }

        /// <summary>Forgets the settings saved on this device and goes back to the built-in ones.</summary>
        public static void ResetToBuiltIn()
        {
            try { if (File.Exists(FilePath)) File.Delete(FilePath); }
            catch (Exception e) { Debug.LogWarning("[StageReady AI] Could not delete " + FilePath + ": " + e.Message); }
            Load(true);
            Changed?.Invoke();
        }

        /// <summary>
        /// Accepts what people type: "192.168.1.50", "myserver:11434", "http://host:11434/", ".../api",
        /// "https://ollama.example.com". A bare host gets http:// and Ollama's port 11434.
        /// </summary>
        public static string NormalizeUrl(string u)
        {
            u = (u ?? "").Trim();
            if (u.Length == 0) return DefaultUrl;
            bool hadScheme = u.Contains("://");
            if (!hadScheme) u = "http://" + u;
            u = u.TrimEnd('/');
            if (u.EndsWith("/api", StringComparison.OrdinalIgnoreCase)) u = u.Substring(0, u.Length - 4).TrimEnd('/');
            try
            {
                var uri = new Uri(u);
                string afterScheme = u.Substring(u.IndexOf("://", StringComparison.Ordinal) + 3);
                string hostPart = afterScheme.Split('/')[0];
                bool typedPort = hostPart.StartsWith("[") ? hostPart.Contains("]:") : hostPart.Contains(":");
                // a bare host or IP over http: Ollama's port (https without a port is a proxy on 443: leave it)
                if (!typedPort && uri.Scheme == Uri.UriSchemeHttp && uri.AbsolutePath.Trim('/').Length == 0)
                    u = $"http://{hostPart}:{DefaultPort}";
            }
            catch { }
            return u;
        }

        public static string HostAndPort
        {
            get
            {
                try { var uri = new Uri(Url); return uri.IsDefaultPort ? uri.Host : uri.Host + ":" + uri.Port; }
                catch { return Url; }
            }
        }

        /// <summary>True when the server is on this same machine (Ollama can then be started for you on Windows).</summary>
        public static bool IsThisMachine
        {
            get
            {
                try
                {
                    string h = new Uri(Url).Host.ToLowerInvariant();
                    return h == "127.0.0.1" || h == "localhost" || h == "::1" || h == "[::1]";
                }
                catch { return false; }
            }
        }

        public static string MaskedKey => string.IsNullOrEmpty(ApiKey) ? "none" : $"set ({ApiKey.Length} characters)";

        /// <summary>One line for menus and logs, e.g. "qwen2.5:3b on 192.168.1.50:11434".</summary>
        public static string Describe() => Enabled ? $"{Model} on {HostAndPort}" : "off (built-in question bank)";
    }
}
