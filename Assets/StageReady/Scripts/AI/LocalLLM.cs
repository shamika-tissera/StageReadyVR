using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Networking;

namespace StageReady.AI
{
    /// <summary>
    /// Talks to the Ollama server chosen in <see cref="OllamaSettings"/>: this PC, another machine on the network,
    /// or a proxy that needs an API key. Used by the audience (Conference Hall) and the board (Board Room).
    /// </summary>
    public static class LocalLLM
    {
        public static string Url => OllamaSettings.Url;
        public static string Model => OllamaSettings.Model;

        [Serializable] public class Msg { public string role; public string content; }
        [Serializable] class Opts { public float temperature = 0.7f; public float top_p = 0.9f; public int num_predict = 90; }
        [Serializable] class Req { public string model; public Msg[] messages; public bool stream; public Opts options; public string keep_alive = "30m"; }
        // same, asking thinking models (qwen3, deepseek-r1, ...) to answer straight away
        [Serializable] class ReqNoThink { public string model; public Msg[] messages; public bool stream; public Opts options; public string keep_alive = "30m"; public bool think; }
        [Serializable] class Resp { public Msg message; public string error; }
        [Serializable] class TagModel { public string name; public string model; }
        [Serializable] class Tags { public TagModel[] models; }

        /// <summary>Result of a connection check.</summary>
        public class Status
        {
            public bool reachable, hasModel, authFailed;
            public string[] models = Array.Empty<string>();
            /// <summary>What went wrong, in plain words; null when the server is up and has the model.</summary>
            public string error;
            public int ms;

            public bool Ok => reachable && hasModel;

            public string Summary() => Ok
                ? $"Connected in {ms} ms · {models.Length} model{(models.Length == 1 ? "" : "s")} on the server · {Model} ready"
                : error ?? "Not connected";
        }

        /// <summary>The last connection check (null before the first).</summary>
        public static Status LastStatus { get; private set; }
        /// <summary>The last chat error (null when the last chat worked).</summary>
        public static string LastError { get; private set; }

        static bool s_ServerRejectsThink;

        public static Msg M(string role, string content) => new Msg { role = role, content = content };

        static void Prepare(UnityWebRequest www)
        {
            if (!string.IsNullOrEmpty(OllamaSettings.ApiKey))
                www.SetRequestHeader("Authorization", "Bearer " + OllamaSettings.ApiKey);
        }

