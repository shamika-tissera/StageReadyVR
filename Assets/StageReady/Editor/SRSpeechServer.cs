// Stage Ready - checks the Whisper speech server (OpenAI-style /v1/audio/transcriptions) from Unity.
// SpeechCheck sends a 2.4 s test clip (a man saying "We got two minutes and thirty seconds left", CC0 from Freesound)
// with the same address, model and token the app uses, and shows what came back.
using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using StageReady.AI;
using UnityEditor;
using UnityEngine;

namespace StageReady.EditorTools
{
    public static class SRSpeechServer
    {
        const string TestClip = "StageReady/Editor/SpeechTest/speech-test.wav";
        const string Expected = "We got two minutes and thirty seconds left.";

        [MenuItem("Stage Ready/AI Server: Test Speech Recognition", priority = 95)]
        static void Menu() => UnityEngine.Debug.Log(SpeechCheck());

        public static string SpeechCheck()
        {
            OllamaSettings.Load(true);
            string endpoint = OllamaSettings.SpeechEndpoint, model = OllamaSettings.SpeechModel, key = OllamaSettings.SpeechApiKey;
            string head = $"speech on server: {(OllamaSettings.SpeechOnServer ? "ON" : "off")}\nendpoint: {endpoint}\nmodel: {model}\ntoken: {(string.IsNullOrEmpty(key) ? "none" : $"set ({key.Length} characters)")}\n";
            string path = Path.Combine(Application.dataPath, TestClip);
            if (!File.Exists(path)) return head + "test clip missing: " + path;
            try
            {
                using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(90) })
                using (var form = new MultipartFormDataContent())
                {
                    var file = new ByteArrayContent(File.ReadAllBytes(path));
                    file.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
                    form.Add(file, "file", "speech.wav");
                    form.Add(new StringContent(model), "model");
                    form.Add(new StringContent("en"), "language");
                    form.Add(new StringContent("json"), "response_format");
                    form.Add(new StringContent("0"), "temperature");
                    var req = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = form };
                    if (!string.IsNullOrEmpty(key)) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
                    var sw = Stopwatch.StartNew();
                    var resp = http.SendAsync(req).Result;
                    string body = resp.Content.ReadAsStringAsync().Result;
                    if (body.Length > 600) body = body.Substring(0, 600) + "...";
                    return head + $"HTTP {(int)resp.StatusCode} {resp.StatusCode} in {sw.Elapsed.TotalSeconds:0.00}s\nreply: {body}\nexpected words: {Expected}";
                }
            }
            catch (Exception e)
            {
                var inner = e is AggregateException a && a.InnerException != null ? a.InnerException : e;
                return head + "FAILED: " + inner.GetType().Name + ": " + inner.Message + (inner.InnerException != null ? " / " + inner.InnerException.Message : "");
            }
        }
    }
}
