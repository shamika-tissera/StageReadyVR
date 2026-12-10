using System.Collections.Generic;
// Stage Ready - builds the Quest APKs (one per scene, so both can be installed side by side).
// Output: <project>/Builds/StageReady_ConferenceHall.apk and StageReady_BoardRoom.apk
using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace StageReady.EditorTools
{
    public static class SRBuildApk
    {
        static string Project => Directory.GetParent(Application.dataPath).FullName;

        public static string CheckAndroid()
        {
            var sb = new StringBuilder();
            sb.AppendLine("Android build support installed: " + BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Android, BuildTarget.Android));
            sb.AppendLine("Active target: " + EditorUserBuildSettings.activeBuildTarget);
            sb.AppendLine("SDK: " + EditorPrefs.GetString("AndroidSdkRoot") + "  NDK: " + EditorPrefs.GetString("AndroidNdkRootR23b"));
            sb.AppendLine($"Scripting backend: {PlayerSettings.GetScriptingBackend(NamedBuildTarget.Android)}, arch: {PlayerSettings.Android.targetArchitectures}, min SDK: {PlayerSettings.Android.minSdkVersion}, target SDK: {PlayerSettings.Android.targetSdkVersion}");
            sb.AppendLine("Graphics APIs: " + string.Join(", ", PlayerSettings.GetGraphicsAPIs(BuildTarget.Android)));
            sb.AppendLine("Package: " + PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android));
            sb.AppendLine("Application entry: " + PlayerSettings.Android.applicationEntry);
            for (int i = 0; i < QualitySettings.names.Length; i++)
            {
                var rp = QualitySettings.GetRenderPipelineAssetAt(i) as UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset;
                if (rp) sb.AppendLine($"Quality '{QualitySettings.names[i]}': {rp.name} renderScale {rp.renderScale} MSAA {rp.msaaSampleCount} HDR {rp.supportsHDR} shadows {rp.shadowDistance} addLights {rp.additionalLightsRenderingMode} cascades {rp.shadowCascadeCount}");
            }
            sb.AppendLine("Android default quality: " + GetAndroidQuality());
            var gs = UnityEditor.XR.Management.XRGeneralSettingsPerBuildTarget.XRGeneralSettingsForBuildTarget(BuildTargetGroup.Android);
            sb.AppendLine("Android XR loaders: " + (gs && gs.Manager ? string.Join(", ", gs.Manager.activeLoaders.Select(l => l.GetType().Name)) : "none"));
            var oxr = UnityEngine.XR.OpenXR.OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Android);
            if (oxr) sb.AppendLine("Android OpenXR features on: " + string.Join(", ", oxr.GetFeatures().Where(f => f.enabled).Select(f => f.GetType().Name)));
            return sb.ToString();
        }

        static string GetAndroidQuality()
        {
            var so = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset")[0]);
            var per = so.FindProperty("m_PerPlatformDefaultQuality");
            if (per == null) return "?";
            for (int i = 0; i < per.arraySize; i++)
            {
                var e = per.GetArrayElementAtIndex(i);
                if (e.FindPropertyRelative("first").stringValue == "Android") return QualitySettings.names[e.FindPropertyRelative("second").intValue];
            }
            return "?";
        }

        /// <summary>Quest 2 player settings (only fills in what the Quest needs; nothing else is changed).</summary>
        public static string ConfigureQuest()
        {
            var t = NamedBuildTarget.Android;
            PlayerSettings.SetScriptingBackend(t, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            if ((int)PlayerSettings.Android.minSdkVersion < 32) PlayerSettings.Android.minSdkVersion = (AndroidSdkVersions)32;
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { UnityEngine.Rendering.GraphicsDeviceType.Vulkan, UnityEngine.Rendering.GraphicsDeviceType.OpenGLES3 });
            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.companyName = string.IsNullOrEmpty(PlayerSettings.companyName) || PlayerSettings.companyName == "DefaultCompany" ? "StageReady" : PlayerSettings.companyName;
            PlayerSettings.productName = "Stage Ready";
            EditorUserBuildSettings.androidBuildSubtarget = MobileTextureSubtarget.ASTC;
            AssetDatabase.SaveAssets();
            return CheckAndroid();
        }

        public static string BuildBoardRoom() => Build(BoardRoomBuilder.ScenePath, "BoardRoom", "Stage Ready Board Room");
        public static string BuildConferenceHall() => Build(ConferenceHallBuilder.ScenePath, "ConferenceHall", "Stage Ready Conference Hall");
        public static string BuildBoth() => BuildConferenceHall() + "\n" + BuildBoardRoom();

        /// <summary>
        /// The demo APK: Main Menu, Conference Hall and Board Room in one app (opens on the menu).
        /// Removes the older one-scene APKs so only StageReady.apk is left in Builds/.
        /// </summary>
        public static string BuildDemo()
        {
            PlayerSettings.Android.applicationEntry = AndroidApplicationEntry.GameActivity; // Meta: single GameActivity entry
            // build from the saved scenes: close whatever is open without the "save changes?" prompt
            UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene, UnityEditor.SceneManagement.NewSceneMode.Single);
            var scenes = new List<string>();
            if (File.Exists(Path.Combine(Project, SRInteractions.MainMenuPath))) scenes.Add(SRInteractions.MainMenuPath);   // the app opens on the menu
            scenes.Add(ConferenceHallBuilder.ScenePath);
            scenes.Add(BoardRoomBuilder.ScenePath);
            string r = Build(scenes.ToArray(), "StageReady", "app", "Stage Ready");
            foreach (var old in new[] { "StageReady_BoardRoom.apk", "StageReady_ConferenceHall.apk" })
            {
                string p = Path.Combine(Project, "Builds", old);
                if (File.Exists(p) && File.Exists(Path.Combine(Project, "Builds", "StageReady.apk"))) { File.Delete(p); r += "Removed old " + old + "\n"; }
            }
            return r;
        }

        static string Build(string scene, string key, string displayName) =>
            Build(new[] { scene }, "StageReady_" + key, key.ToLowerInvariant(), displayName);

        static string Build(string[] scenes, string fileName, string idSuffix, string displayName)
        {
            string key = fileName;
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Android, BuildTarget.Android))
                return "Android Build Support is not installed for this Unity version (add it in Unity Hub > Installs > Add modules).";
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
                EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android);

            string outDir = Path.Combine(Project, "Builds");
            Directory.CreateDirectory(outDir);
            string apk = Path.Combine(outDir, fileName + ".apk");

            // the speech model is only used on the PC: keep it out of the APK
            string wSrc = Path.Combine(Project, "Assets", "StreamingAssets", "Whisper");
            string wTmp = Path.Combine(Project, "Temp_WhisperHold");
            bool moved = false;
            string oldId = PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android);
            string oldName = PlayerSettings.productName;
            try
            {
                if (Directory.Exists(wSrc))
                {
                    if (Directory.Exists(wTmp)) Directory.Delete(wTmp, true);
                    Directory.Move(wSrc, wTmp);
                    if (File.Exists(wSrc + ".meta")) File.Move(wSrc + ".meta", wTmp + ".meta");
                    moved = true;
                    AssetDatabase.Refresh();
                }
                PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "com.stageready." + idSuffix);
                PlayerSettings.productName = displayName;
                var opts = new BuildPlayerOptions
                {
                    scenes = scenes,
                    locationPathName = apk,
                    target = BuildTarget.Android,
                    targetGroup = BuildTargetGroup.Android,
                    options = BuildOptions.None,
                };
                var report = BuildPipeline.BuildPlayer(opts);
                var s = report.summary;
                var sb = new StringBuilder();
                sb.AppendLine($"{key}: {s.result} in {s.totalTime.TotalMinutes:0.0} min, {s.totalSize / 1048576f:0} MB -> {apk}");
                if (s.result != BuildResult.Succeeded)
                    foreach (var step in report.steps)
                        foreach (var m in step.messages.Where(m => m.type == LogType.Error || m.type == LogType.Exception).Take(15))
                            sb.AppendLine("  ERROR: " + m.content);
                if (File.Exists(apk)) sb.AppendLine($"  APK size: {new FileInfo(apk).Length / 1048576f:0} MB");
                return sb.ToString();
            }
            finally
            {
                PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, oldId);
                PlayerSettings.productName = oldName;
                if (moved)
                {
                    Directory.Move(wTmp, wSrc);
                    if (File.Exists(wTmp + ".meta")) File.Move(wTmp + ".meta", wSrc + ".meta");
                    AssetDatabase.Refresh();
                }
            }
        }

        /// <summary>Installs the built APKs on a Quest connected by USB (developer mode), using Unity's adb.</summary>
        public static string InstallOnHeadset()
        {
            string sdk = EditorPrefs.GetString("AndroidSdkRoot");
            if (string.IsNullOrEmpty(sdk))
                sdk = Path.Combine(EditorApplication.applicationContentsPath, "PlaybackEngines", "AndroidPlayer", "SDK");
            string adb = Path.Combine(sdk, "platform-tools", "adb.exe");
            if (!File.Exists(adb)) return "adb not found at " + adb;
            var sb = new StringBuilder();
            sb.AppendLine("Devices: " + Run(adb, "devices"));
            foreach (var apk in Directory.GetFiles(Path.Combine(Project, "Builds"), "*.apk"))
                sb.AppendLine(Path.GetFileName(apk) + ": " + Run(adb, $"install -r \"{apk}\""));
            return sb.ToString();
        }

        /// <summary>Starts Stage Ready on the connected headset.</summary>
        public static string LaunchOnHeadset()
        {
            string sdk = EditorPrefs.GetString("AndroidSdkRoot");
            if (string.IsNullOrEmpty(sdk))
                sdk = Path.Combine(EditorApplication.applicationContentsPath, "PlaybackEngines", "AndroidPlayer", "SDK");
            string adb = Path.Combine(sdk, "platform-tools", "adb.exe");
            return Run(adb, "shell am start -n com.stageready.app/com.unity3d.player.UnityPlayerGameActivity");
        }

        static string Adb()
        {
            string sdk = EditorPrefs.GetString("AndroidSdkRoot");
            if (string.IsNullOrEmpty(sdk))
                sdk = Path.Combine(EditorApplication.applicationContentsPath, "PlaybackEngines", "AndroidPlayer", "SDK");
            return Path.Combine(sdk, "platform-tools", "adb.exe");
        }

        /// <summary>Copies the headset recording named cast_final (any extension) to <project>/Recordings.</summary>
        public static string PullCastFinal()
        {
            string adb = Adb();
            var sb = new StringBuilder();
            string found = Run(adb, "shell find /sdcard -iname \"cast_final*\" -type f 2>/dev/null");
            sb.AppendLine("Found on headset:\n" + found);
            string outDir = Path.Combine(Project, "Recordings");
            Directory.CreateDirectory(outDir);
            foreach (var line in found.Split('\n'))
            {
                string f = line.Trim();
                if (f.Length == 0 || !f.StartsWith("/")) continue;
                sb.AppendLine(Run(adb, $"pull \"{f}\" \"{outDir}\""));
            }
            foreach (var f in Directory.GetFiles(outDir)) sb.AppendLine($"{f}: {new FileInfo(f).Length / 1048576f:0.0} MB");
            return sb.ToString();
        }

        /// <summary>Lists videos on the headset (newest first) so a recording can be found by name.</summary>
        public static string ListHeadsetVideos()
        {
            string adb = Adb();
            var sb = new StringBuilder();
            sb.AppendLine("Devices: " + Run(adb, "devices"));
            foreach (var dir in new[] { "/sdcard/Oculus/VideoShots", "/sdcard/Oculus/Screenshots", "/sdcard/Movies", "/sdcard/DCIM", "/sdcard/Download", "/sdcard/Pictures" })
                sb.AppendLine($"== {dir}\n" + Run(adb, $"shell ls -lt \"{dir}\""));
            sb.AppendLine("== search *.mp4 / *cast*:\n" + Run(adb, "shell find /sdcard \\( -iname \"*cast*\" -o -iname \"*.mp4\" \\) -type f"));
            return sb.ToString();
        }

        /// <summary>Finds cast_final* anywhere under the user folder (and headset Pictures/Saved) and copies it to <project>/Recordings.</summary>
        public static string FindCastFinal()
        {
            var sb = new StringBuilder();
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string outDir = Path.Combine(Project, "Recordings");
            Directory.CreateDirectory(outDir);
            var hits = new System.Collections.Generic.List<string>();
            void Walk(string dir, int depth)
            {
                if (depth > 6 || hits.Count > 20) return;
                string n = Path.GetFileName(dir);
                if (n.StartsWith(".") || n == "Library" || n == "node_modules" || n == "AppData" && depth > 1) return;
                try { foreach (var f in Directory.GetFiles(dir, "cast_final*")) hits.Add(f); } catch { return; }
                try { foreach (var d in Directory.GetDirectories(dir)) Walk(d, depth + 1); } catch { }
            }
            Walk(home, 0);
            foreach (var h in hits) sb.AppendLine($"PC: {h} ({new FileInfo(h).Length / 1048576f:0.0} MB, {File.GetLastWriteTime(h)})");
            sb.AppendLine("Headset Pictures/Saved:\n" + Run(Adb(), "shell ls -l /sdcard/Pictures/Saved"));
            return sb.ToString();
        }

        static string Run(string exe, string args)
        {
            var psi = new System.Diagnostics.ProcessStartInfo(exe, args) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            using (var p = System.Diagnostics.Process.Start(psi))
            {
                string o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                p.WaitForExit(300000);
                return o.Trim();
            }
        }
    }
}
