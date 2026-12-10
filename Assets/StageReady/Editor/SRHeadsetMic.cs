// Stage Ready - installs the new build on the Quest, gives the app microphone access over USB
// (approved by the user on 2026-12-02, so the unattended test isn't stuck on the Allow prompt), then starts the headset test.
using System.Text;

namespace StageReady.EditorTools
{
    public static class SRHeadsetMic
    {
        const string Pkg = "com.stageready.app";

        public static string InstallGrantMicAndTest()
        {
            if (!SRBuildSafe.HeadsetReady(out var state)) return "NOT INSTALLED: no headset ready.\n" + state;
            var sb = new StringBuilder();
            sb.AppendLine(SRBuildApk.InstallOnHeadset());
            sb.AppendLine("grant mic: " + SRBuildSafe.QuickAdb($"shell pm grant {Pkg} android.permission.RECORD_AUDIO", 15000));
            sb.AppendLine("mic permission: " + MicState());
            sb.AppendLine(SRHeadset.RunAutoTestHallBoard());
            return sb.ToString();
        }

        /// <summary>Builds the demo APK like SRBuildApk.BuildDemo, but leaves the scenes open in the editor alone
        /// (it builds from the saved scene files), so unsaved work in an open scene is kept.</summary>
        public static string BuildDemoKeepOpenScenes()
        {
            if (UnityEditor.EditorApplication.isPlaying) return "NOT BUILT: leave Play mode first.";
            UnityEditor.PlayerSettings.Android.applicationEntry = UnityEditor.AndroidApplicationEntry.GameActivity;
            var scenes = new System.Collections.Generic.List<string>();
            string project = System.IO.Directory.GetParent(UnityEngine.Application.dataPath).FullName;
            if (System.IO.File.Exists(System.IO.Path.Combine(project, SRInteractions.MainMenuPath))) scenes.Add(SRInteractions.MainMenuPath);
            scenes.Add(ConferenceHallBuilder.ScenePath);
            scenes.Add(BoardRoomBuilder.ScenePath);
            var build = typeof(SRBuildApk).GetMethod("Build", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static,
                null, new[] { typeof(string[]), typeof(string), typeof(string), typeof(string) }, null);
            if (build == null) return "NOT BUILT: build method not found";
            return (string)build.Invoke(null, new object[] { scenes.ToArray(), "StageReady", "app", "Stage Ready" }) + "\n" + SRBuildSafe.OpenScenes();
        }

        /// <summary>Copies the editor test's screenshots (persistent data/shots) into "Claude outputs/shots" to look at.</summary>
        public static string CopyShots()
        {
            string src = System.IO.Path.Combine(UnityEngine.Application.persistentDataPath, "shots");
            string dst = System.IO.Path.Combine(System.IO.Directory.GetParent(UnityEngine.Application.dataPath).FullName, "Claude outputs", "shots");
            if (!System.IO.Directory.Exists(src)) return "no shots in " + src;
            System.IO.Directory.CreateDirectory(dst);
            var sb = new StringBuilder();
            foreach (var f in System.IO.Directory.GetFiles(src, "*.png"))
            {
                System.IO.File.Copy(f, System.IO.Path.Combine(dst, System.IO.Path.GetFileName(f)), true);
                sb.AppendLine(System.IO.Path.GetFileName(f));
            }
            return "copied to " + dst + "\n" + sb;
        }

        public static string MicState()
        {
            string dump = SRBuildSafe.QuickAdb($"shell dumpsys package {Pkg}", 20000);
            foreach (var line in dump.Split('\n'))
                if (line.Contains("android.permission.RECORD_AUDIO") && line.Contains("granted="))
                    return line.Trim();
            return "(RECORD_AUDIO not listed)";
        }
    }
}