        /// <summary>Sends a chat request; calls done(null) on any error (the caller then uses the question bank).</summary>
        public static IEnumerator Chat(Msg[] messages, Action<string> done, float temperature = 0.7f, int maxTokens = 90, int timeoutSeconds = 45)
        {
            if (!OllamaSettings.Enabled) { LastError = "AI is switched off"; done(null); yield break; }
            var opts = new Opts { temperature = temperature, num_predict = maxTokens };
            for (int attempt = 0; attempt < 2; attempt++)
            {
                bool noThink = !s_ServerRejectsThink;
                string json = noThink
                    ? JsonUtility.ToJson(new ReqNoThink { model = Model, messages = messages, stream = false, options = opts, think = false })
                    : JsonUtility.ToJson(new Req { model = Model, messages = messages, stream = false, options = opts });
                using (var www = new UnityWebRequest(Url + "/api/chat", "POST"))
                {
                    www.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
                    www.downloadHandler = new DownloadHandlerBuffer();
                    www.SetRequestHeader("Content-Type", "application/json");
                    Prepare(www);
                    www.timeout = timeoutSeconds;
                    yield return www.SendWebRequest();
                    string body = www.downloadHandler?.text ?? "";
                    if (www.result != UnityWebRequest.Result.Success)
                    {
                        // an Ollama or model that doesn't know "think": ask again without it, and remember
                        if (noThink && www.responseCode == 400 && body.IndexOf("think", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            s_ServerRejectsThink = true;
                            continue;
                        }
                        LastError = Describe(www, body);
                        Debug.LogWarning("[StageReady AI] Ollama request failed: " + LastError);
                        done(null);
                        yield break;
                    }
                    Resp r = null;
                    try { r = JsonUtility.FromJson<Resp>(body); } catch { }
                    if (r != null && !string.IsNullOrEmpty(r.error)) { LastError = r.error; done(null); yield break; }
                    LastError = null;
                    done(StripThinking(r?.message?.content));
                    yield break;
                }
            }
            done(null);
        }

        /// <summary>Removes a model's &lt;think&gt;...&lt;/think&gt; notes (and an unfinished one) from its answer.</summary>
        public static string StripThinking(string s)
        {
            if (s == null) return null;
            s = Regex.Replace(s, @"<think>[\s\S]*?</think>", "", RegexOptions.IgnoreCase);
            int open = s.IndexOf("<think>", StringComparison.OrdinalIgnoreCase);
            if (open >= 0) s = s.Substring(0, open);
            return s.Trim();
        }

        /// <summary>Checks the server: reachable, which models it has, and whether it has the chosen one.</summary>
        public static IEnumerator Check(Action<Status> done, int timeoutSeconds = 6)
        {
            var st = new Status();
            if (!OllamaSettings.Enabled) { st.error = "AI is switched off (using the built-in questions)"; LastStatus = st; done(st); yield break; }
            float t0 = Time.realtimeSinceStartup;
            using (var www = UnityWebRequest.Get(Url + "/api/tags"))
            {
                Prepare(www);
                www.timeout = timeoutSeconds;
                yield return www.SendWebRequest();
                st.ms = Mathf.RoundToInt((Time.realtimeSinceStartup - t0) * 1000f);
                string body = www.downloadHandler?.text ?? "";
                if (www.result == UnityWebRequest.Result.Success)
                {
                    Tags tags = null;
                    try { tags = JsonUtility.FromJson<Tags>(body); } catch { }
                    if (tags?.models == null)
                        st.error = "Something answered at that address, but it isn't Ollama (check the address and port)";
                    else
                    {
                        st.reachable = true;
                        var names = new List<string>();
                        foreach (var m in tags.models) if (m != null && !string.IsNullOrEmpty(m.name ?? m.model)) names.Add(m.name ?? m.model);
                        st.models = names.ToArray();
                        st.hasModel = HasModel(st.models, Model);
                        if (!st.hasModel)
                            st.error = st.models.Length == 0
                                ? $"Connected, but the server has no models yet. On the server run: ollama pull {Model}"
                                : $"Connected, but the server doesn't have {Model}. Pick one of its models, or on the server run: ollama pull {Model}";
                    }
                }
                else
                {
                    st.authFailed = www.responseCode == 401 || www.responseCode == 403;
                    st.error = Describe(www, body);
                }
            }
            LastStatus = st;
            done(st);
        }

        /// <summary>Kept for older callers: (server answers, server has the model).</summary>
        public static IEnumerator Ping(Action<bool, bool> done)
        {
            Status st = null;
            yield return Check(s => st = s, 4);
            done(st.reachable, st.hasModel);
        }

        /// <summary>
        /// Gets a room ready: checks the server (starts Ollama when it's on this Windows PC and not running) and loads
        /// the model. done(true) when questions can come from the AI; otherwise the room uses the question bank.
        /// </summary>
        public static IEnumerator Connect(Action<string> status, Action<bool> done)
        {
            if (!OllamaSettings.Enabled) { done(false); yield break; }
            status?.Invoke($"Connecting to the AI ({OllamaSettings.HostAndPort})...");
            Status st = null;
            yield return Check(s => st = s);
            if (!st.reachable && OllamaSettings.IsThisMachine && TryStartServer())
            {
                status?.Invoke("Starting Ollama...");
                for (int i = 0; i < 20 && !st.reachable; i++)
                {
                    yield return new WaitForSeconds(1f);
                    yield return Check(s => st = s, 3);
                }
            }
            bool ok = st.Ok;
            if (ok)
            {
                status?.Invoke($"Loading {Model} on {OllamaSettings.HostAndPort}...");
                string reply = null;
                yield return Chat(new[] { M("user", "Reply with OK.") }, r => reply = r, 0f, 3, 120);
                ok = reply != null;
            }
            if (!ok)
                Debug.LogWarning($"[StageReady AI] {OllamaSettings.Describe()} not available ({st.error ?? LastError}): using the built-in question bank.");
            done(ok);
        }

        /// <summary>True when the model list has the model ("llama3.2" matches "llama3.2:latest").</summary>
        public static bool HasModel(string[] models, string model)
        {
            if (models == null || string.IsNullOrWhiteSpace(model)) return false;
            string want = model.Trim().ToLowerInvariant();
            if (!want.Contains(":")) want += ":latest";
            foreach (var m in models)
            {
                if (string.IsNullOrEmpty(m)) continue;
                string n = m.Trim().ToLowerInvariant();
                if (!n.Contains(":")) n += ":latest";
                if (n == want) return true;
            }
            return false;
        }

        static string Describe(UnityWebRequest www, string body)
        {
            long code = www.responseCode;
            string detail = body;
            try { var r = JsonUtility.FromJson<Resp>(body); if (r != null && !string.IsNullOrEmpty(r.error)) detail = r.error; } catch { }
            if (detail != null && detail.Length > 160) detail = detail.Substring(0, 160) + "...";
            if (code == 401 || code == 403) return $"The server refused the request ({code}): check the API key";
            if (code == 404 && detail != null && detail.IndexOf("model", StringComparison.OrdinalIgnoreCase) >= 0)
                return $"The server doesn't have {Model} ({detail})";
            if (code > 0) return $"The server answered {code}: {detail}";
            string e = www.error ?? "";
            if (e.IndexOf("resolve", StringComparison.OrdinalIgnoreCase) >= 0) return $"Can't find a server called {OllamaSettings.HostAndPort} (check the address)";
            if (e.IndexOf("Insecure", StringComparison.OrdinalIgnoreCase) >= 0) return "This build doesn't allow http:// connections (rebuild the app)";
            if (e.IndexOf("timeout", StringComparison.OrdinalIgnoreCase) >= 0 || e.IndexOf("timed out", StringComparison.OrdinalIgnoreCase) >= 0)
                return $"No answer from {OllamaSettings.HostAndPort} in time";
            if (e.IndexOf("connect", StringComparison.OrdinalIgnoreCase) >= 0)
                return $"Can't reach {OllamaSettings.HostAndPort}: is Ollama running there, listening on the network (OLLAMA_HOST=0.0.0.0) and the port open?";
            return e.Length > 0 ? e : "Unknown network error";
        }

        /// <summary>Starts "ollama serve" in the background when the server is this Windows PC and isn't running.</summary>
        public static bool TryStartServer()
        {
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            if (!OllamaSettings.IsThisMachine) return false;
            try
            {
                string exe = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Ollama", "ollama.exe");
                if (!System.IO.File.Exists(exe)) return false;
                var psi = new System.Diagnostics.ProcessStartInfo(exe, "serve")
                {
                    UseShellExecute = false, CreateNoWindow = true, WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden
                };
                System.Diagnostics.Process.Start(psi);
                return true;
            }
            catch (Exception e) { Debug.LogWarning("[StageReady AI] Could not start Ollama: " + e.Message); }
#endif
            return false;
        }
    }
}
