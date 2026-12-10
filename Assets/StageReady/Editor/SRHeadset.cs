using System;
using System.Collections.Generic;
// Stage Ready - headset checks and a clean install, using Unity's adb.
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace StageReady.EditorTools
{
    public static class SRHeadset
    {
        const string Pkg = "com.stageready.app";
        static string Project => Directory.GetParent(Application.dataPath).FullName;

        static string Adb()
        {
            string sdk = EditorPrefs.GetString("AndroidSdkRoot");
            if (string.IsNullOrEmpty(sdk))
                sdk = Path.Combine(EditorApplication.applicationContentsPath, "PlaybackEngines", "AndroidPlayer", "SDK");
            return Path.Combine(sdk, "platform-tools", "adb.exe");
        }

        static string Run(string args, int timeoutMs = 300000)
        {
            var psi = new System.Diagnostics.ProcessStartInfo(Adb(), args) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            using (var p = System.Diagnostics.Process.Start(psi))
            {
                var o = p.StandardOutput.ReadToEndAsync();
                var e = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } }
                return (o.Result + e.Result).Trim();
            }
        }

        /// <summary>What the headset has: packages, VR launch category, focused app, recent Unity errors.</summary>
        public static string Diagnose()
        {
            var sb = new StringBuilder();
            sb.AppendLine("Devices: " + Run("devices -l"));
            sb.AppendLine("Model: " + Run("shell getprop ro.product.model") + "  OS: " + Run("shell getprop ro.build.version.release"));
            sb.AppendLine("Stage Ready packages:\n" + Run("shell pm list packages stageready"));
            string dump = Run("shell dumpsys package " + Pkg);
            sb.AppendLine("versionName/firstInstall/lastUpdate:");
            foreach (var l in dump.Split('\n').Where(l => l.Contains("versionName") || l.Contains("firstInstallTime") || l.Contains("lastUpdateTime")).Take(6)) sb.AppendLine("  " + l.Trim());
            sb.AppendLine("VR category in manifest: " + dump.Contains("com.oculus.intent.category.VR"));
            sb.AppendLine("Launcher activities:");
            foreach (var l in dump.Split('\n').Where(l => l.Contains("UnityPlayer") || l.Contains("category")).Take(12)) sb.AppendLine("  " + l.Trim());
            sb.AppendLine("Focused: " + string.Join(" | ", Run("shell dumpsys activity activities").Split('\n').Where(l => l.Contains("mResumedActivity") || l.Contains("topResumedActivity")).Take(3).Select(l => l.Trim())));
            sb.AppendLine("Running pid: " + Run("shell pidof " + Pkg));
            string log = Run("logcat -d -t 4000 -v brief");
            var lines = log.Split('\n').Where(l => l.Contains("Unity") && (l.StartsWith("E/") || l.Contains("Exception") || l.Contains("Error")) || l.Contains("FATAL") || l.Contains("AndroidRuntime")).TakeLast(40);
            sb.AppendLine("Recent Unity errors:\n" + string.Join("\n", lines));
            return sb.ToString();
        }

        /// <summary>
        /// Clean install: removes the old one-scene apps, uninstalls and reinstalls Stage Ready,
        /// grants the mic, creates the slides folder and copies the PC slides there, then launches it.
        /// </summary>
        public static string CleanInstall()
        {
            var sb = new StringBuilder();
            string apk = Path.Combine(Project, "Builds", "StageReady.apk");
            if (!File.Exists(apk)) return "No APK at " + apk;
            sb.AppendLine("Devices: " + Run("devices"));
            foreach (var old in new[] { "com.stageready.boardroom", "com.stageready.conferencehall" })
                sb.AppendLine("uninstall " + old + ": " + Run("uninstall " + old));
            sb.AppendLine("uninstall " + Pkg + ": " + Run("uninstall " + Pkg));
            sb.AppendLine("install: " + Run($"install -g \"{apk}\""));
            sb.AppendLine("mic: " + Run($"shell pm grant {Pkg} android.permission.RECORD_AUDIO"));
            string remote = $"/sdcard/Android/data/{Pkg}/files/Slides";
            sb.AppendLine("slides folder: " + Run($"shell mkdir -p {remote}"));
            string pcSlides = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments), "StageReady", "Slides");
            if (Directory.Exists(pcSlides))
                foreach (var f in Directory.GetFiles(pcSlides).Where(f => !f.EndsWith(".meta")))
                    sb.AppendLine("push " + Path.GetFileName(f) + ": " + Run($"push \"{f}\" \"{remote}/\""));
            else sb.AppendLine("No PC slides folder at " + pcSlides);
            sb.AppendLine("on headset: " + Run($"shell ls {remote}"));
            Run("logcat -c");
            sb.AppendLine("launch: " + Run($"shell monkey -p {Pkg} -c com.oculus.intent.category.VR 1"));
            System.Threading.Thread.Sleep(20000);
            sb.AppendLine("running pid after 20s: " + Run("shell pidof " + Pkg));
            string log = Run("logcat -d -v brief");
            sb.AppendLine("Unity log:\n" + string.Join("\n", log.Split('\n').Where(l => l.Contains("/Unity") || l.Contains("FATAL") || l.Contains(" E/AndroidRuntime") || l.StartsWith("E/AndroidRuntime")).Take(60)));
            return sb.ToString();
        }

        /// <summary>Launches Stage Ready and returns everything the headset logged about it.</summary>
        public static string Probe()
        {
            var sb = new StringBuilder();
            sb.AppendLine("Power: " + string.Join(" | ", Run("shell dumpsys power").Split('\n').Where(l => l.Contains("mWakefulness=") || l.Contains("Display Power")).Select(l => l.Trim()).Take(3)));
            sb.AppendLine("Proximity/worn: " + Run("shell getprop debug.oculus.proximity") );
            Run("logcat -c");
            sb.AppendLine("am start: " + Run($"shell am start -W -n {Pkg}/com.unity3d.player.UnityPlayerGameActivity"));
            System.Threading.Thread.Sleep(15000);
            sb.AppendLine("pid after 15s: " + Run("shell pidof " + Pkg));
            string log = Run("logcat -d -v brief");
            var keys = new[] { "stageready", "Unity", "FATAL", "AndroidRuntime", "ActivityTaskManager", "ActivityManager", "VrApi", "OpenXR", "libc", "DEBUG", "crash", "Process" };
            var lines = log.Split('\n').Where(l => keys.Any(k => l.IndexOf(k, System.StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
            sb.AppendLine($"log lines: {lines.Count} of {log.Split('\n').Length}");
            foreach (var l in lines.Take(120)) sb.AppendLine(l.TrimEnd());
            return sb.ToString();
        }

        /// <summary>Saves the headset's Unity log (whole buffer) to StageReady.headset-log.txt.</summary>
        public static string PullLog()
        {
            string log = Run("logcat -d -v time -s Unity:V AndroidRuntime:E DEBUG:V libc:E CRASH:V OVRPlugin:V", 60000);
            File.WriteAllText(Path.Combine(Project, "StageReady.headset-log.txt"), log);
            return "lines: " + log.Split('\n').Length;
        }

        /// <summary>Keeps the headset awake without wearing it, then runs the automated walk-through on it.</summary>
        public static string RunAutoTest(string jobs)
        {
            var sb = new StringBuilder();
            sb.AppendLine("awake: " + Run("shell am broadcast -a com.oculus.vrpowermanager.prox_close"));
            sb.AppendLine("wake: " + Run("shell input keyevent KEYCODE_WAKEUP"));
            string dir = $"/sdcard/Android/data/{Pkg}/files";
            Run($"shell mkdir -p {dir}");
            Run($"shell rm -f {dir}/autotest-result.txt");
            sb.AppendLine("flag: " + Run($"shell \"echo '{jobs}' > {dir}/autotest.txt\""));
            sb.AppendLine("stop: " + Run($"shell am force-stop {Pkg}"));
            Run("logcat -c");
            sb.AppendLine("launch: " + Run($"shell am start -n {Pkg}/com.unity3d.player.UnityPlayerGameActivity"));
            return sb.ToString();
        }
        public static string RunAutoTestHallBoard() => RunAutoTest("hall board");
        public static string RunAutoTestAll() => RunAutoTest("menu hall perf board");
        public static string RunAutoTestPerf() => RunAutoTest("perf");
        public static string Crash() => Run("logcat -b crash -d") + "\n---\n" + Run("shell dumpsys activity exit-info " + Pkg).Split(new[] { "ApplicationExitInfo" }, System.StringSplitOptions.None).Skip(1).Take(3).Aggregate("", (a, x) => a + "ApplicationExitInfo" + x.Substring(0, Math.Min(600, x.Length)) + "\n");
        /// <summary>Appends the new [AutoTest] lines in the log to StageReady.headset-autotest-log.txt (call often: the log buffer is small).</summary>
        public static string CollectLog()
        {
            string log = Run("logcat -d -v time -s Unity:V", 60000);
            var lines = log.Split('\n').Where(l => l.Contains("[AutoTest]") || l.Contains("Exception") || l.Contains("Neural") || l.Contains("says (")).Select(l => l.TrimEnd()).ToList();
            string path = Path.Combine(Project, "StageReady.headset-autotest-log.txt");
            var have = File.Exists(path) ? new HashSet<string>(File.ReadAllLines(path)) : new HashSet<string>();
            var add = lines.Where(l => !have.Contains(l)).ToList();
            File.AppendAllLines(path, add);
            return $"+{add.Count} lines";
        }

        /// <summary>Result of the walk-through + the app's log lines.</summary>
        public static string AutoTestResult()
        {
            string dir = $"/sdcard/Android/data/{Pkg}/files";
            string res = Run($"shell cat {dir}/autotest-result.txt");
            string log = Run("logcat -d -v time -s Unity:V AndroidRuntime:E", 60000);
            var lines = log.Split('\n').Where(l => l.Contains("[AutoTest]") || l.Contains("[StageReady]") || l.Contains("Exception") || l.Contains("E/Unity") || l.Contains("FATAL")).ToList();
            File.WriteAllText(Path.Combine(Project, "StageReady.headset-autotest.txt"), res + "\n\n==== log ====\n" + string.Join("\n", lines));
            return (res.Length > 0 ? res : "(no result file yet)") + $"\n[{lines.Count} log lines saved]";
        }

        /// <summary>What the ray / poke / grab interactors did in the last session on the headset (SRPresenter log).</summary>
        public static string InteractionLog()
        {
            string res = Run($"shell cat /sdcard/Android/data/{Pkg}/files/interaction-log.txt");
            File.WriteAllText(Path.Combine(Project, "StageReady.headset-interactions.txt"), res);
            return res.Length > 4000 ? res.Substring(res.Length - 4000) : res;
        }

        /// <summary>Copies the pictures the headset test took (shots/*.png) to StageReady/HeadsetShots.</summary>
        public static string PullShots()
        {
            string dst = Path.Combine(Project, "HeadsetShots");
            Directory.CreateDirectory(dst);
            return Run($"pull /sdcard/Android/data/{Pkg}/files/shots/. \"{dst}\"", 60000);
        }

        public static string Sleep() => Run("shell am broadcast -a com.oculus.vrpowermanager.automation_disable");
    }
}
