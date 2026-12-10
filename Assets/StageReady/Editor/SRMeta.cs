// Stage Ready - Meta XR Core SDK setup and a locomotion report.
// InstallMetaCore(): adds Meta's scoped package registry and installs com.meta.xr.sdk.core (latest compatible).
// Progress/results are written to "<project>/StageReady.meta-install.txt".
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.Requests;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace StageReady.EditorTools
{
    public static class SRMeta
    {
        const string RegistryUrl = "https://npm.developer.oculus.com";
        static AddRequest s_Add;
        static string LogPath => Path.Combine(Directory.GetParent(Application.dataPath).FullName, "StageReady.meta-install.txt");

        static void WriteLog(string text) => File.WriteAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\n{text}\n");

        public static string InstallMetaCore()
        {
            string manifest = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Packages", "manifest.json");
            string json = File.ReadAllText(manifest);
            if (!json.Contains(RegistryUrl))
            {
                const string reg = "  \"scopedRegistries\": [\n    {\n      \"name\": \"Meta XR\",\n      \"url\": \"" + RegistryUrl +
                                   "\",\n      \"scopes\": [\n        \"com.meta.xr\"\n      ]\n    }\n  ],\n";
                int i = json.IndexOf('{');
                json = json.Substring(0, i + 1) + "\n" + reg + json.Substring(i + 1).TrimStart('\n', '\r');
                File.WriteAllText(manifest, json);
            }
            s_Add = Client.Add("com.meta.xr.sdk.core");
            EditorApplication.update -= Poll;
            EditorApplication.update += Poll;
            WriteLog("Installing com.meta.xr.sdk.core ...");
            return "Meta scoped registry added; installing com.meta.xr.sdk.core (see StageReady.meta-install.txt).";
        }

        static void Poll()
        {
            if (s_Add == null || !s_Add.IsCompleted) return;
            EditorApplication.update -= Poll;
            if (s_Add.Status == StatusCode.Success)
            {
                var p = s_Add.Result;
                WriteLog($"SUCCESS: {p.name} {p.version}\nDependencies: {string.Join(", ", p.dependencies.Select(d => d.name + "@" + d.version))}");
            }
            else WriteLog("FAILED: " + s_Add.Error?.message);
            s_Add = null;
        }

        /// <summary>Applies the Meta project-setup tool's required Android fix (single GameActivity entry point).</summary>
        public static string ConfigureMetaQuest()
        {
            PlayerSettings.Android.applicationEntry = AndroidApplicationEntry.GameActivity;
            AssetDatabase.SaveAssets();
            return "Android application entry: " + PlayerSettings.Android.applicationEntry;
        }

        /// <summary>Turns Meta's own OpenXR features on/off for the PC (Standalone) target only. Quest (Android) is untouched.</summary>
        public static string SetStandaloneMetaFeatures(bool on)
        {
            var settings = UnityEngine.XR.OpenXR.OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Standalone);
            var changed = new List<string>();
            foreach (var f in settings.GetFeatures())
            {
                string n = f.GetType().Name;
                if ((n == "MetaXRFeature" || n == "MetaXRFoveationFeature" || n == "MetaHandTrackingDataSourceFeature") && f.enabled != on)
                {
                    f.enabled = on; EditorUtility.SetDirty(f); changed.Add(n);
                }
            }
            AssetDatabase.SaveAssets();
            return $"Standalone Meta features {(on ? "enabled" : "disabled")}: {string.Join(", ", changed)}";
        }

        public static string StandaloneMetaOff() => SetStandaloneMetaFeatures(false);
        public static string StandaloneMetaOn() => SetStandaloneMetaFeatures(true);

        /// <summary>
        /// PC test mode: when on, the editor does not start OpenXR in Play mode, so the XR Interaction Simulator drives
        /// the rig even while Meta Horizon Link is running. Turn it off to test with a headset over Link.
        /// Quest builds are not affected (this only changes the Windows/Standalone setting).
        /// </summary>
        [MenuItem("Stage Ready/PC Test Mode (keyboard + mouse simulator)", priority = 81)]
        static void MenuPcTest() => Debug.Log(SetPcTestMode(true));
        [MenuItem("Stage Ready/Headset Test Mode (Quest Link)", priority = 82)]
        static void MenuHeadsetTest() => Debug.Log(SetPcTestMode(false));
        public static string PcTestOn() => SetPcTestMode(true);
        public static string PcTestOff() => SetPcTestMode(false);

        public static string SetPcTestMode(bool on)
        {
            var gs = UnityEditor.XR.Management.XRGeneralSettingsPerBuildTarget.XRGeneralSettingsForBuildTarget(BuildTargetGroup.Standalone);
            if (gs == null) return "No XR settings for Standalone.";
            gs.InitManagerOnStart = !on;
            EditorUtility.SetDirty(gs);
            AssetDatabase.SaveAssets();
            return on ? "PC test mode ON: Play mode uses the keyboard/mouse XR simulator (OpenXR not started in the editor)."
                      : "Headset test mode ON: Play mode starts OpenXR (use Quest Link / Air Link).";
        }

        public static string EnterPlay() { EditorApplication.isPlaying = true; return "Entering play mode"; }

        /// <summary>Lists installed XR packages and the OpenXR features enabled for Android and Windows.</summary>
        public static string ReportXR()
        {
            var sb = new StringBuilder();
            var list = Client.List(true, false);
            while (!list.IsCompleted) System.Threading.Thread.Sleep(50);
            foreach (var p in list.Result.Where(p => p.name.Contains("xr") || p.name.Contains("meta") || p.name.Contains("oculus")).OrderBy(p => p.name))
                sb.AppendLine($"pkg {p.name} {p.version}");
            foreach (var group in new[] { BuildTargetGroup.Android, BuildTargetGroup.Standalone })
            {
                var settings = UnityEngine.XR.OpenXR.OpenXRSettings.GetSettingsForBuildTargetGroup(group);
                if (settings == null) { sb.AppendLine($"{group}: no OpenXR settings"); continue; }
                var on = settings.GetFeatures().Where(f => f.enabled).Select(f => f.GetType().Name);
                sb.AppendLine($"{group} OpenXR features on: {string.Join(", ", on)}");
                var gs = UnityEditor.XR.Management.XRGeneralSettingsPerBuildTarget.XRGeneralSettingsForBuildTarget(group);
                var loaders = gs && gs.Manager ? gs.Manager.activeLoaders.Select(l => l.GetType().Name) : Enumerable.Empty<string>();
                sb.AppendLine($"{group} XR loaders: {string.Join(", ", loaders)}");
            }
            return sb.ToString();
        }

        /// <summary>Reports teleport and smooth-move setup in both scenes.</summary>
        public static string ReportLocomotion()
        {
            var sb = new StringBuilder();
            foreach (var path in new[] { ConferenceHallBuilder.ScenePath, BoardRoomBuilder.ScenePath })
            {
                EditorSceneManager.OpenScene(path);
                sb.AppendLine("== " + Path.GetFileNameWithoutExtension(path));
                foreach (var mb in UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include))
                {
                    if (mb == null) continue;
                    string t = mb.GetType().Name;
                    if (t.Contains("MoveProvider") || t.Contains("TurnProvider") || t.Contains("TeleportationProvider") || t == "TeleportInteractor" ||
                        t.Contains("NearFarInteractor") || t.Contains("LocomotionMediator") || t.Contains("ControllerInputActionManager") || t.Contains("TeleportationArea"))
                    {
                        string extra = "";
                        var so = new SerializedObject(mb);
                        foreach (var prop in new[] { "m_MoveSpeed", "m_EnableStrafe", "m_EnableFly", "m_UseGravity", "m_TurnAmount", "m_SmoothMotionEnabled", "m_SmoothTurnEnabled" })
                        {
                            var sp = so.FindProperty(prop);
                            if (sp != null) extra += $" {prop.Substring(2)}={(sp.propertyType == SerializedPropertyType.Boolean ? sp.boolValue.ToString() : sp.floatValue.ToString("0.##"))}";
                        }
                        sb.AppendLine($"{t} on '{mb.gameObject.name}' active={mb.isActiveAndEnabled}{extra}");
                    }
                }
            }
            return sb.ToString();
        }
    }
}
