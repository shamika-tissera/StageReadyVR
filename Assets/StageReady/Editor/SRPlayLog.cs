// Stage Ready - writes every warning/error (and [StageReady] logs) from Play mode to "<project>/StageReady.play-log.txt".
using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace StageReady.EditorTools
{
    [InitializeOnLoad]
    public static class SRPlayLog
    {
        static string PathOut => Path.Combine(Directory.GetParent(Application.dataPath).FullName, "StageReady.play-log.txt");

        static SRPlayLog()
        {
            EditorApplication.playModeStateChanged += s =>
            {
                if (s == PlayModeStateChange.EnteredPlayMode)
                {
                    File.WriteAllText(PathOut, $"Play mode {DateTime.Now:HH:mm:ss}\n");
                    Application.logMessageReceived += OnLog;
                }
                else if (s == PlayModeStateChange.ExitingPlayMode) Application.logMessageReceived -= OnLog;
            };
        }

        static int s_Count;

        static void OnLog(string msg, string stack, LogType type)
        {
            if (type == LogType.Log && !msg.Contains("[StageReady]")) return;
            if (s_Count++ > 400) return;
            try
            {
                File.AppendAllText(PathOut, $"[{type}] {msg}\n" + (type == LogType.Exception || type == LogType.Error ? FirstLines(stack, 4) : ""));
            }
            catch { }
        }

        static string FirstLines(string s, int n)
        {
            var lines = (s ?? "").Split('\n');
            return string.Join("\n", lines, 0, Math.Min(n, lines.Length)) + "\n";
        }
    }
}
