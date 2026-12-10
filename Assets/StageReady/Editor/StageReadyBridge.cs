// Stage Ready - editor bridge.
// Polls the project root about once per second for "StageReady.build-request".
// When found, the file is deleted, each line is run as a command on the main thread,
// and "StageReady.build-result.txt" is written with SUCCESS/FAILED plus the log.
//
// Commands (one per line):
//   ping                          - just answers
//   refresh                       - AssetDatabase.Refresh (picks up new scripts/assets)
//   backup                        - zips Assets/Packages/ProjectSettings next to the project
//   call Namespace.Class.Method   - runs a static method (optionally returning a string)
//
// Compiler messages are also written to "StageReady.compile-log.txt" after every compile.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

namespace StageReady.EditorTools
{
    [InitializeOnLoad]
    public static class StageReadyBridge
    {
        public const string RequestFileName = "StageReady.build-request";
        public const string ResultFileName = "StageReady.build-result.txt";
        public const string CompileLogName = "StageReady.compile-log.txt";
        public const string AliveFileName = "StageReady.bridge-alive.txt";

        static double s_NextPoll;
        static readonly StringBuilder s_CompileLog = new StringBuilder();

        public static string ProjectRoot => Directory.GetParent(Application.dataPath).FullName;

        static StageReadyBridge()
        {
            EditorApplication.update += Poll;
            CompilationPipeline.compilationStarted += _ => s_CompileLog.Clear();
            CompilationPipeline.assemblyCompilationFinished += OnAssemblyCompiled;
            CompilationPipeline.compilationFinished += _ => WriteCompileLog();
            try
            {
                File.WriteAllText(Path.Combine(ProjectRoot, AliveFileName),
                    "Bridge loaded " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\n");
            }
            catch { /* not critical */ }
        }

        static void OnAssemblyCompiled(string assembly, CompilerMessage[] messages)
        {
            foreach (var m in messages)
            {
                if (m.type == CompilerMessageType.Error || m.file.Replace('\\', '/').Contains("Assets/StageReady"))
                    s_CompileLog.AppendLine($"{m.type}: {m.file}({m.line},{m.column}): {m.message}");
            }
        }

        static void WriteCompileLog()
        {
            try
            {
                File.WriteAllText(Path.Combine(ProjectRoot, CompileLogName),
                    "Compile finished " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\n" +
                    (s_CompileLog.Length == 0 ? "No errors or StageReady warnings.\n" : s_CompileLog.ToString()));
            }
            catch { }
        }

        static void Poll()
        {
            if (EditorApplication.timeSinceStartup < s_NextPoll) return;
            s_NextPoll = EditorApplication.timeSinceStartup + 1.0;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            bool playing = EditorApplication.isPlayingOrWillChangePlaymode;
            if (playing && !EditorApplication.isPlaying) return; // entering or leaving play mode

            string requestPath = Path.Combine(ProjectRoot, RequestFileName);
            if (!File.Exists(requestPath)) return;

            string text;
            try { text = File.ReadAllText(requestPath); }
            catch { return; } // file still being written; try again next poll
            // in play mode only the play-mode self-test calls run
            if (playing && !text.Contains("PlayTest") ) return;
            try { File.Delete(requestPath); } catch { return; }

            RunCommands(text);
        }

        /// <summary>Runs bridge commands and writes the result file.</summary>
        public static void RunCommands(string text)
        {
            var log = new StringBuilder();
            bool ok = true;
            Application.LogCallback capture = (msg, stack, type) =>
            {
                if (type == LogType.Log) return;
                log.AppendLine($"[{type}] {msg}");
                if (type == LogType.Exception) log.AppendLine(stack);
            };
            Application.logMessageReceived += capture;
            var started = DateTime.Now;
            try
            {
                foreach (var raw in text.Split('\n'))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    log.AppendLine("> " + line);
                    try
                    {
                        string output = RunOne(line);
                        if (!string.IsNullOrEmpty(output)) log.AppendLine(output);
                    }
                    catch (Exception e)
                    {
                        ok = false;
                        var inner = e is TargetInvocationException && e.InnerException != null ? e.InnerException : e;
                        log.AppendLine("ERROR: " + inner);
                    }
                }
            }
            finally
            {
                Application.logMessageReceived -= capture;
            }

            string header = (ok ? "SUCCESS" : "FAILED") + "  " + started.ToString("yyyy-MM-dd HH:mm:ss") +
                            $"  ({(DateTime.Now - started).TotalSeconds:0.0}s)\n";
            File.WriteAllText(Path.Combine(ProjectRoot, ResultFileName), header + log);
        }

        static string RunOne(string line)
        {
            string[] parts = line.Split(new[] { ' ' }, 2, StringSplitOptions.RemoveEmptyEntries);
            string cmd = parts[0].ToLowerInvariant();
            string arg = parts.Length > 1 ? parts[1].Trim() : "";
            switch (cmd)
            {
                case "ping":
                    return "pong " + Application.unityVersion;
                case "refresh":
                    AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
                    return "Refreshed asset database.";
                case "backup":
                    return StageReadyBackup.MakeBackup();
                case "call":
                    return CallStatic(arg);
                default:
                    throw new ArgumentException("Unknown command: " + cmd);
            }
        }

        static string CallStatic(string fullName)
        {
            int dot = fullName.LastIndexOf('.');
            string typeName = fullName.Substring(0, dot);
            string methodName = fullName.Substring(dot + 1);
            // Builders live in the default editor/runtime assemblies (no asmdef).
            Type type = new[] { "Assembly-CSharp-Editor", "Assembly-CSharp" }
                .Select(asm => Type.GetType(typeName + ", " + asm, false))
                .FirstOrDefault(t => t != null);
            if (type == null) throw new ArgumentException("Type not found: " + typeName);
            MethodInfo method = type.GetMethod(methodName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                null, Type.EmptyTypes, null);
            if (method == null) throw new ArgumentException("Static method not found: " + fullName);
            object result = method.Invoke(null, null);
            return result as string;
        }
    }
}
